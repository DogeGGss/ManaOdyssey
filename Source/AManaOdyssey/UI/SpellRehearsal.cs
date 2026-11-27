using System.Collections.Generic;
using ManaOdyssey.Vfx;
using ManaOdyssey.Vfx.Core;
using RimWorld;
using UnityEngine;
using Verse;

namespace ManaOdyssey.Hud
{
    /// <summary>
    /// The Spellforge's REHEARSAL: a spell played inside the UI, the mage on the left, a training dummy to the right at
    /// the spell's own distance, on a patch of ground, every step at its place and time as the looks-only caster plays it
    /// on the map (the same plan, <see cref="SpellCaster.Plan"/>). It plays again by itself a second after it ends.
    /// Nothing in it touches the world: the pawns are portraits, the effects are drawn as <see cref="VfxGui"/> draws
    /// them, flights and beams included.
    ///
    /// Shortcuts: a circle held out in front is flattened along the aim only (the rehearsal aims along an axis, so the
    /// flattening has no shear), and is not shaded toward the ground; pictures that ride the mage or the dummy stay where
    /// they stand (nobody moves in a rehearsal).
    /// </summary>
    public sealed class SpellRehearsal
    {
        /// <summary>A reaction playing now, for the window to name: where (GUI pixels in the last rect drawn) and how long since it began.</summary>
        public struct Banner
        {
            public Reactions.Kind kind;
            public Vector2 at;
            public float age;
            /// <summary>The two affinities that met.</summary>
            public string a, b;
        }

        public bool Paused { get; set; }
        /// <summary>Seconds into the current play, and how long one play lasts.</summary>
        public float Time { get; private set; }
        public float Length { get; private set; }
        /// <summary>How far the dummy stands, in cells (0: a spell on the mage, no dummy).</summary>
        public float Distance { get; private set; } = 8f;
        public List<Banner> Banners { get; } = new List<Banner>();

        private const float Gap = 1f;           // seconds between the end of one play and the next
        private const float LongestLoop = 6f;   // a loop nothing lets go of is shown this long
        private SpellDef spell;
        private Pawn caster;
        private List<SpellPlay> plays = new List<SpellPlay>();
        private readonly List<float> ends = new List<float>();
        private Vector3 from, to;
        private Rect view;                      // the cells shown: x east, y north
        private Vector2 centre;                 // where the view's middle is, in GUI pixels, as last drawn
        private Rect drawn;                     // the rect it was last drawn into
        private float ppc;
        private int round;                      // which play this is: each has its own seeds
        private static readonly VfxDrawList draws = new VfxDrawList();
        private static readonly bool PlainGui = VersionControl.CurrentMajor > 1 || VersionControl.CurrentMinor >= 7;

        /// <summary>Plays this spell from the start (the same spell again goes on unless <paramref name="restart"/>).</summary>
        public void Show(SpellDef spell, Pawn caster, bool restart = false)
        {
            if (spell == this.spell && caster == this.caster && !restart) return;
            this.spell = spell;
            this.caster = caster;
            Plan();
            Time = 0f;
            round++;
            Banners.Clear();
        }

        public void Restart()
        {
            Time = 0f;
            round++;
            Banners.Clear();
        }

        /// <summary>Advances it by real seconds: once a frame, from the window's WindowUpdate.</summary>
        public void Update(float seconds)
        {
            if (spell == null || Paused) return;
            Time += Mathf.Min(seconds, 0.1f);
            if (Time > Length + Gap)
            {
                // A new play: the plan is drawn again, so what scatters falls elsewhere.
                Plan();
                Time = 0f;
                round++;
            }
            Banners.Clear();
            foreach (SpellPlay p in plays)
            {
                if (p.step.id == null || p.step.id[0] != 'R' || Time < p.start || Time > p.start + 2.4f) continue;
                Reactions.Kind kind = KindOf(p.step.fx);
                if (kind == Reactions.Kind.None) continue;
                Pair(kind, out string a, out string b);
                Banners.Add(new Banner { kind = kind, at = drawn.position + Gui(p.pos), age = Time - p.start, a = a, b = b });
            }
        }

        /// <summary>Lets go of what it holds. The window calls it when it closes.</summary>
        public void Release()
        {
            spell = null;
            caster = null;
            plays.Clear();
            Banners.Clear();
        }

        // ── The plan ─────────────────────────────────────────────────────────

        private void Plan()
        {
            plays.Clear();
            ends.Clear();
            Length = 0f;
            if (spell?.steps == null) return;
            SpellCaster.Warm(spell);
            Distance = DistanceOf(spell);
            from = Vector3.zero;
            to = new Vector3(Distance, 0f, 0f);
            Rand.PushState(round * 7919 + 17);
            plays = SpellCaster.Plan(spell, from, spell.target == SpellTarget.Self ? from : to, 1, 1f, true);
            Rand.PopState();
            float reach = 1f;
            foreach (SpellPlay p in plays)
            {
                VfxComp comp = p.step.fx.Comp;
                float end = p.start + (float)(comp.hasLoop ? (p.release >= 0f ? p.release + comp.duration - comp.loopEnd : LongestLoop) : comp.duration);
                ends.Add(end);
                Length = Mathf.Max(Length, end);
                // What the spell covers about its spot: what happens there, not the mage's own circle or aura.
                Vector3 at = p.flies ? p.b : p.pos;
                if (!p.flies && p.ride == SpellPlay.Ride.Caster) continue;
                reach = Mathf.Max(reach, (at - to).MagnitudeHorizontal() + 1.6f * p.scale);
            }
            Length = Mathf.Min(Length, 14f);
            // The mage, the dummy and what the spell covers about the spot, with room above for what rises or falls (the page's frameRehearsal).
            float around = Mathf.Min(reach, 9f) + 1.2f;
            float spot = spell.target == SpellTarget.Self ? 0f : Distance;
            float x0 = Mathf.Min(-2.6f, spot - around), x1 = Mathf.Max(Distance + 2.6f, spot + around);
            float y0 = -Mathf.Max(2.2f, around), y1 = Mathf.Max(3.6f, around + 1.5f);
            view = Rect.MinMaxRect(x0, y0, x1, y1);
        }

        /// <summary>How far the dummy stands: the page's rehearsal distances by what the spell is.</summary>
        private static float DistanceOf(SpellDef spell)
        {
            SpellCast c = spell.cast;
            if (c == null) return 8f;
            if (c.aim == SpellAim.Self)
            {
                if (c.effects != null) foreach (SpellEffect e in c.effects) if (e is SpellEffect_Burst) return 3f;
                return 0f;
            }
            if (c.melee) return Mathf.Max(spell.range, 1.5f);
            if (c.landing) return Mathf.Clamp(spell.range, 3f, 14f);
            if (c.effects != null) foreach (SpellEffect e in c.effects) if (e is SpellEffect_Cone) return 6f;
            return 8f;
        }

        private static Reactions.Kind KindOf(VfxDef fx)
        {
            string n = fx?.defName;
            if (n == null || !n.StartsWith("MO_Reaction_")) return Reactions.Kind.None;
            n = n.Substring("MO_Reaction_".Length);
            int cut = n.IndexOf('_');
            if (cut > 0) n = n.Substring(0, cut);
            return System.Enum.TryParse(n, out Reactions.Kind k) ? k : Reactions.Kind.None;
        }

        // The two affinities a reaction of this spell is between, read off its effects ("A>B").
        private void Pair(Reactions.Kind kind, out string a, out string b)
        {
            a = b = null;
            if (spell.cast?.effects == null) return;
            foreach (SpellEffect e in spell.cast.effects)
            {
                if (e?.affinity == null || e.affinity.IndexOf('>') < 0) continue;
                string second = Reactions.Split(e.affinity, out string first);
                if (Forge.Spellforge.ReactionOf(first, second) != kind) continue;
                a = first;
                b = second;
                return;
            }
        }

        // ── Drawing ──────────────────────────────────────────────────────────

        private Vector2 Gui(Vector3 cell) => new Vector2(centre.x + (cell.x - view.center.x) * ppc, centre.y - (cell.z - view.center.y) * ppc);

        /// <summary>Draws it into <paramref name="rect"/> (GUI pixels), clipped to it. Repaint only.</summary>
        public void Draw(Rect rect)
        {
            if (Event.current.type != EventType.Repaint || spell == null) return;
            drawn = rect;
            GUI.BeginClip(rect);
            try
            {
                var inner = new Rect(0f, 0f, rect.width, rect.height);
                centre = inner.center;
                ppc = Mathf.Clamp(Mathf.Min(rect.width / view.width, rect.height / view.height), 6f, 120f);
                Ground(inner);
                // The ground pictures under the pawns, the rest over them: in a picture that is how the map draws them.
                Effects(true);
                Pawns();
                Effects(false);
            }
            finally
            {
                GUI.EndClip();
            }
        }

        private Texture2D ground;

        private void Ground(Rect inner)
        {
            if (ground == null) ground = TerrainDefOf.Soil?.graphic?.MatSingle?.mainTexture as Texture2D ?? BaseContent.GreyTex;
            // A terrain texture spans 16 x 16 cells, as the game lays it: tiles from the mage's cell (the texture is
            // not made to repeat by itself).
            float tile = 16f * ppc;
            Vector2 o = Gui(new Vector3(-8f, 0f, 8f));
            float x0 = o.x - Mathf.Ceil(o.x / tile) * tile, y0 = o.y - Mathf.Ceil(o.y / tile) * tile;
            Color keep = GUI.color;
            GUI.color = new Color(0.62f, 0.62f, 0.66f);
            for (float x = x0; x < inner.width; x += tile)
                for (float y = y0; y < inner.height; y += tile)
                    GUI.DrawTexture(new Rect(x, y, tile, tile), ground);
            GUI.color = keep;
        }

        private void Pawns()
        {
            if (caster == null) return;
            float size = 2f * ppc;
            if (Distance > 0f) Pawn(to, Rot4.West, size, new Color(0.16f, 0.17f, 0.22f, 0.92f));
            Pawn(from, Distance > 0f ? Rot4.East : Rot4.South, size, Color.white);
        }

        // The portrait camera sees 2 cells at zoom 1: a square portrait of 2 cells is the pawn at the map's scale.
        private void Pawn(Vector3 at, Rot4 facing, float size, Color tint)
        {
            RenderTexture tex = PortraitsCache.Get(caster, new Vector2(128f, 128f), facing, Vector3.zero, 1f);
            if (tex == null) return;
            Vector2 g = Gui(at);
            Color keep = GUI.color;
            GUI.color = tint;
            GUI.DrawTexture(new Rect(g.x - size / 2f, g.y - size / 2f, size, size), tex);
            GUI.color = keep;
        }

        private void Effects(bool groundPlane)
        {
            for (int i = 0; i < plays.Count; i++)
            {
                SpellPlay p = plays[i];
                float age = Time - p.start;
                if (age < 0f || Time > ends[i]) continue;
                Play(p, i, age, groundPlane);
            }
        }

        private void Play(SpellPlay p, int index, float age, bool groundPlane)
        {
            VfxDef def = p.step.fx;
            VfxComp comp = def.Comp;
            if (comp == null || !VfxTextures.IsWarm(def)) { VfxTextures.Warm(def); return; }
            var state = new VfxInstanceState
            {
                age = age,
                release = p.release >= 0f ? p.release : double.PositiveInfinity,
                seed = (uint)(index * 2654435761u) ^ (uint)round,
                scale = p.scale * VfxLevels.Scale(1),
                level = 1,
            };
            Vector3 origin;
            if (p.flies)
            {
                Vector3 line = p.b - p.a;
                line.y = 0f;
                origin = p.a;
                state.travelX = line.x;
                state.travelY = line.z;
                state.travelTime = p.span ? 0f : Mathf.Max(p.travel, 0.001f);
                float rot = line.sqrMagnitude > 0.0001f ? line.AngleFlat() : 0f;
                if (!p.span)
                {
                    state.bendX = p.bend.x;
                    state.bendY = p.bend.z;
                    Vector3 leaves = line + p.bend * 2f;
                    if (p.bend.sqrMagnitude > 0f && leaves.sqrMagnitude > 0.0001f) rot = leaves.AngleFlat();
                }
                state.rot = rot;
            }
            else
            {
                origin = p.ride == SpellPlay.Ride.Caster ? from + p.fore : p.ride == SpellPlay.Ride.Target ? to : p.pos;
                state.rot = p.rotation;
            }
            if (VfxEvaluator.IsFinished(comp, state.age, state.release)) return;
            VfxEvaluator.Evaluate(comp, ref state, draws);
            if (draws.n == 0) return;
            VfxEvaluator.Sort(draws);

            // Upright: flattened along the aim about its origin (an axis aim: no shear).
            float lx = 1f, lz = 1f;
            if (p.stand)
            {
                float s = Mathf.Sin(p.aim * Mathf.Deg2Rad), c = Mathf.Cos(p.aim * Mathf.Deg2Rad), k = VfxStanding.Flat(p.aim);
                lx = c * c + k * s * s;
                lz = s * s + k * c * c;
            }
            Vector2 o = Gui(origin);
            VfxElementDef[] elements = def.Elements;
            Matrix4x4 keep = GUI.matrix;
            Color keepColor = GUI.color;
            for (int i = 0; i < draws.n; i++)
            {
                VfxDraw d = draws.d[i];
                if (VfxComp.IsScreenMode(d.mode) || (d.plane == VfxComp.PlaneGround) != groundPlane) continue;
                if (p.step.quiet && d.mode >= VfxComp.ModeInk) continue;
                // RimWorld 1.7 draws a GUI image without its additive blend: a glow companion (baked soft, its alpha
                // reaching its frame) then shows as a pale square. Its sprite is still drawn.
                if (PlainGui && d.glow != 0) continue;
                VfxElementDef el = elements[d.slot];
                if (el == null) continue;
                Material src = d.glow != 0 ? el.GlowMaterial() : el.MaterialFor(d.mode);
                if (src == null || src.mainTexture == null) continue;
                var col = new Color((float)d.r, (float)d.g, (float)d.b, (float)d.a);
                if (col.a <= 0.002f) continue;
                int cols = d.glow != 0 ? el.glowGrid.x : el.grid.x, rows = d.glow != 0 ? el.glowGrid.z : el.grid.z;
                int frame = d.frame, cx = frame % cols, cy = frame / cols;
                var uv = new Rect((float)cx / cols, 1f - (float)(cy + 1) / rows, 1f / cols, 1f / rows);
                float w = (float)d.w * ppc, h = (float)d.h * ppc;
                var at = new Vector2(o.x + (float)d.x * ppc * lx, o.y - (float)d.y * ppc * lz);
                if (d.rot != 0) GUIUtility.RotateAroundPivot((float)d.rot, at);
                if (p.stand) GUIUtility.ScaleAroundPivot(new Vector2(lx, lz), at);
                var quad = new Rect(at.x - w / 2f, at.y - h / 2f, w, h);
                if (PlainGui)
                {
                    GUI.color = col;
                    GUI.DrawTextureWithTexCoords(quad, src.mainTexture, uv);
                }
                else
                {
                    Material mat = Copy(src);
                    mat.color = col;
                    Graphics.DrawTexture(quad, src.mainTexture, uv, 0, 0, 0, 0, mat);
                }
                GUI.matrix = keep;
            }
            GUI.color = keepColor;
        }

        // GUI copies of element materials, so a colour set per quad never touches the map's.
        private static readonly Dictionary<Material, Material> copies = new Dictionary<Material, Material>();

        private static Material Copy(Material src)
        {
            if (copies.TryGetValue(src, out Material m) && m != null && m.mainTexture == src.mainTexture) return m;
            m = new Material(src) { name = src.name + "_rehearsal" };
            copies[src] = m;
            return m;
        }
    }
}
