using System.Collections.Generic;
using System.Linq;
using ManaOdyssey.Core;
using ManaOdyssey.Council;
using RimWorld;
using Verse;

namespace ManaOdyssey.Crafting
{
    /// <summary>
    /// On a piece of magic apparel: the strangers who wear it (the user, 2026-11-12, after seeing only the Council in them).
    /// A mage whose core stage is in <see cref="stages"/>, of the class <see cref="klass"/> (Primary, Secondary, Primordial, or
    /// Mana for raw mana alone; empty: any), or of any class at <see cref="anyClassAt"/>.
    /// </summary>
    public class MageDress : DefModExtension
    {
        public IntRange stages = new IntRange(0, 17);
        public string klass;
        public IntRange anyClassAt = new IntRange(99, 99);
        public bool head;

        public bool Fits(int stage, string mageClass) =>
            stage >= stages.min && stage <= stages.max && (klass == null || klass == mageClass || (stage >= anyClassAt.min && stage <= anyClassAt.max));
    }

    /// <summary>
    /// Most mages not of the player's are dressed for their level when they first spawn, as they are armed with a staff
    /// (<see cref="StaffArming"/>): a body piece for <see cref="BodyShare"/> of them, a headpiece besides for <see cref="HeadShare"/>.
    /// What they wore where it goes is taken away. The Council's ranks keep their uniforms. Shares MINE.
    /// </summary>
    public static class MageDressing
    {
        public static float BodyShare => ManaOdysseySettings.Current.robeShare;
        public static float HeadShare => ManaOdysseySettings.Current.hatShare;
        private static List<(ThingDef def, MageDress dress)> pieces;

        public static void Dress(Pawn pawn, CompManaCore core)
        {
            if (pawn.apparel == null || pawn.Faction == Faction.OfPlayer || !pawn.RaceProps.Humanlike) return;
            if (pawn.DevelopmentalStage != DevelopmentalStage.Adult || pawn.kindDef?.GetModExtension<CouncilBuild>() != null) return;
            if (!core.IsMage) return;
            int stage = core.Stage;
            string mageClass = ClassOf(core.Affinity);
            if (Rand.ChanceSeeded(BodyShare, pawn.thingIDNumber ^ 0x44726573)) Wear(pawn, Pick(stage, mageClass, false));
            if (Rand.ChanceSeeded(HeadShare, pawn.thingIDNumber ^ 0x48656164)) Wear(pawn, Pick(stage, mageClass, true));
        }

        /// <summary>Raw mana alone is "Mana"; a divergent is of its parent's class.</summary>
        public static string ClassOf(string affinity)
        {
            if (affinity == null) return "Mana";
            Affinities.Info? a = Affinities.Get(affinity);
            if (a == null) return "Mana";
            if (a.Value.kind == Affinities.Kind.Divergent && a.Value.parent != null) a = Affinities.Get(a.Value.parent) ?? a;
            return a.Value.kind.ToString();
        }

        public static ThingDef Pick(int stage, string mageClass, bool head)
        {
            if (pieces == null)
                pieces = DefDatabase<ThingDef>.AllDefsListForReading.Where(d => d.HasModExtension<MageDress>())
                    .Select(d => (d, d.GetModExtension<MageDress>())).ToList();
            List<ThingDef> fit = pieces.Where(x => x.dress.head == head && x.dress.Fits(stage, mageClass)).Select(x => x.def).ToList();
            return fit.Count == 0 ? null : fit.RandomElement();
        }

        private static void Wear(Pawn pawn, ThingDef def)
        {
            if (def == null) return;
            var made = (Apparel)ThingMaker.MakeThing(def);
            made.TryGetComp<CompQuality>()?.SetQuality(QualityUtility.GenerateQualityGeneratingPawn(pawn.kindDef, def), ArtGenerationContext.Outsider);
            foreach (Apparel worn in pawn.apparel.WornApparel.ToList())
                if (!ApparelUtility.CanWearTogether(def, worn.def, pawn.RaceProps.body)) { pawn.apparel.Remove(worn); worn.Destroy(); }
            pawn.apparel.Wear(made, false);
        }
    }
}
