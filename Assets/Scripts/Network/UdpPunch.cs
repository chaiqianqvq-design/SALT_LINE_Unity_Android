using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace SaltLine
{
    // Unity Transport talks to loopback. The same outer UDP socket handles registration
    // and peer traffic, so the observed public port belongs to the gameplay path.
    internal sealed class UdpPunch : IDisposable
    {
        const int TagSize = 16, HeaderSize = 13, MaxPayload = 1500;
        const byte Challenge = 0x43, Introduction = 0x49, Registration = 0x52, Waiting = 0x57;
        const byte Probe = 1, Response = 2, Data = 3, RelayFlag = 64, HostFlag = 128;
        readonly bool host;
        readonly bool allowRelay;
        readonly bool relayOnly;
        readonly int gamePort;
        readonly IPEndPoint server;
        readonly Socket outer;
        readonly Socket local;
        readonly HMACSHA256 registrationKey;
        readonly byte[] registration = new byte[49];
        readonly byte[] receive = new byte[2048];
        readonly byte[] localReceive = new byte[2048];
        readonly byte[] transmit = new byte[HeaderSize + MaxPayload + TagSize];
        readonly byte[] digest = new byte[32];
        readonly Dictionary<ulong, Peer> peers = new Dictionary<ulong, Peer>();
        readonly List<ulong> expired = new List<ulong>();
        EndPoint source = new IPEndPoint(IPAddress.Any, 0);
        EndPoint localSource = new IPEndPoint(IPAddress.Any, 0);
        IPEndPoint unityClient;
        double registerAt;
        bool challenged;
        bool receivedCoordinatorPacket;
        bool receivedOtherPacket;
        bool challengeReceived;
        bool registrationSent;
        SocketError? registrationSendError;
        SocketError? receiveError;
        bool disposed;

        sealed class Peer : IDisposable
        {
            public readonly byte[] Id = new byte[8];
            public readonly HMACSHA256 Key;
            public IPEndPoint Endpoint;
            public Socket Local;
            public bool Reached, Relay;
            public double Expires, ProbeUntil, ProbeAt;
            public uint LastSent, LastReceived;
            ulong received;

            public Peer(byte[] key)
            {
                Key = new HMACSHA256(key);
                using (var hash = SHA256.Create())
                    Array.Copy(hash.ComputeHash(key), Id, Id.Length);
            }

            public bool Accept(uint sequence)
            {
                if (sequence == 0) return false;
                if (sequence > LastReceived)
                {
                    uint shift = sequence - LastReceived;
                    received = shift >= 64 ? 1UL : (received << (int)shift) | 1UL;
                    LastReceived = sequence;
                    return true;
                }
                uint age = LastReceived - sequence;
                if (age >= 64 || (received & (1UL << (int)age)) != 0) return false;
                received |= 1UL << (int)age;
                return true;
            }

            public void Dispose()
            {
                Local?.Dispose();
                Key.Dispose();
            }
        }

        public bool Ready { get; private set; }
        public bool CoordinatorReached { get; private set; }
        public bool ChallengeReceived => challengeReceived;
        public bool RegistrationSent => registrationSent;

        public string RegistrationFailure
        {
            get
            {
                if (registrationSendError.HasValue) return $"UDP 发送失败（{registrationSendError.Value}）";
                if (registrationSent) return "UDP 注册已发出，但未收到有效确认";
                if (challengeReceived) return "UDP 挑战已收到，但注册未成功发送";
                if (receivedCoordinatorPacket) return "收到 UDP 回包，但握手格式不符";
                if (receiveError.HasValue) return $"UDP 接收失败（{receiveError.Value}）";
                if (receivedOtherPacket) return "收到 UDP 数据，但来源不是协调服务";
                return "手机未收到 UDP 协调服务回包";
            }
        }
        public bool PeerIntroduced => peers.Count != 0;
        public ushort LocalPort => (ushort)((IPEndPoint)local.LocalEndPoint).Port;

        UdpPunch(IPEndPoint server, byte[] ticket, bool host, int gamePort, bool allowRelay)
        {
            this.host = host;
            this.allowRelay = allowRelay;
            relayOnly = !host && allowRelay;
            this.gamePort = gamePort;
            this.server = server;
            outer = Bind(IPAddress.Any);
            try
            {
                if (!host) local = Bind(IPAddress.Loopback);
                registrationKey = new HMACSHA256(ticket);
            }
            catch
            {
                local?.Dispose();
                outer.Dispose();
                throw;
            }
            registration[0] = Registration;
            using (var hash = SHA256.Create())
                Array.Copy(hash.ComputeHash(ticket), 0, registration, 1, 16);
        }

        static Socket Bind(IPAddress address)
        {
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                socket.Bind(new IPEndPoint(address, 0));
                socket.Blocking = false;
                return socket;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        public static UdpPunch Start(string address, int port, string ticket, bool host, int gamePort, bool allowRelay)
        {
            if (port < 1 || port > ushort.MaxValue || ticket == null || ticket.Length != 32 ||
                !IPAddress.TryParse(address, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork)
                return null;
            var key = new byte[16];
            for (int i = 0; i < key.Length; i++)
                if (!byte.TryParse(ticket.Substring(i * 2, 2), System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out key[i]))
                    return null;
            try { return new UdpPunch(new IPEndPoint(ip, port), key, host, gamePort, allowRelay); }
            catch (SocketException) { return null; }
        }

        public void Tick(double now)
        {
            if (disposed) return;
            if ((host || !Ready || relayOnly) && now >= registerAt)
            {
                try
                {
                    int length = challenged ? registration.Length : 17;
                    if (outer.SendTo(registration, 0, length, SocketFlags.None, server) == length)
                    {
                        registrationSent |= challenged;
                        registrationSendError = null;
                    }
                }
                catch (SocketException error) { registrationSendError = error.SocketErrorCode; }
                registerAt = now + (host || Ready ? 2 : 0.6);
            }

            for (int i = 0; i < 128; i++)
            {
                int size;
                try { size = ReceivePacket(outer, receive, ref source); }
                catch (SocketException error)
                {
                    if (error.SocketErrorCode != SocketError.WouldBlock &&
                        error.SocketErrorCode != SocketError.TryAgain)
                        receiveError = error.SocketErrorCode;
                    break;
                }
                if (size <= 0) break;
                var endpoint = (IPEndPoint)source;
                if (endpoint.Equals(server))
                {
                    receivedCoordinatorPacket = true;
                    if (size >= HeaderSize + TagSize && (receive[0] & RelayFlag) != 0 &&
                        receive[0] != Introduction && receive[0] != Waiting)
                        ReadPeer(size, endpoint, now, true);
                    else
                        ReadIntroduction(size, now);
                }
                else
                {
                    receivedOtherPacket = true;
                    ReadPeer(size, endpoint, now, false);
                }
            }

            expired.Clear();
            foreach (var entry in peers)
            {
                var peer = entry.Value;
                if (now >= peer.Expires)
                {
                    expired.Add(entry.Key);
                    continue;
                }
                if (now < peer.ProbeUntil && now >= peer.ProbeAt)
                {
                    SendPeer(peer, Probe, 0);
                    peer.ProbeAt = now + 0.18;
                }
                if (host && peer.Local != null)
                    ForwardLocal(peer, peer.Local);
                else if (!host && Ready)
                    ForwardLocal(peer, local);
            }
            foreach (ulong id in expired)
            {
                peers[id].Dispose();
                peers.Remove(id);
            }
        }

        void ReadIntroduction(int size, double now)
        {
            if (size == 17 && receive[0] == Challenge)
            {
                challengeReceived = true;
                Buffer.BlockCopy(receive, 1, registration, 17, 16);
                if (!registrationKey.TryComputeHash(new ReadOnlySpan<byte>(registration, 0, 33), digest, out _))
                    return;
                Buffer.BlockCopy(digest, 0, registration, 33, TagSize);
                if (!challenged) registerAt = now;
                challenged = true;
                return;
            }
            if (size == 17 && receive[0] == Waiting && Authentic(registrationKey, receive, size))
            {
                CoordinatorReached = true;
                return;
            }
            if (size != 55 || receive[0] != Introduction || !Authentic(registrationKey, receive, size))
                return;

            CoordinatorReached = true;
            if (!registrationKey.TryComputeHash(new ReadOnlySpan<byte>(receive, 0, 23), digest, out _))
                return;
            var key = new byte[16];
            for (int i = 0; i < key.Length; i++) key[i] = (byte)(receive[23 + i] ^ digest[i]);
            var proposed = new Peer(key);
            ulong id = BinaryPrimitives.ReadUInt64LittleEndian(proposed.Id);
            var endpoint = new IPEndPoint(new IPAddress(new byte[] { receive[1], receive[2], receive[3], receive[4] }),
                (receive[5] << 8) | receive[6]);
            if (peers.TryGetValue(id, out var peer))
            {
                proposed.Dispose();
                if (!peer.Reached) peer.Endpoint = endpoint;
            }
            else
            {
                if (peers.Count >= (host ? 24 : 1))
                {
                    proposed.Dispose();
                    return;
                }
                peer = proposed;
                peer.Endpoint = endpoint;
                peer.Relay = relayOnly;
                peer.Expires = now + 25;
                peers.Add(id, peer);
            }
            peer.ProbeUntil = now + 6;
        }

        void ReadPeer(int size, IPEndPoint endpoint, double now, bool fromRelay)
        {
            if (size < HeaderSize + TagSize || size > transmit.Length) return;
            byte incoming = receive[0];
            if (((incoming & HostFlag) != 0) == host) return;
            if (((incoming & RelayFlag) != 0) != fromRelay ||
                (fromRelay && !allowRelay) || (!host && fromRelay != relayOnly))
                return;
            byte kind = (byte)(incoming & ~(HostFlag | RelayFlag));
            int length = size - HeaderSize - TagSize;
            if ((kind == Data && length == 0) ||
                ((kind == Probe || kind == Response) && length != 0) ||
                (kind != Data && kind != Probe && kind != Response)) return;
            if (!peers.TryGetValue(BinaryPrimitives.ReadUInt64LittleEndian(new ReadOnlySpan<byte>(receive, 1, 8)), out var peer) ||
                (peer.Reached && peer.Relay != fromRelay) ||
                !Authentic(peer.Key, receive, size) || !peer.Accept(BinaryPrimitives.ReadUInt32LittleEndian(new ReadOnlySpan<byte>(receive, 9, 4)))) return;

            peer.Endpoint = endpoint;
            peer.Relay = fromRelay;
            peer.Reached = true;
            peer.Expires = now + 60;
            if (kind == Probe)
                SendPeer(peer, Response, 0);
            else if (kind == Response && !host)
                Ready = true;
            else if (kind == Data)
            {
                if (host)
                {
                    if (peer.Local == null)
                    {
                        try
                        {
                            peer.Local = Bind(IPAddress.Loopback);
                            peer.Local.Connect(new IPEndPoint(IPAddress.Loopback, gamePort));
                        }
                        catch (SocketException)
                        {
                            peer.Local?.Dispose();
                            peer.Local = null;
                            return;
                        }
                    }
                    Send(peer.Local, receive, HeaderSize, length, null);
                }
                else if (unityClient != null)
                    Send(local, receive, HeaderSize, length, unityClient);
            }
        }

        void ForwardLocal(Peer peer, Socket socket)
        {
            for (int i = 0; i < 64; i++)
            {
                int size = Receive(socket, localReceive, ref localSource);
                if (size <= 0) return;
                if (size > MaxPayload) continue;
                if (!host)
                {
                    var endpoint = (IPEndPoint)localSource;
                    if (!IPAddress.IsLoopback(endpoint.Address)) continue;
                    if (unityClient == null) unityClient = endpoint;
                    if (!unityClient.Equals(endpoint)) continue;
                }
                Buffer.BlockCopy(localReceive, 0, transmit, HeaderSize, size);
                SendPeer(peer, Data, size);
            }
        }

        bool Authentic(HMACSHA256 key, byte[] packet, int size)
        {
            int length = size - TagSize;
            if (!key.TryComputeHash(new ReadOnlySpan<byte>(packet, 0, length), digest, out _))
                return false;
            int diff = 0;
            for (int i = 0; i < TagSize; i++) diff |= digest[i] ^ packet[length + i];
            return diff == 0;
        }

        void SendPeer(Peer peer, byte kind, int size)
        {
            transmit[0] = (byte)(kind | (host ? HostFlag : 0) | (peer.Relay ? RelayFlag : 0));
            Buffer.BlockCopy(peer.Id, 0, transmit, 1, peer.Id.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(new Span<byte>(transmit, 9, 4), ++peer.LastSent);
            int length = HeaderSize + size;
            if (!peer.Key.TryComputeHash(new ReadOnlySpan<byte>(transmit, 0, length), digest, out _))
                return;
            Buffer.BlockCopy(digest, 0, transmit, length, TagSize);
            Send(outer, transmit, length + TagSize, peer.Relay ? server : peer.Endpoint);
        }

        static int Receive(Socket socket, byte[] data, ref EndPoint endpoint)
        {
            try { return ReceivePacket(socket, data, ref endpoint); }
            catch (SocketException) { return 0; }
        }

        static int ReceivePacket(Socket socket, byte[] data, ref EndPoint endpoint)
        {
            if (!socket.Poll(0, SelectMode.SelectRead)) return 0;
            return socket.Connected ? socket.Receive(data) : socket.ReceiveFrom(data, ref endpoint);
        }

        static void Send(Socket socket, byte[] data, int length, IPEndPoint endpoint) =>
            Send(socket, data, 0, length, endpoint);

        static void Send(Socket socket, byte[] data, int offset, int length, IPEndPoint endpoint)
        {
            try
            {
                if (endpoint == null) socket.Send(data, offset, length, SocketFlags.None);
                else socket.SendTo(data, offset, length, SocketFlags.None, endpoint);
            }
            catch (SocketException) { }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            foreach (var peer in peers.Values) peer.Dispose();
            peers.Clear();
            outer.Dispose();
            local?.Dispose();
            registrationKey.Dispose();
        }
    }
}
