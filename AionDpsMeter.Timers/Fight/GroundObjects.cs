// aion2-overlay fork: new file (see FORK_CHANGES.md).
namespace AionDpsMeter.Timers.Fight;

/// <summary>
/// Area skills that leave an object on the ground (Blizzard, Chilling Wind, Fire Wall, Holy Aura) hit from the object's own
/// entity. Near the fight the game says whose it is (41 36); away from it (29.11: the party on a boss, the user running by)
/// it does not, and every object became an unnamed "Player_…" row for two seconds. Such an object is its caster's: the
/// party member of the skill's class — the one hitting the same target when two share the class.
/// </summary>
public sealed class GroundObjects
{
    /// <summary>Skill code / 10 000 of the skills seen hitting from ground objects (packet recordings of 29.11).</summary>
    public static readonly IReadOnlySet<int> Skills = new HashSet<int> { 1520, 1528, 1539, 1715 };

    private static readonly TimeSpan OnTarget = TimeSpan.FromSeconds(15);

    public readonly record struct Who(long Id, bool Named, bool IsUser, bool InParty, int ClassId);

    private readonly Lock gate = new();
    private readonly Dictionary<long, (long Target, DateTime At)> lastHit = [];

    public static bool IsObjectSkill(int skillCode) => Skills.Contains(skillCode / 10_000);

    /// <summary>A player's hit: who was hitting what, to tell two casters of one class apart.</summary>
    public void Hit(long attacker, long target, DateTime at)
    {
        lock (gate) lastHit[attacker] = (target, at);
    }

    /// <summary>The owner of an unnamed hitter outside the party using a ground-object skill; null when not one or unclear.</summary>
    public long? OwnerOf(Who actor, int skillCode, long target, IEnumerable<Who> players, DateTime at)
    {
        if (!IsObjectSkill(skillCode) || actor.Named || actor.IsUser || actor.InParty) return null;
        var classId = skillCode / 1_000_000;
        var casters = players.Where(p => p.Id != actor.Id && (p.InParty || p.IsUser) && p.ClassId == classId).ToList();
        if (casters.Count == 1) return casters[0].Id;
        if (casters.Count == 0) return null;
        List<Who> onIt;
        lock (gate)
            onIt = casters.Where(p => lastHit.TryGetValue(p.Id, out var h) && h.Target == target && at - h.At <= OnTarget && at >= h.At).ToList();
        return onIt.Count == 1 ? onIt[0].Id : null;
    }
}
