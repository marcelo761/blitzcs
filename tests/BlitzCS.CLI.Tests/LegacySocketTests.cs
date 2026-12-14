using System.Net;
using System.Net.Sockets;
using static Blitz3DCS.Runtime.LegacyStreams;
using Xunit;

namespace BlitzCS.CLI.Tests;

public sealed class LegacySocketTests
{
    private const int Loopback = 0x7f000001;

    [Fact]
    public void AddressesUseNetworkOrderAndOneBasedIndices()
    {
        Assert.Equal("192.168.1.1", DottedIP(unchecked((int)0xc0a80101)));
        Assert.Equal(1, CountHostIPs("127.0.0.1"));
        Assert.Equal(Loopback, HostIP(1));
        Assert.Equal(0, HostIP(0));
        Assert.Equal(0, HostIP(2));
    }

    [Fact]
    public void DatagramInputAndOutputAreSeparateAndTimeoutPreservesUnreadData()
    {
        var a = CreateUDPStream();
        var b = CreateUDPStream();
        try
        {
            Assert.Equal(0, RecvUDPMsg(b));
            Assert.Equal(0, UDPStreamIP(a));
            Assert.Throws<ArgumentException>(() => CloseFile(a));
            WriteInt(a, 42);
            WriteString(a, "Olá");
            SendUDPMsg(a, Loopback, UDPStreamPort(b));
            UDPTimeouts(1000);
            Assert.Equal(Loopback, RecvUDPMsg(b));
            Assert.Equal(UDPStreamPort(a), UDPMsgPort(b));
            Assert.Equal(Loopback, UDPMsgIP(b));
            Assert.Equal(42, ReadInt(b));
            WriteByte(b, 240);
            SendUDPMsg(b, UDPMsgIP(b), UDPMsgPort(b));
            Assert.Equal(Loopback, RecvUDPMsg(a));
            Assert.Equal(240, ReadByte(a));
            UDPTimeouts(0);
            Assert.Equal(0, RecvUDPMsg(b));
            Assert.Equal("Olá", ReadString(b));
            Assert.Equal(1, Eof(b));
            WriteShort(a, 7);
            SendUDPMsg(a, Loopback);
            UDPTimeouts(1000);
            Assert.Equal(Loopback, RecvUDPMsg(a));
            Assert.Equal(2, ReadAvail(a));
            Assert.Equal(7, ReadShort(a));
        }
        finally { UDPTimeouts(0); CloseUDPStream(a); CloseUDPStream(b); }
    }

    [Fact]
    public void ServerOwnsAcceptedStreamsOnly()
    {
        using var reservation = new TcpListener(IPAddress.Loopback, 0);
        reservation.Start();
        var port = ((IPEndPoint)reservation.LocalEndpoint).Port;
        reservation.Stop();
        var server = CreateTCPServer(port);
        Assert.NotEqual(0, server);
        var client = 0;
        try
        {
            Assert.Equal(0, AcceptTCPStream(server));
            client = OpenTCPStream("127.0.0.1", port);
            TCPTimeouts(1000, 1000);
            var accepted = AcceptTCPStream(server);
            Assert.NotEqual(0, accepted);
            Assert.Equal(port, TCPStreamPort(client));
            Assert.Equal(Loopback, TCPStreamIP(accepted));
            WriteInt(client, 17);
            Assert.Equal(17, ReadInt(accepted));
            WriteLine(accepted, "ok");
            Assert.Equal("ok", ReadLine(client));
            CloseTCPServer(server);
            server = 0;
            Assert.Throws<ArgumentException>(() => ReadAvail(accepted));
            Assert.True(SpinWait.SpinUntil(() => Eof(client) == 1, TimeSpan.FromSeconds(2)));
        }
        finally { CloseTCPServer(server); CloseTCPStream(client); TCPTimeouts(10000, 0); }
    }
}
