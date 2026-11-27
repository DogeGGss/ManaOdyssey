using UnityEngine;
using Verse;

namespace ManaOdyssey.Core
{
    /// <summary>On the game's psylink (Patches/ManaLink.xml): every level it gains is paid to the mana core.</summary>
    public class HediffCompProperties_ManaLink : HediffCompProperties
    {
        public HediffCompProperties_ManaLink() => compClass = typeof(HediffComp_ManaLink);
    }

    /// <summary>
    /// Watches the psylink's level and pays each new one to the core (<see cref="CompManaCore.LinkLevelsGained"/>). The
    /// game raises it in several places (a ceremony, a ritual, a neuroformer, a noble made with one), so the level is
    /// compared rather than hooked. A link never looked at before (an old save, a noble just made) pays every level it holds.
    /// </summary>
    public class HediffComp_ManaLink : HediffComp
    {
        private int paid = -1;

        public override void CompPostTickInterval(ref float severityAdjustment, int delta)
        {
            int level = (parent as Hediff_Level)?.level ?? 0;
            if (level == paid) return;
            int gained = level - Mathf.Max(0, paid);
            paid = level;
            if (gained > 0) Pawn?.TryGetComp<CompManaCore>()?.LinkLevelsGained(gained);
        }

        public override void CompExposeData() => Scribe_Values.Look(ref paid, "moLinkPaid", -1);
    }
}
