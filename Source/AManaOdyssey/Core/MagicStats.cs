using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace ManaOdyssey.Core
{
    /// <summary>
    /// The casting stats (Defs/Stats/Stats_Magic.xml), RimWorld StatDefs like any other: shown on the info card under
    /// Magic, raised by apparel and weapons (equippedStatOffsets), by hediffs (statOffsets, statFactors) and by the
    /// mana core (<see cref="StatPart_ManaCore"/>: its stage, the mage's sensitivity, their magic traits, their tree's
    /// passives). Read once a cast in <see cref="ManaCastUtility"/>; cached a second (60 ticks).
    /// </summary>
    [DefOf]
    public static class MagicStatDefOf
    {
        public static StatDef MO_CastSpeed;
        public static StatDef MO_SpellPotency;
        public static StatDef MO_MagicDamage;
        public static StatDef MO_CastRange;
        public static StatDef MO_ManaCostFactor;
        public static StatDef MO_CooldownFactor;
        public static StatDef MO_ManaReserve;
        public static StatDef MO_ManaRegen;
        public static StatDef MO_SpellStrikeDamage;
        public static StatDef MO_SpellPrice;
        public static StatDef MO_SummonPower;

        static MagicStatDefOf() => DefOfHelper.EnsureInitializedInCtor(typeof(MagicStatDefOf));

        // A stat already worked out for this pawn in this tick of this frame is not worked out again: a mage's spell
        // buttons, their windows and their mind ask the same few stats dozens of times each (the game's own stat cache
        // only serves StatDefs marked cacheable, which these are not). Nothing is ever older than the frame and the tick
        // it was read in, and a pawn whose hediffs, gear or traits changed in between is read afresh.
        private struct Read { public float value; public int tick, frame, shape; public Game game; }
        private static readonly Dictionary<long, Read> reads = new Dictionary<long, Read>();

        /// <summary>The stat for this pawn, or 1 for no pawn (a spirit's spell, a looks-only cast).</summary>
        public static float Of(Pawn pawn, StatDef stat)
        {
            if (pawn == null || stat == null) return 1f;
            int tick = Find.TickManager.TicksGame, frame = Time.frameCount;
            int shape = (pawn.health?.hediffSet?.hediffs.Count ?? 0) * 31 + (pawn.apparel?.WornApparelCount ?? 0) * 7
                + (pawn.equipment?.Primary?.thingIDNumber ?? 0) + (pawn.story?.traits?.allTraits.Count ?? 0) * 131 + epoch;
            long key = ((long)pawn.thingIDNumber << 16) | stat.index;
            if (reads.TryGetValue(key, out Read r) && r.tick == tick && r.frame == frame && r.shape == shape && r.game == Current.Game) return r.value;
            if (reads.Count > 4096) reads.Clear();
            r = new Read { value = pawn.GetStatValue(stat, true, 60), tick = tick, frame = frame, shape = shape, game = Current.Game };
            reads[key] = r;
            return r.value;
        }

        private static int epoch;

        /// <summary>What a mage's stats rest on has changed (a passive learned, a core pushed): every stat is read afresh.</summary>
        public static void Changed() => epoch++;
    }

    /// <summary>
    /// The player's settings on a casting stat (ManaOdysseySettings, the Spells, Mana and Summons tabs): the last part of
    /// each, so it multiplies everything the core, the gear and the hediffs gave, and the info card says so. Added in
    /// code at startup (<see cref="MagicStatSettings"/>): no XML to keep in step.
    /// </summary>
    public class StatPart_Settings : StatPart
    {
        public Func<ManaOdysseySettings, Pawn, float> factor;
        public bool round;

        public override void TransformValue(StatRequest req, ref float val)
        {
            if (!(req.Thing is Pawn p) || factor == null) return;
            val *= factor(ManaOdysseySettings.Current, p);
            if (round) val = Mathf.Round(val);
        }

        public override string ExplanationPart(StatRequest req)
        {
            if (!(req.Thing is Pawn p) || factor == null) return null;
            float f = factor(ManaOdysseySettings.Current, p);
            return Mathf.Approximately(f, 1f) ? null : "MO_StatPart_Settings".Translate(f.ToStringByStyle(ToStringStyle.PercentZero, ToStringNumberSense.Factor).Named("VALUE")).ToString();
        }
    }

    [StaticConstructorOnStartup]
    public static class MagicStatSettings
    {
        static MagicStatSettings()
        {
            Add(MagicStatDefOf.MO_CastSpeed, (s, p) => s.castSpeedFactor);
            Add(MagicStatDefOf.MO_SpellPotency, (s, p) => s.spellPotency);
            Add(MagicStatDefOf.MO_MagicDamage, (s, p) => p.Faction == Faction.OfPlayer ? s.playerSpellDamage : s.strangerSpellDamage);
            Add(MagicStatDefOf.MO_CastRange, (s, p) => s.castRangeFactor);
            Add(MagicStatDefOf.MO_ManaReserve, (s, p) => s.manaReserveFactor, round: true);
            Add(MagicStatDefOf.MO_ManaRegen, (s, p) => s.manaRegenFactor);
            Add(MagicStatDefOf.MO_SummonPower, (s, p) => s.summonPower);
        }

        private static void Add(StatDef stat, Func<ManaOdysseySettings, Pawn, float> factor, bool round = false)
        {
            if (stat == null) return;
            if (stat.parts == null) stat.parts = new List<StatPart>();
            stat.parts.Add(new StatPart_Settings { parentStat = stat, factor = factor, round = round });
        }
    }

    /// <summary>The Magic stats are shown for mages only (and on a race's own card).</summary>
    public class StatWorker_Magic : StatWorker
    {
        public override bool ShouldShowFor(StatRequest req)
        {
            if (!base.ShouldShowFor(req)) return false;
            return !(req.Thing is Pawn p) || p.TryGetComp<CompManaCore>()?.IsMage == true;
        }
    }

    /// <summary>
    /// A MAGE'S WORTH (added to MarketValue, Patches/MageValue.xml; the user: affinities and cores "are valued in this
    /// world"; 2026-10-25, the user agreed they were worth too little for what they can do): `mage` for being one, their
    /// core `core` x `coreGrowth` ^ stage (it grows as the core gets harder to refine), the greatest spell they know
    /// (`byTier`, Novice to God: a mage who knows a God spell can wipe out a colony) and their affinity by its stars.
    /// MINE, placeholders. It counts wherever the game reads a person's value: trade, ransom, and the colony's wealth.
    /// A mage not of the player's is trained first (<see cref="CompManaCore.HighestTierKnown"/>).
    /// </summary>
    public class StatPart_MageValue : StatPart
    {
        public float mage = 200f;
        public float core = 150f;
        public float coreGrowth = 1.25f;
        public List<float> byTier = new List<float> { 0f, 0f, 250f, 600f, 1200f, 2500f, 5000f };
        public float star3 = 300f, star4 = 600f, star5 = 1200f, star6 = 2000f;

        private struct Parts { public CompManaCore core; public float byCore, byTier, byAffinity; public int tier, stars; public float Total(float mage) => mage + byCore + byTier + byAffinity; }

        private Parts Worth(Pawn p)
        {
            var w = new Parts { core = p?.TryGetComp<CompManaCore>(), tier = -1 };
            // A core nobody has read yet is NOT rolled from here: rolling asks the storyteller's threat points (a colonist's
            // stage cap), which asks the colony's wealth, which asks this value of every colonist. With the mod added to a
            // running save, the map's first wealth count rolled its way back into itself ("Collection was modified" in
            // Map.FinalizeLoading). Until it is rolled (every map pawn is, right after a load) a pawn is worth a non-mage's.
            if (w.core != null && !w.core.Rolled) w.core = null;
            if (w.core == null || !w.core.IsMage) return w;
            w.byCore = core * Mathf.Pow(coreGrowth, w.core.Stage);
            w.tier = w.core.HighestTierKnown();
            if (w.tier >= 0 && w.tier < byTier.Count) w.byTier = byTier[w.tier];
            Affinities.Info? aff = Affinities.Get(w.core.Affinity);
            if (aff.HasValue)
            {
                w.stars = Affinities.Stars(aff.Value);
                w.byAffinity = w.stars >= 6 ? star6 : w.stars == 5 ? star5 : w.stars == 4 ? star4 : star3;
            }
            return w;
        }

        public override void TransformValue(StatRequest req, ref float val)
        {
            Parts w = Worth(req.Thing as Pawn);
            if (w.core != null && w.core.IsMage) val += w.Total(mage) * ManaOdysseySettings.Current.mageValue;
        }

        public override string ExplanationPart(StatRequest req)
        {
            Parts w = Worth(req.Thing as Pawn);
            if (w.core == null || !w.core.IsMage) return null;
            string aff = w.core.Affinity != null ? Affinities.Label(w.core.Affinity) : "MO_MageValue_RawMana".Translate().ToString();
            var sb = new StringBuilder();
            sb.AppendLine("MO_MageValue".Translate(aff.Named("AFFINITY"), CoreStage.Label(w.core.Stage).Named("STAGE"), (w.Total(mage) * ManaOdysseySettings.Current.mageValue).ToStringMoney().Named("VALUE")));
            sb.AppendLine("MO_MageValue_Core".Translate((mage + w.byCore).ToStringMoney().Named("VALUE")));
            if (w.byTier > 0f) sb.AppendLine("MO_MageValue_Tier".Translate(("MO_Tier_" + (SpellTier)w.tier).Translate().Named("TIER"), w.byTier.ToStringMoney().Named("VALUE")));
            if (w.byAffinity > 0f) sb.AppendLine("MO_MageValue_Affinity".Translate(w.stars.Named("STARS"), w.byAffinity.ToStringMoney().Named("VALUE")));
            return sb.ToString().TrimEndNewlines();
        }
    }

    /// <summary>
    /// A mage's own gift on the game's psychic sensitivity (Patches/ManaSensitivity.xml): mana sensitivity and psychic
    /// sensitivity are ONE stat (2026-10-25, the user: "merge both and it's just one stat to manage"). After the game's
    /// traits, genes and gear, a mage's stat is multiplied by what their core rolled and their magic traits
    /// (<see cref="CompManaCore.Innate"/>); a non-mage's is the game's. So psycasts, drones and the Void count it as spells do.
    /// </summary>
    public class StatPart_InnateSensitivity : StatPart
    {
        private static CompManaCore Mage(StatRequest req)
        {
            CompManaCore core = (req.Thing as Pawn)?.TryGetComp<CompManaCore>();
            return core != null && core.IsMage ? core : null;
        }

        public override void TransformValue(StatRequest req, ref float val)
        {
            CompManaCore core = Mage(req);
            if (core != null) val *= core.Innate;
        }

        public override string ExplanationPart(StatRequest req)
        {
            CompManaCore core = Mage(req);
            if (core == null) return null;
            var sb = new StringBuilder();
            // Joined by hand: a keyed string with ": {VALUE}" in it comes out with the value capitalized ("X130%").
            sb.AppendLine("MO_StatPart_Innate".Translate() + ": " + core.Innate.ToStringByStyle(ToStringStyle.PercentZero, ToStringNumberSense.Factor)
                + " (" + "MO_StatPart_InnateRolled".Translate(core.InnateRolled.ToString("0.00").Named("ROLLED")) + ")");
            foreach (MagicTraitDef t in core.Traits)
                if (t.sensitivityOffset != 0f) sb.AppendLine("    " + t.LabelCap + ": " + t.sensitivityOffset.ToStringByStyle(ToStringStyle.FloatTwo, ToStringNumberSense.Offset));
            return sb.ToString().TrimEndNewlines();
        }
    }

    /// <summary>
    /// What the mana core gives a casting stat: `perStage` for each stage it has reached, times the mage's mana
    /// sensitivity (`sensitivity`), their magic traits' mana and regen factors (`traits`: MaxMana or Regen), the mage's
    /// tree passives of that name (`passive`, percent), rounded (`round`).
    /// </summary>
    public class StatPart_ManaCore : StatPart
    {
        public float perStage;
        public bool sensitivity;
        public string traits;
        public string passive;
        public bool round;

        private PassiveStat? passiveStat;
        private bool parsed;

        private PassiveStat? Passive
        {
            get
            {
                if (!parsed) { parsed = true; if (passive != null && Enum.TryParse(passive, out PassiveStat ps)) passiveStat = ps; }
                return passiveStat;
            }
        }

        private static CompManaCore CoreOf(StatRequest req) => (req.Thing as Pawn)?.TryGetComp<CompManaCore>();

        public override void TransformValue(StatRequest req, ref float val)
        {
            CompManaCore core = CoreOf(req);
            if (core == null) return;
            val += perStage * core.Stage;
            if (sensitivity) val *= core.Sensitivity;
            if (traits != null)
                foreach (MagicTraitDef t in core.Traits) val *= traits == "MaxMana" ? t.maxManaFactor : t.regenFactor;
            if (Passive.HasValue) val *= Mathf.Max(0.1f, 1f + core.MageBonus(Passive.Value) / 100f);
            if (round) val = Mathf.Round(val);
        }

        public override string ExplanationPart(StatRequest req)
        {
            CompManaCore core = CoreOf(req);
            if (core == null) return null;
            var sb = new StringBuilder();
            if (perStage != 0f)
                sb.AppendLine("MO_StatPart_Stage".Translate(CoreStage.Label(core.Stage).Named("STAGE"), (perStage * core.Stage).ToStringByStyle(parentStat.toStringStyle, ToStringNumberSense.Offset).Named("VALUE")));
            if (sensitivity) sb.AppendLine("MO_StatPart_Sensitivity".Translate(core.Sensitivity.ToStringByStyle(ToStringStyle.FloatTwo, ToStringNumberSense.Factor).Named("VALUE")));
            if (traits != null)
                foreach (MagicTraitDef t in core.Traits)
                {
                    float f = traits == "MaxMana" ? t.maxManaFactor : t.regenFactor;
                    if (f != 1f) sb.AppendLine("    " + t.LabelCap + ": " + f.ToStringByStyle(ToStringStyle.PercentZero, ToStringNumberSense.Factor));
                }
            if (Passive.HasValue)
            {
                float bonus = core.MageBonus(Passive.Value);
                if (bonus != 0f) sb.AppendLine("MO_StatPart_Passives".Translate((1f + bonus / 100f).ToStringByStyle(ToStringStyle.PercentZero, ToStringNumberSense.Factor).Named("VALUE")));
            }
            return sb.Length > 0 ? sb.ToString().TrimEndNewlines() : null;
        }
    }
}
