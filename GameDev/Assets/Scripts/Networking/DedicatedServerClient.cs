using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace Game.Networking
{
    /// <summary>
    /// Kết nối WebSocket thời gian thực (ws:// hoặc wss://) theo mô hình Server - Client thuần túy
    /// tới Dedicated Server trên máy chủ Ubuntu (không dùng P2P UDP, không cần NAT Hole Punching / STUN).
    /// Hoạt động xuyên qua HTTPS Reverse Proxy (EXP Cloud), NAT/CGNAT, 4G và tường lửa.
    ///
    /// Định dạng khung nhị phân khớp với server/server.js:
    ///   [1 byte P2PPacketType][payload...]
    /// </summary>
    public sealed class DedicatedServerClient : IDisposable
    {
        private const float PingIntervalSeconds = 2.0f;
        private const int MaxQueuedSendFrames = 96;

        private readonly ConcurrentQueue<byte[]> incomingFrames = new ConcurrentQueue<byte[]>();
        private readonly ConcurrentQueue<byte[]> outgoingFrames = new ConcurrentQueue<byte[]>();
        private SemaphoreSlim sendSignal = new SemaphoreSlim(0);

        private CancellationTokenSource sessionCts;
        private ClientWebSocket activeSocket;
        private int sessionGeneration;

        private volatile bool running;
        private volatile bool connected;
        private volatile int rttMs;
        private volatile string lastError = string.Empty;

        private string currentRoomId = string.Empty;
        private string currentUid = string.Empty;
        private int currentSlotIndex = -1;
        private float nextPingTime;
        private bool lastReportedConnected;

        public bool IsRunning => running;
        public bool IsConnected => connected;
        public int RttMs => rttMs;
        public string LastError => lastError;

        public event Action<P2PPacketType, byte[], int, int> PacketReceived;
        public event Action<string> RoomStateJsonReceived;
        public event Action<bool> ConnectionStateChanged;

        public bool Connect(string roomId, string uid, int slotIndex)
        {
            Disconnect();

            if (string.IsNullOrWhiteSpace(roomId) || string.IsNullOrWhiteSpace(uid))
            {
                lastError = "Thiếu roomId hoặc uid khi kết nối Dedicated Server.";
                return false;
            }

            currentRoomId = roomId.Trim();
            currentUid = uid.Trim();
            currentSlotIndex = slotIndex;
            running = true;
            connected = false;
            lastReportedConnected = false;
            rttMs = 0;
            lastError = string.Empty;
            nextPingTime = 0f;

            var cts = new CancellationTokenSource();
            sessionCts = cts;
            int myGen = Interlocked.Increment(ref sessionGeneration);

            string wsUrl = BuildRoomWebSocketUrl(currentRoomId, currentUid, currentSlotIndex);
            Debug.Log($"[DedicatedServerClient] Đang kết nối WebSocket: {wsUrl}");

            _ = Task.Run(() => RunConnectionLoopAsync(wsUrl, myGen, cts.Token));
            return true;
        }

        public void UpdateSlotIndex(int newSlotIndex)
        {
            currentSlotIndex = newSlotIndex;
        }

        public void Disconnect()
        {
            running = false;
            connected = false;
            Interlocked.Increment(ref sessionGeneration);

            CancellationTokenSource cts = sessionCts;
            sessionCts = null;
            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
                try { cts.Dispose(); } catch { }
            }

            ClientWebSocket ws = activeSocket;
            activeSocket = null;
            if (ws != null)
            {
                try { ws.Abort(); } catch { }
                try { ws.Dispose(); } catch { }
            }

            while (incomingFrames.TryDequeue(out _)) { }
            while (outgoingFrames.TryDequeue(out _)) { }

            // Reset signal cleanly
            var oldSignal = sendSignal;
            sendSignal = new SemaphoreSlim(0);
            try { oldSignal.Dispose(); } catch { }
        }

        public void Dispose()
        {
            Disconnect();
        }

        /// <summary>
        /// Đẩy gói tin nhị phân [1 byte type][payload] vào hàng đợi gửi nền (không bao giờ chặn main thread Unity).
        /// </summary>
        public void SendPacket(P2PPacketType type, byte[] payload)
        {
            if (!running) return;

            int payloadLen = payload != null ? payload.Length : 0;
            byte[] frame = new byte[1 + payloadLen];
            frame[0] = (byte)type;
            if (payloadLen > 0)
                Buffer.BlockCopy(payload, 0, frame, 1, payloadLen);

            // Nếu hàng đợi quá tải, chỉ bỏ qua các gói EntityState cũ để tránh lag tích tụ
            if (outgoingFrames.Count >= MaxQueuedSendFrames)
            {
                if (type == P2PPacketType.EntityState)
                    return;
                outgoingFrames.TryDequeue(out _);
            }

            outgoingFrames.Enqueue(frame);
            try
            {
                sendSignal.Release();
            }
            catch { }
        }

        /// <summary>
        /// Gọi từ main thread Unity (Update) để xả toàn bộ gói tin đã nhận từ Dedicated Server và đo Ping (RTT).
        /// </summary>
        public void Poll()
        {
            if (!running) return;

            bool isNowConnected = connected;
            if (isNowConnected != lastReportedConnected)
            {
                lastReportedConnected = isNowConnected;
                ConnectionStateChanged?.Invoke(isNowConnected);
            }

            // Gửi Ping định kỳ 2s để đo chính xác độ trễ tới Dedicated Server
            if (isNowConnected && Time.unscaledTime >= nextPingTime)
            {
                nextPingTime = Time.unscaledTime + PingIntervalSeconds;
                byte[] tsBytes = BitConverter.GetBytes(Time.realtimeSinceStartup);
                SendPacket(P2PPacketType.Ping, tsBytes);
            }

            int processed = 0;
            while (processed < 256 && incomingFrames.TryDequeue(out byte[] frame))
            {
                processed++;
                if (frame == null || frame.Length < 1)
                    continue;

                P2PPacketType type = (P2PPacketType)frame[0];
                int payloadLen = frame.Length - 1;

                if (type == P2PPacketType.Pong)
                {
                    if (payloadLen >= 4)
                    {
                        float sentAt = BitConverter.ToSingle(frame, 1);
                        int measured = Mathf.RoundToInt(Mathf.Max(0f, (Time.realtimeSinceStartup - sentAt) * 1000f));
                        rttMs = rttMs <= 0 ? measured : Mathf.RoundToInt(Mathf.Lerp(rttMs, measured, 0.35f));
                    }
                    continue;
                }

                if (type == P2PPacketType.RoomStatePush)
                {
                    if (payloadLen > 0)
                    {
                        string json = Encoding.UTF8.GetString(frame, 1, payloadLen);
                        RoomStateJsonReceived?.Invoke(json);
                    }
                    continue;
                }

                PacketReceived?.Invoke(type, frame, 1, payloadLen);
            }
        }

        private static string BuildRoomWebSocketUrl(string roomId, string uid, int slotIndex)
        {
            string wsBase = GameServerConfig.WebSocketUrl;
            string r = Uri.EscapeDataString(roomId);
            string u = Uri.EscapeDataString(uid);
            return $"{wsBase}?roomId={r}&uid={u}&slot={slotIndex}";
        }

        private async Task RunConnectionLoopAsync(string wsUrl, int myGen, CancellationToken ct)
        {
            int reconnectDelayMs = 1200;

            while (!ct.IsCancellationRequested && Volatile.Read(ref sessionGeneration) == myGen)
            {
                ClientWebSocket ws = null;
                CancellationTokenSource connCts = null;
                try
                {
                    ws = new ClientWebSocket();
                    ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);
                    activeSocket = ws;

                    using (var connectTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                    {
                        connectTimeoutCts.CancelAfter(TimeSpan.FromSeconds(8));
                        await ws.ConnectAsync(new Uri(wsUrl), connectTimeoutCts.Token).ConfigureAwait(false);
                    }

                    if (ct.IsCancellationRequested || Volatile.Read(ref sessionGeneration) != myGen)
                        break;

                    connected = true;
                    lastError = string.Empty;
                    reconnectDelayMs = 1200;
                    Debug.Log($"[DedicatedServerClient] Đã kết nối WebSocket thành công tới phòng #{currentRoomId}.");

                    connCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    Task sendTask = SendLoopAsync(ws, connCts.Token);
                    Task recvTask = ReceiveLoopAsync(ws, connCts.Token);

                    await Task.WhenAny(sendTask, recvTask).ConfigureAwait(false);
                    connCts.Cancel();
                    try { await Task.WhenAll(sendTask, recvTask).ConfigureAwait(false); } catch { }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    lastError = ex.Message;
                    if (!ct.IsCancellationRequested)
                    {
                        Debug.LogWarning($"[DedicatedServerClient] Mất kết nối WebSocket ({ex.Message}). Thử kết nối lại sau {reconnectDelayMs}ms...");
                    }
                }
                finally
                {
                    connected = false;
                    if (connCts != null)
                    {
                        try { connCts.Dispose(); } catch { }
                    }
                    if (ws != null)
                    {
                        if (ReferenceEquals(activeSocket, ws))
                            activeSocket = null;
                        try { ws.Abort(); } catch { }
                        try { ws.Dispose(); } catch { }
                    }
                }

                if (ct.IsCancellationRequested || Volatile.Read(ref sessionGeneration) != myGen)
                    break;

                // Nếu slot đã thay đổi trong lúc chờ, cập nhật URL reconnect mới nhất
                wsUrl = BuildRoomWebSocketUrl(currentRoomId, currentUid, currentSlotIndex);
                try
                {
                    await Task.Delay(reconnectDelayMs, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                reconnectDelayMs = Math.Min(3500, reconnectDelayMs + 500);
            }
        }

        private async Task SendLoopAsync(ClientWebSocket ws, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                if (!outgoingFrames.TryDequeue(out byte[] frame))
                {
                    await sendSignal.WaitAsync(250, ct).ConfigureAwait(false);
                    continue;
                }

                if (frame == null || frame.Length == 0)
                    continue;

                await ws.SendAsync(
                    new ArraySegment<byte>(frame),
                    WebSocketMessageType.Binary,
                    endOfMessage: true,
                    ct).ConfigureAwait(false);
            }
        }

        private async Task ReceiveLoopAsync(ClientWebSocket ws, CancellationToken ct)
        {
            byte[] recvBuf = new byte[16384];
            using (var ms = new MemoryStream(16384))
            {
                while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
                {
                    ms.SetLength(0);
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await ws.ReceiveAsync(new ArraySegment<byte>(recvBuf), ct).ConfigureAwait(false);
                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            return;
                        }
                        if (result.Count > 0)
                        {
                            ms.Write(recvBuf, 0, result.Count);
                        }
                    }
                    while (!result.EndOfMessage);

                    if (result.MessageType == WebSocketMessageType.Binary && ms.Length > 0)
                    {
                        incomingFrames.Enqueue(ms.ToArray());
                    }
                }
            }
        }
    }
}
