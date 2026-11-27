using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace ManaOdyssey
{
    /// <summary>
    /// DRAFTING SUMMONS (2026-11-17, the user: "could we make all summon creatures draftable ? would be much easier to
    /// manage"; Harmony added for it on the user's choice). The game lets only colonists, mechs and ghouls take orders, and
    /// shows them only the Draft toggle, so a summon or a risen beast of the player's (<see cref="Summons.Controllable"/>)
    /// gets: a Draft toggle (added last to the pawn's gizmos, and only when none is there: Isekai Creatures gives its own
    /// creatures one), a drafter (given when summoned or raised, or here for older saves), a way through <see cref="Pawn.CanTakeOrder"/>, and the two fixes Isekai Creatures found for animals
    /// taking orders (no equipment tracker; the melee order checks the colonist flags directly). Only the move and attack
    /// orders are offered: every other float menu option assumes a person. Drafted, the MO_Summon think tree runs the
    /// orders as a mech's does and holds its ground when it has none.
    /// </summary>
    public static class SummonDraft
    {
        public static Gizmo DraftToggle(Pawn p)
        {
            if (p.drafter == null) p.drafter = new Pawn_DraftController(p);
            var draft = new Command_Toggle
            {
                defaultLabel = (p.Drafted ? "CommandUndraftLabel" : "CommandDraftLabel").Translate(),
                defaultDesc = "CommandToggleDraftDesc".Translate(),
                icon = TexCommand.Draft,
                hotKey = KeyBindingDefOf.Command_ColonistDraft,
                turnOnSound = SoundDefOf.DraftOn,
                turnOffSound = SoundDefOf.DraftOff,
                isActive = () => p.drafter != null && p.drafter.Drafted,
                toggleAction = () => { if (p.drafter != null) p.drafter.Drafted = !p.drafter.Drafted; },
            };
            if (p.Downed) draft.Disable("IsIncapped".Translate(p.LabelShort, p));
            return draft;
        }
    }

    [HarmonyPatch(typeof(Pawn), nameof(Pawn.GetGizmos))]
    public static class Patch_SummonDraftGizmo
    {
        [HarmonyPriority(Priority.Last)]
        public static void Postfix(Pawn __instance, ref IEnumerable<Gizmo> __result)
        {
            if (__instance == null || __instance.RaceProps.Humanlike || __instance.Dead || !Summons.Controllable(__instance)) return;
            __result = WithDraft(__result, __instance);
        }

        private static IEnumerable<Gizmo> WithDraft(IEnumerable<Gizmo> gizmos, Pawn p)
        {
            bool has = false;
            if (gizmos != null)
                foreach (Gizmo g in gizmos)
                {
                    if (g is Command_Toggle t && t.icon == TexCommand.Draft) has = true;
                    yield return g;
                }
            if (!has) yield return SummonDraft.DraftToggle(p);
            if (Summons.Of(p) is HediffComp_Summoned s)
                foreach (Gizmo cast in s.CastGizmos(p)) yield return cast;     // its spells, cast where the player says
        }
    }

    [HarmonyPatch(typeof(Pawn), nameof(Pawn.CanTakeOrder), MethodType.Getter)]
    public static class Patch_SummonCanTakeOrder
    {
        public static void Postfix(Pawn __instance, ref bool __result)
        {
            if (__result || __instance == null || __instance.RaceProps.Humanlike) return;     // read often: one bool rejects people
            if (__instance.drafter != null && Summons.Controllable(__instance)) __result = true;
        }
    }

    // An animal has no equipment tracker: the game's ranged-attack check dereferences it.
    [HarmonyPatch(typeof(FloatMenuUtility), nameof(FloatMenuUtility.UseRangedAttack))]
    public static class Patch_SummonRangedAttack
    {
        public static bool Prefix(Pawn pawn, ref bool __result)
        {
            if (pawn == null || pawn.equipment != null || !Summons.Controllable(pawn)) return true;
            __result = false;
            return false;
        }
    }

    // The melee order checks the colonist / mech / ghoul flags directly, not CanTakeOrder.
    [HarmonyPatch(typeof(FloatMenuUtility), nameof(FloatMenuUtility.GetMeleeAttackAction))]
    public static class Patch_SummonMeleeAttack
    {
        public static void Prefix(Pawn pawn, ref bool ignoreControlled)
        {
            if (pawn != null && pawn.Drafted && Summons.Controllable(pawn)) ignoreControlled = true;
        }
    }

    // A summon is offered the drafted move and attack orders only: the other options assume a person.
    [HarmonyPatch(typeof(FloatMenuOptionProvider), nameof(FloatMenuOptionProvider.SelectedPawnValid))]
    public static class Patch_SummonFloatMenu
    {
        private static readonly HashSet<string> Allowed = new HashSet<string> { "FloatMenuOptionProvider_DraftedMove", "FloatMenuOptionProvider_DraftedAttack" };

        public static void Postfix(FloatMenuOptionProvider __instance, Pawn pawn, ref bool __result)
        {
            if (!__result || pawn == null || pawn.RaceProps.Humanlike || !Summons.Controllable(pawn)) return;
            if (!Allowed.Contains(__instance.GetType().Name)) __result = false;
        }
    }

    /// <summary>Its sub-nodes run for a summon or risen beast the player can draft (<see cref="Summons.Controllable"/>).</summary>
    public class ThinkNode_ConditionalControllable : ThinkNode_Conditional
    {
        protected override bool Satisfied(Pawn pawn) => Summons.Controllable(pawn);
    }

    /// <summary>Its sub-nodes run while the pawn is drafted (a summon holding its ground with no order).</summary>
    public class ThinkNode_ConditionalDrafted : ThinkNode_Conditional
    {
        protected override bool Satisfied(Pawn pawn) => pawn != null && pawn.Drafted;
    }
}
