using System;
using System.Collections.Generic;
using System.Linq;
using ManaOdyssey.Vfx;
using RimWorld;
using UnityEngine;
using Verse;

namespace ManaOdyssey
{
    /// <summary>
    /// DOMAIN CLASHES (2026-11-22; the user: "build it like that", on my proposal after Jujutsu Kaisen's domain tug of war).
    /// Two HOSTILE Mana Domains that overlap fight over the overlap: a BORDER stands across the line between their mages,
    /// each ground stops at it (VfxGround cuts) and each domain's rules hold only on its own side (HediffComp_ManaDomain.Covers
    /// asks <see cref="DomainClashes.Lost"/>). The stronger (<see cref="HediffComp_ManaDomain.Strength"/>: core stage, potency,
    /// level) drives the border toward the weaker mage, faster the further apart they are; within <see cref="Even"/> of each
    /// other it LOCKS. A border that reaches a mage SHATTERS their domain (it ends, with its usual price). An Anti-Magic
    /// domain (Nowhere) does not push: whatever it covers no other domain holds, and it cannot be pushed back (two of them
    /// clash as any two). Pairs only: every pair of overlapping hostile domains has its own border. Along each border the
    /// spell clash's beam-struggle effect (MO_Clash_Beam) plays every few cells in both domains' colours. Not saved: a
    /// clash forms again on the first tick after a load. Every number MINE.
    /// </summary>
    internal sealed class DomainClash
    {
        internal HediffComp_ManaDomain a, b;
        /// <summary>The border's place on the line from a's mage to b's: 0 at a, 1 at b.</summary>
        internal float at;
        /// <summary>One side is an Anti-Magic domain: it cancels the other inside its circle, nothing pushes.</summary>
        internal HediffComp_ManaDomain nowhere;
        internal bool locked;
        internal readonly List<VfxHandle> fx = new List<VfxHandle>();
    }

    public static class DomainClashes
    {
        internal static readonly List<DomainClash> all = new List<DomainClash>();

        /// <summary>Within this share of each other's strength, the border holds where it is.</summary>
        public const float Even = 0.6f;
        /// <summary>Cells a second the border moves when one domain is overwhelmingly the stronger.</summary>
        public const float PushSpeed = 3f;
        /// <summary>A border this close to a mage shatters their domain.</summary>
        public const float AtMage = 1.5f;
        /// <summary>Cells between two clash pictures along a border.</summary>
        private const float Spacing = 3.4f;
        private const int MostPictures = 14;

        public static bool Any => all.Count > 0;

        private static VfxDef clashFx, breakFx;
        private static readonly HashSet<HediffComp_ManaDomain> cut = new HashSet<HediffComp_ManaDomain>();
        private static readonly List<GroundCut> cuts = new List<GroundCut>();

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        /// <summary>Is this place of a domain lost to another: past its border, or under a hostile Nowhere.</summary>
        public static bool Lost(HediffComp_ManaDomain d, Vector3 pos)
        {
            if (all.Count == 0) return false;
            for (int i = 0; i < all.Count; i++)
            {
                DomainClash c = all[i];
                if (c.a != d && c.b != d) continue;
                HediffComp_ManaDomain other = c.a == d ? c.b : c.a;
                if (c.nowhere != null)
                {
                    if (c.nowhere == d) continue;
                    if (Flat(pos - other.Pawn.DrawPos).magnitude < other.radius) return true;
                    continue;
                }
                Vector3 pa = Flat(c.a.Pawn.DrawPos), gap = Flat(c.b.Pawn.DrawPos) - pa;
                float dist = gap.magnitude;
                if (dist < 0.01f) continue;
                float along = Vector3.Dot(Flat(pos) - pa, gap / dist), border = c.at * dist;
                if (d == c.a ? along > border : along < border) return true;
            }
            return false;
        }

        /// <summary>Every tick of a map with two domains or a clash: clashes found, ended, pushed, drawn.</summary>
        public static void Tick(Map map)
        {
            // Ended: a domain gone, its mage off this map, peace, or no longer overlapping.
            for (int i = all.Count - 1; i >= 0; i--)
            {
                DomainClash c = all[i];
                bool onThis = c.a.Pawn.Map == map || c.b.Pawn.Map == map;
                // one of another map is that map's to judge; one whose mages are on no map at all (a game left behind) goes
                if (onThis ? !Holds(c, map) : !Find.Maps.Contains(c.a.Pawn.Map) && !Find.Maps.Contains(c.b.Pawn.Map)) End(c, i);
            }
            // Found: every pair of overlapping hostile domains on this map not clashing yet.
            List<HediffComp_ManaDomain> here = ManaDomain.Active.Where(d => d.Pawn?.Map == map && d.Pawn.Spawned).ToList();
            for (int i = 0; i < here.Count; i++)
                for (int j = i + 1; j < here.Count; j++)
                    if (!all.Any(c => (c.a == here[i] && c.b == here[j]) || (c.a == here[j] && c.b == here[i])) && Meet(here[i], here[j]))
                        Begin(here[i], here[j], map);
            // Pushed, then shattered: after every border has moved this tick.
            var losers = new List<HediffComp_ManaDomain>();
            foreach (DomainClash c in all)
                if (c.a.Pawn.Map == map) Push(c, losers);
            foreach (HediffComp_ManaDomain d in losers.Distinct()) Shatter(d, map);
            // Each domain's ground cut where it gives way, and the pictures along the borders.
            ApplyCuts(map);
            foreach (DomainClash c in all)
                if (c.a.Pawn.Map == map) Picture(c, map);
        }

        private static bool Meet(HediffComp_ManaDomain a, HediffComp_ManaDomain b) =>
            a.Pawn != b.Pawn && a.Pawn.HostileTo(b.Pawn) && Flat(b.Pawn.DrawPos - a.Pawn.DrawPos).magnitude < a.radius + b.radius;

        private static bool Holds(DomainClash c, Map map) =>
            ManaDomain.Active.Contains(c.a) && ManaDomain.Active.Contains(c.b) && c.a.Pawn.Spawned && c.b.Pawn.Spawned
            && c.a.Pawn.Map == map && c.b.Pawn.Map == map && Meet(c.a, c.b);

        private static bool IsNowhere(HediffComp_ManaDomain d) => ManaDomain.Twist.Of(d.affinity).nullMagic;

        private static void Begin(HediffComp_ManaDomain a, HediffComp_ManaDomain b, Map map)
        {
            var c = new DomainClash { a = a, b = b };
            bool na = IsNowhere(a), nb = IsNowhere(b);
            if (na != nb) c.nowhere = na ? a : b;
            float dist = Mathf.Max(0.01f, Flat(b.Pawn.DrawPos - a.Pawn.DrawPos).magnitude);
            // the middle of what both cover along the line between them
            c.at = Mathf.Clamp(((dist - b.radius) / dist + a.radius / dist) / 2f, 0.05f, 0.95f);
            all.Add(c);
            Messages.Message("MO_Domain_Clash".Translate(a.Pawn.LabelShortCap.Named("A"), b.Pawn.LabelShortCap.Named("B")),
                a.Pawn, MessageTypeDefOf.NeutralEvent, historical: false);
        }

        private static void End(DomainClash c, int index)
        {
            foreach (VfxHandle h in c.fx) h.Release();
            c.fx.Clear();
            all.RemoveAt(index);
        }

        // One tick of a border: the stronger drives it toward the weaker mage, no further than its own domain reaches.
        private static void Push(DomainClash c, List<HediffComp_ManaDomain> losers)
        {
            if (c.nowhere != null) { c.locked = true; return; }
            Vector3 gap = Flat(c.b.Pawn.DrawPos - c.a.Pawn.DrawPos);
            float dist = Mathf.Max(0.01f, gap.magnitude);
            float sa = c.a.Strength, sb = c.b.Strength, r = Mathf.Min(sa, sb) / Mathf.Max(sa, sb);
            c.locked = r >= Even;
            if (!c.locked) c.at += (sa > sb ? 1f : -1f) * PushSpeed * (1f - r) / 60f / dist;
            float lo = Mathf.Max(0f, 1f - c.b.radius / dist), hi = Mathf.Min(1f, c.a.radius / dist);
            c.at = Mathf.Clamp(c.at, Mathf.Min(lo, hi), hi);
            if (c.at * dist <= AtMage) losers.Add(c.a);
            else if ((1f - c.at) * dist <= AtMage) losers.Add(c.b);
        }

        // Its border reached its mage: the domain ends, with its usual price (HediffComp_ManaDomain's removal).
        private static void Shatter(HediffComp_ManaDomain d, Map map)
        {
            Pawn p = d.Pawn;
            breakFx = breakFx ?? DefDatabase<VfxDef>.GetNamedSilentFail("MO_Clash");
            if (breakFx != null && p.Spawned)
            {
                VfxHandle h = VfxPlayer.Play(breakFx, map, p.DrawPos, 0f, 2.2f);
                Color own = Colour(d.affinity);
                h.Tint(own, own);
            }
            Messages.Message("MO_Domain_Shattered".Translate(p.LabelShortCap.Named("PAWN")), p, MessageTypeDefOf.NeutralEvent, historical: false);
            if (p.health.hediffSet.hediffs.Contains(d.parent)) p.health.RemoveHediff(d.parent);
        }

        private static Color Colour(string key) => Core.AffinityBook.Get(key)?.color ?? Color.white;

        // Every domain's ground, cut where it gives way; a domain no longer clashing gets its whole ground back.
        private static void ApplyCuts(Map map)
        {
            var now = new HashSet<HediffComp_ManaDomain>();
            foreach (HediffComp_ManaDomain d in ManaDomain.Active)
            {
                if (d.Pawn?.Map != map) continue;
                cuts.Clear();
                foreach (DomainClash c in all)
                {
                    if (c.a != d && c.b != d) continue;
                    HediffComp_ManaDomain other = c.a == d ? c.b : c.a;
                    if (c.nowhere != null)
                    {
                        if (c.nowhere == d) continue;
                        Vector3 o = other.Pawn.DrawPos;
                        cuts.Add(new GroundCut { disc = true, x = o.x, z = o.z, r = other.radius });
                        continue;
                    }
                    Vector3 pa = Flat(c.a.Pawn.DrawPos), gap = Flat(c.b.Pawn.DrawPos) - pa;
                    float dist = Mathf.Max(0.01f, gap.magnitude);
                    Vector3 n = gap / dist, at = pa + gap * c.at;
                    if (d == c.b) n = -n;
                    cuts.Add(new GroundCut { x = at.x, z = at.z, nx = n.x, nz = n.z });
                }
                if (cuts.Count > 0) { d.Fx.SetCuts(cuts); now.Add(d); }
                else if (cut.Contains(d)) d.Fx.SetCuts(null);
            }
            cut.Clear();
            cut.UnionWith(now);
        }

        // The pictures along a border: where two energies press against each other, every few cells, each turned so that
        // a's comes up from its own side, in both domains' colours.
        private static void Picture(DomainClash c, Map map)
        {
            clashFx = clashFx ?? DefDatabase<VfxDef>.GetNamedSilentFail("MO_Clash_Beam");
            if (clashFx == null) return;
            var spots = new List<(Vector3 at, float rot)>();
            if (c.nowhere != null)
            {
                // the arc of Nowhere's circle inside the other domain
                HediffComp_ManaDomain other = c.nowhere == c.a ? c.b : c.a;
                Vector3 nc = Flat(c.nowhere.Pawn.DrawPos), oc = Flat(other.Pawn.DrawPos);
                float rn = c.nowhere.radius, step = Spacing / Mathf.Max(1f, rn);
                for (float t = 0f; t < 6.2831853f && spots.Count < MostPictures; t += step)
                {
                    var p = nc + new Vector3(Mathf.Cos(t), 0f, Mathf.Sin(t)) * rn;
                    if ((p - oc).magnitude < other.radius) spots.Add((p, (nc - p).AngleFlat()));
                }
            }
            else
            {
                Vector3 pa = Flat(c.a.Pawn.DrawPos), gap = Flat(c.b.Pawn.DrawPos) - pa;
                float dist = Mathf.Max(0.01f, gap.magnitude), s = c.at * dist;
                Vector3 dir = gap / dist, side = new Vector3(-dir.z, 0f, dir.x), mid = pa + dir * s;
                float half = Mathf.Min(Mathf.Sqrt(Mathf.Max(0f, c.a.radius * c.a.radius - s * s)),
                    Mathf.Sqrt(Mathf.Max(0f, c.b.radius * c.b.radius - (dist - s) * (dist - s))));
                int n = Mathf.Clamp(Mathf.RoundToInt(2f * half / Spacing), 1, MostPictures);
                for (int k = 0; k < n; k++)
                    spots.Add((mid + side * ((k + 0.5f) / n * 2f - 1f) * half, gap.AngleFlat()));
            }
            HediffComp_ManaDomain first = c.nowhere != null ? (c.nowhere == c.a ? c.b : c.a) : c.a;
            HediffComp_ManaDomain second = first == c.a ? c.b : c.a;
            while (c.fx.Count > spots.Count) { c.fx[c.fx.Count - 1].Release(); c.fx.RemoveAt(c.fx.Count - 1); }
            for (int k = 0; k < spots.Count; k++)
            {
                if (k >= c.fx.Count || !c.fx[k].Alive)
                {
                    VfxHandle h = VfxPlayer.Play(clashFx, map, spots[k].at, spots[k].rot, 1.5f);
                    h.Tint(Colour(first.affinity), Colour(second.affinity));
                    if (k >= c.fx.Count) c.fx.Add(h); else c.fx[k] = h;
                }
                c.fx[k].SetPosition(spots[k].at);
                c.fx[k].SetRotation(spots[k].rot);
            }
        }

        /// <summary>A game left behind: its clashes are not this game's.</summary>
        internal static void Clear() => all.Clear();
    }
}
