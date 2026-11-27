// Easing. TWIN OF AManaOdyssey-Dev/VfxForge/core/ease.js
//
// Every curve is a pure function of u in [0,1]. Nothing here integrates state,
// which is what lets the studio scrub to any frame and lets the game draw the
// same frame it would have reached by playing.
//
// An ease token sits on a keyframe and shapes the segment LEAVING that key:
//   linear | hold | <preset> | bez(x1,y1,x2,y2) | spring(cycles) | outElastic | outBounce
// The presets are cubic-bezier control points, the same four numbers After
// Effects' graph editor and CSS use, so a curve tuned in either carries over.

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace ManaOdyssey.Vfx.Core
{
    /// <summary>
    /// One parsed ease token: its kind (VfxEase.Linear ...) and parameters.
    /// A bezier keeps its control points in a..d, a spring its cycles in a.
    /// The zero value is linear.
    /// </summary>
    public struct VfxEaseCurve
    {
        public int k;
        public double a, b, c, d;
    }

    public static class VfxEase
    {
        public const int Linear = 0;
        public const int Hold = 1;
        public const int Bezier = 2;
        public const int Spring = 3;
        public const int Elastic = 4;
        public const int Bounce = 5;

        public static readonly Dictionary<string, double[]> Presets = new Dictionary<string, double[]>
        {
            // After Effects' three "easy ease" buttons, at their default 33% influence.
            { "easyEase", new[] { 0.333, 0, 0.667, 1 } },
            { "easyEaseIn", new[] { 0, 0, 0.667, 1 } },
            { "easyEaseOut", new[] { 0.333, 0, 1, 1 } },

            { "inSine", new[] { 0.12, 0, 0.39, 0 } }, { "outSine", new[] { 0.61, 1, 0.88, 1 } }, { "inOutSine", new[] { 0.37, 0, 0.63, 1 } },
            { "inQuad", new[] { 0.11, 0, 0.5, 0 } }, { "outQuad", new[] { 0.5, 1, 0.89, 1 } }, { "inOutQuad", new[] { 0.45, 0, 0.55, 1 } },
            { "inCubic", new[] { 0.32, 0, 0.67, 0 } }, { "outCubic", new[] { 0.33, 1, 0.68, 1 } }, { "inOutCubic", new[] { 0.65, 0, 0.35, 1 } },
            { "inQuart", new[] { 0.5, 0, 0.75, 0 } }, { "outQuart", new[] { 0.25, 1, 0.5, 1 } }, { "inOutQuart", new[] { 0.76, 0, 0.24, 1 } },
            { "inQuint", new[] { 0.64, 0, 0.78, 0 } }, { "outQuint", new[] { 0.22, 1, 0.36, 1 } }, { "inOutQuint", new[] { 0.83, 0, 0.17, 1 } },
            { "inExpo", new[] { 0.7, 0, 0.84, 0 } }, { "outExpo", new[] { 0.16, 1, 0.3, 1 } }, { "inOutExpo", new[] { 0.87, 0, 0.13, 1 } },
            { "inCirc", new[] { 0.55, 0, 1, 0.45 } }, { "outCirc", new[] { 0, 0.55, 0.45, 1 } }, { "inOutCirc", new[] { 0.85, 0, 0.15, 1 } },
            { "inBack", new[] { 0.36, 0, 0.66, -0.56 } }, { "outBack", new[] { 0.34, 1.56, 0.64, 1 } }, { "inOutBack", new[] { 0.68, -0.6, 0.32, 1.6 } },

            // House curves. `snap` arrives almost at once and settles; `anticipate`
            // dips back before it goes; `overshoot` is a stronger outBack for impacts.
            { "snap", new[] { 0.05, 0.9, 0.1, 1 } },
            { "anticipate", new[] { 0.4, -0.35, 0.2, 1 } },
            { "overshoot", new[] { 0.2, 1.9, 0.4, 1 } },
        };

        const string S = VfxJs.Ws;
        static readonly Regex BezPattern = new Regex(
            "^bez\\(" + S + "*([^,]+)," + S + "*([^,]+)," + S + "*([^,]+)," + S + "*([^)]+)\\)\\z",
            RegexOptions.CultureInvariant);
        static readonly Regex SpringPattern = new Regex(
            "^spring(?:\\(" + S + "*([^)]*)\\))?\\z", RegexOptions.CultureInvariant);

        static VfxEaseCurve Make(int k, double a, double b, double c, double d)
        {
            VfxEaseCurve e;
            e.k = k; e.a = a; e.b = b; e.c = c; e.d = d;
            return e;
        }

        public static VfxEaseCurve Parse(string token)
        {
            if (string.IsNullOrEmpty(token)) return default(VfxEaseCurve);
            string s = VfxJs.Trim(token);
            if (s == "" || s == "linear") return default(VfxEaseCurve);
            if (s == "hold") return Make(Hold, 0, 0, 0, 0);
            if (s == "outElastic") return Make(Elastic, 0, 0, 0, 0);
            if (s == "outBounce") return Make(Bounce, 0, 0, 0, 0);
            Match m = BezPattern.Match(s);
            if (m.Success)
            {
                double a = VfxJs.ParseFloat(m.Groups[1].Value), b = VfxJs.ParseFloat(m.Groups[2].Value);
                double c = VfxJs.ParseFloat(m.Groups[3].Value), d = VfxJs.ParseFloat(m.Groups[4].Value);
                if (double.IsNaN(a) || double.IsNaN(b) || double.IsNaN(c) || double.IsNaN(d))
                    throw new VfxParseException("bad ease \"" + token + "\"");
                return Make(Bezier, a, b, c, d);
            }
            m = SpringPattern.Match(s);
            if (m.Success)
            {
                string arg = m.Groups[1].Value;
                double cycles = arg != "" ? VfxJs.ParseFloat(arg) : 1.5;
                if (double.IsNaN(cycles)) throw new VfxParseException("bad ease \"" + token + "\"");
                return Make(Spring, cycles, 0, 0, 0);
            }
            double[] p;
            if (Presets.TryGetValue(s, out p)) return Make(Bezier, p[0], p[1], p[2], p[3]);
            throw new VfxParseException("unknown ease \"" + token + "\"");
        }

        // Cubic bezier through (0,0) (x1,y1) (x2,y2) (1,1), solved for y at a given x.
        // Newton first, bisection if the slope collapses. Iteration counts are fixed
        // so both runtimes walk the same path to the same answer.
        public static double CubicBezier(double x1, double y1, double x2, double y2, double x)
        {
            double cx = 3 * x1, bx = 3 * (x2 - x1) - cx, ax = 1 - cx - bx;
            double cy = 3 * y1, by = 3 * (y2 - y1) - cy, ay = 1 - cy - by;
            double t = x;
            bool solved = false;
            for (int i = 0; i < 8; i++)
            {
                double err = ((ax * t + bx) * t + cx) * t - x;
                if (Math.Abs(err) < 1e-7) { solved = true; break; }
                double slope = (3 * ax * t + 2 * bx) * t + cx;
                if (Math.Abs(slope) < 1e-7) break;
                t -= err / slope;
            }
            if (!solved)
            {
                double lo = 0, hi = 1;
                t = x;
                for (int i = 0; i < 40; i++)
                {
                    double v = ((ax * t + bx) * t + cx) * t;
                    if (Math.Abs(v - x) < 1e-7) break;
                    if (x > v) lo = t; else hi = t;
                    t = (hi - lo) * 0.5 + lo;
                }
            }
            return ((ay * t + by) * t + cy) * t;
        }

        /// <summary>Shapes u (0..1) by an ease. The result may leave 0..1 (back, spring, elastic).</summary>
        public static double Apply(ref VfxEaseCurve e, double u)
        {
            if (u <= 0) return 0;
            if (u >= 1) return 1;
            switch (e.k)
            {
                case Linear: return u;
                case Hold: return 0;
                case Bezier: return CubicBezier(e.a, e.b, e.c, e.d, u);
                case Spring:
                {
                    // Underdamped spring released at 0 toward 1, e.a full oscillations
                    // across the segment, decayed to 0.1% by the end.
                    const double decay = 6.907755278982137;
                    double w = 6.283185307179586 * e.a;
                    if (w < 1e-6) return 1 - Math.Exp(-decay * u);
                    return 1 - Math.Exp(-decay * u) * (Math.Cos(w * u) + (decay / w) * Math.Sin(w * u));
                }
                case Elastic:
                    return Math.Pow(2, -10 * u) * Math.Sin((u * 10 - 0.75) * 2.0943951023931953) + 1;
                case Bounce:
                {
                    const double n = 7.5625, d = 2.75;
                    if (u < 1 / d) return n * u * u;
                    if (u < 2 / d) { double v = u - 1.5 / d; return n * v * v + 0.75; }
                    if (u < 2.5 / d) { double v = u - 2.25 / d; return n * v * v + 0.9375; }
                    double w = u - 2.625 / d;
                    return n * w * w + 0.984375;
                }
                default: return u;
            }
        }
    }
}
