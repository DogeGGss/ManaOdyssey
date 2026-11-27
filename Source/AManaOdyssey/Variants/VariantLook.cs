using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace ManaOdyssey.Variants
{
    /// <summary>
    /// The colour map of an affinity variant (the &lt;look&gt; of an <see cref="AffinityVariantDef"/>): how its parent's
    /// art and its parent's effect colours become its own. Used twice: by <see cref="PatchOperationVariants"/> for the
    /// colours written in the effects it makes, before any Def exists, and by <see cref="Vfx.VfxElementDef"/> for the
    /// texels of a variant's element when its PNG is decoded.
    ///
    /// TWIN of VfxForge/core/variants.js (readVariant, mapColour) and VfxForge/core/recolour.js (recolour), which the
    /// studio uses for the same two things: change both. Nothing in here needs Unity, so it is a line-for-line port:
    /// the same tables, the same rounding (half up, as JavaScript's Math.round).
    /// </summary>
    public class VariantLook
    {
        public string key;
        public float lo, hi = 1f;
        public byte[] main, circle;
        public readonly List<Band> bands = new List<Band>();
        public readonly List<Shell> shells = new List<Shell>();
        public float alpha = 1f;
        /// <summary>Grey layer colours are mapped too, by the circle's ramp: a parent drawn in black and white (Death).</summary>
        public bool greys;
        public bool glowRamp = true;
        public float[] glowColor = { 1f, 1f, 1f };
        public float glowGain = 1f;
        public Rim rim;
        public readonly List<Touch> touch = new List<Touch>();

        public class Band
        {
            public float hueMin, hueMax = 360f, satMin, satMax = 1f, lumMax = 1f;
            public bool keep;
            public byte[] lut;
        }

        public class Shell
        {
            public byte[] main, circle;
        }

        public class Rim
        {
            public float[] color, inner;
            public float width = 1.5f, fade = 2.5f;
        }

        public class Touch
        {
            public string kind, tile, region = "inside", mode = "over", space = "frame";
            public float reach, amount = 0.28f;
            public List<float[]> bands = new List<float[]>();
            public List<Stop> ramp;
        }

        public struct Stop
        {
            public float t, r, g, b;
        }

        // -- reading ------------------------------------------------------------------

        private static string Text(XmlNode node, string tag, string fallback = "")
        {
            XmlNode c = node?[tag];
            return c == null ? fallback : c.InnerText.Trim();
        }

        private static float Num(string s, float fallback)
        {
            return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;
        }

        private static void Range(string text, float a, float b, out float x, out float y)
        {
            x = a;
            y = b;
            if (string.IsNullOrEmpty(text)) return;
            string[] p = text.Split('~');
            x = Num(p[0], a);
            y = p.Length > 1 ? Num(p[1], b) : x;
        }

        public static float[] Hex(string h)
        {
            string s = h.Trim().TrimStart('#');
            return new[]
            {
                int.Parse(s.Substring(0, 2), NumberStyles.HexNumber) / 255f,
                int.Parse(s.Substring(2, 2), NumberStyles.HexNumber) / 255f,
                int.Parse(s.Substring(4, 2), NumberStyles.HexNumber) / 255f,
            };
        }

        private static int Round(double v) => (int)Math.Floor(v + 0.5);
        private static byte Byte(double v) => (byte)Math.Max(0, Math.Min(255, Round(v * 255.0)));

        public static string ToHex(float r, float g, float b) => "#" + Byte(r).ToString("x2") + Byte(g).ToString("x2") + Byte(b).ToString("x2");

        /// <summary>"t:#hex, t:#hex ..." by t.</summary>
        public static List<Stop> ParseRamp(string text)
        {
            var list = new List<Stop>();
            foreach (string raw in text.Split(','))
            {
                string p = raw.Trim();
                int i = p.IndexOf(':');
                if (i < 0) continue;
                float[] c = Hex(p.Substring(i + 1));
                list.Add(new Stop { t = Num(p.Substring(0, i), 0f), r = c[0], g = c[1], b = c[2] });
            }
            list.Sort((a, b) => a.t.CompareTo(b.t));
            return list;
        }

        /// <summary>The colour at t along a ramp: linear between stops, the end colours beyond them.</summary>
        public static void RampAt(List<Stop> stops, double t, out double r, out double g, out double b)
        {
            Stop first = stops[0], last = stops[stops.Count - 1];
            if (t <= first.t) { r = first.r; g = first.g; b = first.b; return; }
            if (t >= last.t) { r = last.r; g = last.g; b = last.b; return; }
            for (int i = 1; i < stops.Count; i++)
            {
                Stop s1 = stops[i];
                if (t <= s1.t)
                {
                    Stop s0 = stops[i - 1];
                    double u = s1.t > s0.t ? (t - s0.t) / (s1.t - s0.t) : 0;
                    r = s0.r + (s1.r - s0.r) * u;
                    g = s0.g + (s1.g - s0.g) * u;
                    b = s0.b + (s1.b - s0.b) * u;
                    return;
                }
            }
            r = last.r; g = last.g; b = last.b;
        }

        /// <summary>
        /// A ramp as a table over a texel's brightness byte: the parent's own brightness range (lo~hi) stretched over
        /// the ramp, squeezed to [spanA, spanB] of it when asked (a circle without a ramp of its own: the upper 60%).
        /// </summary>
        private static byte[] Lut(List<Stop> stops, float lo, float hi, float spanA = -1f, float spanB = -1f)
        {
            var out_ = new byte[256 * 3];
            for (int L = 0; L < 256; L++)
            {
                double t = Math.Min(1.0, Math.Max(0.0, (L / 255.0 - lo) / Math.Max(hi - lo, 1e-3)));
                if (spanA >= 0f) t = spanA + (spanB - spanA) * t;
                RampAt(stops, t, out double r, out double g, out double b);
                out_[L * 3] = Byte(r);
                out_[L * 3 + 1] = Byte(g);
                out_[L * 3 + 2] = Byte(b);
            }
            return out_;
        }

        /// <summary>Reads a variant's &lt;look&gt;.</summary>
        public static VariantLook FromXml(XmlNode look, string key)
        {
            var v = new VariantLook { key = key };
            Range(Text(look, "range"), 0f, 1f, out v.lo, out v.hi);
            List<Stop> ramp = ParseRamp(Text(look, "ramp", "0:#000000, 1:#ffffff"));
            v.main = Lut(ramp, v.lo, v.hi);
            string circleText = Text(look, "circle");
            v.circle = circleText.Length > 0 ? Lut(ParseRamp(circleText), v.lo, v.hi) : Lut(ramp, v.lo, v.hi, 0.4f, 1f);
            XmlNode bands = look?["bands"];
            if (bands != null)
            {
                foreach (XmlNode li in bands.ChildNodes)
                {
                    if (li.NodeType != XmlNodeType.Element) continue;
                    var b = new Band { keep = Text(li, "keep") == "true", lumMax = Num(Text(li, "lumMax"), 1f) };
                    Range(Text(li, "hue"), 0f, 360f, out b.hueMin, out b.hueMax);
                    Range(Text(li, "sat"), 0f, 1f, out b.satMin, out b.satMax);
                    if (!b.keep) b.lut = Lut(ParseRamp(Text(li, "ramp", "0:#000000, 1:#ffffff")), v.lo, v.hi);
                    v.bands.Add(b);
                }
            }
            XmlNode shells = look?["shells"];
            if (shells != null)
            {
                foreach (XmlNode li in shells.ChildNodes)
                {
                    if (li.NodeType != XmlNodeType.Element) continue;
                    List<Stop> r = ParseRamp(li.InnerText);
                    v.shells.Add(new Shell { main = Lut(r, v.lo, v.hi), circle = Lut(r, v.lo, v.hi, 0.4f, 1f) });
                }
            }
            v.alpha = Num(Text(look, "alpha"), 1f);
            v.greys = Text(look, "greys") == "true";
            XmlNode glow = look?["glow"];
            if (glow != null && Text(glow, "ramp") != "true")
            {
                v.glowRamp = false;
                v.glowColor = Hex(Text(glow, "color", "#ffffff"));
                v.glowGain = Num(Text(glow, "gain"), 1f);
            }
            XmlNode rim = look?["rim"];
            if (rim != null)
            {
                v.rim = new Rim
                {
                    color = Hex(Text(rim, "color", "#ffffff")),
                    inner = Hex(Text(rim, "inner", Text(rim, "color", "#ffffff"))),
                    width = Num(Text(rim, "width"), 1.5f),
                    fade = Num(Text(rim, "fade"), 2.5f),
                };
            }
            XmlNode touch = look?["touch"];
            if (touch != null)
            {
                foreach (XmlNode li in touch.ChildNodes)
                {
                    if (li.NodeType != XmlNodeType.Element) continue;
                    var t = new Touch
                    {
                        kind = Text(li, "kind"), tile = Text(li, "tile"), region = Text(li, "region", "inside"),
                        mode = Text(li, "mode", "over"), space = Text(li, "space", "frame"),
                        reach = Num(Text(li, "reach"), 0f), amount = Num(Text(li, "amount"), 0.28f),
                    };
                    if (t.kind == "band")
                    {
                        foreach (string part in Text(li, "bands").Split(','))
                        {
                            string[] q = part.Trim().Split(':');
                            if (q.Length == 3) t.bands.Add(new[] { Num(q[0], 0f), Num(q[1], 1f), Num(q[2], 0f) });
                        }
                        t.ramp = ParseRamp(Text(li, "ramp", "0:#ffffff, 1:#ffffff"));
                    }
                    v.touch.Add(t);
                }
            }
            return v;
        }

        // -- colours ------------------------------------------------------------------

        /// <summary>Hue (degrees) and saturation, as Python's colorsys does it (the concept boards' rule).</summary>
        public static void HueSat(double r, double g, double b, out double hue, out double sat)
        {
            double mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b)), d = mx - mn;
            sat = mx > 1e-6 ? d / mx : 0;
            if (d <= 1e-6) { hue = 0; return; }
            double rc = (mx - r) / d, gc = (mx - g) / d, bc = (mx - b) / d;
            double h = r == mx ? bc - gc : g == mx ? 2 + rc - bc : 4 + gc - rc;
            h = ((h / 6) % 1 + 1) % 1;
            hue = h * 360;
        }

        private static double Lum(double r, double g, double b) => r * 0.2126 + g * 0.7152 + b * 0.0722;

        /// <summary>
        /// A colour of an effect, as the variant has it (VfxForge/core/variants.js, mapColour, says why each):
        /// "neutral" (the layer draws one of the variant's own recoloured elements: only its brightness is kept),
        /// "sprite" (a grey stays, a colour is mapped as a texel is) and "light" (the glow's ramp, or its colour
        /// held back by its gain). A shell of -1 is none.
        /// </summary>
        public string MapColour(string hex, string how, int shell = -1)
        {
            float[] c = Hex(hex);
            double r = c[0], g = c[1], b = c[2];
            if (how == "neutral")
            {
                double v = Math.Max(r, Math.Max(g, b));
                return ToHex((float)v, (float)v, (float)v);
            }
            int L = Round(Lum(r, g, b) * 255);
            byte[] table = shell >= 0 && shells.Count > 0 ? shells[shell % shells.Count].main : main;
            if (how == "light")
            {
                if (glowRamp) return ToHex(table[L * 3] / 255f, table[L * 3 + 1] / 255f, table[L * 3 + 2] / 255f);
                double k = Math.Min(1, 2 * glowGain * Lum(r, g, b));
                return ToHex((float)(glowColor[0] * k), (float)(glowColor[1] * k), (float)(glowColor[2] * k));
            }
            HueSat(r, g, b, out double hue, out double sat);
            if (sat < 0.12) return greys ? ToHex(circle[L * 3] / 255f, circle[L * 3 + 1] / 255f, circle[L * 3 + 2] / 255f) : hex;
            double or = table[L * 3] / 255.0, og = table[L * 3 + 1] / 255.0, ob = table[L * 3 + 2] / 255.0;
            double l = Lum(r, g, b);
            foreach (Band band in bands)
            {
                if (sat >= band.satMin && sat <= band.satMax && hue >= band.hueMin && hue <= band.hueMax && l <= band.lumMax)
                {
                    if (band.keep) { or = r; og = g; ob = b; }
                    else { or = band.lut[L * 3] / 255.0; og = band.lut[L * 3 + 1] / 255.0; ob = band.lut[L * 3 + 2] / 255.0; }
                }
            }
            return ToHex((float)or, (float)og, (float)ob);
        }

        private static readonly Regex Colour = new Regex("#[0-9a-fA-F]{6}");

        /// <summary>Every #rrggbb of a text (a colour track) mapped.</summary>
        public string MapColours(string text, string how, int shell = -1) => Colour.Replace(text, m => MapColour(m.Value, how, shell));

        // -- CRC-32 (which shell a piece of Hanabi takes) --------------------------------

        private static readonly uint[] CrcTable = MakeCrc();

        private static uint[] MakeCrc()
        {
            var t = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                t[n] = c;
            }
            return t;
        }

        public static uint Crc32(string s)
        {
            uint c = 0xFFFFFFFFu;
            foreach (byte b in Encoding.UTF8.GetBytes(s)) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
            return c ^ 0xFFFFFFFFu;
        }

        // -- texels -------------------------------------------------------------------

        /// <summary>A decoded touch tile: RGBA bytes, rows from the top.</summary>
        public class Pixels
        {
            public byte[] data;
            public int w, h;
        }

        private const ushort Inf = 65535;

        /// <summary>Distance from each texel to the nearest texel NOT in the mask (0 for those), inside one frame.</summary>
        private static void Distance(byte[] mask, int w, int x0, int y0, int fw, int fh, ushort[] out_)
        {
            for (int y = 0; y < fh; y++)
            {
                for (int x = 0; x < fw; x++)
                {
                    int i = (y0 + y) * w + x0 + x;
                    int d = mask[i] != 0 ? Inf : 0;
                    if (d != 0)
                    {
                        if (x > 0) d = Math.Min(d, out_[i - 1] + 1);
                        if (y > 0)
                        {
                            d = Math.Min(d, out_[i - w] + 1);
                            if (x > 0) d = Math.Min(d, out_[i - w - 1] + 1);
                            if (x < fw - 1) d = Math.Min(d, out_[i - w + 1] + 1);
                        }
                    }
                    out_[i] = (ushort)Math.Min(d, Inf);
                }
            }
            for (int y = fh - 1; y >= 0; y--)
            {
                for (int x = fw - 1; x >= 0; x--)
                {
                    int i = (y0 + y) * w + x0 + x;
                    int d = out_[i];
                    if (d != 0)
                    {
                        if (x < fw - 1) d = Math.Min(d, out_[i + 1] + 1);
                        if (y < fh - 1)
                        {
                            d = Math.Min(d, out_[i + w] + 1);
                            if (x < fw - 1) d = Math.Min(d, out_[i + w + 1] + 1);
                            if (x > 0) d = Math.Min(d, out_[i + w - 1] + 1);
                        }
                        out_[i] = (ushort)Math.Min(d, Inf);
                    }
                }
            }
        }

        /// <summary>
        /// Recolours an atlas in place: RGBA bytes, rows from the TOP. `role` is body, light or circle; `glow` is a
        /// glow companion; `name` is the PARENT element's name (it picks a shell); `tiles` the touch's decoded tiles
        /// by path (a missing one is skipped). VfxForge/core/recolour.js is the same, line for line.
        /// </summary>
        public void Recolour(byte[] px, int w, int h, int cols, int rows, string role, bool glow, string name, Dictionary<string, Pixels> tiles)
        {
            int n = w * h;
            Shell shell = shells.Count > 0 ? shells[(int)(Crc32(key + "/" + name) % (uint)shells.Count)] : null;
            bool isCircle = role == "circle";
            bool light = glow || role == "light";
            byte[] lut = isCircle ? (shell != null ? shell.circle : circle) : (shell != null ? shell.main : main);
            float alphaMul = light ? 1f : alpha;
            List<Band> useBands = light || isCircle ? null : bands;
            int gr = Round(glowColor[0] * 255), gg = Round(glowColor[1] * 255), gb = Round(glowColor[2] * 255);
            for (int i = 0; i < n; i++)
            {
                int o = i * 4, a = px[o + 3];
                if (a == 0) continue;
                int r = px[o], g = px[o + 1], b = px[o + 2];
                if (light && !glowRamp)
                {
                    px[o] = (byte)gr; px[o + 1] = (byte)gg; px[o + 2] = (byte)gb;
                    px[o + 3] = (byte)Math.Min(255, Round(a * glowGain));
                    continue;
                }
                int L = Round(r * 0.2126 + g * 0.7152 + b * 0.0722);
                byte[] t = lut;
                bool keep = false;
                if (useBands != null && useBands.Count > 0)
                {
                    HueSat(r / 255.0, g / 255.0, b / 255.0, out double hue, out double sat);
                    double l = L / 255.0;
                    foreach (Band band in useBands)
                    {
                        if (sat >= band.satMin && sat <= band.satMax && hue >= band.hueMin && hue <= band.hueMax && l <= band.lumMax)
                        {
                            if (band.keep) keep = true;
                            else { keep = false; t = band.lut; }
                        }
                    }
                }
                if (!keep)
                {
                    int k = L * 3;
                    px[o] = t[k]; px[o + 1] = t[k + 1]; px[o + 2] = t[k + 2];
                }
                if (alphaMul != 1f) px[o + 3] = (byte)Math.Min(255, Round(a * alphaMul));
            }
            if (light) return;
            List<Touch> layers = isCircle ? null : touch;
            if (rim == null && (layers == null || layers.Count == 0)) return;

            cols = Math.Max(1, cols);
            rows = Math.Max(1, rows);
            int fw = w / cols, fh = h / rows;
            double s = Math.Max(1.0, Math.Sqrt(fw * (double)fh) / 100.0);
            var mask = new byte[n];
            var inside = new ushort[n];
            ushort[] outside = null;
            for (int i = 0; i < n; i++) mask[i] = px[i * 4 + 3] > 89 ? (byte)1 : (byte)0;
            var frames = new List<int[]>();
            for (int fy = 0; fy < rows; fy++)
                for (int fx = 0; fx < cols; fx++)
                    frames.Add(new[] { fx * fw, fy * fh, fy * cols + fx });
            foreach (int[] f in frames) Distance(mask, w, f[0], f[1], fw, fh, inside);

            if (rim != null)
            {
                int wd = Math.Max(1, Round(rim.width * s)), fd = Math.Max(1, Round(rim.fade * s));
                int cr = Round(rim.color[0] * 255), cg = Round(rim.color[1] * 255), cb = Round(rim.color[2] * 255);
                for (int i = 0; i < n; i++)
                {
                    if (mask[i] == 0) continue;
                    int d = inside[i], o = i * 4;
                    if (d <= wd) { px[o] = (byte)cr; px[o + 1] = (byte)cg; px[o + 2] = (byte)cb; }
                    else if (d <= wd + fd)
                        for (int j = 0; j < 3; j++) px[o + j] = (byte)Round(px[o + j] * 0.45 + rim.inner[j] * 255 * 0.55);
                }
            }
            if (layers == null) return;

            foreach (Touch layer in layers)
            {
                double reach = layer.reach * s;
                if (layer.kind == "edgeLight")
                {
                    for (int i = 0; i < n; i++)
                    {
                        if (mask[i] == 0 || inside[i] > reach) continue;
                        int o = i * 4;
                        for (int j = 0; j < 3; j++) px[o + j] = (byte)Round(px[o + j] * (1 - layer.amount) + 255 * layer.amount);
                    }
                }
                else if (layer.kind == "tile")
                {
                    if (tiles == null || !tiles.TryGetValue(layer.tile, out Pixels tile) || tile == null) continue;
                    string region = layer.region;
                    if ((region == "around" || region == "all") && outside == null)
                    {
                        outside = new ushort[n];
                        var inv = new byte[n];
                        for (int i = 0; i < n; i++) inv[i] = mask[i] != 0 ? (byte)0 : (byte)1;
                        foreach (int[] f in frames) Distance(inv, w, f[0], f[1], fw, fh, outside);
                    }
                    bool atlas = layer.space == "atlas";
                    foreach (int[] f in frames)
                    {
                        int x0 = f[0], y0 = f[1], ox = atlas ? f[2] * 97 : 0, oy = atlas ? f[2] * 61 : 0;
                        for (int y = 0; y < fh; y++)
                        {
                            int ty = (((int)Math.Floor(y / s) + oy) % tile.h + tile.h) % tile.h;
                            for (int x = 0; x < fw; x++)
                            {
                                int i = (y0 + y) * w + x0 + x;
                                bool m = mask[i] != 0;
                                bool ok = region == "inside" ? m
                                    : region == "inner" ? m && inside[i] > reach
                                    : region == "edge" ? m && inside[i] <= reach
                                    : region == "around" ? !m && outside[i] <= reach
                                    : m || outside[i] <= reach;
                                if (!ok) continue;
                                int tx = (((int)Math.Floor(x / s) + ox) % tile.w + tile.w) % tile.w;
                                int q = (ty * tile.w + tx) * 4, o = i * 4;
                                if (layer.mode == "mul")
                                {
                                    double f2 = tile.data[q] / 127.5;
                                    for (int j = 0; j < 3; j++) px[o + j] = (byte)Math.Min(255, Round(px[o + j] * f2));
                                }
                                else
                                {
                                    double ta = tile.data[q + 3] / 255.0;
                                    if (ta <= 0) continue;
                                    for (int j = 0; j < 3; j++) px[o + j] = (byte)Round(px[o + j] * (1 - ta) + tile.data[q + j] * ta);
                                    px[o + 3] = Math.Max(px[o + 3], tile.data[q + 3]);
                                }
                            }
                        }
                    }
                }
                else if (layer.kind == "band")
                {
                    foreach (int[] f in frames)
                    {
                        int x0 = f[0], y0 = f[1], xa = fw, xb = -1, ya = fh, yb = -1;
                        for (int y = 0; y < fh; y++)
                            for (int x = 0; x < fw; x++)
                            {
                                if (mask[(y0 + y) * w + x0 + x] == 0) continue;
                                if (x < xa) xa = x;
                                if (x > xb) xb = x;
                                if (y < ya) ya = y;
                                if (y > yb) yb = y;
                            }
                        if (xb < 0) continue;
                        double span = Math.Max(1, (xb - xa) + (yb - ya));
                        for (int y = ya; y <= yb; y++)
                            for (int x = xa; x <= xb; x++)
                            {
                                int i = (y0 + y) * w + x0 + x;
                                if (mask[i] == 0) continue;
                                double sv = ((x - xa) + (y - ya)) / span, along = ((x - xa) - (y - ya)) / span;
                                double v = 0;
                                foreach (float[] bnd in layer.bands)
                                {
                                    double z = (sv - bnd[0]) / bnd[1];
                                    v += bnd[2] * Math.Exp(-(z * z));
                                }
                                if (v < 0.004) continue;
                                RampAt(layer.ramp, Math.Min(1, Math.Max(0, along * 0.5 + 0.5)), out double cr, out double cg, out double cb);
                                int o = i * 4;
                                px[o] = (byte)Math.Min(255, Round(px[o] + cr * 255 * v));
                                px[o + 1] = (byte)Math.Min(255, Round(px[o + 1] + cg * 255 * v));
                                px[o + 2] = (byte)Math.Min(255, Round(px[o + 2] + cb * 255 * v));
                            }
                    }
                }
                else if (layer.kind == "prism")
                {
                    int k = Math.Max(1, Round(layer.reach * s));
                    var src = (byte[])px.Clone();
                    foreach (int[] f in frames)
                        for (int y = 0; y < fh; y++)
                            for (int x = 0; x < fw; x++)
                            {
                                int i = (f[1] + y) * w + f[0] + x, o = i * 4;
                                int xr = x + k < fw ? i + k : -1, xbl = x - k >= 0 ? i - k : -1;
                                double a0 = src[o + 3] / 255.0, ar = xr >= 0 ? src[xr * 4 + 3] / 255.0 : 0, ab = xbl >= 0 ? src[xbl * 4 + 3] / 255.0 : 0;
                                double a2 = Math.Max(a0, Math.Max(ar, ab));
                                if (a2 <= 0) continue;
                                px[o] = (byte)Math.Min(255, Round((xr >= 0 ? src[xr * 4] * ar : 0) / a2));
                                px[o + 1] = (byte)Math.Min(255, Round(src[o + 1] * a0 / a2));
                                px[o + 2] = (byte)Math.Min(255, Round((xbl >= 0 ? src[xbl * 4 + 2] * ab : 0) / a2));
                                px[o + 3] = (byte)Round(a2 * 255);
                            }
                }
                else if (layer.kind == "soft")
                {
                    int r = Math.Max(1, Round(layer.reach * s));
                    var a = new float[n];
                    var tmp = new float[n];
                    for (int i = 0; i < n; i++) a[i] = px[i * 4 + 3];
                    foreach (int[] f in frames)
                    {
                        int x0 = f[0], y0 = f[1];
                        for (int y = 0; y < fh; y++)
                            for (int x = 0; x < fw; x++)
                            {
                                double sum = 0;
                                int cnt = 0;
                                for (int d = -r; d <= r; d++)
                                {
                                    int xx = x + d;
                                    if (xx >= 0 && xx < fw) { sum += a[(y0 + y) * w + x0 + xx]; cnt++; }
                                }
                                tmp[(y0 + y) * w + x0 + x] = (float)(sum / cnt);
                            }
                        for (int y = 0; y < fh; y++)
                            for (int x = 0; x < fw; x++)
                            {
                                double sum = 0;
                                int cnt = 0;
                                for (int d = -r; d <= r; d++)
                                {
                                    int yy = y + d;
                                    if (yy >= 0 && yy < fh) { sum += tmp[(y0 + yy) * w + x0 + x]; cnt++; }
                                }
                                px[((y0 + y) * w + x0 + x) * 4 + 3] = (byte)Round(sum / cnt);
                            }
                    }
                }
            }
        }
    }
}
