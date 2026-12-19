using BlitzCS.LegacyRuntime;
using Xunit;

namespace BlitzCS.CLI.Tests;

/// <summary>Multiplayer sessions over loopback, checked against bbruntime/multiplay.cpp's message rules.</summary>
public sealed class LegacyNetworkTests
{
    [Fact]
    public void Commands_need_a_started_game_and_name_the_broadcast_player()
    {
        LegacyNetwork.StopNetGame();
        Assert.Throws<InvalidOperationException>(() => LegacyNetwork.RecvNetMsg());
        Assert.Throws<InvalidOperationException>(() => LegacyNetwork.CreateNetPlayer("x"));
        Assert.Equal("<all>", LegacyNetwork.NetPlayerName(0));
        Assert.Equal("<unknown>", LegacyNetwork.NetPlayerName(1234));
        Assert.Equal(0, LegacyNetwork.NetPlayerLocal(1234));
    }

    [Fact]
    public void Players_messages_and_departures_flow_between_host_and_client()
    {
        using var host = NetSession.TryHost("blitzcs-test", 0) ?? throw new InvalidOperationException("Host failed.");
        Assert.Null(NetSession.TryJoin("another-game", "127.0.0.1", host.Port));
        var hostPlayer = host.CreatePlayer("alice");

        using var client = NetSession.TryJoin("blitzcs-test", "127.0.0.1", host.Port)
            ?? throw new InvalidOperationException("Join failed.");
        // Players that existed before the join arrive as message 100.
        Assert.True(client.Receive());
        Assert.Equal(100, client.MessageType);
        Assert.Equal(hostPlayer, client.MessageFrom);
        Assert.Equal("alice", client.PlayerName(hostPlayer));
        Assert.False(client.IsLocal(hostPlayer));

        var clientPlayer = client.CreatePlayer("bob");
        Assert.NotEqual(0, clientPlayer);
        Assert.True(client.IsLocal(clientPlayer));
        Assert.True(WaitFor(host, 100));
        Assert.Equal(clientPlayer, host.MessageFrom);
        Assert.Equal("bob", host.PlayerName(clientPlayer));

        Assert.True(client.Send(7, "hello", clientPlayer, hostPlayer));
        Assert.True(WaitFor(host, 7));
        Assert.Equal("hello", host.MessageData);
        Assert.Equal(clientPlayer, host.MessageFrom);
        Assert.Equal(hostPlayer, host.MessageTo);

        // Player 0 is everyone but the sender; the sending machine never reads its own message.
        Assert.True(host.Send(-56 & 0xff, "to all", hostPlayer, 0));
        Assert.True(WaitFor(client, -56));
        Assert.Equal("to all", client.MessageData);
        Assert.Equal(0, client.MessageTo);
        Assert.False(host.Receive());

        client.DeletePlayer(clientPlayer);
        Assert.True(WaitFor(host, 101));
        Assert.Equal(clientPlayer, host.MessageFrom);
        Assert.Null(host.PlayerName(clientPlayer));

        host.Dispose();
        Assert.True(WaitFor(client, 200));
    }

    [Fact]
    public void A_client_that_disconnects_takes_its_players_with_it()
    {
        using var host = NetSession.TryHost("blitzcs-drop", 0) ?? throw new InvalidOperationException("Host failed.");
        var client = NetSession.TryJoin("blitzcs-drop", "localhost", host.Port) ?? throw new InvalidOperationException("Join failed.");
        var player = client.CreatePlayer("carol");
        Assert.True(WaitFor(host, 100));
        client.Dispose();
        Assert.True(WaitFor(host, 101));
        Assert.Equal(player, host.MessageFrom);
    }

    private static bool WaitFor(NetSession session, int type)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            if (session.Receive() && session.MessageType == type) return true;
            Thread.Sleep(10);
        }
        return false;
    }
}
