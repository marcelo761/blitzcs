using System.Net;
using System.Net.Sockets;
using Blitz3DCS.Runtime;
using BlitzCS.LegacyRuntime;
using Xunit;

namespace BlitzCS.CLI.Tests;

public sealed class LegacyCompatCoverageTests
{
    [Fact]
    public void CommandLine_returns_non_null_string()
    {
        var cmd = LegacySystem.CommandLine();
        Assert.NotNull(cmd);
    }

    [Fact]
    public void LegacyNetwork_host_join_send_receive_and_delete_player_round_trip_on_loopback()
    {
        var prevPort = Environment.GetEnvironmentVariable("BLITZCS_NET_PORT");
        var port = AllocateFreePort();
        Environment.SetEnvironmentVariable("BLITZCS_NET_PORT", port.ToString());
        LegacyNetwork.StopNetGame();
        try
        {
            Assert.Equal(2, LegacyNetwork.HostNetGame("blitzcs-compat-loopback"));
            Assert.Throws<InvalidOperationException>(() => LegacyNetwork.HostNetGame("duplicate"));
            var hostPlayer = LegacyNetwork.CreateNetPlayer("host");
            Assert.NotEqual(0, hostPlayer);
            Assert.Equal("host", LegacyNetwork.NetPlayerName(hostPlayer));
            Assert.Equal(1, LegacyNetwork.NetPlayerLocal(hostPlayer));

            using (var peer = NetSession.TryJoin("blitzcs-compat-loopback", "127.0.0.1", port))
            {
                Assert.NotNull(peer);
                var peerPlayer = peer.CreatePlayer("peer");
                Assert.NotEqual(0, peerPlayer);
                Assert.True(WaitForLegacyMessage(100));
                Assert.Equal(peerPlayer, LegacyNetwork.NetMsgFrom());
                Assert.Equal("peer", LegacyNetwork.NetPlayerName(peerPlayer));
                Assert.Equal(0, LegacyNetwork.NetPlayerLocal(peerPlayer));

                Assert.Equal(1, LegacyNetwork.SendNetMsg(42, "ping", hostPlayer, peerPlayer));
                Assert.True(WaitForPeerMessage(peer, 42));
                Assert.Equal("ping", peer.MessageData);

                Assert.True(peer.Send(43, "pong", peerPlayer, hostPlayer));
                Assert.True(WaitForLegacyMessage(43));
                Assert.Equal(43, LegacyNetwork.NetMsgType());
                Assert.Equal("pong", LegacyNetwork.NetMsgData());
                Assert.Equal(peerPlayer, LegacyNetwork.NetMsgFrom());
                Assert.Equal(hostPlayer, LegacyNetwork.NetMsgTo());

                LegacyNetwork.DeleteNetPlayer(hostPlayer);
                Assert.True(WaitForPeerMessage(peer, 101));
                Assert.Equal(hostPlayer, peer.MessageFrom);
            }
            LegacyNetwork.StopNetGame();

            // Verify JoinNetGame succeeds against a live host session.
            using var host = NetSession.TryHost("blitzcs-compat-join", port)
                ?? throw new InvalidOperationException("Host setup failed.");
            Assert.Equal(1, LegacyNetwork.JoinNetGame("blitzcs-compat-join", "127.0.0.1"));
            var joined = LegacyNetwork.CreateNetPlayer("joiner");
            Assert.NotEqual(0, joined);
            Assert.True(WaitForPeerMessage(host, 100));
            LegacyNetwork.DeleteNetPlayer(joined);
        }
        finally
        {
            LegacyNetwork.StopNetGame();
            Environment.SetEnvironmentVariable("BLITZCS_NET_PORT", prevPort);
        }
    }

    private static int AllocateFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static bool WaitForLegacyMessage(int expectedType)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            if (LegacyNetwork.RecvNetMsg() == 1 && LegacyNetwork.NetMsgType() == expectedType) return true;
            Thread.Sleep(10);
        }
        return false;
    }

    private static bool WaitForPeerMessage(NetSession session, int expectedType)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            if (session.Receive() && session.MessageType == expectedType) return true;
            Thread.Sleep(10);
        }
        return false;
    }
}
