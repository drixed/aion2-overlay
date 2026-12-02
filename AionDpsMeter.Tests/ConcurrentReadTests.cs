// aion2-overlay fork: new file (see FORK_CHANGES.md).
using System.Reflection;
using AionDpsMeter.Core.Models;
using AionDpsMeter.Services.Services.Entity;
using AionDpsMeter.Services.Services.Session;
using AionDpsMeter.Services.Services.Session.Persistence;
using AionDpsMeter.Services.Services.Timed;
using Microsoft.Extensions.Logging.Abstractions;

namespace AionDpsMeter.Tests;

/// <summary>
/// The meter closed by itself (Windows event log, 20.11 twice, 22.11, 30.11, 02.12): the history window copied the running
/// fight while the packet thread was adding to it — "Collection was modified" on the UI thread ends the app.
/// </summary>
public sealed class ConcurrentReadTests
{
    private const int Boss = 100, Me = 42;
    private static readonly CharacterClass Sorcerer = new() { Id = 15, Name = "Sorcerer" };

    public class NothingProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? m, object?[]? args) =>
            m!.ReturnType == typeof(void) || !m.ReturnType.IsValueType ? null : Activator.CreateInstance(m.ReturnType);
    }

    private static T Nothing<T>() where T : class => DispatchProxy.Create<T, NothingProxy>();

    private static async Task ReadWhileWriting(Action<int> write, Action read)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var writer = Task.Run(() => { for (var i = 0; !stop.IsCancellationRequested; i++) { write(i); if (i % 50 == 0) Thread.Yield(); } });
        try { while (!stop.IsCancellationRequested) read(); }
        finally { await stop.CancelAsync(); await writer; }
    }

    [Fact]
    public async Task The_running_fight_can_be_copied_while_hits_and_buffs_come_in()
    {
        var entities = new EntityTracker();
        var mob = entities.CreateOrUpdateTargetEntity(Boss, 2600089, 1_000_000_000);
        mob.HpCurrent = 1_000_000_000;
        var sessions = new CombatSessionManager(entities, NullLoggerFactory.Instance, TestAppSettingsService.Create(),
            Nothing<ICombatHistoryStore>(), Nothing<IPlayerBuffStackTracker>(), Nothing<ITimedEventTracker>(), Nothing<ITimedEventTracker>());

        void Write(int i)
        {
            if (i > 20_000) return; // enough: a longer fight only makes each copy slower
            var at = DateTime.Now;
            var who = entities.GetOrCreateSessionPlayer(Me + i % 8);
            sessions.ProcessDamageEvent(new PlayerDamage { DateTime = at, Damage = 100, SourceEntity = who, TargetEntity = mob, CharacterClass = Sorcerer, Skill = new Skill { Id = 15010000 + i % 30, Name = "Удар" } });
            sessions.ProcessBuffEvent(new BuffEvent { EntityId = who.Id, BuffId = i % 20, BuffName = "Баф", AppliedAt = at, DurationMs = 50 });
        }

        Write(0);
        Assert.NotNull(sessions.GetActiveSnapshot());
        await ReadWhileWriting(Write, () => Assert.NotEmpty(sessions.GetActiveSnapshot()!.PlayerStats));
    }

    [Fact]
    public async Task The_player_table_can_be_read_while_players_appear_and_go()
    {
        // 02.12 22:44: "Boss panel could not read the fight: Index was outside the bounds" in EntityTracker.PlayerEntities
        var entities = new EntityTracker();
        await ReadWhileWriting(
            i => { entities.GetOrCreateSessionPlayer(i % 5_000); entities.GetOrCreateTargetEntity(i % 5_000); },
            () => { _ = entities.PlayerEntities; _ = entities.TargetEntities; _ = entities.GetPlayerEntity(7); });
    }

    [Fact]
    public void Players_are_listed_in_the_order_they_appeared()
    {
        var entities = new EntityTracker();
        foreach (var id in new[] { 900, 3, 41_000, 12 }) { entities.GetOrCreateSessionPlayer(id); Thread.Sleep(20); }
        Assert.Equal([900, 3, 41_000, 12], entities.PlayerEntities.Select(p => p.Id));
    }
}
