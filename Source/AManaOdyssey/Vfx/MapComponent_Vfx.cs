using System;
using System.Collections.Generic;
using ManaOdyssey.Vfx.Core;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace ManaOdyssey.Vfx
{
    /// <summary>
    /// One playing effect. Holds no animation state at all: an instance is a
    /// Def, a seed, a place and an age, and every frame is computed from those
    /// by <see cref="VfxEvaluator"/>. That is why the Forge studio can scrub an
    /// effect and why the game shows the same picture at any frame rate.
    /// </summary>
    public sealed class VfxInstance
    {
        internal int id;
        internal VfxDef def;
        internal Vector3 pos;              // x and z used; y comes from the layer's plane
        internal VfxInstanceState state;
        internal int startTick;
        internal Thing attachedTo;
        internal int nextShake;            // index of the first camera shake not fired yet
        internal bool dead;
        internal bool over;                // taken off the list, however it ended: it plays no more (VfxHandle.Over)
        internal float fade = 1f;          // what is left of a dismissed effect, 1 to 0
        internal float fadeRate;           // per real second; above 0 once dismissed
        internal bool unpaused;            // also runs while the game is paused
        internal double lead;              // seconds it ran while the game did not
        internal double rate = 1.0;        // how fast it plays until it lets go (VfxHandle.Pace): a cast circle hurried by its caster
        internal bool standing;            // drawn upright, facing its rotation: see VfxStanding
        internal Vector3 offset;           // where it sits from the thing it follows
        internal bool quiet;               // plays without its impact frame and shakes (a copy of a step: the first one does)
        internal int nextSound;            // index of the first sound cue not played yet
        internal Sustainer hum;            // its loop sound, while it loops
        internal bool silent;              // plays without any sound (a hediff's picture shown again)
        internal bool tinted;              // its "a:", "b:" and "ab:" layers drawn in these two colours (VfxTints)
        internal Color tintA, tintB;
        internal List<GroundCut> cuts;     // where its ground gives way (a Mana Domain clashing): VfxGround
    }

    /// <summary>
    /// A reference to a playing effect. Cheap to copy, safe to keep after the
    /// effect has ended (every call just does nothing).
    /// </summary>
    public struct VfxHandle
    {
        internal VfxInstance instance;
        internal int id;

        /// <summary>True while the effect is still playing. A dismissed effect is already gone for its owner.</summary>
        public bool Alive => instance != null && instance.id == id && !instance.dead && instance.fadeRate <= 0f;

        /// <summary>
        /// True once the effect plays no more, however it ended. An effect that ran to its end by itself is still
        /// <see cref="Alive"/> (a hediff's one-shot picture is shown once because of it), so whatever goes on working
        /// for an effect each tick asks this: SpellRun.Join re-laid every finished beam for the rest of the session.
        /// </summary>
        public bool Over => instance == null || instance.id != id || instance.over;

        /// <summary>
        /// Seconds the effect has been playing, by the game's ticks: what its
        /// own animation calls its age (the unit of <see cref="ReleaseAt"/>).
        /// </summary>
        public double Age
        {
            get
            {
                if (!Alive) return 0.0;
                double byTicks = (Find.TickManager.TicksGame - instance.startTick) / 60.0 * instance.rate + instance.lead;
                return Math.Max(byTicks, instance.state.age);
            }
        }

        /// <summary>
        /// Plays the effect <paramref name="rate"/> times as fast from now until it leaves its loop; its outro then
        /// plays as drawn. For a cast circle whose caster casts faster or slower than the spell's own time
        /// (SpellRun.TimeTheCast): the same turns, in the caster's time. Drawn by this side only, like
        /// <see cref="Stand"/> (the studio's twin: a play's `pace`, studio.js).
        /// </summary>
        public void Pace(double rate)
        {
            if (!Alive || rate <= 0.0 || rate == instance.rate) return;
            instance.lead = Age;        // its age so far stands; the new pace counts from this tick
            instance.startTick = Find.TickManager.TicksGame;
            instance.rate = rate;
        }

        /// <summary>
        /// Lets a looping effect leave its loop. By default it finishes the
        /// cycle it is in and then plays its outro; with <paramref name="immediate"/>
        /// it cuts to the outro now (a projectile that just hit something).
        /// Does nothing to an effect without a loop.
        /// </summary>
        public void Release(bool immediate = false)
        {
            if (!Alive) return;
            VfxComp comp = instance.def.Comp;
            if (comp == null || !comp.hasLoop || !double.IsPositiveInfinity(instance.state.release)) return;
            double age = instance.state.age;
            instance.state.release = immediate ? age : VfxEvaluator.GracefulRelease(comp, age);
        }

        /// <summary>
        /// Books the moment a looping effect leaves its loop, in seconds of its
        /// own age. For a caller that knows the timing ahead (the steps of a
        /// spell): the effect then cuts to its outro on that exact moment of its
        /// animation, whatever the frame rate, where calling Release from a
        /// timer would land up to a frame late. A moment already past releases now.
        /// </summary>
        public void ReleaseAt(double seconds)
        {
            if (!Alive) return;
            VfxComp comp = instance.def.Comp;
            if (comp == null || !comp.hasLoop || !double.IsPositiveInfinity(instance.state.release)) return;
            instance.state.release = Math.Max(seconds, instance.state.age);
        }

        /// <summary>Removes the effect at once, with no outro.</summary>
        public void Stop()
        {
            if (Alive) instance.dead = true;
        }

        /// <summary>
        /// Takes the effect away with a short fade, for something that was
        /// called off: Stop would pop, and Release would play an outro that
        /// says the opposite (a cast circle's outro is the spell going off).
        /// The fade runs in real time, so it also goes while the game is paused.
        /// </summary>
        public void Dismiss(float seconds = 0.22f)
        {
            if (!Alive) return;
            if (seconds <= 0f) { instance.dead = true; return; }
            instance.fadeRate = 1f / seconds;
        }

        /// <summary>
        /// Makes the effect run while the game is paused too. Only for an
        /// effect that answers the player and not the world: the circle of a
        /// spell being aimed. Turn it off once it belongs to the world again.
        /// </summary>
        public void RunWhilePaused(bool on)
        {
            if (Alive) instance.unpaused = on;
        }

        /// <summary>Moves the effect. Particles already shed stay relative to it.</summary>
        public void SetPosition(Vector3 pos)
        {
            if (Alive) instance.pos = pos;
        }

        /// <summary>Degrees clockwise, 0 = north, as Vector3.AngleFlat reports.</summary>
        public void SetRotation(float degrees)
        {
            if (Alive) instance.state.rot = degrees;
        }

        /// <summary>
        /// STANDS the effect up, facing <paramref name="degrees"/>: a circle
        /// held out in front of a caster instead of one lying under their
        /// feet. It is laid out as always and then drawn flattened along
        /// that direction (<see cref="VfxStanding"/>), so everything in it
        /// still turns in its own plane. Call it again to turn it.
        /// </summary>
        /// <summary>Plays it without its impact frame and what is drawn over one: one of several copies of a step.</summary>
        public void Quiet()
        {
            if (Alive) instance.quiet = true;
        }

        /// <summary>Plays it without its sounds: a picture shown again (an aura coming back from under another).</summary>
        public void Silence()
        {
            if (!Alive) return;
            instance.silent = true;
            if (instance.hum != null) { instance.hum.End(); instance.hum = null; }
        }

        /// <summary>Where its ground gives way to another (two Mana Domains clashing): replaces the last cuts; none clears them.</summary>
        public void SetCuts(List<GroundCut> list)
        {
            if (!Alive) return;
            if (list == null || list.Count == 0) { instance.cuts = null; return; }
            if (instance.cuts == null) instance.cuts = new List<GroundCut>(list.Count);
            instance.cuts.Clear();
            instance.cuts.AddRange(list);
        }

        /// <summary>Draws its "a:" layers in <paramref name="a"/>, its "b:" layers in <paramref name="b"/> and its "ab:" layers halfway (VfxTints).</summary>
        public void Tint(Color a, Color b)
        {
            if (!Alive) return;
            instance.tinted = true;
            instance.tintA = a;
            instance.tintB = b;
        }

        public void Stand(float degrees)
        {
            if (!Alive) return;
            instance.standing = true;
            instance.state.rot = degrees;
        }

        /// <summary>
        /// Makes an effect that was played at a spot follow a thing from now
        /// on, as <see cref="VfxPlayer.PlayAttached"/> does from the start.
        /// </summary>
        public void Follow(Thing thing)
        {
            if (Alive && thing != null && thing.Spawned) instance.attachedTo = thing;
        }

        /// <summary>For an effect that follows a thing: where it sits from that thing (in front of its hands).</summary>
        public void SetOffset(Vector3 offset)
        {
            if (!Alive) return;
            offset.y = 0f;
            instance.offset = offset;
        }

        /// <summary>
        /// Lays a beam (<see cref="VfxPlayer.PlaySpan"/>) along a new line:
        /// what it joins has moved. Its span layers stretch over the new line
        /// from the next frame on.
        /// </summary>
        public void Span(Vector3 from, Vector3 to)
        {
            if (!Alive) return;
            Vector3 line = to - from;
            line.y = 0f;
            if (line.sqrMagnitude < 0.0001f) return;
            instance.pos = from;
            instance.state.rot = line.AngleFlat();
            instance.state.travelX = line.x;
            instance.state.travelY = line.z;
        }

        /// <summary>
        /// Gives a flight a new place to arrive at, while it flies: what it
        /// was thrown at has moved. It keeps its bend and its timing, so it
        /// still arrives when it was going to. What it has already shed moves
        /// a little with it; over the length of a flight that does not show.
        /// </summary>
        public void Retarget(Vector3 to)
        {
            if (!Alive || instance.state.travelTime <= 0) return;
            instance.state.travelX = to.x - instance.pos.x;
            instance.state.travelY = to.z - instance.pos.z;
        }
    }

    /// <summary>
    /// Plays VfxDefs on a map. RimWorld creates one of these per map on its
    /// own; nothing registers it.
    ///
    /// Nothing here is saved. Effects are seconds long, so a save taken mid
    /// effect simply loads without it. Anything that keeps a looping effect
    /// alive (an aura, a channelled spell) owns the job of starting it again.
    /// </summary>
    [StaticConstructorOnStartup]   // it holds Unity assets in static fields (RimWorld 1.7 warns otherwise)
    public class MapComponent_Vfx : MapComponent
    {
        private struct Delayed
        {
            public float seconds;
            public Action action;
        }

        private readonly List<VfxInstance> instances = new List<VfxInstance>();
        private readonly List<Delayed> delayed = new List<Delayed>();
        private readonly VfxDrawList draws = new VfxDrawList();
        // Created on first draw: Unity objects must be made on the main thread,
        // and a map (with its components) can be constructed while loading.
        private static MaterialPropertyBlock block;
        private static int nextId = 1;

        // Altitude step between two quads of one effect, and between two
        // effects. Transparent quads are sorted by altitude and never
        // depth-tested against each other, so these only have to be distinct
        // floats at the heights involved (about 4 and 10).
        private const float QuadStep = 0.00002f;
        private const float InstanceStep = 0.0000012f;
        // How far outside the view an effect is still evaluated, in cells.
        private const int ViewMargin = 14;

        public MapComponent_Vfx(Map map) : base(map) { }

        public int ActiveCount => instances.Count;

        internal VfxHandle Add(VfxDef def, Vector3 pos, float rotation, float scale, Vector3 travel, float travelSeconds, uint seed, int level = 1, Vector3 bend = default(Vector3))
        {
            if (def == null || def.Comp == null) return default(VfxHandle);
            var inst = new VfxInstance
            {
                id = nextId++,
                def = def,
                pos = pos,
                startTick = Find.TickManager.TicksGame,
            };
            inst.state.age = 0;
            inst.state.release = double.PositiveInfinity;
            inst.state.seed = seed != 0 ? seed : unchecked((uint)inst.id * 2654435761u) ^ (uint)inst.startTick;
            inst.state.rot = rotation;
            inst.state.scale = scale;
            inst.state.travelX = travel.x;
            inst.state.travelY = travel.z;
            inst.state.travelTime = travelSeconds;
            inst.state.bendX = bend.x;
            inst.state.bendY = bend.z;
            inst.state.level = level;
            instances.Add(inst);
            // Its atlases are asked for now, all of them: a layer that only appears a second into the effect then finds
            // its own already read, where it used to be read on the frame it first showed.
            VfxTextures.Warm(def);
            return new VfxHandle { instance = inst, id = inst.id };
        }

        internal void Attach(VfxHandle handle, Thing thing)
        {
            if (handle.Alive) handle.instance.attachedTo = thing;
        }

        /// <summary>Runs an action after some game time (paused time does not count).</summary>
        public void After(float seconds, Action action)
        {
            if (action != null) delayed.Add(new Delayed { seconds = seconds, action = action });
        }

        public override void MapComponentUpdate()
        {
            // Before the early return: atlases are warmed and dropped on every map, playing or not.
            VfxTextures.Update();
            if (instances.Count == 0 && delayed.Count == 0) return;

            // Game seconds this frame. Smooth at any frame rate, 0 while paused,
            // faster on fast-forward, the same clock vanilla flecks run on.
            TickManager ticks = Find.TickManager;
            float dt = Time.deltaTime * ticks.TickRateMultiplier;
            int now = ticks.TicksGame;

            for (int i = delayed.Count - 1; i >= 0; i--)
            {
                Delayed d = delayed[i];
                d.seconds -= dt;
                if (d.seconds > 0f) { delayed[i] = d; continue; }
                delayed.RemoveAt(i);
                try { d.action(); }
                catch (Exception e) { Log.Error($"{ManaOdysseyMod.LogPrefix} delayed VFX action threw: {e}"); }
            }

            bool drawing = WorldRendererUtility.DrawingMap && Find.CurrentMap == map;
            CellRect view = drawing ? Find.CameraDriver.CurrentViewRect.ExpandedBy(ViewMargin) : default(CellRect);

            for (int i = instances.Count - 1; i >= 0; i--)
            {
                VfxInstance inst = instances[i];
                VfxComp comp = inst.def.Comp;
                if (inst.dead || comp == null) { Hush(inst); inst.over = true; instances.RemoveAt(i); continue; }
                if (inst.fadeRate > 0f)
                {
                    inst.fade -= Time.deltaTime * inst.fadeRate;
                    if (inst.fade <= 0f) { Hush(inst); inst.over = true; instances.RemoveAt(i); continue; }
                }
                else if (inst.unpaused && dt <= 0f)
                {
                    inst.lead += Time.deltaTime;
                }

                // Advance smoothly, but never drift from the tick count: when
                // the game cannot keep up with its speed setting, game time is
                // what the effect must follow, not wall time.
                double tickAge = (now - inst.startTick) / 60.0 * inst.rate + inst.lead;
                double age = inst.state.age + dt * inst.rate;
                if (age < tickAge) age = tickAge;
                else if (age > tickAge + inst.rate / 60.0) age = tickAge + inst.rate / 60.0;
                // A hurried effect (VfxHandle.Pace) is itself again from the moment it lets go.
                if (inst.rate != 1.0 && age >= inst.state.release)
                {
                    age = inst.state.release;
                    inst.lead = age;
                    inst.startTick = now;
                    inst.rate = 1.0;
                }
                inst.state.age = age;

                if (VfxEvaluator.IsFinished(comp, age, inst.state.release))
                {
                    Hush(inst);
                    inst.over = true;
                    instances.RemoveAt(i);
                    continue;
                }

                Thing anchor = inst.attachedTo;
                if (anchor != null)
                {
                    if (anchor.Spawned && anchor.Map == map)
                    {
                        inst.pos = anchor.DrawPos + inst.offset;
                    }
                    else
                    {
                        // The thing it followed is gone: let go, and let a loop wind down.
                        inst.attachedTo = null;
                        new VfxHandle { instance = inst, id = inst.id }.Release(immediate: true);
                    }
                }

                bool shown = false;
                if (drawing)
                {
                    double f = TravelFraction(ref inst.state), swing = 2 * f * (1 - f);       // a bent flight is off its line by this much of its bend
                    float x = inst.pos.x + (float)(inst.state.travelX * f + inst.state.bendX * swing);
                    float z = inst.pos.z + (float)(inst.state.travelY * f + inst.state.bendY * swing);
                    // The view already carries ViewMargin; an effect that says it reaches further gets the rest.
                    float more = Mathf.Max(0f, inst.def.reach - ViewMargin);
                    shown = x >= view.minX - more && x <= view.maxX + 1 + more && z >= view.minZ - more && z <= view.maxZ + 1 + more;
                }

                // Shakes are consumed whether or not they are felt, so an effect
                // the camera pans onto late does not replay its opening hit.
                VfxShake[] shakes = inst.def.Shakes;
                if (shakes != null && inst.nextShake < shakes.Length && inst.fadeRate <= 0f && !inst.quiet) FireShakes(inst, comp, shakes, shown);

                // Sounds keep to the same timeline as the shakes, heard or not (the game fades them with distance).
                if (!inst.silent && inst.fadeRate <= 0f)
                {
                    VfxSoundCue[] cues = inst.def.sounds;
                    if (cues != null && inst.nextSound < cues.Length) FireSounds(inst, comp, cues);
                    if (inst.def.loopSound != null) Hum(inst, comp);
                }
                else Hush(inst);

                // An effect playing out of sight may be panned onto at any moment: its atlases stay.
                if (shown)
                {
                    Draw(inst, comp);
                    if (inst.def.ground != null) VfxGround.Draw(inst);
                    if (inst.def.form != null) VfxForm.Draw(inst);
                }
                else VfxTextures.Keep(inst.def);
            }
        }

        // A shake written inside or before the loop fires the first time the
        // effect passes it; one written after the loop waits for the release,
        // like every other part of the outro.
        private static void FireShakes(VfxInstance inst, VfxComp comp, VfxShake[] shakes, bool shown)
        {
            double age = inst.state.age, release = inst.state.release;
            while (inst.nextShake < shakes.Length)
            {
                VfxShake s = shakes[inst.nextShake];
                double at = s.time;
                if (comp.hasLoop && s.time > comp.loopEnd)
                {
                    if (double.IsPositiveInfinity(release)) return;
                    at = release + (s.time - comp.loopEnd);
                }
                if (age < at) return;
                inst.nextShake++;
                if (!shown) continue;
                // The shaker caps the total by the player's own screen-shake setting.
                float mag = s.magnitude * ManaOdysseySettings.Current.cameraShake;       // the player's settings
                if (mag <= 0f) continue;
                CameraShaker shaker = Find.CameraDriver.shaker;
                if (s.seconds > 0f) shaker.DoShake(mag, Mathf.Max(1, Mathf.RoundToInt(s.seconds * 60f)));
                else shaker.DoShake(mag);
            }
        }

        // A sound written inside or before the loop plays the first time the effect passes it; one written after it
        // waits for the release. One passed by more than a quarter second (the effect was not updated) is skipped:
        // late, it would no longer belong to what it marks.
        private const string FrameSound = "MO_Sfx_Generic_Frame";

        private void FireSounds(VfxInstance inst, VfxComp comp, VfxSoundCue[] cues)
        {
            double age = inst.state.age, release = inst.state.release;
            while (inst.nextSound < cues.Length)
            {
                VfxSoundCue c = cues[inst.nextSound];
                double at = c.time;
                if (comp.hasLoop && c.time > comp.loopEnd)
                {
                    if (double.IsPositiveInfinity(release)) return;
                    at = release + (c.time - comp.loopEnd);
                }
                if (age < at) return;
                inst.nextSound++;
                // A quiet copy draws no impact frame, so it sounds none either (make_sfx.py names them so).
                if (inst.quiet && c.sound.defName.StartsWith(FrameSound)) continue;
                if (age - at <= 0.25 * inst.rate) c.sound.PlayOneShot(SoundFor(inst));     // a quarter second of real time
            }
        }

        // Its loop sound, from when it enters its loop until it is let go.
        private void Hum(VfxInstance inst, VfxComp comp)
        {
            double age = inst.state.age;
            if (comp.hasLoop && age >= comp.loopStart && age < inst.state.release)
            {
                if (inst.hum == null || inst.hum.Ended) inst.hum = inst.def.loopSound.TrySpawnSustainer(SoundFor(inst, MaintenanceType.PerFrame));
                inst.hum?.Maintain();
            }
            else Hush(inst);
        }

        private static void Hush(VfxInstance inst)
        {
            if (inst.hum == null) return;
            if (!inst.hum.Ended) inst.hum.End();
            inst.hum = null;
        }

        // Where it is heard: what it follows, else where it is now (a flight's place along its path). A larger effect
        // (spell level, potency) sounds a little lower and louder.
        private SoundInfo SoundFor(VfxInstance inst, MaintenanceType maintenance = MaintenanceType.None)
        {
            TargetInfo at;
            if (inst.attachedTo != null && inst.attachedTo.Spawned) at = new TargetInfo(inst.attachedTo);
            else
            {
                double f = TravelFraction(ref inst.state), swing = 2 * f * (1 - f);
                int x = (int)(inst.pos.x + inst.state.travelX * f + inst.state.bendX * swing);
                int z = (int)(inst.pos.z + inst.state.travelY * f + inst.state.bendY * swing);
                at = new TargetInfo(new IntVec3(Mathf.Clamp(x, 0, map.Size.x - 1), 0, Mathf.Clamp(z, 0, map.Size.z - 1)), map);
            }
            SoundInfo info = SoundInfo.InMap(at, maintenance);
            float s = (float)inst.state.scale;
            info.pitchFactor = Mathf.Clamp(Mathf.Pow(s, -0.2f), 0.75f, 1.15f);
            info.volumeFactor = Mathf.Clamp(Mathf.Pow(s, 0.25f), 0.85f, 1.35f) * ManaOdysseySettings.Current.effectVolume;
            return info;
        }

        private static double TravelFraction(ref VfxInstanceState s)
        {
            if (s.travelTime <= 0) return 0;
            double f = s.age / s.travelTime;
            return f < 0 ? 0 : (f > 1 ? 1 : f);
        }

        private void Draw(VfxInstance inst, VfxComp comp)
        {
            VfxEvaluator.Evaluate(comp, ref inst.state, draws);
            if (draws.n == 0) return;
            VfxEvaluator.Sort(draws);

            if (block == null) block = new MaterialPropertyBlock();
            VfxElementDef[] elements = inst.def.Elements;
            // Impact frames follow the player's setting: 1, under a half, or nothing.
            // The Over modes exist to draw on top of an impact frame, so they follow it too.
            float impact = ManaOdysseyMod.Settings != null ? ManaOdysseyMod.Settings.ImpactStrength : 1f;
            float ground = AltitudeLayer.MoteLow.AltitudeFor() + (inst.id & 15) * InstanceStep;
            float overhead = AltitudeLayer.MoteOverhead.AltitudeFor() + (inst.id & 15) * InstanceStep;
            // A standing effect: every quad of it is flattened along its aim, about its origin, and all of
            // it is drawn over whoever holds it when they face the camera.
            bool stands = inst.standing;
            Matrix4x4 lean = stands ? VfxStanding.Matrix(inst.pos, (float)inst.state.rot) : Matrix4x4.identity;
            if (stands && VfxStanding.Over((float)inst.state.rot)) ground = overhead;
            // ...and it is a little darker near the ground (VfxStanding.Light). The disc is its largest solid
            // quad: where that sits on the screen, flattened, is what "top" and "foot" are measured from.
            bool shade = false;
            float shadeMid = 0f, shadeHalf = 0f, shadeMax = 0f;
            if (stands)
            {
                int disc = -1;
                double size = 0;
                for (int i = 0; i < draws.n; i++)
                {
                    VfxDraw q = draws.d[i];
                    if (q.slot < 0 || q.glow != 0 || q.mode > VfxComp.ModePost) continue;
                    double s = Math.Max(q.w, q.h);
                    if (s > size) { size = s; disc = i; }
                }
                if (disc >= 0)
                {
                    float x = inst.pos.x + (float)draws.d[disc].x, z = inst.pos.z + (float)draws.d[disc].y;
                    shadeMid = lean.m20 * x + lean.m22 * z + lean.m23;
                    shadeHalf = 0.5f * (float)size * Mathf.Sqrt(lean.m20 * lean.m20 + lean.m22 * lean.m22);
                    shadeMax = (float)size * VfxStanding.ShadeReach;
                    shade = shadeHalf > 0.01f;
                }
            }

            byte[] tintRoles = inst.tinted ? VfxTints.RolesOf(inst.def) : null;
            for (int i = 0; i < draws.n; i++)
            {
                VfxDraw d = draws.d[i];
                float alpha = (float)d.a * inst.fade;
                Color tint = tintRoles != null ? VfxTints.For(tintRoles, d.order, inst.tintA, inst.tintB) : Color.white;
                float cr = (float)d.r * tint.r, cg = (float)d.g * tint.g, cb = (float)d.b * tint.b;
                if (d.mode >= VfxComp.ModeInk)
                {
                    if (inst.quiet) continue;
                    alpha *= impact;
                    if (alpha <= 0f) continue;
                    if (VfxComp.IsScreenMode(d.mode))
                    {
                        // Soft keeps the silhouette frames and drops the negative.
                        if (d.mode != VfxComp.ModeInvert || impact >= 1f)
                            VfxScreen.Draw(d.mode, new Color(cr, cg, cb, alpha));
                        continue;
                    }
                }
                VfxElementDef el = elements[d.slot];
                if (el == null) continue;
                Material mat;
                Mesh mesh;
                if (d.glow != 0)
                {
                    mat = el.GlowMaterial(d.mode >= VfxComp.ModeOver);
                    mesh = VfxMeshes.Cell(el.glowGrid.x, el.glowGrid.z, d.frame);
                }
                else
                {
                    mat = el.MaterialFor(d.mode);
                    mesh = VfxMeshes.Cell(el.grid.x, el.grid.z, d.frame);
                }
                if (mat == null) continue;

                var pos = new Vector3(
                    inst.pos.x + (float)d.x,
                    (d.plane == VfxComp.PlaneGround ? ground : overhead) + i * QuadStep,
                    inst.pos.z + (float)d.y);
                Matrix4x4 matrix = Matrix4x4.TRS(pos, Quaternion.AngleAxis((float)d.rot, Vector3.up),
                    new Vector3((float)d.w, 1f, (float)d.h));
                if (stands) matrix = lean * matrix;
                float light = 1f;
                if (shade && Math.Max(d.w, d.h) <= shadeMax)
                {
                    if (Math.Max(d.w, d.h) >= VfxStanding.SplitFrom)
                    {
                        // A large one in pieces, each as light as where its middle is on the screen.
                        int cols = d.glow != 0 ? el.glowGrid.x : el.grid.x, rows = d.glow != 0 ? el.glowGrid.z : el.grid.z;
                        const int n = VfxStanding.Split;
                        for (int pz = 0; pz < n; pz++)
                        {
                            float lz = (pz + 0.5f) / n - 0.5f;
                            for (int px = 0; px < n; px++)
                            {
                                float lx = (px + 0.5f) / n - 0.5f;
                                float k = VfxStanding.Light((matrix.m20 * lx + matrix.m22 * lz + matrix.m23 - shadeMid) / shadeHalf);
                                block.SetColor(ShaderPropertyIDs.Color, new Color(cr * k, cg * k, cb * k, alpha));
                                Graphics.DrawMesh(VfxMeshes.Part(cols, rows, d.frame, px, pz, n), matrix, mat, 0, null, 0, block);
                            }
                        }
                        continue;
                    }
                    light = VfxStanding.Light((matrix.m23 - shadeMid) / shadeHalf);
                }
                block.SetColor(ShaderPropertyIDs.Color, new Color(cr * light, cg * light, cb * light, alpha));
                Graphics.DrawMesh(mesh, matrix, mat, 0, null, 0, block);
            }
        }
    }

    /// <summary>
    /// Quads whose UVs cover one cell of an atlas grid. A flipbook frame is
    /// picked by drawing a different mesh, not by offsetting the material's
    /// texture: that needs nothing from the shader, so it works with every
    /// vanilla shader and costs no extra materials.
    /// </summary>
    public static class VfxMeshes
    {
        private static readonly Dictionary<int, Mesh> cache = new Dictionary<int, Mesh>();

        private static readonly Dictionary<long, Mesh> parts = new Dictionary<long, Mesh>();

        /// <summary>
        /// One piece of a cell's quad: piece (px, pz) of n x n, px from the
        /// west and pz from the south, with the part of the frame that falls
        /// on it. Drawn with the whole quad's matrix it lands where it would
        /// in the whole quad. For a quad that has to change colour across
        /// itself (a standing effect is darker near the ground).
        /// </summary>
        public static Mesh Part(int cols, int rows, int frame, int px, int pz, int n)
        {
            long key = ((long)(cols & 0xff) << 48) | ((long)(rows & 0xff) << 40) | ((long)(frame & 0xffff) << 24)
                | ((long)(n & 0xff) << 16) | ((long)(px & 0xff) << 8) | (long)(pz & 0xff);
            if (parts.TryGetValue(key, out Mesh mesh) && mesh != null) return mesh;

            int col = frame % cols, row = frame / cols;
            float u0 = (float)col / cols, u1 = (float)(col + 1) / cols;
            float vTop = 1f - (float)row / rows, vBottom = 1f - (float)(row + 1) / rows;
            float a0 = (float)px / n, a1 = (float)(px + 1) / n, b0 = (float)pz / n, b1 = (float)(pz + 1) / n;

            mesh = new Mesh { name = $"VfxPart_{cols}x{rows}_{frame}_{px}_{pz}_{n}" };
            mesh.vertices = new[]
            {
                new Vector3(a0 - 0.5f, 0f, b0 - 0.5f), new Vector3(a0 - 0.5f, 0f, b1 - 0.5f),
                new Vector3(a1 - 0.5f, 0f, b1 - 0.5f), new Vector3(a1 - 0.5f, 0f, b0 - 0.5f),
            };
            mesh.uv = new[]
            {
                new Vector2(Mathf.Lerp(u0, u1, a0), Mathf.Lerp(vBottom, vTop, b0)), new Vector2(Mathf.Lerp(u0, u1, a0), Mathf.Lerp(vBottom, vTop, b1)),
                new Vector2(Mathf.Lerp(u0, u1, a1), Mathf.Lerp(vBottom, vTop, b1)), new Vector2(Mathf.Lerp(u0, u1, a1), Mathf.Lerp(vBottom, vTop, b0)),
            };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            parts[key] = mesh;
            return mesh;
        }

        public static Mesh Cell(int cols, int rows, int frame)
        {
            int key = ((cols & 0xff) << 24) | ((rows & 0xff) << 16) | (frame & 0xffff);
            if (cache.TryGetValue(key, out Mesh mesh) && mesh != null) return mesh;

            int col = frame % cols, row = frame / cols;
            float u0 = (float)col / cols, u1 = (float)(col + 1) / cols;
            // Frame 0 is the atlas's top-left; Unity's v runs bottom to top.
            float vTop = 1f - (float)row / rows, vBottom = 1f - (float)(row + 1) / rows;

            mesh = new Mesh { name = $"VfxCell_{cols}x{rows}_{frame}" };
            // Same vertex order as the game's MeshPool.plane10.
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, 0f, -0.5f), new Vector3(-0.5f, 0f, 0.5f),
                new Vector3(0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, -0.5f),
            };
            mesh.uv = new[]
            {
                new Vector2(u0, vBottom), new Vector2(u0, vTop),
                new Vector2(u1, vTop), new Vector2(u1, vBottom),
            };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            cache[key] = mesh;
            return mesh;
        }
    }
}
