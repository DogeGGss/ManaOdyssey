using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace ManaOdyssey.Hud
{
    /// <summary>
    /// Text in Google Sans for the mod's own UI (the Mana tab, the mana bar).
    /// RimWorld cannot be given a font file, so the faces are glyph atlases
    /// baked by AManaOdyssey-Dev/UI/make_font_atlas.py into UI/Fonts and drawn
    /// by <see cref="BitmapFont"/>. A string with a character the atlas lacks (a
    /// translation in another script) falls back to RimWorld's own font, whole:
    /// never a run with holes in it.
    ///
    /// ONE weight (Medium) and one colour family: the user found bold and
    /// coloured text cheap. Emphasis is UPPERCASE with letter spacing.
    ///
    /// PIXEL-EXACT. There is a bake for every whole pixel size (Google Sans 10 to
    /// 40, Americaine 20 to 64), loaded the first time it is needed. Each label's
    /// size ON SCREEN (GUI.matrix holds the UI scale) is rounded to a whole pixel
    /// and drawn with that very bake at 1:1. RimWorld 1.7's GUI snaps every image
    /// to whole pixels, rounding position and size apart, which nudged and
    /// stretched scaled letters by up to half a pixel each ("wacky" spacing), and
    /// it builds no mipmaps (scaled-down text shredded). Unscaled glyphs give the
    /// snapping nothing to distort, on 1.6 and 1.7 alike.
    /// </summary>
    [StaticConstructorOnStartup]
    public static class UiText
    {
        /// <summary>One face, a bake per whole pixel size, loaded on demand.</summary>
        public sealed class Face
        {
            private readonly string dir, prefix;
            private readonly int min, max;
            private readonly Dictionary<int, BitmapFont> bakes = new Dictionary<int, BitmapFont>();

            /// <summary>The largest bake: it carries the kerning and answers Supports.</summary>
            public BitmapFont Metrics { get; }

            public bool Valid => Metrics != null && Metrics.Valid;

            internal Face(string dir, string prefix, int min, int max)
            {
                this.dir = dir;
                this.prefix = prefix;
                this.min = min;
                this.max = max;
                if (dir == null) return;
                Metrics = BitmapFont.Load(dir, prefix + "-" + max);
                if (Metrics != null && Metrics.Valid) bakes[max] = Metrics;
            }

            public bool Supports(string s) => Valid && Metrics.Supports(s);

            /// <summary>
            /// For drawing: <see cref="For"/>, but while <see cref="UiLoad.Deferring"/> a size not read yet is queued and
            /// null is given (the text is not drawn this frame).
            /// </summary>
            public BitmapFont ForDraw(float px, out float drawPx)
            {
                float scale = Mathf.Max(0.01f, Mathf.Abs(GUI.matrix.m00));
                float want = px * scale;
                int size = Mathf.Clamp(Mathf.RoundToInt(want), min, max);
                if (UiLoad.Deferring && !bakes.ContainsKey(size))
                {
                    drawPx = px;
                    if (!UiLoad.IsQueued(this, size)) UiLoad.Queue(this, size, () => Read(size));
                    return null;
                }
                return For(px, out drawPx);
            }

            /// <summary>For measuring: the bake if it is read, else the largest (widths are in em, the same in every bake). Reads nothing.</summary>
            public BitmapFont ForMeasure(float px, out float drawPx)
            {
                float scale = Mathf.Max(0.01f, Mathf.Abs(GUI.matrix.m00));
                float want = px * scale;
                int size = Mathf.Clamp(Mathf.RoundToInt(want), min, max);
                drawPx = want > max + 0.5f ? px : size / scale;
                return bakes.TryGetValue(size, out BitmapFont f) && f != null ? f : Metrics;
            }

            private void Read(int size)
            {
                if (bakes.ContainsKey(size)) return;
                BitmapFont f = BitmapFont.Load(dir, prefix + "-" + size, quiet: true);
                if (f != null && f.Valid) f.ShareKerning(Metrics);
                else f = null;
                bakes[size] = f;
            }

            /// <summary>
            /// The bake for text meant to be px GUI units tall, and the GUI size to
            /// draw it at so that it is exactly that bake's size on screen.
            /// </summary>
            public BitmapFont For(float px, out float drawPx)
            {
                float scale = Mathf.Max(0.01f, Mathf.Abs(GUI.matrix.m00));
                float want = px * scale;
                int size = Mathf.Clamp(Mathf.RoundToInt(want), min, max);
                // Larger than the largest bake (a big title on a 4K screen at UI scale 2): that bake, drawn
                // larger. It used to come out at the bake's own size, which is too small for its place.
                drawPx = want > max + 0.5f ? px : size / scale;
                if (bakes.TryGetValue(size, out BitmapFont f)) return f ?? Metrics;
                f = BitmapFont.Load(dir, prefix + "-" + size, quiet: true);
                if (f != null && f.Valid) f.ShareKerning(Metrics);
                else f = null;
                bakes[size] = f;
                return f ?? Metrics;
            }
        }

        public static readonly Face Body;
        /// <summary>Americaine-Condensed, the Dungeons' display face: the tab's titles (on by default).</summary>
        public static readonly Face Display;

        // Pixel sizes used across the mod's UI.
        public const float Tiny = 11f, Small = 13.5f, Large = 15f, Heading = 19f, DisplayHeading = 30f;
        /// <summary>Letter spacing of UPPERCASE text, em: -5%, the user's call.</summary>
        public const float CapsTracking = -0.05f;
        /// <summary>Letter spacing of the display face's titles, em (asked for, then "less").</summary>
        public const float DisplayTracking = 0.04f;

        static UiText()
        {
            string dir = ManaOdysseyMod.Pack != null ? System.IO.Path.Combine(ManaOdysseyMod.Pack.RootDir, "UI", "Fonts") : null;
            Body = new Face(dir, "GoogleSans-Medium", 10, 40);
            Display = new Face(dir, "Americaine", 20, 64);
        }

        public static float Width(string s, float px, bool caps = false)
        {
            if (caps) s = s.ToUpperInvariant();
            if (Body.Supports(s))
            {
                BitmapFont f = Body.ForMeasure(px, out float drawPx);
                return f.Measure(s, drawPx, caps ? CapsTracking : 0f);
            }
            Text.Font = px >= 18f ? GameFont.Medium : px <= 11.5f ? GameFont.Tiny : GameFont.Small;
            float w = Text.CalcSize(s).x;
            Text.Font = GameFont.Small;
            return w;
        }

        /// <summary>
        /// One line in a rect. Middle anchors centre the capitals on the rect,
        /// Upper ones hang the line from its top. Shrinks to fit the width.
        /// caps: UPPERCASE with letter spacing, the tab's only emphasis.
        /// </summary>
        public static void Label(Rect r, string s, float px, Color color, TextAnchor anchor = TextAnchor.MiddleLeft, bool caps = false)
        {
            Label(r, s, px, color, anchor, caps, Body, caps ? CapsTracking : 0f);
        }

        /// <summary>
        /// A title: in the display face when the player picked decorative titles
        /// (and it has every letter), else UPPERCASE Google Sans at headingPx.
        /// </summary>
        public static void Title(Rect r, string s, float headingPx, Color color, TextAnchor anchor = TextAnchor.MiddleCenter)
        {
            bool decorative = ManaOdysseyMod.Settings == null || ManaOdysseyMod.Settings.decorativeTitles;
            string up = s?.ToUpperInvariant();
            if (decorative && Display.Supports(up))
                Label(r, up, DisplayHeading, color, anchor, false, Display, DisplayTracking);
            else
                Label(r, s, headingPx, color, anchor, true, Body, 0f);   // the core titles: uppercase, no -5% (user)
        }

        /// <summary>
        /// A line in the display face at a size of its own (<see cref="Title"/> is fixed at 30). Falls back
        /// to UPPERCASE Google Sans, a third smaller, when the player turned decorative titles off.
        /// </summary>
        public static void DisplayLine(Rect r, string s, float px, Color color, TextAnchor anchor = TextAnchor.MiddleCenter, float tracking = DisplayTracking)
        {
            bool decorative = ManaOdysseyMod.Settings == null || ManaOdysseyMod.Settings.decorativeTitles;
            string up = s?.ToUpperInvariant();
            if (decorative && Display.Supports(up))
                Label(r, up, px, color, anchor, false, Display, tracking);
            else
                Label(r, s, px * 0.66f, color, anchor, true, Body, 0f);
        }

        /// <summary>
        /// <see cref="Label"/> with caps for a string ALREADY in uppercase, and <see cref="DisplayLine"/> for one
        /// already in uppercase: nothing is made each time they are drawn (a screen that draws sixty names a frame).
        /// </summary>
        public static void LabelUpper(Rect r, string upper, float px, Color color, TextAnchor anchor = TextAnchor.MiddleLeft)
        {
            Label(r, upper, px, color, anchor, false, Body, CapsTracking);
        }

        public static float WidthUpper(string upper, float px)
        {
            if (Body.Supports(upper))
            {
                BitmapFont f = Body.ForMeasure(px, out float drawPx);
                return f.Measure(upper, drawPx, CapsTracking);
            }
            return Width(upper, px);
        }

        public static void DisplayUpper(Rect r, string upper, float px, Color color, TextAnchor anchor = TextAnchor.MiddleCenter, float tracking = DisplayTracking)
        {
            bool decorative = ManaOdysseyMod.Settings == null || ManaOdysseyMod.Settings.decorativeTitles;
            if (decorative && Display.Supports(upper))
                Label(r, upper, px, color, anchor, false, Display, tracking);
            else
                Label(r, upper, px * 0.66f, color, anchor, false, Body, 0f);
        }

        public static float DisplayWidthUpper(string upper, float px, float tracking = DisplayTracking)
        {
            bool decorative = ManaOdysseyMod.Settings == null || ManaOdysseyMod.Settings.decorativeTitles;
            if (decorative && Display.Supports(upper))
            {
                BitmapFont f = Display.ForMeasure(px, out float drawPx);
                return f.Measure(upper, drawPx, tracking);
            }
            return WidthUpper(upper, px * 0.66f);
        }

        /// <summary>How wide <see cref="DisplayLine"/> draws that.</summary>
        public static float DisplayWidth(string s, float px, float tracking = DisplayTracking)
        {
            bool decorative = ManaOdysseyMod.Settings == null || ManaOdysseyMod.Settings.decorativeTitles;
            string up = s?.ToUpperInvariant() ?? "";
            if (decorative && Display.Supports(up))
            {
                BitmapFont f = Display.ForMeasure(px, out float drawPx);
                return f.Measure(up, drawPx, tracking);
            }
            return Width(s, px * 0.66f, caps: true);
        }

        /// <summary>
        /// The text broken into lines no wider than width, at that size. A line is then drawn with
        /// <see cref="Label"/>, which only knows one line.
        /// </summary>
        public static List<string> Wrap(string s, float px, float width, bool caps = false)
        {
            var lines = new List<string>();
            if (string.IsNullOrEmpty(s)) return lines;
            // Our glyph atlas draws rich text literally: other mods add <color>/<i> to descriptions (a mod-name line).
            s = s.StripTags();
            foreach (string para in s.Split('\n'))
            {
                string line = "";
                foreach (string word in para.Split(' '))
                {
                    if (word.Length == 0) continue;
                    string longer = line.Length == 0 ? word : line + " " + word;
                    if (line.Length > 0 && Width(longer, px, caps) > width)
                    {
                        lines.Add(line);
                        line = word;
                    }
                    else line = longer;
                }
                lines.Add(line);
            }
            return lines;
        }

        private static void Label(Rect r, string s, float px, Color color, TextAnchor anchor, bool caps, Face face, float tracking)
        {
            if (string.IsNullOrEmpty(s)) return;
            if (caps) s = s.ToUpperInvariant();
            if (!face.Supports(s))
            {
                Fallback(r, s, px, color, anchor);
                return;
            }
            BitmapFont f = face.ForDraw(px, out float drawPx);
            if (f == null) return;                      // its size is being read (UiLoad): drawn next frames
            float w = f.Measure(s, drawPx, tracking);
            if (w > r.width && w > 0f)
            {
                // Too wide: a smaller whole-pixel bake, measured again.
                f = face.ForDraw(px * r.width / w, out drawPx);
                if (f == null) return;
                w = f.Measure(s, drawPx, tracking);
            }

            float x;
            switch (anchor)
            {
                case TextAnchor.UpperCenter: case TextAnchor.MiddleCenter: case TextAnchor.LowerCenter: x = r.center.x - w / 2f; break;
                case TextAnchor.UpperRight: case TextAnchor.MiddleRight: case TextAnchor.LowerRight: x = r.xMax - w; break;
                default: x = r.x; break;
            }
            float cap = f.CapHeight * drawPx;
            float baseline;
            switch (anchor)
            {
                case TextAnchor.UpperLeft: case TextAnchor.UpperCenter: case TextAnchor.UpperRight: baseline = r.y + f.Ascent * drawPx; break;
                case TextAnchor.LowerLeft: case TextAnchor.LowerCenter: case TextAnchor.LowerRight: baseline = r.yMax + f.Descent * drawPx; break;
                default: baseline = r.center.y + cap / 2f; break;
            }
            // The run starts on a whole screen pixel; each glyph then lands where the GUI rounds it.
            float scale = Mathf.Max(0.01f, Mathf.Abs(GUI.matrix.m00));
            x = Mathf.Round(x * scale) / scale;
            baseline = Mathf.Round(baseline * scale) / scale;
            f.Draw(s, x, baseline, drawPx, color * GUI.color, tracking);
        }

        private static void Fallback(Rect r, string s, float px, Color color, TextAnchor anchor)
        {
            Text.Font = px >= 18f ? GameFont.Medium : px <= 11.5f ? GameFont.Tiny : GameFont.Small;
            Text.Anchor = anchor;
            Color keep = GUI.color;
            GUI.color = color * keep;
            Widgets.Label(r, s);
            GUI.color = keep;
            Text.Anchor = TextAnchor.UpperLeft;
            Text.Font = GameFont.Small;
        }
    }
}
