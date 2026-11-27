using System;
using System.Collections.Generic;
using System.Reflection;
using ManaOdyssey.Vfx;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace ManaOdyssey
{
    // What the last ten raw mana spells need that Mana Cast did not have: flight (Levitate), an anchor to come
    // back to (Recall), two linked doorways (Gate), a place where nothing is hurt (Mana Dome), a broken cast
    // (Counterspell), sight through walls (Mana Sense), a thing fetched (Mage Hand), a door held (Seal), stronger
    // spells (Empower, which is only a hediff and a line in ManaCastUtility) and a worker (Arcane Servant).
    // Written on 2026-10-13 and NOT YET SEEN IN GAME. Every number is a placeholder.

    // ── Levitate ─────────────────────────────────────────────────────────────

    public class HediffCompProperties_Levitate : HediffCompProperties
    {
        public HediffCompProperties_Levitate() { compClass = typeof(HediffComp_Levitate); }
    }

    /// <summary>
    /// LEVITATE: for as long as this hediff is on them, the pawn FLIES. The
    /// flying itself is the game's own (<see cref="Pawn_FlightTracker"/>,
    /// made for birds): a pawn that flies is drawn above the ground with its
    /// shadow under it, moves faster, and paths over water, mud and what is
    /// low. This only keeps them in the air, which the game does not do for
    /// a person: see <see cref="Levitation"/>.
    /// </summary>
    public class HediffComp_Levitate : HediffComp
    {
        internal bool wasMoving, dipping;

        public override void CompPostTick(ref float severityAdjustment) => Register();
        public override void CompPostTickInterval(ref float severityAdjustment, int delta) => Register();

        // The map's clock keeps them up every tick; a hediff is not ticked that often.
        private void Register()
        {
            Pawn pawn = Pawn;
            if (pawn != null && pawn.Spawned) pawn.Map.GetComponent<MapComponent_ManaCast>()?.Levitating(this);
        }

        public override void CompPostPostRemoved() => Levitation.Land(Pawn);
    }

    /// <summary>
    /// Keeps a levitating pawn in the air. The game's flight tracker lands a
    /// pawn when their flight time is up, and a person's is zero; its state
    /// is private, so it is read and written by reflection (the four fields
    /// are looked up once, and if one is ever missing Levitate does nothing
    /// rather than throw).
    ///
    /// What it does with it, once a tick:
    ///   on the ground    it takes off, on the game's own take-off curve
    ///   flying           its flight time is set back, so it never tires;
    ///                    and when it STOPS moving it is sent into a landing
    ///                    from the very top...
    ///   landing          ...which is let run for a few ticks and turned
    ///                    into a take-off from the height it had reached:
    ///                    a dip and a rise, the little bounce of something
    ///                    that floats coming to rest. A landing the game
    ///                    itself called (a new job) is treated the same way.
    /// </summary>
    public static class Levitation
    {
        private const int Grounded = 0, Flying = 1, TakingOff = 2, Landing = 3;
        /// <summary>How many ticks of the game's landing a dip lasts before it rises again.</summary>
        private const int DipTicks = 9;

        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly FieldInfo state = typeof(Pawn_FlightTracker).GetField("flightState", Hidden);
        private static readonly FieldInfo lerp = typeof(Pawn_FlightTracker).GetField("lerpTick", Hidden);
        private static readonly FieldInfo flown = typeof(Pawn_FlightTracker).GetField("flyingTicks", Hidden);
        private static readonly FieldInfo cooldown = typeof(Pawn_FlightTracker).GetField("flightCooldownTicks", Hidden);
        private static bool Ready => state != null && lerp != null && flown != null && cooldown != null;

        private static int State(Pawn_FlightTracker f) => Convert.ToInt32(state.GetValue(f));

        // A person has no flight time of their own (the stat is 0), so the game would bring them down the tick
        // after they are up. Their time flown is kept this far below zero and never reaches it. (For the same
        // reason the game never calls THEM down when a job starts: it only does that to what it thinks can fly.)
        private const int NeverTires = -1000000;

        private static void Set(Pawn_FlightTracker f, int to, int at)
        {
            state.SetValue(f, Enum.ToObject(state.FieldType, to));
            lerp.SetValue(f, at);
            flown.SetValue(f, NeverTires);
        }

        public static void Tick(HediffComp_Levitate comp)
        {
            Pawn pawn = comp.Pawn;
            Pawn_FlightTracker f = pawn?.flight;
            if (f == null || !Ready) return;
            bool moving = pawn.pather != null && pawn.pather.MovingNow;
            switch (State(f))
            {
                case Grounded:
                    cooldown.SetValue(f, 0);
                    Set(f, TakingOff, 0);
                    comp.dipping = false;
                    break;
                case Flying:
                    flown.SetValue(f, NeverTires);
                    if (comp.wasMoving && !moving)
                    {
                        Set(f, Landing, 0);
                        comp.dipping = true;
                    }
                    break;
                case Landing:
                    int at = (int)lerp.GetValue(f);
                    if (!comp.dipping)
                    {
                        // Called down by the game: it starts halfway to the ground, which shows as a drop. From the top.
                        Set(f, Landing, 0);
                        comp.dipping = true;
                    }
                    else if (at >= DipTicks)
                    {
                        // The game's landing curve falls 1.2 a unit of its time over its first half; its take-off
                        // curve is at that height again at 0.5 + (height - 0.6) / 0.8 of its own.
                        float height = 1f - 1.2f * (at / 50f);
                        float back = height <= 0.6f ? height / 1.2f : 0.5f + (height - 0.6f) / 0.8f;
                        Set(f, TakingOff, Mathf.Clamp(Mathf.RoundToInt(back * 50f), 0, 49));
                        comp.dipping = false;
                    }
                    break;
                default:
                    comp.dipping = false;
                    break;
            }
            comp.wasMoving = moving;
        }

        /// <summary>
        /// The levitation is over: they come down, the whole of the game's
        /// landing. Not onto water or a place no one can stand: the game kills
        /// a downed flyer that lands there, so they are first set on the
        /// nearest ground they can stand on.
        /// </summary>
        public static void Land(Pawn pawn)
        {
            Pawn_FlightTracker f = pawn?.flight;
            if (f == null || !Ready || !pawn.Spawned || pawn.Dead) return;
            Map map = pawn.Map;
            IntVec3 here = pawn.Position;
            if (!here.Walkable(map) || !here.Standable(map))
            {
                if (CellFinder.TryFindRandomCellNear(here, map, 10, c => c.Walkable(map) && c.Standable(map) && !c.Fogged(map), out IntVec3 ground))
                {
                    pawn.Position = ground;
                    pawn.Notify_Teleported(true, true);
                }
            }
            if (State(f) != Grounded) Set(f, Landing, 0);
        }
    }

    // ── Recall ───────────────────────────────────────────────────────────────

    /// <summary>
    /// RECALL, one spell with two halves. A caster with no anchor on this map
    /// leaves one where they stand (a <see cref="SpellThing"/> that shows the
    /// spell's &lt;step&gt;). A caster who has one is brought back to it,
    /// from anywhere on the map, and the anchor is used up.
    /// </summary>
    public class SpellEffect_Recall : SpellEffect
    {
        public ThingDef thing;
        /// <summary>Seconds an anchor waits before it goes by itself.</summary>
        public float duration = 600f;
        public string step;
        /// <summary>What is played where they leave from, and where they arrive.</summary>
        public VfxDef leaveFx, arriveFx;

        public override string OwnsStep => step;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Pawn caster = run.caster;
            CompManaCast comp = caster?.TryGetComp<CompManaCast>();
            if (comp == null || !caster.Spawned || caster.Map != run.map || thing == null) return;
            Map map = run.map;
            Thing anchor = comp.recallAnchor;
            if (anchor != null && anchor.Spawned && anchor.Map == map)
            {
                IntVec3 dest = anchor.Position;
                Vector3 left = caster.DrawPos;
                anchor.Destroy();
                comp.recallAnchor = null;
                if (!dest.Standable(map) && !CellFinder.TryFindRandomCellNear(dest, map, 3, c => c.Standable(map), out dest)) return;
                caster.Position = dest;
                caster.Notify_Teleported(false, true);
                if (leaveFx != null) VfxPlayer.Play(leaveFx, map, left, 0f, run.VisualScale, run.level);
                if (arriveFx != null) VfxPlayer.Play(arriveFx, map, dest.ToVector3Shifted(), 0f, run.VisualScale, run.level);
                return;
            }
            var made = (SpellThing)ThingMaker.MakeThing(thing);
            made.caster = caster;
            made.side = caster.Faction;
            made.endTick = Find.TickManager.TicksGame + Mathf.Max(60, Mathf.RoundToInt(run.Time(duration) * 60f));
            made.fx = run.spell.StepFx(step);
            made.fxScale = run.VisualScale;
            made.level = run.level;
            GenSpawn.Spawn(made, caster.Position, map, WipeMode.Vanish);
            comp.recallAnchor = made;
        }

        public override IEnumerable<string> ConfigErrors(SpellDef spell)
        {
            if (thing == null) yield return "SpellEffect_Recall has no <thing>";
            else if (!typeof(SpellThing).IsAssignableFrom(thing.thingClass)) yield return $"SpellEffect_Recall: {thing.defName} is not a SpellThing";
        }
    }

    // ── Gate ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// One of two linked doorways. Whoever steps onto its cell is on the
    /// other's cell, and is then left alone by both for three seconds, or
    /// they would be sent straight back.
    /// </summary>
    public class ManaGate : SpellThing
    {
        public ManaGate other;
        private static readonly Dictionary<int, int> passed = new Dictionary<int, int>();
        private static readonly List<Pawn> going = new List<Pawn>();

        /// <summary>A game left behind: who passed a gate there, and until when, is not this game's.</summary>
        internal static void Forget() => passed.Clear();

        protected override void Tick()
        {
            base.Tick();
            if (!Spawned || other == null || !other.Spawned || other.Map != Map || !this.IsHashIntervalTick(5)) return;
            int now = Find.TickManager.TicksGame;
            List<Thing> here = Position.GetThingList(Map);
            going.Clear();
            for (int i = 0; i < here.Count; i++)
            {
                if (!(here[i] is Pawn p) || p.Dead) continue;
                if (passed.TryGetValue(p.thingIDNumber, out int until) && now < until) continue;
                going.Add(p);
            }
            for (int i = 0; i < going.Count; i++)
            {
                Pawn p = going[i];
                passed[p.thingIDNumber] = now + 180;
                p.Position = other.Position;
                p.Notify_Teleported(true, true);
            }
            going.Clear();
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref other, "other");
        }
    }

    /// <summary>
    /// GATE: a doorway where the caster stands and another on the spot aimed
    /// at, linked, for a time. Both show the spell's &lt;step&gt;.
    /// </summary>
    public class SpellEffect_Gate : SpellEffect
    {
        public ThingDef thing;
        public float duration = 30f;
        public string step;

        public override string OwnsStep => step;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Pawn caster = run.caster;
            if (caster == null || !caster.Spawned || caster.Map != run.map || thing == null) return;
            Map map = run.map;
            IntVec3 near = caster.Position, far = moment.pos.ToIntVec3();
            if (!far.InBounds(map) || !far.Standable(map) || far == near) return;
            int end = Find.TickManager.TicksGame + Mathf.Max(60, Mathf.RoundToInt(run.Time(duration) * 60f));
            ManaGate a = Make(run, end), b = Make(run, end);
            a.other = b;
            b.other = a;
            GenSpawn.Spawn(a, near, map, WipeMode.Vanish);
            GenSpawn.Spawn(b, far, map, WipeMode.Vanish);
        }

        private ManaGate Make(SpellRun run, int end)
        {
            var gate = (ManaGate)ThingMaker.MakeThing(thing);
            gate.caster = run.caster;
            gate.side = run.caster.Faction;
            gate.endTick = end;
            gate.fx = run.spell.StepFx(step);
            gate.fxScale = run.VisualScale;
            gate.level = run.level;
            return gate;
        }

        public override IEnumerable<string> ConfigErrors(SpellDef spell)
        {
            if (thing == null) yield return "SpellEffect_Gate has no <thing>";
            else if (!typeof(ManaGate).IsAssignableFrom(thing.thingClass)) yield return $"SpellEffect_Gate: {thing.defName} is not a ManaGate";
        }
    }

    /// <summary>
    /// Says a step is not the run's to play, and does nothing else. For a
    /// spell whose effect plays two steps itself (the Gate's two doorways):
    /// an effect can own only one, this owns the other.
    /// </summary>
    public class SpellEffect_Owns : SpellEffect
    {
        public string step;
        public override string OwnsStep => step;
    }

    // ── Mana Dome ────────────────────────────────────────────────────────────

    /// <summary>
    /// A MANA DOME: while it stands, nothing inside it takes damage (the
    /// user: "mana dome should prevent anything in the dome taking damage").
    /// It is only a place and a size. The stopping is done by
    /// <see cref="CompManaWarded"/>, which every pawn and every building has.
    /// </summary>
    public class ManaDome : SpellThing
    {
        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            map.GetComponent<MapComponent_ManaCast>()?.domes.Add(this);
        }

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            Map?.GetComponent<MapComponent_ManaCast>()?.domes.Remove(this);
            base.DeSpawn(mode);
        }

        /// <summary>Is this cell inside a dome that stands on this map.</summary>
        public static bool Covers(Map map, IntVec3 cell)
        {
            List<ManaDome> domes = map?.GetComponent<MapComponent_ManaCast>()?.domes;
            if (domes == null) return false;
            for (int i = 0; i < domes.Count; i++)
            {
                ManaDome d = domes[i];
                if (d != null && d.Spawned && (cell - d.Position).LengthHorizontalSquared <= d.radius * d.radius) return true;
            }
            return false;
        }
    }

    /// <summary>
    /// What makes a Mana Dome work. A thing standing inside one takes no
    /// damage: this comp says so before the damage is applied, which is the
    /// one place the game lets a thing refuse damage without a patch. It is
    /// added in code, at startup, to every pawn and every building
    /// (<see cref="ManaWardBoot"/>). It costs nothing while no dome stands.
    /// Things that have no comps at all (plants, most items) are not covered.
    /// </summary>
    public class CompManaWarded : ThingComp
    {
        // Every pawn has this comp: Death hears of every death here (its souls, its risen).
        public override void Notify_Killed(Map prevMap, DamageInfo? dinfo = null)
        {
            if (parent is Pawn p) DeathMagic.Died(p, prevMap, dinfo);
        }

        // The last pawn who hurt this one: whoever a death with no one behind it (bled out after a spell downed them, burnt)
        // is credited to, for Arise (the user: "it says x was not killed by this mage even if I killed it with a spell").
        // shortcut: not saved, so a load between the blow and the death forgets it; save it if that shows up in play.
        internal Pawn harmedBy;
        internal int harmedAt;

        public override void PostPostApplyDamage(DamageInfo dinfo, float totalDamageDealt)
        {
            if (totalDamageDealt > 0f && dinfo.Instigator is Pawn by && by != parent) { harmedBy = by; harmedAt = Find.TickManager.TicksGame; }
        }

        public override void PostPreApplyDamage(ref DamageInfo dinfo, out bool absorbed)
        {
            base.PostPreApplyDamage(ref dinfo, out absorbed);
            if (absorbed || !parent.Spawned) return;
            if (ManaDome.Covers(parent.Map, parent.Position)) { absorbed = true; return; }
            if (dinfo.Def == null || !dinfo.Def.harmsHealth || dinfo.Amount <= 0f) return;
            if (parent is Pawn pawn)
            {
                // The Council's magic does not touch its own: a great mage's spells are wider than any fight, themselves and
                // their soldiers included, and could never be thrown otherwise.
                if (Council.CouncilBuild.Of(pawn) && dinfo.Instigator is Pawn from && Council.CouncilBuild.Of(from)) { absorbed = true; return; }
                Council.CouncilEvents.Spare(pawn, dinfo);
                // Anti-magic: a skin that lets less of a spell through, and hands that tear the magic off whoever they strike.
                if (AntiMagic.TakeSpellHarm(pawn, ref dinfo)) { absorbed = true; return; }
                AntiMagic.Hands(pawn, dinfo);
                // A spell's ward on them (HediffComp_Ward) takes what it can first.
                if (HediffComp_Ward.TakeAll(pawn, ref dinfo)) absorbed = true;
                return;
            }
            MapComponent_SpellWorld world = MapComponent_SpellWorld.Of(parent.Map);
            if (world == null || !world.AnyWards) return;
            float left = world.Absorb(parent, dinfo.Amount);
            if (left <= 0.001f) absorbed = true;
            else if (left < dinfo.Amount) dinfo.SetAmount(left);
        }
    }

    [StaticConstructorOnStartup]
    public static class ManaWardBoot
    {
        static ManaWardBoot()
        {
            foreach (ThingDef def in DefDatabase<ThingDef>.AllDefsListForReading)
            {
                if (def.category != ThingCategory.Pawn && def.category != ThingCategory.Building) continue;
                if (def.thingClass == null || !typeof(ThingWithComps).IsAssignableFrom(def.thingClass)) continue;
                if (def.comps == null) def.comps = new List<CompProperties>();
                if (!def.comps.Any(c => c.compClass == typeof(CompManaWarded))) def.comps.Add(new CompProperties(typeof(CompManaWarded)));
            }
        }
    }

    /// <summary>
    /// MANA DOME: a dome on the spot aimed at, as wide as the caster's level
    /// and potency make it. The spell's &lt;step&gt; is its picture, drawn as
    /// wide as it is (the picture is twelve cells across at scale 1).
    /// </summary>
    public class SpellEffect_Dome : SpellEffect
    {
        public ThingDef thing;
        public float radius = 7f;
        public float duration = 30f;
        public string step;

        public override string OwnsStep => step;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            IntVec3 c = moment.pos.ToIntVec3();
            if (thing == null || !c.InBounds(run.map)) return;
            var made = (ManaDome)ThingMaker.MakeThing(thing);
            made.caster = run.caster;
            made.side = run.caster?.Faction;
            made.radius = Mathf.Min(run.Size(radius), 60f);
            made.endTick = Find.TickManager.TicksGame + Mathf.Max(60, Mathf.RoundToInt(run.Time(duration) * 60f));
            made.fx = run.spell.StepFx(step);
            made.fxScale = made.radius / 6f;
            made.level = 1;         // its size is its radius, which the level has already grown
            GenSpawn.Spawn(made, c, run.map, WipeMode.Vanish);
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            ManaCastUtility.DrawArea(ctx, aim.cell, Mathf.Min(ctx.Size(radius), 55f));
        }

        public override IEnumerable<string> ConfigErrors(SpellDef spell)
        {
            if (thing == null) yield return "SpellEffect_Dome has no <thing>";
            else if (!typeof(ManaDome).IsAssignableFrom(thing.thingClass)) yield return $"SpellEffect_Dome: {thing.defName} is not a ManaDome";
        }
    }

    // ── Counterspell ─────────────────────────────────────────────────────────

    /// <summary>
    /// COUNTERSPELL: whoever it is cast on loses the spell they are casting
    /// or holding, and gets a hediff under which they cannot cast at all
    /// (<see cref="ManaCastUtility.CanCast"/> looks for MO_Mana_Silenced).
    /// </summary>
    public class SpellEffect_Counterspell : SpellEffect
    {
        public HediffDef hediff;
        public float duration = 12f;
        public bool byLevel;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Pawn who = (moment.thing ?? run.targetThing) as Pawn;
            if (who == null || who.Dead || who == run.caster) return;
            SpellRun theirs = who.TryGetComp<CompManaCast>()?.current;
            if (theirs != null)
            {
                if (theirs.holding) theirs.EndHold();
                else if (!theirs.released) theirs.Cancel();
                if (who.CurJobDef != null && who.CurJobDef.driverClass == typeof(JobDriver_ManaCast)) who.jobs.EndCurrentJob(JobCondition.InterruptForced);
            }
            if (hediff == null || AntiMagic.Refuses(who, hediff, run.caster)) return;
            Hediff h = who.health.GetOrAddHediff(hediff);
            HediffComp_Disappears gone = h.TryGetComp<HediffComp_Disappears>();
            if (gone != null)
            {
                float seconds = run.Time(duration) * (byLevel ? run.LevelScale : 1f);
                gone.disappearsAfterTicks = Mathf.Max(60, Mathf.RoundToInt(seconds * 60f));
                gone.ticksToDisappear = gone.disappearsAfterTicks;
            }
        }
    }

    // ── Mana Sense ───────────────────────────────────────────────────────────

    /// <summary>
    /// MANA SENSE: for a time, every living thing within reach of the caster
    /// is marked for the player, walls and fog or not
    /// (<see cref="MapComponent_ManaCast.Sense"/> draws the marks).
    /// </summary>
    public class SpellEffect_Sense : SpellEffect
    {
        public float radius = 20f;
        public float duration = 12f;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            if (run.caster == null) return;
            run.map.GetComponent<MapComponent_ManaCast>()?.Sense(run.caster, Mathf.Min(run.Size(radius), 55f),
                Find.TickManager.TicksGame + Mathf.RoundToInt(run.Time(duration) * 60f));
        }
    }

    // ── Mage Hand ────────────────────────────────────────────────────────────

    /// <summary>
    /// MAGE HAND: something lying on the spot aimed at is set down beside the
    /// caster. One thing: the first on the spot that can be hauled.
    /// </summary>
    public class SpellEffect_MageHand : SpellEffect
    {
        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Pawn caster = run.caster;
            if (caster == null || !caster.Spawned || caster.Map != run.map) return;
            Map map = run.map;
            IntVec3 c = moment.pos.ToIntVec3();
            if (!c.InBounds(map)) return;
            List<Thing> here = c.GetThingList(map);
            Thing item = null;
            for (int i = 0; i < here.Count; i++)
            {
                if (here[i].def.category == ThingCategory.Item && here[i].def.EverHaulable) { item = here[i]; break; }
            }
            if (item == null) return;
            item.DeSpawn();
            if (!GenPlace.TryPlaceThing(item, caster.Position, map, ThingPlaceMode.Near)) GenPlace.TryPlaceThing(item, c, map, ThingPlaceMode.Near);
        }
    }

    // ── Seal ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// SEAL, on a door. A door locked against hacking is opened (the game's
    /// own hack, done at once). A door with a seal on it has the seal taken
    /// off. Any other door is SEALED: a thing nobody can pass is set in the
    /// doorway for a time, so it is shut to everyone, friend and enemy. Not
    /// while someone stands in it.
    /// </summary>
    public class SpellEffect_Seal : SpellEffect
    {
        public ThingDef thing;
        public float duration = 60f;
        public string step;

        public override string OwnsStep => step;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Map map = run.map;
            IntVec3 c = moment.pos.ToIntVec3();
            if (thing == null || !c.InBounds(map)) return;
            Building_Door door = c.GetDoor(map);
            if (door == null) return;
            List<Thing> here = c.GetThingList(map);
            for (int i = 0; i < here.Count; i++)
            {
                if (here[i].def == thing) { here[i].Destroy(); return; }
            }
            CompHackable locked = door.TryGetComp<CompHackable>();
            if (locked != null && !locked.IsHacked)
            {
                locked.Hack(locked.defence, run.caster, true);
                return;
            }
            for (int i = 0; i < here.Count; i++)
                if (here[i] is Pawn) return;
            var made = (SpellThing)ThingMaker.MakeThing(thing);
            made.caster = run.caster;
            made.side = run.caster?.Faction;
            made.endTick = Find.TickManager.TicksGame + Mathf.Max(60, Mathf.RoundToInt(run.Time(duration) * 60f));
            made.fx = run.spell.StepFx(step);
            made.fxScale = run.VisualScale;
            made.level = run.level;
            GenSpawn.Spawn(made, c, map, WipeMode.Vanish);
        }

        public override IEnumerable<string> ConfigErrors(SpellDef spell)
        {
            if (thing == null) yield return "SpellEffect_Seal has no <thing>";
            else if (!typeof(SpellThing).IsAssignableFrom(thing.thingClass)) yield return $"SpellEffect_Seal: {thing.defName} is not a SpellThing";
        }
    }

    // ── Arcane Servant ───────────────────────────────────────────────────────

    /// <summary>
    /// An ARCANE SERVANT: unseen hands that tidy the place they were called
    /// to. It is not a pawn. Every second and a half or so it does one thing within
    /// <see cref="SpellThing.radius"/> cells of where it was called: it takes
    /// away a patch of filth, or it puts something that is lying about into
    /// the best storage there is for it, at once. It is shown at whatever it
    /// is working on. Only for the player's side: it uses their stockpiles.
    /// </summary>
    public class ArcaneServant : SpellThing
    {
        private IntVec3 home = IntVec3.Invalid;
        private const int WorkEvery = 100;
        // With nothing to do it says so, this often (ticks): otherwise it only hangs there, and a servant that is
        // idle cannot be told from one that is broken (the user, in game: "doesnt seem to be doing anything").
        private const int SayIdleEvery = 600;
        private int saidIdleTick = -100000;
        private bool told;
        // What shows it leaving one place and arriving at another: Blink's two effects, small.
        private const float HopScale = 0.55f;
        private static VfxDef leaveFx, arriveFx;
        private static bool fxLooked;

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (!home.IsValid) home = Position;
        }

        protected override void Tick()
        {
            base.Tick();
            if (!Spawned || !this.IsHashIntervalTick(WorkEvery)) return;
            try { Work(); }
            catch (Exception e) { Log.ErrorOnce($"{ManaOdysseyMod.LogPrefix} an arcane servant could not work: {e}", 77120631); }
        }

        private void Work()
        {
            Map map = Map;
            Faction mine = side ?? Faction.OfPlayer;
            int cells = GenRadial.NumCellsInRadius(Mathf.Min(radius, 30f));
            if (!told) Tell(map, mine, cells);
            Thing haul = null;
            IntVec3 store = IntVec3.Invalid;
            for (int i = 0; i < cells; i++)
            {
                IntVec3 c = home + GenRadial.RadialPattern[i];
                if (!c.InBounds(map) || c.Fogged(map)) continue;
                List<Thing> here = c.GetThingList(map);
                for (int k = 0; k < here.Count; k++)
                {
                    Thing t = here[k];
                    if (t is Filth)
                    {
                        Go(c);
                        t.Destroy();
                        return;
                    }
                    if (haul != null || mine != Faction.OfPlayer) continue;
                    if (t.def.category != ThingCategory.Item || !t.def.EverHaulable || t.IsForbidden(mine)) continue;
                    if (StoreUtility.TryFindBestBetterStoreCellFor(t, null, map, StoreUtility.CurrentStoragePriorityOf(t), mine, out IntVec3 best))
                    {
                        haul = t;
                        store = best;
                    }
                }
            }
            if (haul == null)
            {
                int now = Find.TickManager.TicksGame;
                if (now - saidIdleTick >= SayIdleEvery)
                {
                    saidIdleTick = now;
                    MoteMaker.ThrowText(Position.ToVector3Shifted(), map, "MO_Servant_Idle".Translate(), 4f);
                }
                return;
            }
            Go(haul.Position);
            haul.DeSpawn();
            if (!GenPlace.TryPlaceThing(haul, store, map, ThingPlaceMode.Direct)) GenPlace.TryPlaceThing(haul, store, map, ThingPlaceMode.Near);
        }

        // Once, in dev mode: what it found where it was called. What it can do depends wholly on that (filth, and
        // things lying about that are not forbidden and have a stockpile that wants them), so this line is what
        // tells an idle servant from a broken one after the fact.
        private void Tell(Map map, Faction mine, int cells)
        {
            told = true;
            if (!Prefs.DevMode) return;
            int filth = 0, things = 0, forbidden = 0, storable = 0;
            for (int i = 0; i < cells; i++)
            {
                IntVec3 c = home + GenRadial.RadialPattern[i];
                if (!c.InBounds(map) || c.Fogged(map)) continue;
                List<Thing> here = c.GetThingList(map);
                for (int k = 0; k < here.Count; k++)
                {
                    Thing t = here[k];
                    if (t is Filth) { filth++; continue; }
                    if (t.def.category != ThingCategory.Item || !t.def.EverHaulable) continue;
                    things++;
                    if (t.IsForbidden(mine)) { forbidden++; continue; }
                    if (mine == Faction.OfPlayer && StoreUtility.TryFindBestBetterStoreCellFor(t, null, map, StoreUtility.CurrentStoragePriorityOf(t), mine, out _)) storable++;
                }
            }
            Log.Message($"{ManaOdysseyMod.LogPrefix} arcane servant called at {home}, {radius:0.#} cells round it: {filth} patches of filth to take away; {things} things, of which {forbidden} forbidden and {storable} with a better place to be put.");
        }

        // It is where its hands are. It does not walk there: it is gone from one place and is at the other, and
        // BOTH show it (seen in game, it only snapped from place to place: "if you want it to teleport make it
        // actually have the teleport effect"). Its own picture goes where it was and forms again where it is.
        private void Go(IntVec3 c)
        {
            Map map = Map;
            if (c == Position || !c.InBounds(map)) return;
            if (!fxLooked)
            {
                fxLooked = true;
                leaveFx = DefDatabase<VfxDef>.GetNamedSilentFail("MO_Mana_Blink");
                arriveFx = DefDatabase<VfxDef>.GetNamedSilentFail("MO_Mana_Blink_Arrive");
            }
            Vector3 from = Position.ToVector3Shifted(), to = c.ToVector3Shifted();
            if (leaveFx != null) VfxPlayer.Play(leaveFx, map, from, 0f, HopScale, level);
            handle.Release(immediate: true);
            Position = c;
            handle = fx != null && fx.Comp != null ? VfxPlayer.Play(fx, map, to, 0f, fxScale, level) : default(VfxHandle);
            if (arriveFx != null) VfxPlayer.Play(arriveFx, map, to, 0f, HopScale, level);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref home, "home", IntVec3.Invalid);
        }
    }
}
