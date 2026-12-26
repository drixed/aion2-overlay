using AionDpsMeter.Timers.Runtime;

namespace AionDpsMeter.Timers.Tests.Runtime;

public class ExitWatchdogTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task A_program_that_did_not_close_is_ended_after_saving()
    {
        var steps = new List<string>();
        var ended = new TaskCompletionSource();
        new ExitWatchdog(() => steps.Add("save"), () => { steps.Add("end"); ended.TrySetResult(); })
            .Arm(TimeSpan.FromMilliseconds(50), TimeSpan.FromSeconds(1));
        await ended.Task.WaitAsync(Limit, TestContext.Current.CancellationToken);
        Assert.Equal(["save", "end"], steps);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task It_ends_even_when_saving_hangs_or_fails(bool hangs)
    {
        var ended = new TaskCompletionSource();
        new ExitWatchdog(() => { if (hangs) Thread.Sleep(Timeout.Infinite); throw new InvalidOperationException(); }, () => ended.TrySetResult())
            .Arm(TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(100));
        await ended.Task.WaitAsync(Limit, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Armed_twice_it_ends_once_and_not_before_its_time()
    {
        var ends = 0;
        var dog = new ExitWatchdog(() => { }, () => Interlocked.Increment(ref ends));
        dog.Arm(TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1));
        dog.Arm(TimeSpan.FromMilliseconds(1), TimeSpan.FromSeconds(1));
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal(0, ends);
        await Task.Delay(1500, TestContext.Current.CancellationToken);
        Assert.Equal(1, ends);
    }
}
