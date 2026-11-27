using System;
using System.Collections.Generic;
using ManaOdyssey.Vfx;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace ManaOdyssey
{
    /// <summary>
    /// SPELLFIRE: ground that a spell has taken for a time. One Thing for the
    /// whole of it, however many cells: a wall of fire, the floor of a
    /// firestorm, a patch of burning air.
    ///
    /// Every <see cref="interval"/> ticks, whoever and whatever stands on its
    /// cells takes its damage, or gains its hediff. It starts no fire of the
    /// game's and does not spread. When its time is up it is gone.
    ///
    /// It has no graphic of its own: it plays the spell's effect for as long
    /// as it lasts, and starts it again after a load (effects are not saved).
    /// </summary>
    public class SpellZone : ThingWithComps
    {
        public List<IntVec3> cells = new List<IntVec3>();
        public Pawn caster;
        public int endTick;
        public int interval = 30;
        public float damage;
        public DamageDef damageDef;
        public HediffDef hediff;
        public float severity;
        public VfxDef fx;
        public bool perCell;
        /// <summary>Whom its hediff is laid on: only its caster's enemies, or only everyone else. Never its caster.</summary>
        public bool enemiesOnly, alliesOnly;
        /// <summary>Its hediff is laid on its caster too when they stand in it (a sanctuary).</summary>
        public bool includeCaster;
        /// <summary>Cells everyone in it but its caster is dragged toward its middle at every interval.</summary>
        public float pull;
        public float stagger;
        public float fxScale = 1f;
        public int level = 1;
        /// <summary>The share of what it does to living flesh that comes back to its caster as health.</summary>
        public float leech;
        /// <summary>Fire on its ground and on whoever stands in it goes out at every interval.</summary>
        public bool extinguish;
        /// <summary>Which way its picture faces (a picture made to face the aim).</summary>
        public float rotation;
        /// <summary>A hediff laid on whoever its damage harms, never on its caster.</summary>
        public HediffDef onHitHediff;
        public float onHitSeverity = 1f;
        private SpellOnHit onHit;
        /// <summary>Its spell's: whoever it burns is marked by its nature (<see cref="Reactions"/>).</summary>
        public string affinity;

        private readonly List<VfxHandle> handles = new List<VfxHandle>();
        private bool ending;

        /// <summary>Is it SPELLFIRE (what water puts out): it burns, as Burn or Flame.</summary>
        public bool IsFire => damage > 0f && (damageDef == null || damageDef == DamageDefOf.Burn || damageDef == DamageDefOf.Flame);

        public bool Touches(List<IntVec3> area)
        {
            for (int i = 0; i < cells.Count; i++)
                if (area.Contains(cells[i])) return true;
            return false;
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (fx == null || fx.Comp == null) return;
            if (!perCell)
            {
                handles.Add(VfxPlayer.Play(fx, map, Position.ToVector3Shifted(), rotation, fxScale, level));
                return;
            }
            MapComponent_ManaCast clock = map.GetComponent<MapComponent_ManaCast>();
            for (int i = 0; i < cells.Count; i++)
            {
                Vector3 spot = cells[i].ToVector3Shifted();
                // After a load the wall is simply there; when it is cast it runs along its line.
                int wait = respawningAfterLoad || clock == null ? 0 : Mathf.RoundToInt(i * stagger * 60f);
                if (wait <= 0) handles.Add(VfxPlayer.Play(fx, map, spot, rotation, fxScale, level));
                else clock.After(wait, () => { if (Spawned && !ending) handles.Add(VfxPlayer.Play(fx, Map, spot, rotation, fxScale, level)); });
            }
        }

        protected override void Tick()
        {
            base.Tick();
            if (!Spawned) return;
            if (Find.TickManager.TicksGame >= endTick) { End(); return; }
            if (!this.IsHashIntervalTick(interval)) return;
            Burn();
            if (pull >= 1f) Pull();
        }

        private static ThingDef shove;
        private static readonly HashSet<Pawn> pulled = new HashSet<Pawn>();

        private void Pull()
        {
            Map map = Map;
            if (shove == null) shove = DefDatabase<ThingDef>.GetNamed("MO_SpellShove");
            pulled.Clear();
            for (int i = 0; i < cells.Count; i++)
            {
                if (!cells[i].InBounds(map)) continue;
                List<Thing> here = cells[i].GetThingList(map);
                for (int k = 0; k < here.Count; k++)
                    if (here[k] is Pawn p && p != caster && !p.Dead && !p.Downed) pulled.Add(p);
            }
            foreach (Pawn p in pulled)
            {
                Vector3 to = (Position - p.Position).ToVector3();
                if (to.magnitude < 1.5f) continue;
                SpellEffect_Knockback.Shove(null, p, to.normalized, Mathf.Min(pull, to.magnitude - 1f), 0f, shove);
            }
            pulled.Clear();
        }

        private static readonly List<Thing> standing = new List<Thing>();

        private void Burn()
        {
            Map map = Map;
            for (int i = 0; i < cells.Count; i++)
            {
                IntVec3 c = cells[i];
                if (!c.InBounds(map)) continue;
                if (extinguish) ManaCastUtility.PutOut(map, c);
                // It burns whoever stands in it, its caster too. Walls, crops and the stockpile under it are left alone:
                // spellfire is not the game's fire.
                if (damage > 0f)
                {
                    if (onHit == null && onHitHediff != null) onHit = new SpellOnHit { hediff = onHitHediff, severity = onHitSeverity };
                    ManaCastUtility.DamageCell(map, c, null, damageDef ?? DamageDefOf.Burn, damage, 0f, out float flesh, pawnsOnly: true, onHit: onHit, spare: caster, affinity: affinity);
                    if (leech > 0f && flesh > 0f && caster != null && !caster.Dead) SpellEffect_Strike.Mend(caster, flesh * leech);
                }
                if (hediff == null) continue;
                standing.Clear();
                standing.AddRange(c.GetThingList(map));
                for (int k = 0; k < standing.Count; k++)
                {
                    if (!(standing[k] is Pawn p) || p.Dead || !p.RaceProps.IsFlesh || (p == caster && !includeCaster) || !Lays(p) || AntiMagic.Refuses(p, hediff, caster)) continue;
                    HealthUtility.AdjustSeverity(p, hediff, severity);
                    // A hediff that runs out on a timer is kept up for as long as they stand in it (it would drop off and come back).
                    HediffComp_Disappears timer = p.health.hediffSet.GetFirstHediffOfDef(hediff)?.TryGetComp<HediffComp_Disappears>();
                    if (timer != null) timer.ticksToDisappear = Mathf.Max(timer.ticksToDisappear, timer.disappearsAfterTicks);
                }
                standing.Clear();
            }
        }

        private bool Lays(Pawn p)
        {
            if (!enemiesOnly && !alliesOnly) return true;
            bool enemy = caster != null ? p.HostileTo(caster) : p.HostileTo(Faction.OfPlayer);
            return enemiesOnly ? enemy : !enemy;
        }

        /// <summary>Lets the picture play its ending, and goes.</summary>
        public void End()
        {
            if (ending) return;
            ending = true;
            for (int i = 0; i < handles.Count; i++) handles[i].Release();
            handles.Clear();
            if (!Destroyed) Destroy();
        }

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            for (int i = 0; i < handles.Count; i++) handles[i].Release();
            handles.Clear();
            base.DeSpawn(mode);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref cells, "cells", LookMode.Value);
            Scribe_References.Look(ref caster, "caster");
            Scribe_Values.Look(ref endTick, "endTick");
            Scribe_Values.Look(ref interval, "interval", 30);
            Scribe_Values.Look(ref damage, "damage");
            Scribe_Defs.Look(ref damageDef, "damageDef");
            Scribe_Defs.Look(ref hediff, "hediff");
            Scribe_Values.Look(ref severity, "severity");
            Scribe_Values.Look(ref enemiesOnly, "enemiesOnly");
            Scribe_Values.Look(ref alliesOnly, "alliesOnly");
            Scribe_Values.Look(ref includeCaster, "includeCaster");
            Scribe_Values.Look(ref pull, "pull");
            Scribe_Defs.Look(ref fx, "fx");
            Scribe_Values.Look(ref perCell, "perCell");
            Scribe_Values.Look(ref stagger, "stagger");
            Scribe_Values.Look(ref fxScale, "fxScale", 1f);
            Scribe_Values.Look(ref level, "level", 1);
            Scribe_Values.Look(ref leech, "leech");
            Scribe_Values.Look(ref extinguish, "extinguish");
            Scribe_Values.Look(ref rotation, "rotation");
            Scribe_Defs.Look(ref onHitHediff, "onHitHediff");
            Scribe_Values.Look(ref onHitSeverity, "onHitSeverity", 1f);
            Scribe_Values.Look(ref affinity, "affinity");
            if (Scribe.mode == LoadSaveMode.PostLoadInit && cells == null) cells = new List<IntVec3>();
        }
    }

    /// <summary>
    /// A Thing a spell leaves on one cell: it lasts a time, shows the spell's
    /// looping effect for as long as it is there, and goes. What it does in
    /// between is up to its class (<see cref="CinderMine"/>) or its comps (the
    /// Hearthlight's glow and heat are the game's own comps, in its Def).
    /// </summary>
    public class SpellThing : ThingWithComps
    {
        public Pawn caster;
        /// <summary>Whose it is. Kept apart from the caster, who may be gone before it is.</summary>
        public Faction side;
        public int endTick;
        public VfxDef fx, burstFx;
        public float radius, damage;
        /// <summary>What its burst deals. Unset: Flame (an affinity variant's mine bursts in its own: Frostbite, Burn).</summary>
        public DamageDef damageDef;
        /// <summary>For a thing set off by someone coming near: how near, in cells. 0: on its own cell.</summary>
        public float trigger;
        public float fxScale = 1f;
        public int level = 1;
        /// <summary>Which way its picture faces (a picture made to face the aim).</summary>
        public float rotation;

        protected VfxHandle handle;

        /// <summary>
        /// Is this pawn an enemy of whoever left this thing. Asked of the side
        /// it was left for, so it stays true when the caster is dead or gone.
        /// </summary>
        public bool IsEnemy(Pawn p)
        {
            if (p == null) return false;
            if (side != null) return p.HostileTo(side);
            return caster != null ? p.HostileTo(caster) : p.HostileTo(Faction.OfPlayer);
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (fx != null && fx.Comp != null) handle = VfxPlayer.Play(fx, map, Position.ToVector3Shifted(), rotation, fxScale, level);
        }

        protected override void Tick()
        {
            base.Tick();
            if (Spawned && Find.TickManager.TicksGame >= endTick) Destroy();
        }

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            handle.Release();
            base.DeSpawn(mode);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref caster, "caster");
            Scribe_References.Look(ref side, "side");
            Scribe_Values.Look(ref trigger, "trigger");
            Scribe_Values.Look(ref endTick, "endTick");
            Scribe_Defs.Look(ref fx, "fx");
            Scribe_Defs.Look(ref burstFx, "burstFx");
            Scribe_Values.Look(ref radius, "radius");
            Scribe_Values.Look(ref damage, "damage");
            Scribe_Defs.Look(ref damageDef, "damageDef");
            Scribe_Values.Look(ref fxScale, "fxScale", 1f);
            Scribe_Values.Look(ref level, "level", 1);
        }
    }

    /// <summary>
    /// A rune on the ground that bursts when an enemy of its caster comes
    /// within <see cref="SpellThing.trigger"/> cells of it and can be seen
    /// from it (a wall or a shut door hides a mine). It is live a second
    /// after it is written, so it cannot go off under the feet of whoever it
    /// was thrown at before they have taken a step.
    ///
    /// It looks every tick: a mine that looked now and then, and only at its
    /// own cell, was walked past by nearly everything (found in the first
    /// game it was tried in).
    /// </summary>
    public class CinderMine : SpellThing
    {
        private int armedTick = -1;
        private const int ArmTicks = 60;
        private const float MaxTrigger = 4.9f;

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (!respawningAfterLoad) armedTick = Find.TickManager.TicksGame + ArmTicks;
        }

        protected override void Tick()
        {
            base.Tick();
            if (!Spawned || Find.TickManager.TicksGame < armedTick) return;
            Map map = Map;
            IntVec3 at = Position;
            // The radial pattern starts with the cell itself: one cell when there is no trigger radius.
            int count = trigger > 0f ? GenRadial.NumCellsInRadius(Mathf.Min(trigger, MaxTrigger)) : 1;
            for (int k = 0; k < count; k++)
            {
                IntVec3 c = at + GenRadial.RadialPattern[k];
                if (!c.InBounds(map)) continue;
                List<Thing> here = c.GetThingList(map);
                for (int i = 0; i < here.Count; i++)
                {
                    if (!(here[i] is Pawn p) || !SetOffBy(p)) continue;
                    // Asked last: it costs the most, and most ticks nobody is there to ask about.
                    if (k > 0 && !GenSight.LineOfSight(at, c, map, true)) break;
                    Burst();
                    return;
                }
            }
        }

        /// <summary>Enemies of whoever wrote it. Its own side, neutral visitors and calm animals walk over it.</summary>
        private bool SetOffBy(Pawn p)
        {
            return !p.Dead && !p.Downed && IsEnemy(p);
        }

        private void Burst()
        {
            Map map = Map;
            IntVec3 c = Position;
            if (burstFx != null) VfxPlayer.Play(burstFx, map, c.ToVector3Shifted(), 0f, fxScale * 0.75f, level);
            // No burst picture of its own: the mine's waiting loop ends with its outro, which is the boom.
            if (burstFx == null) handle.Release(); else handle.Stop();
            Destroy();
            // No falloff: what sets it off is rarely standing on it.
            SpellHarm.Blasting(caster, map, c.ToVector3Shifted(), Mathf.Max(0.9f, radius));
            GenExplosion.DoExplosion(c, map, Mathf.Max(0.9f, radius), damageDef ?? DamageDefOf.Flame, caster, Mathf.Max(1, Mathf.RoundToInt(damage)),
                explosionSound: ManaCastUtility.ExplosionSound(damageDef ?? DamageDefOf.Flame),
                damageFalloff: false, doVisualEffects: false, screenShakeFactor: 0f);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref armedTick, "armedTick", -1);
        }
    }

    /// <summary>
    /// Something for the game's fire to burn where the ground offers nothing
    /// (<see cref="ManaCastUtility.LightFire"/>). It has no picture: what
    /// shows is the fire on it. It is used up after its time, and goes at
    /// once when its fire has been beaten out or snuffed, so the cell does
    /// not stay ready to catch again.
    /// </summary>
    public class Kindling : SpellThing
    {
        protected override void Tick()
        {
            base.Tick();
            if (Spawned && this.IsHashIntervalTick(30) && Position.GetFirstThing<Fire>(Map) == null) Destroy();
        }
    }

    /// <summary>
    /// A SPIRIT: called to a spot by a spell (<see cref="SpellEffect_Spirit"/>),
    /// it stays there for its time and fights for its summoner.
    ///
    /// To the game it is a BUILDING, the kind a turret is: it has hit points,
    /// it belongs to its summoner's faction, and it is an attack target. So
    /// their enemies go for it as they go for a turret: they shoot it, hack at
    /// it, bomb it, and can destroy it. Destroyed, it goes in a burst and
    /// leaves nothing: no body, no rubble. Everything else a building would
    /// bring is switched off in its Def (it is no edifice, so it blocks
    /// nothing and is walked through; nobody repairs it or claims it; fire
    /// does not hurt a spirit of fire, its own fireballs included). It has no
    /// graphic of the game's: what shows is its looping effect.
    ///
    /// It looks round three times a second for the nearest enemy within
    /// <see cref="detect"/> cells that it can see, and throws its spell at
    /// them (<see cref="SpellRun.Throw"/>), then waits <see cref="interval"/>.
    /// Two things make it worth having beside you:
    ///   it LEADS a walking target, aiming where they will be when the spell
    ///   lands, as a player has to;
    ///   it HOLDS ITS FIRE when the burst would catch someone who is not its
    ///   enemy (its summoner's people, their animals, guests, prisoners).
    /// </summary>
    public class Spirit : Building, IAttackTarget
    {
        /// <summary>The widest a spirit senses, whatever its level: the game draws no ring wider.</summary>
        public const float MaxDetect = 50f;
        private const int LookEvery = 20, ArriveTicks = 60;

        public Pawn caster;
        public int endTick;
        /// <summary>What shows it while it is there, and what shows it being destroyed.</summary>
        public VfxDef fx, deathFx;
        public float fxScale = 1f;
        public int level = 1;
        public float potency = 1f;
        public float damage = 1f;
        public SpellDef casts;
        public float detect;
        /// <summary>A healer: it throws its spell at wounded allies instead of at enemies.</summary>
        public bool allies;
        /// <summary>How much more enemies want to attack it than anyone else (a golem that draws them onto itself). 1: as anyone.</summary>
        public float threat = 1f;
        public int interval = 180;

        private VfxHandle handle;
        private int nextShot, nextLook;
        // Read off the spell it throws, once: how wide it bursts and how fast it flies.
        private float burst = -1f, speed;
        private LocalTargetInfo aimingAt = LocalTargetInfo.Invalid;

        // ── What makes it attackable ─────────────────────────────────────────

        Thing IAttackTarget.Thing => this;
        public LocalTargetInfo TargetCurrentlyAimingAt => aimingAt;
        public float TargetPriorityFactor => threat;
        public bool ThreatDisabled(IAttackTargetSearcher disabledFor) => false;

        /// <summary>Is this pawn an enemy of the side it fights for. Its faction, so it stays true when its summoner is dead.</summary>
        public bool IsEnemy(Pawn p)
        {
            if (p == null) return false;
            if (Faction != null) return p.HostileTo(Faction);
            return caster != null && p.HostileTo(caster);
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (fx != null && fx.Comp != null) handle = VfxPlayer.Play(fx, map, Position.ToVector3Shifted(), 0f, fxScale, level);
            if (!respawningAfterLoad) nextShot = Find.TickManager.TicksGame + ArriveTicks;
        }

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            handle.Release();
            base.DeSpawn(mode);
        }

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            // Destroyed, not dismissed: it goes in a burst, and its picture is cut instead of winding down.
            if (mode == DestroyMode.KillFinalize && Spawned)
            {
                if (deathFx != null && deathFx.Comp != null) VfxPlayer.Play(deathFx, Map, Position.ToVector3Shifted(), 0f, fxScale * 0.7f, level);
                handle.Stop();
            }
            base.Destroy(mode);
        }

        protected override void Tick()
        {
            base.Tick();
            if (!Spawned) return;
            int now = Find.TickManager.TicksGame;
            if (now >= endTick) { Destroy(); return; }          // its time is up: it leaves as it came
            if (casts?.cast == null || now < nextShot || now < nextLook) return;
            nextLook = now + LookEvery;
            if (!FindTarget(out Pawn target, out IntVec3 aim)) { aimingAt = LocalTargetInfo.Invalid; return; }
            aimingAt = target;
            var run = new SpellRun
            {
                caster = caster,
                spell = casts,
                level = level,
                potency = potency,
                damage = damage,
                target = allies ? new LocalTargetInfo(target) : new LocalTargetInfo(aim),
                source = this,
            };
            if (run.Throw()) nextShot = now + interval;
        }

        private bool FindTarget(out Pawn target, out IntVec3 aim)
        {
            if (burst < 0f)
                SpiritAim.Read(new SpellContext { caster = caster, spell = casts, level = level, potency = potency, damage = damage, map = Map }, out burst, out speed);
            return SpiritAim.Find(Map, Position, IsEnemy, detect, allies, burst, speed, out target, out aim);
        }

        // Selected (the game lets it be clicked, to see what it has left): the ground it watches.
        public override void DrawExtraSelectionOverlays()
        {
            base.DrawExtraSelectionOverlays();
            if (detect > 0f) GenDraw.DrawRadiusRing(Position, Mathf.Min(detect, MaxDetect));
        }

        public override string GetInspectString()
        {
            string text = base.GetInspectString();
            int left = endTick - Find.TickManager.TicksGame;
            if (left <= 0) return text;
            string time = "MO_Spirit_TimeLeft".Translate(left.ToStringSecondsFromTicks().Named("TIME"));
            return text.NullOrEmpty() ? time : text + "\n" + time;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref caster, "caster");
            Scribe_Values.Look(ref endTick, "endTick");
            Scribe_Defs.Look(ref fx, "fx");
            Scribe_Defs.Look(ref deathFx, "deathFx");
            Scribe_Values.Look(ref fxScale, "fxScale", 1f);
            Scribe_Values.Look(ref level, "level", 1);
            Scribe_Values.Look(ref potency, "potency", 1f);
            Scribe_Values.Look(ref damage, "damage", 1f);
            Scribe_Defs.Look(ref casts, "casts");
            Scribe_Values.Look(ref detect, "detect");
            Scribe_Values.Look(ref allies, "allies");
            Scribe_Values.Look(ref threat, "threat", 1f);
            Scribe_Values.Look(ref interval, "interval", 180);
            Scribe_Values.Look(ref nextShot, "nextShot");
        }
    }

    /// <summary>
    /// What carries a caster through the air (a leap) or along the ground (a
    /// dash): the game's own pawn flyer, which holds the pawn while they
    /// travel, puts them down drafted as they were and gives them their
    /// orders back. This one tells its spell when they land, and carries the
    /// picture of the flight.
    ///
    /// The spell itself is not saved (no run is): a flight caught in a save
    /// lands as any jump does, without what the spell would have done there.
    /// </summary>
    public class SpellFlyer : PawnFlyer
    {
        private SpellRun run;
        private string id;

        /// <summary>
        /// Takes the caster off their feet toward a cell. With a run and a
        /// step, that step's effect is played on the flyer and its moment is
        /// fired where they land.
        /// </summary>
        public static void Throw(ThingDef def, Pawn pawn, IntVec3 dest, SpellRun run, string step)
        {
            if (def == null || pawn == null || !pawn.Spawned || pawn.Dead || pawn.Downed) return;
            Map map = pawn.Map;
            if (!JumpUtility.ValidJumpTarget(pawn, map, dest) || dest == pawn.Position) return;
            Vector3 way = dest.ToVector3Shifted() - pawn.DrawPos;
            way.y = 0f;
            // Asked BEFORE the pawn is taken off the map: once a flyer is made they are inside it, and a flyer
            // that is not put on the map takes them with it.
            if (!typeof(PawnFlyer).IsAssignableFrom(def.thingClass)) return;
            PawnFlyer flyer = PawnFlyer.MakeFlyer(def, pawn, dest, null, null);
            if (flyer == null) return;
            if (flyer is SpellFlyer mine)
            {
                mine.run = run;
                mine.id = step;
            }
            GenSpawn.Spawn(flyer, dest, map);
            VfxDef fx = run != null && step != null ? run.spell.StepFx(step) : null;
            if (fx != null) VfxPlayer.PlayAttached(fx, flyer, way.sqrMagnitude > 0.0001f ? way.AngleFlat() : 0f, run.VisualScale, run.level);
        }

        // Its pawn destroyed in the air: the game's own flyer throws on every frame it is drawn, so it goes at once.
        public override Vector3 DrawPos => FlyingThing == null ? Position.ToVector3Shifted() : base.DrawPos;

        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (FlyingThing != null) base.DynamicDrawPhaseAt(phase, drawLoc, flip);
        }

        protected override void TickInterval(int delta)
        {
            if (FlyingThing == null) { Destroy(); return; }
            base.TickInterval(delta);
        }

        protected override void RespawnPawn()
        {
            Pawn pawn = FlyingPawn;
            // Its pawn was destroyed in the air (a test, another mod): nothing to set down, and the game's own landing would throw.
            if (pawn == null || pawn.Destroyed) return;      // the game's flyer goes away by itself after this
            Vector3 at = FlyingThing != null ? DestinationPos : Position.ToVector3Shifted();
            at.y = 0f;
            base.RespawnPawn();
            // The landing: the moment everything the spell does there hangs on.
            if (run != null && id != null) run.Fire(id, new SpellMoment { pos = at, thing = pawn });
        }
    }

    /// <summary>A flyer that never leaves the ground: a dash. The pawn keeps their shadow under their feet.</summary>
    public class DashFlyerWorker : PawnFlyerWorker
    {
        public DashFlyerWorker(PawnFlyerProperties properties) : base(properties) { }

        public override float GetHeight(float t) => 0f;
    }

    /// <summary>
    /// What is left where someone under a rebirth ward died
    /// (<see cref="HediffComp_Rebirth"/>): it plays the spell's picture, takes
    /// their body off the ground and into itself (they have burned away), and
    /// when the picture reaches the moment they are back, raises them there:
    /// alive, whole, the ward spent.
    ///
    /// The body is HELD here, not hidden: a held thing is saved with its
    /// holder, so a game saved in these two seconds loads with the mage still
    /// about to rise. And whatever goes wrong, a body is never lost with this
    /// thing: it is put back on the ground.
    /// </summary>
    public class RebirthEmbers : SpellThing, IThingHolder
    {
        /// <summary>The ward that brought this about: taken off them when they rise. It answers once.</summary>
        public HediffDef ward;
        public int riseTick;
        /// <summary>What was in their hand: it fell beside them when they died, and goes back.</summary>
        public ThingWithComps weapon;
        public bool drafted;

        // Lying on the ground until this has taken it in, the tick after the death.
        private Corpse body;
        private bool selected;
        private ThingOwner<Thing> held;

        public RebirthEmbers()
        {
            held = new ThingOwner<Thing>(this, oneStackOnly: true);
        }

        public ThingOwner GetDirectlyHeldThings() => held;

        public void GetChildHolders(List<IThingHolder> outChildren)
        {
            ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, GetDirectlyHeldThings());
        }

        /// <summary>The body it will take. Not taken at once: this is called while the game is still in the middle of the death.</summary>
        public void Await(Corpse corpse)
        {
            body = corpse;
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            // Loaded in the middle of it: they still rise on time, without the picture starting over at the death.
            VfxDef picture = fx;
            if (respawningAfterLoad) fx = null;
            base.SpawnSetup(map, respawningAfterLoad);
            fx = picture;
        }

        protected override void Tick()
        {
            base.Tick();
            if (!Spawned) return;
            if (body != null) TakeIn();
            if (Find.TickManager.TicksGame >= riseTick) Rise();
        }

        private void TakeIn()
        {
            Corpse corpse = body;
            body = null;
            if (corpse.Destroyed || !corpse.Spawned || corpse.Map != Map) return;       // gone already: nobody rises
            selected = Find.Selector.IsSelected(corpse);
            corpse.DeSpawn();
            if (!held.TryAdd(corpse, false)) GenPlace.TryPlaceThing(corpse, Position, Map, ThingPlaceMode.Near);
        }

        private void Rise()
        {
            Map map = Map;
            IntVec3 at = Position;
            Pawn pawn = held.Count > 0 ? (held[0] as Corpse)?.InnerPawn : null;
            bool rose = false;
            if (pawn != null && pawn.Dead && !pawn.Discarded)
            {
                // Whatever killed them may have left the ground burning: they do not rise into it.
                List<Thing> here = at.GetThingList(map);
                for (int i = here.Count - 1; i >= 0; i--)
                    if (here[i] is Fire fire && !fire.Destroyed) fire.Destroy();
                // The game's own resurrection: it ends the corpse, puts them where it was (here), heals every wound,
                // gives back what was lost, takes the taint of death off what they wear and the grief off the others.
                try { rose = ResurrectionUtility.TryResurrect(pawn, new ResurrectionParams()); }
                catch (Exception e) { Log.Error($"{ManaOdysseyMod.LogPrefix} rebirth of {pawn.LabelShort}: {e}"); }
            }
            if (rose)
            {
                try { Welcome(pawn, map, at); }
                catch (Exception e) { Log.Error($"{ManaOdysseyMod.LogPrefix} after the rebirth of {pawn.LabelShort}: {e}"); }
            }
            if (!Destroyed) Destroy();
        }

        private void Welcome(Pawn pawn, Map map, IntVec3 at)
        {
            Hediff spent = ward != null ? pawn.health.hediffSet.GetFirstHediffOfDef(ward) : null;
            if (spent != null) pawn.health.RemoveHediff(spent);
            if (weapon != null && !weapon.Destroyed && weapon.Spawned && weapon.Map == map && weapon.Position.InHorDistOf(at, 4f)
                && pawn.equipment != null && pawn.equipment.Primary == null)
            {
                weapon.DeSpawn();
                weapon.SetForbidden(false, false);
                pawn.equipment.AddEquipment(weapon);
            }
            // They died in a fight: they do not get up and go back to hauling.
            if (drafted && pawn.drafter != null && pawn.IsColonistPlayerControlled) pawn.drafter.Drafted = true;
            if (selected) Find.Selector.Select(pawn, false, false);
            Messages.Message("MO_Rebirth_Rose".Translate(pawn.LabelShort.Named("PAWN")), pawn, MessageTypeDefOf.PositiveEvent);
        }

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            Map map = Map;
            IntVec3 at = Position;
            base.DeSpawn(mode);
            if (held != null && held.Count > 0) held.TryDropAll(at, map, ThingPlaceMode.Near);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Deep.Look(ref held, "held", this);
            Scribe_References.Look(ref body, "body");
            Scribe_References.Look(ref weapon, "weapon");
            Scribe_Defs.Look(ref ward, "ward");
            Scribe_Values.Look(ref riseTick, "riseTick");
            Scribe_Values.Look(ref drafted, "drafted");
            if (Scribe.mode == LoadSaveMode.PostLoadInit && held == null) held = new ThingOwner<Thing>(this, oneStackOnly: true);
        }
    }

    public class HediffCompProperties_Rebirth : HediffCompProperties
    {
        /// <summary>What plays where they died: the death, then the return.</summary>
        public VfxDef fx;
        /// <summary>Seconds into it at which they are back.</summary>
        public float riseAt = 1.7f;
        /// <summary>The thing that holds the body meanwhile: a <see cref="RebirthEmbers"/>.</summary>
        public ThingDef embers;

        public HediffCompProperties_Rebirth()
        {
            compClass = typeof(HediffComp_Rebirth);
        }

        public override IEnumerable<string> ConfigErrors(HediffDef parentDef)
        {
            foreach (string e in base.ConfigErrors(parentDef)) yield return e;
            if (embers == null) yield return "HediffCompProperties_Rebirth has no <embers>";
            else if (!typeof(RebirthEmbers).IsAssignableFrom(embers.thingClass)) yield return $"HediffCompProperties_Rebirth: {embers.defName} is not a RebirthEmbers";
        }
    }

    /// <summary>
    /// A WARD AGAINST DEATH, for as long as the hediff lasts: if its pawn dies
    /// meanwhile they come back, once, whole. The pawn does die: the game is
    /// told, the body falls. This answers the death the moment it is
    /// announced by leaving a <see cref="RebirthEmbers"/> where the body lies,
    /// which does the rest in time with the spell's picture.
    ///
    /// Only where there is a body on a map to burn and rise from: not in a
    /// caravan, not in a pod.
    /// </summary>
    public class HediffComp_Rebirth : HediffComp
    {
        public int level = 1;
        public float scale = 1f;
        // Read every tick while they live: when the death is announced the weapon is already on the ground and the draft is gone.
        private ThingWithComps weapon;
        private bool drafted;

        private HediffCompProperties_Rebirth Props => (HediffCompProperties_Rebirth)props;

        public override void CompPostTick(ref float severityAdjustment) => Remember();

        public override void CompPostTickInterval(ref float severityAdjustment, int delta) => Remember();

        private void Remember()
        {
            Pawn pawn = Pawn;
            if (pawn == null || pawn.Dead) return;
            weapon = pawn.equipment?.Primary;
            drafted = pawn.Drafted;
        }

        public override void Notify_PawnDied(DamageInfo? dinfo, Hediff culprit = null)
        {
            Pawn pawn = Pawn;
            Corpse corpse = pawn?.Corpse;
            if (corpse == null || corpse.Destroyed || !corpse.Spawned || Props.embers == null) return;
            if (!(ThingMaker.MakeThing(Props.embers) is RebirthEmbers embers)) return;
            embers.caster = pawn;
            embers.side = pawn.Faction;
            embers.fx = Props.fx;
            embers.fxScale = scale;
            embers.level = level;
            embers.ward = parent.def;
            embers.riseTick = Find.TickManager.TicksGame + Mathf.Max(1, Mathf.RoundToInt(Props.riseAt * 60f));
            embers.endTick = embers.riseTick + 600;       // a net: it ends itself when they rise
            embers.weapon = weapon;
            embers.drafted = drafted;
            embers.Await(corpse);
            GenSpawn.Spawn(embers, corpse.Position, corpse.Map);
        }

        public override void CompExposeData()
        {
            Scribe_Values.Look(ref level, "moRebirthLevel", 1);
            Scribe_Values.Look(ref scale, "moRebirthScale", 1f);
        }
    }

    public class HediffCompProperties_SpellFx : HediffCompProperties
    {
        public VfxDef fx;

        public HediffCompProperties_SpellFx()
        {
            compClass = typeof(HediffComp_SpellFx);
        }
    }

    /// <summary>
    /// Keeps a looping effect on a pawn for as long as they carry the hediff:
    /// a cloak of flame, a burning brand. Started again after a load, or when
    /// the pawn comes back onto a map. Never on a creature: people only.
    /// </summary>
    public class HediffComp_SpellFx : HediffComp
    {
        public int level = 1;
        public float scale = 1f;
        /// <summary>Its own picture instead of its Def's (a Spellforge aura wears its look's).</summary>
        public VfxDef fx;
        private VfxHandle handle;

        private HediffCompProperties_SpellFx Props => (HediffCompProperties_SpellFx)props;

        public override void CompPostTick(ref float severityAdjustment) => Ensure();

        public override void CompPostTickInterval(ref float severityAdjustment, int delta) => Ensure();

        private void Ensure()
        {
            Pawn pawn = Pawn;
            VfxDef shown = fx ?? Props.fx;
            // Not on a creature (2026-11-16, the user: Isekai creatures' "auras really looks bad on their size"): an aura is
            // drawn for a person's body; the hediff does its work without it.
            if (pawn == null || !pawn.Spawned || shown == null || !pawn.RaceProps.Humanlike) return;
            if (handle.Alive && !pawn.IsHashIntervalTick(15)) return;
            if (!Newest(pawn)) { if (handle.Alive) handle.Release(); return; }
            if (handle.Alive) return;
            handle = VfxPlayer.PlayAttached(shown, pawn, 0f, scale, level);
            // Heard the first time only (the buff landing): shown again from under another aura, or after a load, it is silent.
            if (sounded) handle.Silence();
            sounded = true;
        }

        private bool sounded;

        /// <summary>
        /// One looping picture a pawn, the newest; the others wait under it and come back when it ends. Buffs laid one
        /// over another piled their auras and lights into a white blot (the user, 2026-11-07).
        /// </summary>
        private bool Newest(Pawn pawn)
        {
            List<Hediff> all = pawn.health.hediffSet.hediffs;
            for (int i = 0; i < all.Count; i++)
            {
                if (!(all[i] is HediffWithComps h) || h == parent) continue;
                if (h.ageTicks > parent.ageTicks || (h.ageTicks == parent.ageTicks && h.loadID < parent.loadID)) continue;
                HediffComp_SpellFx other = h.TryGetComp<HediffComp_SpellFx>();
                if (other != null && (other.fx ?? other.Props.fx) != null) return false;
            }
            return true;
        }

        public override void CompPostPostRemoved()
        {
            handle.Release();
        }

        public override void Notify_PawnDied(DamageInfo? dinfo, Hediff culprit = null)
        {
            handle.Release();
        }

        public override void CompExposeData()
        {
            Scribe_Values.Look(ref level, "moFxLevel", 1);
            Scribe_Values.Look(ref scale, "moFxScale", 1f);
            Scribe_Defs.Look(ref fx, "moFx");
            Scribe_Values.Look(ref sounded, "moFxSounded");
        }
    }

    public class HediffCompProperties_Brand : HediffCompProperties
    {
        public float damage = 4f;
        public float chance = 0.6f;
        public DamageDef damageDef;
        public SpellOnHit onHit;

        public HediffCompProperties_Brand()
        {
            compClass = typeof(HediffComp_Brand);
        }
    }

    /// <summary>
    /// The pawn's attacks burn. FIRST PASS: the burn is dealt when the attack is
    /// made (the game tells a hediff when its pawn uses a verb, not when the
    /// blow lands), so it does not wait for a bullet and a miss burns too.
    /// </summary>
    public class HediffComp_Brand : HediffComp
    {
        private HediffCompProperties_Brand Props => (HediffCompProperties_Brand)props;

        public override void Notify_PawnUsedVerb(Verb verb, LocalTargetInfo target)
        {
            Pawn pawn = Pawn;
            if (pawn == null || !pawn.Spawned || verb == null || !verb.verbProps.violent) return;
            if (!(target.Thing is Thing victim) || victim == pawn || !victim.Spawned || victim.Map != pawn.Map) return;
            if (!Rand.Chance(Props.chance)) return;
            DamageWorker.DamageResult r;
            using (SpellHarm.Begin()) r = victim.TakeDamage(new DamageInfo(Props.damageDef ?? DamageDefOf.Flame, Props.damage, 0f, -1f, pawn));
            Props.onHit?.Apply(victim, r != null ? r.totalDamageDealt : 0f);
        }
    }

    public class HediffCompProperties_Retaliate : HediffCompProperties
    {
        public float damage = 6f;
        public DamageDef damageDef;
        public SpellOnHit onHit;
        /// <summary>Cells the attacker is thrown back along the ground (a mantle of wind).</summary>
        public float knockback;

        public HediffCompProperties_Retaliate()
        {
            compClass = typeof(HediffComp_Retaliate);
        }
    }

    /// <summary>Whoever strikes the pawn in melee is burned for it.</summary>
    public class HediffComp_Retaliate : HediffComp
    {
        private HediffCompProperties_Retaliate Props => (HediffCompProperties_Retaliate)props;
        // Two cloaked fighters would otherwise burn each other back and forth for ever inside one blow.
        private static bool answering;

        public override void Notify_PawnPostApplyDamage(DamageInfo dinfo, float totalDamageDealt)
        {
            Pawn pawn = Pawn;
            if (answering || pawn == null || !pawn.Spawned || !(dinfo.Instigator is Pawn attacker) || attacker == pawn || !attacker.Spawned) return;
            if (dinfo.Def == null || dinfo.Def.isRanged || dinfo.Def.isExplosive) return;
            if (!attacker.Position.AdjacentTo8WayOrInside(pawn.Position)) return;
            answering = true;
            try
            {
                DamageWorker.DamageResult r = null;
                if (Props.damage > 0f) using (SpellHarm.Begin()) r = attacker.TakeDamage(new DamageInfo(Props.damageDef ?? DamageDefOf.Flame, Props.damage, 0f, -1f, pawn));
                Props.onHit?.Apply(attacker, r != null ? r.totalDamageDealt : 0f);
                if (Props.knockback > 0f)
                {
                    // A tick later: the attacker is still in the middle of their own blow.
                    Vector3 away = (attacker.Position - pawn.Position).ToVector3();
                    if (away.sqrMagnitude < 0.01f) away = pawn.Rotation.FacingCell.ToVector3();
                    Vector3 dir = away.normalized;
                    float far = Props.knockback / Mathf.Max(1f, attacker.BodySize);
                    Pawn who = attacker;
                    pawn.Map.GetComponent<MapComponent_ManaCast>()?.After(1, () => SpellEffect_Knockback.Shove(null, who, dir, far, 0f, SpellEffect_Knockback.ShoveFlyer));
                }
            }
            finally { answering = false; }
        }
    }

    public class HediffCompProperties_ManaBlade : HediffCompProperties
    {
        public HediffCompProperties_ManaBlade() { compClass = typeof(HediffComp_ManaBlade); }
    }

    /// <summary>
    /// Keeps a SUMMONED WEAPON (<see cref="SpellEffect_SummonWeapon"/>). The
    /// weapon is an ordinary thing of the game and knows nothing of this: it
    /// is this hediff, on whoever summoned it, that watches it. As long as
    /// the hediff lasts and the weapon is in their hand, it is theirs. Let
    /// go of, lost or outlasted, it is destroyed wherever it is, and what
    /// they had put away to hold it comes back to their hand.
    /// </summary>
    public class HediffComp_ManaBlade : HediffComp
    {
        public Thing blade;
        public Thing stowed;
        private int nextLook;

        public override void CompPostTick(ref float severityAdjustment) => Watch();
        public override void CompPostTickInterval(ref float severityAdjustment, int delta) => Watch();

        // It is not removed from here (a hediff does not take itself away in the middle of its own tick): its
        // time is run out, and the game removes it as it would have.
        private void Watch()
        {
            int now = Find.TickManager.TicksGame;
            if (now < nextLook) return;
            nextLook = now + 30;
            Pawn pawn = Pawn;
            if (blade != null && !blade.Destroyed && pawn?.equipment != null && pawn.equipment.Primary == blade) return;
            HediffComp_Disappears gone = parent.TryGetComp<HediffComp_Disappears>();
            if (gone != null) gone.ticksToDisappear = 0;
        }

        public override void CompPostPostRemoved()
        {
            Pawn pawn = Pawn;
            Unmake(pawn);
            if (pawn == null || pawn.Dead || pawn.equipment == null || pawn.inventory == null) return;
            if (stowed is ThingWithComps back && !back.Destroyed && pawn.equipment.Primary == null && pawn.inventory.innerContainer.Contains(back))
            {
                pawn.inventory.innerContainer.Remove(back);
                pawn.equipment.AddEquipment(back);
            }
            stowed = null;
        }

        // Dead, they have already dropped it: it does not stay on the ground for someone else.
        public override void Notify_PawnDied(DamageInfo? dinfo, Hediff culprit = null) => Unmake(Pawn);

        private void Unmake(Pawn pawn)
        {
            Thing gone = blade;
            blade = null;
            if (gone == null || gone.Destroyed) return;
            if (pawn?.equipment != null && pawn.equipment.Primary == gone) pawn.equipment.DestroyEquipment((ThingWithComps)gone);
            else gone.Destroy();
        }

        public override void CompExposeData()
        {
            Scribe_References.Look(ref blade, "moBlade");
            Scribe_References.Look(ref stowed, "moStowed");
        }
    }

    public class HediffCompProperties_ManaUnbound : HediffCompProperties
    {
        /// <summary>What is left on them when it ends: the price.</summary>
        public HediffDef after;
        /// <summary>Seconds the price lasts. Needs a Disappears comp on it.</summary>
        public float seconds = 30f;

        public HediffCompProperties_ManaUnbound() { compClass = typeof(HediffComp_ManaUnbound); }
    }

    /// <summary>
    /// MANA UNBOUND. While this hediff is on a mage their spells cost nothing
    /// and do not wait (<see cref="ManaCastUtility.Waived"/> looks for it).
    /// It fills their mana as it begins, and when it ends, however it ends,
    /// their mana is empty and they are left with what its Def names: spent.
    /// </summary>
    public class HediffComp_ManaUnbound : HediffComp
    {
        private HediffCompProperties_ManaUnbound Props => (HediffCompProperties_ManaUnbound)props;

        public override void CompPostMake()
        {
            CompManaCast pool = Pawn?.TryGetComp<CompManaCast>();
            if (pool != null) pool.SetMana(pool.MaxMana);
        }

        public override void CompPostPostRemoved()
        {
            Pawn pawn = Pawn;
            if (pawn == null || pawn.Dead || pawn.health == null) return;
            pawn.TryGetComp<CompManaCast>()?.SetMana(0f);
            if (Props.after == null) return;
            Hediff price = pawn.health.GetOrAddHediff(Props.after);
            HediffComp_Disappears gone = price.TryGetComp<HediffComp_Disappears>();
            if (gone != null)
            {
                gone.disappearsAfterTicks = Mathf.Max(60, Mathf.RoundToInt(Props.seconds * 60f * Core.MagicStatDefOf.Of(pawn, Core.MagicStatDefOf.MO_SpellPrice)));
                gone.ticksToDisappear = gone.disappearsAfterTicks;
            }
        }
    }
}
