// aion2-overlay fork: new file (see FORK_CHANGES.md).
namespace AionDpsMeter.Timers.Runtime;

/// <summary>
/// Ends a meter that was closed but is still running: on 24.12.2026 its main window closed at 13:33, an error of a closed
/// window broke the exit half-way, and the process ran on without a window for two days, busy with that error. Armed when
/// the meter starts to close; a normal exit is over long before the time is up, and the (background) thread dies with it.
/// </summary>
/// <param name="save">What the normal exit saves; may hang or fail.</param>
/// <param name="end">Ends the process.</param>
public sealed class ExitWatchdog(Action save, Action end)
{
    private int armed;

    /// <param name="wait">How long the meter may take to close by itself.</param>
    /// <param name="saveLimit">How long saving may take then.</param>
    public void Arm(TimeSpan wait, TimeSpan saveLimit)
    {
        if (Interlocked.Exchange(ref armed, 1) == 1) return;
        new Thread(() =>
        {
            Thread.Sleep(wait);
            var saving = new Thread(() => { try { save(); } catch (Exception) { /* it ends anyway */ } }) { IsBackground = true, Name = "exit-save" };
            saving.Start();
            saving.Join(saveLimit);
            end();
        }) { IsBackground = true, Name = "exit-watchdog" }.Start();
    }
}
