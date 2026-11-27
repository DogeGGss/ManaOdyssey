using System.Collections.Generic;
using ManaOdyssey.Vfx;
using ManaOdyssey.Vfx.Core;
using RimWorld;
using UnityEngine;
using Verse;

namespace ManaOdyssey.Hud
{
    /// <summary>
    /// Plays a VfxDef INSIDE the UI: the same evaluator and the same element
    /// materials as on the map, its quads drawn with Graphics.DrawTexture in
    /// the GUI's own space (so window position, UI scale and rotation all
    /// follow GUI.matrix). Only on Repaint.
    ///
    /// A palette can recolour layers by the ROLE their name starts with
    /// ("deep:", "body:", "light:", "aura:"): the layer keeps its brightness
    /// relative to the reference palette its Def was written in, and takes the
    /// palette's hue. That is how one MO_ManaCore shows every core stage.
    /// </summary>
    public static class VfxGui
    {
        private static readonly VfxDrawList draws = new VfxDrawList();
        // RimWorld 1.7 (Waylith): GUI draws with a material keep neither the material's
        // colour nor its blend; draw through GUI.color instead (see Draw).
        private static readonly bool PlainGui = VersionControl.CurrentMajor > 1 || VersionControl.CurrentMinor >= 7;
        // GUI copies of element materials, so setting a colour per quad never touches the map's.
        private static readonly Dictionary<Material, Material> copies = new Dictionary<Material, Material>();
        private static readonly Dictionary<VfxDef, int[]> roles = new Dictionary<VfxDef, int[]>();

        /// <param name="centre">Where the effect's origin sits, in GUI pixels.</param>
        /// <param name="ppc">GUI pixels per cell.</param>
        /// <param name="palette">Role colours (CoreColors order) or null; reference is what the Def was written in.</param>
        public static void Draw(VfxDef def, Vector2 centre, float ppc, double age, int level, uint seed,
            Color[] palette = null, Color[] reference = null, float alpha = 1f)
        {
            if (Event.current.type != EventType.Repaint || def?.Comp == null) return;
            // A screen that reads what it lacks a little a frame (UiLoad) does not decode an effect's atlases in one
            // go either: they are warmed (decoded a few a frame by VfxTextures) and the effect shows once they are in.
            if (UiLoad.Deferring && !VfxTextures.IsWarm(def))
            {
                VfxTextures.Warm(def);
                return;
            }
            var state = new VfxInstanceState
            {
                age = age, release = double.PositiveInfinity, seed = seed,
                rot = 0, scale = 1, level = level,
            };
            VfxEvaluator.Evaluate(def.Comp, ref state, draws);
            if (draws.n == 0) return;
            VfxEvaluator.Sort(draws);

            int[] layerRole = RolesOf(def);
            VfxElementDef[] elements = def.Elements;
            Matrix4x4 keep = GUI.matrix;
            for (int i = 0; i < draws.n; i++)
            {
                VfxDraw d = draws.d[i];
                if (VfxComp.IsScreenMode(d.mode)) continue;
                VfxElementDef el = elements[d.slot];
                if (el == null) continue;
                Material src = d.glow != 0 ? el.GlowMaterial() : el.MaterialFor(d.mode);
                if (src == null || src.mainTexture == null) continue;

                Color c = new Color((float)d.r, (float)d.g, (float)d.b, (float)d.a * alpha);
                int li = d.order / VfxComp.MaxParticlesPerLayer;
                int role = li >= 0 && li < layerRole.Length ? layerRole[li] : -1;
                if (role >= 0 && palette != null && reference != null) c = Recolour(c, palette[role], reference[role]);
                if (c.a <= 0.002f) continue;

                int cols = d.glow != 0 ? el.glowGrid.x : el.grid.x;
                int rows = d.glow != 0 ? el.glowGrid.z : el.grid.z;
                int col = d.frame % cols, row = d.frame / cols;
                var uv = new Rect((float)col / cols, 1f - (float)(row + 1) / rows, 1f / cols, 1f / rows);

                float w = (float)d.w * ppc, h = (float)d.h * ppc;
                var at = new Vector2(centre.x + (float)d.x * ppc, centre.y - (float)d.y * ppc);
                if (d.rot != 0) GUIUtility.RotateAroundPivot((float)d.rot, at);
                var quad = new Rect(at.x - w / 2f, at.y - h / 2f, w, h);
                if (PlainGui)
                {
                    // RimWorld 1.7: material draws in the GUI lose their _Color tint and
                    // their additive blend, so the core came out grey. Its plain image
                    // path tints by GUI.color: the layers are drawn that way, alpha-
                    // blended, which on the dark ground of a glow is nearly the same light.
                    Color keepColor = GUI.color;
                    GUI.color = c;
                    GUI.DrawTextureWithTexCoords(quad, src.mainTexture, uv);
                    GUI.color = keepColor;
                }
                else
                {
                    Material mat = Copy(src);
                    mat.color = c;
                    Graphics.DrawTexture(quad, src.mainTexture, uv, 0, 0, 0, 0, mat);
                }
                if (d.rot != 0) GUI.matrix = keep;
            }
            GUI.matrix = keep;
        }

        /// <summary>The palette's hue at the layer's own brightness relative to the reference.</summary>
        private static Color Recolour(Color c, Color target, Color reference)
        {
            float refLum = Mathf.Max(0.02f, Lum(reference));
            float k = Lum(c) / refLum;
            return new Color(target.r * k, target.g * k, target.b * k, c.a);
        }

        private static float Lum(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

        private static Material Copy(Material src)
        {
            if (copies.TryGetValue(src, out Material m) && m != null && m.mainTexture == src.mainTexture) return m;
            m = new Material(src) { name = src.name + "_gui" };
            copies[src] = m;
            return m;
        }

        private static int[] RolesOf(VfxDef def)
        {
            if (roles.TryGetValue(def, out int[] r)) return r;
            VfxLayer[] layers = def.Comp.layers;
            r = new int[layers.Length];
            for (int i = 0; i < layers.Length; i++)
            {
                string n = layers[i].name ?? "";
                r[i] = n.StartsWith("deep:") ? 0 : n.StartsWith("body:") ? 1 : n.StartsWith("light:") ? 2 : n.StartsWith("aura:") ? 3 : -1;
            }
            roles[def] = r;
            return r;
        }
    }
}
