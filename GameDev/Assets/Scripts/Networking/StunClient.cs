using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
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
        /// Thu thập các địa chỉ IPv4 LAN/VPN cục bộ (bỏ loopback & link-local 169.254.x.x)
        /// để hỗ trợ kết nối P2P qua nhiều card mạng (Wi-Fi, Ethernet, Radmin VPN, ZeroTier...).
        /// </summary>
        public static List<string> GetAllLocalIPv4s(int maxCount = 4)
        {
            var results = new List<string>(maxCount);
            string primary = GetLocalLanIPv4();
            if (!string.IsNullOrEmpty(primary) && primary != "127.0.0.1")
                results.Add(primary);

            try
            {
                NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < nics.Length && results.Count < maxCount; i++)
                {
                    NetworkInterface nic = nics[i];
                    if (nic == null || nic.OperationalStatus != OperationalStatus.Up)
                        continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                        continue;

                    IPInterfaceProperties props = nic.GetIPProperties();
                    if (props == null) continue;
                    foreach (UnicastIPAddressInformation ua in props.UnicastAddresses)
                    {
                        if (results.Count >= maxCount) break;
                        IPAddress addr = ua.Address;
                        if (addr == null || addr.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(addr))
                            continue;
                        byte[] b = addr.GetAddressBytes();
                        if (b.Length == 4 && b[0] == 169 && b[1] == 254)
                            continue; // bỏ APIPA link-local
                        string ip = addr.ToString();
                        if (!results.Contains(ip))
                            results.Add(ip);
                    }
                }
            }
            catch { }

            if (results.Count == 0)
                results.Add("127.0.0.1");
            return results;
        }

        /// <summary>
        /// Gửi STUN Binding Request đồng thời tới các STUN server trên đúng socket P2P
        /// (trước khi vòng lặp nhận chạy) để lấy publicIp:publicPort nhanh nhất cho NAT Traversal.
        /// </summary>
        public static bool TryDiscoverPublicEndPoint(UdpClient udp, out string publicIp, out int publicPort, int timeoutMs = 1200)
        {
            publicIp = string.Empty;
            publicPort = 0;
            if (udp == null) return false;

            int savedTimeout = udp.Client.ReceiveTimeout;
            try
            {
                byte[] txId = new byte[12];
                var rng = new Random();
                rng.NextBytes(txId);
                byte[] request = BuildBindingRequest(txId);

                int sentCount = 0;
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
                        sentCount++;
                    }
                    catch
                    {
                        // Bỏ qua server STUN không phân giải được DNS
                    }
                }

                if (sentCount == 0)
                    return false;

                var sw = Stopwatch.StartNew();
                int totalBudgetMs = Math.Max(300, timeoutMs);
                while (sw.ElapsedMilliseconds < totalBudgetMs)
                {
                    int remainingMs = (int)(totalBudgetMs - sw.ElapsedMilliseconds);
                    if (remainingMs <= 0) break;

                    try
                    {
                        udp.Client.ReceiveTimeout = remainingMs;
                        IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                        byte[] resp = udp.Receive(ref remote);
                        if (TryParseBindingResponse(resp, txId, out publicIp, out publicPort))
                            return true;
                    }
                    catch (SocketException)
                    {
                        break;
                    }
                    catch
                    {
                        break;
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
