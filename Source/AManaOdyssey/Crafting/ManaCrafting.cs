using System.Collections.Generic;
using ManaOdyssey.Core;
using RimWorld;
using Verse;
using Verse.AI;

namespace ManaOdyssey.Crafting
{
    /// <summary>
    /// On a recipe of the mana crucible: only a mage of this affinity can work it (the user, 2026-11-06: a mage attunes a
    /// mana crystal into a crystal of their own affinity). A divergent mage counts as a mage of their parent affinity.
    /// </summary>
    public class AttuneExtension : DefModExtension
    {
        public string affinity;
    }

    /// <summary>
    /// The mana crucible's bills. The game decides who may start a bill in <c>Bill.PawnAllowedToStartAnew</c>, which a
    /// recipe cannot extend without a patch, so the attuning bills a pawn cannot do are set aside (suspended) for the one
    /// call that picks this pawn's bill, then put back as they were.
    /// </summary>
    public class WorkGiver_ManaCrucible : WorkGiver_DoBill
    {
        public override Job JobOnThing(Pawn pawn, Thing thing, bool forced = false)
        {
            if (!(thing is IBillGiver giver)) return base.JobOnThing(pawn, thing, forced);
            List<Bill> setAside = null;
            string wanted = null;
            foreach (Bill bill in giver.BillStack)
            {
                AttuneExtension ext = bill.recipe.GetModExtension<AttuneExtension>();
                if (ext == null || bill.suspended || CanAttune(pawn, ext.affinity)) continue;
                (setAside ?? (setAside = new List<Bill>())).Add(bill);
                bill.suspended = true;
                wanted = wanted ?? ext.affinity;
            }
            try
            {
                Job job = base.JobOnThing(pawn, thing, forced);
                if (job == null && wanted != null && forced)
                    JobFailReason.Is("MO_Crucible_NotMageOf".Translate(Affinities.Label(wanted).Named("AFFINITY")));
                return job;
            }
            finally
            {
                if (setAside != null) foreach (Bill bill in setAside) bill.suspended = false;
            }
        }

        public static bool CanAttune(Pawn pawn, string affinity)
        {
            CompManaCore core = pawn.TryGetComp<CompManaCore>();
            if (core == null || !core.IsMage) return false;
            if (core.IsAttuned(affinity)) return true;
            foreach (Affinities.Info a in Affinities.All)
                if (a.parent == affinity && core.IsAttuned(a.key)) return true;
            return false;
        }
    }

    /// <summary>
    /// A plant drawn through several growth stages, not the game's two (young, grown): each stage is a picture from a share of
    /// growth on (the user, 2026-11-06). Grown, sowing and leafless are the game's as before. A cultivated plant is redrawn
    /// every tenth of its growth, so a stage shows within one tenth of where it starts.
    /// </summary>
    public class Plant_Staged : Plant
    {
        public override Graphic Graphic
        {
            get
            {
                PlantStages stages = def.GetModExtension<PlantStages>();
                if (stages == null || LifeStage == PlantLifeStage.Sowing || LeaflessNow || HarvestableNow) return base.Graphic;
                for (int i = stages.stages.Count - 1; i >= 0; i--)
                    if (Growth >= stages.stages[i].from) return stages.stages[i].GraphicFor(def);
                return base.Graphic;
            }
        }
    }

    public class PlantStages : DefModExtension
    {
        public List<PlantStage> stages = new List<PlantStage>();
    }

    public class PlantStage
    {
        /// <summary>The growth (0 to 1) this picture shows from, until the next stage or the plant is harvestable.</summary>
        public float from;
        public string texPath;
        private Graphic graphic;

        public Graphic GraphicFor(ThingDef def) => graphic ?? (graphic = GraphicDatabase.Get<Graphic_Single>(
            texPath, def.graphicData.shaderType.Shader, def.graphicData.drawSize, def.graphicData.color));
    }

    /// <summary>A mana draught: gives back a share of the drinker's mana reserve.</summary>
    public class IngestionOutcomeDoer_RestoreMana : IngestionOutcomeDoer
    {
        public float share = 0.4f;

        protected override void DoIngestionOutcomeSpecial(Pawn pawn, Thing ingested, int ingestedCount)
        {
            CompManaCast pool = pawn.TryGetComp<CompManaCast>();
            if (pool == null) return;
            pool.SetMana(pool.Mana + share * pool.MaxMana * ingestedCount);
        }

        public override IEnumerable<StatDrawEntry> SpecialDisplayStats(ThingDef parentDef)
        {
            yield return new StatDrawEntry(StatCategoryDefOf.BasicsNonPawnImportant, "MO_Draught_Restores".Translate(),
                share.ToStringPercent(), "MO_Draught_RestoresDesc".Translate(), 1000);
        }
    }
}
