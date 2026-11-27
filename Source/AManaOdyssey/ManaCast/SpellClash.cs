using System;
using System.Collections.Generic;
using System.Reflection;
using ManaOdyssey.Core;
using ManaOdyssey.Vfx;
using RimWorld;
using UnityEngine;
using Verse;

namespace ManaOdyssey
{
    /// <summary>
    /// SPELL CLASHES (2026-11-13, the user: spells "with a sort of a projectile logic/missile logic" that "can counter
    /// themselves if the threshold of their damage is similar enough (if the difference is too big, the strongest spells
    /// just destroy the other)"). Two spells in flight from hostile sides that pass within <see cref="Reach"/> of each other
    /// on the way they flew this tick: if the weaker carries at least <see cref="Even"/> of the stronger's damage, both
    /// break where they met; otherwise the stronger flies on and only the weaker breaks. MO_Clash plays there either way,
    /// smaller for a mere breaking: white, in the two spells' colours (<see cref="VfxTints"/>), turned along the first one's
    /// flight. What breaks lands nowhere, so nothing it was to do on landing happens. Only flights that carry damage
    /// clash: a heal or a mana gem in flight passes through. Every number MINE.
    ///
    /// BEAMS too (2026-11-13, the user: "yes build the beam part"): a held beam (<see cref="SpellEffect_Beam"/>) counts its
    /// damage over one second. A bolt flown into an enemy beam meets it where it crosses it, by the same rule: a weak bolt
    /// breaks on the beam, an even one breaks and cuts the beam (its caster lets go), a far stronger one cuts the beam and
    /// flies on. Two enemy beams that meet head-on PUSH: both stop at one point, where MO_Clash_Beam loops, and the stronger
    /// drives that point toward the weaker's caster (faster the further from even they are); when it reaches them their
    /// beam breaks and the other's runs on into them. Even beams stay locked until one caster lets go or runs dry.
    /// </summary>
    public static class SpellClash
    {
        /// <summary>The weaker's share of the stronger's damage that still makes it a clash of equals.</summary>
        public static float Even => ManaOdysseySettings.Current.clashEven;
        /// <summary>Cells: how near two flights must pass to meet (a spell is drawn about a cell wide; mages move, so two aimed
        /// at each other seldom fly on one line).</summary>
        public const float Reach = 1f;
        /// <summary>Cells a second at which the stronger of two beams pushing drives the point where they meet, times how
        /// far from even they are (1 - weaker / stronger). Even, it does not move.</summary>
        public const float PushSpeed = 8f;
        // How nearly two beams must point at each other to push (the cosine of the angle between them, turned round), and
        // how near a caster the point must come to break their beam.
        private const float HeadOn = 0.85f, AtCaster = 0.75f;

        private static VfxDef fx, beamFx;
        private static readonly List<HeldBeam> breaking = new List<HeldBeam>();
        private static readonly Dictionary<Type, FieldInfo> damageField = new Dictionary<Type, FieldInfo>();

        /// <summary>
        /// Once a tick, after the flights have moved: every pair of hostile flights that met, every flight flown into an
        /// enemy beam, every two enemy beams that meet head-on, and the beams already pushing. Broken flights are marked;
        /// true if any was. Light: the cheapest test first (spells of one side never clash), the geometry next, and the
        /// factions' relation only for a pair that did meet.
        /// </summary>
        internal static bool Resolve(List<SpellProjectile> flying, List<HeldBeam> beams, Map map)
        {
            if (!ManaOdysseySettings.Current.clashesEnabled) return false;      // the player's settings
            breaking.Clear();
            for (int i = beams.Count - 1; i >= 0; i--)
                if (beams[i].run == null || !beams[i].run.holding) { EndStruggle(beams[i]); beams.RemoveAt(i); }
            // Most of the time only one side has spells out: then nothing can clash, found in one pass.
            Faction first = null;
            bool mixed = false;
            for (int i = 0; i < flying.Count && !mixed; i++) Side(flying[i].side, ref first, ref mixed);
            for (int i = 0; i < beams.Count && !mixed; i++) Side(beams[i].side, ref first, ref mixed);
            if (!mixed) return false;
            bool any = false;
            for (int i = 0; i < flying.Count; i++)
            {
                SpellProjectile a = flying[i];
                if (a.broken || a.side == null) continue;
                for (int j = i + 1; j < flying.Count && !a.broken; j++)
                {
                    SpellProjectile b = flying[j];
                    if (b.broken || b.side == null || b.side == a.side || !Met(a, b, out Vector3 where)) continue;
                    if (a.Power <= 0f || b.Power <= 0f || !a.side.HostileTo(b.side)) continue;
                    Clash(a, b, where, map);
                    any = true;
                }
                // A flight flown into an enemy beam.
                for (int j = 0; j < beams.Count && !a.broken; j++)
                {
                    HeldBeam b = beams[j];
                    if (b.broken || b.side == null || b.side == a.side || !Crosses(a, b, out Vector3 where)) continue;
                    if (a.Power <= 0f || b.Power <= 0f || !a.side.HostileTo(b.side)) continue;
                    IntoBeam(a, b, where, map);
                    any |= a.broken;
                }
            }
            // Two enemy beams that meet head-on begin to push; those pushing push.
            for (int i = 0; i < beams.Count; i++)
            {
                HeldBeam a = beams[i];
                for (int j = i + 1; j < beams.Count && a.struggle == null && !a.broken; j++)
                {
                    HeldBeam b = beams[j];
                    if (b.broken || b.struggle != null || a.side == null || b.side == null || b.side == a.side) continue;
                    if (!Facing(a, b, out float at) || a.Power <= 0f || b.Power <= 0f || !a.side.HostileTo(b.side)) continue;
                    Begin(a, b, at, map);
                }
            }
            for (int i = 0; i < beams.Count; i++)
            {
                BeamStruggle s = beams[i].struggle;
                if (s != null && s.a == beams[i] && !s.a.broken && !s.b.broken) Push(s);
            }
            // Beams broken this tick let go now, out of the loops above: letting go takes a beam off the list.
            for (int i = 0; i < breaking.Count; i++) breaking[i].run?.EndHold();
            breaking.Clear();
            return any;
        }

        private static void Side(Faction s, ref Faction first, ref bool mixed)
        {
            if (s == null) return;
            if (first == null) first = s;
            else mixed = s != first;
        }

        // Their nearest on the way both flew this tick (each in a straight line from where it was to where it is). Plain
        // floats, and a quick no first: two that are now farther apart than Reach and what both flew could not have met.
        private static bool Met(SpellProjectile a, SpellProjectile b, out Vector3 where)
        {
            where = default(Vector3);
            float ex = a.at.x - b.at.x, ez = a.at.z - b.at.z, near = Reach + a.step + b.step;
            if (ex * ex + ez * ez > near * near) return false;
            float d0x = a.wasAt.x - b.wasAt.x, d0z = a.wasAt.z - b.wasAt.z;
            float vx = a.at.x - a.wasAt.x - (b.at.x - b.wasAt.x), vz = a.at.z - a.wasAt.z - (b.at.z - b.wasAt.z);
            float vv = vx * vx + vz * vz, s = vv > 1e-6f ? Mathf.Clamp01(-(d0x * vx + d0z * vz) / vv) : 0f;
            float mx = d0x + vx * s, mz = d0z + vz * s;
            if (mx * mx + mz * mz > Reach * Reach) return false;
            where = (Vector3.Lerp(a.wasAt, a.at, s) + Vector3.Lerp(b.wasAt, b.at, s)) * 0.5f;
            where.y = 0f;
            return true;
        }

        private static void Clash(SpellProjectile a, SpellProjectile b, Vector3 where, Map map)
        {
            float pa = a.Power, pb = b.Power;
            bool even = Mathf.Min(pa, pb) >= Mathf.Max(pa, pb) * Even;
            SpellProjectile weak = pa < pb ? a : b;
            weak.Break();
            if (even) (weak == a ? b : a).Break();
            Show(where, Way(a), pa, pb, even, ColourOf(a.run.spell?.affinity), ColourOf(b.run.spell?.affinity), map);
        }

        // Where a flight was heading this tick.
        private static Vector3 Way(SpellProjectile p)
        {
            Vector3 dir = p.at - p.wasAt;
            return dir.sqrMagnitude < 1e-6f ? p.to - p.from : dir;
        }

        // MO_Clash where two spells met, turned so that spell A comes up its +y the way it flew, smaller for a breaking.
        private static void Show(Vector3 where, Vector3 dirA, float pa, float pb, bool even, Color a, Color b, Map map)
        {
            fx = fx ?? DefDatabase<VfxDef>.GetNamedSilentFail("MO_Clash");
            if (fx == null) return;
            VfxPlayer.Play(fx, map, where, dirA.AngleFlat(), Size(pa + pb) * (even ? 1f : 0.65f)).Tint(a, b);
        }

        private static float Size(float power) => Mathf.Clamp(Mathf.Sqrt(power / 30f), 0.6f, 2.2f);

        // ── Beams ────────────────────────────────────────────────────────────

        // A flight's way this tick against a beam's line as it is now (its caster to its tip).
        private static bool Crosses(SpellProjectile p, HeldBeam b, out Vector3 where)
        {
            Vector3 from = b.From, tip = b.Tip;
            float gap = Nearest(p.wasAt, p.at, from, tip, out _, out float t);
            where = Vector3.Lerp(from, tip, t);
            where.y = 0f;
            return gap <= Reach * Reach;
        }

        // A bolt flown into a beam: the beam counts what it deals in a second.
        private static void IntoBeam(SpellProjectile p, HeldBeam b, Vector3 where, Map map)
        {
            float pp = p.Power, pb = b.Power;
            bool even = Mathf.Min(pp, pb) >= Mathf.Max(pp, pb) * Even;
            if (even || pp < pb) p.Break();
            if (even || pp > pb) Lose(b);
            Show(where, Way(p), pp, pb, even, ColourOf(p.run.spell?.affinity), ColourOf(b.Affinity), map);
        }

        // Two beams that point at each other and whose lines meet; at = where they meet, 0 at a's caster to 1 at b's.
        private static bool Facing(HeldBeam a, HeldBeam b, out float at)
        {
            at = 0.5f;
            Vector3 oa = a.From, ob = b.From, da = a.end - oa, db = b.end - ob, gap = ob - oa;
            float la = Flat(da), lb = Flat(db), d = Flat(gap);
            if (la < 0.5f || lb < 0.5f || d < 2f) return false;
            if ((da.x * db.x + da.z * db.z) / (la * lb) > -HeadOn) return false;
            if (Nearest(oa, a.end, ob, b.end, out _, out _) > Reach * Reach) return false;
            // How far along the gap each reaches: they meet in the middle of what both reach.
            float ux = gap.x / d, uz = gap.z / d;
            float hi = da.x * ux + da.z * uz, lo = d + (db.x * ux + db.z * uz);
            float m = lo <= hi ? Mathf.Clamp(d * 0.5f, lo, hi) : (lo + hi) * 0.5f;
            at = Mathf.Clamp01(m / d);
            return true;
        }

        private static void Begin(HeldBeam a, HeldBeam b, float at, Map map)
        {
            var s = new BeamStruggle { a = a, b = b, at = at };
            a.struggle = s;
            b.struggle = s;
            Vector3 gap = b.From - a.From;
            s.point = a.From + gap * at;
            s.point.y = 0f;
            beamFx = beamFx ?? DefDatabase<VfxDef>.GetNamedSilentFail("MO_Clash_Beam");
            if (beamFx == null) return;
            s.fx = VfxPlayer.Play(beamFx, map, s.point, gap.AngleFlat(), Size(a.Power + b.Power));
            s.fx.Tint(ColourOf(a.Affinity), ColourOf(b.Affinity));
        }

        // One tick of two beams pushing: the stronger drives the point toward the weaker's caster, no further than it reaches.
        private static void Push(BeamStruggle s)
        {
            HeldBeam a = s.a, b = s.b;
            Vector3 oa = a.From, gap = b.From - oa;
            float d = Mathf.Max(Flat(gap), 0.01f);
            float lo = 1f - b.Length / d, hi = a.Length / d;
            // Moved apart until they no longer meet, or onto each other: it is over.
            if (d < 1f || lo > hi + Reach / d) { Part(s); return; }
            float pa = a.Power, pb = b.Power, r = Mathf.Min(pa, pb) / Mathf.Max(pa, pb);
            if (r < Even) s.at += (pa > pb ? 1f : -1f) * PushSpeed * (1f - r) / 60f / d;
            s.at = Mathf.Clamp(s.at, Mathf.Min(lo, hi), hi);
            s.point = oa + gap * s.at;
            s.point.y = 0f;
            s.fx.SetPosition(s.point);
            if (s.at * d <= AtCaster) Lose(a);
            else if ((1f - s.at) * d <= AtCaster) Lose(b);
        }

        // Broken: it lets go once the tick's clashes are done.
        private static void Lose(HeldBeam b)
        {
            if (b.broken) return;
            b.broken = true;
            breaking.Add(b);
        }

        /// <summary>A beam let go, or broken: the struggle it was in ends where it was, and the other beam runs on.</summary>
        internal static void EndStruggle(HeldBeam beam)
        {
            BeamStruggle s = beam?.struggle;
            if (s == null) return;
            s.a.struggle = null;
            s.b.struggle = null;
            s.fx.Release(immediate: true);
            (s.a == beam ? s.b : s.a).Freed();
        }

        // Both go on, each to its own aim.
        private static void Part(BeamStruggle s)
        {
            s.a.struggle = null;
            s.b.struggle = null;
            s.fx.Release(immediate: true);
            s.a.Freed();
            s.b.Freed();
        }

        private static float Flat(Vector3 v) => Mathf.Sqrt(v.x * v.x + v.z * v.z);

        /// <summary>
        /// Squared distance on the ground between two segments, and where on each they come nearest, 0 to 1 (Ericson,
        /// Real-Time Collision Detection, 5.1.9).
        /// </summary>
        internal static float Nearest(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2, out float s, out float t)
        {
            float d1x = q1.x - p1.x, d1z = q1.z - p1.z, d2x = q2.x - p2.x, d2z = q2.z - p2.z, rx = p1.x - p2.x, rz = p1.z - p2.z;
            float a = d1x * d1x + d1z * d1z, e = d2x * d2x + d2z * d2z, f = d2x * rx + d2z * rz;
            if (a <= 1e-6f && e <= 1e-6f) { s = t = 0f; return rx * rx + rz * rz; }
            if (a <= 1e-6f) { s = 0f; t = Mathf.Clamp01(f / e); }
            else
            {
                float c = d1x * rx + d1z * rz;
                if (e <= 1e-6f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                else
                {
                    float b = d1x * d2x + d1z * d2z, denom = a * e - b * b;
                    s = denom > 1e-6f ? Mathf.Clamp01((b * f - c * e) / denom) : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                    else if (t > 1f) { t = 1f; s = Mathf.Clamp01((b - c) / a); }
                }
            }
            float x = rx + d1x * s - d2x * t, z = rz + d1z * s - d2z * t;
            return x * x + z * z;
        }

        // The colour of an affinity (a joint of two, "Fire>Ice", its first), as a spell's button and its speech wear it.
        private static Color ColourOf(string key)
        {
            int joint = key?.IndexOf('>') ?? -1;
            if (joint > 0) key = key.Substring(0, joint);
            return AffinityBook.Get(key)?.color ?? Color.white;
        }

        /// <summary>
        /// The damage a flight carries to where it lands: what its spell's effects on that moment (the flight's own, or
        /// its "/end") deal, as its caster deals it. 0 when it carries none.
        /// </summary>
        internal static float PowerOf(SpellProjectile p)
        {
            List<SpellEffect> effects = p.run.Cast?.effects;
            if (effects == null || p.id == null) return 0f;
            string end = p.id + ManaCastUtility.EndMark;
            float sum = 0f;
            foreach (SpellEffect e in effects)
                if (e != null && (e.on == p.id || e.on == end)) sum += DamageOf(e);
            return sum > 0f ? p.run.Damage(sum) : 0f;
        }

        // An effect's "damage", whatever kind of effect it is (strikes, bursts, zones... each has its own field).
        private static float DamageOf(SpellEffect e)
        {
            Type t = e.GetType();
            if (!damageField.TryGetValue(t, out FieldInfo f))
            {
                f = t.GetField("damage", BindingFlags.Public | BindingFlags.Instance);
                if (f != null && f.FieldType != typeof(float)) f = null;
                damageField[t] = f;
            }
            return f != null ? (float)f.GetValue(e) : 0f;
        }
    }

    /// <summary>Two enemy beams pushing against each other: where they meet, 0 at a's caster to 1 at b's (<see cref="SpellClash"/>).</summary>
    internal sealed class BeamStruggle
    {
        internal HeldBeam a, b;
        internal float at;
        internal Vector3 point;
        internal VfxHandle fx;
    }

    /// <summary>
    /// A beam while it is held (<see cref="SpellEffect_Beam"/>): its line, its pictures, and what a clash does to it.
    /// Known to the map's <see cref="MapComponent_ManaCast"/> from its first tick to its last.
    /// </summary>
    internal sealed class HeldBeam
    {
        internal SpellRun run;
        internal SpellEffect_Beam effect;
        internal int nextHit, nextPulse;
        internal readonly List<IntVec3> line = new List<IntVec3>();
        // Its pictures still playing: one a pulse, and they overlap.
        internal readonly List<VfxHandle> shown = new List<VfxHandle>();
        /// <summary>Where its line ends, as last laid toward its aim.</summary>
        internal Vector3 end;
        internal Faction side;
        internal BeamStruggle struggle;
        /// <summary>Broken by a clash: its picture goes at once, and nothing hangs on where it reached.</summary>
        internal bool broken;
        private bool relay;
        private float power = -1f;

        internal Vector3 From => run.CasterPos;
        /// <summary>Where it stops now: its line's end, or where it pushes against another beam.</summary>
        internal Vector3 Tip => struggle != null ? struggle.point : end;
        /// <summary>How far it reaches toward its aim.</summary>
        internal float Length
        {
            get
            {
                Vector3 v = end - From;
                return Mathf.Sqrt(v.x * v.x + v.z * v.z);
            }
        }
        internal string Affinity => effect.AffinityOf(run);
        /// <summary>The damage it deals in a second, as its caster deals it.</summary>
        internal float Power => power >= 0f ? power : (power = effect.damage > 0f && effect.interval > 0f ? run.Damage(effect.damage) / effect.interval : 0f);

        /// <summary>Lays its line: toward its aim, or, pushing, up to the point where it meets the other beam and short of it.</summary>
        internal void Reach()
        {
            Pawn caster = run.caster;
            if (caster == null || !caster.Spawned) return;
            if (struggle == null)
            {
                ManaCastUtility.BeamCells(run.map, caster.Position, run.aimPos.ToIntVec3(), run.Size(run.Cast.length), line);
                end = line.Count > 0 ? line[line.Count - 1].ToVector3Shifted() : From;
                end.y = 0f;
                return;
            }
            Vector3 v = struggle.point - From;
            float far = Mathf.Sqrt(v.x * v.x + v.z * v.z) - 0.6f;
            if (far < 1f) line.Clear();
            else ManaCastUtility.BeamCells(run.map, caster.Position, struggle.point.ToIntVec3(), far, line);
        }

        /// <summary>A new picture of it, from its caster to its tip.</summary>
        internal void Show(VfxDef fx)
        {
            if (fx == null) return;
            Vector3 from = From, tip = Tip;
            if ((tip - from).sqrMagnitude < 0.25f) return;
            for (int i = shown.Count - 1; i >= 0; i--)
                if (!shown[i].Alive) shown.RemoveAt(i);
            shown.Add(VfxPlayer.PlaySpan(fx, run.map, from, tip, run.VisualScale, run.level));
        }

        /// <summary>Pushing (or just let go of), its pictures stretch to where it stops now.</summary>
        internal void Lay()
        {
            if (struggle == null && !relay) return;
            relay = false;
            Vector3 from = From, tip = Tip;
            for (int i = shown.Count - 1; i >= 0; i--)
            {
                if (shown[i].Alive) shown[i].Span(from, tip);
                else shown.RemoveAt(i);
            }
        }

        /// <summary>The beam it pushed against is gone: it runs to its aim again.</summary>
        internal void Freed()
        {
            relay = true;
            Reach();
            Lay();
        }
    }
}
