using System.Collections.Generic;
using ManaOdyssey.Vfx;
using RimWorld;
using UnityEngine;
using Verse;

namespace ManaOdyssey
{
    /// <summary>
    /// What spells change in the world for a while, and must change back: ground turned to ice or mud, walls raised
    /// for a minute, a roof of cloud, the weather held, a wall made to take less. Unlike a run (<see cref="SpellRun"/>),
    /// this is SAVED: a wall of ice raised before a save still melts after it. One per map, made by the game.
    ///
    /// It also keeps, unsaved, where every pawn stood for the last few seconds (Rewind Step: <see cref="WhereWas"/>).
    /// </summary>
    public class MapComponent_SpellWorld : MapComponent
    {
        private class TerrainBack : IExposable
        {
            public IntVec3 cell;
            public TerrainDef was, made;
            /// <summary>What lay under a floor that the spell's ground replaced (the game forgets it when the ground is set).</summary>
            public TerrainDef under;
            public int until;

            public void ExposeData()
            {
                Scribe_Values.Look(ref cell, "cell");
                Scribe_Defs.Look(ref was, "was");
                Scribe_Defs.Look(ref under, "under");
                Scribe_Defs.Look(ref made, "made");
                Scribe_Values.Look(ref until, "until");
            }
        }

        private class Timed : IExposable
        {
            public Thing thing;
            public IntVec3 cell = IntVec3.Invalid;      // a roof
            public int until;
            public float points;                        // a building's ward

            public void ExposeData()
            {
                Scribe_References.Look(ref thing, "thing");
                Scribe_Values.Look(ref cell, "cell", IntVec3.Invalid);
                Scribe_Values.Look(ref until, "until");
                Scribe_Values.Look(ref points, "points");
            }
        }

        /// <summary>
        /// One of a mage's MARKS (<see cref="SpellEffect_Mark"/>): on the ground, or on someone, numbered in the order
        /// they were set. Its picture plays for as long as it lasts, and again after a load.
        /// </summary>
        public class Mark : IExposable
        {
            public Pawn caster;
            public IntVec3 cell;
            public Thing on;
            public int order;
            public int until;
            public VfxDef fx;
            public int level = 1;
            public float scale = 1f;
            internal VfxHandle handle;
            internal bool shown;

            /// <summary>Where it is now: on whoever carries it, or on its cell.</summary>
            public Vector3 Pos
            {
                get
                {
                    Vector3 p = on != null && on.Spawned ? on.DrawPos : cell.ToVector3Shifted();
                    p.y = 0f;
                    return p;
                }
            }

            public IntVec3 Cell => on != null && on.Spawned ? on.Position : cell;

            public void ExposeData()
            {
                Scribe_References.Look(ref caster, "caster");
                Scribe_Values.Look(ref cell, "cell");
                Scribe_References.Look(ref on, "on");
                Scribe_Values.Look(ref order, "order");
                Scribe_Values.Look(ref until, "until");
                Scribe_Defs.Look(ref fx, "fx");
                Scribe_Values.Look(ref level, "level", 1);
                Scribe_Values.Look(ref scale, "scale", 1f);
            }
        }

        private List<Mark> marks = new List<Mark>();
        private int markCount;

        private List<TerrainBack> terrain = new List<TerrainBack>();
        private List<Timed> things = new List<Timed>();
        private List<Timed> roofs = new List<Timed>();
        private List<Timed> wards = new List<Timed>();
        private WeatherDef heldWeather;
        private int weatherUntil;

        // Where each pawn stood, every Step ticks, the newest last. Not saved: a few seconds of the past.
        private const int Step = 15, Kept = 120;   // 30 s of where everyone stood (Rewind, the God spell, reaches that far)
        private readonly Dictionary<Pawn, List<IntVec3>> trail = new Dictionary<Pawn, List<IntVec3>>();
        private readonly List<Pawn> gone = new List<Pawn>();

        public MapComponent_SpellWorld(Map map) : base(map) { }

        public static MapComponent_SpellWorld Of(Map map) => map?.GetComponent<MapComponent_SpellWorld>();

        private static int Now => Find.TickManager.TicksGame;

        // ── Ground ───────────────────────────────────────────────────────────

        /// <summary>Turns a cell's ground into <paramref name="to"/>; with ticks above 0, it turns back after them.</summary>
        public void SetTerrain(IntVec3 c, TerrainDef to, int ticks)
        {
            if (!c.InBounds(map)) return;       // a spell cast against the map's edge reaches past it
            TerrainDef was = map.terrainGrid.TerrainAt(c);
            if (was == to) return;
            if (ticks > 0)
            {
                // A cell changed twice turns back to what it was before the first.
                TerrainBack old = terrain.Find(t => t.cell == c);
                if (old != null) { old.made = to; old.until = Mathf.Max(old.until, Now + ticks); }
                else terrain.Add(new TerrainBack { cell = c, was = was, made = to, under = map.terrainGrid.UnderTerrainAt(c), until = Now + ticks });
            }
            else terrain.RemoveAll(t => t.cell == c);
            map.terrainGrid.SetTerrain(c, to);
        }

        /// <summary>
        /// The ground as it was. A FLOOR IS TWO LAYERS, the floor and the ground under it, and the spell's ground was left
        /// in the lower one for good in two cases (release tests, 2026-11-24): a spell cast OVER a floor (the floor came back
        /// with the spell's ice under it), and a floor laid over the spell's ground while it lasted (the ice stayed under it).
        /// Taking the floor up then showed the spell's ground, for ever.
        /// </summary>
        private void GiveBack(TerrainBack t)
        {
            if (!t.cell.InBounds(map) || t.was == null) return;
            TerrainGrid grid = map.terrainGrid;
            if (grid.TerrainAt(t.cell) == t.made)
            {
                grid.SetTerrain(t.cell, t.was);
                if (t.under != null && grid.UnderTerrainAt(t.cell) == t.made) grid.SetUnderTerrain(t.cell, t.under);
            }
            // something built since stays, on the ground the spell found
            else if (grid.UnderTerrainAt(t.cell) == t.made) grid.SetUnderTerrain(t.cell, t.under ?? t.was);
        }

        // ── Things that go again ─────────────────────────────────────────────

        /// <summary>The thing is destroyed after that many ticks (a wall of ice melts, a pane of light fades).</summary>
        public void Expire(Thing thing, int ticks)
        {
            if (thing != null && ticks > 0) things.Add(new Timed { thing = thing, until = Now + ticks });
        }

        /// <summary>A roof laid on a cell that had none, taken away after that many ticks.</summary>
        public void TempRoof(IntVec3 c, RoofDef roof, int ticks)
        {
            // a room raised against the map's edge: a cell off the map logged an error and roofed the far side's edge instead
            if (!c.InBounds(map) || map.roofGrid.RoofAt(c) != null) return;
            map.roofGrid.SetRoof(c, roof);
            if (ticks > 0) roofs.Add(new Timed { cell = c, until = Now + ticks });
        }

        /// <summary>
        /// ANTI-MAGIC: what spells changed here comes undone now, within <paramref name="radius"/> of <paramref name="center"/>
        /// (null: the whole map): things raised (walls), ground turned, roofs laid, wards on buildings. Marks are left.
        /// </summary>
        public void Undo(IntVec3? center, float radius)
        {
            float r2 = radius * radius;
            bool In(IntVec3 c) => center == null || (c - center.Value).LengthHorizontalSquared <= r2;
            for (int i = terrain.Count - 1; i >= 0; i--)
            {
                TerrainBack t = terrain[i];
                if (!In(t.cell)) continue;
                terrain.RemoveAt(i);
                GiveBack(t);
            }
            for (int i = things.Count - 1; i >= 0; i--)
            {
                Thing t = things[i].thing;
                if (t == null || t.Destroyed) { things.RemoveAt(i); continue; }
                if (!t.Spawned || !In(t.Position)) continue;
                things.RemoveAt(i);
                Vector3 at = t.DrawPos;
                t.Destroy(DestroyMode.Vanish);
                AntiMagic.Show(map, at, 0.8f);
            }
            for (int i = roofs.Count - 1; i >= 0; i--)
            {
                IntVec3 c = roofs[i].cell;
                if (!In(c)) continue;
                roofs.RemoveAt(i);
                if (c.InBounds(map)) map.roofGrid.SetRoof(c, null);
            }
            wards.RemoveAll(w => w.thing == null || !w.thing.Spawned || In(w.thing.Position));
        }

        // ── Weather ──────────────────────────────────────────────────────────

        /// <summary>Holds the weather for that many ticks: the game would otherwise change it whenever it likes.</summary>
        public void HoldWeather(WeatherDef weather, int ticks)
        {
            if (weather == null) return;
            map.weatherManager.TransitionTo(weather);
            heldWeather = ticks > 0 ? weather : null;
            weatherUntil = Now + ticks;
        }

        // ── Wards on buildings ───────────────────────────────────────────────

        public int WardCount => wards.Count;

        /// <summary>The building takes this much less, in all, before the ward is spent (ticks 0: until it is).</summary>
        public void Fortify(Thing building, float points, int ticks)
        {
            if (building == null || points <= 0f) return;
            Timed have = wards.Find(w => w.thing == building);
            if (have != null) { have.points = Mathf.Max(have.points, points); have.until = ticks > 0 ? Mathf.Max(have.until, Now + ticks) : 0; return; }
            wards.Add(new Timed { thing = building, points = points, until = ticks > 0 ? Now + ticks : 0 });
        }

        /// <summary>Takes what it can of a blow on a warded building. Returns what is left of the blow.</summary>
        public float Absorb(Thing building, float amount)
        {
            for (int i = 0; i < wards.Count; i++)
            {
                Timed w = wards[i];
                if (w.thing != building) continue;
                float took = Mathf.Min(w.points, amount);
                w.points -= took;
                if (w.points <= 0.01f) wards.RemoveAt(i);
                return amount - took;
            }
            return amount;
        }

        public bool Warded(Thing building) => wards.Exists(w => w.thing == building);

        /// <summary>Is any building of this map warded at all (every blow on a building asks).</summary>
        public bool AnyWards => wards.Count > 0;

        // ── Marks ────────────────────────────────────────────────────────────

        /// <summary>A new mark of the caster's. Past their limit, the oldest goes.</summary>
        public Mark AddMark(Pawn caster, IntVec3 cell, Thing on, int limit, int ticks, VfxDef fx, int level, float scale)
        {
            if (caster == null) return null;
            if (limit > 0)
            {
                int have = 0;
                for (int i = 0; i < marks.Count; i++) if (marks[i].caster == caster) have++;
                while (have >= limit)
                {
                    Mark oldest = null;
                    for (int i = 0; i < marks.Count; i++)
                        if (marks[i].caster == caster && (oldest == null || marks[i].order < oldest.order)) oldest = marks[i];
                    if (oldest == null) break;
                    RemoveMark(oldest);
                    have--;
                }
            }
            var mark = new Mark { caster = caster, cell = cell, on = on, order = ++markCount, until = ticks > 0 ? Now + ticks : 0, fx = fx, level = level, scale = scale };
            marks.Add(mark);
            Show(mark);
            return mark;
        }

        /// <summary>The caster's marks on this map, in the order they were set.</summary>
        public void MarksOf(Pawn caster, List<Mark> into)
        {
            into.Clear();
            for (int i = 0; i < marks.Count; i++) if (marks[i].caster == caster) into.Add(marks[i]);
            into.SortBy(m => m.order);
        }

        public Mark NearestMark(Pawn caster, IntVec3 c)
        {
            Mark best = null;
            float bestDist = float.MaxValue;
            for (int i = 0; i < marks.Count; i++)
            {
                if (marks[i].caster != caster) continue;
                float d = (marks[i].Cell - c).LengthHorizontalSquared;
                if (d < bestDist) { best = marks[i]; bestDist = d; }
            }
            return best;
        }

        public void RemoveMark(Mark mark)
        {
            if (mark == null || !marks.Remove(mark)) return;
            mark.handle.Release();
        }

        private void Show(Mark m)
        {
            m.shown = true;
            if (m.fx == null) return;
            if (m.on != null && m.on.Spawned && m.on.Map == map) m.handle = VfxPlayer.PlayAttached(m.fx, m.on, 0f, m.scale, m.level);
            else m.handle = VfxPlayer.Play(m.fx, map, m.cell.ToVector3Shifted(), 0f, m.scale, m.level);
        }

        private void TickMarks(int now)
        {
            for (int i = marks.Count - 1; i >= 0; i--)
            {
                Mark m = marks[i];
                if (m.caster == null || m.caster.Destroyed || (m.until > 0 && now >= m.until)) { RemoveMark(m); continue; }
                if (m.on != null)
                {
                    // Whoever carries it is gone or dead: the mark stays where they last stood.
                    if (m.on.Destroyed || !m.on.Spawned || m.on.Map != map || (m.on is Pawn p && p.Dead))
                    {
                        m.on = null;
                        m.handle.Release();
                        m.shown = false;
                    }
                    else m.cell = m.on.Position;
                }
                if (!m.shown) Show(m);
            }
        }

        // ── Where people stood ───────────────────────────────────────────────

        /// <summary>Where the pawn stood about that many seconds ago (as far back as is kept), or Invalid.</summary>
        public IntVec3 WhereWas(Pawn pawn, float seconds)
        {
            if (pawn == null || !trail.TryGetValue(pawn, out List<IntVec3> list) || list.Count == 0) return IntVec3.Invalid;
            int back = Mathf.Clamp(Mathf.RoundToInt(seconds * 60f / Step), 0, list.Count - 1);
            return list[list.Count - 1 - back];
        }

        public override void MapComponentTick()
        {
            int now = Now;
            if (now % Step == 0) Record();
            if (now % 30 != 0) return;
            TickMarks(now);
            for (int i = terrain.Count - 1; i >= 0; i--)
            {
                TerrainBack t = terrain[i];
                if (now < t.until) continue;
                terrain.RemoveAt(i);
                GiveBack(t);
            }
            for (int i = things.Count - 1; i >= 0; i--)
            {
                if (now < things[i].until) continue;
                Thing t = things[i].thing;
                things.RemoveAt(i);
                if (t != null && !t.Destroyed) t.Destroy(DestroyMode.Vanish);
            }
            for (int i = roofs.Count - 1; i >= 0; i--)
            {
                if (now < roofs[i].until) continue;
                IntVec3 c = roofs[i].cell;
                roofs.RemoveAt(i);
                if (c.InBounds(map)) map.roofGrid.SetRoof(c, null);
            }
            for (int i = wards.Count - 1; i >= 0; i--)
                if (wards[i].thing == null || wards[i].thing.Destroyed || (wards[i].until > 0 && now >= wards[i].until)) wards.RemoveAt(i);
            if (heldWeather != null)
            {
                if (now >= weatherUntil) { heldWeather = null; map.weatherDecider.StartNextWeather(); }
                else if (map.weatherManager.curWeather != heldWeather && map.weatherManager.lastWeather != heldWeather) map.weatherManager.TransitionTo(heldWeather);
            }
        }

        private void Record()
        {
            IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (!trail.TryGetValue(p, out List<IntVec3> list)) trail[p] = list = new List<IntVec3>(Kept);
                if (list.Count >= Kept) list.RemoveAt(0);
                list.Add(p.Position);
            }
            if (Now % (Step * Kept) != 0) return;
            gone.Clear();
            foreach (Pawn p in trail.Keys) if (!p.Spawned || p.Map != map) gone.Add(p);
            for (int i = 0; i < gone.Count; i++) trail.Remove(gone[i]);
        }

        public override void ExposeData()
        {
            Scribe_Collections.Look(ref terrain, "moTerrain", LookMode.Deep);
            Scribe_Collections.Look(ref things, "moExpiring", LookMode.Deep);
            Scribe_Collections.Look(ref roofs, "moRoofs", LookMode.Deep);
            Scribe_Collections.Look(ref wards, "moWards", LookMode.Deep);
            Scribe_Defs.Look(ref heldWeather, "moWeather");
            Scribe_Values.Look(ref weatherUntil, "moWeatherUntil");
            Scribe_Collections.Look(ref marks, "moMarks", LookMode.Deep);
            Scribe_Values.Look(ref markCount, "moMarkCount");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (marks == null) marks = new List<Mark>();
                marks.RemoveAll(m => m.caster == null);
                if (terrain == null) terrain = new List<TerrainBack>();
                if (things == null) things = new List<Timed>();
                if (roofs == null) roofs = new List<Timed>();
                if (wards == null) wards = new List<Timed>();
                things.RemoveAll(t => t.thing == null);
                wards.RemoveAll(t => t.thing == null);
            }
        }
    }
}
