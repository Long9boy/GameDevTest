using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace Game.Networking
{
    public enum P2PPacketType : byte
    {
        PunchHello = 1,
        PunchAck = 2,
        Ack = 3,
        Ping = 4,
        Pong = 5,
        ReadyState = 6,
        MatchStartSpawns = 7,
        RoomStatePush = 8,
        EntityState = 10,
        CombatEvent = 11,
        DamageEvent = 12,
        RespawnEvent = 13,
        BannerAndScoreSync = 14
    }

    /// <summary>
    /// Tầng truyền tải UDP P2P trực tiếp tối đa băng thông & độ trễ thấp cho giai đoạn trong trận:
    /// - Hỗ trợ NAT Hole Punching (gửi song song tới Public IP:Port từ STUN, LAN IP:Port và Loopback 127.0.0.1).
    /// - Tự chọn endpoint phản hồi nhanh nhất cho từng peer.
    /// - Kênh Unreliable (snapshot 20Hz độ trễ tối thiểu) + Kênh Reliable có ACK & gửi lại tự động (combat, damage, respawn, banner).
    /// - Luồng nhận chạy nền trên Thread riêng, xả gói tin vào ConcurrentQueue để main thread Unity không bao giờ bị chặn.
    /// </summary>
    public sealed class P2PTransport : IDisposable
    {
        private const byte Magic0 = 0x50; // 'P'
        private const byte Magic1 = 0x32; // '2'
        private const int HeaderSize = 10; // [2 magic][1 type][1 flags][2 seq][4 senderHash]
        private const byte FlagReliable = 1 << 0;

        public sealed class PeerConnection
        {
            public string Uid;
            public uint UidHash;
            public int SlotIndex;
            public readonly List<IPEndPoint> CandidateEndPoints = new List<IPEndPoint>(8);
            public IPEndPoint ActiveEndPoint;
            public bool IsConnected;
            public float LastReceivedTime;
            public float LastPunchSentTime = -10f;
            public float LastPingSentTime = -10f;
            public int RttMs;
            public readonly Dictionary<byte, ushort> LastEntitySeqBySlot = new Dictionary<byte, ushort>(10);
            public readonly HashSet<ushort> ReceivedReliableSeqs = new HashSet<ushort>();
            public readonly Queue<ushort> ReceivedReliableOrder = new Queue<ushort>();
        }

        private sealed class PendingReliable
        {
            public string TargetUid;
            public ushort Seq;
            public byte[] FrameBytes;
            public float NextResendTime;
            public int Attempts;
        }

        private struct IncomingDatagram
        {
            public IPEndPoint Sender;
            public byte[] Bytes;
        }

        private UdpClient udp;
        private Thread receiveThread;
        private volatile bool running;
        private readonly ConcurrentQueue<IncomingDatagram> incomingQueue = new ConcurrentQueue<IncomingDatagram>();
        private readonly Dictionary<string, PeerConnection> peersByUid = new Dictionary<string, PeerConnection>(StringComparer.Ordinal);
        private readonly Dictionary<uint, PeerConnection> peersByHash = new Dictionary<uint, PeerConnection>();
        private readonly Dictionary<string, IPEndPoint> earlyPunchEndPoints = new Dictionary<string, IPEndPoint>(StringComparer.Ordinal);
        private readonly List<PendingReliable> pendingReliables = new List<PendingReliable>(32);

        private string localUid = string.Empty;
        private uint localUidHash;
        private ushort nextReliableSeq = 1;
        private ushort nextUnreliableSeq = 1;
        private int sessionGeneration;

        public bool IsRunning => running && udp != null;
        public string LocalLanIp { get; private set; } = "127.0.0.1";
        public string ExtraLocalIps { get; private set; } = string.Empty;
        public int LocalPort { get; private set; }
        public string PublicIp { get; private set; } = string.Empty;
        public int PublicPort { get; private set; }
        public bool IsStunCompleted { get; private set; }
        public int EndpointVersion { get; private set; }
        public int PeerCount => peersByUid.Count;

        public int ConnectedPeerCount
        {
            get
            {
                int count = 0;
                foreach (PeerConnection peer in peersByUid.Values)
                    if (peer.IsConnected) count++;
                return count;
            }
        }

        public int AverageRttMs
        {
            get
            {
                int total = 0;
                int count = 0;
                foreach (PeerConnection peer in peersByUid.Values)
                {
                    if (peer.IsConnected && peer.RttMs > 0)
                    {
                        total += peer.RttMs;
                        count++;
                    }
                }
                return count > 0 ? total / count : 0;
            }
        }

        public event Action<PeerConnection, P2PPacketType, byte[], int, int> PacketReceived;
        public event Action<PeerConnection> PeerConnected;

        public bool Start(string myUid, int preferredPort = 0)
        {
            Stop();

            localUid = string.IsNullOrEmpty(myUid) ? Guid.NewGuid().ToString("N").Substring(0, 10) : myUid;
            localUidHash = ComputeStableHash(localUid);
            List<string> localIps = StunClient.GetAllLocalIPv4s();
            LocalLanIp = localIps.Count > 0 ? localIps[0] : "127.0.0.1";
            ExtraLocalIps = localIps.Count > 1 ? string.Join(",", localIps.GetRange(1, localIps.Count - 1)) : string.Empty;
            PublicIp = LocalLanIp;
            PublicPort = 0;
            IsStunCompleted = false;
            int myGen = ++sessionGeneration;

            try
            {
                udp = new UdpClient(preferredPort);
                // Tắt ICMP Port Unreachable reset trên Windows (SIO_UDP_CONNRESET = -1744830452)
                try
                {
                    const int SIO_UDP_CONNRESET = -1744830452;
                    udp.Client.IOControl((IOControlCode)SIO_UDP_CONNRESET, new byte[] { 0, 0, 0, 0 }, null);
                }
                catch { }

                if (udp.Client.LocalEndPoint is IPEndPoint bound)
                {
                    LocalPort = bound.Port;
                    PublicPort = bound.Port;
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[P2PTransport] Không mở được cổng UDP: {ex.Message}");
                Stop();
                return false;
            }

            running = true;
            EndpointVersion++;
            UdpClient capturedUdp = udp;

            // Chạy STUN bất đồng bộ trước khi bắt đầu vòng lặp nhận để tìm Public IP:Port trên đúng socket UDP này
            Task.Run(() =>
            {
                try
                {
                    if (running && myGen == sessionGeneration && capturedUdp != null
                        && StunClient.TryDiscoverPublicEndPoint(capturedUdp, out string pubIp, out int pubPort, timeoutMs: 1200))
                    {
                        if (running && myGen == sessionGeneration)
                        {
                            PublicIp = pubIp;
                            PublicPort = pubPort;
                        }
                    }
                    else if (running && myGen == sessionGeneration)
                    {
                        PublicIp = LocalLanIp;
                        PublicPort = LocalPort;
                    }
                }
                catch
                {
                    if (running && myGen == sessionGeneration)
                    {
                        PublicIp = LocalLanIp;
                        PublicPort = LocalPort;
                    }
                }
                finally
                {
                    if (running && myGen == sessionGeneration)
                    {
                        IsStunCompleted = true;
                        EndpointVersion++;
                        StartReceiveLoop();
                    }
                }
            });

            return true;
        }

        /// <summary>Khởi động ngay lập tức không chờ STUN (dùng cho test cục bộ 127.0.0.1).</summary>
        public bool StartImmediateLoopback(string myUid, int preferredPort = 0)
        {
            Stop();
            localUid = string.IsNullOrEmpty(myUid) ? Guid.NewGuid().ToString("N").Substring(0, 10) : myUid;
            localUidHash = ComputeStableHash(localUid);
            LocalLanIp = "127.0.0.1";
            ExtraLocalIps = string.Empty;
            PublicIp = "127.0.0.1";
            IsStunCompleted = true;
            sessionGeneration++;
            EndpointVersion++;

            try
            {
                udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, preferredPort));
                if (udp.Client.LocalEndPoint is IPEndPoint bound)
                {
                    LocalPort = bound.Port;
                    PublicPort = bound.Port;
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[P2PTransport] Không mở được cổng loopback: {ex.Message}");
                Stop();
                return false;
            }

            running = true;
            StartReceiveLoop();
            return true;
        }

        private void StartReceiveLoop()
        {
            if (!running || udp == null || receiveThread != null)
                return;

            receiveThread = new Thread(ReceiveWorker)
            {
                IsBackground = true,
                Name = "P2PTransport_UDP_Recv"
            };
            receiveThread.Start();
        }

        private void ReceiveWorker()
        {
            while (running && udp != null)
            {
                try
                {
                    IPEndPoint remoteEp = new IPEndPoint(IPAddress.Any, 0);
                    byte[] data = udp.Receive(ref remoteEp);
                    if (data != null && data.Length >= HeaderSize && data[0] == Magic0 && data[1] == Magic1)
                    {
                        incomingQueue.Enqueue(new IncomingDatagram { Sender = remoteEp, Bytes = data });
                    }
                }
                catch (SocketException)
                {
                    if (!running) break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch
                {
                    if (!running) break;
                }
            }
        }

        public void RegisterOrUpdatePeer(
            string uid,
            int slotIndex,
            string localIp,
            int localPort,
            string publicIp,
            int publicPort,
            string extraLocalIps = null)
        {
            if (string.IsNullOrEmpty(uid) || uid == localUid)
                return;

            if (!peersByUid.TryGetValue(uid, out PeerConnection peer))
            {
                peer = new PeerConnection
                {
                    Uid = uid,
                    UidHash = ComputeStableHash(uid),
                    SlotIndex = slotIndex
                };
                peersByUid[uid] = peer;
                peersByHash[peer.UidHash] = peer;
            }

            peer.SlotIndex = slotIndex;
            peer.CandidateEndPoints.Clear();
            if (earlyPunchEndPoints.TryGetValue(uid, out IPEndPoint earlyEp) && earlyEp != null)
            {
                TryAddCandidateEndPoint(peer, earlyEp);
            }
            TryAddCandidate(peer, publicIp, publicPort);
            TryAddCandidate(peer, localIp, localPort);
            if (!string.IsNullOrEmpty(extraLocalIps) && localPort > 0)
            {
                string[] extras = extraLocalIps.Split(',');
                for (int i = 0; i < extras.Length; i++)
                    TryAddCandidate(peer, extras[i], localPort);
            }
            // Cho phép test 2 bản chạy trên cùng 1 máy qua loopback
            if (localPort > 0)
                TryAddCandidate(peer, "127.0.0.1", localPort);
        }

        public void RemovePeer(string uid)
        {
            if (string.IsNullOrEmpty(uid)) return;
            if (peersByUid.TryGetValue(uid, out PeerConnection peer))
            {
                peersByUid.Remove(uid);
                peersByHash.Remove(peer.UidHash);
            }
        }

        public void ClearPeers()
        {
            peersByUid.Clear();
            peersByHash.Clear();
            earlyPunchEndPoints.Clear();
            pendingReliables.Clear();
        }

        public PeerConnection GetPeerByUid(string uid)
        {
            if (string.IsNullOrEmpty(uid)) return null;
            return peersByUid.TryGetValue(uid, out PeerConnection p) ? p : null;
        }

        public void SendToPeer(string targetUid, P2PPacketType type, byte[] payload, bool reliable)
        {
            if (!IsRunning || !peersByUid.TryGetValue(targetUid, out PeerConnection peer))
                return;

            ushort seq = reliable ? NextSeq(ref nextReliableSeq) : NextSeq(ref nextUnreliableSeq);
            byte[] frame = BuildFrame(type, reliable, seq, payload);

            SendFrameToPeer(peer, frame);

            if (reliable)
            {
                pendingReliables.Add(new PendingReliable
                {
                    TargetUid = targetUid,
                    Seq = seq,
                    FrameBytes = frame,
                    NextResendTime = Time.realtimeSinceStartup + 0.14f,
                    Attempts = 1
                });
            }
        }

        public void Broadcast(P2PPacketType type, byte[] payload, bool reliable)
        {
            if (!IsRunning || peersByUid.Count == 0)
                return;

            foreach (string uid in peersByUid.Keys)
            {
                SendToPeer(uid, type, payload, reliable);
            }
        }

        public void Poll()
        {
            if (!IsRunning) return;

            float now = Time.realtimeSinceStartup;

            // 1. Xử lý tất cả gói tin đến từ luồng nền
            while (incomingQueue.TryDequeue(out IncomingDatagram dgram))
            {
                ProcessIncoming(dgram, now);
            }

            // Chờ STUN hoàn tất để tránh tranh chấp socket UDP trong lúc khám phá Public IP:Port
            if (!IsStunCompleted)
                return;

            // 2. UDP Hole Punching định kỳ cho các peer chưa kết nối & Ping/tự phục hồi NAT cho peer đã nối
            foreach (PeerConnection peer in peersByUid.Values)
            {
                if (peer.IsConnected && peer.LastReceivedTime > 0f && now - peer.LastReceivedTime >= 4.0f)
                {
                    // Đường truyền im lặng quá 4s (vd: NAT hết hạn sau khi load scene lâu) -> tự động đục lỗ lại
                    peer.IsConnected = false;
                    peer.ActiveEndPoint = null;
                }

                if (!peer.IsConnected)
                {
                    if (now - peer.LastPunchSentTime >= 0.25f)
                    {
                        peer.LastPunchSentTime = now;
                        byte[] hello = BuildFrame(P2PPacketType.PunchHello, false, 0, Encoding.UTF8.GetBytes(localUid));
                        for (int i = 0; i < peer.CandidateEndPoints.Count; i++)
                        {
                            SendRaw(hello, peer.CandidateEndPoints[i]);
                        }
                    }
                }
                else
                {
                    if (now - peer.LastPingSentTime >= 1.0f)
                    {
                        peer.LastPingSentTime = now;
                        byte[] ts = BitConverter.GetBytes(now);
                        byte[] ping = BuildFrame(P2PPacketType.Ping, false, 0, ts);
                        SendFrameToPeer(peer, ping);
                    }
                }
            }

            // 3. Gửi lại các gói Reliable chưa nhận được ACK
            for (int i = pendingReliables.Count - 1; i >= 0; i--)
            {
                PendingReliable item = pendingReliables[i];
                if (now < item.NextResendTime)
                    continue;

                if (item.Attempts >= 12 || !peersByUid.TryGetValue(item.TargetUid, out PeerConnection peer))
                {
                    pendingReliables.RemoveAt(i);
                    continue;
                }

                item.Attempts++;
                item.NextResendTime = now + 0.14f;
                SendFrameToPeer(peer, item.FrameBytes);
            }
        }

        private void ProcessIncoming(IncomingDatagram dgram, float now)
        {
            byte[] data = dgram.Bytes;
            P2PPacketType type = (P2PPacketType)data[2];
            byte flags = data[3];
            ushort seq = (ushort)(data[4] | (data[5] << 8));
            uint senderHash = (uint)(data[6] | (data[7] << 8) | (data[8] << 16) | (data[9] << 24));
            bool isReliable = (flags & FlagReliable) != 0;

            if (!peersByHash.TryGetValue(senderHash, out PeerConnection peer))
            {
                // Nếu là PunchHello từ peer chưa kịp đồng bộ hash -> tìm theo UID trong payload
                if ((type == P2PPacketType.PunchHello || type == P2PPacketType.PunchAck) && data.Length > HeaderSize)
                {
                    string remoteUid = Encoding.UTF8.GetString(data, HeaderSize, data.Length - HeaderSize);
                    if (!string.IsNullOrEmpty(remoteUid) && remoteUid != localUid)
                    {
                        if (!peersByUid.TryGetValue(remoteUid, out peer))
                        {
                            // Lưu tạm endpoint NAT thật của peer vừa punch tới trước khi Firebase poll xong
                            earlyPunchEndPoints[remoteUid] = dgram.Sender;
                        }
                    }
                }
                if (peer == null) return;
            }

            peer.LastReceivedTime = now;
            if (peer.ActiveEndPoint == null || !peer.ActiveEndPoint.Equals(dgram.Sender))
            {
                peer.ActiveEndPoint = dgram.Sender;
            }

            bool newlyConnected = !peer.IsConnected;
            if (type == P2PPacketType.PunchHello)
            {
                peer.IsConnected = true;
                byte[] ackFrame = BuildFrame(P2PPacketType.PunchAck, false, 0, Encoding.UTF8.GetBytes(localUid));
                SendRaw(ackFrame, dgram.Sender);
                if (newlyConnected) PeerConnected?.Invoke(peer);
                return;
            }

            if (type == P2PPacketType.PunchAck)
            {
                peer.IsConnected = true;
                if (newlyConnected) PeerConnected?.Invoke(peer);
                return;
            }

            if (newlyConnected)
            {
                peer.IsConnected = true;
                PeerConnected?.Invoke(peer);
            }

            if (type == P2PPacketType.Ack)
            {
                for (int i = pendingReliables.Count - 1; i >= 0; i--)
                {
                    if (pendingReliables[i].TargetUid == peer.Uid && pendingReliables[i].Seq == seq)
                        pendingReliables.RemoveAt(i);
                }
                return;
            }

            if (type == P2PPacketType.Ping)
            {
                byte[] payload = new byte[Math.Max(0, data.Length - HeaderSize)];
                if (payload.Length > 0) Buffer.BlockCopy(data, HeaderSize, payload, 0, payload.Length);
                SendRaw(BuildFrame(P2PPacketType.Pong, false, 0, payload), dgram.Sender);
                return;
            }

            if (type == P2PPacketType.Pong)
            {
                if (data.Length >= HeaderSize + 4)
                {
                    float sentTime = BitConverter.ToSingle(data, HeaderSize);
                    peer.RttMs = Mathf.Clamp(Mathf.RoundToInt((now - sentTime) * 1000f), 1, 9999);
                }
                return;
            }

            if (isReliable)
            {
                // Gửi ACK ngay lập tức
                SendRaw(BuildFrame(P2PPacketType.Ack, false, seq, null), dgram.Sender);
                if (peer.ReceivedReliableSeqs.Contains(seq))
                    return; // Bỏ qua gói trùng lặp

                peer.ReceivedReliableSeqs.Add(seq);
                peer.ReceivedReliableOrder.Enqueue(seq);
                while (peer.ReceivedReliableOrder.Count > 256)
                {
                    ushort oldest = peer.ReceivedReliableOrder.Dequeue();
                    peer.ReceivedReliableSeqs.Remove(oldest);
                }
            }
            else if (type == P2PPacketType.EntityState && data.Length > HeaderSize)
            {
                // Theo dõi sequence riêng từng slot để gói Bot đến lệch thứ tự không làm rớt gói Player
                byte slotKey = data[HeaderSize];
                if (peer.LastEntitySeqBySlot.TryGetValue(slotKey, out ushort lastSeq) && !IsNewerSequence(seq, lastSeq))
                    return;
                peer.LastEntitySeqBySlot[slotKey] = seq;
            }

            PacketReceived?.Invoke(peer, type, data, HeaderSize, data.Length - HeaderSize);
        }

        private byte[] BuildFrame(P2PPacketType type, bool reliable, ushort seq, byte[] payload)
        {
            int payloadLen = payload != null ? payload.Length : 0;
            byte[] frame = new byte[HeaderSize + payloadLen];
            frame[0] = Magic0;
            frame[1] = Magic1;
            frame[2] = (byte)type;
            frame[3] = reliable ? FlagReliable : (byte)0;
            frame[4] = (byte)(seq & 0xFF);
            frame[5] = (byte)((seq >> 8) & 0xFF);
            frame[6] = (byte)(localUidHash & 0xFF);
            frame[7] = (byte)((localUidHash >> 8) & 0xFF);
            frame[8] = (byte)((localUidHash >> 16) & 0xFF);
            frame[9] = (byte)((localUidHash >> 24) & 0xFF);
            if (payloadLen > 0)
                Buffer.BlockCopy(payload, 0, frame, HeaderSize, payloadLen);
            return frame;
        }

        private void SendFrameToPeer(PeerConnection peer, byte[] frame)
        {
            if (peer.ActiveEndPoint != null)
            {
                SendRaw(frame, peer.ActiveEndPoint);
                return;
            }
            for (int i = 0; i < peer.CandidateEndPoints.Count; i++)
            {
                SendRaw(frame, peer.CandidateEndPoints[i]);
            }
        }

        private void SendRaw(byte[] bytes, IPEndPoint ep)
        {
            if (!running || udp == null || ep == null) return;
            try
            {
                udp.Send(bytes, bytes.Length, ep);
            }
            catch { }
        }

        private static void TryAddCandidate(PeerConnection peer, string ipStr, int port)
        {
            if (string.IsNullOrWhiteSpace(ipStr) || port <= 0 || port > 65535)
                return;
            if (!IPAddress.TryParse(ipStr.Trim(), out IPAddress ip))
                return;
            TryAddCandidateEndPoint(peer, new IPEndPoint(ip, port));
        }

        private static void TryAddCandidateEndPoint(PeerConnection peer, IPEndPoint ep)
        {
            if (peer == null || ep == null || ep.Port <= 0 || ep.Port > 65535)
                return;
            for (int i = 0; i < peer.CandidateEndPoints.Count; i++)
            {
                if (peer.CandidateEndPoints[i].Equals(ep))
                    return;
            }
            peer.CandidateEndPoints.Add(ep);
        }

        private static ushort NextSeq(ref ushort counter)
        {
            ushort val = counter;
            counter = counter == ushort.MaxValue ? (ushort)1 : (ushort)(counter + 1);
            return val;
        }

        private static bool IsNewerSequence(ushort incoming, ushort current)
        {
            return (short)(incoming - current) > 0;
        }

        public static uint ComputeStableHash(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            uint hash = 2166136261u;
            for (int i = 0; i < s.Length; i++)
            {
                hash ^= s[i];
                hash *= 16777619u;
            }
            return hash;
        }

        public void Stop()
        {
            running = false;
            sessionGeneration++;
            try { udp?.Close(); } catch { }
            try { udp?.Dispose(); } catch { }
            udp = null;

            if (receiveThread != null)
            {
                try { receiveThread.Join(150); } catch { }
                receiveThread = null;
            }

            while (incomingQueue.TryDequeue(out _)) { }
            ClearPeers();
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
