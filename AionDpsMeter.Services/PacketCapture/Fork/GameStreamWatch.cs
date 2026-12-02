// aion2-overlay fork: new file (see FORK_CHANGES.md).
namespace AionDpsMeter.Services.PacketCapture.Fork
{
    /// <summary>
    /// Whether the port the meter listens to still carries the game. The game sends a keep-alive (0E 00 36) about 20 times a
    /// second without a pause (43–45 in the two seconds of every correct pick). Upstream's watchdog counted any bytes: a
    /// traffic accelerator (LagZapper) gives a restarted game a new port while another program goes on talking on the old
    /// one, and the meter stayed deaf until it was restarted (03.12.2026).
    /// </summary>
    public sealed class GameStreamWatch
    {
        /// <summary>Between two checks: long enough for a loading screen or a lag, short enough to miss little.</summary>
        public const int CheckEveryMs = 15_000;

        /// <summary>Keep-alives a check must have seen (~300 come); fewer turn up by chance in a large download.</summary>
        private const int Enough = 15;

        private static ReadOnlySpan<byte> KeepAlive => [0x0E, 0x00, 0x36];

        private int seen;

        /// <summary>A TCP payload on the port.</summary>
        public void Saw(ReadOnlySpan<byte> payload)
        {
            if (payload.IndexOf(KeepAlive) >= 0) Interlocked.Increment(ref seen);
        }

        /// <summary>True when the game was heard since the last check; the count starts anew.</summary>
        public bool AliveSinceLastCheck() => Interlocked.Exchange(ref seen, 0) >= Enough;

        public void Reset() => Interlocked.Exchange(ref seen, 0);
    }
}
