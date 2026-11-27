using System.Collections.Generic;
using ManaOdyssey.Vfx;
using RimWorld;
using UnityEngine;
using Verse;

namespace ManaOdyssey
{
    // ═════════════════════════════════════════════════════════════════════════
    // FIGURES: spells whose area is a shape (2026-10-24, the spell integration).
    // A constellation strikes at its stars and along the lines between them; a
    // mage's marks are stars they set themselves, joined when they say.
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Striking along a line and around a point: what every figure is made of. Pawns only, unless it is told to break
    /// what stands there too (buildings: a fissure that splits walls).
    /// </summary>
    internal static class SpellFigure
    {
        private static readonly List<Pawn> all = new List<Pawn>();
        private static readonly HashSet<Thing> built = new HashSet<Thing>();

        private static readonly HashSet<Pawn> blessed = new HashSet<Pawn>();

        /// <summary>
        /// A blessing on the caster's side (a divergent's twist): everyone not hostile to the caster, the caster too, who
        /// stands within half of a line or within r of a point of the figure gets the hediff for that many seconds.
        /// </summary>
        public static void Bless(SpellRun run, List<Vector3> points, List<IntVec2> lines, float half, float r, HediffDef hediff, float seconds)
        {
            if (hediff == null || run.map == null || points.Count == 0) return;
            Fill(run);
            blessed.Clear();
            half = Mathf.Max(half, 0.5f);
            for (int i = 0; i < all.Count; i++)
            {
                Pawn p = all[i];
                if (run.IsEnemy(p)) continue;
                bool inside = false;
                for (int k = 0; k < points.Count && !inside; k++) inside = (p.DrawPos - points[k]).MagnitudeHorizontalSquared() <= r * r;
                if (!inside && lines != null)
                    foreach (IntVec2 l in lines)
                    {
                        if (inside || l.x < 0 || l.z < 0 || l.x >= points.Count || l.z >= points.Count) continue;
                        Vector3 a = points[l.x], ab = points[l.z] - a, ap = p.DrawPos - a;
                        ab.y = 0f;
                        ap.y = 0f;
                        float t = ab.sqrMagnitude > 0.0001f ? Mathf.Clamp01(Vector3.Dot(ap, ab) / ab.sqrMagnitude) : 0f;
                        inside = (ap - ab * t).sqrMagnitude <= half * half;
                    }
                if (inside) blessed.Add(p);
            }
            all.Clear();
            int ticks = Mathf.Max(60, Mathf.RoundToInt(run.Time(seconds) * 60f));
            foreach (Pawn p in blessed)
            {
                Hediff old = p.health.hediffSet.GetFirstHediffOfDef(hediff);
                if (old != null) p.health.RemoveHediff(old);
                Hediff h = p.health.AddHediff(hediff);
                HediffComp_Disappears gone = h.TryGetComp<HediffComp_Disappears>();
                if (gone != null) { gone.disappearsAfterTicks = ticks; gone.ticksToDisappear = ticks; }
            }
            blessed.Clear();
        }

        /// <summary>The buildings on the cells within half of the segment from a to b (or within r of a, when b is a), each once.</summary>
        public static void Buildings(SpellRun run, Vector3 a, Vector3 b, float half, float amount, DamageDef def)
        {
            if (amount <= 0f || run.map == null) return;
            built.Clear();
            float len = (b - a).MagnitudeHorizontal();
            int steps = Mathf.Max(1, Mathf.CeilToInt(len * 2f));
            int near = GenRadial.NumCellsInRadius(Mathf.Clamp(half, 0.5f, GenRadial.MaxRadialPatternRadius - 1f));
            for (int s = 0; s <= steps; s++)
            {
                IntVec3 c = Vector3.Lerp(a, b, (float)s / steps).ToIntVec3();
                for (int k = 0; k < near; k++)
                {
                    IntVec3 x = c + GenRadial.RadialPattern[k];
                    if (!x.InBounds(run.map)) continue;
                    Building e = x.GetEdifice(run.map);
                    if (e != null && e.def.useHitPoints) built.Add(e);
                }
            }
            foreach (Thing t in built)
                if (!t.Destroyed) using (SpellHarm.Begin()) t.TakeDamage(new DamageInfo(def, amount, 0f, -1f, run.caster));
            built.Clear();
        }

        /// <summary>Everyone within <paramref name="half"/> cells of the segment from a to b. Each once per call.</summary>
        public static void Line(SpellRun run, Vector3 a, Vector3 b, float half, float amount, DamageDef def, float stun, SpellOnHit onHit, bool enemiesOnly)
        {
            if (amount <= 0f || run.map == null) return;
            half = Mathf.Max(half, 0.5f);
            Vector3 ab = b - a;
            ab.y = 0f;
            float len2 = ab.sqrMagnitude;
            Fill(run);
            for (int i = 0; i < all.Count; i++)
            {
                Pawn p = all[i];
                // A figure never strikes the one who cast it, however close they stand to its lines.
                if (p == run.caster || (enemiesOnly && !run.IsEnemy(p))) continue;
                Vector3 ap = p.DrawPos - a;
                ap.y = 0f;
                float t = len2 > 0.0001f ? Mathf.Clamp01(Vector3.Dot(ap, ab) / len2) : 0f;
                Vector3 off = ap - ab * t;
                if (off.sqrMagnitude > half * half) continue;
                SpellEffect_Strike.Hit(run, p, def, amount, 0f, 0f, 0f, stun, onHit);
            }
            all.Clear();
        }

        /// <summary>Everyone within r of the point.</summary>
        public static void Around(SpellRun run, Vector3 at, float r, float amount, DamageDef def, float stun, SpellOnHit onHit, bool enemiesOnly)
        {
            if (amount <= 0f || run.map == null) return;
            Fill(run);
            for (int i = 0; i < all.Count; i++)
            {
                Pawn p = all[i];
                if (p == run.caster || (enemiesOnly && !run.IsEnemy(p))) continue;
                if ((p.DrawPos - at).MagnitudeHorizontalSquared() > r * r) continue;
                SpellEffect_Strike.Hit(run, p, def, amount, 0f, 0f, 0f, stun, onHit);
            }
            all.Clear();
        }

        // A copy: a blow may kill, and the dead leave the list being read.
        private static void Fill(SpellRun run)
        {
            all.Clear();
            IReadOnlyList<Pawn> spawned = run.map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < spawned.Count; i++)
                if (!spawned[i].Dead) all.Add(spawned[i]);
        }

        public static SpellStep Step(SpellRun run, string id)
        {
            int i = id != null ? run.spell.StepIndex(id) : -1;
            return i >= 0 ? run.spell.steps[i] : null;
        }

        /// <summary>The cells of a figure while aiming: around each point, along each line.</summary>
        public static void Cells(Map map, List<Vector3> points, List<IntVec2> lines, float r, float half, List<IntVec3> into)
        {
            into.Clear();
            var seen = new HashSet<IntVec3>();
            int around = GenRadial.NumCellsInRadius(Mathf.Min(r, GenRadial.MaxRadialPatternRadius - 1f));
            for (int i = 0; i < points.Count; i++)
            {
                IntVec3 c = points[i].ToIntVec3();
                for (int k = 0; k < around; k++)
                {
                    IntVec3 x = c + GenRadial.RadialPattern[k];
                    if (x.InBounds(map) && seen.Add(x)) into.Add(x);
                }
            }
            if (lines == null) return;
            half = Mathf.Max(half, 0.5f);
            foreach (IntVec2 l in lines)
            {
                if (l.x < 0 || l.z < 0 || l.x >= points.Count || l.z >= points.Count) continue;
                Vector3 a = points[l.x], b = points[l.z];
                int steps = Mathf.CeilToInt((b - a).MagnitudeHorizontal() * 2f) + 1;
                for (int s = 0; s <= steps; s++)
                {
                    IntVec3 c = Vector3.Lerp(a, b, (float)s / steps).ToIntVec3();
                    int near = GenRadial.NumCellsInRadius(Mathf.Min(half, 2.9f));
                    for (int k = 0; k < near; k++)
                    {
                        IntVec3 x = c + GenRadial.RadialPattern[k];
                        if (x.InBounds(map) && seen.Add(x)) into.Add(x);
                    }
                }
            }
        }
    }

    /// <summary>
    /// A MARK: sets one of the caster's marks, on the ground where the spell lands (aim Point), or on the one it is cast
    /// on (aim Thing), who carries it until it ends. Marks are numbered in the order they are set; a mage has at most
    /// &lt;limit&gt; of them (one more at potency 1.5, 2.25, 3) and the oldest goes; each lasts &lt;duration&gt; seconds.
    /// &lt;step&gt; is its picture while it lasts (a loop). What marks are for: <see cref="SpellEffect_Connect"/>, and a
    /// teleport &lt;toMark&gt;.
    /// </summary>
    public class SpellEffect_Mark : SpellEffect
    {
        public int limit = 7;
        public float duration = 600f;
        public string step;

        public override string OwnsStep => step;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            MapComponent_SpellWorld world = MapComponent_SpellWorld.Of(run.map);
            if (run.caster == null || world == null) return;
            Pawn on = run.Cast.aim == SpellAim.Thing ? Struck(run, moment) as Pawn : null;
            IntVec3 cell = on != null && on.Spawned ? on.Position : PosOf(run, moment).ToIntVec3();
            if (!cell.InBounds(run.map)) return;
            SpellStep s = SpellFigure.Step(run, step);
            world.AddMark(run.caster, cell, on, limit + SpellEffect_Spawn.ExtraCount(run), Mathf.RoundToInt(run.Time(duration) * 60f),
                s?.fx, run.level, (s?.scale ?? 1f) * run.VisualScale);
        }
    }

    /// <summary>
    /// JOINS the caster's marks, in the order they were set, with lines: everyone on a line (&lt;width&gt; cells wide)
    /// is struck, and every mark bursts (&lt;radius&gt;, &lt;burstDamage&gt;). With &lt;consume&gt;, the marks are spent.
    /// &lt;step&gt; is played along each line (a span), &lt;burstStep&gt; on each mark as it bursts. Enemies only unless
    /// &lt;enemiesOnly&gt; is false. Nothing happens without marks.
    /// </summary>
    [Variants.DefaultDamage("Burn")]
    public class SpellEffect_Connect : SpellEffect
    {
        public float damage = 20f;
        public float width = 1f;
        public float radius = 1.5f;
        public float burstDamage = 20f;
        public DamageDef damageDef;
        public float stun;
        public SpellOnHit onHit;
        public bool consume = true;
        public bool enemiesOnly = true;
        /// <summary>It breaks what stands on its lines and bursts too (walls, doors, turrets), not only people.</summary>
        public bool buildings;
        /// <summary>A hediff laid on the caster's side standing on its lines or marks (a divergent's blessing), for blessSeconds.</summary>
        public HediffDef bless;
        public float blessSeconds = 30f;
        public string step;
        public string burstStep;

        private static readonly List<MapComponent_SpellWorld.Mark> marks = new List<MapComponent_SpellWorld.Mark>();

        public override string OwnsStep => step;

        public override IEnumerable<string> OwnedSteps
        {
            get
            {
                if (step != null) yield return step;
                if (burstStep != null) yield return burstStep;
            }
        }

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            MapComponent_SpellWorld world = MapComponent_SpellWorld.Of(run.map);
            if (run.caster == null || world == null) return;
            world.MarksOf(run.caster, marks);
            if (marks.Count == 0) return;
            var at = new List<Vector3>(marks.Count);
            for (int i = 0; i < marks.Count; i++) at.Add(marks[i].Pos);
            if (consume) for (int i = 0; i < marks.Count; i++) world.RemoveMark(marks[i]);
            marks.Clear();

            DamageDef def = damageDef ?? DamageDefOf.Burn;
            SpellStep line = SpellFigure.Step(run, step), burst = SpellFigure.Step(run, burstStep);
            float half = run.Size(width) * 0.5f;
            for (int i = 0; i + 1 < at.Count; i++)
            {
                if (line?.fx != null) VfxPlayer.PlaySpan(line.fx, run.map, at[i], at[i + 1], line.scale * run.VisualScale, run.level);
                SpellFigure.Line(run, at[i], at[i + 1], half, run.Damage(damage), def, stun, onHit, enemiesOnly);
                if (buildings) SpellFigure.Buildings(run, at[i], at[i + 1], half, run.Damage(damage), def);
            }
            float r = run.Size(radius);
            for (int i = 0; i < at.Count; i++)
            {
                if (burst?.fx != null) VfxPlayer.Play(burst.fx, run.map, at[i], 0f, burst.scale * run.VisualScale, run.level);
                SpellFigure.Around(run, at[i], r, run.Damage(burstDamage), def, stun, onHit, enemiesOnly);
                if (buildings) SpellFigure.Buildings(run, at[i], at[i], r, run.Damage(burstDamage), def);
            }
            if (bless != null)
            {
                var chain = new List<IntVec2>();
                for (int i = 0; i + 1 < at.Count; i++) chain.Add(new IntVec2(i, i + 1));
                SpellFigure.Bless(run, at, chain, half, r, bless, blessSeconds);
            }
        }
    }

    /// <summary>
    /// A FIGURE: strikes at &lt;points&gt; set out from the spot aimed at and along the &lt;lines&gt; between them. The
    /// figure turns with the aim (the way from the caster to the spot is its +Y, as an aimed effect's is) and grows as
    /// sizes do: its points are cells at level 1. Each point bursts (&lt;radius&gt;, &lt;damage&gt;), each line cuts
    /// (&lt;lineWidth&gt;, &lt;lineDamage&gt;): a constellation's area is its shape. Lines are pairs of point indices,
    /// "(0, 1)". Enemies only unless &lt;enemiesOnly&gt; is false.
    /// </summary>
    [Variants.DefaultDamage("Burn")]
    public class SpellEffect_Pattern : SpellEffect
    {
        public List<Vector2> points;
        public List<IntVec2> lines;
        public float radius = 1.2f;
        public float damage = 20f;
        public float lineDamage = 10f;
        public float lineWidth = 0.6f;
        public DamageDef damageDef;
        public float stun;
        public SpellOnHit onHit;
        public bool enemiesOnly = true;
        /// <summary>It breaks what stands on its lines and points too (walls, doors, turrets), not only people.</summary>
        public bool buildings;
        /// <summary>A hediff laid on the caster's side standing inside the figure (a divergent's blessing), for blessSeconds.</summary>
        public HediffDef bless;
        public float blessSeconds = 30f;

        private static readonly List<Vector3> placed = new List<Vector3>();

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            if (points.NullOrEmpty()) return;
            Place(PosOf(run, moment), run.aimAngle, run.Size(1f), placed);
            DamageDef def = damageDef ?? DamageDefOf.Burn;
            var at = new List<Vector3>(placed);
            if (lines != null)
            {
                float half = run.Size(lineWidth) * 0.5f;
                foreach (IntVec2 l in lines)
                {
                    if (l.x < 0 || l.z < 0 || l.x >= at.Count || l.z >= at.Count) continue;
                    SpellFigure.Line(run, at[l.x], at[l.z], half, run.Damage(lineDamage), def, stun, onHit, enemiesOnly);
                    if (buildings) SpellFigure.Buildings(run, at[l.x], at[l.z], half, run.Damage(lineDamage), def);
                }
            }
            float r = run.Size(radius);
            for (int i = 0; i < at.Count; i++)
            {
                SpellFigure.Around(run, at[i], r, run.Damage(damage), def, stun, onHit, enemiesOnly);
                if (buildings) SpellFigure.Buildings(run, at[i], at[i], r, run.Damage(damage), def);
            }
            if (bless != null) SpellFigure.Bless(run, at, lines, run.Size(lineWidth) * 0.5f, r, bless, blessSeconds);
        }

        private void Place(Vector3 origin, float angle, float size, List<Vector3> into)
        {
            into.Clear();
            float a = angle * Mathf.Deg2Rad;
            Vector3 up = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)), right = new Vector3(Mathf.Cos(a), 0f, -Mathf.Sin(a));
            origin.y = 0f;
            for (int i = 0; i < points.Count; i++) into.Add(origin + right * (points[i].x * size) + up * (points[i].y * size));
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            if (points.NullOrEmpty()) return;
            IntVec3 c = CellOf(aim);
            float angle = c != aim.from ? (c - aim.from).AngleFlat : 0f;
            Place(c.ToVector3Shifted(), angle, ctx.Size(1f), placed);
            SpellFigure.Cells(ctx.map, placed, lines, ctx.Size(radius), ctx.Size(lineWidth) * 0.5f, cells);
            ManaCastUtility.DrawCells(ctx, cells);
        }

        public override IEnumerable<string> ConfigErrors(SpellDef spell)
        {
            if (points.NullOrEmpty()) yield return "SpellEffect_Pattern has no <points>";
            if (lines != null && points != null)
                foreach (IntVec2 l in lines)
                    if (l.x < 0 || l.z < 0 || l.x >= points.Count || l.z >= points.Count) yield return $"SpellEffect_Pattern: the line {l} joins a point it does not have";
        }
    }
}
