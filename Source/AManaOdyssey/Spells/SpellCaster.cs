using System.Collections.Generic;
using ManaOdyssey.Vfx;
using ManaOdyssey.Vfx.Core;
using UnityEngine;
using Verse;

namespace ManaOdyssey
{
    /// <summary>One play of a spell's looks: which effect, when, where, at what size, when it is let go.</summary>
    public sealed class SpellPlay
    {
        public enum Ride : byte { None, Caster, Target }

        public SpellStep step;
        /// <summary>Seconds after the cast begins.</summary>
        public float start;
        /// <summary>A flight (<see cref="travel"/> seconds from a to b) or a beam laid from a to b.</summary>
        public bool flies, span;
        public float travel;
        public Vector3 a, b, bend;
        /// <summary>A placed effect: where, and which way it faces.</summary>
        public Vector3 pos;
        public float rotation;
        /// <summary>What it rides (the caster, or a pawn it was cast on), this far off it.</summary>
        public Ride ride;
        public Vector3 fore;
        /// <summary>Its step's scale times the potency's growth (the level is the player's).</summary>
        public float scale;
        /// <summary>Seconds after it starts that a loop is let go; -1: never by the plan.</summary>
        public float release = -1f;
        /// <summary>Upright, facing <see cref="aim"/> (a circle held in front).</summary>
        public bool stand;
        public float aim;
    }

    /// <summary>
    /// Plays a spell's effects in the game: every step of a <see cref="SpellDef"/>,
    /// at its place and at its moment.
    ///
    /// This is the game's twin of the studio's stageForSpell (VfxForge/studio/
    /// studio.js): the same steps, the same rules for when one starts and when a
    /// held effect lets go. All the timing is worked out when the cast begins,
    /// from the Defs alone (<see cref="Plan"/>), and then scheduled on the map's
    /// VFX clock (game time: it pauses and fast-forwards with the game). The
    /// Spellforge's rehearsal plays the same plan inside its window.
    ///
    /// It only shows the spell. Nothing here deals damage, starts a fire or
    /// costs anything: a real cast is a <see cref="SpellRun"/>.
    /// </summary>
    public static class SpellCaster
    {
        /// <summary>
        /// Casts <paramref name="spell"/> from <paramref name="caster"/> at <paramref name="target"/>.
        /// For a Self spell the target is ignored. <paramref name="level"/> is the spell level, 1 to 5;
        /// <paramref name="potency"/> draws everything sqrt(potency) larger, as a real cast does
        /// (<see cref="SpellContext.VisualScale"/>) and as the studio's Potency slider does. (It was not
        /// passed until 2026-10-23: the dev Magic tab's potency changed nothing in a looks-only spell.)
        /// </summary>
        public static void Cast(Pawn caster, SpellDef spell, LocalTargetInfo target, int level = 1, float potency = 1f)
        {
            if (caster == null || !caster.Spawned || spell == null || spell.steps.NullOrEmpty()) return;
            Map map = caster.Map;
            MapComponent_Vfx vfx = map.GetComponent<MapComponent_Vfx>();
            if (vfx == null) return;
            Warm(spell);

            bool self = spell.target == SpellTarget.Self || !target.IsValid;
            Vector3 from = caster.DrawPos;
            // Only a Pawn spell holds on to who was clicked; a Cell spell lands on the spot.
            Thing targetThing = self ? caster : spell.target == SpellTarget.Pawn ? target.Thing : null;
            Vector3 target0 = self ? from : (targetThing != null && targetThing.Spawned ? targetThing.DrawPos : target.Cell.ToVector3Shifted());
            from.y = 0f; target0.y = 0f;

            foreach (SpellPlay p in Plan(spell, from, target0, level, potency, Rand.Bool))
            {
                SpellPlay play = p;
                Schedule(vfx, play.start, () =>
                {
                    SpellStep s = play.step;
                    VfxHandle handle;
                    if (play.flies)
                    {
                        handle = play.span
                            ? VfxPlayer.PlaySpan(s.fx, map, play.a, play.b, play.scale, level)
                            : VfxPlayer.PlayTravel(s.fx, map, play.a, play.b, play.travel, play.scale, level, 0, play.bend);
                    }
                    else
                    {
                        // What is cast at the target stays where the target stood when the spell
                        // was cast: a pillar, a crater, a scorch mark are on the ground, and must
                        // not slide after someone who walks off. Only a step marked <follow> (a
                        // buff that sits on a person) rides the targeted pawn. An effect on the
                        // caster follows the caster; a row of copies never follows anyone.
                        Thing anchor = play.ride == SpellPlay.Ride.Caster ? caster : play.ride == SpellPlay.Ride.Target ? targetThing as Pawn : null;
                        if (anchor != null && anchor.Spawned && anchor.Map == map)
                        {
                            handle = VfxPlayer.PlayAttached(s.fx, anchor, play.rotation, play.scale, level);
                            handle.SetOffset(play.fore);
                        }
                        else
                            handle = VfxPlayer.Play(s.fx, map, play.pos, play.rotation, play.scale, level);
                        if (play.stand) handle.Stand(play.aim);
                    }
                    if (s.quiet) handle.Quiet();
                    if (play.release >= 0f) handle.ReleaseAt(play.release);
                });
            }
        }

        /// <summary>
        /// Works the whole of a spell's looks out ahead: every play of every step, cast from
        /// <paramref name="from"/> at <paramref name="target0"/> (ground points, y 0). Random choices (where
        /// a stream scatters, which side a curve swings) come from Rand, as on the map.
        /// </summary>
        public static List<SpellPlay> Plan(SpellDef spell, Vector3 from, Vector3 target0, int level, float potency, bool rightFirst)
        {
            var plays = new List<SpellPlay>();
            if (spell?.steps == null) return plays;
            Vector3 line = target0 - from;
            line.y = 0f;
            // Degrees clockwise from north; a Self spell faces north, as an effect does by default.
            float aimAngle = line.sqrMagnitude > 0.0001f ? line.AngleFlat() : 0f;
            // The same aim as a unit vector, and the direction across it (for a wall).
            Vector3 aim = line.sqrMagnitude > 0.0001f ? line.normalized : new Vector3(0f, 0f, 1f);
            var across = new Vector3(aim.z, 0f, -aim.x);

            var marks = new Dictionary<string, float>();
            // A step launched again and again (<every>) has a moment for each launch: when that one lands, and how far
            // from the target. What comes after such a step plays once for each of them.
            var streams = new Dictionary<string, List<KeyValuePair<float, Vector3>>>();
            // How much larger than written everything is drawn at this level: what is held out in front of the
            // caster (<ahead>, <spread>) is that much further out and wider, as its picture is.
            float size = SpellContext.PotencySize(potency);
            float grow = VfxLevels.Scale(level) * size;
            foreach (SpellStep step in spell.steps)
            {
                VfxComp comp = step.fx?.Comp;
                if (comp == null)
                {
                    // A step with no picture at all (a Spellforge spell's marker) is only a moment: when it would start.
                    if (step.fx == null && step.id != null)
                    {
                        if (step.after == null) marks[step.id] = step.delay;
                        else if (marks.TryGetValue(SpellStep.Moment(step.after), out float m0)) marks[step.id] = m0 + step.delay;
                    }
                    continue;       // a Def that failed to parse has already said so in the log
                }

                float t0 = step.delay;
                List<KeyValuePair<float, Vector3>> landings = null;
                if (step.after != null)
                {
                    // "spear/end" is where a flight finally stops: here, where it lands (a picture plays no piercing).
                    string after = SpellStep.Moment(step.after);
                    if (!marks.TryGetValue(after, out float mark)) continue;   // reported by SpellDef.ConfigErrors
                    t0 += mark;
                    streams.TryGetValue(after, out landings);
                }
                bool flies = step.to != SpellAnchor.None;
                float travel = flies && !step.span ? Mathf.Max(step.flight, 0.001f) : 0f;
                // A row of copies, or a stream of launches: never both (a row is placed, a stream flies).
                bool stream = travel > 0f && step.every > 0f && step.hold > 0f;
                int copies = stream ? 1 + Mathf.FloorToInt(step.hold / step.every)
                    : step.line != null ? Mathf.Max(1, step.line.count) : 1;
                List<KeyValuePair<float, Vector3>> lands = stream && step.id != null ? new List<KeyValuePair<float, Vector3>>() : null;
                if (lands != null) streams[step.id] = lands;
                int times = landings != null ? landings.Count : 1;

                for (int n = 0; n < times; n++)
                for (int k = 0; k < copies; k++)
                {
                    float start = landings != null ? landings[n].Key + step.delay : t0;
                    if (stream) start += k == 0 ? 0f : (k + Rand.Range(-0.25f, 0.25f)) * step.every;
                    else if (step.line != null) start += k * step.line.stagger;
                    // Where "the target" is for this play: the spot, or where the flight it follows came down.
                    Vector3 to = landings != null ? target0 + landings[n].Value : target0;

                    // When a looping effect is let go, in seconds after it starts.
                    float release = -1f;
                    if (comp.hasLoop)
                    {
                        if (step.releaseAt != null && marks.TryGetValue(step.releaseAt, out float at)) release = Mathf.Max(0f, at - start);
                        else if (travel > 0f) release = travel;
                        else if (step.hold > 0f) release = (float)VfxEvaluator.GracefulRelease(comp, comp.loopEnd + step.hold);
                        else release = (float)comp.loopEnd;     // build, one pass of the loop, let go
                    }

                    if (k == 0 && n == 0 && step.id != null)
                    {
                        marks[step.id] = start + (step.mark >= 0f ? step.mark : travel > 0f ? travel : comp.hasLoop ? release : 0f);
                    }

                    var play = new SpellPlay { step = step, start = start, release = release, scale = step.scale * size, flies = flies, span = step.span, travel = travel };
                    float side = !stream && step.line != null ? (k - (copies - 1) / 2f) * step.line.spacing : 0f;
                    if (flies)
                    {
                        // A flight is worked out now, so that what follows it knows where it lands.
                        Vector3 a = Where(step.from == SpellAnchor.None ? SpellAnchor.Caster : step.from, step, from, to);
                        Vector3 b = Where(step.to, step, from, to);
                        if (travel > 0f)
                        {
                            if (step.from == SpellAnchor.None || step.from == SpellAnchor.Caster) a = step.LeavesFrom(a, b, grow);
                            Vector3 meant = b;
                            b = step.Scattered(b);
                            play.bend = step.BendFor(a, b, k, rightFirst);
                            if (lands != null) lands.Add(new KeyValuePair<float, Vector3>(start + travel, to - target0 + (b - meant)));
                        }
                        // A beam with <ahead> starts in front of the caster too.
                        else if ((step.from == SpellAnchor.None || step.from == SpellAnchor.Caster) && step.ahead > 0f) a += aim * step.AheadAt(grow);
                        play.a = a;
                        play.b = b;
                    }
                    else
                    {
                        play.rotation = step.aim || step.stand ? aimAngle : 0f;
                        // <ahead>: in front of the caster's hands instead of under their feet.
                        play.fore = step.at == SpellAnchor.Caster && step.ahead > 0f ? aim * step.AheadAt(grow) : Vector3.zero;
                        play.ride = copies > 1 ? SpellPlay.Ride.None
                            : step.at == SpellAnchor.Caster ? SpellPlay.Ride.Caster
                            : step.at == SpellAnchor.Target && step.follow ? SpellPlay.Ride.Target
                            : SpellPlay.Ride.None;
                        play.pos = Where(step.at, step, from, to) + play.fore + across * side;
                        play.stand = step.stand;
                        play.aim = aimAngle;
                    }
                    plays.Add(play);
                }
            }
            return plays;
        }

        /// <summary>
        /// Says a spell is about to be cast, so the atlases of all its steps are
        /// read into memory over the next frames, in the order the steps play.
        /// Call it as early as the cast is known: when the player starts aiming,
        /// when a pawn takes the casting job. <see cref="Cast"/> calls it too, which
        /// covers the flight and the impact while the cast circle plays. Costs
        /// nothing when the spell is already in memory.
        /// </summary>
        public static void Warm(SpellDef spell)
        {
            if (spell == null || spell.steps == null) return;
            foreach (SpellStep step in spell.steps)
                if (step?.fx != null) VfxTextures.Warm(step.fx);
        }

        /// <summary>
        /// Only its cast circle: the one thing a cast shows the moment it is ordered, with no time to read it in. Asked
        /// while the mouse is on the spell's button, so a click finds it in memory.
        /// </summary>
        public static void WarmCircle(SpellDef spell)
        {
            if (spell?.steps == null) return;
            foreach (SpellStep step in spell.steps)
                if (step?.fx != null && step.after == null && step.id == ManaCastUtility.CastMark) { VfxTextures.Warm(step.fx); return; }
        }

        private static Vector3 Where(SpellAnchor anchor, SpellStep step, Vector3 caster, Vector3 target)
        {
            switch (anchor)
            {
                case SpellAnchor.Target: return target + step.Offset3;
                case SpellAnchor.Sky: return target + new Vector3(step.sky.x, 0f, step.sky.y) + step.Offset3;
                default: return caster;
            }
        }

        private static void Schedule(MapComponent_Vfx vfx, float seconds, System.Action action)
        {
            if (seconds <= 0f) action();
            else vfx.After(seconds, action);
        }
    }
}
