using System;
using System.Collections.Generic;
using System.Linq;
using ManaOdyssey.Council;
using RimWorld;
using UnityEngine;
using Verse;

namespace ManaOdyssey.Core
{
    /// <summary>
    /// A pawn's mana core: how far it is refined, how sensitive to mana the
    /// pawn is, their affinity and the traits of their magic. Shown in the
    /// Mana tab (<see cref="Hud.ITab_ManaCore"/>).
    ///
    /// The core is refined by MEDITATING (the game's own Meditate job, so a
    /// meditation spot, a time assignment and recreation all count): every
    /// hour spent in it is an hour of refinement, times sensitivity and
    /// traits. Its stage sets the size of the mana pool and how fast it fills
    /// (<see cref="CompManaCast"/> reads them).
    ///
    /// Rolled the first time it is asked for, from the pawn's id, so the same
    /// pawn rolls the same core. Every number is a PLACEHOLDER.
    ///
    /// It also keeps what the mage has LEARNED: the spells of the Magic Tree
    /// (<see cref="MagicTree"/>, <see cref="Hud.Window_MagicTree"/>), the level
    /// of each, the PASSIVES of every tree, and the spell points they are
    /// learned with. Where spell points come from was decided by the user:
    /// "should come randomly from meditating, as well as each core level, and
    /// when using spells at certain points". How many each gives is a
    /// placeholder. What the learned passives give is summed here
    /// (<see cref="SpellBonus"/>, <see cref="MageBonus"/>) and read where the
    /// spells' numbers are worked out (<see cref="ManaCastUtility"/>).
    /// </summary>
    public class CompManaCore : ThingComp
    {
        private bool rolled;
        private float refined;              // refinement, in hours at sensitivity 1
        private float sensitivity = 1f;
        private string affinity;
        // Born a mage or not (the mod's settings say how many are). A core rolled before this existed is a mage's: in a
        // running save everyone already seen keeps their magic (user, 2026-10-25). A non-mage has no tab, spell or tree;
        // awakening one later is possible in principle, not built.
        private bool mage = true;
        private bool armed;                 // given a staff of their level, or passed over, when they first spawned
        private List<MagicTraitDef> traits = new List<MagicTraitDef>();
        private int stageSeen = -1;         // last stage announced

        // -- Spell points: PLACEHOLDERS, all five numbers -----------------------------
        /// <summary>What a mage has before anything else, so that the tree is not shut on day one.</summary>
        public static int StartingPoints => ManaOdysseySettings.Current.startingPoints;
        /// <summary>Each new stage of the core; a new band (a breakthrough) gives more.</summary>
        public static int PointsPerStage => ManaOdysseySettings.Current.pointsPerStage;
        public static int PointsPerBand => ManaOdysseySettings.Current.pointsPerBand;
        /// <summary>Meditating: one point about every this many hours spent at it, at random.</summary>
        public static float MeditationPointMtbHours => ManaOdysseySettings.Current.meditationPointHours;     // 0: none
        /// <summary>
        /// Meditation a day the core takes in fully; past it, a quarter (balance pass 2026-11-15: twelve hours a day sat had
        /// refined three times as fast as four). Sensitivity speeds refining up to RefineSensitivityCap (eltex, traits and
        /// genes can stack it past 3).
        /// </summary>
        public static float FullHoursADay => ManaOdysseySettings.Current.fullHoursADay;
        public static float PastFullShare => ManaOdysseySettings.Current.pastFullShare;
        public static float RefineSensitivityCap => ManaOdysseySettings.Current.refineSensitivityCap;
        /// <summary>Meditating gives mana back this many times as fast (balance pass 2026-11-15: passive regeneration refills the
        /// reserve in about eight hours, meditating in about one and a half).</summary>
        public static float MeditationRegenFactor => ManaOdysseySettings.Current.meditationRegenFactor;
        /// <summary>Casting: the n-th point comes at this many spells cast. 5, 15, 30, 50, 75, 105...</summary>
        public static int CastsFor(int n)
        {
            int first = ManaOdysseySettings.Current.castsForFirstPoint;      // 0: casting gives no point
            return first <= 0 ? int.MaxValue : first * n * (n + 1) / 2;
        }

        private Dictionary<SpellDef, int> spells = new Dictionary<SpellDef, int>();
        /// <summary>The passives learned, as "affinity/node id" (<see cref="MagicTree.KeyOf"/>): a tree's own.</summary>
        private HashSet<string> passives = new HashSet<string>();
        private Bonuses bonuses;            // what they give, summed; null: to be worked out
        private int spellPoints;
        private int stagePaid = -1;         // the highest stage whose points were given; -1: not even the first ones
        private int spellsCast;
        private int castPoints;             // points that casting has given so far
        private List<SpellDef> castable;    // the learned spells that have a button, in order; null: to be worked out
        private int lastCast = -999999;     // when they last let a spell go (an affinity variant's stillness counts from it)

        // -- Attunement: the affinities whose trees the mage can LEARN from (the Grimoire shows and changes it) --------
        // Born attuned to their affinity, and to raw mana, which every mage has. HOW MANY AFFINITIES a core holds is its
        // AttuneKind, shown as a trait (2026-11-15, the user: "Unattuned ... doesn't have any affinity but can read any
        // grimoire, and traits names for 2 affinities, 3 affinities and 4 affinities"): one slot for most, two, three or
        // four for a few; the affinity they were born with takes one, a mage born with none has theirs free. A free slot is
        // filled in the Grimoire with any affinity (a "seen it first" rule was tried and dropped the same day, the user: "people
        // will just think it's lacking all those magics"). An unattuned mage has no slot at all and reads any grimoire instead. A
        // stranger fills the slots of a dual-attuned core and up with random affinities when trained. Odds MINE.
        private List<string> attuned = new List<string>();     // beyond the one they were born with
        private int extraSlots;
        private int attuneKind = -1;    // AttuneKind; -1: not rolled yet (an older save's core rolls it when first asked)
        private string lastTree;        // the affinity tree they last opened (the user, 2026-11-15: the Affinity Tree button opens it)

        /// <summary>The affinity tree the Mana tab's button opens: the last one opened if still theirs, else their first; null (the Grimoire) with none.</summary>
        public string TreeToOpen => lastTree != null && IsAttuned(lastTree) && lastTree != AffinityBook.ManaKey
            ? lastTree : AttunedAffinities.FirstOrDefault();

        public void Notify_TreeOpened(string key)
        {
            if (key != AffinityBook.ManaKey && IsAttuned(key)) lastTree = key;
        }
        // Hollowing (Dark): an affinity torn out of them is sealed (its tree read only, its spells not cast) until given back;
        // the dark mage who took it holds it besides their own, in no slot.
        private List<string> taken = new List<string>();
        private int medDay = -1;    // the day medToday counts the meditation of
        private float medToday;
        private int coreCurve = 1;  // 0: refined in hours of the old curve (before the balance pass), scaled on load
        private float lent;     // core hours lent by a spell of their own future (Future Self): given back, never paid in points
        private List<string> stolen = new List<string>();

        private Pawn Pawn => parent as Pawn;

        // -- A mage the player does not command: what they have learned, and fight with (ManaCastAI) ----------------
        // The user, 2026-10-25: the "mana core should define averagely his progress in his affinity trees (considering mana
        // tree as well)". Such a mage is TRAINED once, when first asked: on top of the points their core's stages already
        // paid (as a colonist's), years of practice: 3 a stage and 2 more. They are spent in their real trees by the trees'
        // own rules (open nodes only, costs, levels), three fifths in their affinity's and the rest in raw mana's (all of it
        // in raw mana's for a mage with no affinity), each choice weighed by what it is worth in a fight. So their passives
        // work as a colonist's do. MINE, placeholders. Saved: they keep what they learned (and bring it if they join).
        private bool trained;
        private List<SpellDef> battle;

        /// <summary>The spells this mage fights with: what they have learned that can be cast. Empty for the player's own people.</summary>
        public List<SpellDef> BattleSpells
        {
            get
            {
                if (battle != null) return battle;
                Pawn p = Pawn;
                // An animal of the player's (a tamed creature mage) has no Magic Tree to learn from: it trains and fights as a stranger.
                bool own = p != null && p.Faction == Faction.OfPlayer && p.RaceProps.Humanlike;
                if (p != null && !own && IsMage) TrainAsNpc();      // first: it clears this list when done
                battle = new List<SpellDef>();
                if (p == null || own || !IsMage) return battle;
                foreach (KeyValuePair<SpellDef, int> kv in spells)
                    if (kv.Value > 0 && kv.Key.cast != null && ManaCastAI.RoleOf(kv.Key) != SpellRole.None) battle.Add(kv.Key);
                return battle;
            }
        }

        /// <summary>The tier of the greatest spell this mage has learned (-1: none); a mage not of the player's trains first.</summary>
        public int HighestTierKnown()
        {
            if (!IsMage) return -1;
            if (Pawn is Pawn p && p.Faction != Faction.OfPlayer) TrainAsNpc();
            int best = -1;
            foreach (KeyValuePair<SpellDef, int> kv in spells)
                if (kv.Value > 0 && (int)kv.Key.tier > best) best = (int)kv.Key.tier;
            return best;
        }

        /// <summary>
        /// How far a core may have come when it is first rolled, by the threat the storyteller would send now (2026-10-25,
        /// the user agreed, for strangers; colonists too since the balance pass of 2026-11-15): a raid of 300 points could
        /// hold a mage who wipes out the colony. At most stage 1 at the start, 3 at 300 points, 6 at 1,000, 9 at 2,000, 12 at
        /// 3,500, 15 at 5,000, any at 7,000 (a God spell needs the last stage, MagicTree.StageForTier). MINE. Only when the
        /// roll is made: a core already rolled keeps its stage.
        /// </summary>
        public static readonly SimpleCurve StageByThreat = new SimpleCurve
        {
            // Balance pass 2026-11-15: in step with a player's mage meditating four hours a day (stage 9 about year 1, 12
            // year 2, the last about year 5), read against a usual storyteller's raid points over those years.
            new CurvePoint(0f, 1f), new CurvePoint(300f, 3f), new CurvePoint(1000f, 6f), new CurvePoint(2000f, 9f),
            new CurvePoint(3500f, 12f), new CurvePoint(5000f, 15f), new CurvePoint(7000f, CoreStage.Count - 1),
        };

        public static int StageCapNow()
        {
            IIncidentTarget at = Current.Game == null ? null : (IIncidentTarget)Find.AnyPlayerHomeMap ?? Find.World;
            if (at == null || Find.Storyteller == null) return CoreStage.Count - 1;
            return Mathf.FloorToInt(StageByThreat.Evaluate(StorytellerUtility.DefaultThreatPointsNow(at) * ManaOdysseySettings.Current.threatCapFactor));
        }

        /// <summary>The cap for this pawn, or none when the player's settings lift it for colonists or for strangers.</summary>
        public static int StageCapFor(Pawn p)
        {
            ManaOdysseySettings s = ManaOdysseySettings.Current;
            bool player = p != null && p.Faction == Faction.OfPlayer;
            return (player ? s.colonistsCappedByThreat : s.strangersCappedByThreat) ? StageCapNow() : CoreStage.Count - 1;
        }

        /// <summary>The God spells this mage has learned; a mage not of the player's trains first, as for a fight.</summary>
        public List<SpellDef> GodSpells()
        {
            var gods = new List<SpellDef>();
            if (!IsMage) return gods;
            if (Pawn is Pawn p && p.Faction != Faction.OfPlayer) TrainAsNpc();
            foreach (KeyValuePair<SpellDef, int> kv in spells)
                if (kv.Value > 0 && kv.Key.tier == SpellTier.God) gods.Add(kv.Key);
            return gods;
        }

        public void TrainAsNpc()
        {
            if (trained || !IsMage) return;
            trained = true;
            Begin();
            if (Build != null) GrantBuild(Build);
            else FillSlotsAsNpc();
            // What a player's mage of that core would have had besides its stages: a point every six hours of the meditating
            // that refined it, and the casting done meanwhile.
            int stage = Stage;
            float every = MeditationPointMtbHours;
            spellPoints += (every > 0f ? Mathf.RoundToInt(CoreStage.HoursTo(stage) / every) : 0) + 2 * stage;
            SpendAsNpc();
        }

        // A rank of the Magic Council is built, not rolled: what its build gives comes free, and the points go on top.
        private CouncilBuild Build => Pawn?.kindDef?.GetModExtension<CouncilBuild>();

        private void GrantBuild(CouncilBuild b)
        {
            MagicTree raw = MagicTree.For(AffinityBook.ManaKey);
            if (affinity != null && b.ownLevel > 0) LearnWhole(MagicTree.For(affinity), b.ownLevel);
            if (!b.domain) foreach (SpellDef s in spells.Keys.Where(ManaDomain.IsDomain).ToList()) spells.Remove(s);    // generals have none
            if (raw == null) return;
            if (b.rawLevel > 0) LearnWhole(raw, b.rawLevel);
            if (b.kit == null) return;
            foreach (SpellDef spell in b.kit)
                foreach (MagicTree.Node n in WayUp(raw, raw.NodeOf(spell), new Dictionary<MagicTree.Node, int>()))
                    Grant(raw, n, 1);
        }

        // An NPC mage's points into their trees: three fifths to their affinities (shared out evenly), the rest to raw mana,
        // what is left to their affinities again. Also for points they come by after training (a mana link's push).
        private void SpendAsNpc()
        {
            var owns = AttunedAffinities.Select(MagicTree.For).Where(t => t != null).ToList();
            MagicTree raw = MagicTree.For(AffinityBook.ManaKey);
            Rand.PushState(Gen.HashCombineInt(parent.thingIDNumber, 0x5452414e ^ spellPoints));
            try
            {
                int share = owns.Count > 0 ? Mathf.RoundToInt(spellPoints * 0.6f) : 0;
                for (int i = 0; i < owns.Count; i++)
                    Spend(owns[i], spellPoints - (share / owns.Count + (i < share % owns.Count ? 1 : 0)));    // the first get what does not divide
                if (raw != null) Spend(raw, 0);
                foreach (MagicTree own in owns) Spend(own, 0);
                if (Pawn is Pawn p && !p.RaceProps.Humanlike) KeepFewAsCreature();
            }
            finally { Rand.PopState(); }
            castable = null;
            battle = null;
            bonuses = null; MagicStatDefOf.Changed();
        }

        // A creature mage (2026-11-17, the user: "if they have magic only give them 2 to 3 spells because it become too hard
        // to handle") keeps two or three of what it learned: its strongest attacks, and one other spell if it has one; no passives.
        private void KeepFewAsCreature()
        {
            int count = Rand.RangeInclusive(2, 3);
            var known = spells.Where(kv => kv.Value > 0 && kv.Key.cast != null && ManaCastAI.RoleOf(kv.Key) != SpellRole.None)
                .Select(kv => kv.Key).OrderByDescending(s => (int)s.tier).ToList();
            var attacks = known.Where(s => ManaCastAI.RoleOf(s) == SpellRole.Attack).ToList();
            var other = known.Where(s => ManaCastAI.RoleOf(s) != SpellRole.Attack).Take(1).ToList();
            var keep = new HashSet<SpellDef>(attacks.Take(count - other.Count).Concat(other));
            foreach (SpellDef s in known) { if (keep.Count >= count) break; keep.Add(s); }
            foreach (SpellDef s in spells.Keys.ToList()) if (!keep.Contains(s)) spells.Remove(s);
            passives.Clear();
        }

        /// <summary>
        /// THE MANA LINK'S PUSH (2026-10-25, the user: "go with the push"; HediffComp_ManaLink): each level of mana link
        /// (psylink) gained pushes the core one stage on, with that stage's points; the first awakens a non-mage as a mage
        /// of raw mana. A link comes from the Empire's ceremonies, anima linking, a linkstone (neuroformer) or the
        /// blinding ritual, at most 6 a pawn. A pawn not of the player's (a noble, whose link is set when they are made)
        /// is pushed no further than the raid cap (<see cref="StageCapNow"/>).
        /// </summary>
        public void LinkLevelsGained(int n)
        {
            if (n <= 0) return;
            Roll();
            Pawn p = Pawn;
            bool player = p != null && p.Faction == Faction.OfPlayer;
            Awaken();
            if (!player) n = Mathf.Min(n, Mathf.Max(0, StageCapFor(p) - Stage));
            PushStages(n);
            if (!player && trained) SpendAsNpc();
        }

        // Learns in this tree until only `keep` points are left (or nothing more can be learned there).
        private void Spend(MagicTree tree, int keep)
        {
            var open = new List<MagicTree.Node>();
            var reach = new Dictionary<MagicTree.Node, int>();
            CouncilBuild build = Build;
            bool Allowed(MagicTree.Node n) => build == null || (n.tier <= (int)build.maxTier && LevelOf(tree, n) < build.maxLevel);
            // A HANDFUL OF SPELLS, RAISED (2026-11-17, the user: NPC mages "unlock a maximum amount of skills instead of
            // upgrading the one they also have"): a mage knows at most SpellCap spells (3, one more every two core stages:
            // 11 at the top), and the more of them they know, the likelier a point raises one instead of opening a new one.
            // A Council rank's build is tuned by hand and has no cap.
            int cap = build != null ? int.MaxValue : ManaOdysseySettings.Current.strangerSpellsBase + Stage / 2;
            for (int guard = 0; guard < 400 && spellPoints > keep; guard++)
            {
                int known = spells.Count(kv => kv.Value > 0);
                bool full = known >= cap;
                if ((full || Rand.Chance((float)known / cap)) && Raise(tree, keep, Allowed)) continue;
                if (!full)
                {
                    // A goal, as a player would: a spell not known yet, the higher the likelier, whose way up from what is
                    // learned they can pay for; then everything on that way, from the bottom. Learning whatever is open at
                    // random spread the points so wide that a mage at the top of the core knew nothing above Saint.
                    reach.Clear();
                    int budget = spellPoints - keep;
                    open.Clear();
                    foreach (MagicTree.Node n in tree.nodes)
                        if (n.IsSpell && LevelOf(tree, n) == 0 && Allowed(n) && ManaCastAI.RoleOf(n.spell) != SpellRole.None && Reach(tree, n, reach) <= budget
                            && WayUp(tree, n, reach).Count(w => w.IsSpell) <= cap - known) open.Add(n);     // the spells on the way count too
                    if (open.TryRandomElementByWeight(n => WorthInAFight(tree, n) * (1 + n.tier), out MagicTree.Node goal))
                    {
                        List<MagicTree.Node> way = WayUp(tree, goal, reach);
                        bool learnt = false;
                        for (int i = way.Count - 1; i >= 0; i--) learnt |= Learn(tree, way[i]);
                        if (learnt) continue;
                    }
                }
                if (Raise(tree, keep, Allowed)) continue;
                // Nothing to climb to or raise: a passive, and a new spell only while there is room for one (a mage with all
                // they know at its top keeps the rest of their points: a handful of strong spells beats a crowd).
                open.Clear();
                foreach (MagicTree.Node n in tree.nodes)
                    if (LevelOf(tree, n) == 0 && (!n.IsSpell || !full) && Allowed(n) && tree.CanLearn(this, n) && spellPoints - MagicTree.CostOf(n) >= keep) open.Add(n);
                if (open.Count == 0 || !open.TryRandomElementByWeight(n => WorthInAFight(tree, n), out MagicTree.Node pick)) return;
                if (!Learn(tree, pick)) return;
            }
        }

        // Raises a spell of this tree the mage fights with, the stronger the likelier.
        private bool Raise(MagicTree tree, int keep, Func<MagicTree.Node, bool> allowed)
        {
            var known = new List<MagicTree.Node>();
            foreach (MagicTree.Node n in tree.nodes)
                if (n.IsSpell && LevelOf(tree, n) > 0 && allowed(n) && ManaCastAI.RoleOf(n.spell) != SpellRole.None
                    && tree.CanLearn(this, n) && spellPoints - MagicTree.CostOf(n) >= keep) known.Add(n);
            return known.TryRandomElementByWeight(n => WorthInAFight(tree, n) * (1 + n.tier), out MagicTree.Node pick) && Learn(tree, pick);
        }

        // `goal` and every unlearned node on its cheapest way down to something learned (or the core), goal first.
        private List<MagicTree.Node> WayUp(MagicTree tree, MagicTree.Node goal, Dictionary<MagicTree.Node, int> reach)
        {
            var way = new List<MagicTree.Node>();
            for (MagicTree.Node n = goal; n != null && LevelOf(tree, n) == 0; )
            {
                way.Add(n);
                MagicTree.Node next = null;
                if (!n.fromCore)
                    foreach (MagicTree.Node b in n.below)
                        if (next == null || Reach(tree, b, reach) < Reach(tree, next, reach)) next = b;
                n = next;
            }
            return way;
        }

        // What learning `n` costs with every unlearned node on the cheapest way down to something learned (or the core).
        private int Reach(MagicTree tree, MagicTree.Node n, Dictionary<MagicTree.Node, int> memo)
        {
            if (LevelOf(tree, n) > 0) return 0;
            if (memo.TryGetValue(n, out int r)) return r;
            memo[n] = int.MaxValue / 2;      // links only climb, but a bad Def must not loop
            int below = n.fromCore ? 0 : int.MaxValue / 2;
            foreach (MagicTree.Node b in n.below) below = Mathf.Min(below, Reach(tree, b, memo));
            return memo[n] = MagicTree.CostOf(n) + below;
        }

        private float WorthInAFight(MagicTree tree, MagicTree.Node n)
        {
            float cost = Mathf.Sqrt(MagicTree.CostOf(n));
            if (!n.IsSpell) return (n.Keystone ? 0.6f : n.Notable ? 1.6f : 1f) / cost;
            SpellRole r = ManaCastAI.RoleOf(n.spell);
            float w = (r & SpellRole.Attack) != 0 ? 3f : (r & (SpellRole.Defense | SpellRole.Counter | SpellRole.Shelter)) != 0 ? 2.5f
                : (r & SpellRole.Domain) != 0 ? 3f
                : (r & (SpellRole.Heal | SpellRole.Buff | SpellRole.Summon | SpellRole.Surge)) != 0 ? 2f : (r & SpellRole.Escape) != 0 ? 1.5f : 0.3f;
            w *= 1f + 0.8f * n.tier;      // the higher, the better: a mage's core is shown by the great spells they know
            if (LevelOf(tree, n) > 0) w *= (r & SpellRole.Attack) != 0 ? 0.4f : 0.2f;     // raising a known spell, below learning a new one
            return w / cost;
        }

        // -- What the tab shows -------------------------------------------------

        public float Refined { get { Roll(); return refined; } }

        public int Stage => CoreStage.At(Refined, out _);

        public int StageAndThrough(out float through) => CoreStage.At(Refined, out through);

        /// <summary>
        /// MANA SENSITIVITY: sizes spells and speeds refinement. It IS the game's psychic sensitivity (2026-10-25, the user:
        /// "merge both and it's just one stat to manage"): the game's traits, genes, gear and hediffs, then a mage's own
        /// gift on top (<see cref="Innate"/>, <see cref="StatPart_InnateSensitivity"/>). 1 is an ordinary person; 0 cannot cast.
        /// </summary>
        public float Sensitivity
        {
            get
            {
                Pawn p = Pawn;
                return p != null ? p.GetStatValue(StatDefOf.PsychicSensitivity, true, 60) : Innate;
            }
        }

        /// <summary>A mage's own gift, rolled with their core, and their magic traits: what the stat is multiplied by.</summary>
        public float Innate
        {
            get
            {
                Roll();
                float s = sensitivity;
                foreach (MagicTraitDef t in traits) s += t.sensitivityOffset;
                return Mathf.Max(0.1f, s);
            }
        }

        /// <summary>The gift as it was rolled, before the magic traits.</summary>
        public float InnateRolled { get { Roll(); return sensitivity; } }

        /// <summary>Null for a mage of raw mana only, and for a non-mage.</summary>
        public string Affinity { get { Roll(); return affinity; } }

        public bool IsMage { get { Roll(); return mage; } }

        /// <summary>Whether the core has been rolled yet, without rolling it (StatPart_MageValue must not).</summary>
        public bool Rolled => rolled;

        public List<MagicTraitDef> Traits { get { Roll(); return traits; } }

        /// <summary>Hours of refinement an hour of meditation is worth.</summary>
        public float RefineRate
        {
            get
            {
                float r = Mathf.Min(Sensitivity, RefineSensitivityCap);
                foreach (MagicTraitDef t in Traits) r *= t.meditationFactor;
                return r;
            }
        }

        public bool Meditating => Pawn?.CurJobDef == JobDefOf.Meditate;

        public float MaxMana
        {
            get
            {
                // The stat (Stats_Magic.xml): the core's stage, traits and passives (StatPart_ManaCore), and gear.
                Pawn p = Pawn;
                return p != null ? MagicStatDefOf.Of(p, MagicStatDefOf.MO_ManaReserve) : 60f + 20f * Stage;
            }
        }

        public float RegenPerSecond
        {
            get
            {
                Pawn p = Pawn;
                return p != null ? MagicStatDefOf.Of(p, MagicStatDefOf.MO_ManaRegen) : 1f + 0.25f * Stage;
            }
        }

        public static string SensitivityLabel(float s)
        {
            string key = s < 0.7f ? "Faint" : s < 0.9f ? "Modest" : s < 1.1f ? "Average" : s < 1.35f ? "Keen" : s < 1.7f ? "Gifted" : "Prodigious";
            return ("MO_Sensitivity_" + key).Translate();
        }

        // -- What they have learned ------------------------------------------------

        /// <summary>The level a spell is learned at, 0 when it is not.</summary>
        public int LevelOf(SpellDef spell) => spell != null && spells.TryGetValue(spell, out int l) ? l : 0;

        /// <summary>A node of a tree: its spell's level, or 1 for a passive that is learned. 0 when it is not.</summary>
        public int LevelOf(MagicTree tree, MagicTree.Node n)
        {
            if (n == null) return 0;
            if (n.IsSpell) return LevelOf(n.spell);
            return tree != null && passives.Contains(tree.KeyOf(n)) ? 1 : 0;
        }

        public int PassivesLearned => passives.Count;

        public int SpellPoints { get { Begin(); return spellPoints; } }

        public int SpellsCast => spellsCast;

        /// <summary>How many spells cast the next point from casting comes at.</summary>
        public int NextCastPointAt => CastsFor(castPoints + 1);

        /// <summary>The first points, and those of the stages the core had already reached.</summary>
        private void Begin()
        {
            if (stagePaid >= 0) return;
            Roll();
            stagePaid = 0;
            spellPoints += StartingPoints;
            PayStages(CoreStage.At(refined, out _));
        }

        private int PayStages(int stage)
        {
            int gained = 0;
            while (stagePaid < stage)
            {
                stagePaid++;
                gained += CoreStage.Phase(stagePaid) == 0 ? PointsPerBand : PointsPerStage;
            }
            spellPoints += gained;
            return gained;
        }

        private void GainPoints(int n, string key)
        {
            Begin();
            spellPoints += n;
            Pawn p = Pawn;
            if (p != null && p.Faction == Faction.OfPlayer)
                Messages.Message(key.Translate(p.LabelShortCap.Named("PAWN"), n.Named("N"), spellPoints.Named("TOTAL")), p, MessageTypeDefOf.PositiveEvent);
        }

        /// <summary>A spell was cast and let go (JobDriver_ManaCast): certain counts of them give a point.</summary>
        /// <param name="points">False for a spell cast from an artefact: it counts toward no spell point.</param>
        public void Notify_SpellCast(SpellDef spell, bool points = true)
        {
            Begin();
            lastCast = Find.TickManager.TicksGame;
            GameComponent_Notoriety.Cast(Pawn, spell);
            DeathMagic.Cast(Pawn, spell);
            ManaDomain.Cast(Pawn, spell);       // a Star domain strikes with each spell
            // Casting lifts a Penumbra mage's half-shadow. (A Black Flash's free spell is spent where it is paid for.)
            Pawn p = Pawn;
            HediffDef unseen = AffinityVariantDef.StillnessHediff;
            if (unseen != null && p?.health?.hediffSet.GetFirstHediffOfDef(unseen) is Hediff h) p.health.RemoveHediff(h);
            // Casting counts toward points only in a fight (balance pass 2026-11-15: a mage casting a cheap buff all day at home
            // farmed a point an hour).
            if (points && p?.MapHeld != null && (!ManaOdysseySettings.Current.castPointsOnlyInFights || GenHostility.AnyHostileActiveThreatToPlayer(p.MapHeld)))
            {
                spellsCast++;
                while (spellsCast >= CastsFor(castPoints + 1))
                {
                    castPoints++;
                    GainPoints(1, "MO_Points_Casting");
                }
            }
            try { SpellCast?.Invoke(p, spell); }
            catch (Exception e) { Log.ErrorOnce($"{ManaOdysseyMod.LogPrefix} a SpellCast listener threw: {e}", 0x4d4f5343); }
        }

        public enum AttuneKind { Unattuned = 0, Single = 1, Dual = 2, Tri = 3, Quadra = 4 }

        // Of all mages: 1% four, 3% three, 8% two; of the others with no affinity, one in five unattuned. MINE.
        // Super rare since 2026-11-17 (the user: "I'm getting too oftenly like quadri attuned things ... they should be super rare";
        // was 1%, 3%, 8%): 1 mage in 1,000, 200, 40. MINE.
        private static float QuadraOdds => ManaOdysseySettings.Current.quadraOdds;
        private static float TriOdds => ManaOdysseySettings.Current.triOdds;
        private static float DualOdds => ManaOdysseySettings.Current.dualOdds;
        private static float UnattunedOdds => ManaOdysseySettings.Current.unattunedOdds;

        /// <summary>How many affinities the core holds (its trait). Rolled once, on its own seed, so older cores roll it too.</summary>
        public AttuneKind Kind
        {
            get
            {
                if (attuneKind < 0)
                {
                    Roll();
                    Rand.PushState(Gen.HashCombineInt(parent.thingIDNumber, 0x534c4f54));
                    try
                    {
                        float r = Rand.Value;
                        attuneKind = Build != null || RaceMagic.Of(parent.def) != null ? (int)AttuneKind.Single
                            : r < QuadraOdds ? (int)AttuneKind.Quadra
                            : r < QuadraOdds + TriOdds ? (int)AttuneKind.Tri
                            : r < QuadraOdds + TriOdds + DualOdds ? (int)AttuneKind.Dual
                            : affinity == null && Rand.Chance(UnattunedOdds) ? (int)AttuneKind.Unattuned
                            : (int)AttuneKind.Single;
                    }
                    finally { Rand.PopState(); }
                }
                return (AttuneKind)attuneKind;
            }
        }

        /// <summary>No affinity, and never one: any grimoire can be read instead.</summary>
        public bool Unattuned => Kind == AttuneKind.Unattuned && affinity == null;

        /// <summary>How many affinities the mage can be attuned to at once.</summary>
        public int AffinitySlots => (Unattuned ? 0 : Mathf.Max(1, (int)Kind)) + extraSlots;

        /// <summary>The affinity they were born with and those they have attuned to since.</summary>
        public int AttunedCount { get { Roll(); return (affinity != null ? 1 : 0) + attuned.Count; } }

        /// <summary>Their tree can be learned from. Raw mana is every mage's.</summary>
        public bool IsAttuned(string key)
        {
            if (key == AffinityBook.ManaKey) return true;
            Roll();
            if (taken.Contains(key)) return false;
            return key == affinity || attuned.Contains(key) || stolen.Contains(key) || key == GeneAffinity;
        }

        // The affinity an affinity gene holds (beside the one they were born to, outside their slots): read at most once a
        // second, and again whenever a magic gene is added or removed.
        private string geneAffinity;
        private int geneRead = -1;
        private string GeneAffinity
        {
            get
            {
                int now = Current.Game != null ? Find.TickManager.TicksGame : 0;
                if (geneRead < 0 || now - geneRead >= 60) { MagicGenes.Read(Pawn, out _, out geneAffinity); geneRead = now; }
                return geneAffinity;
            }
        }

        /// <summary>
        /// A magic gene was added or removed (Gene_Magic). A core not rolled yet reads the genes when it is; otherwise a
        /// non-mage awakens, and a mage with no affinity, or a pawn still being made (not spawned yet: a newborn), is born to
        /// the gene's. A mage of another affinity keeps theirs and holds the gene's too (IsAttuned).
        /// </summary>
        public void Notify_GenesChanged()
        {
            geneRead = -1;
            castable = null;
            battle = null;
            if (!rolled) return;
            MagicGenes.Read(Pawn, out bool born, out string key);
            if (!born) return;
            bool changed = !mage;
            mage = true;
            if (key != null && !MagicGenes.InFamily(affinity, key) && (affinity == null || changed || !parent.Spawned))
            {
                affinity = MagicGenes.Family(key);
                changed = true;
            }
            if (changed) { bonuses = null; MagicStatDefOf.Changed(); SyncTraits(); }
        }

        /// <summary>Every affinity they can learn from and cast in, raw mana left out: born to, attuned to since, stolen.</summary>
        public IEnumerable<string> AttunedAffinities
        {
            get
            {
                Roll();
                if (affinity != null && !taken.Contains(affinity)) yield return affinity;
                foreach (string k in attuned) if (!taken.Contains(k)) yield return k;
                foreach (string k in stolen) if (!taken.Contains(k)) yield return k;
                string g = GeneAffinity;
                if (g != null && g != affinity && !attuned.Contains(g) && !stolen.Contains(g) && !taken.Contains(g)) yield return g;
            }
        }

        /// <summary>Torn out of them by a dark mage: sealed until given back.</summary>
        public bool IsTaken(string key) => key != null && taken.Contains(key);

        /// <summary>Tears their own affinity out (Hollowing). Null when there is none left to take.</summary>
        public string TakeOwn()
        {
            Roll();
            if (affinity == null || taken.Contains(affinity)) return null;
            taken.Add(affinity);
            castable = null;
            return affinity;
        }

        /// <summary>Holds another's affinity besides their own, in no slot (a dark mage's theft).</summary>
        public bool Steal(string key)
        {
            if (key == null || IsAttuned(key)) return false;
            stolen.Add(key);
            return true;
        }

        /// <summary>What was torn out of them comes back (Second Dawn). The affinities given back, or none.</summary>
        public List<string> GiveBack()
        {
            var back = new List<string>(taken);
            taken.Clear();
            castable = null;
            return back;
        }

        public bool CanAttune(string key) => key != null && IsMage && !IsAttuned(key) && AttunedCount < AffinitySlots && Affinities.Get(key).HasValue;

        /// <summary>Takes a free slot for that affinity. False when it cannot be.</summary>
        public bool Attune(string key)
        {
            if (!CanAttune(key)) return false;
            attuned.Add(key);
            return true;
        }

        /// <summary>
        /// A FREE SLOT IS ROLLED, NOT CHOSEN (2026-11-17, the user: "instead of choosing, we should make it an rng roll,
        /// would be more accurate"): an affinity drawn by the roll's weights, one they do not have yet, takes the slot.
        /// The affinity, or null when there is no free slot.
        /// </summary>
        public string AttuneRandom()
        {
            if (!IsMage || AttunedCount >= AffinitySlots) return null;
            for (int guard = 0; guard < 100; guard++)
            {
                string k = RollAffinity();
                if (!IsAttuned(k) && !taken.Contains(k)) { attuned.Add(k); return k; }
            }
            return null;
        }

        public void DevAddSlot() => extraSlots++;

        // -- Grimoires (Grimoires/CompGrimoire.cs): a book that teaches one spell, points or none (2026-11-15, the user) -----

        /// <summary>Why they cannot learn this spell from a grimoire, or true: a mage, a spell of a tree they have unlocked (raw
        /// mana's is every mage's; an unattuned mage reads any), not known yet.</summary>
        public AcceptanceReport CanRead(SpellDef spell)
        {
            Pawn p = Pawn;
            string who = p?.LabelShortCap ?? "?";
            if (spell == null) return false;
            if (!IsMage) return "MO_Book_NotMage".Translate(who.Named("PAWN"));
            // a known spell is raised a level (2026-11-22, the user), refused only at its last level
            if (LevelOf(spell) >= MagicTree.MaxLevel) return "MO_Book_Known".Translate(who.Named("PAWN"), spell.LabelCap.Named("SPELL"));
            if (MagicTree.For(spell.affinity)?.NodeOf(spell) == null || ManaDomain.IsDomain(spell)) return false;   // a domain is earned, never read
            if (IsTaken(spell.affinity)) return "MO_Book_Taken".Translate(who.Named("PAWN"));
            if (!IsAttuned(spell.affinity) && !Unattuned)
                return "MO_Book_Locked".Translate(who.Named("PAWN"), Affinities.Label(spell.affinity).Named("AFFINITY"));
            int need = MagicTree.StageForTier[Mathf.Clamp((int)spell.tier, 0, MagicTree.StageForTier.Length - 1)];
            if (Stage < need) return "MO_Book_NeedsCore".Translate(who.Named("PAWN"), CoreStage.Label(need).Named("STAGE"));
            return true;
        }

        /// <summary>Learns the spell at its first level, or raises a known one a level, for nothing. False when it cannot be (<see cref="CanRead"/>).</summary>
        public bool LearnFromGrimoire(SpellDef spell)
        {
            Begin();
            if (!CanRead(spell).Accepted) return false;
            spells[spell] = LevelOf(spell) + 1;
            castable = null;
            bonuses = null; MagicStatDefOf.Changed();
            battle = null;
            return true;
        }

        /// <summary>Every spell they know, at any level.</summary>
        public IEnumerable<SpellDef> KnownSpells()
        {
            Begin();
            foreach (KeyValuePair<SpellDef, int> kv in spells) if (kv.Value > 0) yield return kv.Key;
        }

        // A stranger's core of two affinities and up comes with all of them: random ones, by the roll's weights.
        private void FillSlotsAsNpc()
        {
            if (Kind < AttuneKind.Dual) return;
            for (int guard = 0; guard < 40 && AttunedCount < AffinitySlots; guard++)
            {
                string k = RollAffinity();
                if (!IsAttuned(k)) attuned.Add(k);
            }
        }

        // -- For other mods (bridges such as Isekai RPG Leveling's): no reference to them here --------------------------

        /// <summary>Changes how a stranger's core is rolled, as it is rolled (in its seeded roll: Rand is deterministic).</summary>
        public delegate void StrangerRule(Pawn pawn, ref bool mage, ref string affinity, ref int stage);

        /// <summary>
        /// Every rule other mods add, run in order on a pawn not of the player's as its core is rolled (a rank of the Magic
        /// Council keeps its build). Each should touch only what it is about; the stage is clamped afterwards.
        /// </summary>
        public static event StrangerRule StrangerRules;

        /// <summary>Every spell let go by a mage (after its cost is paid).</summary>
        public static event Action<Pawn, SpellDef> SpellCast;

        /// <summary>An affinity drawn by the roll's weights.</summary>
        public static string RollAffinity()
        {
            float pick = Rand.Range(0f, Affinities.All.Sum(Affinities.WeightOf));
            foreach (Affinities.Info a in Affinities.All)
            {
                float w = Affinities.WeightOf(a);
                if (pick < w) return a.key;
                pick -= w;
            }
            return Affinities.All[Affinities.All.Length - 1].key;
        }

        /// <summary>A non-mage becomes a mage of raw mana at the first stage (false: they were one already).</summary>
        public bool Awaken() => Awaken(false);

        /// <summary>The same, saying nothing: for a caller with its own word on why (a bridge's rank-up).</summary>
        public bool Awaken(bool quiet)
        {
            Roll();
            if (mage) return false;
            mage = true;
            affinity = null;
            castable = null;
            battle = null;
            SyncTraits();
            Pawn p = Pawn;
            if (!quiet && p != null && p.Faction == Faction.OfPlayer) Messages.Message("MO_Link_Awakened".Translate(p.LabelShortCap.Named("PAWN")), p, MessageTypeDefOf.PositiveEvent);
            return true;
        }

        /// <summary>
        /// A stranger's core rolled again, with every rule (a rank that changed after the first roll): what they had
        /// learned is forgotten and learned again when next needed, and a staff of the old stage is swapped for one of the new.
        /// </summary>
        public void RerollStranger()
        {
            Pawn p = Pawn;
            if (p == null || p.Faction == Faction.OfPlayer || Build != null) return;
            bool staff = p.equipment?.Primary?.def.defName.StartsWith("MO_Staff_") == true;
            rolled = false;
            trained = false;
            spells.Clear();
            passives.Clear();
            attuned.Clear();
            attuneKind = -1;
            bonuses = null; MagicStatDefOf.Changed();
            castable = null;
            battle = null;
            spellPoints = 0;
            stagePaid = -1;
            stageSeen = -1;
            Roll();
            SyncTraits();
            if (staff && p.Spawned) Crafting.StaffArming.Arm(p, this);
        }

        /// <summary>DEV (and the bench): a mage now, with an affinity rolled if they had none.</summary>
        public void DevMakeMage()
        {
            Roll();
            mage = true;
            if (affinity == null) affinity = RollAffinity();
            castable = null;
            battle = null;
            SyncTraits();
        }

        public void DevResetAttunement()
        {
            attuned.Clear();
            extraSlots = 0;
        }

        /// <summary>
        /// Learns the spell or the passive, or raises the spell a level, for what it costs. False when it cannot be: a
        /// tree the mage is not attuned to is read, not learned.
        /// </summary>
        public bool Learn(MagicTree tree, MagicTree.Node node)
        {
            Begin();
            if (tree == null || !IsMage || !IsAttuned(tree.affinity) || !tree.CanLearn(this, node)) return false;
            spellPoints -= MagicTree.CostOf(node);
            if (node.IsSpell)
            {
                spells[node.spell] = LevelOf(node.spell) + 1;
                castable = null;
            }
            else passives.Add(tree.KeyOf(node));
            bonuses = null; MagicStatDefOf.Changed();     // a level adds its own upgrade (SpellLevels), a passive its effects
            return true;
        }

        /// <summary>A spell of their own, inscribed in the Spellforge: it is theirs, for what its tier costs.</summary>
        public bool LearnForged(SpellDef spell, int cost)
        {
            Begin();
            if (spell == null || !IsMage || spellPoints < cost) return false;
            spellPoints -= cost;
            spells[spell] = 1;
            castable = null;
            return true;
        }

        public void DevAddPoints(int n)
        {
            Begin();
            spellPoints = Mathf.Max(0, spellPoints + n);
        }

        public void DevLearnAll(MagicTree tree) => LearnWhole(tree, 1);

        /// <summary>The whole tree for free: every passive, every spell at this level at least.</summary>
        public void LearnWhole(MagicTree tree, int level)
        {
            Begin();
            foreach (MagicTree.Node n in tree.nodes) Grant(tree, n, level);
        }

        private void Grant(MagicTree tree, MagicTree.Node n, int level)
        {
            if (n.IsSpell) { if (LevelOf(n.spell) < level) spells[n.spell] = level; }
            else passives.Add(tree.KeyOf(n));
            castable = null;
            bonuses = null; MagicStatDefOf.Changed();
        }

        /// <summary>What another mage learned in that affinity, spells at their levels and passives, is theirs now too (Hollowing).</summary>
        public void TakeLearned(CompManaCore from, string key)
        {
            Begin();
            from.Begin();
            foreach (KeyValuePair<SpellDef, int> kv in from.spells)
                if (kv.Key.affinity == key && kv.Value > LevelOf(kv.Key)) spells[kv.Key] = kv.Value;
            foreach (string k in from.passives)
                if (k.StartsWith(key + "/")) passives.Add(k);
            castable = null;
            bonuses = null; MagicStatDefOf.Changed();
        }

        /// <summary>Forgets every spell and every passive. The points spent on them are not given back.</summary>
        public void DevForgetAll()
        {
            Begin();
            spells.Clear();
            passives.Clear();
            castable = null;
            bonuses = null; MagicStatDefOf.Changed();
        }

        // -- What the learned passives give ------------------------------------------

        /// <summary>The passives' effects, summed: the mage's own (mana, recovery), and the rest by tree, for its spells.</summary>
        private sealed class Bonuses
        {
            public readonly float[] mage = new float[StatCount];
            public readonly Dictionary<string, List<PassiveEffect>> byAffinity = new Dictionary<string, List<PassiveEffect>>();
            public readonly Dictionary<SpellDef, float[]> perSpell = new Dictionary<SpellDef, float[]>();
        }

        private static readonly int StatCount = System.Enum.GetValues(typeof(PassiveStat)).Length;

        private Bonuses Sum()
        {
            if (bonuses != null) return bonuses;
            var b = new Bonuses();
            foreach (string key in passives)
            {
                int slash = key.IndexOf('/');
                if (slash <= 0) continue;
                string aff = key.Substring(0, slash);
                MagicTree.Node n = MagicTree.For(aff)?.NodeById(key.Substring(slash + 1));
                if (n?.effects == null) continue;
                foreach (PassiveEffect e in n.effects)
                {
                    if (e.MageWide) { b.mage[(int)e.stat] += e.value; continue; }
                    if (!b.byAffinity.TryGetValue(aff, out List<PassiveEffect> list)) b.byAffinity[aff] = list = new List<PassiveEffect>();
                    list.Add(e);
                }
            }
            return bonuses = b;
        }

        /// <summary>
        /// What the learned passives of the spell's own tree, and the upgrades of the levels it was raised to
        /// (<see cref="SpellLevels"/>), add to that stat of it: percent, or a count. A tree's passives are for its own
        /// spells (a path's for that path's); MY rule, not decided by the user.
        /// </summary>
        public float SpellBonus(SpellDef spell, PassiveStat stat)
        {
            if (spell == null) return 0f;
            int level = LevelOf(spell);
            if (passives.Count == 0 && level < 2) return 0f;
            Bonuses b = Sum();
            if (!b.perSpell.TryGetValue(spell, out float[] v))
            {
                v = new float[StatCount];
                if (b.byAffinity.TryGetValue(spell.affinity ?? "", out List<PassiveEffect> list))
                    foreach (PassiveEffect e in list)
                        if (e.Covers(spell)) v[(int)e.stat] += e.value;
                PassiveEffect[] plan = level >= 2 ? SpellLevels.Of(spell) : null;
                if (plan != null)
                    for (int l = 2; l <= level && l - 2 < plan.Length; l++)
                        if (plan[l - 2] != null && !plan[l - 2].MageWide) v[(int)plan[l - 2].stat] += plan[l - 2].value;
                b.perSpell[spell] = v;
            }
            return v[(int)stat];
        }

        /// <summary>A percent stat of the spell as a factor: 1 + its bonus, never below 5%.</summary>
        public float SpellFactor(SpellDef spell, PassiveStat stat) => Mathf.Max(0.05f, 1f + SpellBonus(spell, stat) / 100f);

        /// <summary>What the learned passives of every tree add to the mage's own pool (MaxMana, Regen), percent.</summary>
        public float MageBonus(PassiveStat stat) => passives.Count == 0 ? 0f : Sum().mage[(int)stat];

        private List<SpellDef> Castable
        {
            get
            {
                if (castable != null) return castable;
                castable = new List<SpellDef>();
                foreach (KeyValuePair<SpellDef, int> kv in spells)
                    if (kv.Key?.cast != null && kv.Value > 0) castable.Add(kv.Key);
                castable.Sort((a, b) => a.tier != b.tier ? a.tier.CompareTo(b.tier) : string.CompareOrdinal(a.defName, b.defName));
                return castable;
            }
        }

        /// <summary>True when this comp puts the mana bar and the learned spells' buttons on the pawn.</summary>
        public bool ShowsSpells
        {
            get
            {
                Pawn p = Pawn;
                return spells.Count > 0 && p != null && p.IsColonistPlayerControlled && IsMage && Castable.Count > 0;
            }
        }

        // A learned spell is cast from its own button: no dev mode, no Magic tab.
        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            Pawn pawn = Pawn;
            if (ShowsSpells)
            {
                CompManaCast mana = pawn.TryGetComp<CompManaCast>();
                if (mana != null) yield return new Hud.Gizmo_ManaBar { comp = mana };
                List<SpellDef> list = Castable;
                for (int i = 0; i < list.Count; i++)
                    if (mana == null || !mana.hidden.Contains(list[i]))     // hidden in the Magic Tree by the player
                        yield return Command_Spell.For(pawn, list[i], LevelOf(list[i]));
            }
            // the spells of what they hold or wear, mage or not (Artefacts)
            if (pawn != null)
                foreach (Artefacts.CompArtefact a in Artefacts.Artefact.All(pawn))
                    foreach (Gizmo g in a.SpellGizmos(pawn)) yield return g;
        }

        /// <summary>
        /// An affinity variant whose rules have a "stillness" (Penumbra): a mage of it who has not cast for that many
        /// seconds is unseen, until their next cast (Notify_SpellCast).
        /// </summary>
        private void Stillness()
        {
            Pawn p = Pawn;
            if (p == null || !p.Spawned || p.health == null || affinity == null) return;
            float still = AffinityVariantDef.Named(affinity)?.Stillness ?? 0f;
            HediffDef unseen = AffinityVariantDef.StillnessHediff;
            if (still <= 0f || unseen == null) return;
            Hediff h = p.health.hediffSet.GetFirstHediffOfDef(unseen);
            bool hidden = !p.Dead && !p.Downed && Find.TickManager.TicksGame - lastCast >= still * 60f;
            if (hidden && h == null) p.health.AddHediff(unseen);
            else if (!hidden && h != null) p.health.RemoveHediff(h);
        }

        // -- A stranger's staff -----------------------------------------------------

        /// <summary>The Magic Council keeps count of its own dead and the Empire's nobles (GameComponent_Notoriety).</summary>
        public override void Notify_Killed(Map prevMap, DamageInfo? dinfo = null)
        {
            GameComponent_Notoriety.Killed(Pawn, dinfo);
            if (Pawn?.kindDef?.defName == "MO_Council_Elder") GameComponent_MagicCouncil.CheckElders(Pawn);
        }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            if (!(parent is Pawn p)) return;
            // after a load GameComponent_MagicTraits writes them once the game is up: nothing here may ask the storyteller mid-load
            if (!respawningAfterLoad) SyncTraits();
            if (armed || respawningAfterLoad) return;
            armed = true;
            Crafting.StaffArming.Arm(p, this);
            Crafting.MageDressing.Dress(p, this);
            Crafting.PotionDrinking.Stock(p, this);
            Grimoires.Grimoire.Stock(p, this);
            Artefacts.ArtefactSources.Arm(p);    // now and then an artefact, mage or not
        }

        // -- Refinement ------------------------------------------------------------

        public override void CompTickInterval(int delta)
        {
            Stillness();
            if (!Meditating) return;
            Roll();
            if (!mage) return;      // sitting refines a core only a mage has
            Begin();
            // The pool runs the base regeneration on its own (read from the time passed): this adds the rest.
            if (parent.TryGetComp<CompManaCast>() is CompManaCast pool && pool.Mana < pool.MaxMana)
                pool.SetMana(pool.Mana + RegenPerSecond * (MeditationRegenFactor - 1f) * delta / 60f);
            // What this sitting is worth: full for the first FullHoursADay of the day, a quarter past them.
            float hours = delta / 2500f;
            int day = Find.TickManager.TicksGame / GenDate.TicksPerDay;
            if (day != medDay) { medDay = day; medToday = 0f; }
            float full = Mathf.Clamp(FullHoursADay - medToday, 0f, hours);
            float worth = full + (hours - full) * PastFullShare;
            medToday += hours;
            // A spell point now and then, for as long as they sit.
            if (MeditationPointMtbHours > 0f && Rand.MTBEventOccurs(MeditationPointMtbHours, 2500f, delta * worth / hours)) GainPoints(1, "MO_Points_Meditation");
            refined += worth * RefineRate * ManaOdysseySettings.Current.refineSpeed;
            Reached();
        }

        // A new stage reached (by sitting, or by a spell): its points and the word that it was.
        private void Reached()
        {
            int stage = CoreStage.At(refined - lent, out _);
            if (stageSeen < 0) stageSeen = stage;
            if (stage <= stageSeen) return;
            stageSeen = stage;
            int gained = PayStages(stage);
            Pawn p = Pawn;
            if (p != null && p.Faction == Faction.OfPlayer)
            {
                bool breakthrough = CoreStage.Phase(stage) == 0;
                string text = (breakthrough ? "MO_Core_Breakthrough" : "MO_Core_Refined")
                    .Translate(p.LabelShortCap.Named("PAWN"), CoreStage.Label(stage).Named("STAGE"));
                if (gained > 0) text += " " + "MO_Points_Stage".Translate(gained.Named("N"));
                Messages.Message(text, p, breakthrough || gained > 0 ? MessageTypeDefOf.PositiveEvent : MessageTypeDefOf.SilentInput);
            }
        }

        /// <summary>
        /// Pushes the core on by whole stages, for good (a spell that borrows from the mage's own future), as far
        /// through the new stage as it was through the old one. Its points and its message are a stage's like any other.
        /// </summary>
        public void PushStages(int n)
        {
            if (n <= 0) return;
            Roll();
            Begin();
            int stage = CoreStage.At(refined, out float through);
            int to = Mathf.Clamp(stage + n, 0, CoreStage.Count - 1);
            if (to == stage) return;
            refined = CoreStage.HoursTo(to) + CoreStage.HoursFor(to) * Mathf.Clamp(through, 0.001f, 0.999f);
            MagicStatDefOf.Changed();
            Reached();
        }

        /// <summary>Lends the core whole stages for a while (Future Self): no points, no message. The hours lent, to give back.</summary>
        public float LendStages(int n)
        {
            Roll();
            Begin();
            int stage = CoreStage.At(refined, out float through);
            int to = Mathf.Clamp(stage + n, 0, CoreStage.Count - 1);
            float before = refined;
            refined = Mathf.Max(refined, CoreStage.HoursTo(to) + CoreStage.HoursFor(to) * Mathf.Clamp(through, 0.001f, 0.999f));
            lent += refined - before;
            MagicStatDefOf.Changed();
            return refined - before;
        }

        public void TakeBackStages(float hours)
        {
            refined = Mathf.Max(0f, refined - hours);
            lent = Mathf.Max(0f, lent - hours);
            MagicStatDefOf.Changed();
        }

        /// <summary>DEV: set the refinement to a stage, `through` it.</summary>
        public void DevSetStage(int stage, float through = 0.05f)
        {
            Roll();
            stage = Mathf.Clamp(stage, 0, CoreStage.Count - 1);
            refined = CoreStage.HoursTo(stage) + CoreStage.HoursFor(stage) * Mathf.Clamp(through, 0.001f, 0.999f);
            stageSeen = stage;
            MagicStatDefOf.Changed();
            // A stage reached this way gives its points too (once: going down and up again gives nothing).
            Begin();
            PayStages(stage);
        }

        public void DevReroll()
        {
            rolled = false;
            attuneKind = -1;
            traits.Clear();
            Roll(Rand.Int);
            SyncTraits();
        }

        // -- The game's own traits: what the core is, shown on the pawn ---------------------
        // 2026-11-10, the user: "in game traits now for the pawns, like vanilla traits, one trait per affinity, and the mana
        // related traits as well". A mage carries one ORIGIN trait (MO_Mage for raw mana, MO_Mage_<affinity>; they share an
        // exclusion tag) and the twin of each magic trait (a TraitDef of the same defName as its MagicTraitDef, which keeps
        // the numbers). The core decides and writes them (Defs/Traits/Traits_Magic.xml has them all at commonality 0, so the
        // mod's share of mages holds); when they were changed from outside since it last wrote them (a dev tool, a character
        // editor), it takes them as they are. Written on a pawn's spawn, for starting colonists as they are generated
        // (ScenPart_MagicTraits), after a load (GameComponent_MagicTraits) and whenever the core changes what it is.
        private string traitMemo;
        private const string Origin = "MO_Mage";

        private static bool IsOrigin(TraitDef d) => d.defName == Origin || d.defName.StartsWith(Origin + "_");
        private static bool IsOurs(TraitDef d) => IsOrigin(d) || SlotOf(d) >= 0 || DefDatabase<MagicTraitDef>.GetNamedSilentFail(d.defName) != null;

        // The trait of each AttuneKind (none for Single).
        private static readonly string[] SlotTraits = { "MO_Unattuned", null, "MO_DualAttuned", "MO_TriAttuned", "MO_QuadraAttuned" };
        private static int SlotOf(TraitDef d) => Array.IndexOf(SlotTraits, d.defName);

        private static string Signature(TraitSet set)
        {
            var names = new List<string>();
            foreach (Trait t in set.allTraits) if (IsOurs(t.def)) names.Add(t.def.defName);
            names.Sort(string.CompareOrdinal);
            return string.Join(",", names);
        }

        public void SyncTraits()
        {
            TraitSet set = Pawn?.story?.traits;
            if (set == null) return;
            Roll();
            string now = Signature(set);
            if (traitMemo != null ? now != traitMemo : now.Length > 0)
            {
                // someone else changed them, or gave them before the core ever wrote any: the core follows
                Trait origin = set.allTraits.FirstOrDefault(t => IsOrigin(t.def));
                mage = origin != null;
                if (origin != null) affinity = origin.def.defName == Origin ? null : origin.def.defName.Substring(Origin.Length + 1);
                traits = set.allTraits.Select(t => DefDatabase<MagicTraitDef>.GetNamedSilentFail(t.def.defName)).Where(m => m != null).ToList();
                Trait slot = set.allTraits.FirstOrDefault(t => SlotOf(t.def) >= 0);
                attuneKind = slot != null ? SlotOf(slot.def) : (int)AttuneKind.Single;
                castable = null;
                bonuses = null; MagicStatDefOf.Changed();
                battle = null;
            }
            var want = new HashSet<TraitDef>();
            if (mage)
            {
                TraitDef o = DefDatabase<TraitDef>.GetNamedSilentFail(affinity == null ? Origin : Origin + "_" + affinity);
                if (o != null) want.Add(o);
                string slot = Unattuned || Kind >= AttuneKind.Dual ? SlotTraits[(int)Kind] : null;
                TraitDef sd = slot != null ? DefDatabase<TraitDef>.GetNamedSilentFail(slot) : null;
                if (sd != null) want.Add(sd);
                foreach (MagicTraitDef m in traits)
                {
                    TraitDef d = DefDatabase<TraitDef>.GetNamedSilentFail(m.defName);
                    if (d != null) want.Add(d);
                }
            }
            foreach (Trait t in set.allTraits.ToList())
                if (IsOurs(t.def) && !want.Contains(t.def)) set.RemoveTrait(t);
            foreach (TraitDef d in want)
                if (!set.HasTrait(d)) set.GainTrait(new Trait(d));
            traitMemo = Signature(set);
        }

        // -- The roll -----------------------------------------------------------------

        private void Roll(int? seed = null)
        {
            if (rolled) return;
            rolled = true;
            Rand.PushState(seed ?? Gen.HashCombineInt(parent.thingIDNumber, 0x4d414e41));
            try
            {
                // Most people are ordinary; a few are dull, fewer are prodigies.
                sensitivity = Mathf.Clamp(Rand.Gaussian(1f, 0.22f), 0.45f, 2.2f);
                if (Rand.Chance(0.04f)) sensitivity = Rand.Range(1.6f, 2.1f);

                ManaOdysseySettings settings = ManaOdysseyMod.Settings;
                mage = Rand.Chance(settings?.mageShare ?? 0.33f);
                affinity = null;
                if (mage && Rand.Chance(settings?.affinityShare ?? 0.5f)) affinity = RollAffinity();
                // A race of mages (RaceMagic: another mod's creatures) is born to its own affinity.
                if (RaceMagic.Of(parent.def) is RaceMagic race && race.mage) { mage = true; affinity = race.affinity; }
                // Magic genes (Gene_Magic): a carrier is a mage, born to their affinity gene's family.
                MagicGenes.Read(Pawn, out bool geneMage, out string geneKey);
                if (geneMage) { mage = true; if (geneKey != null) affinity = MagicGenes.Family(geneKey); }
                // How far their core has come before anyone looked: most a little way, a rare few far (each stage 0.72 times
                // as likely as the one under it: a third past the first band, one in seven past the second, one in fifty past
                // the fourth). MINE, placeholders. A colonist goes on by meditating; the stages reached are paid in points.
                refined = 0f;
                int stage = 0;
                float climb = ManaOdysseySettings.Current.coreClimbOdds;
                if (mage) while (stage < CoreStage.Count - 1 && Rand.Chance(climb)) stage++;
                // Colonists too since the balance pass (2026-11-15): a starting colonist could begin a third of the way up.
                stage = Mathf.Min(stage, StageCapFor(Pawn));
                if (Pawn is Pawn p && p.Faction != Faction.OfPlayer)
                {
                    // Other mods' say on a stranger (bridges: Isekai ranks, dungeons, the guild); a Council rank keeps its build.
                    if (StrangerRules != null && Build == null)
                    {
                        try { StrangerRules(p, ref mage, ref affinity, ref stage); }
                        catch (Exception e) { Log.ErrorOnce($"{ManaOdysseyMod.LogPrefix} a StrangerRules rule threw: {e}", 0x4d4f5352); }
                    }
                    stage = Mathf.Clamp(stage, 0, CoreStage.Count - 1);
                }
                if (mage) refined = CoreStage.HoursTo(stage) + CoreStage.HoursFor(stage) * Rand.Range(0f, 0.9f);

                traits.Clear();
                int count = Rand.Chance(0.35f) ? 0 : Rand.Chance(0.7f) ? 1 : 2;
                List<MagicTraitDef> pool = DefDatabase<MagicTraitDef>.AllDefsListForReading;
                for (int i = 0; i < count; i++)
                {
                    if (!pool.Where(t => !traits.Any(h => h.ConflictsWith(t))).TryRandomElementByWeight(t => t.commonality, out MagicTraitDef chosen)) break;
                    traits.Add(chosen);
                }

                if (Build is CouncilBuild build)
                {
                    mage = true;
                    sensitivity = build.sensitivity.RandomInRange;
                    affinity = build.RollAffinity();
                    int councilStage = build.stage.RandomInRange;
                    refined = CoreStage.HoursTo(councilStage) + CoreStage.HoursFor(councilStage) * Rand.Range(0.1f, 0.9f);
                    traits.Clear();
                }
            }
            finally
            {
                Rand.PopState();
            }
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            // Nothing written for a core nobody looked at: it rolls the same when it is.
            if (Scribe.mode == LoadSaveMode.Saving && !rolled) return;
            Scribe_Values.Look(ref rolled, "moCoreRolled");
            Scribe_Values.Look(ref refined, "moCoreRefined");
            Scribe_Values.Look(ref sensitivity, "moCoreSensitivity", 1f);
            Scribe_Values.Look(ref affinity, "moCoreAffinity");
            Scribe_Values.Look(ref mage, "moMage", true);
            Scribe_Values.Look(ref traitMemo, "moTraitMemo");
            Scribe_Values.Look(ref trained, "moTrained");
            Scribe_Values.Look(ref armed, "moArmed");
            Scribe_Values.Look(ref stageSeen, "moCoreStageSeen", -1);
            Scribe_Collections.Look(ref traits, "moCoreTraits", LookMode.Def);
            Scribe_Collections.Look(ref spells, "moSpells", LookMode.Def, LookMode.Value);
            Scribe_Collections.Look(ref passives, "moPassives", LookMode.Value);
            Scribe_Values.Look(ref spellPoints, "moSpellPoints");
            Scribe_Values.Look(ref stagePaid, "moStagePaid", -1);
            Scribe_Values.Look(ref spellsCast, "moSpellsCast");
            Scribe_Values.Look(ref lastCast, "moLastCast", -999999);
            Scribe_Values.Look(ref castPoints, "moCastPoints");
            Scribe_Collections.Look(ref attuned, "moAttuned", LookMode.Value);
            Scribe_Values.Look(ref extraSlots, "moExtraSlots");
            Scribe_Values.Look(ref attuneKind, "moAttuneKind", -1);
            Scribe_Values.Look(ref lastTree, "moLastTree");
            Scribe_Collections.Look(ref taken, "moTaken", LookMode.Value);
            Scribe_Values.Look(ref lent, "moLent");
            Scribe_Values.Look(ref medDay, "moMedDay", -1);
            Scribe_Values.Look(ref medToday, "moMedToday");
            Scribe_Values.Look(ref coreCurve, "moCoreCurve", 0);
            if (Scribe.mode == LoadSaveMode.LoadingVars && coreCurve == 0)
            {
                // Saved before the balance pass: the same stage and as far through it on the slower curve.
                refined *= CoreStage.FirstStageHours / CoreStage.OldFirstStageHours;
                lent *= CoreStage.FirstStageHours / CoreStage.OldFirstStageHours;
                coreCurve = 1;
            }
            Scribe_Collections.Look(ref stolen, "moStolen", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (attuned == null) attuned = new List<string>();
                if (taken == null) taken = new List<string>();
                if (stolen == null) stolen = new List<string>();
                // An affinity that no longer exists (a divergent one taken out of the mod) is let go.
                attuned.RemoveAll(k => !Affinities.Get(k).HasValue);
                if (traits == null) traits = new List<MagicTraitDef>();
                traits.RemoveAll(t => t == null);
                if (spells == null) spells = new Dictionary<SpellDef, int>();
                if (passives == null) passives = new HashSet<string>();
                castable = null;
                bonuses = null; MagicStatDefOf.Changed();
            }
        }
    }
}
