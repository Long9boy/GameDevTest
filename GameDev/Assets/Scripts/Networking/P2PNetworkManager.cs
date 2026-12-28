using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Game.Entity.Player;
using UnityEngine;

namespace Game.Networking
{
    /// <summary>
    /// Điều phối kết nối thời gian thực theo mô hình SERVER - CLIENT (DontDestroyOnLoad):
    /// - Kết nối WebSocket (ws:// hoặc wss://) trực tiếp tới Dedicated Server trên máy chủ Ubuntu.
    /// - KHÔNG còn kết nối P2P UDP / STUN / NAT Hole Punching.
    /// - Trong phòng chờ: nhận đẩy trạng thái phòng tức thì (RoomStatePush) từ Dedicated Server.
    /// - Trong trận: toàn bộ vị trí, trạng thái, đánh thường, dash, sát thương, hồi sinh,
    ///   tiến trình chiếm cờ và điểm số đều đồng bộ qua Dedicated Server với độ trễ thấp (TCP_NODELAY).
    /// </summary>
    [DefaultExecutionOrder(-120)]
    [DisallowMultipleComponent]
    public sealed class P2PNetworkManager : MonoBehaviour
    {
        public static P2PNetworkManager Instance { get; private set; }

        private const float LocalStateSendInterval = 1f / 20f; // 20 Hz cho người chơi local
        private const float BotStateSendInterval = 1f / 15f;   // 15 Hz cho bot (Host mô phỏng -> gửi qua Server)
        private const float BannerSyncInterval = 0.25f;        // 4 Hz đồng bộ cờ & điểm (Host -> Server -> Clients)

        private readonly DedicatedServerClient serverClient = new DedicatedServerClient();
        private readonly Dictionary<int, PlayerEntity> slotToEntity = new Dictionary<int, PlayerEntity>(10);
        private readonly Dictionary<int, P2PRemotePlayerProxy> slotToProxy = new Dictionary<int, P2PRemotePlayerProxy>(10);
        private readonly HashSet<string> loadedPeerUids = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<int, Vector3> receivedInitialSpawns = new Dictionary<int, Vector3>(10);

        private float nextLocalSendTime;
        private float nextBotSendTime;
        private float nextBannerSendTime;
        private bool subscribedDamageEvent;
        private int serverConnectedClientsInRoom;

        public DedicatedServerClient ServerClient => serverClient;
        public bool IsOnlineRoomSession { get; private set; }
        public bool IsOnlineMatchActive { get; private set; }
        public bool IsHost { get; private set; }
        public string RoomId { get; private set; } = string.Empty;
        public string LocalUid { get; private set; } = string.Empty;
        public int LocalSlotIndex { get; private set; } = -1;
        public bool HasReceivedMatchStartPacket { get; private set; }

        public bool IsConnectedToServer => serverClient.IsConnected;
        public int ServerRttMs => serverClient.RttMs;
        public int ConnectedPeerCount => serverClient.IsConnected ? Mathf.Max(0, serverConnectedClientsInRoom - 1) : 0;
        public int ConnectedClientTotal => serverClient.IsConnected ? Mathf.Max(1, serverConnectedClientsInRoom) : 0;
        public int AverageRttMs => serverClient.RttMs;
        public IReadOnlyDictionary<int, Vector3> ReceivedInitialSpawns => receivedInitialSpawns;

        /// <summary>Sự kiện kích hoạt ngay khi Dedicated Server đẩy snapshot phòng mới nhất qua WebSocket.</summary>
        public event Action<ServerRoomService.RoomSnapshot> RoomSnapshotPushed;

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

            var go = new GameObject("DedicatedNetworkManager");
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
            serverClient.PacketReceived += HandlePacketReceived;
            serverClient.RoomStateJsonReceived += HandleRoomStateJsonReceived;
        }

        private void OnDestroy()
        {
            UnsubscribeMatchEvents();
            serverClient.PacketReceived -= HandlePacketReceived;
            serverClient.RoomStateJsonReceived -= HandleRoomStateJsonReceived;
            serverClient.Disconnect();
            if (Instance == this)
                Instance = null;
        }

        private void OnApplicationQuit()
        {
            serverClient.Disconnect();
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
            serverConnectedClientsInRoom = 1;
            loadedPeerUids.Clear();
            receivedInitialSpawns.Clear();
            slotToEntity.Clear();
            slotToProxy.Clear();

            return serverClient.Connect(RoomId, LocalUid, LocalSlotIndex);
        }

        public void UpdateLocalSlotIndex(int newSlotIndex)
        {
            LocalSlotIndex = newSlotIndex;
            serverClient.UpdateSlotIndex(newSlotIndex);
        }

        public void SyncFromRoomSnapshot(ServerRoomService.RoomSnapshot snapshot)
        {
            if (snapshot == null) return;
            serverConnectedClientsInRoom = Mathf.Max(serverClient.IsConnected ? 1 : 0, snapshot.connectedCount);
            if (snapshot.readyPeers != null)
            {
                foreach (var kv in snapshot.readyPeers)
                {
                    if (kv.Value && !string.IsNullOrEmpty(kv.Key))
                        loadedPeerUids.Add(kv.Key);
                }
            }
            if (snapshot.peers != null)
            {
                foreach (var kv in snapshot.peers)
                {
                    if (kv.Value != null && kv.Value.isLoaded && !string.IsNullOrEmpty(kv.Value.uid))
                        loadedPeerUids.Add(kv.Value.uid);
                }
            }
        }

        public void BroadcastLocalLoadedReady()
        {
            if (!IsOnlineRoomSession) return;
            loadedPeerUids.Add(LocalUid);
            byte[] payload = Encoding.UTF8.GetBytes(LocalUid);
            serverClient.SendPacket(P2PPacketType.ReadyState, payload);
        }

        public bool IsPeerReportedLoadedViaServer(string uid)
        {
            return !string.IsNullOrEmpty(uid) && loadedPeerUids.Contains(uid);
        }

        /// <summary>Host gửi bảng vị trí spawn khởi đầu và tín hiệu mở trận lên Dedicated Server để phát tới mọi Client.</summary>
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
                serverClient.SendPacket(P2PPacketType.MatchStartSpawns, ms.ToArray());
            }
        }

        public void RegisterMatchEntity(int slotIndex, PlayerEntity entity, bool isRemoteControlled)
        {
            if (entity == null || slotIndex < 0 || slotIndex >= 10)
                return;

            entity.NetworkSlotIndex = slotIndex;
            entity.IsRemoteNetworkPlayer = isRemoteControlled;
            if (entity.IsLocalPlayer)
                LocalSlotIndex = slotIndex;
            slotToEntity[slotIndex] = entity;

            if (isRemoteControlled)
            {
                P2PRemotePlayerProxy proxy = entity.GetComponent<P2PRemotePlayerProxy>();
                if (proxy == null) proxy = entity.gameObject.AddComponent<P2PRemotePlayerProxy>();
                slotToProxy[slotIndex] = proxy;

                // Tắt AI bot trên Client vì Host mô phỏng bot và phát qua Dedicated Server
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
            Debug.Log($"[NetworkManager] Đã kích hoạt đồng bộ Server - Client WebSocket (Connected={IsConnectedToServer}, ClientsInRoom={ConnectedClientTotal}, Host={IsHost}).");
        }

        public void EndSession()
        {
            UnsubscribeMatchEvents();
            IsOnlineMatchActive = false;
            IsOnlineRoomSession = false;
            HasReceivedMatchStartPacket = false;
            serverConnectedClientsInRoom = 0;
            RoomId = string.Empty;
            slotToEntity.Clear();
            slotToProxy.Clear();
            loadedPeerUids.Clear();
            receivedInitialSpawns.Clear();
            serverClient.Disconnect();
        }

        public void NotifyEntityRespawned(PlayerEntity entity, Vector3 spawnPos)
        {
            if (!IsOnlineMatchActive || entity == null || entity.NetworkSlotIndex < 0)
                return;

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
                serverClient.SendPacket(P2PPacketType.RespawnEvent, ms.ToArray());
            }
        }

        public void BroadcastCombatEvent(int slotIndex, byte eventKind, byte attackIndex = 0)
        {
            if (!IsOnlineMatchActive || slotIndex < 0) return;
            byte[] payload = { (byte)slotIndex, eventKind, attackIndex };
            serverClient.SendPacket(P2PPacketType.CombatEvent, payload);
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
                serverClient.SendPacket(P2PPacketType.DamageEvent, ms.ToArray());
            }
        }

        private void Update()
        {
            if (!IsOnlineRoomSession)
                return;

            serverClient.Poll();

            if (!IsOnlineMatchActive || !serverClient.IsConnected)
                return;

            float now = Time.unscaledTime;

            // 1. Gửi trạng thái người chơi local lên Dedicated Server (20 Hz)
            if (now >= nextLocalSendTime)
            {
                nextLocalSendTime = now + LocalStateSendInterval;
                if (LocalSlotIndex >= 0 && slotToEntity.TryGetValue(LocalSlotIndex, out PlayerEntity localEnt) && localEnt != null)
                {
                    BroadcastEntityState(LocalSlotIndex, localEnt);
                }
            }

            // 2. Host gửi trạng thái các Bot lên Dedicated Server (15 Hz)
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

            // 3. Host đồng bộ trạng thái Cờ & Điểm trận lên Dedicated Server (4 Hz)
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
                serverClient.SendPacket(P2PPacketType.EntityState, ms.ToArray());
            }
        }

        /// <summary>
        /// Gửi gói điểm trận cuối cùng lên Dedicated Server khi trận đấu kết thúc để toàn bộ Client đồng bộ màn hình thắng/MVP.
        /// </summary>
        public void BroadcastFinalScoresReliable()
        {
            if (!IsOnlineMatchActive || !IsHost || !serverClient.IsConnected)
                return;
            BroadcastBannersAndScores();
        }

        private void BroadcastBannersAndScores()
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
                serverClient.SendPacket(P2PPacketType.BannerAndScoreSync, ms.ToArray());
            }
        }

        private void HandleRoomStateJsonReceived(string json)
        {
            ServerRoomService.RoomSnapshot snap = ServerRoomService.ParseRoomSnapshot(json);
            if (snap == null) return;
            SyncFromRoomSnapshot(snap);
            RoomSnapshotPushed?.Invoke(snap);
        }

        private void HandlePacketReceived(P2PPacketType type, byte[] buffer, int offset, int length)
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
                            string uid = Encoding.UTF8.GetString(buffer, offset, length);
                            if (!string.IsNullOrEmpty(uid))
                                loadedPeerUids.Add(uid);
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
                            if (slotIdx == LocalSlotIndex)
                                break;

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
                            if (slotIdx == LocalSlotIndex)
                                break;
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
                                bool prevSubscribed = subscribedDamageEvent;
                                subscribedDamageEvent = false;
                                try
                                {
                                    if (victim.IsLocalPlayer && victim.CurrentHealth > remainingHp)
                                    {
                                        int delta = victim.CurrentHealth - remainingHp;
                                        victim.ApplyDamage(delta, attacker, "Server", PlayerDamageType.True, hitPosition: hitPos);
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
                Debug.LogWarning($"[NetworkManager] Lỗi đọc gói tin {type}: {ex.Message}");
            }
        }
    }
}
