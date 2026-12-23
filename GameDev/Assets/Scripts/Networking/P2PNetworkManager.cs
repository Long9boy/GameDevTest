using System;
using System.Collections.Generic;
using System.IO;
using Game.Entity.Player;
using UnityEngine;

namespace Game.Networking
{
    /// <summary>
    /// Điều phối kết nối P2P trực tiếp trong suốt trận đấu (DontDestroyOnLoad):
    /// - Nhận danh sách peer từ LobbyManager (lấy qua Firebase lúc kiểm tra phòng).
    /// - Thiết lập kết nối UDP P2P trực tiếp (NAT Hole Punching / LAN / Loopback) ngay từ giai đoạn phòng chờ & tải trận.
    /// - Trong trận: KHÔNG gọi Firebase — toàn bộ vị trí, trạng thái, đánh thường, dash, sát thương, hồi sinh,
    ///   tiến trình chiếm cờ và điểm số được đồng bộ trực tiếp qua P2P UDP để đạt đường truyền tối đa.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class P2PNetworkManager : MonoBehaviour
    {
        public static P2PNetworkManager Instance { get; private set; }

        private const float LocalStateSendInterval = 1f / 20f; // 20 Hz cho người chơi local
        private const float BotStateSendInterval = 1f / 15f;   // 15 Hz cho bot (chỉ Host gửi)
        private const float BannerSyncInterval = 0.25f;        // 4 Hz đồng bộ cờ & điểm (Host)

        private readonly P2PTransport transport = new P2PTransport();
        private readonly Dictionary<int, PlayerEntity> slotToEntity = new Dictionary<int, PlayerEntity>(10);
        private readonly Dictionary<int, P2PRemotePlayerProxy> slotToProxy = new Dictionary<int, P2PRemotePlayerProxy>(10);
        private readonly HashSet<string> p2pLoadedPeerUids = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<int, Vector3> receivedInitialSpawns = new Dictionary<int, Vector3>(10);

        private float nextLocalSendTime;
        private float nextBotSendTime;
        private float nextBannerSendTime;
        private bool subscribedDamageEvent;

        public P2PTransport Transport => transport;
        public bool IsOnlineRoomSession { get; private set; }
        public bool IsOnlineMatchActive { get; private set; }
        public bool IsHost { get; private set; }
        public string RoomId { get; private set; } = string.Empty;
        public string LocalUid { get; private set; } = string.Empty;
        public int LocalSlotIndex { get; private set; } = -1;
        public bool HasReceivedMatchStartPacket { get; private set; }
        public int ConnectedPeerCount => transport.ConnectedPeerCount;
        public int AverageRttMs => transport.AverageRttMs;
        public IReadOnlyDictionary<int, Vector3> ReceivedInitialSpawns => receivedInitialSpawns;

        public static P2PNetworkManager EnsureInstance()
        {
            if (Instance != null)
                return Instance;

            P2PNetworkManager existing = FindAnyObjectByType<P2PNetworkManager>();
            if (existing != null)
            {
                Instance = existing;
                return existing;
            }

            var go = new GameObject("P2PNetworkManager");
            return go.AddComponent<P2PNetworkManager>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            transport.PacketReceived += HandlePacketReceived;
        }

        private void OnDestroy()
        {
            UnsubscribeMatchEvents();
            transport.PacketReceived -= HandlePacketReceived;
            transport.Stop();
            if (Instance == this)
                Instance = null;
        }

        private void OnApplicationQuit()
        {
            transport.Stop();
        }

        public bool BeginRoomSession(string roomId, string uid, bool isHost, int localSlotIndex)
        {
            RoomId = roomId ?? string.Empty;
            LocalUid = uid ?? string.Empty;
            IsHost = isHost;
            LocalSlotIndex = localSlotIndex;
            IsOnlineRoomSession = true;
            IsOnlineMatchActive = false;
            HasReceivedMatchStartPacket = false;
            p2pLoadedPeerUids.Clear();
            receivedInitialSpawns.Clear();
            slotToEntity.Clear();
            slotToProxy.Clear();

            return transport.Start(LocalUid);
        }

        public void UpdateLocalSlotIndex(int newSlotIndex)
        {
            LocalSlotIndex = newSlotIndex;
        }

        public FirebaseRoomService.PeerEndpointData BuildLocalEndpointData(string displayName, bool isLoaded = false)
        {
            return new FirebaseRoomService.PeerEndpointData
            {
                uid = LocalUid,
                playerName = displayName ?? string.Empty,
                slotIndex = LocalSlotIndex,
                localIp = transport.LocalLanIp,
                localPort = transport.LocalPort,
                publicIp = string.IsNullOrEmpty(transport.PublicIp) ? transport.LocalLanIp : transport.PublicIp,
                publicPort = transport.PublicPort > 0 ? transport.PublicPort : transport.LocalPort,
                isLoaded = isLoaded,
                updatedAt = FirebaseRestClient.UtcNowMs()
            };
        }

        public void SyncPeersFromRoomSnapshot(FirebaseRoomService.RoomSnapshot snapshot)
        {
            if (snapshot == null || snapshot.peers == null)
                return;

            foreach (KeyValuePair<string, FirebaseRoomService.PeerEndpointData> kv in snapshot.peers)
            {
                FirebaseRoomService.PeerEndpointData p = kv.Value;
                if (p == null || string.IsNullOrEmpty(p.uid) || p.uid == LocalUid)
                    continue;
                transport.RegisterOrUpdatePeer(p.uid, p.slotIndex, p.localIp, p.localPort, p.publicIp, p.publicPort);
                if (p.isLoaded)
                    p2pLoadedPeerUids.Add(p.uid);
            }
        }

        public void BroadcastLocalLoadedReady()
        {
            if (!IsOnlineRoomSession) return;
            p2pLoadedPeerUids.Add(LocalUid);
            byte[] payload = System.Text.Encoding.UTF8.GetBytes(LocalUid);
            transport.Broadcast(P2PPacketType.ReadyState, payload, reliable: true);
        }

        public bool IsPeerReportedLoadedViaP2P(string uid)
        {
            return !string.IsNullOrEmpty(uid) && p2pLoadedPeerUids.Contains(uid);
        }

        /// <summary>Host gửi bảng vị trí spawn khởi đầu và tín hiệu mở trận trực tiếp qua P2P cho mọi peer.</summary>
        public void BroadcastMatchStartSpawns(Dictionary<int, Vector3> slotSpawns)
        {
            if (!IsOnlineRoomSession || slotSpawns == null) return;
            using (var ms = new MemoryStream(128))
            using (var bw = new BinaryWriter(ms))
            {
                bw.Write((byte)slotSpawns.Count);
                foreach (KeyValuePair<int, Vector3> kv in slotSpawns)
                {
                    bw.Write((byte)kv.Key);
                    bw.Write(kv.Value.x);
                    bw.Write(kv.Value.y);
                    bw.Write(kv.Value.z);
                }
                transport.Broadcast(P2PPacketType.MatchStartSpawns, ms.ToArray(), reliable: true);
            }
        }

        public void RegisterMatchEntity(int slotIndex, PlayerEntity entity, bool isRemoteControlled)
        {
            if (entity == null || slotIndex < 0 || slotIndex >= 10)
                return;

            entity.NetworkSlotIndex = slotIndex;
            entity.IsRemoteNetworkPlayer = isRemoteControlled;
            slotToEntity[slotIndex] = entity;

            if (isRemoteControlled)
            {
                P2PRemotePlayerProxy proxy = entity.GetComponent<P2PRemotePlayerProxy>();
                if (proxy == null) proxy = entity.gameObject.AddComponent<P2PRemotePlayerProxy>();
                slotToProxy[slotIndex] = proxy;

                // Tắt AI bot trên Client vì Host mô phỏng bot và đẩy trạng thái qua P2P
                var botAI = entity.GetComponent<Game.AI.BotAIController>();
                if (botAI != null) botAI.enabled = false;
            }
        }

        public void BeginActiveMatchSync()
        {
            if (!IsOnlineRoomSession)
                return;

            IsOnlineMatchActive = true;
            SubscribeMatchEvents();
            Debug.Log($"[P2PNetworkManager] Đã chuyển sang chế độ P2P trực tiếp trong trận (Peers kết nối: {ConnectedPeerCount}/{transport.PeerCount}, Host={IsHost}).");
        }

        public void EndSession()
        {
            UnsubscribeMatchEvents();
            IsOnlineMatchActive = false;
            IsOnlineRoomSession = false;
            HasReceivedMatchStartPacket = false;
            RoomId = string.Empty;
            slotToEntity.Clear();
            slotToProxy.Clear();
            p2pLoadedPeerUids.Clear();
            receivedInitialSpawns.Clear();
            transport.Stop();
        }

        public void NotifyEntityRespawned(PlayerEntity entity, Vector3 spawnPos)
        {
            if (!IsOnlineMatchActive || entity == null || entity.NetworkSlotIndex < 0)
                return;

            // Chỉ chủ sở hữu local (hoặc Host đối với bot) mới phát sóng gói RespawnEvent
            bool iOwnThisEntity = entity.IsLocalPlayer || (IsHost && !entity.IsRemoteNetworkPlayer);
            if (!iOwnThisEntity) return;

            using (var ms = new MemoryStream(20))
            using (var bw = new BinaryWriter(ms))
            {
                bw.Write((byte)entity.NetworkSlotIndex);
                bw.Write(spawnPos.x);
                bw.Write(spawnPos.y);
                bw.Write(spawnPos.z);
                bw.Write((ushort)entity.DeathCount);
                transport.Broadcast(P2PPacketType.RespawnEvent, ms.ToArray(), reliable: true);
            }
        }

        public void BroadcastCombatEvent(int slotIndex, byte eventKind, byte attackIndex = 0)
        {
            if (!IsOnlineMatchActive || slotIndex < 0) return;
            byte[] payload = { (byte)slotIndex, eventKind, attackIndex };
            transport.Broadcast(P2PPacketType.CombatEvent, payload, reliable: true);
        }

        private void SubscribeMatchEvents()
        {
            if (subscribedDamageEvent) return;
            subscribedDamageEvent = true;
            PlayerEntity.AnyDamaged += HandleAnyEntityDamaged;
        }

        private void UnsubscribeMatchEvents()
        {
            if (!subscribedDamageEvent) return;
            subscribedDamageEvent = false;
            PlayerEntity.AnyDamaged -= HandleAnyEntityDamaged;
        }

        private void HandleAnyEntityDamaged(PlayerEntity victim, PlayerDamage damage, int appliedDamage)
        {
            if (!IsOnlineMatchActive || victim == null || appliedDamage <= 0 || victim.NetworkSlotIndex < 0)
                return;

            // Nếu nguồn sát thương thuộc quyền mô phỏng của máy này -> phát DamageEvent qua P2P
            PlayerEntity attacker = damage.Source;
            bool shouldBroadcast = (attacker != null && attacker.IsLocalPlayer)
                || (IsHost && (attacker == null || !attacker.IsRemoteNetworkPlayer));
            if (!shouldBroadcast) return;

            using (var ms = new MemoryStream(28))
            using (var bw = new BinaryWriter(ms))
            {
                bw.Write((byte)(attacker != null && attacker.NetworkSlotIndex >= 0 ? attacker.NetworkSlotIndex : 255));
                bw.Write((byte)victim.NetworkSlotIndex);
                bw.Write(appliedDamage);
                bw.Write(victim.CurrentHealth);
                bw.Write((byte)damage.Type);
                bw.Write(damage.HasHitPosition ? damage.HitPosition.x : victim.transform.position.x);
                bw.Write(damage.HasHitPosition ? damage.HitPosition.y : victim.transform.position.y);
                bw.Write(damage.HasHitPosition ? damage.HitPosition.z : victim.transform.position.z);
                transport.Broadcast(P2PPacketType.DamageEvent, ms.ToArray(), reliable: true);
            }
        }

        private void Update()
        {
            if (!IsOnlineRoomSession)
                return;

            transport.Poll();

            if (!IsOnlineMatchActive || transport.PeerCount == 0)
                return;

            float now = Time.unscaledTime;

            // 1. Gửi trạng thái người chơi local (20 Hz)
            if (now >= nextLocalSendTime)
            {
                nextLocalSendTime = now + LocalStateSendInterval;
                if (LocalSlotIndex >= 0 && slotToEntity.TryGetValue(LocalSlotIndex, out PlayerEntity localEnt) && localEnt != null)
                {
                    BroadcastEntityState(LocalSlotIndex, localEnt);
                }
            }

            // 2. Host gửi trạng thái các Bot (15 Hz)
            if (IsHost && now >= nextBotSendTime)
            {
                nextBotSendTime = now + BotStateSendInterval;
                foreach (KeyValuePair<int, PlayerEntity> kv in slotToEntity)
                {
                    PlayerEntity e = kv.Value;
                    if (e == null || e.IsLocalPlayer || e.IsRemoteNetworkPlayer) continue;
                    BroadcastEntityState(kv.Key, e);
                }
            }

            // 3. Host đồng bộ trạng thái Cờ & Điểm trận (4 Hz)
            if (IsHost && now >= nextBannerSendTime)
            {
                nextBannerSendTime = now + BannerSyncInterval;
                BroadcastBannersAndScores();
            }
        }

        private void BroadcastEntityState(int slotIndex, PlayerEntity entity)
        {
            HsinMovement hsin = entity.GetComponent<HsinMovement>();
            IChampionLifecycleDriver championDriver = hsin == null ? entity.GetComponent<IChampionLifecycleDriver>() : null;
            IBotLocomotionDriver locoDriver = hsin == null ? entity.GetComponent<IBotLocomotionDriver>() : null;
            PlayerStamina stamina = entity.GetComponent<PlayerStamina>();
            CharacterController cc = entity.GetComponent<CharacterController>();

            Vector3 pos = entity.transform.position;
            float yaw = entity.transform.eulerAngles.y;
            Vector3 vel = entity.PlanarVelocity;
            byte gait = hsin != null
                ? (byte)hsin.CurrentGait
                : (championDriver != null ? championDriver.CurrentNetworkGait : (byte)(vel.sqrMagnitude > 0.1f ? 2 : 0));

            byte flags = 0;
            bool swimming = (hsin != null && hsin.IsSwimming) || (locoDriver != null && locoDriver.IsBotSwimming);
            bool grounded = hsin != null
                ? !hsin.IsSwimming && (cc == null || cc.isGrounded)
                : (!swimming && (championDriver != null ? championDriver.IsNetworkGrounded : (cc == null || cc.isGrounded)));
            if (grounded) flags |= 1 << 0;
            if (swimming) flags |= 1 << 1;
            if ((stamina != null && stamina.IsDashing) || (championDriver != null && championDriver.IsNetworkDashing)) flags |= 1 << 2;
            if (hsin != null && hsin.isFoxForm) flags |= 1 << 3;
            if (!entity.IsAlive) flags |= 1 << 4;
            if (entity.IsSpawnHidden) flags |= 1 << 5;

            using (var ms = new MemoryStream(32))
            using (var bw = new BinaryWriter(ms))
            {
                bw.Write((byte)slotIndex);
                bw.Write(pos.x);
                bw.Write(pos.y);
                bw.Write(pos.z);
                bw.Write(yaw);
                bw.Write(vel.x);
                bw.Write(vel.z);
                bw.Write(gait);
                bw.Write(flags);
                transport.Broadcast(P2PPacketType.EntityState, ms.ToArray(), reliable: false);
            }
        }

        /// <summary>
        /// Gửi gói điểm trận cuối cùng qua kênh Reliable khi trận đấu kết thúc để toàn bộ Client đồng bộ màn hình thắng/MVP.
        /// </summary>
        public void BroadcastFinalScoresReliable()
        {
            if (!IsOnlineMatchActive || !IsHost || transport == null || transport.PeerCount == 0)
                return;
            BroadcastBannersAndScores(reliable: true);
        }

        private void BroadcastBannersAndScores(bool reliable = false)
        {
            if (MatchManager.Instance == null) return;
            IReadOnlyList<BannerCapturePoint> banners = MatchManager.Instance.ManagedBanners;
            int count = Mathf.Min(16, banners != null ? banners.Count : 0);

            using (var ms = new MemoryStream(16 + count * 6))
            using (var bw = new BinaryWriter(ms))
            {
                bw.Write(MatchManager.Instance.blueScore);
                bw.Write(MatchManager.Instance.redScore);
                bw.Write((byte)count);
                for (int i = 0; i < count; i++)
                {
                    BannerCapturePoint b = banners[i];
                    bw.Write((byte)(b != null ? b.ownerTeam : BannerCapturePoint.Team.Neutral));
                    bw.Write(b != null ? b.SignedCaptureValue : 0f);
                }
                transport.Broadcast(P2PPacketType.BannerAndScoreSync, ms.ToArray(), reliable: reliable);
            }
        }

        private void HandlePacketReceived(P2PTransport.PeerConnection peer, P2PPacketType type, byte[] buffer, int offset, int length)
        {
            if (length <= 0) return;

            try
            {
                using (var ms = new MemoryStream(buffer, offset, length, writable: false))
                using (var br = new BinaryReader(ms))
                {
                    switch (type)
                    {
                        case P2PPacketType.ReadyState:
                        {
                            string uid = System.Text.Encoding.UTF8.GetString(buffer, offset, length);
                            if (!string.IsNullOrEmpty(uid))
                                p2pLoadedPeerUids.Add(uid);
                            break;
                        }
                        case P2PPacketType.MatchStartSpawns:
                        {
                            byte count = br.ReadByte();
                            for (int i = 0; i < count; i++)
                            {
                                int slotIdx = br.ReadByte();
                                float x = br.ReadSingle();
                                float y = br.ReadSingle();
                                float z = br.ReadSingle();
                                receivedInitialSpawns[slotIdx] = new Vector3(x, y, z);
                            }
                            HasReceivedMatchStartPacket = true;
                            break;
                        }
                        case P2PPacketType.EntityState:
                        {
                            int slotIdx = br.ReadByte();
                            Vector3 pos = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                            float yaw = br.ReadSingle();
                            Vector3 vel = new Vector3(br.ReadSingle(), 0f, br.ReadSingle());
                            byte gait = br.ReadByte();
                            byte flags = br.ReadByte();

                            if (slotToProxy.TryGetValue(slotIdx, out P2PRemotePlayerProxy proxy) && proxy != null)
                            {
                                proxy.ApplySnapshot(
                                    pos,
                                    yaw,
                                    vel,
                                    gait,
                                    grounded: (flags & (1 << 0)) != 0,
                                    swimming: (flags & (1 << 1)) != 0,
                                    dashing: (flags & (1 << 2)) != 0,
                                    foxForm: (flags & (1 << 3)) != 0,
                                    isDead: (flags & (1 << 4)) != 0,
                                    spawnHidden: (flags & (1 << 5)) != 0);
                            }
                            break;
                        }
                        case P2PPacketType.CombatEvent:
                        {
                            int slotIdx = br.ReadByte();
                            byte eventKind = br.ReadByte();
                            byte attackIdx = br.ReadByte();
                            if (slotToProxy.TryGetValue(slotIdx, out P2PRemotePlayerProxy proxy) && proxy != null)
                            {
                                proxy.TriggerRemoteCombatAnimation(eventKind, attackIdx);
                            }
                            break;
                        }
                        case P2PPacketType.DamageEvent:
                        {
                            int attackerSlot = br.ReadByte();
                            int victimSlot = br.ReadByte();
                            int appliedDmg = br.ReadInt32();
                            int remainingHp = br.ReadInt32();
                            PlayerDamageType dmgType = (PlayerDamageType)br.ReadByte();
                            Vector3 hitPos = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());

                            if (slotToEntity.TryGetValue(victimSlot, out PlayerEntity victim) && victim != null)
                            {
                                slotToEntity.TryGetValue(attackerSlot, out PlayerEntity attacker);
                                // Đồng bộ HP trực tiếp từ gói P2P mà không phát lặp lại
                                bool prevSubscribed = subscribedDamageEvent;
                                subscribedDamageEvent = false;
                                try
                                {
                                    if (victim.IsLocalPlayer && victim.CurrentHealth > remainingHp)
                                    {
                                        int delta = victim.CurrentHealth - remainingHp;
                                        victim.ApplyDamage(delta, attacker, "P2P", PlayerDamageType.True, hitPosition: hitPos);
                                    }
                                    else
                                    {
                                        victim.SetHealth(remainingHp, allowRevive: false);
                                        victim.MarkInCombat();
                                        if (attacker != null && attacker != victim)
                                            attacker.MarkInCombat();
                                    }
                                }
                                finally
                                {
                                    subscribedDamageEvent = prevSubscribed;
                                }
                            }
                            break;
                        }
                        case P2PPacketType.RespawnEvent:
                        {
                            int slotIdx = br.ReadByte();
                            Vector3 spawnPos = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                            ushort deathCount = br.ReadUInt16();

                            if (slotToEntity.TryGetValue(slotIdx, out PlayerEntity entity) && entity != null && !entity.IsLocalPlayer)
                            {
                                entity.DeathCount = deathCount;
                                var respawnCtrl = MatchManager.Instance != null ? MatchManager.Instance.RespawnController : null;
                                if (respawnCtrl != null)
                                    respawnCtrl.ExecuteReviveAndDropIn(entity, spawnPos);
                            }
                            break;
                        }
                        case P2PPacketType.BannerAndScoreSync:
                        {
                            if (IsHost || MatchManager.Instance == null) break;
                            int blueScore = br.ReadInt32();
                            int redScore = br.ReadInt32();
                            byte count = br.ReadByte();
                            MatchManager.Instance.ApplyNetworkScoreSync(blueScore, redScore);
                            IReadOnlyList<BannerCapturePoint> banners = MatchManager.Instance.ManagedBanners;
                            for (int i = 0; i < count; i++)
                            {
                                BannerCapturePoint.Team owner = (BannerCapturePoint.Team)br.ReadByte();
                                float signedVal = br.ReadSingle();
                                if (banners != null && i < banners.Count && banners[i] != null)
                                {
                                    banners[i].ApplyNetworkState(owner, signedVal);
                                }
                            }
                            break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[P2PNetworkManager] Lỗi đọc gói tin {type}: {ex.Message}");
            }
        }
    }
}
