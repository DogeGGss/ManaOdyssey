using System;
using System.Collections.Generic;
using ManaOdyssey.Vfx;
using ManaOdyssey.Vfx.Core;
using RimWorld;
using UnityEngine;
using Verse;

namespace ManaOdyssey
{
    /// <summary>A moment of a spell: when one of its steps arrives, lands or is let go, and where.</summary>
    public sealed class SpellMoment
    {
        public Vector3 pos;
        /// <summary>What a flight ran into, if anything.</summary>
        public Thing thing;
        /// <summary>True when this is where a flight ended: its <see cref="thing"/> is then all it hit, even if that is nothing.</summary>
        public bool flight;
    }

    /// <summary>
    /// One cast of a spell with rules: the cast time, then everything the spell
    /// shows and does, each thing at its moment.
    ///
    /// A spell's steps hang on each other (this one starts <c>after</c> that
    /// one). <see cref="SpellCaster"/> works the whole timeline out ahead,
    /// which is right for a preview. Here it cannot be known ahead: a bolt
    /// stops at whatever it hits, a held spell ends when the player says so.
    /// So a run is driven by its moments. When a step's moment comes (it
    /// arrives, it is let go, its mark is reached) the steps that wait on it
    /// start, and the effects that happen on it happen, at the place it
    /// happened.
    ///
    /// Three phases:
    ///   casting   the circle is on the ground and the caster stands in it.
    ///             Interrupt it now and nothing happens (<see cref="Cancel"/>)
    ///   let go    <see cref="Release"/>: the spell is cast. From here it runs
    ///             on its own: a fireball in flight no longer needs its caster
    ///   held      only for a held spell: it goes on until <see cref="EndHold"/>
    ///
    /// Game time throughout: every delay is counted in ticks, on the map's
    /// Mana Cast clock. Nothing of a run is saved: a spell lasts seconds.
    /// What a spell leaves behind (a wall of fire, a mine) is a Thing, and is.
    /// </summary>
    public sealed class SpellRun : SpellContext
    {
        /// <summary>What the player aimed at. For a Line, where it starts.</summary>
        public LocalTargetInfo target;
        /// <summary>Where a Line ends.</summary>
        public IntVec3 lineEnd = IntVec3.Invalid;

        /// <summary>Where "the target" is for the spell's steps. Read again when the spell is let go.</summary>
        public Vector3 targetPos;
        public Thing targetThing;
        /// <summary>Where a held spell is aimed now. Steering moves it.</summary>
        public Vector3 aimPos;
        public float aimAngle;

        public int startTick;
        public int castTicks;
        public float castSeconds;
        /// <summary>
        /// The circle that has been on the caster since the player began to aim
        /// (<see cref="CompManaCast.Prepare"/>), if there is one: the cast goes
        /// on with it instead of drawing a second.
        /// </summary>
        public VfxHandle prepared;
        // When the circle lets go, in seconds of its own age. castSeconds, unless it was already up.
        private double castRelease;
        // How fast the circle plays until then: the spell's own cast time over this caster's.
        private double castRate = 1.0;
        public int holdEndTick;
        private int nextManaTick;       // when a held spell next takes its mana
        public bool cancelled, released, holding;

        /// <summary>
        /// For a spell THROWN by something a spell left behind (a spirit)
        /// instead of cast by a pawn in a circle: the thing it comes from.
        /// The caster is then only whose spell it is, and may be gone.
        /// See <see cref="Throw"/>.
        /// </summary>
        public Thing source;
        /// <summary>A spell happening a second time (an Echo): it does not echo again.</summary>
        public bool echo;
        /// <summary>Where the spell comes out of: the caster, or the thing throwing it for them.</summary>
        public Thing Body => source ?? caster;

        private MapComponent_ManaCast clock;
        private Vector3 origin, across, aimDir = new Vector3(0f, 0f, 1f);
        /// <summary>The way the cast was aimed (north for a spell on the caster).</summary>
        public Vector3 AimDir => aimDir;
        private readonly HashSet<int> started = new HashSet<int>();
        private readonly HashSet<string> owned = new HashSet<string>();
        private readonly HashSet<string> fired = new HashSet<string>();
        // Effects playing before the spell is let go: gone if the cast is interrupted.
        private readonly List<VfxHandle> early = new List<VfxHandle>();
        // Looping steps that last as long as the spell is held, with their step.
        private readonly List<KeyValuePair<int, VfxHandle>> heldSteps = new List<KeyValuePair<int, VfxHandle>>();
        // Looping steps waiting for another step's moment to let go.
        private readonly List<KeyValuePair<string, VfxHandle>> waiting = new List<KeyValuePair<string, VfxHandle>>();
        private readonly Dictionary<SpellEffect, object> scratch = new Dictionary<SpellEffect, object>();

        private static int Now => Find.TickManager.TicksGame;
        private static int Ticks(float seconds) => Mathf.RoundToInt(seconds * 60f);

        public Vector3 CasterPos
        {
            get
            {
                Thing body = Body;
                Vector3 p = body != null && body.Spawned ? body.DrawPos : origin;
                p.y = 0f;
                return p;
            }
        }

        /// <summary>Is this pawn an enemy of whoever's spell this is. A thrown spell asks its thing: the caster may be dead.</summary>
        public bool IsEnemy(Pawn p)
        {
            if (p == null) return false;
            if (source is Spirit spirit) return spirit.IsEnemy(p);
            if (source is SpellThing thing) return thing.IsEnemy(p);
            if (source is Pawn summon && summon != caster) return p.HostileTo(summon);
            return caster != null && p.HostileTo(caster);
        }

        /// <summary>Somewhere for a held effect to keep what it needs between two ticks of this run.</summary>
        public T State<T>(SpellEffect effect) where T : class, new()
        {
            if (scratch.TryGetValue(effect, out object o) && o is T have) return have;
            var made = new T();
            scratch[effect] = made;
            return made;
        }

        public SpellMoment AtTarget() => new SpellMoment { pos = targetPos, thing = targetThing };

        // ── Casting ──────────────────────────────────────────────────────────

        /// <summary>
        /// Starts the cast: the circle appears, and <see cref="castTicks"/> says
        /// how long the caster has to stand in it. False if it cannot start.
        /// </summary>
        public bool Begin()
        {
            if (caster == null || !caster.Spawned || spell?.cast == null || spell.steps.NullOrEmpty()) return false;
            map = caster.Map;
            clock = map.GetComponent<MapComponent_ManaCast>();
            if (clock == null) return false;
            SpellCaster.Warm(spell);
            startTick = Now;
            // Nobody is caught yet: a spell that finds someone near its spot finds them when it is let go.
            ResolveAim(letGo: false);
            aimPos = targetPos;

            if (Cast.effects != null)
            {
                foreach (SpellEffect e in Cast.effects)
                    if (e != null) foreach (string id in e.OwnedSteps) owned.Add(id);
            }

            castSeconds = ManaCastUtility.CastTime(caster, spell);
            int castStep = CastStepIndex();
            // A circle that was up while the player aimed goes on from the age it has. Aiming buys nothing:
            // the cast takes its whole time from now.
            double age = 0.0;
            if (prepared.Alive)
            {
                prepared.RunWhilePaused(false);     // it belongs to the world again: it waits when the game does
                age = prepared.Age;
                early.Add(prepared);                // an interrupted cast takes it away with the rest
            }
            TimeTheCast(age, castStep);

            for (int i = 0; i < spell.steps.Count; i++)
            {
                SpellStep s = spell.steps[i];
                if (s.after == null) StartLater(i, Ticks(Mathf.Max(0f, s.delay)), null);
                // A step that begins BEFORE the cast ends (the Fallen Sun is already falling as the circle lets go).
                else if (s.after == ManaCastUtility.CastMark && s.delay < 0f) StartLater(i, Mathf.Max(0, castTicks + Ticks(s.delay)), null);
            }
            // The mage calls the spell as they cast it (an echo is not said again).
            if (!echo) clock.Speak(this);
            // A mage it is aimed at sees it coming, and may answer (ManaCastAI).
            ManaCastAI.Notify_CastBegun(this);
            return true;
        }

        // When the circle lets go: the spell's OWN cast time from now (the circle `age` seconds old already), at the end of
        // a turn of its loop; and a caster whose cast time is shorter or longer than the spell's own (casting speed,
        // passives, a Mana Domain) plays the circle that much faster or slower (castRate), so the cast is the same turns
        // in the caster's time. Until 2026-11-27 the release was snapped for the caster's own time, and no cast was ever
        // shorter than the circle's build and first turn (0.6 to 6.5 s by tier): a domain's x0.3 was x1 at Novice, x0.5
        // at Emperor (bench). A caster at the spell's own time is cast as before, unless that time is under the circle's
        // own (below). The studio's twin: castRelease, speech.js.
        private void TimeTheCast(double age, int castStep)
        {
            double own = ManaCastUtility.CastTime(spell);
            castRate = own > 0.0 ? own / Math.Max(castSeconds, 1f / 60f) : 1.0;
            castRelease = age + (own > 0.0 ? own : castSeconds);
            if (castStep >= 0)
            {
                // The circle holds its loop for the cast and lets go at the end of a turn: that is when the spell is cast.
                VfxComp comp = spell.steps[castStep].fx?.Comp;
                if (comp != null && comp.hasLoop)
                {
                    // A quick spell lets go as soon as the circle is built and the time is up, in the middle of a turn if need be.
                    if (Cast.quick) castRelease = Math.Max(castRelease, comp.loopStart);
                    // A hair early: a cast time that falls exactly on the end of a turn must not buy a whole extra turn.
                    else castRelease = VfxEvaluator.GracefulRelease(comp, Math.Max(castRelease - 0.001, 0.0));
                    // The earliest a circle lets go is once it is built (a quick spell) or its first turn has ended. A
                    // spell whose own time is shorter is cast in its own time all the same, the circle hurried to that
                    // point (2026-11-27, the user: "make those take their written time too": a Mana Domain's 3 s was
                    // 6.5 s on the God circle, Blazing Dash's 0.3 s was 2.2 s when no circle was up from aiming).
                    double first = Cast.quick ? comp.loopStart : comp.loopEnd;
                    if (own > 0.0 && age + own < first) castRate *= (first - age) / own;
                }
            }
            castSeconds = (float)((castRelease - age) / castRate);
            castTicks = Mathf.Max(1, Ticks(castSeconds));
        }

        /// <summary>
        /// CAST by the thing that holds the spell, a summon on the player's order (2026-11-18, the user: "same casting
        /// visual"): as <see cref="Throw"/>, from <see cref="source"/>, but in the spell's own circle first, for its cast time
        /// (the summoner's casting speed counts), as a mage casts. Nothing happens if the source is gone before it lets go.
        /// </summary>
        public bool CastFromSource()
        {
            if (source == null || !source.Spawned || caster == null || spell?.cast == null || spell.steps.NullOrEmpty() || Cast.Held) return false;
            map = source.Map;
            clock = map.GetComponent<MapComponent_ManaCast>();
            if (clock == null) return false;
            SpellCaster.Warm(spell);
            startTick = Now;
            ResolveAim(letGo: false);
            aimPos = targetPos;
            if (Cast.effects != null)
            {
                foreach (SpellEffect e in Cast.effects)
                    if (e != null) foreach (string id in e.OwnedSteps) owned.Add(id);
            }
            castSeconds = ManaCastUtility.CastTime(caster, spell);
            TimeTheCast(0.0, CastStepIndex());
            for (int i = 0; i < spell.steps.Count; i++)
            {
                SpellStep s = spell.steps[i];
                if (s.after == null) StartLater(i, Ticks(Mathf.Max(0f, s.delay)), null);
                else if (s.after == ManaCastUtility.CastMark && s.delay < 0f) StartLater(i, Mathf.Max(0, castTicks + Ticks(s.delay)), null);
            }
            clock.After(castTicks, () => Guard(() =>
            {
                if (cancelled || released) return;
                if (!source.Spawned || source.Map != map) { Cancel(); return; }
                released = true;
                early.Clear();
                ResolveAim();
                aimPos = targetPos;
                Fire(ManaCastUtility.CastMark, AtTarget());
            }));
            return true;
        }

        /// <summary>
        /// THROWN, not cast: the spell comes from a thing a spell left behind
        /// (<see cref="source"/>, a spirit), not from a pawn standing in a
        /// circle. No circle, no cast time, no job, no cooldown: it is let go
        /// at once, from where the thing is, at the level and potency given.
        /// Everything after that is the same spell a mage would have cast.
        /// Not for a held spell, which needs someone to hold it.
        /// </summary>
        public bool Throw()
        {
            if (source == null || !source.Spawned || spell?.cast == null || spell.steps.NullOrEmpty()) return false;
            map = source.Map;
            clock = map.GetComponent<MapComponent_ManaCast>();
            if (clock == null) return false;
            startTick = Now;
            if (Cast.effects != null)
            {
                foreach (SpellEffect e in Cast.effects)
                    if (e != null) foreach (string id in e.OwnedSteps) owned.Add(id);
            }
            released = true;
            ResolveAim();
            aimPos = targetPos;
            for (int i = 0; i < spell.steps.Count; i++)
            {
                SpellStep s = spell.steps[i];
                if (s.after != null) continue;
                if (s.id == ManaCastUtility.CastMark) started.Add(i);       // the circle is a caster's: nobody stands in one here
                else StartLater(i, Ticks(Mathf.Max(0f, s.delay)), null);
            }
            Fire(ManaCastUtility.CastMark, AtTarget());
            return true;
        }

        /// <summary>The cast was interrupted. Before the spell is let go, nothing of it happens; after, this only ends a hold.</summary>
        public void Cancel()
        {
            if (released) { EndHold(); return; }
            if (cancelled) return;
            cancelled = true;
            for (int i = 0; i < early.Count; i++) early[i].Dismiss();
            early.Clear();
        }

        /// <summary>The cast is done: the spell is let go.</summary>
        public void Release()
        {
            if (cancelled || released) return;
            released = true;
            early.Clear();
            if (caster == null || !caster.Spawned || caster.Map != map) { cancelled = true; return; }
            ResolveAim();
            aimPos = targetPos;
            if (Cast.Held)
            {
                holding = true;
                holdEndTick = Now + Mathf.Max(1, Ticks(Time(Cast.channel)));
                nextManaTick = Now + 15;
            }
            Fire(ManaCastUtility.CastMark, AtTarget());
            if (holding && Cast.effects != null)
            {
                foreach (SpellEffect e in Cast.effects)
                    if (e != null && e.Held) Guard(() => e.HoldStart(this));
            }
            // An Echo on the caster, or a spell mastered with one (SpellLevels): it happens again.
            Guard(() => HediffComp_Echo.Heard(this));
            Guard(() => HediffComp_Echo.Mastered(this));
        }

        // ── Holding ──────────────────────────────────────────────────────────

        /// <summary>One tick of a held spell. The job calls it while the caster holds.</summary>
        public void HoldTick()
        {
            if (!holding) return;
            if (Now >= holdEndTick || caster == null || !caster.Spawned || caster.Downed || caster.Map != map) { EndHold(); return; }
            // Holding it costs mana, taken four times a second. Out of mana, it is let go.
            if (Now >= nextManaTick)
            {
                nextManaTick = Now + 15;
                float due = ManaCastUtility.ManaHeld(caster, spell) * 0.25f;
                CompManaCast pool = due > 0f ? caster.TryGetComp<CompManaCast>() : null;
                if (pool != null && !pool.TrySpend(due)) { EndHold(); return; }
            }
            if (Cast.effects == null) return;
            foreach (SpellEffect e in Cast.effects)
                if (e != null && e.Held) Guard(() => e.HoldTick(this));
        }

        public void EndHold()
        {
            if (!holding) return;
            holding = false;
            if (Cast.effects != null)
            {
                foreach (SpellEffect e in Cast.effects)
                    if (e != null && e.Held) Guard(() => e.HoldEnd(this));
            }
            var done = new List<KeyValuePair<int, VfxHandle>>(heldSteps);
            heldSteps.Clear();
            foreach (KeyValuePair<int, VfxHandle> h in done)
            {
                h.Value.Release();
                string id = spell.steps[h.Key].id;
                if (id != null) Fire(id, AtTarget());
            }
        }

        /// <summary>Moves the aim of a held spell.</summary>
        public void Steer(LocalTargetInfo to)
        {
            if (!holding || !to.IsValid) return;
            Vector3 p = to.Cell.ToVector3Shifted();
            p.y = 0f;
            aimPos = p;
        }

        // ── Moments ──────────────────────────────────────────────────────────

        /// <summary>
        /// A moment has come: the steps waiting on it start, the loops waiting
        /// on it let go, the effects that happen on it happen.
        /// </summary>
        /// <param name="again">
        /// The moment can come more than once (a flight that cuts through
        /// strikes several): the steps that hang on it play each time.
        /// </param>
        public void Fire(string id, SpellMoment moment, bool again = false)
        {
            if (id == null || map == null || (cancelled && !released)) return;
            fired.Add(id);
            for (int i = waiting.Count - 1; i >= 0; i--)
            {
                if (waiting[i].Key != id) continue;
                waiting[i].Value.Release(immediate: true);
                waiting.RemoveAt(i);
            }
            for (int i = 0; i < spell.steps.Count; i++)
            {
                SpellStep s = spell.steps[i];
                if (s.after != id || (!again && started.Contains(i))) continue;
                StartLater(i, Ticks(Mathf.Max(0f, s.delay)), moment);
            }
            if (Cast.effects == null) return;
            foreach (SpellEffect e in Cast.effects)
            {
                if (e == null || (e.on ?? ManaCastUtility.CastMark) != id) continue;
                Guard(() => e.Apply(this, moment ?? AtTarget()));
            }
        }

        private void StartLater(int index, int ticks, SpellMoment moment)
        {
            started.Add(index);
            clock.After(ticks, () =>
            {
                if (cancelled && !released) return;
                Guard(() => StartStep(index, moment));
            });
        }

        private void FireLater(string id, int ticks, SpellMoment moment)
        {
            clock.After(ticks, () => Fire(id, moment));
        }

        /// <summary>Something an effect of this spell has to do a little later, on the spell's clock.</summary>
        public void Later(int ticks, Action action)
        {
            if (clock == null || action == null) return;
            clock.After(Mathf.Max(0, ticks), () => Guard(action));
        }

        // One effect or step going wrong must not take the rest of the spell (or the tick) with it.
        private void Guard(Action action)
        {
            try { action(); }
            catch (Exception e) { Log.Error($"{ManaOdysseyMod.LogPrefix} {spell?.defName}: {e}"); }
        }

        // ── Steps ────────────────────────────────────────────────────────────

        private int CastStepIndex()
        {
            for (int i = 0; i < spell.steps.Count; i++)
                if (spell.steps[i].after == null && spell.steps[i].id == ManaCastUtility.CastMark) return i;
            return -1;
        }

        // <detect>: whoever is nearest the spot, within reach of it. The game's radial pattern runs outward from the
        // middle, so the first one met is the nearest.
        private Pawn Caught(IntVec3 spot)
        {
            int cells = GenRadial.NumCellsInRadius(Mathf.Min(Size(Cast.detect), GenRadial.MaxRadialPatternRadius - 1f));
            for (int i = 0; i < cells; i++)
            {
                IntVec3 c = spot + GenRadial.RadialPattern[i];
                if (!c.InBounds(map)) continue;
                List<Thing> here = c.GetThingList(map);
                for (int k = 0; k < here.Count; k++)
                {
                    if (here[k] is Pawn p && !p.Dead && (Cast.detectSelf || p != caster)) return p;
                }
            }
            return null;
        }

        private void ResolveAim(bool letGo = true)
        {
            Thing body = Body;
            origin = body.DrawPos;
            origin.y = 0f;
            targetThing = null;
            switch (Cast.aim)
            {
                case SpellAim.Self:
                    targetThing = caster;
                    targetPos = origin;
                    break;
                case SpellAim.Thing:
                    targetThing = target.Thing;
                    targetPos = targetThing != null && targetThing.Spawned && targetThing.Map == map ? targetThing.DrawPos : target.Cell.ToVector3Shifted();
                    break;
                case SpellAim.Direction:
                    targetPos = ManaCastUtility.Toward(body.Position, target.Cell, Size(Cast.length)).ToVector3Shifted();
                    break;
                case SpellAim.Line:
                    targetPos = lineEnd.IsValid ? (target.Cell.ToVector3Shifted() + lineEnd.ToVector3Shifted()) * 0.5f : target.Cell.ToVector3Shifted();
                    break;
                default:
                    targetPos = target.Cell.ToVector3Shifted();
                    // A spot spell that lands on one person: who is nearest the spot NOW, as it is let go. What it
                    // does then happens on them. Nobody near: it happens on the bare spot, to no one.
                    if (letGo && Cast.detect > 0f)
                    {
                        targetThing = Caught(target.Cell);
                        if (targetThing != null) targetPos = targetThing.DrawPos;
                    }
                    break;
            }
            targetPos.y = 0f;
            Vector3 line = targetPos - origin;
            // Degrees clockwise from north; a spell on the caster faces north, as an effect does by default.
            aimAngle = line.sqrMagnitude > 0.0001f ? line.AngleFlat() : 0f;
            Vector3 aim = line.sqrMagnitude > 0.0001f ? line.normalized : new Vector3(0f, 0f, 1f);
            aimDir = aim;
            across = new Vector3(aim.z, 0f, -aim.x);
        }

        /// <summary>
        /// Turns a spell that is being held toward <paramref name="toward"/>: whoever it is thrown at has
        /// moved. What stands in front of the caster (a circle the spell comes out of) turns with it.
        /// </summary>
        private void Face(Vector3 toward)
        {
            Vector3 line = toward - CasterPos;
            line.y = 0f;
            if (line.sqrMagnitude < 0.0001f) return;
            aimAngle = line.AngleFlat();
            aimDir = line.normalized;
            across = new Vector3(aimDir.z, 0f, -aimDir.x);
            for (int i = 0; i < heldSteps.Count; i++)
            {
                SpellStep s = spell.steps[heldSteps[i].Key];
                VfxHandle held = heldSteps[i].Value;
                if (s.stand) held.Stand(aimAngle);
                else if (s.aim) held.SetRotation(aimAngle);
                if (s.at == SpellAnchor.Caster && s.ahead > 0f) held.SetOffset(aimDir * s.AheadAt(Size(1f)));
            }
        }

        private Vector3 Where(SpellAnchor anchor, SpellStep step, Vector3 targetHere)
        {
            switch (anchor)
            {
                case SpellAnchor.Target: return targetHere + step.Offset3;
                case SpellAnchor.Sky: return targetHere + new Vector3(step.sky.x, 0f, step.sky.y) + step.Offset3;
                default: return CasterPos;
            }
        }

        private void StartStep(int index, SpellMoment moment)
        {
            SpellStep s = spell.steps[index];
            if (s.id != null && owned.Contains(s.id)) return;      // an effect plays this one itself, when and where it needs it
            VfxComp comp = s.fx?.Comp;
            Vector3 targetHere = moment != null ? moment.pos : targetPos;
            if (comp == null)
            {
                // A Def that failed to parse has said so in the log; the spell goes on without its picture.
                if (s.id != null && s.id != ManaCastUtility.CastMark) Fire(s.id, new SpellMoment { pos = targetHere });
                return;
            }
            float scale = s.scale * VisualScale;
            bool isCast = s.after == null && s.id == ManaCastUtility.CastMark;

            if (s.to != SpellAnchor.None && !s.span)
            {
                if (s.every > 0f && s.hold > 0f) Stream(index, s, moment, scale, 0, Now + Ticks(s.hold));
                else Launch(index, s, targetHere, scale, 0);
                return;
            }

            int copies = s.line != null ? Mathf.Max(1, s.line.count) : 1;
            for (int k = 0; k < copies; k++)
            {
                float side = s.line != null ? (k - (copies - 1) / 2f) * s.line.spacing : 0f;
                bool first = k == 0;
                int wait = s.line != null ? Ticks(k * s.line.stagger) : 0;
                if (wait <= 0) PlayPlaced(index, s, comp, targetHere, side, scale, copies, first, isCast);
                else clock.After(wait, () => { if (!(cancelled && !released)) PlayPlaced(index, s, comp, targetHere, side, scale, copies, first, isCast); });
            }
        }

        private void PlayPlaced(int index, SpellStep s, VfxComp comp, Vector3 targetHere, float side, float scale, int copies, bool first, bool isCast)
        {
            VfxHandle handle;
            bool adopted = isCast && prepared.Alive;
            if (adopted)
            {
                // Already there since the player began to aim (and already in the list of what an interruption takes away).
                handle = prepared;
                prepared = default(VfxHandle);
                if (s.aim) handle.SetRotation(aimAngle);
                if (s.ahead > 0f) handle.SetOffset(aimDir * s.AheadAt(Size(1f)));
                if (s.at == SpellAnchor.Target)
                {
                    // An INSTANCED spell: its circle was under the cursor; it is now where the spell is cast.
                    handle.SetPosition(Where(s.at, s, targetHere));
                    if (s.follow && targetThing is Pawn rider && rider.Spawned && rider.Map == map) handle.Follow(rider);
                }
            }
            else if (s.to != SpellAnchor.None)
            {
                // A beam that only shows: from one anchor to the other, there at once.
                Vector3 a = Where(s.from == SpellAnchor.None ? SpellAnchor.Caster : s.from, s, targetHere);
                if ((s.from == SpellAnchor.None || s.from == SpellAnchor.Caster) && s.ahead > 0f) a += aimDir * s.AheadAt(Size(1f));
                handle = VfxPlayer.PlaySpan(s.fx, map, a, Where(s.to, s, targetHere), scale, level);
                // Between the caster and the one the spell is cast ON: it stays between them while it lasts.
                if (Cast.aim == SpellAim.Thing && s.to == SpellAnchor.Target && targetThing is Pawn && targetThing != Body
                    && (s.from == SpellAnchor.None || s.from == SpellAnchor.Caster))
                    Join(handle, s);
            }
            else
            {
                float rotation = s.aim || s.stand ? aimAngle : 0f;
                // <ahead>: in front of the caster's hands instead of under their feet. A circle drawn larger (Size:
                // level and potency) is held a little further out, by a third of its growth.
                Vector3 fore = s.at == SpellAnchor.Caster && s.ahead > 0f ? aimDir * s.AheadAt(Size(1f)) : Vector3.zero;
                // On the caster it follows the caster. At the target it stays on the ground where the target
                // was, unless the step is marked <follow> (a buff on a person). A row of copies follows no one.
                Thing anchor = copies > 1 ? null
                    : s.at == SpellAnchor.Caster ? Body
                    : s.at == SpellAnchor.Target && s.follow ? targetThing as Pawn
                    : null;
                if (anchor != null && anchor.Spawned && anchor.Map == map)
                {
                    handle = VfxPlayer.PlayAttached(s.fx, anchor, rotation, scale, level);
                    handle.SetOffset(fore);
                }
                else
                    handle = VfxPlayer.Play(s.fx, map, Where(s.at, s, targetHere) + fore + across * side, rotation, scale, level);
            }
            // Upright and facing the target: a circle held out in front, not one lying on the ground.
            if (s.stand) handle.Stand(aimAngle);
            if (s.quiet) handle.Quiet();
            if (!released && !adopted) early.Add(handle);

            // When its moment is, in seconds after it starts. Negative: not known yet.
            float moment = 0f;
            if (comp.hasLoop)
            {
                if (isCast)
                {
                    handle.Pace(castRate);
                    handle.ReleaseAt(castRelease);
                    moment = -1f;                      // Release() fires it
                }
                else if (s.releaseAt != null)
                {
                    if (fired.Contains(s.releaseAt)) handle.Release(immediate: true);
                    else waiting.Add(new KeyValuePair<string, VfxHandle>(s.releaseAt, handle));
                    moment = 0f;
                }
                else if (Cast.Held && s.hold > 0f && (holding || !released))
                {
                    // Held for as long as the spell is: the <hold> in the Def is only how long the studio shows it.
                    heldSteps.Add(new KeyValuePair<int, VfxHandle>(index, handle));
                    moment = -1f;                      // EndHold() fires it
                }
                else
                {
                    double release = s.hold > 0f ? VfxEvaluator.GracefulRelease(comp, comp.loopEnd + s.hold) : comp.loopEnd;
                    handle.ReleaseAt(release);
                    moment = (float)release;
                }
            }
            if (s.mark >= 0f) moment = s.mark;
            if (first && s.id != null && !isCast && moment >= 0f)
                FireLater(s.id, Ticks(moment), new SpellMoment { pos = s.at == SpellAnchor.Target ? targetHere + s.Offset3 : targetHere, thing = targetThing });
        }

        /// <summary>
        /// A beam from the caster to someone (Mana Transfer, Mana Drain): both
        /// may walk while it lasts, so it is laid again between them every
        /// tick, until it is gone or one of them is.
        /// </summary>
        private void Join(VfxHandle beam, SpellStep s)
        {
            Later(1, () =>
            {
                Thing body = Body;
                if (beam.Over || !beam.Alive || body == null || !body.Spawned || body.Map != map) return;
                if (targetThing == null || !targetThing.Spawned || targetThing.Map != map) return;
                Vector3 from = body.DrawPos, to = targetThing.DrawPos;
                from.y = 0f;
                to.y = 0f;
                Vector3 line = to - from;
                if (s.ahead > 0f && line.sqrMagnitude > 0.0001f) from += line.normalized * s.AheadAt(Size(1f));
                beam.Span(from, to);
                Join(beam, s);
            });
        }

        /// <summary>
        /// A STREAM (a flight with &lt;every&gt;): launched again and again for
        /// as long as the spell is held, or for the step's own &lt;hold&gt; when
        /// nobody holds it (a spell thrown by a spirit). Each one is thrown at
        /// where its target is when it leaves.
        /// </summary>
        private void Stream(int index, SpellStep s, SpellMoment moment, float scale, int n, int untilTick)
        {
            if (cancelled && !released) return;
            if (n > 0 && !(Cast.Held ? holding : Now <= untilTick)) return;
            Vector3 targetHere = moment != null ? moment.pos : targetPos;
            // Whoever it runs to or from is gone, or an enemy is down (the user: Mana Missiles "continue until spell is
            // finished"): nothing is left to throw at, and a caster who holds is let go. Checked whatever moment it hangs on
            // (a stream after the cast mark has one, and this check never ran for Mana Missiles).
            if (targetThing != null && targetThing != caster && (s.to == SpellAnchor.Target || s.from == SpellAnchor.Target)
                && (!targetThing.Spawned || targetThing.Map != map || (targetThing is Pawn p && (p.Dead || (p.Downed && IsEnemy(p))))))
            {
                if (holding) EndHold();
                return;
            }
            if (moment == null && targetThing != null && targetThing != caster)
            {
                targetHere = targetThing.DrawPos;
                targetHere.y = 0f;
                Face(targetHere);
            }
            Launch(index, s, targetHere, scale, n);
            clock.After(Mathf.Max(1, Ticks(s.NextLaunch)), () => Guard(() => Stream(index, s, moment, scale, n + 1, untilTick)));
        }

        private void Launch(int index, SpellStep s, Vector3 targetHere, float scale, int n)
        {
            Vector3 a = Where(s.from == SpellAnchor.None ? SpellAnchor.Caster : s.from, s, targetHere);
            Vector3 meant = Where(s.to, s, targetHere);
            // Out of a circle held in front of the caster, when the step says so.
            if (s.from == SpellAnchor.None || s.from == SpellAnchor.Caster) a = s.LeavesFrom(a, meant, Size(1f));
            Vector3 b = s.Scattered(meant);
            SpellFlight flight = Cast.FlightFor(s.id);
            float dist = (b - a).MagnitudeHorizontal();
            float seconds = flight != null && flight.speed > 0f ? Mathf.Max(dist / flight.speed, 0.05f) : Mathf.Max(s.flight, 0.02f);
            // A stream swings left and right in turn; which goes first changes from one cast to the next.
            Vector3 bend = s.BendFor(a, b, n, (startTick + index) % 2 == 0);
            VfxHandle handle = VfxPlayer.PlayTravel(s.fx, map, a, b, seconds, scale, level, 0, bend);
            if (s.quiet) handle.Quiet();
            bool homing = flight != null && flight.homing;
            clock.Launch(new SpellProjectile
            {
                run = this,
                id = s.id,
                from = a,
                to = b,
                bend = bend,
                offset = b - meant,
                startTick = Now,
                ticks = Mathf.Max(1, Ticks(seconds)),
                // What comes down from the sky, what is guided, and what was not told how to fly, goes over everything.
                arc = flight == null || flight.arc || homing || s.from == SpellAnchor.Sky,
                homing = homing,
                again = s.every > 0f,
                handle = handle,
                intended = targetThing,
                pierce = flight != null ? flight.pierce + Mathf.RoundToInt(Passive(PassiveStat.Pierce)) : 0,
                width = flight != null ? Size(flight.width) : 0f,
                side = Body?.Faction,
            });
        }
    }

    /// <summary>
    /// Something a spell has thrown, on its way. It is not a Thing: it has no
    /// body of its own, the effect that shows it is already playing. This only
    /// knows where it is and what it has run into.
    /// </summary>
    public sealed class SpellProjectile
    {
        public SpellRun run;
        public string id;
        public Vector3 from, to;
        /// <summary>A curved flight: what <see cref="VfxPlayer.PlayTravel"/> was given, so that this is where the picture is.</summary>
        public Vector3 bend;
        /// <summary>Guided (<see cref="SpellFlight.homing"/>): it follows <see cref="intended"/>, and lands this far off them.</summary>
        public bool homing;
        public Vector3 offset;
        /// <summary>One of a stream: its landing is a moment that comes again and again.</summary>
        public bool again;
        public int startTick, ticks;
        public bool arc;
        public VfxHandle handle;
        public Thing intended;
        /// <summary>How many enemies it cuts through before the one that stops it, and how far to each side it catches them.</summary>
        public int pierce;
        public float width;
        private IntVec3 lastCell = IntVec3.Invalid;
        private HashSet<Pawn> cut;
        /// <summary>Where it was a tick ago and where it is: what it has flown through since, for a clash (<see cref="SpellClash"/>).</summary>
        internal Vector3 wasAt, at;
        internal float step;        // how far it flew this tick
        private bool placed;
        /// <summary>Broken in the air by a clash: it lands nowhere.</summary>
        internal bool broken;
        /// <summary>Whose side it flies for (its caster's or its spirit's faction, when it was thrown); none never clashes.</summary>
        internal Faction side;
        private float power = -1f;
        /// <summary>The damage it carries to where it lands, as its caster would deal it (0: it hurts nobody, and never clashes).</summary>
        internal float Power => power >= 0f ? power : (power = SpellClash.PowerOf(this));

        /// <summary>Where it is now, and where it will be after its next tick: a null field (AntiMagic) breaks it before it lands.</summary>
        internal Vector3 PosNow => PosAt(Find.TickManager.TicksGame);
        internal Vector3 PosNext => PosAt(Find.TickManager.TicksGame + 1);

        private Vector3 PosAt(int tick)
        {
            float t = Mathf.Clamp01((tick - startTick) / (float)Mathf.Max(1, ticks));
            Vector3 p = Vector3.Lerp(from, to, t) + bend * (2f * t * (1f - t));
            p.y = 0f;
            return p;
        }

        /// <summary>Broken in the air: it goes at once, and nothing it was to do on landing happens.</summary>
        internal void Break()
        {
            broken = true;
            handle.Dismiss(0.08f);
        }

        /// <summary>One tick of flight. True once it has landed or hit something.</summary>
        public bool Tick(Map map)
        {
            // One of a guided stream whose enemy is down (Mana Missiles): the ones still in the air fade, they do not finish them off.
            if (again && homing && intended is Pawn down && down.Downed && !down.Dead && run.IsEnemy(down)) { Break(); return true; }
            float t = Mathf.Clamp01((Find.TickManager.TicksGame - startTick) / (float)ticks);
            bool follows = homing && intended != null && intended.Spawned && intended.Map == map;
            if (follows)
            {
                // Guided: it is going to where they are now.
                Vector3 now = intended.DrawPos + offset;
                now.y = 0f;
                if ((now - to).sqrMagnitude > 0.0004f)
                {
                    to = now;
                    handle.Retarget(to);
                }
            }
            Vector3 pos = Vector3.Lerp(from, to, t) + bend * (2f * t * (1f - t));
            wasAt = placed ? at : pos;
            at = pos;
            step = Mathf.Sqrt((at.x - wasAt.x) * (at.x - wasAt.x) + (at.z - wasAt.z) * (at.z - wasAt.z));
            placed = true;
            if (!arc)
            {
                IntVec3 c = pos.ToIntVec3();
                if (c != lastCell && c.InBounds(map))
                {
                    lastCell = c;
                    Pawn caster = run.caster;
                    Thing body = run.Body;
                    if (body == null || c != body.Position)
                    {
                        Building wall = c.GetEdifice(map);
                        if (wall != null && wall.def.Fillage == FillCategory.Full) { Land(pos, wall, early: t < 1f); return true; }
                        // It stops at the one it was thrown at and at enemies. It passes friends: a mage in the
                        // second rank can throw past the first. (What bursts on landing spares no one.)
                        // One that cuts through strikes them and goes on, until it has cut as many as it can.
                        int cells = width > 0f ? GenRadial.NumCellsInRadius(Mathf.Min(width, 4.9f)) : 1;
                        for (int k = 0; k < cells; k++)
                        {
                            IntVec3 near = c + GenRadial.RadialPattern[k];
                            if (!near.InBounds(map)) continue;
                            List<Thing> here = near.GetThingList(map);
                            for (int i = 0; i < here.Count; i++)
                            {
                                if (!(here[i] is Pawn p) || p == caster || (cut != null && cut.Contains(p))) continue;
                                if (p != intended && (!run.IsEnemy(p) || p.Downed)) continue;
                                // The one it was thrown at stops it whatever it can cut (cut, then landed on, they were struck twice).
                                if (p == intended || (cut != null ? cut.Count : 0) >= pierce)
                                {
                                    // The one that stops it.
                                    Land(p.DrawPos, p, early: t < 1f);
                                    return true;
                                }
                                if (cut == null) cut = new HashSet<Pawn>();
                                cut.Add(p);
                                Vector3 at = p.DrawPos;
                                at.y = 0f;
                                run.Fire(id, new SpellMoment { pos = at, thing = p, flight = true }, again: true);
                                // The moment may have killed them and changed the cell under us: read it again.
                                here = near.GetThingList(map);
                                i = -1;
                            }
                        }
                    }
                }
            }
            if (t < 1f) return false;
            Thing hit = null;
            if (follows) hit = intended;
            // a lobbed one too (2026-11-19): a forged bolt in Fireball's look strikes whoever it lands on, and struck nobody
            else if (intended != null && intended.Spawned && intended.Map == map && intended.Position == to.ToIntVec3()) hit = intended;
            Land(to, hit, early: false);
            return true;
        }

        private void Land(Vector3 pos, Thing hit, bool early)
        {
            // Stopped short, the flying effect is cut where it is; arrived, it plays its own ending.
            if (early) handle.Stop();
            else handle.Release(immediate: true);
            pos.y = 0f;
            if (id == null) return;
            run.Fire(id, new SpellMoment { pos = pos, thing = hit, flight = true }, again: again || pierce > 0);
            // Where it finally stops, once: a flight that cuts through has had its moment at everyone it passed, and
            // what is meant for the end only (a burst where a spear is driven in) waits <on> "<id>/end".
            run.Fire(id + ManaCastUtility.EndMark, new SpellMoment { pos = pos, thing = hit, flight = true }, again: again);
        }
    }

    /// <summary>
    /// The clock Mana Cast runs on: game ticks. It carries what is to happen
    /// later in a cast and what is in flight. One per map, made by the game.
    /// Nothing here is saved (see <see cref="SpellRun"/>).
    /// </summary>
    public class MapComponent_ManaCast : MapComponent
    {
        private struct Timed
        {
            public int tick;
            public Action action;
        }

        private readonly List<Timed> timed = new List<Timed>();
        private readonly List<Action> due = new List<Action>();
        private readonly List<SpellProjectile> flying = new List<SpellProjectile>();
        // The beams held here (SpellEffect_Beam): what flights and other beams can clash with (SpellClash).
        private readonly List<HeldBeam> beams = new List<HeldBeam>();
        private MapComponent_AntiMagic antiMagic;
        // Casters showing a circle for a spell that has not begun: watched every frame, so none is left behind.
        private readonly List<CompManaCast> preparing = new List<CompManaCast>();
        /// <summary>The Mana Domes that stand on this map: inside one, nothing takes damage (<see cref="ManaDome"/>).</summary>
        public readonly List<ManaDome> domes = new List<ManaDome>();
        // Who levitates here. They are kept in the air once a tick (Levitation).
        private readonly List<HediffComp_Levitate> levitating = new List<HediffComp_Levitate>();

        // Mana Sense: who sees, how far, until when.
        private struct Sensing
        {
            public Pawn caster;
            public IntVec3 spot;
            public float radius;
            public int endTick;
        }
        private readonly List<Sensing> senses = new List<Sensing>();
        private static readonly List<IntVec3> oneCell = new List<IntVec3>(1);
        private static readonly Color SenseMark = new Color(0.45f, 0.8f, 1f), SenseHostile = new Color(1f, 0.5f, 0.35f);

        internal void Levitating(HediffComp_Levitate comp)
        {
            if (comp != null && !levitating.Contains(comp)) levitating.Add(comp);
        }

        /// <summary>From now until <paramref name="endTick"/>, the living things within reach of the caster are marked for the player.</summary>
        public void Sense(Pawn caster, float radius, int endTick)
        {
            if (caster == null) return;
            senses.Add(new Sensing { caster = caster, spot = caster.Position, radius = radius, endTick = endTick });
        }

        // A square round the cell of each living thing in reach, drawn the way the game draws its zone edges: over
        // walls and over the fog. Blue for most, another colour for what is hostile to the player.
        private void DrawSenses()
        {
            if (senses.Count == 0) return;
            int now = Find.TickManager.TicksGame;
            for (int i = senses.Count - 1; i >= 0; i--)
                if (now >= senses[i].endTick) senses.RemoveAt(i);
            if (senses.Count == 0 || Find.CurrentMap != map) return;
            var pawns = map.mapPawns.AllPawnsSpawned;
            for (int s = 0; s < senses.Count; s++)
            {
                Sensing sense = senses[s];
                IntVec3 from = sense.caster != null && sense.caster.Spawned && sense.caster.Map == map ? sense.caster.Position : sense.spot;
                float reach = sense.radius * sense.radius;
                for (int i = 0; i < pawns.Count; i++)
                {
                    Pawn p = pawns[i];
                    if (p == sense.caster || p.Dead || (p.Position - from).LengthHorizontalSquared > reach) continue;
                    oneCell.Clear();
                    oneCell.Add(p.Position);
                    GenDraw.DrawFieldEdges(oneCell, p.HostileTo(Faction.OfPlayer) ? SenseHostile : SenseMark);
                }
            }
        }

        public MapComponent_ManaCast(Map map) : base(map) { }

        // The casting speeches being said here (CastingSpeech): one a caster, the newest.
        private readonly List<CastingSpeech> speeches = new List<CastingSpeech>();

        internal void Speak(SpellRun run)
        {
            if (!SpeechOn) return;
            int now = Find.TickManager.TicksGame;
            speeches.RemoveAll(s => s.Over(now) || s.Caster == run.caster);
            try { speeches.Add(new CastingSpeech(run)); }
            catch (Exception e) { Log.ErrorOnce($"{ManaOdysseyMod.LogPrefix} the casting speech of {run.spell} could not be made: {e}", 77120634); }
        }

        // The player's setting: off, nothing is said, and what was being said goes at once.
        private static bool SpeechOn => ManaOdysseyMod.Settings?.castingSpeech ?? true;

        public override void MapComponentOnGUI()
        {
            if (speeches.Count == 0) return;
            if (!SpeechOn) { speeches.Clear(); return; }
            if (Event.current.type != EventType.Repaint || Find.CurrentMap != map) return;
            int now = Find.TickManager.TicksGame;
            speeches.RemoveAll(s => s.Over(now));
            // Zoomed out far (the game's Far and Furthest), nothing is said over anyone: the words keep their size on
            // screen, so there they would cover too much of the map (the user, 2026-11-13).
            if (Find.CameraDriver.CurrentZoom >= CameraZoomRange.Far) return;
            for (int i = 0; i < speeches.Count; i++)
            {
                try { speeches[i].Draw(now); }
                catch (Exception e)
                {
                    Log.ErrorOnce($"{ManaOdysseyMod.LogPrefix} a casting speech could not draw: {e}", 77120635);
                    speeches.RemoveAt(i--);
                }
            }
        }

        /// <summary>Runs an action that many ticks from now; now, if none.</summary>
        public void After(int ticks, Action action)
        {
            if (action == null) return;
            if (ticks <= 0) action();
            else timed.Add(new Timed { tick = Find.TickManager.TicksGame + ticks, action = action });
        }

        public void Launch(SpellProjectile projectile)
        {
            flying.Add(projectile);
        }

        /// <summary>The spells in the air and the beams held here (AntiMagic reads them).</summary>
        internal List<SpellProjectile> Flying => flying;
        internal List<HeldBeam> Beams => beams;

        internal void Hold(HeldBeam beam)
        {
            if (!beams.Contains(beam)) beams.Add(beam);
        }

        internal void Unhold(HeldBeam beam)
        {
            beams.Remove(beam);
            SpellClash.EndStruggle(beam);
        }

        internal void Watch(CompManaCast comp)
        {
            if (!preparing.Contains(comp)) preparing.Add(comp);
        }

        // Frames, not ticks: aiming goes on while the game is paused.
        public override void MapComponentUpdate()
        {
            for (int i = preparing.Count - 1; i >= 0; i--)
            {
                bool keep;
                try { keep = preparing[i].WatchPrepared(); }
                catch (Exception e) { Log.Error($"{ManaOdysseyMod.LogPrefix} a prepared circle threw: {e}"); keep = false; }
                if (!keep) preparing.RemoveAt(i);
            }
            try { DrawSenses(); }
            catch (Exception e) { Log.ErrorOnce($"{ManaOdysseyMod.LogPrefix} Mana Sense could not draw: {e}", 77120632); }
        }

        public override void MapComponentTick()
        {
            BurningPawns.Tick(map);
            ManaCastAI.Tick(map);
            if (ManaDomain.Active.Count > 1 || DomainClashes.Any)
            {
                try { DomainClashes.Tick(map); }
                catch (Exception e) { Log.ErrorOnce($"{ManaOdysseyMod.LogPrefix} a domain clash threw: {e}", 77120640); }
            }
            Crafting.PotionDrinking.Tick(map);
            for (int i = levitating.Count - 1; i >= 0; i--)
            {
                HediffComp_Levitate up = levitating[i];
                Pawn flier = up.Pawn;
                if (flier == null || !flier.Spawned || flier.Map != map || flier.Dead || !flier.health.hediffSet.hediffs.Contains(up.parent))
                {
                    levitating.RemoveAt(i);
                    continue;
                }
                try { Levitation.Tick(up); }
                catch (Exception e) { Log.ErrorOnce($"{ManaOdysseyMod.LogPrefix} Levitate could not keep {flier} up: {e}", 77120633); }
            }
            if (timed.Count > 0)
            {
                int now = Find.TickManager.TicksGame;
                // Collected first, in the order they were booked: an action may book more.
                for (int i = 0; i < timed.Count; i++)
                {
                    if (timed[i].tick > now) continue;
                    due.Add(timed[i].action);
                    timed.RemoveAt(i);
                    i--;
                }
                for (int i = 0; i < due.Count; i++)
                {
                    try { due[i](); }
                    catch (Exception e) { Log.Error($"{ManaOdysseyMod.LogPrefix} a Mana Cast action threw: {e}"); }
                }
                due.Clear();
            }
            // Null fields (AntiMagic) break what flies into them before it can land, silence, unmake, and run out.
            if (antiMagic == null) antiMagic = MapComponent_AntiMagic.Of(map);
            if (antiMagic != null && antiMagic.fields.Count > 0)
            {
                bool caught;
                try { caught = antiMagic.BeforeFlights(flying, beams); }
                catch (Exception e) { Log.ErrorOnce($"{ManaOdysseyMod.LogPrefix} a null field threw: {e}", 77120641); caught = true; }
                if (caught) flying.RemoveAll(p => p.broken);
            }
            for (int i = flying.Count - 1; i >= 0; i--)
            {
                bool landed;
                try { landed = flying[i].Tick(map); }
                catch (Exception e) { Log.Error($"{ManaOdysseyMod.LogPrefix} a spell in flight threw: {e}"); landed = true; }
                if (landed) flying.RemoveAt(i);
            }
            // Spells of hostile sides that met in the air on the way they just flew, or met a beam (SpellClash).
            if (flying.Count > 1 || beams.Count > 0)
            {
                bool broke;
                try { broke = SpellClash.Resolve(flying, beams, map); }
                catch (Exception e) { Log.ErrorOnce($"{ManaOdysseyMod.LogPrefix} a spell clash threw: {e}", 77120636); broke = true; }
                if (broke) flying.RemoveAll(p => p.broken);
            }
        }
    }
}
