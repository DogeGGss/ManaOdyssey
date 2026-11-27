using System.Collections.Generic;
using System.Linq;
using ManaOdyssey.Core;
using RimWorld;
using UnityEngine;
using Verse;

namespace ManaOdyssey.Grimoires
{
    /// <summary>
    /// A GRIMOIRE (2026-11-15, the user: "grimoires will teach a pawn a specific skill, the pawn will be able to read it and
    /// acquire the corresponding skill, even if he has no spell points, if its from his affinity or the raw mana tree"):
    /// one ThingDef, MO_Grimoire, each holding one spell; read with the game's use flow (CompUsable, Defs/Grimoires),
    /// it teaches that spell at its first level for no points (<see cref="CompManaCore.LearnFromGrimoire"/>) and is gone.
    /// An unattuned mage reads any. Its cover takes the affinity's colour (CompColorable over a CutoutComplex mask). A
    /// grimoire made without a spell (a trader's) rolls one; a quest's is rolled to fit the reward (ThingSetMaker_Grimoire). Consumed, odds and prices MINE.
    /// </summary>
    public class CompGrimoire : CompUseEffect
    {
        public SpellDef spell;

        public void SetSpell(SpellDef s)
        {
            spell = s;
            if (s != null) parent.GetComp<CompColorable>()?.SetColor(Grimoire.CoverOf(s));
        }

        public override void PostPostMake()
        {
            base.PostPostMake();
            if (spell == null) SetSpell(Grimoire.RollSpell());
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Defs.Look(ref spell, "moGrimoireSpell");
        }

        public override string TransformLabel(string label) =>
            spell == null ? label : "MO_Book_Label".Translate(spell.label.Named("SPELL")).ToString();

        public override string CompInspectStringExtra() => spell == null ? null
            : "MO_Book_Inspect".Translate(Grimoire.AffinityName(spell.affinity).Named("AFFINITY"), ("MO_Tier_" + spell.tier).Translate().Named("TIER")).ToString();

        public override string GetDescriptionPart() => spell == null ? null
            : "MO_Book_Teaches".Translate(spell.LabelCap.Named("SPELL"), Grimoire.AffinityName(spell.affinity).Named("AFFINITY"), ("MO_Tier_" + spell.tier).Translate().Named("TIER"))
              + "\n\n" + spell.description;

        public override AcceptanceReport CanBeUsedBy(Pawn p)
        {
            CompManaCore core = p.TryGetComp<CompManaCore>();
            return core == null ? "MO_Book_NotMage".Translate(p.LabelShortCap.Named("PAWN")) : core.CanRead(spell);
        }

        public override void DoEffect(Pawn usedBy)
        {
            base.DoEffect(usedBy);
            CompManaCore core = usedBy.TryGetComp<CompManaCore>();
            if (core == null || !core.LearnFromGrimoire(spell)) return;
            int level = core.LevelOf(spell);
            Messages.Message((level > 1
                ? "MO_Book_Raised".Translate(usedBy.LabelShortCap.Named("PAWN"), spell.LabelCap.Named("SPELL"), level.Named("LEVEL"))
                : "MO_Book_Learned".Translate(usedBy.LabelShortCap.Named("PAWN"), spell.LabelCap.Named("SPELL"))), usedBy, MessageTypeDefOf.PositiveEvent);
        }
    }

    /// <summary>A grimoire is worth its spell: by tier, more for a rarer affinity.</summary>
    public class StatPart_GrimoireValue : StatPart
    {
        public override void TransformValue(StatRequest req, ref float val)
        {
            if (Of(req) is SpellDef s) val = Grimoire.ValueOf(s);
        }

        public override string ExplanationPart(StatRequest req) =>
            Of(req) is SpellDef s ? "MO_Book_ValueLine".Translate(("MO_Tier_" + s.tier).Translate().Named("TIER"), Grimoire.ValueOf(s).ToStringMoney().Named("VALUE")).ToString() : null;

        private static SpellDef Of(StatRequest req) =>
            req.HasThing && req.Def == Grimoire.Def ? req.Thing.TryGetComp<CompGrimoire>()?.spell : null;
    }

    /// <summary>
    /// A QUEST REWARD grimoire (Patches/Grimoires.xml adds this to the options of Reward_ItemsStandard): one grimoire whose
    /// spell is worth what the reward has left to give, at least 40% of it, so a God spell never comes out of a small
    /// quest. The reward counts the thing's own value (Reward_Items reads TotalMarketValue), so its silver fillers follow.
    /// Not for a reward under MinReward: there most of vanilla's options cannot fit and drop out of the draw, and grimoires
    /// came in 82% of rewards of 400 (bench, 2026-11-15); above it, at weight 0.5, in about one item reward in ten.
    /// </summary>
    public class ThingSetMaker_Grimoire : ThingSetMaker
    {
        public const float MinReward = 1000f;

        protected override bool CanGenerateSub(ThingSetMakerParams parms) =>
            Grimoire.Def != null && (parms.validator == null || parms.validator(Grimoire.Def))
            && (!parms.totalMarketValueRange.HasValue || parms.totalMarketValueRange.Value.max >= MinReward);

        protected override void Generate(ThingSetMakerParams parms, List<Thing> outThings)
        {
            SpellDef s = parms.totalMarketValueRange is FloatRange r
                ? Grimoire.RollSpellWorth(Mathf.Max(r.min, r.max * 0.4f), r.max)
                : Grimoire.RollSpell();
            if (s != null) outThings.Add(Grimoire.Make(s));
        }

        protected override IEnumerable<ThingDef> AllGeneratableThingsDebugSub(ThingSetMakerParams parms)
        {
            if (Grimoire.Def != null) yield return Grimoire.Def;
        }
    }

    public static class Grimoire
    {
        private static ThingDef def;
        public static ThingDef Def => def ?? (def = DefDatabase<ThingDef>.GetNamedSilentFail("MO_Grimoire"));

        // By tier, Novice to God; times 1.25 a star above three (a primordial divergent's God spell: 16,800). MINE.
        private static readonly float[] ValueByTier = { 150f, 300f, 600f, 1200f, 2400f, 4800f, 9600f };
        public static float MinValue => ValueByTier[0];
        // How likely each tier is in a grimoire rolled from nothing (a tier first, then one of its spells): low tiers common,
        // God ones one in fifty. MINE.
        private static readonly float[] RollByTier = { 32f, 24f, 18f, 12f, 8f, 4f, 2f };
        private const float RawManaShare = 0.25f;

        public static float ValueOf(SpellDef s)
        {
            int stars = AffinityBook.Get(s.affinity)?.stars ?? 3;
            return Mathf.Round(ValueByTier[Mathf.Clamp((int)s.tier, 0, 6)] * (1f + 0.25f * Mathf.Max(0, stars - 3)) * ManaOdysseySettings.Current.grimoireValue);
        }

        /// <summary>"Fire", "raw mana": the Grimoire's own names (raw mana is no Affinities entry).</summary>
        public static string AffinityName(string key) => AffinityBook.Get(key)?.label ?? Affinities.Label(key);

        public static Color CoverOf(SpellDef s) => AffinityBook.Get(s.affinity)?.color ?? Color.white;

        /// <summary>A spell for a grimoire from nothing: raw mana's a quarter of the time, else an affinity by the roll's weights.</summary>
        public static SpellDef RollSpell()
        {
            string key = Rand.Chance(RawManaShare) ? AffinityBook.ManaKey : CompManaCore.RollAffinity();
            MagicTree tree = MagicTree.For(key) ?? MagicTree.Mana;
            if (tree == null) return null;
            var spells = tree.nodes.Where(n => n.IsSpell && !ManaDomain.IsDomain(n.spell)).ToList();   // a domain is earned, never read
            if (!spells.Select(n => n.tier).Distinct().TryRandomElementByWeight(t => RollByTier[Mathf.Clamp(t, 0, 6)], out int tier)) return null;
            return spells.Where(n => n.tier == tier).RandomElement().spell;
        }

        /// <summary>
        /// A spell worth between lo and hi: an affinity rolled as for a grimoire from nothing, then one of its tiers that fits,
        /// by the tiers' weights; ten affinities tried, then raw mana (its tiers double, so one always fits a range of 2.5x).
        /// </summary>
        public static SpellDef RollSpellWorth(float lo, float hi)
        {
            for (int i = 0; i <= 10; i++)
            {
                string key = i == 10 || Rand.Chance(RawManaShare) ? AffinityBook.ManaKey : CompManaCore.RollAffinity();
                MagicTree tree = MagicTree.For(key);
                if (tree == null) continue;
                var fit = tree.nodes.Where(n => n.IsSpell && !ManaDomain.IsDomain(n.spell) && ValueOf(n.spell) >= lo && ValueOf(n.spell) <= hi).ToList();
                if (fit.TryRandomElementByWeight(n => RollByTier[Mathf.Clamp(n.tier, 0, 6)], out var pick)) return pick.spell;
            }
            return null;
        }

        public static Thing Make(SpellDef s)
        {
            Thing t = ThingMaker.MakeThing(Def);
            t.TryGetComp<CompGrimoire>()?.SetSpell(s);
            return t;
        }

        // A stranger mage carries a grimoire of a spell they know one time in seven, on their first spawn (beside the staff,
        // the robe and the potions): dropped with them, or found on their body. MINE.
        public static float StockShare => ManaOdysseySettings.Current.grimoireShare;

        public static void Stock(Pawn pawn, CompManaCore core)
        {
            if (Def == null || pawn.inventory == null || pawn.Faction == Faction.OfPlayer || !pawn.RaceProps.Humanlike) return;
            if (pawn.DevelopmentalStage != DevelopmentalStage.Adult || !core.IsMage) return;
            Rand.PushState(pawn.thingIDNumber ^ 0x47524d);
            try
            {
                if (!Rand.Chance(StockShare)) return;
                core.TrainAsNpc();
                List<SpellDef> known = core.KnownSpells().Where(s => MagicTree.For(s.affinity)?.NodeOf(s) != null).ToList();
                if (known.TryRandomElement(out SpellDef pick)) pawn.inventory.innerContainer.TryAdd(Make(pick));
            }
            finally { Rand.PopState(); }
        }
    }
}
