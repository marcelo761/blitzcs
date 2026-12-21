using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace BlitzCS.LegacyRuntime;

/// <summary>
/// The Blitz3D multiplayer commands (bbruntime/multiplay.cpp). Blitz3D ran them on DirectPlay 4, which current
/// Windows no longer ships, so BlitzCS keeps the command semantics on its own transport: the host relays framed
/// messages over TCP and answers LAN session queries over UDP. Player ids, the system message types
/// (100 new player, 101 player left, 200 session lost), broadcast with player 0, and ignoring messages sent by
/// local players follow the original. BlitzCS games interoperate with each other, not with DirectPlay programs.
/// The host does not migrate: when the host stops, the other machines receive message 200.
/// </summary>
public static class LegacyNetwork
{
    /// <summary>TCP and UDP port of the BlitzCS session protocol; BLITZCS_NET_PORT overrides it.</summary>
    public const int DefaultPort = 2357;

    private static NetSession? _session;

    public static int StartNetGame()
    {
        if (_session is not null) throw new InvalidOperationException("Multiplayer game already started");
        var name = Process.GetCurrentProcess().ProcessName;
        if (!OperatingSystem.IsWindows()) return 0;
        var choice = MessageBoxW(0,
            "Host a new network game?\n\nYes: host a game on this computer\nNo: join a game on the local network",
            name, 0x3 | 0x20);
        return choice switch
        {
            6 => HostNetGame(name),
            7 => JoinFirstLanGame(),
            _ => 0
        };
    }

    public static int HostNetGame(string gameName)
    {
        if (_session is not null) throw new InvalidOperationException("Multiplayer game already started");
        ArgumentNullException.ThrowIfNull(gameName);
        _session = NetSession.TryHost(gameName, ConfiguredPort());
        return _session is null ? 0 : 2;
    }

    public static int JoinNetGame(string gameName, string address)
    {
        if (_session is not null) throw new InvalidOperationException("Multiplayer game already started");
        ArgumentNullException.ThrowIfNull(gameName);
        ArgumentNullException.ThrowIfNull(address);
        _session = NetSession.TryJoin(gameName, address, ConfiguredPort());
        return _session is null ? 0 : 1;
    }

    public static void StopNetGame()
    {
        _session?.Dispose();
        _session = null;
    }

    public static int CreateNetPlayer(string name) => Started().CreatePlayer(name);
    public static void DeleteNetPlayer(int player) => Started().DeletePlayer(player);
    public static string NetPlayerName(int player) => player == 0 ? "<all>" : _session?.PlayerName(player) ?? "<unknown>";
    public static int NetPlayerLocal(int player) => _session?.IsLocal(player) == true ? 1 : 0;

    public static int SendNetMsg(int type, string message, int fromPlayer, int toPlayer = 0, int reliable = 1) =>
        Started().Send(type, message, fromPlayer, toPlayer) ? 1 : 0;

    public static int RecvNetMsg() => Started().Receive() ? 1 : 0;
    public static int NetMsgType() => _session?.MessageType ?? 0;
    public static string NetMsgData() => _session?.MessageData ?? string.Empty;
    public static int NetMsgFrom() => _session?.MessageFrom ?? 0;
    public static int NetMsgTo() => _session?.MessageTo ?? 0;

    private static NetSession Started() =>
        _session ?? throw new InvalidOperationException("Multiplayer game not started");

    private static int JoinFirstLanGame()
    {
        var found = NetSession.FindLanSessions(ConfiguredPort(), TimeSpan.FromSeconds(2));
        if (found.Count == 0) return 0;
        _session = NetSession.TryJoin(found[0].Name, found[0].Address.ToString(), ConfiguredPort());
        return _session is null ? 0 : 1;
    }

    internal static int ConfiguredPort() =>
        int.TryParse(Environment.GetEnvironmentVariable("BLITZCS_NET_PORT"), out var port) && port is > 0 and < 65536
            ? port : DefaultPort;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(nint owner, string text, string caption, uint type);
}

/// <summary>One machine's view of a multiplayer session: the host relays, every machine keeps its players.</summary>
internal sealed class NetSession : IDisposable
{
    private const string DiscoveryQuery = "BLITZCS-NET?";
    private const string DiscoveryReply = "BLITZCS-NET!";
    private const byte FrameHello = 1, FrameWelcome = 2, FrameReject = 3, FrameCreate = 4, FrameCreated = 5,
        FramePlayerJoined = 6, FramePlayerLeft = 7, FrameDestroy = 8, FrameMessage = 9;

    private sealed record Player(int Id, string Name, bool Remote, Connection? Owner);
    private sealed record Inbound(int Type, string Data, int From, int To);

    private readonly object _gate = new();
    private readonly string _gameName;
    private readonly bool _isHost;
    private readonly List<Player> _players = [];
    private readonly Queue<int> _newPlayers = new();
    private readonly ConcurrentQueue<Inbound> _inbox = new();
    private readonly List<Connection> _clients = [];
    private readonly TcpListener? _listener;
    private readonly UdpClient? _discovery;
    private readonly Connection? _server;
    private readonly ConcurrentDictionary<int, TaskCompletionSource<int>> _pendingCreates = new();
    private int _nextPlayerId = 0x100;
    private int _nextRequest;
    private volatile bool _disposed;

    public int MessageType { get; private set; }
    public string MessageData { get; private set; } = string.Empty;
    public int MessageFrom { get; private set; }
    public int MessageTo { get; private set; }
    public int Port => _listener is null ? 0 : ((IPEndPoint)_listener.LocalEndpoint).Port;

    private NetSession(string gameName, TcpListener listener, UdpClient? discovery)
    {
        _gameName = gameName;
        _isHost = true;
        _listener = listener;
        _discovery = discovery;
        _ = AcceptLoop();
        if (discovery is not null) _ = DiscoveryLoop();
    }

    private NetSession(string gameName, TcpClient client, BinaryReader welcome)
    {
        _gameName = gameName;
        _server = new Connection(client);
        var count = welcome.ReadInt32();
        for (var index = 0; index < count; index++)
        {
            var player = new Player(welcome.ReadInt32(), welcome.ReadString(), true, null);
            _players.Add(player);
            _newPlayers.Enqueue(player.Id);
        }
        _ = ReadLoop(_server);
    }

    public static NetSession? TryHost(string gameName, int port)
    {
        TcpListener listener;
        try
        {
            listener = new TcpListener(IPAddress.Any, port);
            listener.Start();
        }
        catch (SocketException) { return null; }
        UdpClient? discovery = null;
        try { discovery = new UdpClient(new IPEndPoint(IPAddress.Any, ((IPEndPoint)listener.LocalEndpoint).Port)); }
        catch (SocketException) { }
        return new NetSession(gameName, listener, discovery);
    }

    public static NetSession? TryJoin(string gameName, string address, int port)
    {
        var endpoints = new List<IPEndPoint>();
        if (address.Length == 0)
        {
            foreach (var session in FindLanSessions(port, TimeSpan.FromSeconds(2)))
                if (session.Name == gameName) endpoints.Add(new IPEndPoint(session.Address, port));
        }
        else
        {
            try
            {
                foreach (var ip in Dns.GetHostAddresses(address))
                    if (ip.AddressFamily == AddressFamily.InterNetwork) endpoints.Add(new IPEndPoint(ip, port));
            }
            catch (SocketException) { return null; }
        }
        foreach (var endpoint in endpoints)
        {
            var client = new TcpClient { NoDelay = true };
            try
            {
                if (!client.ConnectAsync(endpoint).Wait(TimeSpan.FromSeconds(5))) { client.Dispose(); continue; }
                var stream = client.GetStream();
                WriteFrame(stream, FrameHello, writer => writer.Write(gameName));
                stream.ReadTimeout = 5000;
                var (kind, payload) = ReadFrame(stream);
                stream.ReadTimeout = Timeout.Infinite;
                if (kind != FrameWelcome) { client.Dispose(); continue; }
                return new NetSession(gameName, client, new BinaryReader(new MemoryStream(payload), Encoding.UTF8));
            }
            catch (Exception e) when (e is IOException or SocketException or AggregateException or EndOfStreamException)
            {
                client.Dispose();
            }
        }
        return null;
    }

    /// <summary>Asks the local network which sessions are hosted, like DirectPlay's session enumeration.</summary>
    public static List<(string Name, IPAddress Address)> FindLanSessions(int port, TimeSpan wait)
    {
        var found = new List<(string, IPAddress)>();
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, 0)) { EnableBroadcast = true };
        var query = Encoding.UTF8.GetBytes(DiscoveryQuery);
        try
        {
            udp.Send(query, query.Length, new IPEndPoint(IPAddress.Broadcast, port));
            udp.Send(query, query.Length, new IPEndPoint(IPAddress.Loopback, port));
        }
        catch (SocketException) { return found; }
        var deadline = DateTime.UtcNow + wait;
        while (true)
        {
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero) break;
            if (!udp.Client.Poll(remaining, SelectMode.SelectRead)) break;
            IPEndPoint? remote = null;
            byte[] buffer;
            try { buffer = udp.Receive(ref remote); }
            catch (SocketException) { break; }
            var text = Encoding.UTF8.GetString(buffer);
            if (!text.StartsWith(DiscoveryReply, StringComparison.Ordinal)) continue;
            var entry = (text[DiscoveryReply.Length..], remote.Address);
            if (!found.Contains(entry)) found.Add(entry);
        }
        return found;
    }

    public int CreatePlayer(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (_isHost)
        {
            int id;
            lock (_gate)
            {
                id = _nextPlayerId++;
                _players.Add(new Player(id, name, false, null));
            }
            BroadcastToClients(FramePlayerJoined, writer => { writer.Write(id); writer.Write(name); }, except: null);
            return id;
        }
        var request = Interlocked.Increment(ref _nextRequest);
        var created = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingCreates[request] = created;
        try
        {
            _server!.Send(FrameCreate, writer => { writer.Write(request); writer.Write(name); });
            if (!created.Task.Wait(TimeSpan.FromSeconds(5))) return 0;
            var id = created.Task.Result;
            lock (_gate)
            {
                var existing = _players.FindIndex(player => player.Id == id);
                if (existing >= 0) _players.RemoveAt(existing);
                _players.Add(new Player(id, name, false, null));
            }
            return id;
        }
        catch (IOException) { return 0; }
        catch (OperationCanceledException) { return 0; }
        catch (AggregateException ex) when (ex.InnerExceptions.All(e => e is OperationCanceledException or IOException)) { return 0; }
        finally { _pendingCreates.TryRemove(request, out _); }
    }

    public void DeletePlayer(int id)
    {
        lock (_gate)
        {
            var index = _players.FindIndex(player => player.Id == id);
            if (index < 0) return;
            _players.RemoveAt(index);
        }
        if (_isHost) BroadcastToClients(FramePlayerLeft, writer => writer.Write(id), except: null);
        else TrySend(_server!, FrameDestroy, writer => writer.Write(id));
    }

    public string? PlayerName(int id)
    {
        lock (_gate) return _players.Find(player => player.Id == id)?.Name;
    }

    public bool IsLocal(int id)
    {
        lock (_gate) return _players.Find(player => player.Id == id) is { Remote: false };
    }

    public bool Send(int type, string message, int from, int to)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (_isHost)
        {
            RouteFromHost((sbyte)type, message, from, to, origin: null);
            return true;
        }
        return TrySend(_server!, FrameMessage, writer =>
        {
            writer.Write((byte)type);
            writer.Write(from);
            writer.Write(to);
            writer.Write(message);
        });
    }

    public bool Receive()
    {
        MessageType = 0;
        MessageData = string.Empty;
        MessageFrom = 0;
        MessageTo = 0;
        lock (_gate)
        {
            if (_newPlayers.TryDequeue(out var joined))
            {
                MessageFrom = joined;
                MessageType = 100;
                return true;
            }
        }
        while (_inbox.TryDequeue(out var message))
        {
            // bbRecvNetMsg skips messages that local players sent.
            if (message.Type is not (101 or 200) && IsLocal(message.From)) continue;
            MessageType = message.Type;
            MessageData = message.Data;
            MessageFrom = message.From;
            MessageTo = message.To;
            return true;
        }
        return false;
    }

    private void RouteFromHost(int type, string data, int from, int to, Connection? origin)
    {
        if (to == 0)
        {
            // DPID_ALLPLAYERS: every player except the sender; each machine sees the message once per local player.
            if (origin is not null)
                foreach (var _ in LocalPlayers()) _inbox.Enqueue(new Inbound(type, data, from, 0));
            foreach (var client in ClientsSnapshot())
            {
                if (ReferenceEquals(client, origin)) continue;
                TrySend(client, FrameMessage, writer =>
                {
                    writer.Write((byte)type);
                    writer.Write(from);
                    writer.Write(to);
                    writer.Write(data);
                });
            }
            return;
        }
        Player? target;
        lock (_gate) target = _players.Find(player => player.Id == to);
        if (target is null) return;
        if (!target.Remote)
        {
            if (origin is not null) _inbox.Enqueue(new Inbound(type, data, from, to));
        }
        else if (target.Owner is { } owner && !ReferenceEquals(owner, origin))
        {
            TrySend(owner, FrameMessage, writer =>
            {
                writer.Write((byte)type);
                writer.Write(from);
                writer.Write(to);
                writer.Write(data);
            });
        }
    }

    private async Task AcceptLoop()
    {
        while (!_disposed)
        {
            TcpClient client;
            try { client = await _listener!.AcceptTcpClientAsync().ConfigureAwait(false); }
            catch (Exception e) when (e is SocketException or ObjectDisposedException or InvalidOperationException) { return; }
            client.NoDelay = true;
            _ = Task.Run(() => Welcome(client));
        }
    }

    private void Welcome(TcpClient client)
    {
        var connection = new Connection(client);
        try
        {
            var stream = client.GetStream();
            stream.ReadTimeout = 5000;
            var (kind, payload) = ReadFrame(stream);
            stream.ReadTimeout = Timeout.Infinite;
            var name = kind == FrameHello ? new BinaryReader(new MemoryStream(payload), Encoding.UTF8).ReadString() : null;
            if (name != _gameName)
            {
                connection.Send(FrameReject, _ => { });
                connection.Dispose();
                return;
            }
            lock (_gate)
            {
                var players = _players.ToArray();
                connection.Send(FrameWelcome, writer =>
                {
                    writer.Write(players.Length);
                    foreach (var player in players)
                    {
                        writer.Write(player.Id);
                        writer.Write(player.Name);
                    }
                });
                _clients.Add(connection);
            }
        }
        catch (Exception e) when (e is IOException or SocketException or EndOfStreamException)
        {
            connection.Dispose();
            return;
        }
        _ = ReadLoop(connection);
    }

    private async Task ReadLoop(Connection connection)
    {
        try
        {
            while (!_disposed)
            {
                var (kind, payload) = await connection.ReadAsync().ConfigureAwait(false);
                Handle(connection, kind, new BinaryReader(new MemoryStream(payload), Encoding.UTF8));
            }
        }
        catch (Exception e) when (e is IOException or SocketException or EndOfStreamException or ObjectDisposedException)
        {
        }
        if (_disposed) return;
        if (_isHost) DropClient(connection);
        else _inbox.Enqueue(new Inbound(200, string.Empty, 0, 0));
    }

    private void Handle(Connection connection, byte kind, BinaryReader reader)
    {
        switch (kind)
        {
            case FrameCreate when _isHost:
            {
                var request = reader.ReadInt32();
                var name = reader.ReadString();
                int id;
                lock (_gate)
                {
                    id = _nextPlayerId++;
                    _players.Add(new Player(id, name, true, connection));
                    _newPlayers.Enqueue(id);
                }
                TrySend(connection, FrameCreated, writer => { writer.Write(request); writer.Write(id); });
                BroadcastToClients(FramePlayerJoined, writer => { writer.Write(id); writer.Write(name); }, except: connection);
                break;
            }
            case FrameDestroy when _isHost:
                RemoveRemotePlayer(reader.ReadInt32(), connection);
                break;
            case FrameMessage:
            {
                // bbMsg stores the type in a signed char.
                int type = reader.ReadSByte();
                var from = reader.ReadInt32();
                var to = reader.ReadInt32();
                var data = reader.ReadString();
                if (_isHost) RouteFromHost(type, data, from, to, connection);
                else if (to != 0) _inbox.Enqueue(new Inbound(type, data, from, to));
                else
                    foreach (var _ in LocalPlayers()) _inbox.Enqueue(new Inbound(type, data, from, to));
                break;
            }
            case FrameCreated when !_isHost:
            {
                var request = reader.ReadInt32();
                var id = reader.ReadInt32();
                if (_pendingCreates.TryGetValue(request, out var created)) created.TrySetResult(id);
                break;
            }
            case FramePlayerJoined when !_isHost:
            {
                var id = reader.ReadInt32();
                var name = reader.ReadString();
                lock (_gate)
                {
                    if (_players.Exists(player => player.Id == id)) break;
                    _players.Add(new Player(id, name, true, null));
                    _newPlayers.Enqueue(id);
                }
                break;
            }
            case FramePlayerLeft when !_isHost:
            {
                var id = reader.ReadInt32();
                lock (_gate)
                {
                    var index = _players.FindIndex(player => player.Id == id && player.Remote);
                    if (index < 0) break;
                    _players.RemoveAt(index);
                }
                _inbox.Enqueue(new Inbound(101, string.Empty, id, 0));
                break;
            }
        }
    }

    private void RemoveRemotePlayer(int id, Connection owner)
    {
        lock (_gate)
        {
            var index = _players.FindIndex(player => player.Id == id && ReferenceEquals(player.Owner, owner));
            if (index < 0) return;
            _players.RemoveAt(index);
        }
        _inbox.Enqueue(new Inbound(101, string.Empty, id, 0));
        BroadcastToClients(FramePlayerLeft, writer => writer.Write(id), except: owner);
    }

    private void DropClient(Connection connection)
    {
        int[] owned;
        lock (_gate)
        {
            _clients.Remove(connection);
            owned = _players.Where(player => ReferenceEquals(player.Owner, connection)).Select(player => player.Id).ToArray();
        }
        foreach (var id in owned) RemoveRemotePlayer(id, connection);
        connection.Dispose();
    }

    private async Task DiscoveryLoop()
    {
        var reply = Encoding.UTF8.GetBytes(DiscoveryReply + _gameName);
        while (!_disposed)
        {
            UdpReceiveResult received;
            try { received = await _discovery!.ReceiveAsync().ConfigureAwait(false); }
            catch (Exception e) when (e is SocketException or ObjectDisposedException) { if (_disposed) return; continue; }
            if (Encoding.UTF8.GetString(received.Buffer) != DiscoveryQuery) continue;
            try { await _discovery.SendAsync(reply, reply.Length, received.RemoteEndPoint).ConfigureAwait(false); }
            catch (Exception e) when (e is SocketException or ObjectDisposedException) { }
        }
    }

    private Player[] LocalPlayers()
    {
        lock (_gate) return _players.Where(player => !player.Remote).ToArray();
    }

    private Connection[] ClientsSnapshot()
    {
        lock (_gate) return _clients.ToArray();
    }

    private void BroadcastToClients(byte kind, Action<BinaryWriter> write, Connection? except)
    {
        foreach (var client in ClientsSnapshot())
            if (!ReferenceEquals(client, except)) TrySend(client, kind, write);
    }

    private static bool TrySend(Connection connection, byte kind, Action<BinaryWriter> write)
    {
        try
        {
            connection.Send(kind, write);
            return true;
        }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException)
        {
            return false;
        }
    }

    private static void WriteFrame(Stream stream, byte kind, Action<BinaryWriter> write)
    {
        using var body = new MemoryStream();
        using (var writer = new BinaryWriter(body, Encoding.UTF8, leaveOpen: true)) write(writer);
        var header = new byte[5];
        BitConverter.TryWriteBytes(header.AsSpan(0, 4), (int)body.Length + 1);
        header[4] = kind;
        stream.Write(header);
        stream.Write(body.GetBuffer(), 0, (int)body.Length);
    }

    private static (byte Kind, byte[] Payload) ReadFrame(Stream stream)
    {
        var header = new byte[4];
        stream.ReadExactly(header);
        var length = BitConverter.ToInt32(header);
        if (length is < 1 or > 64 * 1024 * 1024) throw new IOException("Invalid network frame.");
        var frame = new byte[length];
        stream.ReadExactly(frame);
        return (frame[0], frame[1..]);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _listener?.Stop();
        _discovery?.Dispose();
        _server?.Dispose();
        foreach (var client in ClientsSnapshot()) client.Dispose();
        foreach (var pending in _pendingCreates.Values) pending.TrySetCanceled();
    }

    private sealed class Connection(TcpClient client) : IDisposable
    {
        private readonly object _writeGate = new();
        private readonly NetworkStream _stream = client.GetStream();

        public void Send(byte kind, Action<BinaryWriter> write)
        {
            lock (_writeGate) WriteFrame(_stream, kind, write);
        }

        public async Task<(byte Kind, byte[] Payload)> ReadAsync()
        {
            var header = new byte[4];
            await _stream.ReadExactlyAsync(header).ConfigureAwait(false);
            var length = BitConverter.ToInt32(header);
            if (length is < 1 or > 64 * 1024 * 1024) throw new IOException("Invalid network frame.");
            var frame = new byte[length];
            await _stream.ReadExactlyAsync(frame).ConfigureAwait(false);
            return (frame[0], frame[1..]);
        }

        public void Dispose() => client.Dispose();
    }
}
