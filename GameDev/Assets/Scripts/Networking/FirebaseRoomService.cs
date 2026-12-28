using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Networking
{
    /// <summary>
    /// Quản lý phòng chờ, kiểm tra trạng thái phòng, đồng bộ chọn tướng, danh sách peer P2P
    /// và đồng bộ tải trận (chờ tất cả load xong hoặc tối đa 60 giây) trên Firebase Realtime Database.
    /// Lưu ý: Firebase chỉ xử lý giai đoạn Lobby / Kiểm tra phòng / Signaling / Chờ load;
    /// khi vào trận, toàn bộ lưu lượng gameplay truyền trực tiếp qua P2P UDP!
    /// </summary>
    public static class FirebaseRoomService
    {
        public const long RoomStaleThresholdMs = 180_000; // 3 phút không cập nhật coi như phòng cũ

        [Serializable]
        public sealed class RemoteSlotData
        {
            public bool isOccupied;
            public bool isBot;
            public string uid = string.Empty;
            public string playerName = string.Empty;
            public int teamId;
            public string selectedHero = string.Empty;
            public bool isLocked;
        }

        [Serializable]
        public sealed class PeerEndpointData
        {
            public string uid = string.Empty;
            public string playerName = string.Empty;
            public int slotIndex = -1; // 0..4 Blue, 5..9 Red
            public string localIp = string.Empty;
            public string extraLocalIps = string.Empty;
            public int localPort;
            public string publicIp = string.Empty;
            public int publicPort;
            public bool isLoaded;
            public long updatedAt;
        }

        [Serializable]
        public sealed class RoomStateData
        {
            public string roomId = string.Empty;
            public string hostUid = string.Empty;
            public string hostName = string.Empty;
            public string status = "waiting"; // waiting | hero_select | loading | in_match | closed
            public long createdAt;
            public long updatedAt;
            public long loadingStartUtcMs;
            public bool matchStarted;
            public int matchSeed;
            public RemoteSlotData[] blueSlots = new RemoteSlotData[5];
            public RemoteSlotData[] redSlots = new RemoteSlotData[5];
        }

        public sealed class RoomSnapshot
        {
            public RoomStateData state;
            public readonly Dictionary<string, PeerEndpointData> peers = new Dictionary<string, PeerEndpointData>(StringComparer.Ordinal);
            public readonly Dictionary<string, bool> readyPeers = new Dictionary<string, bool>(StringComparer.Ordinal);

            public int HumanSlotCount
            {
                get
                {
                    if (state == null) return 0;
                    int count = 0;
                    if (state.blueSlots != null)
                        for (int i = 0; i < state.blueSlots.Length; i++)
                            if (state.blueSlots[i] != null && state.blueSlots[i].isOccupied && !state.blueSlots[i].isBot) count++;
                    if (state.redSlots != null)
                        for (int i = 0; i < state.redSlots.Length; i++)
                            if (state.redSlots[i] != null && state.redSlots[i].isOccupied && !state.redSlots[i].isBot) count++;
                    return count;
                }
            }

            public int OccupiedSlotCount
            {
                get
                {
                    if (state == null) return 0;
                    int count = 0;
                    if (state.blueSlots != null)
                        for (int i = 0; i < state.blueSlots.Length; i++)
                            if (state.blueSlots[i] != null && state.blueSlots[i].isOccupied) count++;
                    if (state.redSlots != null)
                        for (int i = 0; i < state.redSlots.Length; i++)
                            if (state.redSlots[i] != null && state.redSlots[i].isOccupied) count++;
                    return count;
                }
            }

            public int CountLoadedHumans()
            {
                if (state == null) return 0;
                int loaded = 0;
                void CheckSlots(RemoteSlotData[] slots)
                {
                    if (slots == null) return;
                    for (int i = 0; i < slots.Length; i++)
                    {
                        var s = slots[i];
                        if (s == null || !s.isOccupied || s.isBot || string.IsNullOrEmpty(s.uid)) continue;
                        if ((readyPeers.TryGetValue(s.uid, out bool isReady) && isReady)
                            || (peers.TryGetValue(s.uid, out PeerEndpointData p) && p != null && p.isLoaded))
                        {
                            loaded++;
                        }
                    }
                }
                CheckSlots(state.blueSlots);
                CheckSlots(state.redSlots);
                return loaded;
            }
        }

        public static RoomStateData CreateInitialRoomState(string roomId, FirebaseAuthService.UserSession host)
        {
            long now = FirebaseRestClient.UtcNowMs();
            var state = new RoomStateData
            {
                roomId = roomId,
                hostUid = host.uid,
                hostName = host.displayName,
                status = "waiting",
                createdAt = now,
                updatedAt = now,
                loadingStartUtcMs = 0,
                matchStarted = false,
                matchSeed = UnityEngine.Random.Range(1000, int.MaxValue),
                blueSlots = new RemoteSlotData[5],
                redSlots = new RemoteSlotData[5]
            };

            for (int i = 0; i < 5; i++)
            {
                state.blueSlots[i] = new RemoteSlotData { teamId = 1 };
                state.redSlots[i] = new RemoteSlotData { teamId = 2 };
            }

            state.blueSlots[0].isOccupied = true;
            state.blueSlots[0].isBot = false;
            state.blueSlots[0].uid = host.uid;
            state.blueSlots[0].playerName = host.displayName;
            return state;
        }

        public static IEnumerator CreateRoomRoutine(
            string roomId,
            FirebaseAuthService.UserSession host,
            PeerEndpointData hostPeer,
            Action<bool, RoomSnapshot, string> onCompleted)
        {
            RoomStateData state = CreateInitialRoomState(roomId, host);
            hostPeer.uid = host.uid;
            hostPeer.playerName = host.displayName;
            hostPeer.slotIndex = 0;
            hostPeer.updatedAt = state.updatedAt;

            string stateJson = JsonUtility.ToJson(state);
            string peerJson = JsonUtility.ToJson(hostPeer);
            string fullRoomJson = $"{{\"state\":{stateJson},\"peers\":{{\"{FirebaseRestClient.EscapeJson(host.uid)}\":{peerJson}}},\"readyPeers\":{{}}}}";

            bool ok = false;
            string err = string.Empty;
            yield return FirebaseRestClient.PutJson($"rooms/{roomId}", fullRoomJson, (success, _, error) =>
            {
                ok = success;
                err = error;
            });

            if (!ok)
            {
                onCompleted?.Invoke(false, null, $"Không thể tạo phòng trên Firebase: {err}");
                yield break;
            }

            var snapshot = new RoomSnapshot { state = state };
            snapshot.peers[host.uid] = hostPeer;
            onCompleted?.Invoke(true, snapshot, string.Empty);
        }

        public static IEnumerator FetchRoomRoutine(string roomId, Action<bool, RoomSnapshot, string> onCompleted)
        {
            string cleanId = FirebaseRestClient.SanitizeKey(roomId);
            if (string.IsNullOrEmpty(cleanId))
            {
                onCompleted?.Invoke(false, null, "ID phòng không hợp lệ.");
                yield break;
            }

            bool ok = false;
            string body = string.Empty;
            string err = string.Empty;
            yield return FirebaseRestClient.GetJson($"rooms/{cleanId}", (success, resp, error) =>
            {
                ok = success;
                body = resp;
                err = error;
            });

            if (!ok)
            {
                onCompleted?.Invoke(false, null, $"Lỗi kết nối Firebase: {err}");
                yield break;
            }

            if (FirebaseRestClient.IsNullOrEmptyJson(body))
            {
                onCompleted?.Invoke(false, null, $"Phòng '{cleanId}' không tồn tại.");
                yield break;
            }

            RoomSnapshot snapshot = ParseRoomSnapshot(body);
            if (snapshot == null || snapshot.state == null)
            {
                onCompleted?.Invoke(false, null, "Dữ liệu phòng không hợp lệ.");
                yield break;
            }

            onCompleted?.Invoke(true, snapshot, string.Empty);
        }

        public static IEnumerator ListActiveRoomsRoutine(Action<bool, List<RoomSnapshot>, string> onCompleted)
        {
            bool ok = false;
            string body = string.Empty;
            string err = string.Empty;
            yield return FirebaseRestClient.GetJson("rooms", (success, resp, error) =>
            {
                ok = success;
                body = resp;
                err = error;
            });

            if (!ok)
            {
                onCompleted?.Invoke(false, null, err);
                yield break;
            }

            var list = new List<RoomSnapshot>();
            if (!FirebaseRestClient.IsNullOrEmptyJson(body))
            {
                long now = FirebaseRestClient.UtcNowMs();
                Dictionary<string, string> roomsMap = FirebaseRestClient.SplitTopLevelJsonObject(body);
                foreach (KeyValuePair<string, string> kv in roomsMap)
                {
                    RoomSnapshot snap = ParseRoomSnapshot(kv.Value);
                    if (snap?.state == null) continue;
                    if (string.IsNullOrEmpty(snap.state.roomId)) snap.state.roomId = kv.Key;
                    if (!string.Equals(snap.state.status, "waiting", StringComparison.OrdinalIgnoreCase)) continue;
                    if (snap.state.updatedAt > 0 && now - snap.state.updatedAt > RoomStaleThresholdMs) continue;
                    list.Add(snap);
                }
            }

            list.Sort((a, b) => b.state.updatedAt.CompareTo(a.state.updatedAt));
            onCompleted?.Invoke(true, list, string.Empty);
        }

        public static IEnumerator JoinRoomRoutine(
            string roomId,
            FirebaseAuthService.UserSession player,
            PeerEndpointData peerEndpoint,
            Action<bool, RoomSnapshot, int, string> onCompleted)
        {
            RoomSnapshot snap = null;
            string fetchErr = string.Empty;
            bool fetchOk = false;

            yield return FetchRoomRoutine(roomId, (ok, s, err) =>
            {
                fetchOk = ok;
                snap = s;
                fetchErr = err;
            });

            if (!fetchOk || snap?.state == null)
            {
                onCompleted?.Invoke(false, null, -1, fetchErr);
                yield break;
            }

            if (!string.Equals(snap.state.status, "waiting", StringComparison.OrdinalIgnoreCase))
            {
                onCompleted?.Invoke(false, null, -1, $"Phòng '{roomId}' đã bắt đầu hoặc đã đóng ({snap.state.status}).");
                yield break;
            }

            EnsureSlotArrays(snap.state);

            // Kiểm tra xem người chơi đã ở sẵn trong phòng chưa
            int assignedSlot = FindSlotIndexByUid(snap.state, player.uid);
            if (assignedSlot < 0)
            {
                assignedSlot = FindBestFreeSlotIndex(snap.state);
                if (assignedSlot < 0)
                {
                    onCompleted?.Invoke(false, null, -1, "Phòng đã đầy (10/10 người chơi)!");
                    yield break;
                }

                RemoteSlotData slot = GetSlotByIndex(snap.state, assignedSlot);
                slot.isOccupied = true;
                slot.isBot = false;
                slot.uid = player.uid;
                slot.playerName = player.displayName;
                slot.teamId = assignedSlot < 5 ? 1 : 2;
                slot.selectedHero = string.Empty;
                slot.isLocked = false;
            }

            snap.state.updatedAt = FirebaseRestClient.UtcNowMs();
            peerEndpoint.uid = player.uid;
            peerEndpoint.playerName = player.displayName;
            peerEndpoint.slotIndex = assignedSlot;
            peerEndpoint.updatedAt = snap.state.updatedAt;
            snap.peers[player.uid] = peerEndpoint;

            // Ghi cập nhật slot & peer endpoint lên Firebase
            bool putStateOk = false;
            string putErr = string.Empty;
            string slotPath = assignedSlot < 5
                ? $"rooms/{snap.state.roomId}/state/blueSlots/{assignedSlot}"
                : $"rooms/{snap.state.roomId}/state/redSlots/{assignedSlot - 5}";

            yield return FirebaseRestClient.PutJson(slotPath, JsonUtility.ToJson(GetSlotByIndex(snap.state, assignedSlot)), (ok, _, err) =>
            {
                putStateOk = ok;
                putErr = err;
            });

            if (!putStateOk)
            {
                onCompleted?.Invoke(false, null, -1, $"Không thể cập nhật ô chờ trên Firebase: {putErr}");
                yield break;
            }

            yield return PublishPeerEndpointRoutine(snap.state.roomId, peerEndpoint, null);
            yield return FirebaseRestClient.PatchJson($"rooms/{snap.state.roomId}/state", $"{{\"updatedAt\":{snap.state.updatedAt}}}", null, 5);

            onCompleted?.Invoke(true, snap, assignedSlot, string.Empty);
        }

        public static IEnumerator PublishRoomStateRoutine(RoomStateData state, Action<bool, string> onCompleted = null)
        {
            if (state == null || string.IsNullOrEmpty(state.roomId))
            {
                onCompleted?.Invoke(false, "Thiếu thông tin phòng.");
                yield break;
            }

            state.updatedAt = FirebaseRestClient.UtcNowMs();
            yield return FirebaseRestClient.PutJson($"rooms/{state.roomId}/state", JsonUtility.ToJson(state), (ok, _, err) =>
            {
                onCompleted?.Invoke(ok, err);
            });
        }

        public static IEnumerator UpdateSingleSlotRoutine(string roomId, int slotIndex, RemoteSlotData slot, Action<bool, string> onCompleted = null)
        {
            if (string.IsNullOrEmpty(roomId) || slotIndex < 0 || slotIndex >= 10 || slot == null)
            {
                onCompleted?.Invoke(false, "Tham số slot không hợp lệ.");
                yield break;
            }

            string path = slotIndex < 5
                ? $"rooms/{roomId}/state/blueSlots/{slotIndex}"
                : $"rooms/{roomId}/state/redSlots/{slotIndex - 5}";

            yield return FirebaseRestClient.PutJson(path, JsonUtility.ToJson(slot), (ok, _, err) =>
            {
                onCompleted?.Invoke(ok, err);
            });
        }

        public static IEnumerator PublishPeerEndpointRoutine(string roomId, PeerEndpointData peer, Action<bool, string> onCompleted = null)
        {
            if (string.IsNullOrEmpty(roomId) || peer == null || string.IsNullOrEmpty(peer.uid))
            {
                onCompleted?.Invoke(false, "Thiếu peer endpoint.");
                yield break;
            }

            peer.updatedAt = FirebaseRestClient.UtcNowMs();
            yield return FirebaseRestClient.PutJson($"rooms/{roomId}/peers/{peer.uid}", JsonUtility.ToJson(peer), (ok, _, err) =>
            {
                onCompleted?.Invoke(ok, err);
            });
        }

        public static IEnumerator MarkPeerLoadedRoutine(string roomId, string uid, Action<bool, string> onCompleted = null)
        {
            if (string.IsNullOrEmpty(roomId) || string.IsNullOrEmpty(uid))
            {
                onCompleted?.Invoke(false, "Thiếu roomId/uid.");
                yield break;
            }

            yield return FirebaseRestClient.PutJson($"rooms/{roomId}/readyPeers/{uid}", "true", (ok, _, err) =>
            {
                onCompleted?.Invoke(ok, err);
            });

            yield return FirebaseRestClient.PatchJson($"rooms/{roomId}/peers/{uid}", $"{{\"isLoaded\":true,\"updatedAt\":{FirebaseRestClient.UtcNowMs()}}}", null, 5);
        }

        public static IEnumerator MarkMatchStartedRoutine(string roomId, Action<bool, string> onCompleted = null)
        {
            if (string.IsNullOrEmpty(roomId))
            {
                onCompleted?.Invoke(false, "Thiếu roomId.");
                yield break;
            }

            long now = FirebaseRestClient.UtcNowMs();
            yield return FirebaseRestClient.PatchJson(
                $"rooms/{roomId}/state",
                $"{{\"status\":\"in_match\",\"matchStarted\":true,\"updatedAt\":{now}}}",
                (ok, _, err) => onCompleted?.Invoke(ok, err));
        }

        public static IEnumerator DeleteRoomRoutine(string roomId, Action<bool, string> onCompleted = null)
        {
            string cleanId = FirebaseRestClient.SanitizeKey(roomId);
            if (string.IsNullOrEmpty(cleanId))
            {
                onCompleted?.Invoke(false, "ID phòng rỗng.");
                yield break;
            }

            yield return FirebaseRestClient.Delete($"rooms/{cleanId}", onCompleted, timeoutSeconds: 8);
        }

        public static IEnumerator LeaveRoomRoutine(string roomId, string uid, int slotIndex, bool isHost)
        {
            if (string.IsNullOrEmpty(roomId))
                yield break;

            if (isHost)
            {
                yield return FirebaseRestClient.Delete($"rooms/{roomId}", null, 5);
                yield break;
            }

            if (slotIndex >= 0 && slotIndex < 10)
            {
                var emptySlot = new RemoteSlotData { teamId = slotIndex < 5 ? 1 : 2 };
                yield return UpdateSingleSlotRoutine(roomId, slotIndex, emptySlot, null);
            }

            if (!string.IsNullOrEmpty(uid))
            {
                yield return FirebaseRestClient.Delete($"rooms/{roomId}/peers/{uid}", null, 5);
            }
        }

        public static RoomSnapshot ParseRoomSnapshot(string rawRoomJson)
        {
            if (FirebaseRestClient.IsNullOrEmptyJson(rawRoomJson))
                return null;

            Dictionary<string, string> top = FirebaseRestClient.SplitTopLevelJsonObject(rawRoomJson);
            if (!top.TryGetValue("state", out string stateJson) || FirebaseRestClient.IsNullOrEmptyJson(stateJson))
                return null;

            RoomStateData state;
            try
            {
                state = JsonUtility.FromJson<RoomStateData>(stateJson);
            }
            catch
            {
                return null;
            }

            if (state == null) return null;
            EnsureSlotArrays(state);

            var snap = new RoomSnapshot { state = state };

            if (top.TryGetValue("peers", out string peersJson) && !FirebaseRestClient.IsNullOrEmptyJson(peersJson))
            {
                Dictionary<string, string> peerMap = FirebaseRestClient.SplitTopLevelJsonObject(peersJson);
                foreach (KeyValuePair<string, string> kv in peerMap)
                {
                    if (FirebaseRestClient.IsNullOrEmptyJson(kv.Value)) continue;
                    try
                    {
                        var peer = JsonUtility.FromJson<PeerEndpointData>(kv.Value);
                        if (peer != null)
                        {
                            if (string.IsNullOrEmpty(peer.uid)) peer.uid = kv.Key;
                            snap.peers[peer.uid] = peer;
                        }
                    }
                    catch { }
                }
            }

            if (top.TryGetValue("readyPeers", out string readyJson) && !FirebaseRestClient.IsNullOrEmptyJson(readyJson))
            {
                Dictionary<string, string> readyMap = FirebaseRestClient.SplitTopLevelJsonObject(readyJson);
                foreach (KeyValuePair<string, string> kv in readyMap)
                {
                    if (string.Equals(kv.Value, "true", StringComparison.OrdinalIgnoreCase))
                        snap.readyPeers[kv.Key] = true;
                }
            }

            return snap;
        }

        public static void EnsureSlotArrays(RoomStateData state)
        {
            if (state.blueSlots == null || state.blueSlots.Length != 5)
            {
                var fixedBlue = new RemoteSlotData[5];
                for (int i = 0; i < 5; i++)
                    fixedBlue[i] = (state.blueSlots != null && i < state.blueSlots.Length && state.blueSlots[i] != null)
                        ? state.blueSlots[i]
                        : new RemoteSlotData { teamId = 1 };
                state.blueSlots = fixedBlue;
            }

            if (state.redSlots == null || state.redSlots.Length != 5)
            {
                var fixedRed = new RemoteSlotData[5];
                for (int i = 0; i < 5; i++)
                    fixedRed[i] = (state.redSlots != null && i < state.redSlots.Length && state.redSlots[i] != null)
                        ? state.redSlots[i]
                        : new RemoteSlotData { teamId = 2 };
                state.redSlots = fixedRed;
            }
        }

        public static int FindSlotIndexByUid(RoomStateData state, string uid)
        {
            if (state == null || string.IsNullOrEmpty(uid)) return -1;
            EnsureSlotArrays(state);
            for (int i = 0; i < 5; i++)
                if (state.blueSlots[i].isOccupied && !state.blueSlots[i].isBot && state.blueSlots[i].uid == uid)
                    return i;
            for (int i = 0; i < 5; i++)
                if (state.redSlots[i].isOccupied && !state.redSlots[i].isBot && state.redSlots[i].uid == uid)
                    return 5 + i;
            return -1;
        }

        public static int FindBestFreeSlotIndex(RoomStateData state)
        {
            EnsureSlotArrays(state);
            int blueCount = 0;
            int redCount = 0;
            for (int i = 0; i < 5; i++)
            {
                if (state.blueSlots[i].isOccupied) blueCount++;
                if (state.redSlots[i].isOccupied) redCount++;
            }

            // Cân bằng đội khi người mới vào: nếu Đội Đỏ ít người hơn Đội Xanh thì ưu tiên xếp vào Đội Đỏ
            bool preferRed = redCount < blueCount;
            if (preferRed)
            {
                for (int i = 0; i < 5; i++)
                    if (!state.redSlots[i].isOccupied) return 5 + i;
                for (int i = 0; i < 5; i++)
                    if (!state.blueSlots[i].isOccupied) return i;
            }
            else
            {
                for (int i = 0; i < 5; i++)
                    if (!state.blueSlots[i].isOccupied) return i;
                for (int i = 0; i < 5; i++)
                    if (!state.redSlots[i].isOccupied) return 5 + i;
            }

            return -1;
        }

        public static RemoteSlotData GetSlotByIndex(RoomStateData state, int slotIndex)
        {
            EnsureSlotArrays(state);
            return slotIndex < 5 ? state.blueSlots[slotIndex] : state.redSlots[slotIndex - 5];
        }
    }
}
