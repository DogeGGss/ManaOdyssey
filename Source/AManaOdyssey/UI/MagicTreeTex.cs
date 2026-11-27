using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEngine;
using Verse;

namespace ManaOdyssey.Hud
{
    /// <summary>
    /// A UI texture kept at several sizes. The Magic Tree is zoomed and its
    /// whole stage is scaled to the screen, so a texture is drawn at any size;
    /// RimWorld 1.7 builds no mipmaps for a texture read from a PNG, and one
    /// drawn much smaller than it was made comes out in shreds (the Mana tab's
    /// first font did). So beside <c>Name.png</c> there are smaller bakes in
    /// <c>lod/Name_75.png</c>, <c>_50</c>, <c>_38</c>, <c>_25</c>, <c>_19</c>
    /// (AManaOdyssey-Dev/UI/gen_magic_tree.py bake_lods, bake_spell_icons.py),
    /// and <see cref="At"/> gives the smallest that is still at least as large
    /// as what is on screen. A smaller bake is read the first time it is wanted.
    ///
    /// NOTHING IS READ UNTIL IT IS DRAWN (since 2026-10-24, for the Grimoire): making one only looks the file up and
    /// reads its width from its header, so a set of sixty of them (<see cref="TreeTex"/>, <see cref="GrimoireTex"/>)
    /// costs nothing to make. While a screen draws with <see cref="UiLoad.Deferring"/> on, a bake not read yet is
    /// queued and read a few milliseconds' worth a frame (<see cref="UiLoad.Work"/>) instead of all in the screen's
    /// first frame; until then the nearest bake already read is drawn, or nothing.
    /// </summary>
    public sealed class Lod
    {
        private static readonly float[] Factors = { 1f, 0.75f, 0.5f, 0.375f, 0.25f, 0.1875f };
        private static readonly string[] Tags = { null, "75", "50", "38", "25", "19" };

        private readonly string folder, name;
        private readonly Texture2D[] levels = new Texture2D[6];
        private readonly bool[] looked = new bool[6];
        private readonly float width;
        private readonly bool exists;

        public Lod(string folder, string name, bool quiet = false)
        {
            this.folder = folder;
            this.name = name;
            // one open: its header says that it is there and how wide it is
            string path = UiTex.PathOf(folder, name);
            width = path == null ? 0 : UiTex.PngWidth(path);
            exists = width > 0;
            if (!exists && !quiet) Log.Error($"{ManaOdysseyMod.LogPrefix} UI texture not found at {path}.");
        }

        public bool Valid => exists;

        /// <summary>The full bake, read now if it was not.</summary>
        public Texture2D Full => Level(0);

        private Texture2D Level(int i)
        {
            if (!looked[i])
            {
                looked[i] = true;
                levels[i] = i == 0 ? UiTex.Load(folder, name) : UiTex.Load(folder + "/lod", name + "_" + Tags[i], quiet: true);
            }
            return levels[i];
        }

        /// <summary>The bake to draw when the whole texture is that many SCREEN pixels wide (null: nothing yet, while deferring).</summary>
        public Texture2D At(float screenPixels)
        {
            if (!exists) return null;
            int pick = 0;
            for (int i = 1; i < Factors.Length; i++)
            {
                if (width * Factors[i] + 0.5f >= screenPixels) pick = i;
                else break;
            }
            for (; pick >= 0; pick--)
            {
                if (!looked[pick])
                {
                    if (!UiLoad.Deferring) return Read(pick);
                    int want = pick;
                    if (!UiLoad.IsQueued(this, want)) UiLoad.Queue(this, want, () => Read(want));
                    return Nearest(want);
                }
                if (levels[pick] != null) return levels[pick];
                // that smaller bake is not there (a texture baked without them): the next larger one
            }
            return null;
        }

        /// <summary>The full bake, for drawing: while deferring, queued (and null) until it is read.</summary>
        public Texture2D Drawn => At(float.PositiveInfinity);

        // That bake, or the next larger one when it is not there: one read, whichever exists.
        private Texture2D Read(int from)
        {
            for (int i = from; i >= 0; i--)
            {
                Texture2D t = Level(i);
                if (t != null) return t;
            }
            return null;
        }

        // What is already read, nearest to that bake: larger first (drawn smaller it is soft, not shredded).
        private Texture2D Nearest(int want)
        {
            for (int i = want - 1; i >= 0; i--) if (levels[i] != null) return levels[i];
            for (int i = want + 1; i < levels.Length; i++) if (levels[i] != null) return levels[i];
            return null;
        }
    }

    /// <summary>
    /// UI files read a little at a time. A screen that opens with dozens of textures and font sizes not read yet (the
    /// Grimoire, a tree) would read them all in its first frame (a font size is about 12 ms, a texture 1 to 3): it sets
    /// <see cref="Deferring"/> around its drawing, what it lacks is queued here instead (and not drawn that frame), and
    /// its <c>WindowUpdate</c> reads the queue a few milliseconds' worth a frame (<see cref="Work"/>), its opening
    /// animation covering the frames it takes.
    /// </summary>
    public static class UiLoad
    {
        /// <summary>While true, what is not read yet is queued, not read.</summary>
        public static bool Deferring;

        private static readonly Queue<(object owner, int which, Action read)> queue = new Queue<(object, int, Action)>();
        private static readonly HashSet<(object, int)> queued = new HashSet<(object, int)>();

        public static int Waiting => queue.Count;

        /// <summary>Whether that read is already waiting (ask before making its delegate: a drawing asks every frame).</summary>
        public static bool IsQueued(object owner, int which) => queued.Contains((owner, which));

        /// <summary>Queues a read, once per (owner, which).</summary>
        public static void Queue(object owner, int which, Action read)
        {
            if (queued.Add((owner, which))) queue.Enqueue((owner, which, read));
        }

        /// <summary>Reads what is queued until `budgetMs` is spent (one read at least).</summary>
        public static void Work(double budgetMs)
        {
            if (queue.Count == 0) return;
            long start = Stopwatch.GetTimestamp();
            do
            {
                (object owner, int which, Action read) = queue.Dequeue();
                queued.Remove((owner, which));
                try { read(); }
                catch (Exception e) { Log.ErrorOnce($"{ManaOdysseyMod.LogPrefix} a UI file could not be read: {e.Message}", 0x4d4f554c); }
            }
            while (queue.Count > 0 && (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency < budgetMs);
        }
    }

    /// <summary>
    /// The Magic Tree's textures, from UI/MagicTree/ (gen_magic_tree.py). Looked
    /// up while the game loads (Core.GrimoireAtStartup: where each file is and
    /// how wide), each read only when first drawn (Lod), not at startup: about
    /// 5 MB that a game in which nobody opens the tree never needs. They are
    /// kept in an object, not in static fields: RimWorld warns about a static
    /// texture in a class it did not build at startup.
    /// </summary>
    internal sealed class TreeTex
    {
        private static TreeTex instance;

        public static TreeTex Get() => instance ?? (instance = new TreeTex());

        public readonly Lod Panel, Row, RowNow, Divider, Chip, Tabs, TabsThumb, Needs, Learn, LearnHover, LearnOff;
        public readonly Lod Lock, Pip, PipOn, Pick, Burst, Spark, RootRing,
            Crest, Gem, Purse, Cost, CostOff, Hint, Close, CloseHover, NavDot, NavDotOn, RailStop, RailStopOn, RailHere, Mote, Toast;

        // A node's pieces (2026-10-24), baked from studio/tree_art.js by tools/bake_tree.mjs: a spell's SQUARE frame by
        // its tier (one design for Adept and Expert, one for King and Emperor), lit when learned, grey out of reach; a
        // passive's ROUND ring by its size; a keystone's own-colour parts (white, coloured here); the discs (grey,
        // coloured here); and each sign of what a passive raises, a mask a colour (A, B, C: raw mana's three blues, G: gold).
        public readonly Lod[] Frame = new Lod[7], FrameLit = new Lod[7], FrameLocked = new Lod[7];
        /// <summary>By <see cref="PassiveSize"/>: [1] small, [2] notable, [3] keystone.</summary>
        public readonly Lod[] Round = new Lod[4], RoundLit = new Lod[4], RoundLocked = new Lod[4];
        public readonly Lod KeystoneTint, DiscSquare, DiscRound;
        /// <summary>[stat, colour]: null where a sign has no part in that colour.</summary>
        public readonly Lod[,] Glyph = new Lod[System.Enum.GetValues(typeof(PassiveStat)).Length, 4];
        /// <summary>How much larger than its node a piece was baked (tree_bake.html's boxes: change both).</summary>
        public const float FrameBox = 1.44f, RoundBox = 1.28f, DiscBox = 1.3f, GlyphShare = 0.46f, KeyGlyphShare = 0.5f;
        /// <summary>The share of a square frame's texture inside its gold (measured on Frame0..6: 0.54), a hair more so a tile tucks under it.</summary>
        public const float TileShare = 0.55f;
        private readonly Lod sky, cloud, fade, shadeL, line, glow, dot, nameShade, goldBar, railLine;
        public readonly bool Ready;

        // Fields drawn whole: read when first drawn (Lod.Drawn), so that the Grimoire, which shares this set, reads
        // only what it draws. The sky is the tree's backdrop and is there from its first frame (32 x 1080, read at once).
        public Texture2D Sky => sky.Full;
        public Texture2D Cloud => cloud.Drawn;
        public Texture2D Fade => fade.Drawn;
        public Texture2D ShadeL => shadeL.Drawn;
        public Texture2D Line => line.Drawn;
        public Texture2D Glow => glow.Drawn;
        public Texture2D Dot => dot.Drawn;
        public Texture2D NameShade => nameShade.Drawn;
        public Texture2D GoldBar => goldBar.Drawn;
        public Texture2D RailLine => railLine.Drawn;

        private bool missing;

        private Lod L(string name)
        {
            var l = new Lod("MagicTree", name);
            if (!l.Valid) missing = true;
            return l;
        }

        private TreeTex()
        {
            Panel = L("Panel"); Row = L("Row"); RowNow = L("RowNow"); Divider = L("Divider"); Chip = L("Chip");
            Tabs = L("Tabs"); TabsThumb = L("TabsThumb"); Needs = L("Needs");
            Learn = L("Learn"); LearnHover = L("LearnHover"); LearnOff = L("LearnOff");
            foreach (int design in new[] { 0, 1, 3, 4, 6 })
            {
                Lod f = L("Frame" + design), lit = L("Frame" + design + "Lit"), off = L("Frame" + design + "Locked");
                for (int t = design; t < 7 && (t == design || DesignOf(t) == design); t++)
                {
                    Frame[t] = f;
                    FrameLit[t] = lit;
                    FrameLocked[t] = off;
                }
            }
            string[] sizes = { null, "Small", "Notable", "Keystone" };
            for (int i = 1; i < 4; i++)
            {
                Round[i] = L("Round" + sizes[i]);
                RoundLit[i] = L("Round" + sizes[i] + "Lit");
                RoundLocked[i] = L("Round" + sizes[i] + "Locked");
            }
            KeystoneTint = L("KeystoneTint"); DiscSquare = L("DiscSquare"); DiscRound = L("DiscRound");
            foreach (PassiveStat stat in System.Enum.GetValues(typeof(PassiveStat)))
                for (int k = 0; k < 4; k++)
                {
                    // the mech passives wear the sign of what one keeps (Kept): no sign of their own was drawn
                    string sign = stat == PassiveStat.Bandwidth || stat == PassiveStat.ControlGroups ? nameof(PassiveStat.Kept) : stat.ToString();
                    var g = new Lod("MagicTree", "Glyph" + sign + "_" + "ABCG"[k], quiet: true);
                    Glyph[(int)stat, k] = g.Valid ? g : null;
                }
            Lock = L("Lock"); Pip = L("Pip"); PipOn = L("PipOn");
            Pick = L("Pick"); Burst = L("Burst"); Spark = L("Spark"); RootRing = L("RootRing"); Crest = L("Crest"); Gem = L("Gem");
            Purse = L("Purse"); Cost = L("Cost"); CostOff = L("CostOff"); Hint = L("Hint"); Close = L("Close"); CloseHover = L("CloseHover");
            NavDot = L("NavDot"); NavDotOn = L("NavDotOn"); RailStop = L("RailStop"); RailStopOn = L("RailStopOn"); RailHere = L("RailHere");
            Mote = L("Mote"); Toast = L("Toast");
            sky = L("Sky"); cloud = L("Cloud"); fade = L("Fade"); shadeL = L("ShadeL"); line = L("Line"); glow = L("Glow"); dot = L("Dot");
            nameShade = L("NameShade"); goldBar = L("GoldBar"); railLine = L("RailLine");
            Ready = !missing;
        }

        /// <summary>The frame design a tier is drawn with: Novice, Adept (and Expert), Saint, King (and Emperor), God.</summary>
        public static int DesignOf(int tier) => tier <= 0 ? 0 : tier <= 2 ? 1 : tier == 3 ? 3 : tier <= 5 ? 4 : 6;

        private static readonly Dictionary<string, PanelSet> panels = new Dictionary<string, PanelSet>();

        /// <summary>The panel's pieces for a tree's look: its own where gen_magic_tree.py has baked them (UI/MagicTree/&lt;Look&gt;/), raw mana's else.</summary>
        public PanelSet PanelFor(string look)
        {
            if (look == null) look = "";
            if (!panels.TryGetValue(look, out PanelSet set))
            {
                string folder = "MagicTree/" + look;
                bool own = look.Length > 0 && System.IO.File.Exists(UiTex.PathOf(folder, "Panel"));
                panels[look] = set = own ? new PanelSet(folder) : new PanelSet(this);
            }
            return set;
        }
    }

    /// <summary>The detail panel's pieces: raw mana's, or an affinity's own (Fire's so far).</summary>
    internal sealed class PanelSet
    {
        public readonly Lod Panel, Row, RowNow, Divider, Chip, Tabs, TabsThumb, Needs, Learn, LearnHover, LearnOff;

        public PanelSet(TreeTex t)
        {
            Panel = t.Panel; Row = t.Row; RowNow = t.RowNow; Divider = t.Divider; Chip = t.Chip; Tabs = t.Tabs; TabsThumb = t.TabsThumb;
            Needs = t.Needs; Learn = t.Learn; LearnHover = t.LearnHover; LearnOff = t.LearnOff;
        }

        public PanelSet(string folder)
        {
            Lod L(string n) => new Lod(folder, n);
            Panel = L("Panel"); Row = L("Row"); RowNow = L("RowNow"); Divider = L("Divider"); Chip = L("Chip"); Tabs = L("Tabs");
            TabsThumb = L("TabsThumb"); Needs = L("Needs"); Learn = L("Learn"); LearnHover = L("LearnHover"); LearnOff = L("LearnOff");
        }
    }

    /// <summary>
    /// A spell's picture, in UI/SpellIcons/<defName>.png. Since 2026-11-11 a spell's own icon is a PAINTED TILE
    /// (AManaOdyssey-Dev/UI/gen_spell_icon_sheet.py: Codex paintings in the style of League ability icons, cut by
    /// cut_spell_icons.py), kept as its BRIGHTNESS only (grey, opaque) and coloured here in the spell's affinity
    /// (<see cref="Coloured"/>), so a divergent's spell wears its parent's tile in its own colours. Raw mana's older
    /// pictures (cut out of its effects) are drawn as they are; a spell with no file shows its tier's cast circle.
    /// </summary>
    public static class SpellIcons
    {
        private static readonly Dictionary<SpellDef, Lod> icons = new Dictionary<SpellDef, Lod>();

        /// <summary>The baked picture, or null when the spell has none.</summary>
        public static Lod Baked(SpellDef spell)
        {
            if (spell == null) return null;
            // A spell of one's own wears its first link's look, and that look's picture.
            if (Forge.Spellforge.IsForged(spell)) spell = Forge.Spellforge.IconOf(spell) ?? spell;
            if (!icons.TryGetValue(spell, out Lod l))
            {
                l = new Lod("SpellIcons", spell.defName, quiet: true);
                if (!l.Valid) l = null;
                icons[spell] = l;
            }
            return l;
        }

        /// <summary>For a button of the game's: the picture at about the size a gizmo draws it.</summary>
        public static Texture For(SpellDef spell) => Coloured(spell, 80f * Prefs.UIScale);

        // -- Painted tiles, in the affinity's colours ---------------------------------------------------------------

        // A tile's brightness, read once from its file (null: not a tile, drawn as it is).
        private sealed class Tile { public int size; public float[] tone; }
        private static readonly Dictionary<string, Tile> tiles = new Dictionary<string, Tile>();
        private static readonly Dictionary<string, Texture2D> coloured = new Dictionary<string, Texture2D>();

        /// <summary>
        /// True when the spell's picture is a painted tile: it fills its square (the button's well, the tree's frame)
        /// where an older picture or a cast circle sits inside it.
        /// </summary>
        public static bool IsTile(SpellDef spell) => TileFor(spell, out _)?.tone != null;

        /// <summary>
        /// The spell's picture about screenPx wide, made at that size. A painted tile's brightness goes through its
        /// affinity's RAMP: the shadows in the mod's navy and indigo for every affinity, the light in the affinity's
        /// pool, pulse and flash (TreeLook: the colours of its own cast circle), as the League references the user gave
        /// (gold light on a purple night). Mirrored by gen_spell_button.py (ramp_of, coloured): CHANGE BOTH.
        /// </summary>
        public static Texture Coloured(SpellDef spell, float screenPx)
        {
            if (spell == null) return null;
            // asked for every button every frame: the last answer for this spell at this size, with no key to write
            int n = Mathf.Max(8, Mathf.RoundToInt(screenPx));
            var quick = new Asked { spell = spell, n = n };
            if (asked.TryGetValue(quick, out Texture2D last) && last != null) return last;
            Tile tile = TileFor(spell, out string file);
            if (tile?.tone == null)
            {
                SpellDef drawn = Forge.Spellforge.IsForged(spell) ? Forge.Spellforge.IconOf(spell) ?? spell : spell;
                Lod own = Baked(drawn);
                return own != null ? own.At(screenPx) : Dev.DevMagicIcons.For(drawn);
            }
            string key = file + "|" + spell.affinity + "|" + n;
            if (!coloured.TryGetValue(key, out Texture2D t)) coloured[key] = t = Paint(tile, n, Ramp(spell.affinity));
            // a spell of one's own may change its look: it is always looked up
            if (t != null && !Forge.Spellforge.IsForged(spell)) asked[quick] = t;
            return t;
        }

        private struct Asked : IEquatable<Asked>
        {
            public SpellDef spell;
            public int n;
            public bool Equals(Asked o) => ReferenceEquals(spell, o.spell) && n == o.n;
            public override bool Equals(object o) => o is Asked a && Equals(a);
            public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(spell) * 397 ^ n;
        }
        private static readonly Dictionary<Asked, Texture2D> asked = new Dictionary<Asked, Texture2D>();

        // The tile a spell is drawn with: its own, its look's (a spell of one's own), or its parent's (a divergent's).
        private static Tile TileFor(SpellDef spell, out string file)
        {
            file = null;
            if (spell == null) return null;
            SpellDef drawn = Forge.Spellforge.IsForged(spell) ? Forge.Spellforge.IconOf(spell) ?? spell : spell;
            file = Baked(drawn) != null ? drawn.defName : ParentIcon(drawn);
            return file != null ? TileOf(file) : null;
        }

        // A divergent's spell is its parent's under another name: MO_Spell_<Parent>_X becomes MO_Spell_<Divergent>_X.
        private static string ParentIcon(SpellDef spell)
        {
            string parent = AffinityVariantDef.Named(spell.affinity)?.parent, own = "MO_Spell_" + spell.affinity + "_";
            if (parent == null || !spell.defName.StartsWith(own)) return null;
            SpellDef p = DefDatabase<SpellDef>.GetNamedSilentFail("MO_Spell_" + parent + "_" + spell.defName.Substring(own.Length));
            return p != null && Baked(p) != null ? p.defName : null;
        }

        private static Tile TileOf(string file)
        {
            if (tiles.TryGetValue(file, out Tile tile)) return tile;
            tile = new Tile();
            string path = UiTex.PathOf("SpellIcons", file);
            if (path != null && File.Exists(path))
            {
                // read here and not through UiTex, which leaves a texture unreadable
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (tex.LoadImage(File.ReadAllBytes(path)) && tex.width == tex.height)
                {
                    Color32[] px = tex.GetPixels32();
                    var tone = new float[px.Length];
                    bool grey = true;
                    for (int i = 0; i < px.Length && grey; i++)
                    {
                        tone[i] = px[i].r / 255f;
                        grey = px[i].a >= 250 && Math.Abs(px[i].r - px[i].g) <= 4 && Math.Abs(px[i].g - px[i].b) <= 4;
                    }
                    if (grey) { tile.size = tex.width; tile.tone = tone; }
                }
                UnityEngine.Object.Destroy(tex);
            }
            return tiles[file] = tile;
        }

        // The ramp's stops: brightness, then its colour. The first three and the last are every affinity's.
        private static readonly float[] Stops = { 0f, 0.18f, 0.34f, 0.5f, 0.66f, 0.8f, 0.92f, 1f };
        private static readonly Color Night = new Color32(7, 9, 26, 255), Indigo = new Color32(26, 22, 70, 255),
            Violet = new Color32(62, 40, 118, 255), White = new Color32(255, 252, 240, 255);

        // Divergents whose colours came out the same silver-grey as each other (black fire under the too-dark rule, pale
        // casts): a dark body, an edge in a colour of its own, its light, and at the very top that light (or Prismatic's
        // yellow) instead of white. Mine, approved by the user on a test board (2026-11-14). Twin: gen_spell_button.py
        // ramp_of reads the top as "peak" in divergent_ramps.json.
        private static readonly Dictionary<string, Color[]> Accents = new Dictionary<string, Color[]>
        {
            { "BlackFlash", Accent(0x342E3A, 0xFF4040, 0xFFBAAA) },
            { "BlackBlood", Accent(0x3A222E, 0xE83896, 0xFFB8DC) },
            { "BlackPowder", Accent(0x423832, 0xFF842C, 0xFFD6A0) },
            { "HolyWater", Accent(0x96A6C0, 0xFFCC5C, 0xFFF4C8) },
            { "Smog", Accent(0x706C60, 0xCCDE40, 0xF0FABE) },
            { "PetrifiedWood", Accent(0x96928A, 0x50D484, 0xC8FFD6) },
            { "Damascus", Accent(0x6C7684, 0x28D6CC, 0xBEFFF8) },
            { "DiamondDust", Accent(0xB0C0CE, 0x7CDEFF, 0xE2F8FF) },
            { "Ion", Accent(0x323240, 0x4890FF, 0xC4DEFF) },
            { "Penumbra", Accent(0x34324A, 0x8668FF, 0xD6CCFF) },
            { "Vacuum", Accent(0x3A4250, 0xB85CFF, 0xEAC8FF) },
            { "SilverHours", Accent(0x969EB4, 0xFF96BA, 0xFFDEEA) },
            { "Prismatic", Accent(0xBEBED6, 0x60E2FF, 0xFF80E8, 0xFFF48C) },
        };

        private static Color Hex(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        private static Color[] Accent(int body, int edge, int light, int top = -1) =>
            new[] { Hex(body), Hex(edge), Hex(light), Hex(top < 0 ? light : top) };

        // An affinity's ramp: its pool, pulse and flash in the light. A palette too dark to read (a divergent of black
        // fire) is made from the affinity's own colour instead; a divergent with an accent wears that.
        private static Color[] Ramp(string affinity)
        {
            if (affinity != null && Accents.TryGetValue(affinity, out Color[] a))
                return new[] { Night, Indigo, Violet, new Color(a[0].r * 0.72f, a[0].g * 0.72f, a[0].b * 0.72f, 1f), a[0], a[1], a[2], a[3] };
            TreeLook look = TreeLook.For(affinity);
            Color pool = look.pool, pulse = look.pulse, flash = look.flash;
            if (0.3f * flash.r + 0.59f * flash.g + 0.11f * flash.b < 0.45f)
            {
                pool = Core.Affinities.Get(affinity)?.color ?? pool;
                pulse = Color.Lerp(pool, Color.white, 0.45f);
                flash = Color.Lerp(pool, Color.white, 0.8f);
            }
            Color deep = new Color(pool.r * 0.72f, pool.g * 0.72f, pool.b * 0.72f, 1f);
            return new[] { Night, Indigo, Violet, deep, pool, pulse, flash, White };
        }

        // The tile at n pixels, each pixel's brightness through the ramp.
        private static Texture2D Paint(Tile tile, int n, Color[] ramp)
        {
            float[] tone = Resample(tile.tone, tile.size, n);
            var px = new Color32[n * n];
            for (int i = 0; i < px.Length; i++)
            {
                float v = Mathf.Clamp01(tone[i]);
                int s = 1;
                while (s < Stops.Length - 1 && v > Stops[s]) s++;
                Color c = Color.Lerp(ramp[s - 1], ramp[s], (v - Stops[s - 1]) / (Stops[s] - Stops[s - 1]));
                c.a = 1f;
                px[i] = c;
            }
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "MO_SpellIcon" };
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        // size x size to m x m, each texel the average of what lies under it (PIL's BOX), rows then columns.
        private static float[] Resample(float[] src, int size, int m)
        {
            // The same sums in the same order as when each texel was asked through a delegate (a mage's sixty icons took a
            // quarter of a second that way, the first time they were selected): the pictures are the same to the bit.
            float s = (float)size / m;
            var rows = new float[size * m];
            for (int y = 0; y < size; y++)
                for (int j = 0; j < m; j++) rows[y * m + j] = Average(src, y * size, 1, j * s, (j + 1) * s);
            var out1 = new float[m * m];
            for (int x = 0; x < m; x++)
                for (int j = 0; j < m; j++) out1[j * m + x] = Average(rows, x, m, j * s, (j + 1) * s);
            return out1;
        }

        // The average of data[from + i * step] over a0..a1, each weighed by how much of it lies inside.
        private static float Average(float[] data, int from, int step, float a0, float a1)
        {
            float sum = 0f;
            for (int i = (int)a0, end = Mathf.CeilToInt(a1); i < end; i++) sum += (Mathf.Min(i + 1, a1) - Mathf.Max(i, a0)) * data[from + i * step];
            return sum / (a1 - a0);
        }
    }
}
