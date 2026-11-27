// The JavaScript built-ins the twins lean on, spelled out.
// NO JS TWIN: this is what AManaOdyssey-Dev/VfxForge/core/*.js gets from its
// runtime for free.
//
// The two evaluators have to read a string and round a number the same way,
// and the .NET spellings of these differ at the edges: Trim() and \s have
// their own whitespace sets, \d takes any Unicode digit, double.Parse is not
// always correctly rounded, throws where Number() gives Infinity and drops
// the sign of "-0", Math.Min leaves -0 and NaN to the runtime. One definition
// of each here, the same on the .NET Framework and on Unity's Mono.

using System;
using System.Globalization;

namespace ManaOdyssey.Vfx.Core
{
    internal static class VfxJs
    {
        /// <summary>What \s means in a JS pattern, as a regex class (.NET's own \s is a different set).</summary>
        public const string Ws = "[\\t\\n\\v\\f\\r \\u00a0\\u1680\\u2000-\\u200a\\u2028\\u2029\\u202f\\u205f\\u3000\\ufeff]";

        /// <summary>ECMAScript WhiteSpace or LineTerminator: what trim() strips.</summary>
        public static bool IsWhite(char c)
        {
            if (c == ' ' || (c >= 0x09 && c <= 0x0D)) return true;
            if (c < 0xA0) return false;
            return c == 0xA0 || c == 0x1680 || (c >= 0x2000 && c <= 0x200A)
                || c == 0x2028 || c == 0x2029 || c == 0x202F || c == 0x205F
                || c == 0x3000 || c == 0xFEFF;
        }

        /// <summary>String.prototype.trim.</summary>
        public static string Trim(string s)
        {
            int a = 0, b = s.Length;
            while (a < b && IsWhite(s[a])) a++;
            while (b > a && IsWhite(s[b - 1])) b--;
            return a == 0 && b == s.Length ? s : s.Substring(a, b - a);
        }

        static bool IsDigit(char c) { return c >= '0' && c <= '9'; }

        static readonly double[] Pow10 =
        {
            1e0, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9, 1e10, 1e11,
            1e12, 1e13, 1e14, 1e15, 1e16, 1e17, 1e18, 1e19, 1e20, 1e21, 1e22,
        };

        /// <summary>
        /// Number(t) for a plain decimal the caller has already validated.
        ///
        /// JS rounds a decimal to the nearest double, always. double.Parse does
        /// not on every runtime: the .NET Framework's lands one unit in the last
        /// place away for about one decimal in two thousand, short ones included
        /// ("0.40378"). So the spellings a Def uses are converted here, exactly:
        /// up to 15 significant digits are an integer below 2^53, a power of ten
        /// up to 10^22 is a double as well, and one multiply or divide between
        /// two exact doubles rounds once, correctly, wherever it runs.
        ///
        /// Anything longer goes to double.Parse, with the two other places it
        /// parts from JS put back: a value too large is Infinity, not an
        /// exception, and "-0" keeps its sign.
        /// </summary>
        public static double Number(string t)
        {
            int n = t.Length, i = 0;
            bool negative = false;
            if (i < n && (t[i] == '+' || t[i] == '-')) { negative = t[i] == '-'; i++; }

            long w = 0;
            int digits = 0, fraction = 0, exponent = 0;
            bool dot = false, exact = true;
            for (; i < n; i++)
            {
                char c = t[i];
                if (c == '.') { dot = true; continue; }
                if (!IsDigit(c)) break;
                if (dot) fraction++;
                if (c == '0' && digits == 0) continue;
                if (digits == 15) { exact = false; break; }
                w = w * 10 + (c - '0');
                digits++;
            }
            if (exact && i < n && (t[i] == 'e' || t[i] == 'E'))
            {
                i++;
                bool down = false;
                if (i < n && (t[i] == '+' || t[i] == '-')) { down = t[i] == '-'; i++; }
                int from = i;
                for (; i < n && IsDigit(t[i]); i++) exponent = exponent * 10 + (t[i] - '0');
                exact = i - from <= 4;
                if (down) exponent = -exponent;
            }
            if (exact && i == n)
            {
                if (w == 0) return negative ? -0.0 : 0.0;
                int q = exponent - fraction;
                if (q >= -22 && q <= 22)
                {
                    double exactValue = q < 0 ? w / Pow10[-q] : w * Pow10[q];
                    return negative ? -exactValue : exactValue;
                }
            }

            double v;
            try
            {
                v = double.Parse(t, NumberStyles.Float, CultureInfo.InvariantCulture);
            }
            catch (OverflowException)
            {
                return negative ? double.NegativeInfinity : double.PositiveInfinity;
            }
            if (v == 0 && negative) return -0.0;
            return v;
        }

        /// <summary>
        /// parseFloat: leading whitespace skipped, then the longest prefix that
        /// reads as a decimal (or Infinity), whatever follows it. NaN when
        /// there is no such prefix.
        /// </summary>
        public static double ParseFloat(string s)
        {
            int n = s.Length, i = 0;
            while (i < n && IsWhite(s[i])) i++;
            int start = i;
            if (i < n && (s[i] == '+' || s[i] == '-')) i++;
            if (n - i >= 8 && string.CompareOrdinal(s, i, "Infinity", 0, 8) == 0)
                return s[start] == '-' ? double.NegativeInfinity : double.PositiveInfinity;

            int digits = 0;
            while (i < n && IsDigit(s[i])) { i++; digits++; }
            if (i < n && s[i] == '.')
            {
                int k = i + 1, fraction = 0;
                while (k < n && IsDigit(s[k])) { k++; fraction++; }
                // "1." and ".5" are numbers, "." alone is not.
                if (digits + fraction > 0) { i = k; digits += fraction; }
            }
            if (digits == 0) return double.NaN;
            if (i < n && (s[i] == 'e' || s[i] == 'E'))
            {
                int k = i + 1;
                if (k < n && (s[k] == '+' || s[k] == '-')) k++;
                int first = k;
                while (k < n && IsDigit(s[k])) k++;
                if (k > first) i = k;
            }
            return Number(s.Substring(start, i - start));
        }

        /// <summary>ToUint32, the conversion behind `x >>> 0`.</summary>
        public static uint ToUint32(double v)
        {
            if (v >= 0 && v < 4294967296.0) return (uint)v;
            if (double.IsNaN(v) || double.IsInfinity(v)) return 0;
            double m = Math.Truncate(v) % 4294967296.0;
            if (m < 0) m += 4294967296.0;
            return (uint)m;
        }

        /// <summary>ToInt32, the conversion behind `x | 0`.</summary>
        public static int ToInt32(double v)
        {
            return unchecked((int)ToUint32(v));
        }

        /// <summary>Math.min: NaN if either side is NaN, and -0 is below +0.</summary>
        public static double Min(double a, double b)
        {
            if (a < b) return a;
            if (b < a) return b;
            if (double.IsNaN(a)) return a;
            if (double.IsNaN(b)) return b;
            return a == 0 && 1 / a < 0 ? a : b;
        }

        /// <summary>Math.max: NaN if either side is NaN, and +0 is above -0.</summary>
        public static double Max(double a, double b)
        {
            if (a > b) return a;
            if (b > a) return b;
            if (double.IsNaN(a)) return a;
            if (double.IsNaN(b)) return b;
            return a == 0 && 1 / a > 0 ? a : b;
        }

        /// <summary>
        /// Math.atan2. Two infinities are a diagonal in JS (and in C); the .NET
        /// Framework answers NaN for them.
        /// </summary>
        public static double Atan2(double y, double x)
        {
            if (double.IsInfinity(y) && double.IsInfinity(x))
                return (y > 0 ? 1 : -1) * (x > 0 ? 0.7853981633974483 : 2.356194490192345);
            return Math.Atan2(y, x);
        }

        /// <summary>A number inside an error message.</summary>
        public static string Str(double v)
        {
            return v.ToString("R", CultureInfo.InvariantCulture);
        }

        public static string Str(int v)
        {
            return v.ToString(CultureInfo.InvariantCulture);
        }
    }
}
