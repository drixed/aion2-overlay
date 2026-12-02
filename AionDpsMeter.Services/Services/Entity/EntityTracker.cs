using AionDpsMeter.Core.Models;
using System.Collections.Concurrent;
using System.Diagnostics;

namespace AionDpsMeter.Services.Services.Entity
{
  
    public sealed class EntityTracker
    {
        // Fired when a summon is registered: (summonId, ownerId)
        public event Action<int, int>? SummonRegistered;

        // aion2-overlay fork: in the order they appeared, as the plain dictionary gave them
        public List<Player> PlayerEntities => sessionPlayers.Values.OrderBy(p => p.CreatedAt).ToList();
        public List<Mob> TargetEntities => targetEntities.Values.ToList();
        public int PlayerEntityCount => sessionPlayers.Count;
        public int TargetEntityCount => targetEntities.Count;
        public int SummonCount => summons.Count;

        // aion2-overlay fork: concurrent — the packet thread writes while the windows read; with plain dictionaries a read in
        // that moment threw ("Index was outside the bounds", "Collection was modified") and could end the whole app

        // Session id -> player.
        private readonly ConcurrentDictionary<int, Player> sessionPlayers = new();

        // Global id -> player.
        private readonly ConcurrentDictionary<int, Player> globalPlayers = new();

        private readonly ConcurrentDictionary<int, Mob> targetEntities = new();
        private readonly ConcurrentDictionary<int, int> summons = new(); // summonId -> ownerId

        private string currentUserName = string.Empty;

        /// <summary>aion2-overlay fork: the played character's server as the map entry names it (33 36, the game's word about
        /// me); the party data and the restored profile named another one, and the boss timers split between the two.</summary>
        public string OwnServerName { get; private set; } = string.Empty;

        public void SetOwnServer(string serverName)
        {
            if (!string.IsNullOrEmpty(serverName)) OwnServerName = serverName;
        }

        private const int UnknownEntityHpThreshold = 1_000_000;


        // ----- Targets (mobs) --------------------------------------------------

        public Mob GetOrCreateTargetEntity(int entityId)
        {
            if (targetEntities.TryGetValue(entityId, out var entity)) return entity;

            entity = new Mob { Id = entityId };
            targetEntities[entityId] = entity;
            return entity;
        }

        public bool IsIdentifiedPlayer(int entityId) => sessionPlayers.TryGetValue(entityId, out var player) && player.IsIdentified;

        public bool IsCurrentPlayer(int entityId) => sessionPlayers.TryGetValue(entityId, out var player) && player.IsUser;


        public bool UpdateTargetEntityHpCurrent(int entityId, long hpCurrent)
        {
            if (!targetEntities.TryGetValue(entityId, out var entity))
            {
                if (hpCurrent < UnknownEntityHpThreshold) return false;
                entity = CreateOrUpdateTargetEntity(entityId, 0, 0);
            }

            entity.HpCurrent = hpCurrent;
            if (entity.HpCurrent > entity.HpTotal + 10_000_000)
            {
                entity.HpTotal = entity.HpCurrent;
            }
            return true;
        }

        public Mob CreateOrUpdateTargetEntity(int entityId, int mobCode, long hpTotal = 0)
        {
            if (targetEntities.TryGetValue(entityId, out var entity))
            {
                entity.MobCode = mobCode;
                if (hpTotal > 0) entity.HpTotal = hpTotal;
                return entity;
            }

            var mob = new Mob
            {
                Id = entityId,
                MobCode = mobCode,
                HpTotal = hpTotal,
            };

            targetEntities[entityId] = mob;
            return mob;
        }

        public Core.Models.Entity? GetTargetEntity(int entityId) => targetEntities.GetValueOrDefault(entityId);

        public Mob? GetTargetMob(int entityId) => targetEntities.GetValueOrDefault(entityId);

        // ----- Flow 1: server sends a player tied to a session id --------------

        public Player GetOrCreateSessionPlayer(int sessionId, CharacterClass? characterClass = null)
        {
            if (sessionPlayers.TryGetValue(sessionId, out var player))
            {
                // aion2-overlay fork: the class follows the skills the player uses (a skill code names its class); the first class
                // used to win for good, and one taken over from a wrong party link made a Gladiator a Sorcerer (see FORK_CHANGES.md)
                // — but by the most used one: another class's buff ticking under a player's id (a Chanter's Protection Circle, a
                // Templar's seal) brings that class's skill code, and taking the last code recoloured rows "like a rainbow"
                if (characterClass != null) player.CharacterClass = VoteClass(player, characterClass);
                return player;
            }

            player = new Player
            {
                Id = sessionId,
                Name = $"Player_{sessionId}",
                CharacterClass = characterClass,
            };

            sessionPlayers[sessionId] = player;
            if (characterClass != null) VoteClass(player, characterClass);
            CleanupUnidSessionPlayers();
            return player;
        }

        // aion2-overlay fork: how many hits each class's skill codes brought per player (a new player object starts afresh)
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Player, Dictionary<long, (CharacterClass Class, int Hits)>> classVotes = new();

        private CharacterClass VoteClass(Player player, CharacterClass used)
        {
            var votes = classVotes.GetOrCreateValue(player);
            votes[used.Id] = (used, votes.TryGetValue(used.Id, out var v) ? v.Hits + 1 : 1);
            var current = player.CharacterClass;
            var best = votes.Values.MaxBy(x => x.Hits);
            // a tie keeps the class shown
            return current != null && votes.TryGetValue(current.Id, out var mine) && mine.Hits >= best.Hits ? current : best.Class;
        }

        public void CleanupUnidSessionPlayers()
        {
            var toRemove = sessionPlayers.Where(r=>!r.Value.IsIdentified && r.Value.CreatedAt < DateTime.Now.AddMinutes(-10)).ToList();
            foreach (var kvp in toRemove) sessionPlayers.TryRemove(kvp.Key, out _);
        }

        public void SetSessionPlayerName(int sessionId, string name, int combatPower, string serverName = "", bool isUser = false)
        {
            if (sessionPlayers.TryGetValue(sessionId, out var existing) && existing.IsIdentified && existing.Name != name)
            {
                // Same session id, but it was already confirmed as a different
                // player - the id has been reused for someone else. Drop the
                // stale entity (and whatever it was linked to) and start fresh.
                sessionPlayers.TryRemove(sessionId, out _);
            }

            var player = GetOrCreateSessionPlayer(sessionId);

            player.Name = name;
            if(combatPower > 0) player.CombatPower = combatPower;
            if (!string.IsNullOrEmpty(serverName)) player.ServerName = serverName;
            player.IsIdentified = true;
            player.IsUser = isUser || name == currentUserName;

            if (isUser) SetCurrentUser(name);
            TryFallbackLinkByName(name);
        }

        public Player? GetPlayerEntity(int sessionId) => sessionPlayers.GetValueOrDefault(sessionId);

        // ----- Flow 2: server sends global player metadata, any time -----------

        public void RegisterOrUpdateGlobalPlayer(Player data)
        {
            var globalId = data.Id;

            if (!globalPlayers.TryGetValue(globalId, out var identity))
            {
                identity = new Player { Id = globalId };
                globalPlayers[globalId] = identity;
            }

            identity.Name = data.Name;
            identity.CharacterLevel = data.CharacterLevel;
            identity.CombatPower = data.CombatPower;
            if (data.GearScore > 0) identity.GearScore = data.GearScore; // aion2-overlay fork
            identity.ServerId = data.ServerId;
            identity.ServerName = data.ServerName;
            if (data.CharacterClass != null) identity.CharacterClass = data.CharacterClass;
            identity.IsIdentified = true;
            identity.IsUser = identity.IsUser || identity.Name == currentUserName;

            PropagateIdentityToLinkedSessions(globalId);
            TryFallbackLinkByName(identity.Name);
        }

        // ----- Flow 3: packet carries both a global id and a session id --------

        public void LinkSessionToGlobalPlayer(int globalId, int sessionId)
        {
            var session = GetOrCreateSessionPlayer(sessionId);
            session.GlobalId = globalId;

            if (!globalPlayers.TryGetValue(globalId, out var identity))
            {
            
                identity = new Player
                {
                    Id = globalId,
                    Name = session.Name,
                    CharacterLevel = session.CharacterLevel,
                    CombatPower = session.CombatPower,
                    GearScore = session.GearScore, // aion2-overlay fork
                    ServerId = session.ServerId,
                    ServerName = session.ServerName,
                    CharacterClass = session.CharacterClass,
                    IsUser = session.IsUser,
                    IsIdentified = session.IsIdentified,
                };
                globalPlayers[globalId] = identity;
            }

            ApplyIdentity(session, identity);
        }

        private void PropagateIdentityToLinkedSessions(int globalId)
        {
            if (!globalPlayers.TryGetValue(globalId, out var identity)) return;

            foreach (var session in sessionPlayers.Values)
            {
                if (session.GlobalId == globalId) ApplyIdentity(session, identity);
            }
        }

        private static void ApplyIdentity(Player session, Player identity)
        {   
            // Only a confirmed (server-given) name should ever overwrite a session's name.
            if (identity.IsIdentified)
            {
                session.Name = identity.Name;
                session.IsIdentified = true;
            }

            session.CharacterLevel = identity.CharacterLevel;
            session.CombatPower = identity.CombatPower;
            if (identity.GearScore > 0) session.GearScore = identity.GearScore; // aion2-overlay fork
            session.ServerId = identity.ServerId;
            if (!string.IsNullOrEmpty(identity.ServerName)) session.ServerName = identity.ServerName;
            session.CharacterClass ??= identity.CharacterClass;
            session.IsUser = session.IsUser || identity.IsUser;
            session.GlobalId = identity.Id;
        }

        // Link packets are sometimes missing entirely. As a fallback, if we
        // see the same name show up on both an unlinked session player and a
        // global identity, assume they're the same person and link them.
        private void TryFallbackLinkByName(string name)
        {
            if (string.IsNullOrEmpty(name)) return;

            var session = sessionPlayers.Values.FirstOrDefault(p => p.GlobalId == null && p.Name == name);
            if (session == null) return;

            var identity = globalPlayers.Values.FirstOrDefault(p => p.Name == name);
            if (identity == null) return;

            session.GlobalId = identity.Id;
            ApplyIdentity(session, identity);
        }

        private void SetCurrentUser(string name)
        {
            currentUserName = name;

  
            foreach (var player in sessionPlayers.Values)
            {
                if (player.Name == name) player.IsUser = true;
            }
            foreach (var identity in globalPlayers.Values)
            {
                if (identity.Name == name) identity.IsUser = true;
            }
        }

        // ----- Summons -----------------------------------------------------------

        public void RegisterSummon(int summonId, int ownerId)
        {
            summons[summonId] = ownerId;
            SummonRegistered?.Invoke(summonId, ownerId);
        }

        public bool IsSummon(int entityId) => summons.ContainsKey(entityId);

        public int? GetSummonOwner(int summonId) => summons.TryGetValue(summonId, out var ownerId) ? ownerId : null;

        public void Clear()
        {
            // Players persist across a Clear() (e.g. a new pull in the same session);
            // only per-fight bookkeeping like summons resets.
            summons.Clear();
        }
    }
}