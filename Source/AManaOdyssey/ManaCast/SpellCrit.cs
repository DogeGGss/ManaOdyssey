using RimWorld;
using UnityEngine;
using Verse;

namespace ManaOdyssey
{
    /// <summary>
    /// A blow that can land as a BLACK FLASH (the Black Flash variant of Lightning, after Jujutsu Kaisen): now and then
    /// it deals a multiple of its damage, the field says so, and the mage's next spell within a few seconds costs no
    /// mana (<see cref="ManaCastUtility.Waived"/>, spent by <see cref="Core.CompManaCore.Notify_SpellCast"/>). An
    /// effect carries it with <c>critChance</c> and <c>critFactor</c>, written into a variant's casts by its rules.
    /// </summary>
    public static class SpellCrit
    {
        private static HediffDef afterglow;
        private static bool looked;

        /// <summary>What a Black Flash leaves on the mage: their next spell is free.</summary>
        public static HediffDef Afterglow
        {
            get
            {
                if (!looked)
                {
                    looked = true;
                    afterglow = DefDatabase<HediffDef>.GetNamedSilentFail("MO_BlackFlash_Afterglow");
                }
                return afterglow;
            }
        }

        /// <summary>The cast being paid for was the free one: the afterglow goes.</summary>
        public static void Spend(Pawn caster)
        {
            if (Afterglow != null && caster?.health?.hediffSet.GetFirstHediffOfDef(Afterglow) is Hediff h) caster.health.RemoveHediff(h);
        }

        /// <summary>The damage of one blow: <paramref name="amount"/>, or by luck <paramref name="factor"/> times it.</summary>
        public static float Roll(SpellRun run, Thing target, float amount, float chance, float factor)
        {
            if (chance <= 0f || !Rand.Chance(chance)) return amount;
            if (target != null && target.Spawned)
                MoteMaker.ThrowText(target.DrawPos, target.Map, "MO_BlackFlash".Translate(), new Color(0.92f, 0.1f, 0.18f), 3.2f);
            if (run.map != null && run.map == Find.CurrentMap) Find.CameraDriver?.shaker?.DoShake(2f);
            Pawn caster = run.caster;
            if (caster?.health != null && !caster.Dead && Afterglow != null)
            {
                Hediff h = caster.health.hediffSet.GetFirstHediffOfDef(Afterglow);
                if (h == null) caster.health.AddHediff(Afterglow);
                else h.TryGetComp<HediffComp_Disappears>()?.ResetElapsedTicks();
            }
            return amount * Mathf.Max(1f, factor);
        }
    }
}
