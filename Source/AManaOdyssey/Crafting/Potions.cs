using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace ManaOdyssey.Crafting
{
    /// <summary>
    /// A potion (the user, 2026-11-14: "a potion crafting system, with potions, potion quality, multiple type of potions and
    /// size, proper recipes"; types, numbers and recipes MINE). Its STRENGTH is its bottle's <see cref="size"/> times the
    /// factor of its quality: it scales the mana given back, the hit points healed and the buff; the bottle alone sets how
    /// long a buff lasts. Defs are written by AManaOdyssey-Dev/Crafting/make_potions.py.
    /// </summary>
    public class IngestionOutcomeDoer_Potion : IngestionOutcomeDoer
    {
        public float size = 1f;
        /// <summary>Share of the drinker's mana reserve given back, at strength 1.</summary>
        public float mana;
        /// <summary>Hit points of wounds closed, worst first, at strength 1. Scars and lost parts are left.</summary>
        public float heal;
        /// <summary>A <see cref="Hediff_Potion"/> laid on the drinker for <see cref="hours"/> x size.</summary>
        public HediffDef hediff;
        public float hours = 6f;
        /// <summary>A buff only some pawns drink by themselves: Mage (a mage's spells), Melee (no ranged weapon in hand).</summary>
        public string forWho;

        /// <summary>Whether a pawn carrying this potion drinks it now by itself (<see cref="PotionDrinking"/>).</summary>
        public bool Wanted(Pawn pawn, bool fighting)
        {
            if (heal > 0f)
                return pawn.health.hediffSet.BleedRateTotal > 0.2f
                       || pawn.health.hediffSet.hediffs.OfType<Hediff_Injury>().Where(h => !h.IsPermanent()).Sum(h => h.Severity) >= 10f;
            bool mage = pawn.TryGetComp<Core.CompManaCore>()?.IsMage ?? false;
            if (mana > 0f)
                return fighting && mage && pawn.TryGetComp<CompManaCast>() is CompManaCast pool && pool.Mana < pool.MaxMana * 0.25f;
            if (hediff == null || !fighting || pawn.health.hediffSet.HasHediff(hediff)) return false;
            if (forWho == "Mage") return mage;
            if (forWho == "Melee") return pawn.equipment?.Primary == null || !pawn.equipment.Primary.def.IsRangedWeapon;
            return true;
        }

        /// <summary>Awful to legendary.</summary>
        public static readonly float[] QualityFactors = { 0.6f, 0.8f, 1f, 1.15f, 1.3f, 1.5f, 1.75f };

        public static float QualityFactor(Thing t) => (t != null && t.TryGetQuality(out QualityCategory q) ? QualityFactors[(int)q] : 1f) * ManaOdysseySettings.Current.potionStrength;

        protected override void DoIngestionOutcomeSpecial(Pawn pawn, Thing ingested, int ingestedCount)
        {
            float strength = size * QualityFactor(ingested);
            if (mana > 0f && pawn.TryGetComp<CompManaCast>() is CompManaCast pool)
                pool.SetMana(Mathf.Min(pool.MaxMana, pool.Mana + mana * strength * pool.MaxMana));
            if (heal > 0f) Heal(pawn, heal * strength);
            if (hediff != null) Give(pawn, strength);
        }

        public static void Heal(Pawn pawn, float points)
        {
            foreach (Hediff_Injury wound in pawn.health.hediffSet.hediffs.OfType<Hediff_Injury>()
                         .Where(h => !h.IsPermanent()).OrderByDescending(h => h.Severity).ToList())
            {
                if (points <= 0f) break;
                float closed = Mathf.Min(wound.Severity, points);
                wound.Heal(closed);
                points -= closed;
            }
        }

        /// <summary>A second potion of a kind keeps the stronger of the two and the longer time left.</summary>
        private void Give(Pawn pawn, float strength)
        {
            int ticks = Mathf.RoundToInt(hours * size * GenDate.TicksPerHour);
            var h = pawn.health.hediffSet.GetFirstHediffOfDef(hediff) as Hediff_Potion;
            if (h == null)
            {
                h = (Hediff_Potion)HediffMaker.MakeHediff(hediff, pawn);
                h.Strength = strength;
                pawn.health.AddHediff(h);
            }
            else h.Strength = Mathf.Max(h.Strength, strength);
            HediffComp_Disappears gone = h.TryGetComp<HediffComp_Disappears>();
            if (gone != null && gone.ticksToDisappear < ticks) gone.ticksToDisappear = gone.disappearsAfterTicks = ticks;
        }

        public override IEnumerable<StatDrawEntry> SpecialDisplayStats(ThingDef parentDef)
        {
            if (mana > 0f)
                yield return new StatDrawEntry(StatCategoryDefOf.BasicsNonPawnImportant, "MO_Potion_Mana".Translate(),
                    (mana * size).ToStringPercent(), "MO_Potion_ManaDesc".Translate(), 1000);
            if (heal > 0f)
                yield return new StatDrawEntry(StatCategoryDefOf.BasicsNonPawnImportant, "MO_Potion_Heal".Translate(),
                    (heal * size).ToString("0"), "MO_Potion_HealDesc".Translate(), 1000);
            if (hediff != null)
                yield return new StatDrawEntry(StatCategoryDefOf.BasicsNonPawnImportant, "MO_Potion_Lasts".Translate(),
                    Mathf.RoundToInt(hours * size * GenDate.TicksPerHour).ToStringTicksToPeriod(), "MO_Potion_LastsDesc".Translate(), 999);
            yield return new StatDrawEntry(StatCategoryDefOf.BasicsNonPawnImportant, "MO_Potion_Strength".Translate(),
                "x" + size.ToString("0.##"), "MO_Potion_StrengthDesc".Translate(), 998);
        }
    }

    /// <summary>
    /// Pawns drink the potions they carry when they need them (the user, 2026-11-14: "add them to drug policies so pawns drink
    /// them"): a colonist carries what its drug policy says to take to inventory, and the policy's schedule works as for any
    /// drug; on top of that, healing when bleeding or hurt by 10 or more, mana under a quarter in a fight, a buff it lacks in
    /// a fight. Thresholds MINE. Run from the mana map component's tick, a pawn every 1.5 s.
    /// </summary>
    public static class PotionDrinking
    {
        private const int Every = 90, FightMemory = 1200;
        private static readonly Dictionary<ThingDef, IngestionOutcomeDoer_Potion> doers = new Dictionary<ThingDef, IngestionOutcomeDoer_Potion>();

        public static void Tick(Map map)
        {
            IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
            for (int i = pawns.Count - 1; i >= 0; i--)
            {
                Pawn p = pawns[i];
                if (!p.IsHashIntervalTick(Every) || p.inventory == null || p.inventory.innerContainer.Count == 0 || !p.RaceProps.Humanlike) continue;
                try { Think(p); }
                catch (System.Exception e) { Log.ErrorOnce($"{ManaOdysseyMod.LogPrefix} drinking a potion ({p}): {e}", 0x506f ^ p.thingIDNumber); }
            }
        }

        private static void Think(Pawn pawn)
        {
            if (pawn.Downed || pawn.InMentalState || pawn.IsPrisoner || pawn.CurJobDef == JobDefOf.Ingest || pawn.CurJobDef == ManaDefOf.MO_ManaCast) return;
            int now = Find.TickManager.TicksGame;
            bool fighting = pawn.Drafted || pawn.mindState.enemyTarget != null
                            || now - pawn.mindState.lastAttackTargetTick < FightMemory || now - pawn.mindState.lastHarmTick < FightMemory;
            foreach (Thing t in pawn.inventory.innerContainer)
            {
                IngestionOutcomeDoer_Potion doer = DoerOf(t.def);
                if (doer == null || !doer.Wanted(pawn, fighting)) continue;
                Verse.AI.Job job = JobMaker.MakeJob(JobDefOf.Ingest, t);
                job.count = 1;
                pawn.jobs.StartJob(job, Verse.AI.JobCondition.InterruptForced, null, resumeCurJobAfterwards: true);
                return;
            }
        }

        /// <summary>
        /// Mages not of the player's carry potions (the user, 2026-11-14: "let raider mages carry potions too"), given on their
        /// first spawn with their staff and robe: <see cref="StockShare"/> of them, one potion and one more at core stage 6 and
        /// 12, small to stage 5, medium to 11, large above; healing and mana likeliest, then arcane, then the other buffs.
        /// Shares and weights MINE.
        /// </summary>
        public static float StockShare => ManaOdysseySettings.Current.potionShare;
        private static readonly (string type, float weight)[] StockWeights =
            { ("Healing", 3f), ("Mana", 3f), ("Arcana", 2f), ("Stoneskin", 1f), ("Swiftness", 1f), ("Vigor", 1f) };

        public static void Stock(Pawn pawn, Core.CompManaCore core)
        {
            if (pawn.inventory == null || pawn.Faction == Faction.OfPlayer || !pawn.RaceProps.Humanlike) return;
            if (pawn.DevelopmentalStage != DevelopmentalStage.Adult || pawn.WorkTagIsDisabled(WorkTags.Violent) || !core.IsMage) return;
            Rand.PushState(pawn.thingIDNumber ^ 0x506f74);
            try
            {
                if (!Rand.Chance(StockShare)) return;
                int stage = core.Stage;
                string size = stage >= 12 ? "Large" : stage >= 6 ? "Medium" : "Small";
                int count = 1 + (stage >= 6 ? 1 : 0) + (stage >= 12 ? 1 : 0);
                for (int i = 0; i < count; i++)
                {
                    ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail($"MO_Potion_{StockWeights.RandomElementByWeight(w => w.weight).type}_{size}");
                    if (def == null) continue;
                    Thing potion = ThingMaker.MakeThing(def);
                    potion.TryGetComp<CompQuality>()?.SetQuality(QualityUtility.GenerateQualityGeneratingPawn(pawn.kindDef, def), ArtGenerationContext.Outsider);
                    pawn.inventory.innerContainer.TryAdd(potion);
                }
            }
            finally { Rand.PopState(); }
        }

        private static IngestionOutcomeDoer_Potion DoerOf(ThingDef def)
        {
            if (!doers.TryGetValue(def, out IngestionOutcomeDoer_Potion doer))
                doers[def] = doer = def.ingestible?.outcomeDoers?.OfType<IngestionOutcomeDoer_Potion>().FirstOrDefault();
            return doer;
        }
    }

    /// <summary>
    /// A potion's buff: its def's first stage scaled by the potion's strength (offsets times it, factors moved away from 1 by
    /// it, never under 0.3), made once a strength.
    /// </summary>
    public class Hediff_Potion : HediffWithComps
    {
        private float strength = 1f;
        private HediffStage stage;

        public float Strength
        {
            get => strength;
            set { strength = value; stage = null; }
        }

        public override HediffStage CurStage
        {
            get
            {
                if (stage != null || def.stages.NullOrEmpty()) return stage ?? base.CurStage;
                HediffStage from = def.stages[0];
                stage = new HediffStage
                {
                    statOffsets = from.statOffsets?.Select(m => new StatModifier { stat = m.stat, value = m.value * strength }).ToList(),
                    statFactors = from.statFactors?.Select(m => new StatModifier { stat = m.stat, value = Mathf.Max(0.3f, 1f + (m.value - 1f) * strength) }).ToList(),
                };
                return stage;
            }
        }

        public override string LabelInBrackets => "x" + strength.ToString("0.##");

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref strength, "moStrength", 1f);
        }
    }
}
