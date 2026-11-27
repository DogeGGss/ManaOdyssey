using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using ManaOdyssey.Core;
using ManaOdyssey.Variants;
using ManaOdyssey.Vfx;
using UnityEngine;
using Verse;

namespace ManaOdyssey.Hud
{
    /// <summary>
    /// The Grimoire's own textures, from UI/Grimoire/: BAKED by AManaOdyssey-Dev/VfxForge/tools/bake_grimoire.mjs out
    /// of studio/grimoire_art.js, the very pieces the preview page draws, so the two agree. Looked up while the
    /// game loads (<see cref="Core.GrimoireAtStartup"/>), each file read only when first drawn (<see cref="Lod"/>; about
    /// 1.5 MB for all), kept in an object for the reason <see cref="TreeTex"/> is.
    /// </summary>
    internal sealed class GrimoireTex
    {
        private static GrimoireTex instance;

        public static GrimoireTex Get() => instance ?? (instance = new GrimoireTex());

        // How much larger than what they are drawn round each piece was baked (grimoire_bake.html says the same).
        public const float RingBox = 1.2f, DiscBox = 1.3f * 0.84f, HaloBox = 1.44f, BadgeBox = 1.6f * 0.3f, StarBox = 1.5f;

        /// <summary>The rings by stars: 0 raw mana's, 3 to 6.</summary>
        public readonly Lod[] Ring = new Lod[7];
        public readonly Lod Disc, Halo, Badge, Star, StarOpal, Crest, Book, Wheel, Slot, SlotOn, Plate;
        public readonly Lod Sky, Bloom, Lane, Rule, Ghost, GhostHover;
        public readonly bool Ready;
        private Texture2D dash;

        private bool missing;

        private Lod L(string name)
        {
            var l = new Lod("Grimoire", name);
            if (!l.Valid) missing = true;
            return l;
        }

        /// <summary>A lane's dashes: drawn as one quad, the pattern repeated along it (read when first drawn).</summary>
        public Texture2D Dash
        {
            get
            {
                if (dash == null)
                {
                    dash = UiTex.Load("Grimoire", "Dash");
                    if (dash != null) dash.wrapMode = TextureWrapMode.Repeat;
                }
                return dash;
            }
        }

        private GrimoireTex()
        {
            Ring[0] = L("Ring0");
            for (int n = 3; n <= 6; n++) Ring[n] = L("Ring" + n);
            Disc = L("Disc"); Halo = L("Halo"); Badge = L("Badge"); Star = L("Star"); StarOpal = L("StarOpal");
            Crest = L("Crest"); Book = L("Book"); Wheel = L("Wheel"); Slot = L("Slot"); SlotOn = L("SlotOn"); Plate = L("Plate");
            Sky = L("Sky"); Bloom = L("Bloom"); Lane = L("Lane"); Rule = L("Rule"); Ghost = L("Ghost"); GhostHover = L("GhostHover");
            if (!File.Exists(UiTex.PathOf("Grimoire", "Dash"))) missing = true;
            Ready = !missing;
        }

        public Lod RingOf(int stars) => Ring[stars >= 3 && stars <= 6 ? stars : 0] ?? Ring[3];
    }

    /// <summary>
    /// An affinity's medallion picture: its own small cast circle and that circle's glow (&lt;A&gt;_CircleMinor, the
    /// emblem at the root of its tree; raw mana's Novice circle), a divergent affinity's being its parent's recoloured
    /// exactly as the game recolours its spells (<see cref="VariantLook"/>).
    ///
    /// COST, kept low on purpose: nothing is made while drawing. A size not made yet is ASKED for (<see cref="At"/>
    /// gives the nearest one made, or nothing) and made by <see cref="Work"/>, a few milliseconds a frame, in the order
    /// the window asked: the picture's file decoded (and recoloured), the size cut from it, and the decoded pixels let
    /// go as soon as no other size of it is waiting (a size asked later decodes it again, about 4 ms, in the same
    /// budget). Only the sizes it is drawn at exist (a texture drawn much smaller than it was made shreds without
    /// mipmaps, which RimWorld 1.7 does not make), and everything is let go when the last window that shows them
    /// closes (<see cref="Acquire"/>, <see cref="Release"/>).
    /// </summary>
    internal sealed class GrimoireArt
    {
        // The sizes a picture is kept at, largest first.
        private static readonly int[] Sizes = { 192, 128, 96, 64, 48, 32 };

        private static readonly Dictionary<string, GrimoireArt> arts = new Dictionary<string, GrimoireArt>();
        // sizes asked for and not made yet, in the order they were asked
        private static readonly Queue<(GrimoireArt art, int level)> asks = new Queue<(GrimoireArt, int)>();
        private static int users;

        public bool Ready { get; private set; }
        /// <summary>How much larger than the picture its glow is drawn.</summary>
        public float GlowK { get; private set; } = 1f;
        public Texture2D Glow { get; private set; }

        private readonly string key;
        private VariantLook.Pixels pixels;
        private readonly Texture2D[] levels = new Texture2D[Sizes.Length];
        private bool failed, made;
        private int asked;                              // the sizes waiting, as bits
        private int waiting;                            // how many

        // For the dev report: what making them cost.
        public static double DecodeMs { get; private set; }
        public static int Decoded { get; private set; }

        private GrimoireArt(string key)
        {
            this.key = key;
        }

        public static void Acquire() => users++;

        /// <summary>When the last user lets go, every picture is destroyed.</summary>
        public static void Release()
        {
            if (--users > 0) return;
            users = 0;
            foreach (GrimoireArt a in arts.Values) a.Destroy();
            arts.Clear();
            asks.Clear();
        }

        /// <summary>Its picture (nothing is made until a size of it is asked for). Never null.</summary>
        public static GrimoireArt For(string key)
        {
            if (!arts.TryGetValue(key, out GrimoireArt a)) arts[key] = a = new GrimoireArt(key);
            return a;
        }

        public static int Waiting => asks.Count;

        /// <summary>Makes the sizes asked for until `budgetMs` is spent (one at least). Once a frame.</summary>
        public static void Work(double budgetMs)
        {
            if (asks.Count == 0) return;
            long start = Stopwatch.GetTimestamp();
            do
            {
                (GrimoireArt a, int level) = asks.Dequeue();
                a.asked &= ~(1 << level);
                a.waiting--;
                long t0 = Stopwatch.GetTimestamp();
                try
                {
                    if (a.pixels == null && !a.failed) a.Make();
                    if (a.pixels != null && a.levels[level] == null) a.levels[level] = ToTexture(Resample(a.pixels, Sizes[level]), a.key);
                }
                catch (Exception ex)
                {
                    a.failed = true;
                    Log.ErrorOnce($"{ManaOdysseyMod.LogPrefix} the Grimoire could not make {a.key}'s picture: {ex.Message}", ("MO_GrimoireArt" + a.key).GetHashCode());
                }
                // nothing else of it waits: its decoded pixels go (a size asked later decodes it again)
                if (a.waiting == 0) a.pixels = null;
                DecodeMs += (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            }
            while (asks.Count > 0 && (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency < budgetMs);
        }

        /// <summary>
        /// The picture at the smallest kept size that is at least `screenPixels` wide. Not made yet: asked for, and
        /// the nearest size made is given meanwhile (null when none is).
        /// </summary>
        public Texture2D At(float screenPixels)
        {
            if (failed) return null;
            int pick = 0;
            for (int i = 1; i < Sizes.Length; i++)
            {
                if (Sizes[i] >= screenPixels) pick = i;
                else break;
            }
            if (levels[pick] != null) return levels[pick];
            if ((asked & (1 << pick)) == 0)
            {
                asked |= 1 << pick;
                waiting++;
                asks.Enqueue((this, pick));
            }
            for (int i = pick - 1; i >= 0; i--) if (levels[i] != null) return levels[i];
            for (int i = pick + 1; i < levels.Length; i++) if (levels[i] != null) return levels[i];
            return null;
        }

        // Decodes (and recolours) the picture, and makes its glow the first time.
        private void Make()
        {
            try
            {
                AffinityBook.Entry e = AffinityBook.Get(key);
                string src = e?.parent ?? key;
                VfxElementDef el = DefDatabase<VfxElementDef>.GetNamedSilentFail(src == AffinityBook.ManaKey ? "Mana_CircleNovice" : src + "_CircleMinor");
                if (el == null || ManaOdysseyMod.Pack == null) { failed = true; return; }
                AffinityVariantDef v = e?.parent != null ? AffinityVariantDef.Named(key) : null;
                // A divergent affinity's own copy of the element says its role in the variant's colours.
                VfxElementDef own = v != null ? DefDatabase<VfxElementDef>.GetNamedSilentFail(key + "_CircleMinor") : null;
                string role = own?.role ?? "circle", source = own?.source ?? el.defName;

                pixels = AffinityVariantDef.ReadPixels(Path.Combine(ManaOdysseyMod.Pack.RootDir, el.file));
                if (pixels == null) { failed = true; return; }
                if (v != null) v.Look.Recolour(pixels.data, pixels.w, pixels.h, el.grid.x, el.grid.z, role, false, source, null);
                Decoded++;
                if (made) return;                       // decoded again for a new size: the glow is there
                made = true;
                if (!el.glowFile.NullOrEmpty())
                {
                    VariantLook.Pixels g = AffinityVariantDef.ReadPixels(Path.Combine(ManaOdysseyMod.Pack.RootDir, el.glowFile));
                    if (g != null)
                    {
                        if (v != null) v.Look.Recolour(g.data, g.w, g.h, el.glowGrid.x, el.glowGrid.z, role, true, source, null);
                        Glow = ToTexture(g, key + "_glow");
                        float size = el.size.x > 0f ? el.size.x : 1f;
                        GlowK = el.glowSize.x > 0f ? el.glowSize.x / size : 1f;
                    }
                }
                Ready = true;
            }
            catch (Exception ex)
            {
                failed = true;
                pixels = null;
                Log.ErrorOnce($"{ManaOdysseyMod.LogPrefix} the Grimoire could not make {key}'s picture: {ex.Message}", ("MO_GrimoireArt" + key).GetHashCode());
            }
        }

        private void Destroy()
        {
            for (int i = 0; i < levels.Length; i++)
            {
                if (levels[i] != null) UnityEngine.Object.Destroy(levels[i]);
                levels[i] = null;
            }
            if (Glow != null) UnityEngine.Object.Destroy(Glow);
            Glow = null;
            pixels = null;
            Ready = made = false;
            asked = waiting = 0;
        }

        /// <summary>For the dev report: how many textures are held and their bytes, decoded pixels waiting included.</summary>
        public static void Held(out int textures, out long bytes)
        {
            textures = 0;
            bytes = 0;
            foreach (GrimoireArt a in arts.Values)
            {
                foreach (Texture2D t in a.levels)
                    if (t != null) { textures++; bytes += (long)t.width * t.height * 4; }
                if (a.Glow != null) { textures++; bytes += (long)a.Glow.width * a.Glow.height * 4; }
                if (a.pixels != null) bytes += a.pixels.data.Length;
            }
        }

        /// <summary>
        /// The picture at `size` x `size`, averaged over the texels each new one covers, weighted by how opaque they are
        /// (so that the dark of a clear texel does not seep into an edge).
        /// </summary>
        private static VariantLook.Pixels Resample(VariantLook.Pixels p, int size)
        {
            if (p.w == size && p.h == size) return p;
            var o = new byte[size * size * 4];
            float sx = p.w / (float)size, sy = p.h / (float)size;
            for (int y = 0; y < size; y++)
            {
                float y0 = y * sy, y1 = y0 + sy;
                for (int x = 0; x < size; x++)
                {
                    float x0 = x * sx, x1 = x0 + sx;
                    double r = 0, g = 0, b = 0, a = 0, wsum = 0;
                    for (int yy = (int)y0; yy < Mathf.Min(p.h, Mathf.CeilToInt(y1)); yy++)
                    {
                        float wy = Mathf.Min(y1, yy + 1) - Mathf.Max(y0, yy);
                        for (int xx = (int)x0; xx < Mathf.Min(p.w, Mathf.CeilToInt(x1)); xx++)
                        {
                            float w = wy * (Mathf.Min(x1, xx + 1) - Mathf.Max(x0, xx));
                            int i = (yy * p.w + xx) * 4;
                            float al = p.data[i + 3] / 255f;
                            r += p.data[i] * al * w; g += p.data[i + 1] * al * w; b += p.data[i + 2] * al * w;
                            a += al * w; wsum += w;
                        }
                    }
                    int k = (y * size + x) * 4;
                    if (a > 1e-5)
                    {
                        o[k] = (byte)Mathf.Clamp((float)(r / a), 0f, 255f);
                        o[k + 1] = (byte)Mathf.Clamp((float)(g / a), 0f, 255f);
                        o[k + 2] = (byte)Mathf.Clamp((float)(b / a), 0f, 255f);
                    }
                    o[k + 3] = (byte)Mathf.Clamp((float)(a / Math.Max(wsum, 1e-5) * 255.0), 0f, 255f);
                }
            }
            return new VariantLook.Pixels { data = o, w = size, h = size };
        }

        private static Texture2D ToTexture(VariantLook.Pixels p, string name)
        {
            var t = new Texture2D(p.w, p.h, TextureFormat.RGBA32, false)
            {
                name = "MO_Grimoire_" + name,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            AffinityVariantDef.ToTexture(p, t);
            t.Apply(false, true);
            return t;
        }
    }
}
