using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace ManaOdyssey
{
    // ═════════════════════════════════════════════════════════════════════════
    // What spells do to the WORLD rather than to people: the ground, walls and
    // roofs, the weather, plants, things lying about, buildings. Written for
    // every affinity at once (2026-10-24, the spell integration): generic,
    // each one's numbers in the cast that uses it. What has to change back
    // later goes through MapComponent_SpellWorld, which is saved.
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>The cells an area effect covers: the line the player drew (aim Line), else a circle round the spot.</summary>
    internal static class SpellArea
    {
        public static void Cells(SpellContext ctx, IntVec3 center, IntVec3 start, IntVec3 end, float radius, List<IntVec3> into)
        {
            if (ctx.Cast != null && ctx.Cast.aim == SpellAim.Line && end.IsValid) ManaCastUtility.LineCells(start, end, into);
            else ManaCastUtility.AreaCells(ctx.map, center, ctx.Size(radius), into);
            for (int i = into.Count - 1; i >= 0; i--)
                if (!into[i].InBounds(ctx.map)) into.RemoveAt(i);
        }

        public static void Preview(SpellContext ctx, SpellAimInfo aim, IntVec3 center, float radius, List<IntVec3> cells)
        {
            if (ctx.Cast != null && ctx.Cast.aim == SpellAim.Line && aim.end.IsValid)
            {
                ManaCastUtility.LineCells(aim.cell, aim.end, cells);
                ManaCastUtility.DrawCells(ctx, cells);
            }
            else if (radius > 0f) ManaCastUtility.DrawArea(ctx, center, ctx.Size(radius));
        }

        public static int Ticks(SpellContext ctx, float seconds) => seconds > 0f ? Mathf.Max(1, Mathf.RoundToInt(ctx.Time(seconds) * 60f)) : 0;

        /// <summary>Things within the radius of a spot (or on the spot only, for a radius of 0), each once.</summary>
        public static void Things(SpellContext ctx, IntVec3 center, float radius, List<Thing> into)
        {
            into.Clear();
            if (radius <= 0f)
            {
                if (center.InBounds(ctx.map)) into.AddRange(center.GetThingList(ctx.map));
                return;
            }
            foreach (Thing t in GenRadial.RadialDistinctThingsAround(center, ctx.map, Mathf.Min(ctx.Size(radius), GenRadial.MaxRadialPatternRadius - 1f), true))
                into.Add(t);
        }
    }

    // ── The ground ───────────────────────────────────────────────────────────

    /// <summary>
    /// Turns the ground into another: ice, mud, rich soil. A circle round the spot, or the line drawn (aim Line). With a
    /// duration it comes back as it was (unless something has been built on it since); without one it is for good.
    /// </summary>
    public class SpellEffect_Terrain : SpellEffect
    {
        public TerrainDef terrain;
        public float radius = 2f;
        public float duration;
        /// <summary>Only water (a bridge of ice).</summary>
        public bool onlyWater;
        /// <summary>Only natural ground that can be grown on (tilling, rich soil).</summary>
        public bool onlySoil;
        public bool skipWater;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            if (terrain == null) return;
            var world = MapComponent_SpellWorld.Of(run.map);
            SpellArea.Cells(run, PosOf(run, moment).ToIntVec3(), run.target.Cell, run.lineEnd, radius, cells);
            int ticks = SpellArea.Ticks(run, duration);
            foreach (IntVec3 c in cells)
            {
                TerrainDef now = run.map.terrainGrid.TerrainAt(c);
                if (now == null || now == terrain || !now.changeable) continue;
                if (onlyWater && !now.IsWater) continue;
                if (skipWater && now.IsWater) continue;
                if (onlySoil && (now.IsWater || !now.natural || now.fertility <= 0f)) continue;
                if (c.GetEdifice(run.map) != null && !terrain.passability.Equals(Traversability.Standable)) continue;
                world.SetTerrain(c, terrain, ticks);
            }
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim) => SpellArea.Preview(ctx, aim, CellOf(aim), radius, cells);
    }

    public enum WallShape { Line, Across, Ring, Room }

    /// <summary>
    /// Raises solid things: a wall along the line drawn (Line), a wall across the aim at the spot (Across, `length`
    /// cells), a ring round the spot (Ring), or a room: a square of walls with a doorway on the side facing the caster
    /// (Room). Cells with a pawn, a building or deep water are left alone. With a duration it all goes again.
    /// </summary>
    public class SpellEffect_Wall : SpellEffect
    {
        public ThingDef thing;
        public ThingDef stuff;
        public WallShape shape = WallShape.Line;
        public float radius = 2f;
        public float length = 5f;
        public ThingDef door;
        public bool roof;
        public float duration;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            if (thing == null) return;
            Map map = run.map;
            IntVec3 center = PosOf(run, moment).ToIntVec3();
            var doorCells = new HashSet<IntVec3>();
            var roofCells = new List<IntVec3>();
            Shape(run, center, run.target.Cell, run.lineEnd, run.CasterPos.ToIntVec3(), cells, doorCells, roofCells);
            var world = MapComponent_SpellWorld.Of(map);
            int ticks = SpellArea.Ticks(run, duration);
            Faction faction = run.caster?.Faction;
            foreach (IntVec3 c in cells)
            {
                bool isDoor = doorCells.Contains(c);
                if (isDoor && door == null) continue;
                if (!Free(map, c)) continue;
                ThingDef def = isDoor ? door : thing;
                Thing t = ThingMaker.MakeThing(def, def.MadeFromStuff ? (stuff ?? GenStuff.DefaultStuffFor(def)) : null);
                if (t.def.CanHaveFaction && faction != null) t.SetFaction(faction);
                GenSpawn.Spawn(t, c, map, Rot4.North, WipeMode.VanishOrMoveAside);
                if (ticks > 0) world.Expire(t, ticks);
                if (t is Building_Hoard hoard) hoard.Open(run.caster);
            }
            if (roof)
                foreach (IntVec3 c in roofCells)
                    world.TempRoof(c, RoofDefOf.RoofConstructed, ticks);
        }

        private static bool Free(Map map, IntVec3 c)
        {
            if (!c.InBounds(map) || c.GetEdifice(map) != null || c.Impassable(map)) return false;
            TerrainDef t = c.GetTerrain(map);
            if (t == null || t.passability == Traversability.Impassable) return false;
            List<Thing> here = c.GetThingList(map);
            for (int i = 0; i < here.Count; i++)
                if (here[i] is Pawn || here[i].def.category == ThingCategory.Building) return false;
            return true;
        }

        private void Shape(SpellContext ctx, IntVec3 center, IntVec3 start, IntVec3 end, IntVec3 from, List<IntVec3> into, HashSet<IntVec3> doors, List<IntVec3> inside)
        {
            into.Clear();
            Map map = ctx.map;
            switch (shape)
            {
                case WallShape.Line when end.IsValid:
                    ManaCastUtility.LineCells(start, end, into);
                    break;
                case WallShape.Line:
                case WallShape.Across:
                {
                    Vector3 d = (center - from).ToVector3();
                    d.y = 0f;
                    if (d.sqrMagnitude < 0.01f) d = new Vector3(0f, 0f, 1f);
                    Vector3 side = new Vector3(d.z, 0f, -d.x).normalized;
                    float half = Mathf.Max(0.5f, ctx.Size(length) * 0.5f);
                    Vector3 c0 = center.ToVector3Shifted();
                    ManaCastUtility.LineCells((c0 - side * half).ToIntVec3(), (c0 + side * half).ToIntVec3(), into);
                    break;
                }
                case WallShape.Ring:
                {
                    float r = ctx.Size(radius);
                    foreach (IntVec3 c in GenRadial.RadialCellsAround(center, Mathf.Min(r + 0.5f, GenRadial.MaxRadialPatternRadius - 1f), true))
                        if ((c - center).LengthHorizontal >= r - 0.5f) into.Add(c);
                    break;
                }
                case WallShape.Room:
                {
                    int r = Mathf.Max(1, Mathf.RoundToInt(ctx.Size(radius)));
                    CellRect rect = CellRect.CenteredOn(center, r);
                    foreach (IntVec3 c in rect.EdgeCells) into.Add(c);
                    foreach (IntVec3 c in rect.ContractedBy(1)) inside.Add(c);
                    // The doorway: the middle of the side that faces the caster.
                    Vector3 d = (from - center).ToVector3();
                    IntVec3 gap = Mathf.Abs(d.x) > Mathf.Abs(d.z)
                        ? new IntVec3(d.x > 0 ? rect.maxX : rect.minX, 0, center.z)
                        : new IntVec3(center.x, 0, d.z > 0 ? rect.maxZ : rect.minZ);
                    doors.Add(gap);
                    inside.AddRange(rect.EdgeCells);
                    break;
                }
            }
            for (int i = into.Count - 1; i >= 0; i--)
                if (!into[i].InBounds(map)) into.RemoveAt(i);
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            var doors = new HashSet<IntVec3>();
            var inside = new List<IntVec3>();
            Shape(ctx, CellOf(aim), aim.cell, aim.end, aim.from, cells, doors, inside);
            ManaCastUtility.DrawCells(ctx, cells);
        }
    }

    /// <summary>
    /// HOARD (Dark, 2026-11-18, the user: "I can just spawn infinite shelves, and cannot unspawn them ?"): the door into
    /// the dark is ONE a mage. Opening it again shuts the old one; it can be shut by hand (Close), and shuts when its
    /// time is up or anti-magic undoes it. When it shuts, what lay on it goes into its mage's pocket
    /// (<see cref="CompManaCast.Pocket"/>: carried with them, weighing nothing, not rotting) and comes out on the next
    /// door they open. A dead mage's pocket spills where they fell; a door whose mage is dead leaves its things on the ground.
    /// </summary>
    public class Building_Hoard : Building_Storage
    {
        public Pawn mage;

        private CompManaCast Pool => mage != null && !mage.Dead && !mage.Destroyed ? mage.TryGetComp<CompManaCast>() : null;

        public void Open(Pawn by)
        {
            mage = by;
            CompManaCast pool = Pool;
            if (pool == null) return;
            if (pool.hoard != null && pool.hoard != this && !pool.hoard.Destroyed) pool.hoard.Destroy();
            pool.hoard = this;
            if (pool.Pocket.Count > 0) pool.Pocket.TryDropAll(Position, Map, ThingPlaceMode.Near);
        }

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            CompManaCast pool = Pool;
            if (pool != null && Spawned && slotGroup != null)
                foreach (Thing t in slotGroup.HeldThings.ToList())
                {
                    t.DeSpawn();
                    if (!pool.Pocket.TryAdd(t)) GenPlace.TryPlaceThing(t, Position, Map, ThingPlaceMode.Near);
                }
            if (pool != null && pool.hoard == this) pool.hoard = null;
            base.Destroy(mode);
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo g in base.GetGizmos()) yield return g;
            if (Faction != Faction.OfPlayer) yield break;
            yield return new Command_Action
            {
                defaultLabel = "MO_Hoard_Close".Translate(),
                defaultDesc = "MO_Hoard_CloseDesc".Translate(mage?.LabelShort ?? "?"),
                icon = ContentFinder<Texture2D>.Get("UI/Designators/Cancel"),
                action = () => Destroy(),
            };
        }

        public override string GetInspectString()
        {
            string s = base.GetInspectString();
            if (mage == null) return s;
            string line = "MO_Hoard_OpenedBy".Translate(mage.LabelShort);
            return s.NullOrEmpty() ? line : s + "\n" + line;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref mage, "moMage");
        }
    }

    /// <summary>A roof over a circle where there was none; with a duration it is taken away again.</summary>
    public class SpellEffect_Roof : SpellEffect
    {
        public float radius = 3f;
        public float duration;
        public RoofDef roof;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            var world = MapComponent_SpellWorld.Of(run.map);
            int ticks = SpellArea.Ticks(run, duration);
            ManaCastUtility.AreaCells(run.map, PosOf(run, moment).ToIntVec3(), run.Size(radius), cells);
            foreach (IntVec3 c in cells) world.TempRoof(c, roof ?? RoofDefOf.RoofConstructed, ticks);
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim) => ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
    }

    /// <summary>
    /// What comes down from the sky goes through the roof (the user: "should destroy roofs as well ofc"): every roof
    /// within the radius falls in, as the game's own skyfallers do, crushing a little what is under it. A mountain's
    /// thick roof is left (the game's skyfallers leave it too, and its collapse kills whoever is under it).
    /// </summary>
    public class SpellEffect_BreakRoof : SpellEffect
    {
        public float radius = 1f;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            ManaCastUtility.AreaCells(run.map, PosOf(run, moment).ToIntVec3(), run.Size(radius), cells);
            cells.RemoveAll(c => !(run.map.roofGrid.RoofAt(c) is RoofDef r) || r.isThickRoof);
            if (cells.Count == 0) return;
            RoofDef first = run.map.roofGrid.RoofAt(cells[0]);
            if (!first.soundPunchThrough.NullOrUndefined()) first.soundPunchThrough.PlayOneShot(new TargetInfo(cells[0], run.map));
            RoofCollapserImmediate.DropRoofInCells(cells, run.map);
        }
    }

    // ── The sky ──────────────────────────────────────────────────────────────

    /// <summary>Sets the weather; with a duration it is held that long, then the game chooses again.</summary>
    public class SpellEffect_Weather : SpellEffect
    {
        public WeatherDef weather;
        public float duration;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            if (weather == null) return;
            MapComponent_SpellWorld.Of(run.map).HoldWeather(weather, SpellArea.Ticks(run, duration));
        }
    }

    /// <summary>Starts one of the game's conditions on the map (an eclipse, a cold snap) for `hours`.</summary>
    public class SpellEffect_Condition : SpellEffect
    {
        public GameConditionDef condition;
        public float hours = 6f;
        /// <summary>Conditions it ENDS on the map, if they are on (clear skies end a flashstorm). It may end without starting one.</summary>
        public List<GameConditionDef> end;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            if (!end.NullOrEmpty())
                foreach (GameCondition g in new List<GameCondition>(run.map.gameConditionManager.ActiveConditions))
                    if (end.Contains(g.def)) g.End();
            if (condition == null) return;
            int ticks = Mathf.Max(600, Mathf.RoundToInt(hours * GenDate.TicksPerHour * Mathf.Sqrt(Mathf.Max(run.potency, 0.01f)) * run.PassiveFactor(PassiveStat.Duration)));
            GameCondition have = run.map.gameConditionManager.GetActiveCondition(condition);
            if (have != null) { have.TicksLeft = Mathf.Max(have.TicksLeft, ticks); return; }
            run.map.gameConditionManager.RegisterCondition(GameConditionMaker.MakeCondition(condition, ticks));
        }
    }

    /// <summary>The game's blinding smoke over a circle: nothing is shot through it well.</summary>
    public class SpellEffect_Smoke : SpellEffect
    {
        public float radius = 3f;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            ManaCastUtility.Smoke(run.map, PosOf(run, moment).ToIntVec3(), run.Size(radius));
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim) => ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
    }

    /// <summary>Every gas and smoke within the radius is gone.</summary>
    public class SpellEffect_ClearGas : SpellEffect
    {
        public float radius = 6f;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            ManaCastUtility.AreaCells(run.map, PosOf(run, moment).ToIntVec3(), run.Size(radius), cells);
            foreach (IntVec3 c in cells)
                if (run.map.gasGrid.AnyGasAt(c)) run.map.gasGrid.SetDirect(c, 0, 0, 0, 0);
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim) => ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
    }

    // ── What grows ───────────────────────────────────────────────────────────

    /// <summary>Plants within the radius grow `days` of growth at once (or straight to harvestable).</summary>
    public class SpellEffect_Grow : SpellEffect
    {
        public float radius = 3f;
        public float days = 2f;
        public bool harvestable;

        private static readonly List<Thing> found = new List<Thing>();

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            SpellArea.Things(run, PosOf(run, moment).ToIntVec3(), radius, found);
            float d = days * run.LevelScale * Mathf.Sqrt(Mathf.Max(run.potency, 0.01f));
            foreach (Thing t in found)
            {
                if (!(t is Plant plant) || plant.Destroyed || plant.def.plant == null || plant.LifeStage == PlantLifeStage.Mature && !harvestable) continue;
                float to = plant.Growth + d / Mathf.Max(0.1f, plant.def.plant.growDays);
                if (harvestable) to = Mathf.Max(to, plant.def.plant.harvestMinGrowth);
                plant.Growth = Mathf.Clamp01(to);
                plant.DirtyMapMesh(plant.Map);
            }
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim) => ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
    }

    /// <summary>New plants on free natural ground within the radius: `count` of them, each one of `plants`.</summary>
    public class SpellEffect_Plant : SpellEffect
    {
        public List<ThingDef> plants;
        public int count = 5;
        public float radius = 3f;
        public float growth = 1f;
        /// <summary>Grass, flowers and crops on the cell give way to the new plant (trees never do).</summary>
        public bool wipe;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            if (plants.NullOrEmpty()) return;
            Map map = run.map;
            ManaCastUtility.AreaCells(map, PosOf(run, moment).ToIntVec3(), run.Size(radius), cells);
            cells.Shuffle();
            int want = Mathf.Max(1, Mathf.RoundToInt(count * run.LevelScale * Mathf.Sqrt(Mathf.Max(run.potency, 0.01f))));
            foreach (IntVec3 c in cells)
            {
                if (want <= 0) break;
                ThingDef def = plants.RandomElement();
                Plant old = c.GetPlant(map);
                if (def?.plant == null || (old != null && !(wipe && !old.def.plant.IsTree)) || c.GetEdifice(map) != null || !def.CanEverPlantAt(c, map, wipe, false)) continue;
                old?.Destroy();
                var plant = (Plant)GenSpawn.Spawn(def, c, map);
                plant.Growth = Mathf.Clamp(growth, 0.05f, 1f);
                plant.DirtyMapMesh(map);
                want--;
            }
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim) => ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
    }

    // ── Things ───────────────────────────────────────────────────────────────

    /// <summary>Makes things out of nothing: `count` of `thing` (of `stuff`) on the spot and the free cells by it.</summary>
    public class SpellEffect_Make : SpellEffect
    {
        public ThingDef thing;
        public ThingDef stuff;
        public int count = 1;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            if (thing == null) return;
            int left = Mathf.Max(1, Mathf.RoundToInt(count * run.potency * run.LevelScale));
            IntVec3 at = PosOf(run, moment).ToIntVec3();
            while (left > 0)
            {
                Thing t = ThingMaker.MakeThing(thing, thing.MadeFromStuff ? (stuff ?? GenStuff.DefaultStuffFor(thing)) : null);
                t.stackCount = Mathf.Min(left, Mathf.Max(1, thing.stackLimit));
                left -= t.stackCount;
                if (!GenPlace.TryPlaceThing(t, at, run.map, ThingPlaceMode.Near)) break;
            }
        }
    }

    /// <summary>Things on the ground within the radius become others: each item of `from` turns into `to`, at `ratio`.</summary>
    public class SpellEffect_Transmute : SpellEffect
    {
        public List<ThingDef> from;
        public ThingDef to;
        public float ratio = 1f;
        public float radius = 3f;

        private static readonly List<Thing> found = new List<Thing>();

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            if (to == null || from.NullOrEmpty()) return;
            SpellArea.Things(run, PosOf(run, moment).ToIntVec3(), radius, found);
            foreach (Thing t in found)
            {
                if (t.Destroyed || !t.Spawned || !from.Contains(t.def)) continue;
                int made = Mathf.Max(1, Mathf.RoundToInt(t.stackCount * ratio));
                IntVec3 c = t.Position;
                t.Destroy(DestroyMode.Vanish);
                while (made > 0)
                {
                    Thing n = ThingMaker.MakeThing(to, to.MadeFromStuff ? GenStuff.DefaultStuffFor(to) : null);
                    n.stackCount = Mathf.Min(made, Mathf.Max(1, to.stackLimit));
                    made -= n.stackCount;
                    if (!GenPlace.TryPlaceThing(n, c, run.map, ThingPlaceMode.Near)) break;
                }
            }
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim) => ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
    }

    /// <summary>Every item of a category within the radius is drawn onto the spot, in heaps.</summary>
    public class SpellEffect_Gather : SpellEffect
    {
        public ThingCategoryDef category;
        /// <summary>Only these things (when set, `category` is not asked).</summary>
        public List<ThingDef> things;
        public float radius = 8f;

        private static readonly List<Thing> found = new List<Thing>();

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            IntVec3 at = PosOf(run, moment).ToIntVec3();
            SpellArea.Things(run, at, radius, found);
            foreach (Thing t in found)
            {
                if (t.Destroyed || !t.Spawned || t.def.category != ThingCategory.Item || t.Position == at) continue;
                if (things != null ? !things.Contains(t.def) : category != null && !t.def.IsWithinCategory(category)) continue;
                t.DeSpawn();
                GenPlace.TryPlaceThing(t, at, run.map, ThingPlaceMode.Near);
            }
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim) => ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
    }

    /// <summary>ROT: what lies within the radius lives `days` in a moment: food and bodies rot as if those days had passed.</summary>
    public class SpellEffect_Rot : SpellEffect
    {
        public float radius = 3f;
        public float days = 1f;
        public bool items = true;
        public bool corpses = true;

        private static readonly List<Thing> found = new List<Thing>();

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            SpellArea.Things(run, PosOf(run, moment).ToIntVec3(), radius, found);
            foreach (Thing t in found)
            {
                if (t.Destroyed || (t is Corpse ? !corpses : !items)) continue;
                CompRottable rot = t.TryGetComp<CompRottable>();
                if (rot != null) rot.RotProgress += days * GenDate.TicksPerDay;
            }
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim) => ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
    }

    /// <summary>
    /// WEAR: what the one struck wears and holds (or everyone within the radius, enemies by default) loses `fraction` of
    /// its hit points, worn out by years in a moment; what has none left falls apart.
    /// </summary>
    public class SpellEffect_Wear : SpellEffect
    {
        public float radius;
        public float fraction = 0.2f;
        public bool allies;
        public bool enemies = true;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            foreach (Pawn p in SpellPeople.Find(run, moment, PosOf(run, moment), radius, allies, enemies, notSelf: true).ToList())
            {
                var gear = new List<Thing>();
                if (p.apparel != null) gear.AddRange(p.apparel.WornApparel);
                if (p.equipment != null) gear.AddRange(p.equipment.AllEquipmentListForReading);
                foreach (Thing g in gear)
                    if (g.def.useHitPoints && !g.Destroyed)
                        g.TakeDamage(new DamageInfo(DamageDefOf.Deterioration, Mathf.Max(1f, g.MaxHitPoints * fraction * run.potency)));
            }
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            if (radius > 0f) ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
        }
    }

    /// <summary>Every mineable rock within the radius breaks as if mined, its chunks and ore falling where it stood.</summary>
    public class SpellEffect_Mine : SpellEffect
    {
        public float radius = 1.5f;
        public float yield = 1f;

        private static readonly List<Thing> found = new List<Thing>();

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            SpellArea.Things(run, PosOf(run, moment).ToIntVec3(), radius, found);
            foreach (Thing t in found)
            {
                if (!(t is Mineable rock) || rock.Destroyed) continue;
                if (yield >= 1f || Rand.Chance(yield)) rock.DestroyMined(run.caster);
                else rock.Destroy(DestroyMode.KillFinalize);
            }
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim) => ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
    }

    /// <summary>
    /// Mends: buildings (and with the flags, mechanoids or items) within the radius, or the one aimed at, get `amount`
    /// hit points back each. `stuff` keeps it to things made of that (Stony, Metallic, Woody).
    /// </summary>
    public class SpellEffect_Repair : SpellEffect
    {
        public float amount = 50f;
        public float radius;
        public bool buildings = true;
        public bool mechs;
        public bool items;
        public StuffCategoryDef stuff;
        /// <summary>Natural rock (the face of a mountain, rubble walls of the ground itself) too: it is made of no stuff.</summary>
        public bool naturalRock;
        /// <summary>These things whatever they are made of (the walls a spell of the same affinity raised).</summary>
        public List<ThingDef> things;

        private static readonly List<Thing> found = new List<Thing>();

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            float hp = run.Power(amount);
            if (radius <= 0f && Struck(run, moment) is Thing one) { Mend(run, one, hp); return; }
            SpellArea.Things(run, PosOf(run, moment).ToIntVec3(), radius, found);
            foreach (Thing t in found) Mend(run, t, hp);
        }

        private void Mend(SpellRun run, Thing t, float hp)
        {
            if (t == null || t.Destroyed) return;
            if (t is Pawn p)
            {
                if (mechs && p.RaceProps.IsMechanoid) SpellEffect_Strike.Mend(p, hp);
                return;
            }
            bool building = t.def.category == ThingCategory.Building, item = t.def.category == ThingCategory.Item;
            if (!t.def.useHitPoints) return;
            bool named = things != null && things.Contains(t.def);
            bool rock = naturalRock && building && t.def.building != null && t.def.building.isNaturalRock;
            if (!named && !rock)
            {
                if ((building && !buildings) || (item && !items) || (!building && !item)) return;
                if (stuff != null && (t.Stuff == null || t.Stuff.stuffProps?.categories == null || !t.Stuff.stuffProps.categories.Contains(stuff))) return;
            }
            if (t.HitPoints >= t.MaxHitPoints) return;
            t.HitPoints = Mathf.Min(t.MaxHitPoints, t.HitPoints + Mathf.RoundToInt(hp));
            if (t is Building b) t.Map?.listerBuildingsRepairable.Notify_BuildingRepaired(b);
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            if (radius > 0f) ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
        }
    }

    /// <summary>
    /// CLEARS GROUND of its plants within &lt;radius&gt; of the moment (or the plant aimed at, with radius 0): with
    /// &lt;wildOnly&gt; (the default) only what grows there by itself, never what was sown, what stands in a growing
    /// zone or in a pot. With &lt;harvest&gt;, whatever is ripe drops its yield first (wood from a tree, a crop's food).
    /// </summary>
    public class SpellEffect_ClearPlants : SpellEffect
    {
        public float radius = 3f;
        public bool wildOnly = true;
        public bool harvest;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Map map = run.map;
            var plants = new List<Plant>();
            if (radius <= 0f)
            {
                if (Struck(run, moment) is Plant one) plants.Add(one);
            }
            else
            {
                foreach (IntVec3 c in GenRadial.RadialCellsAround(PosOf(run, moment).ToIntVec3(), Mathf.Min(run.Size(radius), GenRadial.MaxRadialPatternRadius - 1f), true))
                    if (c.InBounds(map) && c.GetPlant(map) is Plant p) plants.Add(p);
            }
            foreach (Plant p in plants)
            {
                if (p.Destroyed || !p.Spawned) continue;
                if (wildOnly && (p.sown || map.zoneManager.ZoneAt(p.Position) is Zone_Growing || (p.Position.GetEdifice(map)?.def.building?.SupportsPlants ?? false))) continue;
                if (harvest && p.HarvestableNow && p.def.plant.harvestedThingDef != null)
                {
                    int n = p.YieldNow();
                    if (n > 0)
                    {
                        Thing yielded = ThingMaker.MakeThing(p.def.plant.harvestedThingDef);
                        yielded.stackCount = n;
                        GenPlace.TryPlaceThing(yielded, p.Position, map, ThingPlaceMode.Near);
                    }
                }
                p.Destroy();
            }
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            if (radius > 0f) ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
        }
    }

    /// <summary>
    /// What is not wanted is gone: items, corpses, filth and chunks on the spot aimed at, or within the radius. Never a
    /// pawn, never a building.
    /// </summary>
    public class SpellEffect_Devour : SpellEffect
    {
        public float radius;
        public bool items = true;
        public bool corpses = true;
        public bool filth = true;
        public bool chunks = true;

        private static readonly List<Thing> found = new List<Thing>();

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            SpellArea.Things(run, PosOf(run, moment).ToIntVec3(), radius, found);
            foreach (Thing t in found)
            {
                if (t.Destroyed || t is Pawn || t.def.category == ThingCategory.Building) continue;
                bool isCorpse = t is Corpse, isFilth = t is Filth, isChunk = t.def.thingCategories != null && t.HasThingCategory(ThingCategoryDefOf.Chunks);
                if (isCorpse ? !corpses : isFilth ? !filth : isChunk ? !chunks : (!items || t.def.category != ThingCategory.Item)) continue;
                t.Destroy(DestroyMode.Vanish);
            }
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            if (radius > 0f) ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
        }
    }

    /// <summary>Food and bodies within the radius are fresh again: their rot is turned back.</summary>
    public class SpellEffect_Preserve : SpellEffect
    {
        public float radius = 3f;
        /// <summary>Seconds it keeps them from rotting at all. 0: it only turns the rot back, once.</summary>
        public float duration;

        private static readonly List<Thing> found = new List<Thing>();

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            SpellArea.Things(run, PosOf(run, moment).ToIntVec3(), radius, found);
            int until = duration > 0f ? Find.TickManager.TicksGame + SpellArea.Ticks(run, duration) : 0;
            foreach (Thing t in found)
            {
                CompRottable rot = t.TryGetComp<CompRottable>();
                if (rot == null) continue;
                rot.RotProgress = 0f;
                CompSpellPreserve keep = t.TryGetComp<CompSpellPreserve>();
                if (keep != null && until > 0) keep.until = Mathf.Max(keep.until, until);
            }
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim) => ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
    }

    /// <summary>Batteries within the radius are charged by `energy` each.</summary>
    public class SpellEffect_Power : SpellEffect
    {
        public float energy = 200f;
        public float radius = 3f;

        private static readonly List<Thing> found = new List<Thing>();

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            SpellArea.Things(run, PosOf(run, moment).ToIntVec3(), radius, found);
            float e = run.Power(energy);
            foreach (Thing t in found) t.TryGetComp<CompPowerBattery>()?.AddEnergy(e);
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim) => ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
    }

    /// <summary>
    /// POWER PLANTS AT FULL for a while: every power plant within &lt;radius&gt; (or only those listed in &lt;plants&gt;: the
    /// wind turbines in a gale) gives its whole rated power for &lt;duration&gt; seconds, whatever the wind or the sun.
    /// </summary>
    public class SpellEffect_PowerBoost : SpellEffect
    {
        public float radius = 8f;
        public float duration = 60f;
        public List<ThingDef> plants;

        private static readonly List<Thing> found = new List<Thing>();

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            SpellArea.Things(run, PosOf(run, moment).ToIntVec3(), radius, found);
            int until = Find.TickManager.TicksGame + SpellArea.Ticks(run, duration);
            foreach (Thing t in found)
            {
                if (!plants.NullOrEmpty() && !plants.Contains(t.def)) continue;
                CompSpellBoost boost = t.TryGetComp<CompSpellBoost>();
                if (boost != null) boost.until = Mathf.Max(boost.until, until);
            }
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim) => ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
    }

    /// <summary>What keeps what rots from rotting while a spell preserves it (<see cref="SpellEffect_Preserve"/>). Added at startup to every Def that rots.</summary>
    public class CompSpellPreserve : ThingComp
    {
        public int until;

        public override void CompTickRare()
        {
            if (until <= 0 || Find.TickManager.TicksGame >= until) return;
            CompRottable rot = parent.TryGetComp<CompRottable>();
            if (rot != null && rot.RotProgress > 0f) rot.RotProgress = 0f;
        }

        public override void PostExposeData()
        {
            Scribe_Values.Look(ref until, "moPreserveUntil");
        }
    }

    [StaticConstructorOnStartup]
    public static class SpellPreserveBoot
    {
        static SpellPreserveBoot()
        {
            foreach (ThingDef def in DefDatabase<ThingDef>.AllDefsListForReading)
            {
                if (def.comps == null || def.tickerType == TickerType.Never) continue;
                if (!def.comps.Any(c => c.compClass != null && typeof(CompRottable).IsAssignableFrom(c.compClass))) continue;
                if (!def.comps.Any(c => c.compClass == typeof(CompSpellPreserve))) def.comps.Add(new CompProperties(typeof(CompSpellPreserve)));
            }
        }
    }

    /// <summary>
    /// MELTING: a thing of ice loses hit points a second for as long as it is warmer than <see cref="freezeBelow"/>
    /// where it stands, faster the hotter (<see cref="perHourAt20"/> an hour at 20 degrees), and none below it. When it
    /// is gone it is gone (no wreck). A wall of ice raised in a frozen biome stands to the end of its time.
    /// </summary>
    public class CompProperties_Melt : CompProperties
    {
        public float perHourAt20 = 60f;
        public float freezeBelow;

        public CompProperties_Melt() { compClass = typeof(CompMelt); }
    }

    public class CompMelt : ThingComp
    {
        private float carried;

        private CompProperties_Melt Props => (CompProperties_Melt)props;

        public override void CompTick()
        {
            if (!parent.Spawned || !parent.IsHashIntervalTick(60)) return;
            float temp = parent.AmbientTemperature;
            if (temp <= Props.freezeBelow) return;
            carried += Props.perHourAt20 / 2500f * 60f * (temp - Props.freezeBelow) / 20f;
            int whole = Mathf.FloorToInt(carried);
            if (whole <= 0) return;
            carried -= whole;
            parent.HitPoints -= whole;
            if (parent.HitPoints <= 0) parent.Destroy(DestroyMode.Vanish);
        }

        public override void PostExposeData()
        {
            Scribe_Values.Look(ref carried, "moMelt");
        }
    }

    /// <summary>
    /// What keeps a power plant at full while a spell drives it (<see cref="SpellEffect_PowerBoost"/>). Added at startup
    /// to every power plant's Def, AFTER its own comps: comps tick in their order, so this runs once the plant has worked
    /// out its own output for the tick and before the power net reads it (the net ticks after every thing, map
    /// components after the net: from a map component the net never saw the change).
    /// </summary>
    public class CompSpellBoost : ThingComp
    {
        public int until;
        private CompPowerPlant plant;

        public override void CompTick()
        {
            if (until <= 0 || Find.TickManager.TicksGame >= until) return;
            if (plant == null) plant = parent.TryGetComp<CompPowerPlant>();
            if (plant == null) return;
            float full = -plant.Props.PowerConsumption;
            if (full > plant.PowerOutput) plant.PowerOutput = full;
        }

        public override void PostExposeData()
        {
            Scribe_Values.Look(ref until, "moBoostUntil");
        }
    }

    [StaticConstructorOnStartup]
    public static class SpellBoostBoot
    {
        static SpellBoostBoot()
        {
            foreach (ThingDef def in DefDatabase<ThingDef>.AllDefsListForReading)
            {
                if (def.comps == null || def.tickerType != TickerType.Normal) continue;
                if (!def.comps.Any(c => c.compClass != null && typeof(CompPowerPlant).IsAssignableFrom(c.compClass))) continue;
                if (!def.comps.Any(c => c.compClass == typeof(CompSpellBoost))) def.comps.Add(new CompProperties(typeof(CompSpellBoost)));
            }
        }
    }

    /// <summary>
    /// A WARD ON BUILDINGS: walls and doors within the radius, or the one aimed at, take `points` of damage less in all
    /// before it is spent (the Ward passives make it hold more); with a duration it also fades.
    /// </summary>
    public class SpellEffect_Fortify : SpellEffect
    {
        public float points = 100f;
        public float duration;
        public float radius;

        private static readonly List<Thing> found = new List<Thing>();

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            var world = MapComponent_SpellWorld.Of(run.map);
            float p = run.Power(points) * run.PassiveFactor(PassiveStat.Ward);
            int ticks = SpellArea.Ticks(run, duration);
            if (radius <= 0f && Struck(run, moment) is Thing one && one.def.category == ThingCategory.Building) { world.Fortify(one, p, ticks); return; }
            SpellArea.Things(run, PosOf(run, moment).ToIntVec3(), radius, found);
            foreach (Thing t in found)
                if (t.def.category == ThingCategory.Building && t.def.useHitPoints && !t.Destroyed) world.Fortify(t, p, ticks);
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            if (radius > 0f) ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
        }
    }
}
