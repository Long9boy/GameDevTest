using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace Game.Networking
{
    /// <summary>
    /// Quản lý phòng chờ, chọn tướng và đồng bộ tải trận thông qua Dedicated Server HTTP API (/api/rooms/*).
    /// Mọi thay đổi được Server đẩy tức thì xuống các Client qua WebSocket (PKT_ROOM_STATE_PUSH).
    /// </summary>
    public static class ServerRoomService
    {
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
        public sealed class PeerStatusData
        {
            public string uid = string.Empty;
            public string playerName = string.Empty;
            public int slotIndex = -1;
            public bool isConnected;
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
            public int connectedCount;
            public readonly Dictionary<string, PeerStatusData> peers = new Dictionary<string, PeerStatusData>(StringComparer.Ordinal);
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
                            || (peers.TryGetValue(s.uid, out PeerStatusData p) && p != null && p.isLoaded))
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

        public static IEnumerator CreateRoomRoutine(
            string desiredRoomId,
            ServerAuthService.UserSession host,
            Action<bool, RoomSnapshot, string> onCompleted)
        {
            if (host == null || string.IsNullOrEmpty(host.uid))
            {
                onCompleted?.Invoke(false, null, "Chưa đăng nhập tài khoản.");
                yield break;
            }

            string body =
                $"{{\"roomId\":\"{GameServerConfig.EscapeJson(desiredRoomId ?? string.Empty)}\"," +
                $"\"uid\":\"{GameServerConfig.EscapeJson(host.uid)}\"," +
                $"\"playerName\":\"{GameServerConfig.EscapeJson(host.displayName)}\"}}";

            yield return SendJsonRequest(UnityWebRequest.kHttpVerbPOST, "/api/rooms", body, (ok, resp, err) =>
            {
                if (!ok)
                {
                    onCompleted?.Invoke(false, null, err);
                    return;
                }
                RoomSnapshot snap = ParseWrappedRoomResponse(resp);
                if (snap?.state == null)
                {
                    onCompleted?.Invoke(false, null, "Dữ liệu phòng từ máy chủ không hợp lệ.");
                    return;
                }
                onCompleted?.Invoke(true, snap, string.Empty);
            });
        }

        public static IEnumerator ListActiveRoomsRoutine(Action<bool, List<RoomSnapshot>, string> onCompleted)
        {
            yield return SendJsonRequest(UnityWebRequest.kHttpVerbGET, "/api/rooms", null, (ok, resp, err) =>
            {
                if (!ok)
                {
                    onCompleted?.Invoke(false, null, err);
                    return;
                }

                var list = new List<RoomSnapshot>();
                var top = GameServerConfig.SplitTopLevelJsonObject(resp);
                if (top.TryGetValue("rooms", out string roomsArrJson) && !GameServerConfig.IsNullOrEmptyJson(roomsArrJson))
                {
                    List<string> items = GameServerConfig.SplitTopLevelJsonArray(roomsArrJson);
                    for (int i = 0; i < items.Count; i++)
                    {
                        RoomSnapshot snap = ParseRoomSnapshot(items[i]);
                        if (snap?.state != null)
                            list.Add(snap);
                    }
                }

                onCompleted?.Invoke(true, list, string.Empty);
            });
        }

        public static IEnumerator FetchRoomRoutine(string roomId, Action<bool, RoomSnapshot, string> onCompleted)
        {
            string cleanId = GameServerConfig.SanitizeKey(roomId);
            if (string.IsNullOrEmpty(cleanId))
            {
                onCompleted?.Invoke(false, null, "ID phòng không hợp lệ.");
                yield break;
            }

            yield return SendJsonRequest(UnityWebRequest.kHttpVerbGET, $"/api/rooms/{cleanId}", null, (ok, resp, err) =>
            {
                if (!ok)
                {
                    onCompleted?.Invoke(false, null, err);
                    return;
                }
                RoomSnapshot snap = ParseWrappedRoomResponse(resp);
                if (snap?.state == null)
                {
                    onCompleted?.Invoke(false, null, $"Phòng '{cleanId}' không tồn tại.");
                    return;
                }
                onCompleted?.Invoke(true, snap, string.Empty);
            });
        }

        public static IEnumerator JoinRoomRoutine(
            string roomId,
            ServerAuthService.UserSession player,
            Action<bool, RoomSnapshot, int, string> onCompleted)
        {
            string cleanId = GameServerConfig.SanitizeKey(roomId);
            if (string.IsNullOrEmpty(cleanId) || player == null || string.IsNullOrEmpty(player.uid))
            {
                onCompleted?.Invoke(false, null, -1, "Thiếu ID phòng hoặc thông tin tài khoản.");
                yield break;
            }

            string body =
                $"{{\"uid\":\"{GameServerConfig.EscapeJson(player.uid)}\"," +
                $"\"playerName\":\"{GameServerConfig.EscapeJson(player.displayName)}\"}}";

            yield return SendJsonRequest(UnityWebRequest.kHttpVerbPOST, $"/api/rooms/{cleanId}/join", body, (ok, resp, err) =>
            {
                if (!ok)
                {
                    onCompleted?.Invoke(false, null, -1, err);
                    return;
                }

                var top = GameServerConfig.SplitTopLevelJsonObject(resp);
                int assignedSlot = -1;
                if (top.TryGetValue("slotIndex", out string slotRaw))
                    int.TryParse(slotRaw, out assignedSlot);

                RoomSnapshot snap = top.TryGetValue("room", out string roomJson) ? ParseRoomSnapshot(roomJson) : null;
                if (snap?.state == null)
                {
                    onCompleted?.Invoke(false, null, -1, "Không đọc được dữ liệu phòng từ máy chủ.");
                    return;
                }
                if (assignedSlot < 0)
                    assignedSlot = FindSlotIndexByUid(snap.state, player.uid);

                onCompleted?.Invoke(true, snap, assignedSlot, string.Empty);
            });
        }

        public static IEnumerator MoveSlotRoutine(
            string roomId,
            string uid,
            int targetSlot,
            Action<bool, RoomSnapshot, string> onCompleted = null)
        {
            string cleanId = GameServerConfig.SanitizeKey(roomId);
            if (string.IsNullOrEmpty(cleanId) || string.IsNullOrEmpty(uid))
            {
                onCompleted?.Invoke(false, null, "Thiếu thông tin chuyển ô.");
                yield break;
            }

            string body = $"{{\"uid\":\"{GameServerConfig.EscapeJson(uid)}\",\"targetSlot\":{targetSlot}}}";
            yield return SendJsonRequest(UnityWebRequest.kHttpVerbPOST, $"/api/rooms/{cleanId}/move-slot", body, (ok, resp, err) =>
            {
                onCompleted?.Invoke(ok, ok ? ParseWrappedRoomResponse(resp) : null, err);
            });
        }

        public static IEnumerator UpdateSingleSlotRoutine(
            string roomId,
            int slotIndex,
            RemoteSlotData slot,
            Action<bool, string> onCompleted = null)
        {
            string cleanId = GameServerConfig.SanitizeKey(roomId);
            if (string.IsNullOrEmpty(cleanId) || slotIndex < 0 || slotIndex >= 10 || slot == null)
            {
                onCompleted?.Invoke(false, "Tham số slot không hợp lệ.");
                yield break;
            }

            string body = $"{{\"slotIndex\":{slotIndex},\"slot\":{JsonUtility.ToJson(slot)}}}";
            yield return SendJsonRequest(UnityWebRequest.kHttpVerbPOST, $"/api/rooms/{cleanId}/slot", body, (ok, _, err) =>
            {
                onCompleted?.Invoke(ok, err);
            });
        }

        public static IEnumerator PublishRoomStateRoutine(RoomStateData state, Action<bool, string> onCompleted = null)
        {
            if (state == null || string.IsNullOrEmpty(state.roomId))
            {
                onCompleted?.Invoke(false, "Thiếu thông tin phòng.");
                yield break;
            }

            string cleanId = GameServerConfig.SanitizeKey(state.roomId);
            string body = $"{{\"state\":{JsonUtility.ToJson(state)}}}";
            yield return SendJsonRequest(UnityWebRequest.kHttpVerbPOST, $"/api/rooms/{cleanId}/state", body, (ok, _, err) =>
            {
                onCompleted?.Invoke(ok, err);
            });
        }

        public static IEnumerator MarkPeerLoadedRoutine(string roomId, string uid, Action<bool, string> onCompleted = null)
        {
            string cleanId = GameServerConfig.SanitizeKey(roomId);
            if (string.IsNullOrEmpty(cleanId) || string.IsNullOrEmpty(uid))
            {
                onCompleted?.Invoke(false, "Thiếu roomId/uid.");
                yield break;
            }

            string body = $"{{\"uid\":\"{GameServerConfig.EscapeJson(uid)}\"}}";
            yield return SendJsonRequest(UnityWebRequest.kHttpVerbPOST, $"/api/rooms/{cleanId}/loaded", body, (ok, _, err) =>
            {
                onCompleted?.Invoke(ok, err);
            });
        }

        public static IEnumerator MarkMatchStartedRoutine(string roomId, Action<bool, string> onCompleted = null)
        {
            string cleanId = GameServerConfig.SanitizeKey(roomId);
            if (string.IsNullOrEmpty(cleanId))
            {
                onCompleted?.Invoke(false, "Thiếu roomId.");
                yield break;
            }

            yield return SendJsonRequest(UnityWebRequest.kHttpVerbPOST, $"/api/rooms/{cleanId}/match-started", "{}", (ok, _, err) =>
            {
                onCompleted?.Invoke(ok, err);
            });
        }

        public static IEnumerator LeaveRoomRoutine(string roomId, string uid, Action<bool, string> onCompleted = null)
        {
            string cleanId = GameServerConfig.SanitizeKey(roomId);
            if (string.IsNullOrEmpty(cleanId))
            {
                onCompleted?.Invoke(false, "ID phòng rỗng.");
                yield break;
            }

            string body = $"{{\"uid\":\"{GameServerConfig.EscapeJson(uid ?? string.Empty)}\"}}";
            yield return SendJsonRequest(UnityWebRequest.kHttpVerbPOST, $"/api/rooms/{cleanId}/leave", body, (ok, _, err) =>
            {
                onCompleted?.Invoke(ok, err);
            }, timeoutSeconds: 6);
        }

        public static IEnumerator DeleteRoomRoutine(string roomId, Action<bool, string> onCompleted = null)
        {
            string cleanId = GameServerConfig.SanitizeKey(roomId);
            if (string.IsNullOrEmpty(cleanId))
            {
                onCompleted?.Invoke(false, "ID phòng rỗng.");
                yield break;
            }

            yield return SendJsonRequest(UnityWebRequest.kHttpVerbDELETE, $"/api/rooms/{cleanId}", null, (ok, _, err) =>
            {
                onCompleted?.Invoke(ok, err);
            }, timeoutSeconds: 6);
        }

        private static RoomSnapshot ParseWrappedRoomResponse(string rawJson)
        {
            if (GameServerConfig.IsNullOrEmptyJson(rawJson))
                return null;
            var top = GameServerConfig.SplitTopLevelJsonObject(rawJson);
            if (top.TryGetValue("room", out string roomJson) && !GameServerConfig.IsNullOrEmptyJson(roomJson))
                return ParseRoomSnapshot(roomJson);
            return ParseRoomSnapshot(rawJson);
        }

        public static RoomSnapshot ParseRoomSnapshot(string rawRoomJson)
        {
            if (GameServerConfig.IsNullOrEmptyJson(rawRoomJson))
                return null;

            Dictionary<string, string> top = GameServerConfig.SplitTopLevelJsonObject(rawRoomJson);
            if (!top.TryGetValue("state", out string stateJson) || GameServerConfig.IsNullOrEmptyJson(stateJson))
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

            if (top.TryGetValue("connectedCount", out string connRaw))
                int.TryParse(connRaw, out snap.connectedCount);

            if (top.TryGetValue("peers", out string peersJson) && !GameServerConfig.IsNullOrEmptyJson(peersJson))
            {
                Dictionary<string, string> peerMap = GameServerConfig.SplitTopLevelJsonObject(peersJson);
                foreach (KeyValuePair<string, string> kv in peerMap)
                {
                    if (GameServerConfig.IsNullOrEmptyJson(kv.Value)) continue;
                    try
                    {
                        var peer = JsonUtility.FromJson<PeerStatusData>(kv.Value);
                        if (peer != null)
                        {
                            if (string.IsNullOrEmpty(peer.uid)) peer.uid = kv.Key;
                            snap.peers[peer.uid] = peer;
                        }
                    }
                    catch { }
                }
            }

            if (top.TryGetValue("readyPeers", out string readyJson) && !GameServerConfig.IsNullOrEmptyJson(readyJson))
            {
                Dictionary<string, string> readyMap = GameServerConfig.SplitTopLevelJsonObject(readyJson);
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

        private static IEnumerator SendJsonRequest(
            string method,
            string path,
            string jsonBody,
            Action<bool, string, string> callback,
            int timeoutSeconds = 10)
        {
            string url = GameServerConfig.BuildHttpUrl(path);
            using (var req = new UnityWebRequest(url, method))
            {
                if (!string.IsNullOrEmpty(jsonBody))
                {
                    byte[] bodyBytes = Encoding.UTF8.GetBytes(jsonBody);
                    req.uploadHandler = new UploadHandlerRaw(bodyBytes);
                    req.SetRequestHeader("Content-Type", "application/json; charset=utf-8");
                }
                req.downloadHandler = new DownloadHandlerBuffer();
                req.timeout = timeoutSeconds;
                req.SetRequestHeader("Accept", "application/json");

                yield return req.SendWebRequest();

                string respText = req.downloadHandler != null ? req.downloadHandler.text : string.Empty;
                if (req.result == UnityWebRequest.Result.Success)
                {
                    callback?.Invoke(true, respText, string.Empty);
                }
                else
                {
                    string err = ExtractServerError(respText);
                    if (string.IsNullOrEmpty(err))
                    {
                        err = string.IsNullOrEmpty(req.error)
                            ? $"HTTP {req.responseCode}"
                            : $"Lỗi máy chủ ({GameServerConfig.GetShortServerHostLabel()}): {req.error}";
                    }
                    callback?.Invoke(false, respText, err);
                }
            }
        }

        private static string ExtractServerError(string respJson)
        {
            if (string.IsNullOrWhiteSpace(respJson)) return string.Empty;
            var top = GameServerConfig.SplitTopLevelJsonObject(respJson);
            if (top.TryGetValue("error", out string rawErr))
                return GameServerConfig.UnquoteJsonString(rawErr);
            return string.Empty;
        }
    }
}
