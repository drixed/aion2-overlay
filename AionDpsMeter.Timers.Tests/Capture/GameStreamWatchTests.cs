using AionDpsMeter.Services.PacketCapture.Fork;

namespace AionDpsMeter.Timers.Tests.Capture;

public class GameStreamWatchTests
{
    private static readonly byte[] KeepAlive = [0x0E, 0x00, 0x36, 1, 2, 3, 4, 5, 6, 7, 8];
    private static readonly byte[] Other = [0x17, 0x03, 0x03, 0x00, 0x20, 9, 9, 9, 9, 9];

    [Fact]
    public void Another_programs_traffic_on_the_port_is_not_the_game()
    {
        // 03.12: the game was restarted and got a new port from LagZapper; the Epic launcher went on talking on the old one,
        // any bytes counted as alive, and the meter stayed deaf for an hour (no bosses, no damage)
        var watch = new GameStreamWatch();
        for (var i = 0; i < 5_000; i++) watch.Saw(Other);
        Assert.False(watch.AliveSinceLastCheck());
    }

    [Fact]
    public void The_game_is_known_by_its_keep_alives()
    {
        // about 20 a second in every recording; also in the middle of a segment with other packets
        var watch = new GameStreamWatch();
        for (var i = 0; i < 300; i++) watch.Saw(i % 2 == 0 ? KeepAlive : [.. Other, .. KeepAlive]);
        Assert.True(watch.AliveSinceLastCheck());
        Assert.False(watch.AliveSinceLastCheck());                  // counted anew for every check: silence since is noticed
    }

    [Fact]
    public void A_chance_match_in_a_download_is_not_the_game()
    {
        var watch = new GameStreamWatch();
        for (var i = 0; i < 100_000; i++) watch.Saw(Other);
        for (var i = 0; i < 4; i++) watch.Saw(KeepAlive);           // three given bytes turn up in any large download
        Assert.False(watch.AliveSinceLastCheck());
    }

    [Fact]
    public void A_new_stream_starts_from_zero()
    {
        var watch = new GameStreamWatch();
        for (var i = 0; i < 300; i++) watch.Saw(KeepAlive);
        watch.Reset();
        Assert.False(watch.AliveSinceLastCheck());
    }
}
