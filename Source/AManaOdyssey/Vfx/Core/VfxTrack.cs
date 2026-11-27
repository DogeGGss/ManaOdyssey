// Keyframe tracks. TWIN OF AManaOdyssey-Dev/VfxForge/core/track.js
//
// A track is written as one string in the Def XML:
//
//   <opacity>0.8</opacity>                              constant
//   <scale>0:0.4 outExpo, 0.25:1.6</scale>              time:value ease, ...
//   <position>0:(0,0) outCubic, 0.5:(1.5,2)</position>  vec2
//   <color>0:#fff1a8, 0.3:#ff6a1a inQuad, 0.8:#c2261b00</color>
//
// The ease on a key shapes the segment that LEAVES it (After Effects' outgoing
// interpolation). Before the first key and after the last the value holds.
// A scalar given to a vec2 track fills both components (uniform scale).
// Colours are #rrggbb or #rrggbbaa and interpolate channel by channel in the
// stored (gamma) space, which is the space the game blends in.

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace ManaOdyssey.Vfx.Core
{
    public sealed class VfxTrack
    {
        /// <summary>1 scalar, 2 vec2, 4 colour.</summary>
        public int dim;
        public int n;
        public double[] t;
        /// <summary>Key values, dim numbers per key, key after key.</summary>
        public double[] v;
        public VfxEaseCurve[] e;

        /// <summary>Splits on commas that are not inside parentheses.</summary>
        public static List<string> SplitTop(string s, char sep = ',')
        {
            var parts = new List<string>();
            int depth = 0, start = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (ch == '(') depth++;
                else if (ch == ')') depth--;
                else if (ch == sep && depth == 0) { parts.Add(s.Substring(start, i - start)); start = i + 1; }
            }
            parts.Add(s.Substring(start));
            return parts;
        }

        // Plain decimals only, so both runtimes accept exactly the same spellings
        // (JS would otherwise take "0x10" and "Infinity", C# would not).
        static readonly Regex NumberPattern = new Regex(
            "^[+-]?([0-9]+\\.?[0-9]*|\\.[0-9]+)([eE][+-]?[0-9]+)?\\z", RegexOptions.CultureInvariant);

        internal static double Num(string s, string what)
        {
            string t = VfxJs.Trim(s);
            if (!NumberPattern.IsMatch(t)) throw new VfxParseException("bad number \"" + s + "\" in " + what);
            return VfxJs.Number(t);
        }

        static readonly Regex ColorPattern = new Regex(
            "^#([0-9a-fA-F]{6}|[0-9a-fA-F]{8})\\z", RegexOptions.CultureInvariant);

        static int Hex(char c)
        {
            if (c <= '9') return c - '0';
            return (c <= 'F' ? c - 'A' : c - 'a') + 10;
        }

        static double Channel(string h, int at)
        {
            return (Hex(h[at]) * 16 + Hex(h[at + 1])) / 255.0;
        }

        /// <summary>#rrggbb, #rrggbbaa or "white", as r, g, b, a in 0..1.</summary>
        public static double[] ParseColor(string s)
        {
            string h = VfxJs.Trim(s);
            if (h == "white") return new double[] { 1, 1, 1, 1 };
            if (!ColorPattern.IsMatch(h))
                throw new VfxParseException("bad colour \"" + s + "\" (want #rrggbb or #rrggbbaa)");
            return new[] { Channel(h, 1), Channel(h, 3), Channel(h, 5), h.Length == 9 ? Channel(h, 7) : 1 };
        }

        static readonly Regex Vec2Pattern = new Regex(
            "^\\(" + VfxJs.Ws + "*([^,]+)," + VfxJs.Ws + "*([^)]+)\\)\\z", RegexOptions.CultureInvariant);

        /// <summary>"(x,y)".</summary>
        public static double[] ParseVec2(string s)
        {
            string t = VfxJs.Trim(s);
            Match m = Vec2Pattern.Match(t);
            if (!m.Success) throw new VfxParseException("bad vector \"" + s + "\" (want (x,y))");
            return new[] { Num(m.Groups[1].Value, s), Num(m.Groups[2].Value, s) };
        }

        /// <summary>"a~b" or a single number (a = b).</summary>
        public static double[] ParseRange(string s)
        {
            string[] parts = s.Split('~');
            if (parts.Length == 1) { double v = Num(parts[0], s); return new[] { v, v }; }
            if (parts.Length != 2) throw new VfxParseException("bad range \"" + s + "\" (want a~b)");
            return new[] { Num(parts[0], s), Num(parts[1], s) };
        }

        public static bool ParseBool(string s)
        {
            string t = VfxJs.Trim(s).ToLowerInvariant();
            if (t == "true") return true;
            if (t == "false") return false;
            throw new VfxParseException("bad bool \"" + s + "\"");
        }

        // Reads one value of the track's dimension from the front of `s`.
        // Returns its components, and what follows it in `rest`.
        static double[] ReadValue(string s, int dim, string whole, out string rest)
        {
            string t = VfxJs.Trim(s);
            if (t.Length > 0 && t[0] == '(')
            {
                int close = t.IndexOf(')');
                if (close < 0) throw new VfxParseException("unclosed ( in \"" + whole + "\"");
                double[] vec = ParseVec2(t.Substring(0, close + 1));
                if (dim != 2)
                    throw new VfxParseException("vector value in a " + (dim == 1 ? "scalar" : "colour") + " track: \"" + whole + "\"");
                rest = t.Substring(close + 1);
                return vec;
            }
            int sp = -1;
            for (int i = 0; i < t.Length; i++) if (VfxJs.IsWhite(t[i])) { sp = i; break; }
            string head = sp < 0 ? t : t.Substring(0, sp);
            rest = sp < 0 ? "" : t.Substring(sp);
            if ((head.Length > 0 && head[0] == '#') || head == "white")
            {
                if (dim != 4) throw new VfxParseException("colour value in a non-colour track: \"" + whole + "\"");
                return ParseColor(head);
            }
            double v = Num(head, whole);
            if (dim == 4) throw new VfxParseException("number in a colour track: \"" + whole + "\"");
            return dim == 2 ? new[] { v, v } : new[] { v };
        }

        /// <summary>dim: 1 scalar, 2 vec2, 4 colour.</summary>
        public static VfxTrack Parse(string str, int dim)
        {
            string s = VfxJs.Trim(str);
            if (s == "") throw new VfxParseException("empty track");
            List<string> items = SplitTop(s);
            var times = new List<double>();
            var values = new List<double>();
            var eases = new List<VfxEaseCurve>();
            string rest;

            if (items.Count == 1 && s.IndexOf(':') < 0)
            {
                double[] v = ReadValue(s, dim, str, out rest);
                if (VfxJs.Trim(rest) != "")
                    throw new VfxParseException("unexpected \"" + VfxJs.Trim(rest) + "\" after constant in \"" + str + "\"");
                times.Add(0); values.AddRange(v); eases.Add(VfxEase.Parse("linear"));
            }
            else
            {
                foreach (string item in items)
                {
                    int colon = item.IndexOf(':');
                    if (colon < 0)
                        throw new VfxParseException("key \"" + VfxJs.Trim(item) + "\" has no time (want time:value) in \"" + str + "\"");
                    double time = Num(item.Substring(0, colon), str);
                    double[] v = ReadValue(item.Substring(colon + 1), dim, str, out rest);
                    if (times.Count > 0 && time < times[times.Count - 1])
                        throw new VfxParseException("key times go backwards in \"" + str + "\"");
                    times.Add(time); values.AddRange(v); eases.Add(VfxEase.Parse(VfxJs.Trim(rest)));
                }
            }

            var track = new VfxTrack();
            track.dim = dim;
            track.n = times.Count;
            track.t = times.ToArray();
            track.v = values.ToArray();
            track.e = eases.ToArray();
            return track;
        }

        public static VfxTrack Const(params double[] values)
        {
            var track = new VfxTrack();
            track.dim = values.Length;
            track.n = 1;
            track.t = new double[] { 0 };
            track.v = (double[])values.Clone();
            track.e = new[] { VfxEase.Parse("linear") };
            return track;
        }

        // The key whose value holds at `time`, or -1 when `time` falls inside a
        // segment; then `i` is the key the segment leaves and `k` how far along
        // it the ease has brought the value.
        int Locate(double time, out int i, out double k)
        {
            i = 0; k = 0;
            if (n == 1 || time <= t[0]) return 0;
            if (time >= t[n - 1]) return n - 1;
            while (i < n - 2 && time >= t[i + 1]) i++;
            double t0 = t[i], t1 = t[i + 1];
            double span = t1 - t0;
            double u = span > 0 ? (time - t0) / span : 1;
            k = VfxEase.Apply(ref e[i], u);
            return -1;
        }

        /// <summary>Writes the track's value at `time` into o[0..dim-1].</summary>
        public void Eval(double time, double[] o)
        {
            int i;
            double k;
            int held = Locate(time, out i, out k);
            if (held >= 0)
            {
                int at = held * dim;
                for (int c = 0; c < dim; c++) o[c] = v[at + c];
                return;
            }
            int a = i * dim, b = a + dim;
            for (int c = 0; c < dim; c++) o[c] = v[a + c] + (v[b + c] - v[a + c]) * k;
        }

        /// <summary>
        /// Like Eval, but the keys are joined by one smooth curve instead of
        /// straight segments: a Catmull-Rom spline, which passes through every key and
        /// leaves each one in the direction of its neighbours (After Effects' "auto
        /// bezier" spatial interpolation). The ease still decides how far along a
        /// segment the value is; the spline decides where that is. With fewer than
        /// three keys there is nothing to curve and this is Eval.
        /// </summary>
        public void EvalSmooth(double time, double[] o)
        {
            int i;
            double k;
            if (n < 3 || Locate(time, out i, out k) >= 0) { Eval(time, o); return; }
            double k2 = k * k, k3 = k2 * k;
            int p0 = (i > 0 ? i - 1 : 0) * dim, p1 = i * dim, p2 = (i + 1) * dim;
            int p3 = (i + 2 < n ? i + 2 : n - 1) * dim;
            for (int c = 0; c < dim; c++)
            {
                o[c] = 0.5 * (2 * v[p1 + c] + (v[p2 + c] - v[p0 + c]) * k
                    + (2 * v[p0 + c] - 5 * v[p1 + c] + 4 * v[p2 + c] - v[p3 + c]) * k2
                    + (3 * v[p1 + c] - v[p0 + c] - 3 * v[p2 + c] + v[p3 + c]) * k3);
            }
        }

        /// <summary>The first component of the track's value at `time`.</summary>
        public double EvalScalar(double time)
        {
            int i;
            double k;
            int held = Locate(time, out i, out k);
            if (held >= 0) return v[held * dim];
            int a = i * dim, b = a + dim;
            return v[a] + (v[b] - v[a]) * k;
        }
    }
}
