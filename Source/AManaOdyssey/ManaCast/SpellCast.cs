using System.Collections.Generic;
using ManaOdyssey.Vfx;
using ManaOdyssey.Vfx.Core;
using RimWorld;
using UnityEngine;
using Verse;

namespace ManaOdyssey
{
    /// <summary>
    /// What a caster has to hold in hand to cast a spell. A spell that is
    /// the stroke of a blade needs a blade to make it with.
    /// </summary>
    public enum SpellWeapon
    {
        /// <summary>Anything, or nothing.</summary>
        Any,
        /// <summary>A melee weapon, whatever kind.</summary>
        Melee,
        /// <summary>A melee weapon with an edge: one of its attacks cuts. A sword, a knife, an axe.</summary>
        Slashing,
        /// <summary>A melee weapon with a point: one of its attacks stabs. A spear, a sword, a knife.</summary>
        Piercing,
    }

    /// <summary>
    /// How the player aims a spell after clicking its button.
    /// </summary>
    public enum SpellAim
    {
        /// <summary>No aiming: it happens on the caster.</summary>
        Self,
        /// <summary>
        /// A spot on the ground. The spell goes to the SPOT, not to whoever
        /// stood there: with a cast time and a flight time, the player has to
        /// lead a moving target.
        /// </summary>
        Point,
        /// <summary>Someone or something. The spell is let go at wherever they are when the cast ends.</summary>
        Thing,
        /// <summary>A direction from the caster: a cone, a beam. The click only says which way.</summary>
        Direction,
        /// <summary>A line drawn on the ground with two clicks: where it starts, where it ends.</summary>
        Line,
    }

    /// <summary>Whom a spell cast on someone may be cast on (the cast's &lt;who&gt;).</summary>
    public enum SpellWho
    {
        /// <summary>Anyone at all.</summary>
        Anyone,
        /// <summary>The caster, their side, anyone not hostile who belongs to a faction, and the colony's prisoners: a heal, a buff.</summary>
        Allies,
        /// <summary>Whoever is hostile to the caster, and wild animals: a bolt, a curse.</summary>
        Enemies,
    }

    /// <summary>What a spell aimed at a Thing may be cast on (the cast's &lt;targets&gt;).</summary>
    public enum SpellTargetKind
    {
        Pawn,
        Building,
        Item,
        Corpse,
        Plant,
    }

    /// <summary>
    /// MANA CAST: how a spell is cast and what it does to the world. This is
    /// the &lt;cast&gt; block of a <see cref="SpellDef"/>; the rest of the Def
    /// (its steps) is how the spell looks. The Forge studio skips this block.
    ///
    /// A spell without a &lt;cast&gt; block can still be played from the dev
    /// Magic tab, for its looks only.
    /// </summary>
    public class SpellCast
    {
        public SpellAim aim = SpellAim.Point;

        /// <summary>
        /// Seconds the caster stands in the circle before the spell is let go.
        /// Unset, it is the tier's (<see cref="ManaCastUtility.CastTime"/>).
        /// The circle only lets go at the end of one of its turns, so the real
        /// time is this rounded up to the next one.
        /// </summary>
        public float castTime = -1f;
        /// <summary>Seconds before the same spell can be cast again.</summary>
        public float cooldown;

        /// <summary>
        /// MANA the spell costs, paid when it is let go (a cast that is
        /// interrupted costs nothing). Unset, it is what its tier costs, and a
        /// quarter more for raw mana (<see cref="ManaCastUtility.ManaCost(SpellDef)"/>);
        /// a number written here is taken as it is.
        /// </summary>
        public float mana = -1f;
        /// <summary>
        /// What its tier's cost and cast time are multiplied by when it names neither (a divergent's rule: its spells follow
        /// the player's by-tier tables like their parent's, where a number written at load would have fixed them).
        /// </summary>
        public float manaFactor = 1f, castTimeFactor = 1f;
        /// <summary>
        /// For a HELD spell: mana a second it costs to keep going, on top of
        /// its cost. Unset: three tenths of its cost a second. The hold ends
        /// when the caster cannot pay.
        /// </summary>
        public float manaHeld = -1f;
        /// <summary>
        /// Its cost and its cooldown are never waived: not by Mana Unbound,
        /// which is the one spell that carries this.
        /// </summary>
        public bool noWaiver;

        /// <summary>
        /// SOULS it costs (Death): the mage must hold that many to cast it, and they are spent as it is let go
        /// (DeathMagic.Cast).
        /// </summary>
        public int souls;

        /// <summary>
        /// For a HELD spell: the longest it can be held, in seconds. The caster
        /// stands and keeps it going until that time is up, until the player
        /// stops it (its Stop button, or any other order), or until the caster
        /// cannot go on. 0 for a spell that is simply let go.
        /// </summary>
        public float channel;
        /// <summary>A held spell whose aim can be moved while it is held (click its button again).</summary>
        public bool steer;
        /// <summary>How fast a steered spell follows its aim, in cells per second.</summary>
        public float steerSpeed = 3f;

        /// <summary>The caster has to see the spot.</summary>
        public bool lineOfSight = true;
        /// <summary>
        /// For a spell aimed at a SPOT (aim Point) that acts on ONE person:
        /// how far from the spot it finds them, in cells (it grows with level
        /// and potency like every size, and is drawn while aiming). When the
        /// spell is LET GO, whoever is nearest the spot within that reach is
        /// the one it lands on. Nobody there: it misses. This is instead of
        /// aiming at a person, which follows them wherever they go (the user,
        /// after the first run in game: "it shouldn't target a specific pawn
        /// ... if you miss you miss its part of the gameplay"). Only what is
        /// meant to be guided aims at someone (Mana Missiles).
        /// </summary>
        public float detect;
        /// <summary>The caster can be the one found: for what one may want on oneself (an armour, not a binding).</summary>
        public bool detectSelf;
        /// <summary>The spot has to be under open sky (something falls on it).</summary>
        public bool openSky;
        /// <summary>The range does not grow with level and potency: a spell cast by touch.</summary>
        public bool fixedRange;
        /// <summary>
        /// A spell struck BY HAND (aim Thing): the caster first goes to whoever
        /// it is for, and casts when they touch. It has no range to pick
        /// within, only a way there; what it strikes has to be in reach still
        /// when the blow lands.
        /// </summary>
        public bool melee;
        /// <summary>
        /// What the caster has to hold to cast it. Without it the spell's
        /// button is greyed out and says what is missing; a caster who loses
        /// it on the way to their target does not cast.
        /// </summary>
        public SpellWeapon weapon;
        /// <summary>
        /// A QUICK spell: its circle does not wait for the end of a turn to let
        /// go. It lets go the moment it is built and the cast time is up, so a
        /// blow struck by hand takes its cast time and no more (for a caster
        /// whose circle was already up while they aimed or ran in).
        /// </summary>
        public bool quick;
        /// <summary>
        /// The caster ends up ON the spot aimed at (a dash, a leap): it has to
        /// be somewhere they can stand.
        /// </summary>
        public bool landing;
        /// <summary>
        /// Direction: how far the cone or beam reaches, in cells. Line: the
        /// longest line that can be drawn. Both grow with potency and level.
        /// </summary>
        public float length;

        /// <summary>How the flying steps of the spell fly. A step not listed flies as its &lt;flight&gt; says, in an arc.</summary>
        public List<SpellFlight> flights;
        /// <summary>What the spell does, and when.</summary>
        public List<SpellEffect> effects;

        /// <summary>
        /// Aim Thing: what may be chosen. Unset, a person. Any of Pawn, Building, Item, Corpse, Plant, as a list: a wall
        /// to mend, a door to breach, food to keep, a body to bring back, a tree to ripen.
        /// </summary>
        public List<SpellTargetKind> targets;
        /// <summary>
        /// Aim Thing: who it is MEANT for, Anyone (the default), Allies (a heal, a buff), Enemies (a curse). A hint for the AI
        /// and the level-5 mastery only: the player may cast any spell on anyone (the user, 2026-11-16).
        /// </summary>
        public SpellWho who = SpellWho.Anyone;
        /// <summary>Aim Thing: only a mechanoid, or a mechanoid's wreck (Metal's Mechanist path).</summary>
        public bool mechs;

        public bool Held => channel > 0f;

        public bool Allows(SpellTargetKind kind) => targets.NullOrEmpty() ? kind == SpellTargetKind.Pawn : targets.Contains(kind);

        /// <summary>Can a spell aimed at a Thing be cast on this one.</summary>
        public bool Accepts(Thing t)
        {
            if (t == null) return false;
            if (t is Pawn) return Allows(SpellTargetKind.Pawn);
            if (t is Corpse) return Allows(SpellTargetKind.Corpse);
            if (t is Plant) return Allows(SpellTargetKind.Plant);
            if (t.def.category == ThingCategory.Building) return Allows(SpellTargetKind.Building);
            if (t.def.category == ThingCategory.Item) return Allows(SpellTargetKind.Item);
            return false;
        }

        public SpellFlight FlightFor(string stepId)
        {
            if (stepId == null || flights == null) return null;
            for (int i = 0; i < flights.Count; i++)
                if (flights[i].step == stepId) return flights[i];
            return null;
        }

        public IEnumerable<string> ConfigErrors(SpellDef spell)
        {
            if (aim == SpellAim.Self && spell.target != SpellTarget.Self) yield return "<cast> aims at Self but the spell's <target> is not Self";
            if ((aim == SpellAim.Direction || aim == SpellAim.Line) && length <= 0f) yield return $"a {aim} spell needs a <length> in its <cast>";
            if (steer && !Held) yield return "<steer> only means something on a held spell (<channel>)";
            if (detect > 0f && aim != SpellAim.Point) yield return "<detect> only means something on a spell aimed at a Point";
            if (!targets.NullOrEmpty() && aim != SpellAim.Thing) yield return "<targets> only means something on a spell aimed at a Thing";
            if (who != SpellWho.Anyone && aim != SpellAim.Thing) yield return "<who> only means something on a spell aimed at a Thing";
            if (mechs && aim != SpellAim.Thing) yield return "<mechs> only means something on a spell aimed at a Thing";
            // Cast ON someone: a circle laid at them goes where they go, or they walk out of it while it is cast.
            if (aim == SpellAim.Thing && spell.steps != null)
            {
                foreach (SpellStep s in spell.steps)
                    if (s != null && s.after == null && s.id == ManaCastUtility.CastMark && s.at == SpellAnchor.Target && !s.follow)
                        yield return "the spell is cast on a person (<aim> Thing) and its cast circle is <at> the Target: that step needs <follow>, or the circle stays behind when they walk";
            }
            if (flights != null)
            {
                foreach (SpellFlight f in flights)
                    if (spell.StepIndex(f.step) < 0) yield return $"<flights> names a step \"{f.step}\" the spell does not have";
            }
            if (effects != null)
            {
                foreach (SpellEffect e in effects)
                {
                    if (e == null) continue;
                    string onStep = e.on != null && e.on.EndsWith(ManaCastUtility.EndMark) ? e.on.Substring(0, e.on.Length - ManaCastUtility.EndMark.Length) : e.on;
                    if (onStep != null && onStep != ManaCastUtility.CastMark && spell.StepIndex(onStep) < 0)
                        yield return $"{e.GetType().Name} happens <on> \"{e.on}\", which no step is called";
                    foreach (string id in e.OwnedSteps)
                        if (spell.StepIndex(id) < 0) yield return $"{e.GetType().Name} plays the step \"{id}\", which the spell does not have";
                    if (e.Held && !Held) yield return $"{e.GetType().Name} works while the spell is held, but the spell has no <channel>";
                    foreach (string err in e.ConfigErrors(spell)) yield return err;
                }
            }
        }
    }

    /// <summary>How one flying step of a spell flies.</summary>
    public class SpellFlight
    {
        /// <summary>The &lt;id&gt; of the step.</summary>
        public string step;
        /// <summary>Cells per second. The flight then takes as long as the distance says, not the step's fixed &lt;flight&gt;.</summary>
        public float speed = 14f;
        /// <summary>
        /// Lobbed: it goes over everything and lands on the spot. Without it the
        /// flight is straight and stops at the first wall or enemy in its way.
        /// </summary>
        public bool arc;
        /// <summary>
        /// A straight flight that CUTS THROUGH: how many enemies it passes,
        /// striking each as it does, before the one that stops it. Each one
        /// struck is a moment of the step, with everything that hangs on it.
        /// </summary>
        public int pierce;
        /// <summary>How far to each side of its line a straight flight catches enemies, in cells. 0: only those on the line.</summary>
        public float width;
        /// <summary>
        /// GUIDED: it goes over everything, follows the one it was thrown at
        /// if they move, and strikes them when it arrives, wherever they are
        /// by then. Nothing in its way stops it and it cannot miss; what it
        /// was thrown at has only to be still on the map.
        /// </summary>
        public bool homing;
    }

    /// <summary>
    /// Who casts what, and how strongly. Everything that sizes a spell reads
    /// it from here, so the ring drawn while aiming, the picture and the
    /// damage all agree.
    ///
    /// Potency is mana sensitivity times affinity aptitude (1 for an ordinary
    /// mage). A spell level is 20% growth. As agreed for Fire: size grows by
    /// the square root of potency, power by potency, and a level grows both.
    /// </summary>
    public class SpellContext
    {
        public Pawn caster;
        public SpellDef spell;
        public int level = 1;
        public float potency = 1f;
        /// <summary>The caster's magic damage (and what strengthens it): every spell's damage is multiplied by it.</summary>
        public float damage = 1f;
        /// <summary>The caster's cast range.</summary>
        public float rangeFactor = 1f;
        public Map map;

        public SpellCast Cast => spell.cast;
        public float LevelScale => VfxLevels.Scale(level);
        /// <summary>A radius, a length, a width. The caster's Area passives make all of them larger, the picture too.</summary>
        public float Size(float v) => v * PotencySize(potency) * LevelScale * AreaFactor;
        /// <summary>
        /// How much larger potency makes a spell: its FOURTH root (2 is x1.19, 5 is x1.5). It was the square root until
        /// 2026-11-07, when generals and elders (potency about 3 and 5) cast spells larger than any fight (the user: "make
        /// the scale curve a smaller with the stats"). Durations and strength keep theirs. Twin: the studio's Potency slider.
        /// </summary>
        public static float PotencySize(float potency) => Mathf.Pow(Mathf.Max(potency, 0.01f), 0.25f);

        private float areaFactor = -1f;
        /// <summary>The Area passives as a factor, read once a cast (sizes are asked for every cell of a zone).</summary>
        public float AreaFactor => areaFactor >= 0f ? areaFactor : (areaFactor = PassiveFactor(PassiveStat.Area));
        /// <summary>Damage, heat, healing.</summary>
        public float Power(float v) => v * potency * LevelScale;

        /// <summary>Damage: grows with the level and the caster's magic damage (potency sizes a spell, it does not make it hit harder).</summary>
        public float Damage(float v) => v * damage * LevelScale * PassiveFactor(PassiveStat.Damage);
        /// <summary>A duration: the caster's Duration passives lengthen it.</summary>
        public float Time(float v) => v * Mathf.Sqrt(Mathf.Max(potency, 0.01f)) * PassiveFactor(PassiveStat.Duration) * ManaOdysseySettings.Current.spellDuration;
        /// <summary>How long something summoned lasts: a duration, times the caster's summon power.</summary>
        public float SummonTime(float v) => Time(v) * Core.MagicStatDefOf.Of(caster, Core.MagicStatDefOf.MO_SummonPower);

        private Core.CompManaCore core;
        private bool coreLooked;

        /// <summary>
        /// What the caster's learned passives add to this spell's stat: percent, or a count for Kept. None without a
        /// caster. (A spell a spirit throws is its summoner's: theirs count.)
        /// </summary>
        public float Passive(PassiveStat stat)
        {
            if (!coreLooked)
            {
                coreLooked = true;
                core = caster?.TryGetComp<Core.CompManaCore>();
            }
            float bonus = core != null ? core.SpellBonus(spell, stat) : 0f;
            // the player's settings: more of each summon kept at once (every keep limit adds its Kept passives)
            return stat == PassiveStat.Kept ? bonus + ManaOdysseySettings.Current.summonLimitBonus : bonus;
        }

        /// <summary>A percent passive as a factor: 1 + its bonus, never below 5%.</summary>
        public float PassiveFactor(PassiveStat stat) => Mathf.Max(0.05f, 1f + Passive(stat) / 100f);
        /// <summary>What to hand VfxPlayer as its scale (Area included, so the picture covers what the spell does). The level is the player's own business.</summary>
        public float VisualScale => PotencySize(potency) * AreaFactor;
        /// <summary>
        /// How far the spell can be cast by this caster. It grows exactly as
        /// the spell's sizes do: an area that grew while the range stood still
        /// ended up reaching back over its own caster. So a spot at full range
        /// is as far outside the spell's area, in proportion, as its Def says,
        /// at any level and potency. A touch spell keeps its range (fixedRange).
        /// </summary>
        public float Range => Mathf.Max(Cast != null && Cast.fixedRange ? spell.range : Size(spell.range) * PassiveFactor(PassiveStat.Range) * rangeFactor,
            ManaDomain.Range(caster, spell));     // inside the mage's domain: anywhere in it
    }

    /// <summary>What the player is pointing at while aiming: enough for an effect to draw what it would cover.</summary>
    public struct SpellAimInfo
    {
        /// <summary>Where the caster stands.</summary>
        public IntVec3 from;
        /// <summary>The spot aimed at. For a Direction spell, where its reach ends; for a Line, where the line starts.</summary>
        public IntVec3 cell;
        /// <summary>Where a Line ends.</summary>
        public IntVec3 end;
        public Thing thing;
    }

    /// <summary>Things every part of Mana Cast needs.</summary>
    public static class ManaCastUtility
    {
        /// <summary>The name of the moment the cast ends and the spell is let go. It is also the id the cast circle's step carries.</summary>
        public const string CastMark = "cast";
        /// <summary>A flight's moment where it finally stops, once (an effect <c>on</c> "spear/end"): a piercing flight has one at everyone it cuts through.</summary>
        public const string EndMark = "/end";

        // Novice to God. Placeholders taken from the tier ladder of the Fire tree page.
        private static float[] CastTimeByTier => ManaOdysseySettings.Current.castTimeByTier;       // shipped 0.6, 1.2, 2, 3, 5, 8, 12

        public static float CastTime(SpellDef spell)
        {
            if (spell.cast != null && spell.cast.castTime >= 0f) return spell.cast.castTime;
            return TierCastTime(spell.tier) * (spell.cast?.castTimeFactor ?? 1f);
        }

        /// <summary>The cast time of a spell of that tier that does not say its own.</summary>
        public static float TierCastTime(SpellTier tier) => CastTimeByTier[Mathf.Clamp((int)tier, 0, CastTimeByTier.Length - 1)];

        /// <summary>The caster's learned passives as a factor on a stat of the spell (1 without them).</summary>
        public static float PassiveFactor(Pawn pawn, SpellDef spell, PassiveStat stat)
        {
            Core.CompManaCore core = pawn?.TryGetComp<Core.CompManaCore>();
            return core != null ? core.SpellFactor(spell, stat) : 1f;
        }

        /// <summary>The cast time for this caster: their CastTime passives shorten it.</summary>
        public static float CastTime(Pawn pawn, SpellDef spell) => Artefacts.Artefact.For(pawn, spell) != null ? CastTime(spell) :   // an artefact's: as it is
            CastTime(spell) * PassiveFactor(pawn, spell, PassiveStat.CastTime) * HediffComp_CastSpeed.Factor(pawn, false)
            / Core.MagicStatDefOf.Of(pawn, Core.MagicStatDefOf.MO_CastSpeed) * ManaDomain.CastTime(pawn, spell);

        /// <summary>The cooldown for this caster, in seconds: their Cooldown passives shorten it.</summary>
        public static float Cooldown(Pawn pawn, SpellDef spell) =>
            spell?.cast == null ? 0f : Artefacts.Artefact.For(pawn, spell) != null ? spell.cast.cooldown
            : spell.cast.cooldown * PassiveFactor(pawn, spell, PassiveStat.Cooldown) * HediffComp_CastSpeed.Factor(pawn, true)
                * Core.MagicStatDefOf.Of(pawn, Core.MagicStatDefOf.MO_CooldownFactor) * ManaDomain.Cooldown(pawn, spell) * ManaOdysseySettings.Current.cooldownFactor;

        /// <summary>
        /// Mana a spell of each tier costs, Novice to God. Balance pass 2026-11-15 (the user: "spell damage doesn't match the
        /// spell costs for like the god spells"; was 6, 10, 16, 26, 40, 60, 90): at the core stage its tier opens at, a tier's
        /// spell takes about an eighth of the reserve up to Saint, a fifth at King, a third at Emperor, more than half at God,
        /// so a God spell is cast once a fight. MINE.
        /// </summary>
        public static float[] ManaByTier => ManaOdysseySettings.Current.manaByTier;        // shipped 8, 14, 24, 40, 70, 130, 280
        /// <summary>Raw mana is not the efficient way to cast: its spells cost this much more than an affinity's.</summary>
        public static float RawManaFactor => ManaOdysseySettings.Current.rawManaFactor;
        /// <summary>A held spell with no <c>manaHeld</c> costs this share of its cost a second.</summary>
        public static float HeldShare => ManaOdysseySettings.Current.heldShare;

        /// <summary>What the spell costs to cast, by its Def.</summary>
        public static float ManaCost(SpellDef spell)
        {
            if (spell?.cast == null) return 0f;
            if (spell.cast.mana >= 0f) return spell.cast.mana;
            float cost = ManaByTier[Mathf.Clamp((int)spell.tier, 0, ManaByTier.Length - 1)] * spell.cast.manaFactor;
            if (spell.affinity == "Mana") cost *= RawManaFactor;
            return Mathf.Round(cost);
        }

        /// <summary>
        /// The game's dev God mode: nothing consumes mana while it is on. Spells are cast and held for
        /// nothing, and a Mana Shield takes its hits for nothing (<see cref="CompManaCast.TrySpend"/>).
        /// Cooldowns still run.
        /// </summary>
        public static bool FreeMana => DebugSettings.godMode;

        /// <summary>What it costs THIS caster now: nothing while their mana is unbound, or in God mode.</summary>
        public static float ManaCost(Pawn pawn, SpellDef spell)
        {
            return FreeMana || Waived(pawn, spell) ? 0f : ManaCostOf(pawn, spell);
        }

        /// <summary>What it costs this caster as a rule, their Cost passives counted (what their windows show).</summary>
        public static float ManaCostOf(Pawn pawn, SpellDef spell) => Artefacts.Artefact.For(pawn, spell) != null ? 0f :      // a charge pays it
            Mathf.Round(ManaCost(spell) * PassiveFactor(pawn, spell, PassiveStat.Cost) * Core.MagicStatDefOf.Of(pawn, Core.MagicStatDefOf.MO_ManaCostFactor) * ManaOdysseySettings.Current.manaCostFactor);

        /// <summary>Mana a second a held spell costs this caster to keep going.</summary>
        public static float ManaHeld(Pawn pawn, SpellDef spell)
        {
            if (spell?.cast == null || !spell.cast.Held || FreeMana || Waived(pawn, spell)) return 0f;
            return ManaHeldOf(pawn, spell);
        }

        /// <summary>Mana a second a held spell costs this caster as a rule, their HeldCost passives counted.</summary>
        public static float ManaHeldOf(Pawn pawn, SpellDef spell)
        {
            if (spell?.cast == null || !spell.cast.Held || Artefacts.Artefact.For(pawn, spell) != null) return 0f;
            float held = spell.cast.manaHeld >= 0f ? spell.cast.manaHeld * Core.MagicStatDefOf.Of(pawn, Core.MagicStatDefOf.MO_ManaCostFactor) * ManaOdysseySettings.Current.manaCostFactor : ManaCostOf(pawn, spell) * HeldShare;
            return held * PassiveFactor(pawn, spell, PassiveStat.HeldCost);
        }

        private static HediffDef unboundDef;
        private static bool unboundLooked;

        /// <summary>
        /// MANA UNBOUND: while its hediff is on a caster, their spells cost
        /// nothing and have no cooldown (all but the ones marked noWaiver).
        /// </summary>
        public static bool Waived(Pawn pawn, SpellDef spell)
        {
            if (pawn?.health == null || spell?.cast == null || spell.cast.noWaiver) return false;
            if (!unboundLooked)
            {
                unboundLooked = true;
                unboundDef = DefDatabase<HediffDef>.GetNamedSilentFail("MO_Mana_Unbound");
            }
            if (unboundDef != null && pawn.health.hediffSet.HasHediff(unboundDef)) return true;
            // A Black Flash's afterglow: the next spell costs nothing (the cast takes the afterglow away, CompManaCore).
            return SpellCrit.Afterglow != null && pawn.health.hediffSet.HasHediff(SpellCrit.Afterglow);
        }

        /// <summary>
        /// The step that can already be shown while the player is aiming: the
        /// spell's cast circle, when it holds a loop (one that only plays
        /// through would be over before the target is chosen) and is either
        /// on the caster or, for an INSTANCED spell, at the target: that one
        /// is shown under the cursor.
        /// </summary>
        public static SpellStep PrepareStep(SpellDef spell)
        {
            if (spell?.steps == null) return null;
            for (int i = 0; i < spell.steps.Count; i++)
            {
                SpellStep s = spell.steps[i];
                if (s.after != null || s.id != CastMark) continue;
                VfxComp comp = s.fx?.Comp;
                bool placed = (s.at == SpellAnchor.Caster || s.at == SpellAnchor.Target) && s.to == SpellAnchor.None && s.line == null && s.delay <= 0f;
                return comp != null && comp.hasLoop && placed ? s : null;
            }
            return null;
        }

        public static SpellContext ContextFor(Pawn pawn, SpellDef spell)
        {
            // An artefact's spell is cast at the artefact's own level, potency and damage, whoever holds it (the user: a mage
            // gets nothing more out of one).
            if (Artefacts.Artefact.For(pawn, spell) is Artefacts.CompArtefact art)
                return new SpellContext { caster = pawn, spell = spell, map = pawn.Map, level = art.Props.level, potency = art.Props.potency, damage = art.Props.damage, rangeFactor = 1f };
            Dev.CompDevMagic dev = pawn.TryGetComp<Dev.CompDevMagic>();
            // A spell learned in the Magic Tree is cast at the level it was raised to there. One that was only
            // ticked in the dev Magic tab is cast at that tab's level. Potency, magic damage and cast range are the mage's
            // stats (Stats_Magic.xml: core, sensitivity, gear, hediffs), times the dev tab's slider (1 unless moved),
            // Empower, darkness for the night affinities and the curse for Duat; their tree's passives for that spell on top.
            Core.CompManaCore core = pawn.TryGetComp<Core.CompManaCore>();
            float strength = Empowered(pawn) * InTheDark(pawn, spell) * DeathMagic.CursePower(pawn, spell);
            int learned = core?.LevelOf(spell) ?? 0;
            return new SpellContext
            {
                caster = pawn,
                spell = spell,
                map = pawn.Map,
                level = learned > 0 ? learned : dev != null ? dev.level : 1,
                potency = Core.MagicStatDefOf.Of(pawn, Core.MagicStatDefOf.MO_SpellPotency) * (dev != null ? dev.potency : 1f) * strength * PassiveFactor(pawn, spell, PassiveStat.Potency)
                    * ManaDomain.Potency(pawn, spell),
                damage = Core.MagicStatDefOf.Of(pawn, Core.MagicStatDefOf.MO_MagicDamage) * strength
                    * (spell.cast?.melee == true ? Core.MagicStatDefOf.Of(pawn, Core.MagicStatDefOf.MO_SpellStrikeDamage) : 1f),
                rangeFactor = Core.MagicStatDefOf.Of(pawn, Core.MagicStatDefOf.MO_CastRange),
            };
        }

        private static HediffDef empoweredDef, silencedDef;
        private static bool hediffsLooked;

        private static void LookHediffs()
        {
            if (hediffsLooked) return;
            hediffsLooked = true;
            empoweredDef = DefDatabase<HediffDef>.GetNamedSilentFail("MO_Mana_Empowered");
            silencedDef = DefDatabase<HediffDef>.GetNamedSilentFail("MO_Mana_Silenced");
        }

        /// <summary>EMPOWER: what the hediff multiplies a caster's potency by. 1.15 at its first stage, 0.15 more a stage.</summary>
        public static float Empowered(Pawn pawn)
        {
            LookHediffs();
            if (empoweredDef == null || pawn?.health == null) return 1f;
            Hediff h = pawn.health.hediffSet.GetFirstHediffOfDef(empoweredDef);
            return h == null ? 1f : 1f + 0.15f * Mathf.Clamp(h.Severity, 1f, 5f);
        }

        /// <summary>COUNTERSPELL: under this hediff a mage casts nothing.</summary>
        public static bool Silenced(Pawn pawn)
        {
            LookHediffs();
            return silencedDef != null && pawn?.health != null && pawn.health.hediffSet.HasHediff(silencedDef);
        }

        /// <summary>
        /// Someone incapable of violence casts no spell that attacks, as the game refuses them its hostile psycasts (the
        /// user, 2026-11-24). A spell's own, an artefact's or a forged one alike; heals, wards, summons and the rest stay theirs.
        /// </summary>
        public static bool Peaceful(Pawn pawn, SpellDef spell) =>
            pawn?.story != null && pawn.WorkTagIsDisabled(WorkTags.Violent) && ManaCastAI.IsAttack(spell);

        public static bool CanCast(Pawn pawn, SpellDef spell, out string why)
        {
            why = null;
            if (pawn == null || !pawn.Spawned || pawn.Dead) { why = "MO_Cast_CannotNow".Translate(); return false; }
            if (pawn.Downed) { why = "MO_Cast_Downed".Translate(pawn.LabelShort.Named("PAWN")); return false; }
            if (Silenced(pawn)) { why = "MO_Cast_Silenced".Translate(pawn.LabelShort.Named("PAWN")); return false; }
            if (Peaceful(pawn, spell)) { why = "MO_Cast_NoViolence".Translate(pawn.LabelShort.Named("PAWN")); return false; }
            if (!HoldsWeaponFor(pawn, spell)) { why = WeaponNeed(spell); return false; }
            if (ManaDomain.Nulled(pawn)) { why = "MO_Cast_InNullDomain".Translate(pawn.LabelShort.Named("PAWN")); return false; }
            // Anyone casts an artefact's spell, for a charge; only anti-magic's silence stops them.
            if (Artefacts.Artefact.For(pawn, spell) is Artefacts.CompArtefact art)
            {
                if (Silenced(pawn) || AntiMagic.SilencedDef != null && pawn.health.hediffSet.HasHediff(AntiMagic.SilencedDef)) { why = "MO_Cast_Silenced".Translate(pawn.LabelShort.Named("PAWN")); return false; }
                if (!art.CanBeUsed(out why)) return false;
                if ((why = art.Refusal(spell)) != null) return false;
                int wait = pawn.TryGetComp<CompManaCast>()?.CooldownLeft(spell) ?? 0;
                if (wait > 0) { why = "MO_Cast_Cooldown".Translate(wait.ToStringSecondsFromTicks().Named("TIME")); return false; }
                return true;
            }
            if (pawn.TryGetComp<Core.CompManaCore>()?.IsMage == false) { why = "MO_Cast_NotMage".Translate(pawn.LabelShort.Named("PAWN")); return false; }
            if (pawn.TryGetComp<Core.CompManaCore>() is Core.CompManaCore deaf && deaf.Sensitivity <= 0f) { why = "MO_Cast_NoSensitivity".Translate(pawn.LabelShort.Named("PAWN")); return false; }
            if (pawn.TryGetComp<Core.CompManaCore>()?.IsTaken(spell.affinity) == true) { why = "MO_Cast_Taken".Translate(Core.Affinities.Label(spell.affinity).Named("AFFINITY")); return false; }
            CompManaCast comp = pawn.TryGetComp<CompManaCast>();
            if (comp != null)
            {
                int left = comp.CooldownLeft(spell);
                if (left > 0) { why = "MO_Cast_Cooldown".Translate(left.ToStringSecondsFromTicks().Named("TIME")); return false; }
                float cost = ManaCost(pawn, spell);
                if (cost > 0f && comp.Mana < cost)
                {
                    why = "MO_Cast_NoMana".Translate(cost.ToString("0").Named("COST"), Mathf.FloorToInt(comp.Mana).Named("HAVE"));
                    return false;
                }
            }
            why = DeathMagic.CannotCast(pawn, spell);
            return why == null;
        }

        /// <summary>
        /// Does the pawn hold what the spell needs (<see cref="SpellCast.weapon"/>).
        /// It is asked of the weapon in their hand, by what its attacks do:
        /// "slashing" is a MELEE weapon one of whose attacks cuts, so a gun
        /// does not count whatever is fixed under its barrel.
        /// </summary>
        public static bool HoldsWeaponFor(Pawn pawn, SpellDef spell)
        {
            SpellWeapon need = spell?.cast != null ? spell.cast.weapon : SpellWeapon.Any;
            if (need == SpellWeapon.Any) return true;
            ThingWithComps held = pawn?.equipment?.Primary;
            if (held == null || !held.def.IsMeleeWeapon) return false;
            if (need == SpellWeapon.Melee) return true;
            string capacity = need == SpellWeapon.Slashing ? "Cut" : "Stab";
            List<Tool> tools = held.def.tools;
            if (tools == null) return false;
            for (int i = 0; i < tools.Count; i++)
            {
                List<ToolCapacityDef> does = tools[i].capacities;
                if (does == null) continue;
                for (int k = 0; k < does.Count; k++)
                    if (does[k] != null && does[k].defName == capacity) return true;
            }
            return false;
        }

        /// <summary>What a spell that needs a weapon says when the caster does not hold one.</summary>
        public static string WeaponNeed(SpellDef spell)
        {
            SpellWeapon need = spell?.cast != null ? spell.cast.weapon : SpellWeapon.Any;
            return need == SpellWeapon.Any ? null : ("MO_Cast_Needs_" + need).Translate().ToString();
        }

        // ── Geometry ─────────────────────────────────────────────────────────

        /// <summary>The cells from one cell to another, both included, in order.</summary>
        public static void LineCells(IntVec3 a, IntVec3 b, List<IntVec3> into)
        {
            into.Clear();
            int dx = b.x - a.x, dz = b.z - a.z, n = Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz));
            if (n == 0) { into.Add(a); return; }
            for (int i = 0; i <= n; i++)
            {
                var c = new IntVec3(a.x + Mathf.RoundToInt(dx * (float)i / n), 0, a.z + Mathf.RoundToInt(dz * (float)i / n));
                if (into.Count == 0 || into[into.Count - 1] != c) into.Add(c);
            }
        }

        /// <summary>The spot <paramref name="length"/> cells from a cell, toward another.</summary>
        public static IntVec3 Toward(IntVec3 from, IntVec3 toward, float length)
        {
            Vector3 d = (toward - from).ToVector3();
            d.y = 0f;
            if (d.sqrMagnitude < 0.0001f) return from;
            return (from.ToVector3Shifted() + d.normalized * length).ToIntVec3();
        }

        /// <summary>
        /// The cells a beam crosses from the caster's cell toward a spot, the
        /// caster's own cell left out. It stops at the first cell that is
        /// filled (a wall): that cell is the last one in the list.
        /// </summary>
        public static void BeamCells(Map map, IntVec3 from, IntVec3 toward, float length, List<IntVec3> into)
        {
            var all = new List<IntVec3>();
            LineCells(from, Toward(from, toward, length), all);
            into.Clear();
            for (int i = 1; i < all.Count; i++)
            {
                IntVec3 c = all[i];
                if (!c.InBounds(map)) break;
                into.Add(c);
                if (c.Filled(map)) break;
            }
        }

        /// <summary>The cells of a cone from a cell toward another: within <paramref name="range"/>, within the angle, and seen from its point.</summary>
        public static void ConeCells(Map map, IntVec3 from, IntVec3 toward, float range, float angle, List<IntVec3> into)
        {
            into.Clear();
            Vector3 aim = (toward - from).ToVector3();
            aim.y = 0f;
            if (aim.sqrMagnitude < 0.0001f) return;
            float half = angle * 0.5f;
            float r = Mathf.Min(range, GenRadial.MaxRadialPatternRadius - 1f);
            foreach (IntVec3 c in GenRadial.RadialCellsAround(from, r, false))
            {
                if (!c.InBounds(map)) continue;
                Vector3 d = (c - from).ToVector3();
                d.y = 0f;
                if (Vector3.Angle(aim, d) > half) continue;
                if (!GenSight.LineOfSight(from, c, map, true)) continue;
                into.Add(c);
            }
        }

        /// <summary>
        /// The cells of a LANE: every cell whose middle is within half a
        /// <paramref name="width"/> of the straight line from a cell toward
        /// another, as far as <paramref name="length"/>, and seen from where
        /// it starts (nothing behind a wall). The first cell is left out.
        ///
        /// This is what a thrust or a lance covers. A narrow cone is NOT a
        /// line: it is as thin as a hair beside the caster, so that anywhere
        /// but along a row or a diagonal it leaves out the very cells the
        /// stroke passes through (Force Lance was a cone of 14 degrees and
        /// struck almost no one).
        /// </summary>
        public static void LaneCells(Map map, IntVec3 from, IntVec3 toward, float length, float width, List<IntVec3> into)
        {
            into.Clear();
            Vector3 d = (toward - from).ToVector3();
            d.y = 0f;
            if (d.sqrMagnitude < 0.0001f) return;
            d.Normalize();
            float half = Mathf.Max(width, 0.2f) * 0.5f;
            float r = Mathf.Min(length + 1f, GenRadial.MaxRadialPatternRadius - 1f);
            foreach (IntVec3 c in GenRadial.RadialCellsAround(from, r, false))
            {
                if (!c.InBounds(map)) continue;
                int px = c.x - from.x, pz = c.z - from.z;
                float along = px * d.x + pz * d.z;
                // Half a cell past its length: the cell the stroke ends in counts.
                if (along <= 0f || along > length + 0.5f) continue;
                if (Mathf.Abs(px * d.z - pz * d.x) > half + 0.001f) continue;
                if (!GenSight.LineOfSight(from, c, map, true)) continue;
                into.Add(c);
            }
        }

        /// <summary>The cells within a radius of a cell.</summary>
        public static void AreaCells(Map map, IntVec3 center, float radius, List<IntVec3> into)
        {
            into.Clear();
            float r = Mathf.Min(radius, GenRadial.MaxRadialPatternRadius - 1f);
            foreach (IntVec3 c in GenRadial.RadialCellsAround(center, r, true))
                if (c.InBounds(map)) into.Add(c);
        }

        // ── Fire ─────────────────────────────────────────────────────────────

        /// <summary>How long, in seconds, the fire a spell leaves in passing burns on ground that has nothing to burn.</summary>
        public const float GroundFuel = 12f;

        /// <summary>
        /// Lights the game's own fire on a cell: WILDFIRE. Every spell that
        /// leaves fire on the ground does it through here.
        ///
        /// The game only lets a cell burn that has something to burn: grass, a
        /// wooden floor, an item. Bare soil, sand and stone have nothing, so
        /// the game refuses, and a spell meant to set the ground alight left
        /// nothing at all there (Kindle, in the first game it was tried in).
        /// With <paramref name="fuel"/> seconds, such a cell is given KINDLING
        /// (<see cref="Kindling"/>): the fire burns on it for that long and
        /// then dies, unless it has found something better to burn meanwhile.
        /// Not in water, not inside a wall.
        /// </summary>
        public static bool LightFire(Map map, IntVec3 c, float size, float fuel, Thing instigator)
        {
            if (map == null || !c.InBounds(map)) return false;
            if (FireUtility.TryStartFireIn(c, map, size, instigator)) return true;
            if (fuel <= 0f || !CanKindle(map, c)) return false;
            var kindling = (SpellThing)ThingMaker.MakeThing(ManaDefOf.MO_Kindling);
            kindling.endTick = Find.TickManager.TicksGame + Mathf.Max(60, Mathf.RoundToInt(fuel * 60f));
            GenSpawn.Spawn(kindling, c, map);
            if (FireUtility.TryStartFireIn(c, map, size, instigator)) return true;
            kindling.Destroy();     // something else in the cell forbids it (a firebreak, filth that smothers)
            return false;
        }

        private static bool CanKindle(Map map, IntVec3 c)
        {
            if (c.Filled(map) || c.GetTerrain(map).extinguishesFire) return false;
            List<Thing> here = c.GetThingList(map);
            for (int i = 0; i < here.Count; i++)
                if (here[i] is Fire || here[i].def == ManaDefOf.MO_Kindling) return false;
            return true;
        }

        // ── Drawing while aiming ─────────────────────────────────────────────

        private static readonly List<IntVec3> drawCells = new List<IntVec3>();

        /// <summary>The colour an affinity's reach is drawn in while aiming.</summary>
        private static readonly Dictionary<string, Color> areaColors = new Dictionary<string, Color>();

        /// <summary>
        /// The colour an area is drawn in while aiming: the affinity's own (a divergent's too), lifted so that a dark
        /// one (Dark, Blood, Time) still shows as a thin line over the map. Raw mana is mana's blue.
        /// </summary>
        public static Color ColorOf(string affinity)
        {
            if (affinity == null) return Color.white;
            if (areaColors.TryGetValue(affinity, out Color have)) return have;
            Color c = Color.white;
            if (affinity == "Mana") c = new Color(0.4f, 0.72f, 1f);
            else if (Core.Affinities.Get(affinity) is Core.Affinities.Info info)
            {
                Color.RGBToHSV(info.color, out float h, out float sat, out float v);
                c = Color.HSVToRGB(h, Mathf.Min(sat, 0.8f), Mathf.Max(v, 0.85f));
            }
            areaColors[affinity] = c;
            return c;
        }

        public static void DrawArea(SpellContext ctx, IntVec3 center, float radius)
        {
            if (!center.InBounds(ctx.map)) return;
            if (radius < 0.9f) { drawCells.Clear(); drawCells.Add(center); GenDraw.DrawFieldEdges(drawCells, ColorOf(ctx.spell.affinity)); return; }
            GenDraw.DrawRadiusRing(center, Mathf.Min(radius, GenRadial.MaxRadialPatternRadius - 1f), ColorOf(ctx.spell.affinity));
        }

        public static void DrawCells(SpellContext ctx, List<IntVec3> cells)
        {
            if (cells.Count > 0) GenDraw.DrawFieldEdges(cells, ColorOf(ctx.spell.affinity));
        }

        // ── Hurting things ───────────────────────────────────────────────────

        private static SoundDef thump;

        /// <summary>The game's blinding smoke over a round of ground: nothing is shot through it (Black Powder).</summary>
        public static void Smoke(Map map, IntVec3 c, float radius)
        {
            if (map == null || !c.InBounds(map)) return;
            GasUtility.AddGas(c, map, GasType.BlindSmoke, Mathf.Max(1.5f, radius));
        }

        /// <summary>
        /// A spell of a variant that follows the light (Moonlight: its rules' darkPotency, "by day~in the dark") is
        /// that much stronger where its caster stands in the dark, weaker in full light. 1 for every other spell.
        /// </summary>
        public static float InTheDark(Pawn pawn, SpellDef spell)
        {
            FloatRange? r = AffinityVariantDef.Named(spell?.affinity)?.DarkPotency;
            if (r == null || pawn?.Map == null || !pawn.Spawned) return 1f;
            return Mathf.Lerp(r.Value.max, r.Value.min, Mathf.Clamp01(pawn.Map.glowGrid.GroundGlowAt(pawn.Position)));
        }

        /// <summary>
        /// The sound of a burst of this damage: its own, or a dull thump. The game plays a damage type's sound with
        /// its explosions and errors on one that has none (Frost, Acid Burn, Blunt: an affinity variant's bursts).
        /// </summary>
        public static SoundDef ExplosionSound(DamageDef def)
        {
            if (def?.soundExplosion != null) return def.soundExplosion;
            return thump ?? (thump = DefDatabase<SoundDef>.GetNamedSilentFail("Explosion_Thump"));
        }

        private static readonly List<Thing> hitList = new List<Thing>();

        /// <summary>
        /// Damages everything in a cell that can be damaged, except the caster
        /// (or only the pawns in it).
        /// Returns how many things were hit.
        /// </summary>
        public static int DamageCell(Map map, IntVec3 c, Pawn caster, DamageDef def, float amount, float armorPenetration, bool pawnsOnly = false, SpellOnHit onHit = null)
        {
            return DamageCell(map, c, caster, def, amount, armorPenetration, out _, pawnsOnly, onHit);
        }

        /// <summary>
        /// DamageCell for a spell that LEECHES: the share of what it did to flesh comes back to the caster as health
        /// (the effect's own leech plus the caster's Leech passives, made stronger by their Healing passives).
        /// </summary>
        /// <param name="affinity">The nature it harms with: the effect's own (a Spellforge link's), else the spell's.</param>
        public static int DamageCellDrinking(SpellRun run, IntVec3 c, DamageDef def, float amount, float armorPenetration, SpellOnHit onHit, float leech, bool pawnsOnly = false, string affinity = null)
        {
            int n = DamageCell(run.map, c, run.caster, def, amount, armorPenetration, out float flesh, pawnsOnly, onHit, affinity: affinity ?? run.spell?.affinity);
            Drink(run, flesh, leech);
            return n;
        }

        private static readonly List<Thing> burning = new List<Thing>();

        /// <summary>Puts out the fire on a cell: the game's fire on the ground and the fire on whatever stands there.</summary>
        public static void PutOut(Map map, IntVec3 c)
        {
            if (!c.InBounds(map)) return;
            burning.Clear();
            List<Thing> here = c.GetThingList(map);
            for (int i = 0; i < here.Count; i++)
            {
                Thing t = here[i];
                if (t is Fire) burning.Add(t);
                else if (t.GetAttachment(ThingDefOf.Fire) is Thing fire) burning.Add(fire);
            }
            for (int i = 0; i < burning.Count; i++)
                if (!burning[i].Destroyed) burning[i].Destroy();
            burning.Clear();
        }

        /// <summary>The nearest cell to c, within radius, where something solid can be set down: standable, no one on it, no building.</summary>
        public static bool FreeSpot(Map map, IntVec3 c, float radius, out IntVec3 spot)
        {
            int n = GenRadial.NumCellsInRadius(Mathf.Min(radius, GenRadial.MaxRadialPatternRadius - 1f));
            for (int i = 0; i < n; i++)
            {
                IntVec3 x = c + GenRadial.RadialPattern[i];
                if (!x.InBounds(map) || !x.Standable(map) || x.GetFirstPawn(map) != null || x.GetEdifice(map) != null) continue;
                spot = x;
                return true;
            }
            spot = c;
            return false;
        }

        /// <summary>
        /// A blow that threw inside the game's damage, downing or death: nearly always another mod's patch there (seen on
        /// 2026-11-07: No More Weapons Bloat destroys a downed raider's gear in the middle of its own loop over it). That
        /// blow is lost and the spell goes on to the others; said once for each place it throws from.
        /// </summary>
        public static void BlowFailed(Thing t, System.Exception e)
        {
            // the first frame outside the runtime is the code that threw; Harmony's "[Ref ...]" line and the call path above it vary with every stack
            string where = "?";
            foreach (string line in (e.StackTrace ?? "").Split('\n'))
            {
                string l = line.Trim();
                if (!l.StartsWith("at ") || l.StartsWith("at System.")) continue;
                int cut = l.IndexOf(" in ");
                where = cut > 0 ? l.Substring(3, cut - 3) : l.Substring(3);
                break;
            }
            Log.WarningOnce($"{ManaOdysseyMod.LogPrefix} a blow on {t} failed in {where}, code the game's damage ran; the spell went on to the others. Said once: {e}",
                (e.GetType().FullName + where).GetHashCode());
        }

        /// <summary>Gives the caster back their share of the damage a spell did to flesh.</summary>
        public static void Drink(SpellRun run, float fleshDealt, float leech)
        {
            if (fleshDealt <= 0f || run?.caster == null || run.caster.Dead) return;
            float share = leech + run.Passive(PassiveStat.Leech) / 100f;
            if (share > 0f) SpellEffect_Strike.Mend(run.caster, fleshDealt * share * run.PassiveFactor(PassiveStat.Healing));
        }

        /// <param name="flesh">What it did to living flesh, after armour: what a leech drinks.</param>
        /// <param name="spare">Who its onHit never lands on when the caster is not passed (a zone burns its caster, and does not mark them); the blow is still theirs (its instigator), so its kills are.</param>
        /// <param name="affinity">The spell's: whoever it harms is marked by its nature, or sets off a reaction (<see cref="Reactions"/>).</param>
        public static int DamageCell(Map map, IntVec3 c, Pawn caster, DamageDef def, float amount, float armorPenetration, out float flesh, bool pawnsOnly = false, SpellOnHit onHit = null, Thing spare = null, string affinity = null)
        {
            flesh = 0f;
            if (!c.InBounds(map)) return 0;
            hitList.Clear();
            List<Thing> here = c.GetThingList(map);
            for (int i = 0; i < here.Count; i++)
            {
                Thing t = here[i];
                if (t == caster || !t.def.useHitPoints && !(t is Pawn)) continue;
                ThingCategory cat = t.def.category;
                if (cat == ThingCategory.Pawn || (!pawnsOnly && (cat == ThingCategory.Building || cat == ThingCategory.Item || cat == ThingCategory.Plant))) hitList.Add(t);
            }
            float angle = caster != null && caster.Spawned ? (c - caster.Position).AngleFlat : 0f;
            for (int i = 0; i < hitList.Count; i++)
            {
                Thing t = hitList[i];
                if (t.Destroyed) continue;
                DamageWorker.DamageResult result;
                try { using (SpellHarm.Begin()) result = t.TakeDamage(new DamageInfo(def, amount, armorPenetration, angle, caster ?? spare)); }
                catch (System.Exception e) { BlowFailed(t, e); continue; }
                float dealt = result != null ? result.totalDamageDealt : 0f;
                if (t is Pawn hp && hp.RaceProps.IsFlesh) flesh += dealt;
                onHit?.Apply(t, dealt, spare ?? caster);
                if (affinity != null && dealt > 0f) Reactions.Struck(t, caster ?? spare as Pawn, affinity, def, amount, armorPenetration);
            }
            int n = hitList.Count;
            hitList.Clear();
            return n;
        }
    }

    [DefOf]
    public static class ManaDefOf
    {
        public static JobDef MO_ManaCast;
        public static JobDef MO_InShadowKeep;
        public static ThingDef MO_SpellZone;
        public static ThingDef MO_Kindling;

        static ManaDefOf()
        {
            DefOfHelper.EnsureInitializedInCtor(typeof(ManaDefOf));
        }
    }
}
