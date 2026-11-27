using System.Collections.Generic;
using ManaOdyssey.Core;
using ManaOdyssey.Vfx;
using ManaOdyssey.Vfx.Core;
using UnityEngine;
using Verse;

namespace ManaOdyssey.Hud
{
    /// <summary>
    /// A Magic Tree's colours. Raw mana's were made by hand; AN AFFINITY'S ARE WORKED OUT, never written (the user,
    /// 2026-10-18: "we should find a way to automate the colors a bit cuz there gonna be a lot lot of affinities"):
    /// from the three of its own Saint cast circle, the pool of light, the pulse and the release flash every affinity
    /// was scaffolded with (a divergent's are its parent's recoloured), exactly as the page that designs the trees
    /// works them out (AManaOdyssey-Dev/VfxForge/studio/magic_tree.html, theme(): change both). The sky runs from the
    /// night of that colour down to its embers, the branches from its colour through its pulse to the family's gold, a
    /// learned node lies on its colour and glows with it.
    /// </summary>
    internal sealed class TreeLook
    {
        public readonly bool raw;
        /// <summary>Its own colour (the pool), a lighter one (the pulse), nearly white (the flash), and its night.</summary>
        public readonly Color pool, pulse, flash, night;
        /// <summary>The sky, top to bottom (0, .55, 1).</summary>
        public readonly Color[] sky = new Color[3];
        /// <summary>{x, y, radius, r, g, b, alpha, speed}: slow clouds behind the tree.</summary>
        public readonly float[][] clouds;
        /// <summary>A branch not lit, and the light along a lit one, from the root to the crown.</summary>
        public readonly Color linkOff, linkRoot, linkMid, linkTop;
        /// <summary>The beads of mana running up a lit branch.</summary>
        public readonly Color flow;
        /// <summary>The light round a learned node (at its middle), and round one that can be learned (the family's gold).</summary>
        public readonly Color haloLit, haloOpen;
        /// <summary>The first colour of each disc's gradient (the discs are grey, coloured with it).</summary>
        public readonly Color disc, discLit, discOff, discKey, discKeyLit;
        /// <summary>A keystone's own-colour ring and gems.</summary>
        public readonly Color keyGem;
        /// <summary>The colours a passive's sign is drawn in: raw mana's three blues as this tree's, and the gold.</summary>
        public readonly Color[] glyph = new Color[4];
        /// <summary>An affinity's own motes going up its sky, as embers from a fire (raw mana's are gems).</summary>
        public readonly bool embers;

        private Texture2D skyTex, shadeTex;

        public static readonly Color Gold = C(246, 226, 172);

        private static Color C(int r, int g, int b, float a = 1f) => new Color(r / 255f, g / 255f, b / 255f, a);

        private static Color Mix(Color a, Color b, float t) => new Color(a.r + (b.r - a.r) * t, a.g + (b.g - a.g) * t, a.b + (b.b - a.b) * t, 1f);

        private static Color A(Color c, float a) => new Color(c.r, c.g, c.b, a);

        /// <summary>The hue of a colour, degrees (the page's hueOf).</summary>
        private static float HueOf(Color c)
        {
            float M = Mathf.Max(c.r, Mathf.Max(c.g, c.b)), m = Mathf.Min(c.r, Mathf.Min(c.g, c.b)), d = M - m;
            if (d <= 0f) return 0f;
            float h = M == c.r ? ((c.g - c.b) / d) % 6f : M == c.g ? (c.b - c.r) / d + 2f : (c.r - c.g) / d + 4f;
            return (h * 60f + 360f) % 360f;
        }

        /// <summary>The colour of that hue at a saturation and a lightness (the page's hsl, CSS's).</summary>
        private static Color Hsl(float h, float s, float l)
        {
            float a = s * Mathf.Min(l, 1f - l);
            float F(float n)
            {
                float k = (n + h / 30f) % 12f;
                return l - a * Mathf.Max(-1f, Mathf.Min(k - 3f, Mathf.Min(9f - k, 1f)));
            }
            // the page rounds each channel to a whole byte
            return C(Mathf.RoundToInt(255f * F(0f)), Mathf.RoundToInt(255f * F(8f)), Mathf.RoundToInt(255f * F(4f)));
        }

        private static readonly Dictionary<string, TreeLook> looks = new Dictionary<string, TreeLook>();

        /// <summary>The look of a tree: raw mana's, or that affinity's own.</summary>
        public static TreeLook For(string affinity)
        {
            if (affinity == null) affinity = AffinityBook.ManaKey;
            if (!looks.TryGetValue(affinity, out TreeLook look)) looks[affinity] = look = new TreeLook(affinity);
            return look;
        }

        private TreeLook(string affinity)
        {
            raw = affinity == AffinityBook.ManaKey;
            if (raw)
            {
                // Raw mana's, by hand (magic_tree.html's CSS and the game's own textures).
                pool = C(74, 186, 255); pulse = C(127, 214, 255); flash = C(201, 242, 255); night = C(6, 9, 26);
                sky[0] = C(7, 11, 36); sky[1] = C(14, 28, 72); sky[2] = C(18, 58, 92);
                clouds = new[]
                {
                    new[] { 0.2f, 0.75f, 620f, 42f, 108f, 255f, 0.20f, 0.00011f },
                    new[] { 0.72f, 0.3f, 720f, 74f, 186f, 255f, 0.13f, 0.00008f },
                    new[] { 0.5f, 1.05f, 760f, 30f, 160f, 200f, 0.20f, 0.00006f },
                    new[] { 0.9f, 0.85f, 480f, 217f, 184f, 120f, 0.06f, 0.00013f },
                    new[] { 0.36f, 0.12f, 520f, 120f, 90f, 255f, 0.10f, 0.00009f },
                };
                linkOff = C(150, 170, 215, 0.26f);
                linkRoot = C(74, 186, 255); linkMid = C(159, 220, 255); linkTop = Gold;
                flow = Color.white;
                haloLit = C(74, 186, 255, 0.55f);
                disc = C(38, 58, 124); discLit = C(59, 99, 201); discOff = C(29, 36, 64);
                discKey = disc; discKeyLit = discLit;
                keyGem = C(217, 184, 120);
                glyph[0] = C(74, 186, 255); glyph[1] = C(127, 214, 255); glyph[2] = C(201, 242, 255);
            }
            else
            {
                // Its cast circle's three: the pool, the pulse, the release flash (a gold, lighter and lighter, if it has none).
                Color P = C(217, 184, 120), U = default, F = default, ambient = default;
                bool hasP = false, hasU = false, hasF = false, hasA = false;
                VfxComp comp = DefDatabase<VfxDef>.GetNamedSilentFail("MO_" + affinity + "_Cast_Saint")?.Comp;
                if (comp?.layers != null)
                    foreach (VfxLayer l in comp.layers)
                    {
                        if (l?.color == null || l.color.n < 1 || l.color.dim < 3) continue;
                        var c = new Color((float)l.color.v[0], (float)l.color.v[1], (float)l.color.v[2], 1f);
                        if (l.name == "pool") { P = c; hasP = true; }
                        else if (l.name == "ambient" && !hasA) { ambient = c; hasA = true; }
                        else if (l.name == "pulse" && !hasU) { U = c; hasU = true; }
                        else if (l.name == "release flash" && !hasF) { F = c; hasF = true; }
                    }
                // A dark circle (Death's lays a stain where the others lay a pool of light): its light is its ambient's.
                if (!hasP && hasA) P = ambient;
                if (!hasU) U = Mix(P, Color.white, 0.45f);
                if (!hasF) F = Mix(P, Color.white, 0.8f);
                float h = HueOf(P);
                // An affinity whose own colour is BLACK (Death, the user's) has a night with no colour in it.
                Color own = Affinities.Get(affinity)?.color ?? P;
                float sat = 0.299f * own.r + 0.587f * own.g + 0.114f * own.b < 0.25f ? 0.12f : 1f;
                pool = P; pulse = U; flash = F; night = Hsl(h, 0.55f * sat, 0.045f);
                sky[0] = Hsl(h, 0.5f * sat, 0.035f); sky[1] = Hsl(h, 0.62f * sat, 0.1f); sky[2] = Hsl(h, 0.72f * sat, 0.2f);
                Color dark = Mix(P, Color.black, 0.25f), other = Hsl((h + 330f) % 360f, 0.5f * sat, 0.35f);
                clouds = new[]
                {
                    Cloud(0.2f, 0.78f, 640f, P, 0.17f, 0.00011f), Cloud(0.72f, 0.3f, 720f, U, 0.1f, 0.00008f),
                    Cloud(0.5f, 1.06f, 780f, dark, 0.22f, 0.00006f), Cloud(0.9f, 0.85f, 480f, Gold, 0.06f, 0.00013f),
                    Cloud(0.34f, 0.12f, 520f, other, 0.1f, 0.00009f),
                };
                linkOff = A(Mix(U, C(150, 150, 150), 0.45f), 0.24f);
                linkRoot = P; linkMid = U; linkTop = Gold;
                flow = F;
                haloLit = A(U, 0.6f);
                disc = Hsl(h, 0.55f * sat, 0.24f); discLit = Mix(P, Color.black, 0.22f); discOff = Hsl(h, 0.15f * sat, 0.15f);
                discKey = Mix(P, Color.black, 0.5f); discKeyLit = U;
                keyGem = P;
                glyph[0] = P; glyph[1] = U; glyph[2] = F;
                embers = true;
            }
            haloOpen = A(Gold, 0.5f);
            glyph[3] = Gold;
        }

        private static float[] Cloud(float x, float y, float r, Color c, float a, float speed) =>
            new[] { x, y, r, c.r * 255f, c.g * 255f, c.b * 255f, a, speed };

        /// <summary>The light of a lit branch at a height of the tree: its colour at the root, gold at the crown (the page's gLink).</summary>
        public Color LitAt(float y)
        {
            float t = Mathf.Clamp01((300f - y) / 1700f);
            return t < 0.5f ? Color.Lerp(linkRoot, linkMid, t * 2f) : Color.Lerp(linkMid, linkTop, t * 2f - 1f);
        }

        /// <summary>The sky as a strip (made once, small): raw mana's is the baked one.</summary>
        public Texture2D Sky(TreeTex tex)
        {
            if (raw) return tex.Sky;
            if (skyTex != null) return skyTex;
            const int n = 128;
            skyTex = new Texture2D(1, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "MO_TreeSky" };
            var px = new Color32[n];
            for (int i = 0; i < n; i++)
            {
                float t = 1f - (i + 0.5f) / n;             // a texture's rows run upward
                Color c = t < 0.55f ? Color.Lerp(sky[0], sky[1], t / 0.55f) : Color.Lerp(sky[1], sky[2], (t - 0.55f) / 0.45f);
                px[i] = c;
            }
            skyTex.SetPixels32(px);
            skyTex.Apply(false, true);
            return skyTex;
        }

        /// <summary>The dark the navigator stands on, white for colouring with the night (the page's #shadeL): raw mana's is baked.</summary>
        public Texture2D ShadeL(TreeTex tex)
        {
            if (raw) return tex.ShadeL;
            if (shadeTex != null) return shadeTex;
            const int n = 128;
            shadeTex = new Texture2D(n, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "MO_TreeShade" };
            var px = new Color32[n];
            for (int i = 0; i < n; i++)
            {
                // 700 wide: .98 at 0, .97 at 540, .5 at 620, nothing at 700
                float x = (i + 0.5f) / n * 700f;
                float a = x < 540f ? Mathf.Lerp(0.98f, 0.97f, x / 540f) : x < 620f ? Mathf.Lerp(0.97f, 0.5f, (x - 540f) / 80f) : Mathf.Lerp(0.5f, 0f, (x - 620f) / 80f);
                px[i] = new Color(1f, 1f, 1f, a);
            }
            shadeTex.SetPixels32(px);
            shadeTex.Apply(false, true);
            return shadeTex;
        }
    }
}
