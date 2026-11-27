using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using ManaOdyssey.Vfx.Core;

namespace ManaOdyssey.Vfx
{
    /// <summary>
    /// GROUND (2026-11-22, the user on the Mana Domains: "something similar to jjk with a visual ground change, you could work
    /// on it with the vfx forge, with an easy declinaison for each affinity"): an effect that turns the ground round its origin
    /// into another floor. A tileable picture laid in WORLD space (it does not slide when the effect follows a pawn: the
    /// effect is a window onto it), as a disc whose edge wanders and fades, that spreads out from the middle over
    /// <see cref="open"/> seconds and draws back over <see cref="close"/> once the effect is let go. Drawn under what stands
    /// and darkened by night (Map/Transparent, queue 2900, after the terrain, before pawns and buildings, which write depth);
    /// its LIGHT, a second tileable picture of what glows in it, is added after the light overlay (Map/MoteGlow). Both take
    /// the disc's fade as vertex alpha (both shaders multiply it in, read off 1.7's shader sources). Not the evaluator's
    /// business, like a standing effect: it exists once a side, here and VfxForge/core/ground.js. CHANGE BOTH.
    /// </summary>
    public class VfxGroundDef
    {
        /// <summary>The floor: a VfxElementDef of one frame that tiles.</summary>
        public string element;
        /// <summary>What glows in it (optional): one frame, tiling with the floor, drawn as added light.</summary>
        public string lightElement;
        /// <summary>Cells one tile of both pictures spans.</summary>
        public float tile = 8f;
        /// <summary>Its radius in cells at scale 1 (times the effect's scale).</summary>
        public float radius = 16f;
        /// <summary>Cells over which its edge fades out.</summary>
        public float edge = 2.5f;
        /// <summary>How far its edge wanders in and out, as a share of its radius.</summary>
        public float rough = 0.07f;
        /// <summary>Seconds it takes to spread from the middle to its edge.</summary>
        public float open = 0.9f;
        /// <summary>Seconds it takes to draw back in once the effect is let go.</summary>
        public float close = 0.6f;
        public float opacity = 1f;
        public float lightOpacity = 1f;
        /// <summary>Seconds a breath of its light takes (0: it does not breathe).</summary>
        public float lightPulse;

        [Unsaved] internal VfxElementDef el, lightEl;

        internal void Resolve()
        {
            el = element.NullOrEmpty() ? null : DefDatabase<VfxElementDef>.GetNamedSilentFail(element);
            lightEl = lightElement.NullOrEmpty() ? null : DefDatabase<VfxElementDef>.GetNamedSilentFail(lightElement);
        }

        internal IEnumerable<string> Errors()
        {
            if (element.NullOrEmpty()) yield return "<ground> has no <element>";
            else if (DefDatabase<VfxElementDef>.GetNamedSilentFail(element) == null) yield return "<ground> names no element " + element;
            if (!lightElement.NullOrEmpty() && DefDatabase<VfxElementDef>.GetNamedSilentFail(lightElement) == null) yield return "<ground> names no element " + lightElement;
            if (tile <= 0f || radius <= 0f) yield return "<ground> needs a positive <tile> and <radius>";
        }
    }

    /// <summary>
    /// FORM (2026-11-22, the user: "the pawn actually transformed into a sort of visually spirit, like a fire affinity pawn using
    /// mana zone would transform into smth similar to mereoleona in flame, with an all lighted form using the pawn body type
    /// to make sure the form correspond"): the pawn an effect is attached to, drawn lit. Their OWN picture, as the game has
    /// just drawn it (body type, head, hair, clothes: the frame of the game's pawn atlas), painted one colour with its dark
    /// lines showing through (Map/MotePawnBodyColor, which the game paints silhouettes with), a halo of its shape round it
    /// that breathes and licks upward, and a white-hot heart (Map/MotePawnBodyGlow). Post light: it glows at night. Twin of
    /// VfxForge/core/ground.js (formPasses), which paints the studio's dummy the same way. CHANGE BOTH.
    /// </summary>
    public class VfxFormDef
    {
        /// <summary>The lit body, "#rrggbb".</summary>
        public string fill = "#ffd27a";
        /// <summary>The halo of its shape.</summary>
        public string glow = "#ff6a1a";
        /// <summary>The heart, added over the body ("" or black: none).</summary>
        public string core = "#fff2d6";
        public float opacity = 0.9f;
        public float open = 0.6f;
        public float close = 0.5f;
        /// <summary>How much the halo breathes.</summary>
        public float flicker = 0.25f;

        [Unsaved] internal Color fillC, glowC, coreC;

        internal void Resolve()
        {
            fillC = Hex(fill); glowC = Hex(glow); coreC = Hex(core);
        }

        private static Color Hex(string s)
        {
            if (s.NullOrEmpty() || s.Length < 7 || s[0] != '#') return Color.black;
            int v = Convert.ToInt32(s.Substring(1, 6), 16);
            return new Color(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f);
        }
    }

    /// <summary>
    /// Where a ground gives way (two Mana Domains clashing, ManaCast/DomainClash.cs): past a LINE (through (x, z), the lost
    /// side the way (nx, nz) points) or inside a DISC (centre (x, z), radius r: an Anti-Magic domain cancels what it covers).
    /// The edge is soft over a cell. Runtime only: the studio never clashes, so core/ground.js has none.
    /// </summary>
    public struct GroundCut
    {
        public bool disc;
        public float x, z, nx, nz, r;

        public float Keep(float px, float pz)
        {
            if (disc)
            {
                float dx = px - x, dz = pz - z;
                return Mathf.Clamp01(Mathf.Sqrt(dx * dx + dz * dz) - r + 0.5f);
            }
            return Mathf.Clamp01(0.5f - ((px - x) * nx + (pz - z) * nz));
        }
    }

    [StaticConstructorOnStartup]
    public static class VfxGround
    {
        /// <summary>How far it has spread, 0 to 1: out over `open` (ease out cubic), back over `close` once let go (ease in quad).</summary>
        public static float Spread(VfxGroundDef g, double age, double release)
        {
            double t = g.open > 0f ? age / g.open : 1.0;
            double s = t >= 1.0 ? 1.0 : t <= 0.0 ? 0.0 : 1.0 - Math.Pow(1.0 - t, 3.0);
            if (age > release)
            {
                double u = g.close > 0f ? (age - release) / g.close : 1.0;
                s *= u >= 1.0 ? 0.0 : 1.0 - u * u;
            }
            return (float)s;
        }

        /// <summary>Its light's breath, 0.75 to 1 (1 when it does not breathe).</summary>
        public static float Breath(VfxGroundDef g, double age) =>
            g.lightPulse > 0f ? 0.875f + 0.125f * (float)Math.Sin(age * 2.0 * Math.PI / g.lightPulse) : 1f;

        /// <summary>The wander of the edge at an angle, -1 to 1: three waves of whole periods, their phases from the seed.</summary>
        public static float Wander(float a, uint seed)
        {
            float p1 = (seed & 1023) / 1023f * 6.2831853f, p2 = ((seed >> 10) & 1023) / 1023f * 6.2831853f, p3 = ((seed >> 20) & 1023) / 1023f * 6.2831853f;
            return 0.55f * Mathf.Sin(3f * a + p1) + 0.3f * Mathf.Sin(7f * a + p2) + 0.15f * Mathf.Sin(13f * a + p3);
        }

        /// <summary>How solid the ground is at (x, z): 1 inside, fading to 0 across its wandering edge.</summary>
        public static float Alpha(VfxGroundDef g, float cx, float cz, float r, uint seed, float x, float z)
        {
            float dx = x - cx, dz = z - cz, d = Mathf.Sqrt(dx * dx + dz * dz);
            float outer = r * (1f + g.rough * Wander(Mathf.Atan2(dz, dx), seed)), band = Mathf.Min(g.edge, 0.6f * r);
            float t = Mathf.Clamp01((d - (outer - band)) / Mathf.Max(1e-4f, band));
            return 1f - t * t * (3f - 2f * t);
        }

        /// <summary>
        /// The ground round (cx, cz) at radius r as a GRID of quads about two cells wide, laid on the world's grid so that each
        /// lies inside one tile, with uv 0..1 across its tile (never past it: 1.7's Map/Transparent clamps its texture, so a
        /// ground cannot ask the texture to repeat), alpha at each corner how solid the ground is there. Quads wholly
        /// outside are left out. Twin of groundTriangles in core/ground.js.
        /// </summary>
        public static void Build(VfxGroundDef g, float cx, float cz, float r, uint seed, List<Vector3> pos, List<Vector2> uv, List<Color32> col, List<int> tri, List<GroundCut> cuts = null)
        {
            pos.Clear(); uv.Clear(); col.Clear(); tri.Clear();
            float step = g.tile / Mathf.Max(1f, Mathf.Round(g.tile / 2f)), reach = r * (1f + g.rough) + step;
            int x0 = Mathf.FloorToInt((cx - reach) / step), x1 = Mathf.CeilToInt((cx + reach) / step);
            int z0 = Mathf.FloorToInt((cz - reach) / step), z1 = Mathf.CeilToInt((cz + reach) / step);
            float du = step / g.tile;
            for (int iz = z0; iz < z1; iz++)
            {
                float za = iz * step, zb = za + step, v0 = Frac(za / g.tile);
                for (int ix = x0; ix < x1; ix++)
                {
                    float xa = ix * step, xb = xa + step;
                    float a00 = Alpha(g, cx, cz, r, seed, xa, za), a01 = Alpha(g, cx, cz, r, seed, xa, zb);
                    float a11 = Alpha(g, cx, cz, r, seed, xb, zb), a10 = Alpha(g, cx, cz, r, seed, xb, za);
                    if (cuts != null)
                        for (int k = 0; k < cuts.Count; k++)
                        {
                            GroundCut c = cuts[k];
                            a00 *= c.Keep(xa, za); a01 *= c.Keep(xa, zb); a11 *= c.Keep(xb, zb); a10 *= c.Keep(xb, za);
                        }
                    if (a00 + a01 + a11 + a10 <= 0f) continue;
                    float u0 = Frac(xa / g.tile);
                    int n = pos.Count;
                    pos.Add(new Vector3(xa, 0f, za)); uv.Add(new Vector2(u0, v0)); col.Add(A(a00));
                    pos.Add(new Vector3(xa, 0f, zb)); uv.Add(new Vector2(u0, v0 + du)); col.Add(A(a01));
                    pos.Add(new Vector3(xb, 0f, zb)); uv.Add(new Vector2(u0 + du, v0 + du)); col.Add(A(a11));
                    pos.Add(new Vector3(xb, 0f, za)); uv.Add(new Vector2(u0 + du, v0)); col.Add(A(a10));
                    tri.Add(n); tri.Add(n + 1); tri.Add(n + 2);
                    tri.Add(n); tri.Add(n + 2); tri.Add(n + 3);
                }
            }
        }

        // A world coordinate's place in its tile, 0..1 (a quad's near edge is never at 1: quads lie on the tile's grid).
        private static float Frac(float v) { float f = v - Mathf.Floor(v); return f > 0.9999f ? 0f : f; }
        private static Color32 A(float a) => new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * a));

        // Meshes: one a ground drawn this frame (a mesh drawn with DrawMesh is read at the end of the frame, so two grounds
        // in one frame cannot share one), reused from frame to frame.
        private static readonly List<Mesh> meshes = new List<Mesh>();
        // What each mesh was last made for.
        private struct Built
        {
            public int id, cuts;
            public VfxGroundDef g;
            public float cx, cz, r;
            public uint seed;
            public bool any;
        }
        private static readonly List<Built> built = new List<Built>();
        private static int frame = -1, used;

        // Its cuts as one number that changes when any of them does (0 for none).
        private static int Stamp(List<GroundCut> cuts)
        {
            if (cuts == null || cuts.Count == 0) return 0;
            unchecked
            {
                int h = cuts.Count;
                for (int i = 0; i < cuts.Count; i++)
                {
                    GroundCut c = cuts[i];
                    h = h * 31 + (c.disc ? 1 : 2);
                    h = h * 31 + c.x.GetHashCode();
                    h = h * 31 + c.z.GetHashCode();
                    h = h * 31 + c.nx.GetHashCode();
                    h = h * 31 + c.nz.GetHashCode();
                    h = h * 31 + c.r.GetHashCode();
                }
                return h == 0 ? 1 : h;
            }
        }
        private static readonly List<Vector3> pos = new List<Vector3>();
        private static readonly List<Vector2> uvs = new List<Vector2>();
        private static readonly List<Color32> cols = new List<Color32>();
        private static readonly List<int> tris = new List<int>();
        private static readonly Dictionary<VfxElementDef, Material> floorMats = new Dictionary<VfxElementDef, Material>(), lightMats = new Dictionary<VfxElementDef, Material>();
        private static MaterialPropertyBlock block;

        private static Material MatFor(VfxElementDef el, bool light)
        {
            Texture tex = el?.MaterialFor(VfxComp.ModeLit)?.mainTexture;       // stamps it as used: VfxTextures keeps it
            if (tex == null) return null;
            Dictionary<VfxElementDef, Material> cache = light ? lightMats : floorMats;
            if (!cache.TryGetValue(el, out Material m) || m == null)
                cache[el] = m = new Material(light ? ShaderDatabase.MoteGlow : ShaderDatabase.Transparent) { name = "VfxGround_" + el.defName + (light ? "_light" : "") };
            if (m.mainTexture != tex) m.mainTexture = tex;                   // a texture dropped while idle and read again
            return m;
        }

        /// <summary>Draws an effect's ground, if it has one, this frame.</summary>
        internal static void Draw(VfxInstance inst)
        {
            VfxGroundDef g = inst.def.ground;
            if (g == null) return;
            float spread = Spread(g, inst.state.age, inst.state.release);
            float r = g.radius * (float)inst.state.scale * spread, alpha = inst.fade;
            if (r < 0.05f || alpha <= 0f) return;
            Material floor = MatFor(g.el, false), light = g.lightEl != null ? MatFor(g.lightEl, true) : null;
            if (floor == null && light == null) return;

            if (Time.frameCount != frame) { frame = Time.frameCount; used = 0; }
            int slot = used++;
            if (slot == meshes.Count)
            {
                meshes.Add(new Mesh { name = "VfxGround" });
                built.Add(default(Built));
            }
            Mesh mesh = meshes[slot];
            // A ground that stands (open, where it was, cut as it was) is the mesh it was the frame before: it is made
            // again only while it spreads, draws back, moves or is cut anew. Making it is hundreds of corners worked out
            // and a mesh filled, every frame a domain was open.
            var now = new Built { id = inst.id, g = g, cx = inst.pos.x, cz = inst.pos.z, r = r, seed = inst.state.seed, cuts = Stamp(inst.cuts) };
            Built was = built[slot];
            if (was.id == now.id && was.g == now.g && was.cx == now.cx && was.cz == now.cz && was.r == now.r && was.seed == now.seed && was.cuts == now.cuts)
                now.any = was.any;
            else
            {
                Build(g, now.cx, now.cz, r, now.seed, pos, uvs, cols, tris, inst.cuts);
                now.any = tris.Count > 0;
                mesh.Clear();
                if (now.any)
                {
                    mesh.SetVertices(pos);
                    mesh.SetUVs(0, uvs);
                    mesh.SetColors(cols);
                    mesh.SetTriangles(tris, 0);
                    mesh.RecalculateBounds();
                }
                built[slot] = now;
            }
            if (!now.any) return;

            if (block == null) block = new MaterialPropertyBlock();
            if (floor != null)
            {
                // Just over the terrain and floors, under filth and all that stands. Each ground its own height.
                var at = Matrix4x4.Translate(new Vector3(0f, AltitudeLayer.Terrain.AltitudeFor() + 0.012f + (inst.id & 15) * 0.0004f, 0f));
                block.SetColor(ShaderPropertyIDs.Color, new Color(1f, 1f, 1f, g.opacity * alpha));
                Graphics.DrawMesh(mesh, at, floor, 0, null, 0, block);
            }
            if (light != null)
            {
                float k = g.lightOpacity * alpha * Breath(g, inst.state.age);
                var at = Matrix4x4.Translate(new Vector3(0f, AltitudeLayer.FloorEmplacement.AltitudeFor() + (inst.id & 15) * 0.0004f, 0f));
                block.SetColor(ShaderPropertyIDs.Color, new Color(k, k, k, 1f));
                Graphics.DrawMesh(mesh, at, light, 0, null, 0, block);
            }
        }
    }

    [StaticConstructorOnStartup]
    public static class VfxForm
    {
        /// <summary>
        /// The passes of a form, in drawing order: (which picture: 0 the halo, 1 the body, 2 the heart, scale about the
        /// figure's middle, how far up it is lifted in cells, alpha). Twin of formPasses in core/ground.js.
        /// </summary>
        private static readonly float[] Halo = { 0.3f, 0.2f, 0.13f, 0.08f };

        public static int Passes(VfxFormDef f, double age, double release, float[] scale, float[] lift, float[] alpha, int[] kind)
        {
            double t = f.open > 0f ? age / f.open : 1.0;
            float on = (float)(t >= 1.0 ? 1.0 : t <= 0.0 ? 0.0 : 1.0 - Math.Pow(1.0 - t, 2.0));
            if (age > release)
            {
                double u = f.close > 0f ? (age - release) / f.close : 1.0;
                on *= (float)(u >= 1.0 ? 0.0 : 1.0 - u);
            }
            if (on <= 0f) return 0;
            float b1 = (float)(Math.Sin(age * 9.1) * 0.6 + Math.Sin(age * 15.7 + 1.3) * 0.4), b2 = (float)(Math.Sin(age * 7.3 + 2.1) * 0.6 + Math.Sin(age * 12.9) * 0.4);
            int n = 0;
            void Add(int k, float s, float up, float a) { kind[n] = k; scale[n] = s; lift[n] = up; alpha[n] = a * on; n++; }
            // The halo: four copies of their shape, each larger, higher and fainter than the last (a glow out of a hard
            // silhouette, licking upward), breathing.
            for (int h = 3; h >= 0; h--)
            {
                float b = h % 2 == 1 ? b1 : b2;
                Add(0, 1.05f + 0.08f * h + 0.025f * f.flicker * b, 0.02f + 0.045f * h + 0.03f * f.flicker * b, Halo[h] * (1f + 0.6f * f.flicker * b));
            }
            Add(1, 1f, 0f, f.opacity);
            if (f.coreC.r + f.coreC.g + f.coreC.b > 0.01f) Add(2, 0.86f, -0.02f, 0.4f * (1f + 0.5f * f.flicker * b1));
            return n;
        }

        private static readonly float[] sc = new float[6], up = new float[6], al = new float[6];
        private static readonly int[] kd = new int[6];
        private static Shader bodyShader, glowShader;
        private static bool triedShaders;
        private static MaterialPropertyBlock block;

        /// <summary>Draws the form of the pawn an effect is attached to, this frame.</summary>
        internal static void Draw(VfxInstance inst)
        {
            VfxFormDef f = inst.def.form;
            if (f == null || !(inst.attachedTo is Pawn pawn) || !pawn.Spawned || pawn.Map != Find.CurrentMap) return;
            if (!pawn.RaceProps.Humanlike || pawn.GetPosture() != PawnPosture.Standing || pawn.IsPsychologicallyInvisible()) return;
            int n = Passes(f, inst.state.age, inst.state.release, sc, up, al, kd);
            if (n == 0) return;
            if (!triedShaders)
            {
                triedShaders = true;
                bodyShader = ShaderDatabase.LoadShader("Map/MotePawnBodyColor") ?? ShaderDatabase.Silhouette;
                glowShader = ShaderDatabase.LoadShader("Map/MotePawnBodyGlow") ?? ShaderDatabase.MoteGlow;
            }
            if (bodyShader == null || glowShader == null) return;
            // Their picture as the game has drawn it: the frame of its pawn atlas for this facing, drawn again if stale
            // (as PawnRenderer.GetBlitMeshUpdatedFrame does; zoomed in, the game draws the pawn without it).
            if (!GlobalTextureAtlasManager.TryGetPawnFrameSet(pawn, out PawnTextureAtlasFrameSet fs, out _)) return;
            Rot4 facing = pawn.Rotation;
            int index = fs.GetIndex(facing, PawnDrawMode.BodyAndHead);
            if (fs.isDirty[index])
            {
                Find.PawnCacheCamera.rect = fs.uvRects[index];
                Find.PawnCacheRenderer.RenderPawn(pawn, fs.atlas, Vector3.zero, 1f, 0f, facing);
                Find.PawnCacheCamera.rect = new Rect(0f, 0f, 1f, 1f);
                fs.isDirty[index] = false;
            }
            Mesh mesh = fs.meshes[index];
            Material body = MaterialPool.MatFrom(new MaterialRequest(fs.atlas, bodyShader));
            Material glow = MaterialPool.MatFrom(new MaterialRequest(fs.atlas, glowShader));
            if (block == null) block = new MaterialPropertyBlock();
            // Over every layer of the pawn (its head, hair and headgear are drawn a little above its body), under what flies.
            Vector3 at = pawn.DrawPos;
            at.y += 0.12f;
            for (int i = 0; i < n; i++)
            {
                Color c = kd[i] == 0 ? f.glowC : kd[i] == 1 ? f.fillC : f.coreC;
                c.a = Mathf.Clamp01(al[i] * inst.fade);
                if (c.a <= 0f) continue;
                block.SetColor(ShaderPropertyIDs.Color, c);
                Matrix4x4 m = Matrix4x4.TRS(at + new Vector3(0f, i * 0.0004f, up[i]), Quaternion.identity, new Vector3(sc[i], 1f, sc[i]));
                Graphics.DrawMesh(mesh, m, kd[i] == 1 ? body : glow, 0, null, 0, block);
            }
        }
    }
}
