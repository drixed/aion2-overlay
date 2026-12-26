using AionDpsMeter.Core.GameData.Services;
using AionDpsMeter.Core.Models;
using AionDpsMeter.Services.Models;
using AionDpsMeter.Services.PacketProcessing.Routing;
using AionDpsMeter.Services.PacketProcessing.Shared;
using AionDpsMeter.Services.Services.Entity;
using AionDpsMeter.Services.Services.Session;
using Microsoft.Extensions.Logging;

namespace AionDpsMeter.Services.PacketProcessing.Processors
{
    [PacketOpcode(PacketOpcodes.Damage)]
    public sealed class DamagePacketProcessor : IOpcodeProcessor
    {
        private const int CriticalDamageType = 3;
        private readonly GameDataProvider gameData;
        private readonly EntityTracker entityTracker;
        private readonly CombatSessionManager sessionManager;
        private readonly ILogger<DamagePacketProcessor> logger;

        public DamagePacketProcessor(EntityTracker entityTracker, CombatSessionManager sessionManager, ILogger<DamagePacketProcessor> logger)
        {
            this.entityTracker = entityTracker ?? throw new ArgumentNullException(nameof(entityTracker));
            this.logger = logger ?? throw new ArgumentNullException(nameof(logger));
            this.gameData = GameDataProvider.Instance;
            this.sessionManager = sessionManager;
        }


        public void Process(Packet packet)
        {
            var parsed = Parse(packet.Data);
            if (!parsed.IsValid)
            {
                logger.LogDebug("04-38 parsing failed: {Result}", parsed.Result);
                return;
            }

            var d = parsed.Data!; // aion2-overlay fork: every hit, also a mob's on a player (death recap)
            Fork.CombatFeed.PublishHit(new Fork.RawHit(d.ActorId, d.TargetId, d.Damage, d.SkillCode, d.IsCritical, d.Timestamp));
            var playerDamage = BuildPlayerDamage(parsed.Data!);
            if (playerDamage != null)
            {
                Fork.CombatFeed.PublishDamage(playerDamage); // aion2-overlay fork
                sessionManager.ProcessDamageEvent(playerDamage);
            }
        }

        private PlayerDamage? BuildPlayerDamage(DamagePacketData data)
        {
            if (gameData.IsHealingSkill(data.SkillCode))
            {
                Fork.CombatFeed.PublishHeal(new Fork.HealEvent(data.ActorId, data.TargetId, data.Damage, data.SkillCode, data.Timestamp)); // aion2-overlay fork
                return null;
            }
            CharacterClass? characterClass;
            if (!gameData.IsTheostone(data.SkillCode))
            {
                characterClass = gameData.GetClassBySkillCode(data.SkillCode);
                if (characterClass == null)
                {
                    logger.LogWarning("Unknown class for skill code: {SkillCode}", data.SkillCode);
                    return null;
                }
            }
            else
            {
                var player = entityTracker.GetPlayerEntity(data.ActorId);
                if (player == null)
                {
                    logger.LogWarning("Unknown player for theostone code: {SkillCode}", data.SkillCode);
                    return null;
                }
                characterClass = player.CharacterClass;
            }

            return new PlayerDamage
            {
                DateTime = data.Timestamp,
                SourceEntity = entityTracker.GetOrCreateSessionPlayer(data.ActorId, characterClass!),
                TargetEntity = entityTracker.GetOrCreateTargetEntity(data.TargetId),
                Skill = gameData.GetSkillOrDefault(data.SkillCode),
                SkillActionUid = data.SkillActionUid,
                CharacterClass = characterClass!,
                Damage = data.Damage,
                AttackSpeed = Math.Max(0, (data.AttackSpeed - 10_000d) / 1_00d),
                IsCritical = data.IsCritical,
                IsBackAttack = data.IsBackAttack,
                IsPerfect = data.IsPerfect,
                IsDoubleDamage = data.IsDoubleDamage,
                IsParry = data.IsParry,
                IsFrontAttack = data.IsFrontAttack,
                MultihitCunt = data.MultihitCount,
                MultihitDamage = data.MultihitDamageArray.Sum()
            };
        }

        private ParsedDamagePacket Parse(byte[] packet)
        {

            var reader = new PacketReader(packet);

            reader.ReadVarInt(); //len
            reader.ReadU16();    //opcode

            var targetId = reader.ReadVarInt();
            var mask = reader.ReadU16();
            if ((mask & 0x04) == 0) return Fail(PacketProcessResult.SWITH_VALUE_ERROR);
            var actorId = reader.ReadVarInt();
            var self = actorId == targetId; // aion2-overlay fork: a self-heal is read on to its amount (upstream dropped it)

            var skillCode = reader.ReadU32();
            if (self && !gameData.IsHealingSkill((int)skillCode)) return Fail(PacketProcessResult.ACTORID_EQUALS_TARGETID);
            // aion2-overlay fork: a monster's skill (1 000 000–9 999 999) is still read to its damage for the death recap
            // — but a godstone's proc (3 000 000–3 099 999) is the player's damage: counted as a monster's, it was lost (upstream's dump test, 12.2026)
            var monsterSkill = skillCode is >= 1_000_000 and <= 9_999_999 && !gameData.IsTheostone((int)skillCode);
            if (!monsterSkill && !DataValidationHelper.IsReasonableSkillCode((int)skillCode)) return Fail(PacketProcessResult.SKILLCODE_ERROR);
            var skillActionUid = reader.ReadU8();
            if ((mask & 0x01) != 0)
            {
                reader.ReadU32();
            }
            var damageType = reader.ReadU8();
            SpecialFlags specialFlags;
            try { specialFlags = ReadSpecialBytesBlock(reader, mask); }
            catch (Exception ex) when (monsterSkill && ex is Shared.Exceptions.PacketParseException or Shared.Exceptions.PacketProcessException)
            {
                return Fail(PacketProcessResult.SKILLCODE_ERROR); // aion2-overlay fork: not worth an error log
            }
            var rawAttackSpeed = reader.ReadVarInt();

            uint damage = reader.ReadVarInt(); // mask & 0x04, checked above
            // aion2-overlay fork: the healing check's log, and a self-heal counted as one
            if (!monsterSkill) Fork.HealProbe.Record("hit", (int)actorId, (int)targetId, (int)skillCode, damageType, damage, entityTracker.GetPlayerEntity((int)targetId) is not null);
            if (self)
            {
                Fork.CombatFeed.PublishHeal(new Fork.HealEvent((int)actorId, (int)targetId, damage, (int)skillCode, DateTime.Now));
                return Fail(PacketProcessResult.ACTORID_EQUALS_TARGETID);
            }
            if (monsterSkill) // aion2-overlay fork: to the death recap only; the meter itself ignores these as before
            {
                Fork.CombatFeed.PublishHit(new Fork.RawHit((int)actorId, (int)targetId, damage, (int)skillCode, damageType == CriticalDamageType, DateTime.Now));
                return Fail(PacketProcessResult.SKILLCODE_ERROR);
            }

            int extraHitsCount = 0;
            List<int> multihitDamageList = new List<int>();
            // aion2-overlay fork: some packets end before this optional tail (Nov 2026: "Need 1 bytes but only 0 remain",
            // ~200 an evening); the hit's own damage is read already, so keep it without the extra hits instead of
            // dropping the whole hit.
            try
            {
                if ((mask & 0x08) != 0) reader.ReadU32();
                if ((mask & 0x10) != 0) reader.ReadBit();
                if ((mask & 0x20) != 0)
                {
                    extraHitsCount = (int)reader.ReadVarInt();
                    for (int i = 0; i < extraHitsCount; i++)
                    {
                        multihitDamageList.Add((int)reader.ReadVarInt());
                    }
                }
            }
            catch (Shared.Exceptions.PacketParseException)
            {
                extraHitsCount = 0;
                multihitDamageList.Clear();
            }

            var data = new DamagePacketData
            {
                TargetId = (int)targetId,
                ActorId = (int)actorId,
                SkillCode = (int)skillCode,
                SkillActionUid = skillActionUid,
                DamageType = damageType,
                Damage = damage,
                IsCritical = damageType == CriticalDamageType,
                IsBackAttack = specialFlags.IsBackAttack,
                IsFrontAttack = specialFlags.IsFrontAttack,
                IsParry = specialFlags.IsParry,
                IsPerfect = specialFlags.IsPerfect,
                IsDoubleDamage = specialFlags.IsDoubleDamage,
                AttackSpeed = (int)rawAttackSpeed,
                MultihitCount = extraHitsCount,
                MultihitDamageArray = multihitDamageList.ToArray()
            };

            return new ParsedDamagePacket(data, PacketProcessResult.SUCCES);

        }

        private SpecialFlags ReadSpecialBytesBlock(PacketReader reader, int mask)
        {
            SpecialFlags flags = new SpecialFlags();
            if ((mask & 0x02) != 0)
            {
                flags.IsParry = reader.ReadBit();
                flags.IsParry = reader.ReadBit();
                flags.IsPerfect = reader.ReadBit();
                flags.IsDoubleDamage = reader.ReadBit();
                reader.ReadBit();
                reader.ReadBit(); //isRestoration
                reader.ReadVarInt(); // RestorationHp
                reader.ReadBit();
                var attackAngle = reader.ReadU8();
                flags.IsBackAttack = (attackAngle & 0x01) != 0;
                flags.IsFrontAttack = (attackAngle & 0x02) != 0;
            }

            reader.ReadU32(); // unknown
            reader.ReadU32(); //unknown tail bytes
            return flags;
        }


        private static ParsedDamagePacket Fail(PacketProcessResult result) => new(null, result);
        private record ParsedDamagePacket(DamagePacketData? Data, PacketProcessResult Result)
        {
            public bool IsValid => Result == PacketProcessResult.SUCCES;
        }

        private struct SpecialFlags
        {
            public bool IsBackAttack { get; set; }
            public bool IsFrontAttack { get; set; }
            public bool IsParry { get; set; }
            public bool IsPerfect { get; set; }
            public bool IsDoubleDamage { get; set; }
        }

    }
}
