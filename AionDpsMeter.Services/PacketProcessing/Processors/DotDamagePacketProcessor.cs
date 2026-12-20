using AionDpsMeter.Core.Data;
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
    [PacketOpcode(PacketOpcodes.DotDamage)]
    public sealed class DotDamagePacketProcessor : IOpcodeProcessor
    {
        public event EventHandler<PlayerDamage>? DamageReceived;

        private readonly GameDataProvider gameData;
        private readonly EntityTracker entityTracker;
        private readonly CombatSessionManager sessionManager;
        private readonly ILogger<DotDamagePacketProcessor> logger;

        public DotDamagePacketProcessor(EntityTracker entityTracker, CombatSessionManager sessionManager, ILogger<DotDamagePacketProcessor> logger)
        {
            this.entityTracker = entityTracker ?? throw new ArgumentNullException(nameof(entityTracker));
            this.logger = logger ?? throw new ArgumentNullException(nameof(logger));
            this.gameData = GameDataProvider.Instance;
            this.sessionManager = sessionManager;

        }

        public void Process(Packet packet)
        {
            var reader = new PacketReader(packet.Data);

            reader.ReadVarInt(); //len
            reader.ReadU16();    //opcode

            var targetId = reader.ReadVarInt();

            var effectType = reader.ReadU8();
            if ((effectType & 0x02) == 0) return;

            var actorId = reader.ReadVarInt();
            reader.ReadVarInt(); // unknown

            var skillCode = ((int)reader.ReadU32()) / 100;
            if (!DataValidationHelper.IsReasonableSkillCode(skillCode)) return;

            var damage = reader.ReadVarInt();
            // aion2-overlay fork: with the flag 0x01 that was what is left in the whole effect, the tick itself comes after it
            // (a heal over time was counted up to 8 times too big)
            if ((effectType & 0x01) != 0) damage = reader.ReadVarInt();
            // aion2-overlay fork: a heal over time is counted (upstream dropped it, also on oneself) and logged for the healing check
            Fork.HealProbe.Record("dot", (int)actorId, (int)targetId, skillCode, effectType, damage, entityTracker.GetPlayerEntity((int)targetId) is not null);
            if (gameData.IsHealingSkill(skillCode))
            {
                Fork.CombatFeed.PublishHeal(new Fork.HealEvent((int)actorId, (int)targetId, damage, skillCode, DateTime.Now));
                return;
            }

            if (targetId == actorId) return;
            Fork.CombatFeed.PublishHit(new Fork.RawHit((int)actorId, (int)targetId, damage, skillCode, false, DateTime.Now)); // aion2-overlay fork

            CharacterClass? characterClass;
            if (!gameData.IsTheostone(skillCode))
            {
                characterClass = gameData.GetClassBySkillCode(skillCode);
                if (characterClass == null)
                {
                    logger.LogWarning("Unknown class for skill code: {SkillCode}", skillCode);
                    return;
                }
                if (!gameData.IsDotDamageSkill(skillCode)) return;
                if (gameData.IsHealingSkill(skillCode)) return;
            }
            else
            {
                var player = entityTracker.GetPlayerEntity((int)actorId);
                if (player == null)
                {
                    logger.LogWarning("Unknown player for theostone code: {SkillCode}", skillCode);
                    return;
                }
                characterClass = player.CharacterClass;
            }

            var dmg =  new PlayerDamage
            {
                DateTime = DateTime.Now,
                SourceEntity = entityTracker.GetOrCreateSessionPlayer((int)actorId, characterClass),
                TargetEntity = entityTracker.GetOrCreateTargetEntity((int)targetId),
                Skill = gameData.GetSkillOrDefault(skillCode),
                CharacterClass = characterClass,
                Damage = damage,
                IsDot = true,
            };

            Fork.CombatFeed.PublishDamage(dmg); // aion2-overlay fork
            sessionManager.ProcessDamageEvent(dmg);
        }

      
    }
}
