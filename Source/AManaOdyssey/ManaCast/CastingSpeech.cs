using System;
using ManaOdyssey.Core;
using ManaOdyssey.Hud;
using UnityEngine;
using Verse;

namespace ManaOdyssey
{
    /// <summary>
    /// THE CASTING SPEECH (2026-11-13): a mage calls the spell as they cast it, "Fire Magic: Fireball!", over their head.
    /// The call's words rise into place one after another, spread evenly over the cast; the name's are stamped in, the last
    /// as the circle lets go, when the name flashes white, glows in the affinity's colour and jolts; it stays, then rises
    /// and fades. Every mage who casts in a circle says it, enemies too (the user: "Yes"); a spirit's throw and an echo say
    /// nothing. TWIN of VfxForge/studio/speech.js, where look and pacing were agreed with the user: CHANGE BOTH.
    /// Game time throughout, as the cast itself: paused, it waits.
    /// </summary>
    public sealed class CastingSpeech
    {
        // Seconds (speech.js): a call word rises over Rise from RiseEm of its size under its place, a name word pops in
        // over Pop, the name flashes over Flash after the release and stays Hold, then everything rises and fades over Fade.
        private const float Rise = 0.5f, RiseEm = 0.6f, Pop = 0.16f, Flash = 0.45f, Hold = 1.4f, Fade = 0.35f;
        // Logical pixels, as the game's labels: a fixed size on screen, over the head (cells above the pawn's middle).
        private const float CallPx = 15f, NamePx = 28f, Head = 0.95f;
        private static readonly Color Cream = new Color32(243, 233, 210, 255), Outline = new Color(6 / 255f, 8 / 255f, 20 / 255f, 0.92f);
        // The outline (and the name's glow) as copies of the text set round it: four, on the diagonals, for lightness (a word
        // drawn once is one draw a letter, and a fight can have several mages speaking at once).
        private static readonly Vector2[] Ring =
        {
            new Vector2(1.2f, 1.2f), new Vector2(-1.2f, 1.2f), new Vector2(1.2f, -1.2f), new Vector2(-1.2f, -1.2f),
        };
        // The rise's smooth ease-out (speech.js: cubicBezier(0.22, 1, 0.36, 1)).
        private static readonly Func<float, float> Ease = CubicBezier(0.22f, 1f, 0.36f, 1f);

        private readonly SpellRun run;
        private readonly string[] words;    // the call's, then the name's in UPPERCASE
        private readonly int callCount;
        private readonly Color colour;
        private float[] widths;             // measured when first drawn (measuring belongs to the GUI)
        private float callGap, nameGap;
        private int stopTick = -1;          // an interrupted cast: when its words began to go

        public CastingSpeech(SpellRun run)
        {
            this.run = run;
            string key = run.spell.affinity;
            string title = key == AffinityBook.ManaKey ? "MO_Speech_RawMana".Translate().ToString() : TitleCase(Affinities.Label(key));
            string[] call = (AntiMagic.IsAntiMagic(key) ? "MO_Speech_CallAntiMagic".Translate(title.Named("AFFINITY")) : "MO_Speech_Call".Translate(title.Named("AFFINITY"))).ToString().Split(' ');
            string[] name = "MO_Speech_Name".Translate(run.spell.label.Named("SPELL")).ToString().ToUpperInvariant().Split(' ');
            words = new string[call.Length + name.Length];
            call.CopyTo(words, 0);
            name.CopyTo(words, call.Length);
            callCount = call.Length;
            colour = AffinityBook.Get(key)?.color ?? Cream;
            // An affinity whose colour is black (Death) speaks in its soul-light: black words do not read (speech.js: CHANGE BOTH).
            if (0.299f * colour.r + 0.587f * colour.g + 0.114f * colour.b < 0.25f) colour = new Color(0.769f, 0.82f, 0.925f);
        }

        internal Pawn Caster => run.caster;

        /// <summary>Over: the caster is gone, or everything has faded.</summary>
        internal bool Over(int now)
        {
            Pawn p = run.caster;
            if (p == null || !p.Spawned || p.Map != run.map) return true;
            if (stopTick < 0 && run.cancelled) stopTick = now;
            return Gone(now) >= 1f;
        }

        // How far it has faded, 0 to 1: an interrupted cast at once, else Hold after the spell is let go.
        private float Gone(int now)
        {
            float from = stopTick >= 0 ? stopTick - run.startTick : run.castTicks + Hold * 60f;
            return Mathf.Clamp01((now - run.startTick - from) / (Fade * 60f));
        }

        /// <summary>Draws it, on Repaint.</summary>
        internal void Draw(int now)
        {
            Pawn p = run.caster;
            // Off the screen or unseen, nothing is drawn.
            if (!Find.CameraDriver.CurrentViewRect.ExpandedBy(3).Contains(p.Position) || p.Position.Fogged(p.Map)) return;
            if (widths == null) Measure();
            float t = (now - run.startTick) / 60f, castAt = run.castTicks / 60f, gone = Gone(now);
            float f = t >= castAt ? Mathf.Max(0f, 1f - (t - castAt) / Flash) : 0f;
            Vector2 at = GenMapUI.LabelDrawPosFor(p, Head);
            at.y -= 10f * gone;
            float nameH = NamePx * 1.05f, callH = CallPx * 1.05f;
            Rect nameLine = Line(callCount, words.Length, nameGap, at.x, at.y - nameH, nameH);
            Rect callLine = Line(0, callCount, callGap, at.x, nameLine.y - 2f - callH, callH);

            float x = callLine.x;
            for (int i = 0; i < callCount; i++)
            {
                // The call rises into place as it fades in, word after word.
                float k = Ease((t - WordTime(i, castAt)) / Rise), a = k * (1f - gone);
                if (a > 0.002f) Word(new Rect(x, callLine.y + RiseEm * CallPx * (1f - k), widths[i] + 6f, callH), words[i], false, a, Cream, 0f);
                x += widths[i] + callGap;
            }

            // The name lands with the spell: a white flash and a glow in the affinity's colour, and a jolt, that settle.
            Matrix4x4 keep = GUI.matrix;
            if (f > 0f) Scale(nameLine.center, 1f + 0.12f * f);
            Color fill = Color.Lerp(colour, Color.white, 0.35f + 0.65f * f);
            x = nameLine.x;
            for (int i = callCount; i < words.Length; i++)
            {
                // Each word is stamped in from larger.
                float age = t - WordTime(i, castAt);
                if (age >= 0f)
                {
                    float k = Mathf.Min(1f, age / Pop), outward = (1f - k) * (1f - k);
                    float a = Mathf.Min(1f, age / (Pop * 0.4f)) * (1f - gone);
                    var r = new Rect(x, nameLine.y + 7f * outward, widths[i] + 10f, nameH);
                    Matrix4x4 line = GUI.matrix;
                    if (outward > 0f) Scale(new Vector2(x + widths[i] / 2f, r.y + 0.8f * nameH), 1f + 0.45f * outward);
                    // The glow's copies stay close to the letters (further out they read as a second word).
                    Word(r, words[i], true, a, fill, 1.8f + 1.4f * f);
                    GUI.matrix = line;
                }
                x += widths[i] + nameGap;
            }
            GUI.matrix = keep;
        }

        // When the i-th word is said: evenly over the cast, the first as it begins, the last as it is let go.
        private float WordTime(int i, float castAt) => words.Length > 1 ? castAt * i / (words.Length - 1) : castAt;

        // A line of words [from, to), centred on x.
        private Rect Line(int from, int to, float gap, float x, float y, float h)
        {
            float w = gap * (to - from - 1);
            for (int i = from; i < to; i++) w += widths[i];
            return new Rect(x - w / 2f, y, w, h);
        }

        private void Measure()
        {
            widths = new float[words.Length];
            for (int i = 0; i < words.Length; i++)
                widths[i] = i < callCount ? UiText.Width(words[i], CallPx) : UiText.DisplayWidthUpper(words[i], NamePx);
            // A space, at least a quarter of the size (the display face's own space is narrow: "LIGHTNINGSPEAR!").
            callGap = Mathf.Max(UiText.Width("A A", CallPx) - UiText.Width("AA", CallPx), CallPx * 0.25f);
            nameGap = Mathf.Max(UiText.DisplayWidthUpper("A A", NamePx) - UiText.DisplayWidthUpper("AA", NamePx), NamePx * 0.25f);
        }

        // A word with a dark outline (and a glow in the affinity's colour round a name), at that opacity.
        private void Word(Rect r, string s, bool name, float a, Color fill, float glow)
        {
            if (glow > 0f)
            {
                Color g = colour;
                g.a = 0.22f * a;
                for (int i = 0; i < Ring.Length; i++) Text(Shift(r, Ring[i] * (glow / 1.2f)), s, name, g);
            }
            Color o = Outline;
            o.a *= a;
            for (int i = 0; i < Ring.Length; i++) Text(Shift(r, Ring[i]), s, name, o);
            fill.a = a;
            Text(r, s, name, fill);
        }

        private static void Text(Rect r, string s, bool name, Color c)
        {
            if (name) UiText.DisplayUpper(r, s, NamePx, c, TextAnchor.MiddleLeft);
            else UiText.Label(r, s, CallPx, c, TextAnchor.MiddleLeft);
        }

        private static Rect Shift(Rect r, Vector2 by) => new Rect(r.x + by.x, r.y + by.y, r.width, r.height);

        // Scales what is drawn next about a point of the GUI (GUI.matrix holds the UI scale already).
        private static void Scale(Vector2 pivot, float s) =>
            GUI.matrix = GUI.matrix * Matrix4x4.TRS(pivot, Quaternion.identity, new Vector3(s, s, 1f)) * Matrix4x4.TRS(-pivot, Quaternion.identity, Vector3.one);

        // "frozen fire" -> "Frozen Fire" (speech.js and the studio's spellName: the same small words stay small).
        private static readonly string[] Small = { "of", "the", "a", "an", "and", "in", "on", "to" };
        private static string TitleCase(string s)
        {
            string[] w = (s ?? "").Split(' ');
            for (int i = 0; i < w.Length; i++)
                if (w[i].Length > 0 && (i == 0 || Array.IndexOf(Small, w[i]) < 0)) w[i] = char.ToUpperInvariant(w[i][0]) + w[i].Substring(1);
            return string.Join(" ", w);
        }

        /// <summary>CSS's cubic-bezier(x1, y1, x2, y2) as a function of x in 0..1: x(s) solved by Newton's method, then y(s).</summary>
        public static Func<float, float> CubicBezier(float x1, float y1, float x2, float y2)
        {
            float At(float a, float b, float s) => 3f * a * s * (1f - s) * (1f - s) + 3f * b * s * s * (1f - s) + s * s * s;
            float Slope(float a, float b, float s) => 3f * a * (1f - s) * (1f - s) + 6f * (b - a) * s * (1f - s) + 3f * (1f - b) * s * s;
            return x =>
            {
                if (x <= 0f) return 0f;
                if (x >= 1f) return 1f;
                float s = x;
                for (int i = 0; i < 8; i++)
                {
                    float d = Slope(x1, x2, s);
                    if (Mathf.Abs(d) < 1e-6f) break;
                    s = Mathf.Clamp01(s - (At(x1, x2, s) - x) / d);
                }
                return At(y1, y2, s);
            };
        }
    }
}
