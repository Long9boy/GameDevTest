using System;
using System.Net;
using System.Net.Sockets;

namespace Game.Networking
{
    /// <summary>
    /// Client STUN nhẹ chuẩn RFC 5389 chạy trực tiếp trên đúng UdpClient của P2PTransport
    /// để tìm địa chỉ IP công khai + cổng NAT đã ánh xạ (UDP Hole Punching) và địa chỉ LAN nội bộ.
    /// </summary>
    public static class StunClient
    {
        private const uint MagicCookie = 0x2112A442;
        private const ushort BindingRequestType = 0x0001;
        private const ushort BindingSuccessResponseType = 0x0101;
        private const ushort AttrMappedAddress = 0x0001;
        private const ushort AttrXorMappedAddress = 0x0020;

        private static readonly (string host, int port)[] StunServers =
        {
            ("stun.l.google.com", 19302),
            ("stun1.l.google.com", 19302),
            ("stun.cloudflare.com", 3478)
        };

        public static string GetLocalLanIPv4()
        {
            try
            {
                using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0))
                {
                    socket.Connect("8.8.8.8", 65530);
                    if (socket.LocalEndPoint is IPEndPoint ep)
                        return ep.Address.ToString();
                }
            }
            catch { }

            try
            {
                IPHostEntry host = Dns.GetHostEntry(Dns.GetHostName());
                for (int i = 0; i < host.AddressList.Length; i++)
                {
                    IPAddress ip = host.AddressList[i];
                    if (ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                        return ip.ToString();
                }
            }
            catch { }

            return "127.0.0.1";
        }

        /// <summary>
        /// Gửi STUN Binding Request trên đúng socket P2P (trước khi vòng lặp nhận chạy)
        /// để lấy publicIp:publicPort cho NAT Traversal.
        /// </summary>
        public static bool TryDiscoverPublicEndPoint(UdpClient udp, out string publicIp, out int publicPort, int timeoutMs = 1200)
        {
            publicIp = string.Empty;
            publicPort = 0;
            if (udp == null) return false;

            int savedTimeout = udp.Client.ReceiveTimeout;
            try
            {
                udp.Client.ReceiveTimeout = timeoutMs;
                byte[] txId = new byte[12];
                var rng = new Random();
                rng.NextBytes(txId);
                byte[] request = BuildBindingRequest(txId);

                for (int s = 0; s < StunServers.Length; s++)
                {
                    try
                    {
                        IPAddress[] ips = Dns.GetHostAddresses(StunServers[s].host);
                        IPAddress ipv4 = null;
                        for (int i = 0; i < ips.Length; i++)
                        {
                            if (ips[i].AddressFamily == AddressFamily.InterNetwork)
                            {
                                ipv4 = ips[i];
                                break;
                            }
                        }
                        if (ipv4 == null) continue;

                        var serverEp = new IPEndPoint(ipv4, StunServers[s].port);
                        udp.Send(request, request.Length, serverEp);

                        IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                        byte[] resp = udp.Receive(ref remote);
                        if (TryParseBindingResponse(resp, txId, out publicIp, out publicPort))
                            return true;
                    }
                    catch
                    {
                        // Thử server STUN kế tiếp
                    }
                }
            }
            finally
            {
                try { udp.Client.ReceiveTimeout = savedTimeout; } catch { }
            }

            return false;
        }

        public static byte[] BuildBindingRequest(byte[] transactionId12)
        {
            byte[] packet = new byte[20];
            packet[0] = (byte)(BindingRequestType >> 8);
            packet[1] = (byte)(BindingRequestType & 0xFF);
            packet[2] = 0;
            packet[3] = 0;
            packet[4] = (byte)((MagicCookie >> 24) & 0xFF);
            packet[5] = (byte)((MagicCookie >> 16) & 0xFF);
            packet[6] = (byte)((MagicCookie >> 8) & 0xFF);
            packet[7] = (byte)(MagicCookie & 0xFF);
            Buffer.BlockCopy(transactionId12, 0, packet, 8, 12);
            return packet;
        }

        public static bool TryParseBindingResponse(byte[] data, byte[] expectedTxId, out string ip, out int port)
        {
            ip = string.Empty;
            port = 0;
            if (data == null || data.Length < 20)
                return false;

            ushort msgType = (ushort)((data[0] << 8) | data[1]);
            if (msgType != BindingSuccessResponseType)
                return false;

            uint cookie = ((uint)data[4] << 24) | ((uint)data[5] << 16) | ((uint)data[6] << 8) | data[7];
            if (cookie != MagicCookie)
                return false;

            if (expectedTxId != null && expectedTxId.Length == 12)
            {
                for (int i = 0; i < 12; i++)
                    if (data[8 + i] != expectedTxId[i]) return false;
            }

            int msgLen = (data[2] << 8) | data[3];
            int end = Math.Min(data.Length, 20 + msgLen);
            int pos = 20;

            while (pos + 4 <= end)
            {
                ushort attrType = (ushort)((data[pos] << 8) | data[pos + 1]);
                ushort attrLen = (ushort)((data[pos + 2] << 8) | data[pos + 3]);
                pos += 4;
                if (pos + attrLen > end) break;

                if (attrType == AttrXorMappedAddress && attrLen >= 8 && data[pos + 1] == 0x01)
                {
                    int xPort = ((data[pos + 2] << 8) | data[pos + 3]) ^ (int)(MagicCookie >> 16);
                    byte[] ipBytes = new byte[4];
                    ipBytes[0] = (byte)(data[pos + 4] ^ ((MagicCookie >> 24) & 0xFF));
                    ipBytes[1] = (byte)(data[pos + 5] ^ ((MagicCookie >> 16) & 0xFF));
                    ipBytes[2] = (byte)(data[pos + 6] ^ ((MagicCookie >> 8) & 0xFF));
                    ipBytes[3] = (byte)(data[pos + 7] ^ (MagicCookie & 0xFF));
                    ip = new IPAddress(ipBytes).ToString();
                    port = xPort;
                    return true;
                }

                if (attrType == AttrMappedAddress && attrLen >= 8 && data[pos + 1] == 0x01)
                {
                    int mPort = (data[pos + 2] << 8) | data[pos + 3];
                    byte[] ipBytes = new byte[4];
                    Buffer.BlockCopy(data, pos + 4, ipBytes, 0, 4);
                    ip = new IPAddress(ipBytes).ToString();
                    port = mPort;
                    return true;
                }

                // STUN attributes are 4-byte aligned
                int padded = (attrLen + 3) & ~3;
                pos += padded;
            }

            return false;
        }
    }
}
