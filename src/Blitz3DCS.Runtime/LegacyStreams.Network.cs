using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace Blitz3DCS.Runtime;

public static partial class LegacyStreams
{
    private static readonly Dictionary<int, Socket> Servers = [];
    private static int[] hostAddresses = [];
    private static int udpTimeout, acceptTimeout, readTimeout = 10_000;

    internal static int OpenServerCountForTesting { get { lock (Gate) return Servers.Count; } }

    private static int Ip(IPAddress address) => BinaryPrimitives.ReadInt32BigEndian(address.GetAddressBytes());

    private static IPAddress Address(int ip)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, ip);
        return new IPAddress(bytes);
    }

    public static string DottedIP(int ip) => Address(ip).ToString();

    public static int CountHostIPs(string hostName)
    {
        int[] addresses;
        try { addresses = Dns.GetHostAddresses(hostName, AddressFamily.InterNetwork).Select(Ip).ToArray(); }
        catch (Exception e) when (e is SocketException or ArgumentException) { addresses = []; }
        lock (Gate) hostAddresses = addresses;
        return addresses.Length;
    }

    public static int HostIP(int index)
    {
        lock (Gate) return index > 0 && index <= hostAddresses.Length ? hostAddresses[index - 1] : 0;
    }

    // Reads consume the last received packet. Writes accumulate independently until SendUDPMsg.
    private sealed class Datagram(Socket socket) : Stream
    {
        internal readonly IPEndPoint Local = (IPEndPoint)socket.LocalEndPoint!;
        internal IPEndPoint Sender = (IPEndPoint)socket.LocalEndPoint!;
        internal bool Failed;
        private readonly MemoryStream outgoing = new();
        private byte[] incoming = [];
        private int size, cursor;
        public override bool CanSeek => false;
        public override bool CanRead => !Failed;
        public override bool CanWrite => !Failed;
        public override long Length => size;
        public override long Position { get => cursor; set => throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long length) => throw new NotSupportedException();
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            var n = Failed ? 0 : Math.Min(buffer.Length, size - cursor);
            incoming.AsSpan(cursor, n).CopyTo(buffer);
            cursor += n;
            return n;
        }
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (buffer.Length > 65507 - outgoing.Length) Failed = true;
            if (!Failed) outgoing.Write(buffer);
        }
        internal void Send(int ip, int port)
        {
            if (Failed) return;
            try
            {
                var target = new IPEndPoint(Address(ip), port == 0 ? Local.Port : port);
                socket.SendTo(outgoing.GetBuffer().AsSpan(0, (int)outgoing.Length), target);
                outgoing.SetLength(0);
            }
            catch (Exception e) when (e is SocketException or ArgumentException) { Failed = true; }
        }
        internal int Receive(int timeout)
        {
            try
            {
                if (Failed || !socket.Poll(TimeSpan.FromMilliseconds(timeout), SelectMode.SelectRead)) return 0;
                EndPoint sender = new IPEndPoint(IPAddress.Any, 0);
                if (incoming.Length == 0) incoming = new byte[65535];
                size = socket.ReceiveFrom(incoming, ref sender);
                cursor = 0;
                Sender = (IPEndPoint)sender;
                return Ip(Sender.Address);
            }
            catch (SocketException) { Failed = true; return 0; }
            catch (ObjectDisposedException) { return 0; }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { socket.Dispose(); outgoing.Dispose(); }
            base.Dispose(disposing);
        }
    }

    private static int Bind(int port, bool tcp)
    {
        if ((uint)port > ushort.MaxValue) return 0;
        Socket? socket = null;
        try
        {
            socket = tcp ? new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp)
                : new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { EnableBroadcast = true };
            socket.Bind(new IPEndPoint(IPAddress.Any, port));
            if (tcp) socket.Listen(32);
            lock (Gate)
            {
                try
                {
                    var id = NextHandle();
                    if (tcp) Servers.Add(id, socket);
                    else Files.Add(id, new StreamEntry(new Datagram(socket)));
                    return id;
                }
                catch { socket.Dispose(); throw; }
            }
        }
        catch (SocketException) { socket?.Dispose(); return 0; }
    }

    private static Datagram Udp(int id)
    {
        lock (Gate) return GetFile(id) as Datagram ?? throw new ArgumentException("Expected UDP stream.");
    }

    public static int CreateUDPStream(int port = 0) => Bind(port, false);
    public static void CloseUDPStream(int stream)
    {
        if (stream == 0) return;
        lock (Gate) { Udp(stream).Dispose(); Files.Remove(stream); }
    }
    public static void UDPTimeouts(int milliseconds) => Volatile.Write(ref udpTimeout, Math.Max(0, milliseconds));
    public static void SendUDPMsg(int stream, int ip, int port = 0) => Udp(stream).Send(ip, port);
    public static int RecvUDPMsg(int stream) => Udp(stream).Receive(Volatile.Read(ref udpTimeout));
    public static int UDPStreamIP(int stream) => Ip(Udp(stream).Local.Address);
    public static int UDPStreamPort(int stream) => Udp(stream).Local.Port;
    public static int UDPMsgIP(int stream) => Ip(Udp(stream).Sender.Address);
    public static int UDPMsgPort(int stream) => Udp(stream).Sender.Port;

    private static int RegisterTcp(Socket socket, int server)
    {
        var stream = new NetworkStream(socket, ownsSocket: true) { ReadTimeout = readTimeout };
        try
        {
            var id = NextHandle();
            Files.Add(id, new StreamEntry(stream, socket) { Server = server });
            return id;
        }
        catch { stream.Dispose(); throw; }
    }

    public static void TCPTimeouts(int readMillis, int acceptMillis)
    {
        lock (Gate)
        {
            readTimeout = readMillis <= 0 ? Timeout.Infinite : readMillis;
            acceptTimeout = Math.Max(0, acceptMillis);
            foreach (var entry in Files.Values)
                if (entry.Socket != null) entry.Stream.ReadTimeout = readTimeout;
        }
    }

    public static int CreateTCPServer(int port) => Bind(port, true);

    public static void CloseTCPServer(int server)
    {
        if (server == 0) return;
        lock (Gate)
        {
            if (!Servers.Remove(server, out var listener)) throw new ArgumentException("Unknown TCP server.");
            listener.Dispose();
            foreach (var id in Files.Where(pair => pair.Value.Server == server).Select(pair => pair.Key).ToArray())
                CloseTCPStream(id);
        }
    }

    public static int AcceptTCPStream(int server)
    {
        Socket listener;
        int wait;
        lock (Gate)
        {
            if (!Servers.TryGetValue(server, out listener!)) throw new ArgumentException("Unknown TCP server.");
            wait = acceptTimeout;
        }
        try
        {
            if (!listener.Poll(TimeSpan.FromMilliseconds(wait), SelectMode.SelectRead)) return 0;
            var socket = listener.Accept();
            lock (Gate)
            {
                if (!Servers.ContainsKey(server)) { socket.Dispose(); return 0; }
                return RegisterTcp(socket, server);
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException) { return 0; }
    }

    private static IPEndPoint Peer(int stream)
    {
        lock (Gate) return GetEntry(stream).Socket?.RemoteEndPoint as IPEndPoint ??
            throw new ArgumentException("Expected TCP stream.");
    }
    public static int TCPStreamIP(int stream) => Ip(Peer(stream).Address);
    public static int TCPStreamPort(int stream) => Peer(stream).Port;
}
