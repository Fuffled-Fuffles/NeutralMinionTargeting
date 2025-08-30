using System;
using System.Reflection;
using log4net;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace NeutralMinionTargeting
{
	public class ModMain : Mod
	{
        public const string ID = "NeutralMinionTargeting";
        public override string Name => ModMain.ID;
        public static ModMain Instance => (ModMain)ModLoader.GetMod(ID);
        public static ILog Log => ModMain.Instance.Logger;

        private const string ILThrowMessage = "[{0}] Couldn't find the {1} desired IL instruction! Has another mod already modified {2} in '{3}'?";

        public override void Load()
        {
            On_NPC.CanBeChasedBy += ModMain.OnNPC_CanBeChasedBy;
            On_Player.CanNPCBeHitByPlayerOrPlayerProjectile += ModMain.OnPlayer_CanNPCBeHitByPlayerOrPlayerProjectile;
            IL_Player.MinionNPCTargetAim += ModMain.ILPlayer_MinionNPCTargetAim;
            IL_Player.UpdateMinionTarget += ModMain.ILPlayer_UpdateMinionTarget;
        }

        private static T GetOptionalArgument<T>(T defaultValue, object[] args, int where)
        {
            if (args.Length >= where + 1)
            {
                if (args[where] is not T optionalArg)
                {
                    throw new Exception($"Expected optional argument to be a {defaultValue.GetType().Name}, got {args[where].GetType().Name} instead.");
                }
                return optionalArg;
            }
            return defaultValue;
        }

        public override object Call(params object[] args)
        {
            if (args is null)
            {
                throw new ArgumentNullException(nameof(args), "Arguments cannot be null!");
            }
            else if (args.Length == 0)
            {
                throw new ArgumentException("Arguments cannot be empty!");
            }
            else if (args[0] is string name)
            {
                switch (name)
                {
                    case nameof(ModMain.CanBeChasedByMinion):
                    case nameof(ModMain.IsValidOwnerMinionTarget):
                        if (args[1] is not NPC victim)
                        {
                            throw new Exception($"Expected 2nd argument to be a NPC, got {args[1].GetType().Name} instead!");
                        }
                        Func<NPC, object, bool, bool> method = name == nameof(ModMain.CanBeChasedByMinion) ? ModMain.CanBeChasedByMinion : ModMain.IsValidOwnerMinionTarget;
                        object attacker = ModMain.GetOptionalArgument<object>(null, args, 2);
                        bool flag = ModMain.GetOptionalArgument(false, args, 3);
                        return method.Invoke(victim, attacker, flag);
                    default:
                        return null;
                }
            }
            else
            {
                throw new ArgumentException($"Expected 1st argument to be a string, got {args[0].GetType().Name} instead!");
            }
        }

        private static readonly Projectile _dummyProj = new()
        {
            type = ProjectileID.None,
            minion = true,
            sentry = true,
        };

        public static bool CanBeChasedByMinion(NPC victim, object attacker = null, bool ignoreDontTakeDamage = false)
        {
            return attacker is Projectile projAttacker && projAttacker.IsMinionOrSentryRelated && projAttacker.TryGetOwner(out Player owner) && victim.whoAmI == owner.MinionAttackTargetNPC && ModMain.IsValidOwnerMinionTarget(victim, attacker, ignoreDontTakeDamage);
        }

        public static bool IsValidOwnerMinionTarget(NPC victim, object attacker = null, bool ignoreDontTakeDamage = false)
        {
            bool commonFlag = victim.active && !NPCID.Sets.ProjectileNPC[victim.type] && (!victim.dontTakeDamage || ignoreDontTakeDamage);
            Player owner = attacker is Player playerAttacker ? playerAttacker : attacker is Projectile projAttacker && projAttacker.IsMinionOrSentryRelated && projAttacker.TryGetOwner(out Player projOwner) ? projOwner : null;
            if (owner != null)
            {
                ModMain._dummyProj.owner = owner.whoAmI;
                bool? modCallback = CombinedHooks.CanHitNPCWithProj(ModMain._dummyProj, victim);
                return commonFlag && (modCallback ?? (!NPCID.Sets.CountsAsCritter[victim.type] || !owner.dontHurtCritters) && (!victim.friendly || (victim.type == NPCID.Guide && owner.killGuide) || (victim.type == NPCID.Clothier && owner.killClothier)));
            }
            else
            {
                return commonFlag && !NPCID.Sets.CountsAsCritter[victim.type] && !victim.friendly;
            }
        }

        private static MethodInfo ToMethodInfo<T>(T del) where T : Delegate
        {
            return del.Method;
        }

        private static bool OnNPC_CanBeChasedBy(On_NPC.orig_CanBeChasedBy orig, NPC self, object attacker, bool ignoreDontTakeDamage)
        {
            return ModMain.CanBeChasedByMinion(self, attacker, ignoreDontTakeDamage) || orig(self, attacker, ignoreDontTakeDamage);
        }

        private static bool OnPlayer_CanNPCBeHitByPlayerOrPlayerProjectile(On_Player.orig_CanNPCBeHitByPlayerOrPlayerProjectile orig, Player self, NPC victim, Projectile means)
        {
            if (!self.dontHurtCritters && means != null && means.IsMinionOrSentryRelated && NPCID.Sets.CountsAsCritter[victim.type])
            {
                return victim.whoAmI == Main.player[means.owner].MinionAttackTargetNPC;
            }
            return orig(self, victim, means);
        }

        private static void ILPlayer_MinionNPCTargetAim(ILContext context)
        {
            ILCursor cursor = new(context);
            MethodInfo canBeChasedBy = typeof(NPC).GetMethod(nameof(NPC.CanBeChasedBy), BindingFlags.Instance | BindingFlags.Public);
            if (!cursor.TryGotoNext(instruction => instruction.MatchCallvirt(canBeChasedBy) && instruction.Next.OpCode == OpCodes.Brfalse_S))
            {
                throw new Exception(string.Format(ModMain.ILThrowMessage, nameof(ModMain.ILPlayer_MinionNPCTargetAim), "", "minion targeting logic", "void Player.MinionNPCTargetAim(bool)"));
            }
            cursor.Next.OpCode = OpCodes.Call;
            cursor.Next.Operand = ToMethodInfo(ModMain.IsValidOwnerMinionTarget);
        }

        private static void ILPlayer_UpdateMinionTarget(ILContext context)
        {
            ILCursor cursor = new(context);
            MethodInfo canBeChasedBy = typeof(NPC).GetMethod(nameof(NPC.CanBeChasedBy), BindingFlags.Instance | BindingFlags.Public);
            if (!cursor.TryGotoNext(instruction => instruction.MatchCallvirt(canBeChasedBy) && instruction.Next.OpCode == OpCodes.Brfalse_S))
            {
                throw new Exception(string.Format(ModMain.ILThrowMessage, nameof(ModMain.ILPlayer_UpdateMinionTarget), "", "minion target validation", "void Player.UpdateMinionTarget()"));
            }
            cursor.Next.OpCode = OpCodes.Call;
            cursor.Next.Operand = ToMethodInfo(ModMain.IsValidOwnerMinionTarget);
        }
    }
}
