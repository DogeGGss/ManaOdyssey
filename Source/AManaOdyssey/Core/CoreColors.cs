using UnityEngine;

namespace ManaOdyssey.Core
{
    /// <summary>
    /// THE COLOUR RULE of a mana core. MIRRORED in
    /// AManaOdyssey-Dev/VfxForge/tools/scaffold_core.py (which writes the
    /// effect and its studio previews): change both.
    ///
    /// Four roles per band: DEEP (the shadowed limb), BODY (the ball), LIGHT
    /// (nebula, heart, rim) and AURA (rings, glows, currents). Inside a band
    /// the colour runs continuously from its Dark phase to its Light phase as
    /// the core is refined (darker and murkier at first, then saturated, then
    /// leaning to white); at a breakthrough it jumps to the next band. Light and
    /// aura are only ever added light, so a bright band holds them back
    /// (BandGain) or its ball bleaches to a flat disc.
    /// </summary>
    public static class CoreColors
    {
        public const int Deep = 0, Body = 1, Light = 2, Aura = 3;

        private static readonly string[,] Solid =
        {
            { "#020203", "#16131c", "#5a4f74", "#463c5e" },   // Black
            { "#2e030b", "#c8102e", "#ff7a7a", "#ff3348" },   // Red
            { "#3d1300", "#f2700f", "#ffc27a", "#ff9030" },   // Orange
            { "#4a3203", "#f2c018", "#fff1a0", "#ffd94d" },   // Yellow
            { "#1e2430", "#8793a8", "#f3f7ff", "#c6d8ff" },   // Silver
            { "#5c6382", "#d4daea", "#ffffff", "#fff6e0" },   // White
        };
        private static readonly float[] BandGain = { 0.8f, 0.9f, 0.85f, 0.7f, 0.5f, 0.42f };

        /// <summary>The palette MO_ManaCore's colours were written in (Solid Red, halfway).</summary>
        public static readonly Color[] Reference = Palette(1, 0.5f);

        private static Color Hex(string h)
        {
            ColorUtility.TryParseHtmlString(h, out Color c);
            return c;
        }

        private static Color Mix(Color a, Color b, float t) => new Color(a.r + (b.r - a.r) * t, a.g + (b.g - a.g) * t, a.b + (b.b - a.b) * t, 1f);

        /// <summary>
        /// The four role colours of a band at f: 0 at the start of its Dark
        /// phase, 1 at the end of its Light phase.
        /// </summary>
        public static Color[] Palette(int band, float f)
        {
            var s = new Color[4];
            for (int i = 0; i < 4; i++) s[i] = Hex(Solid[band, i]);
            Color[] dark =
            {
                Mix(s[Deep], Color.black, 0.4f), Mix(s[Body], s[Deep], 0.45f),
                Mix(s[Light], s[Body], 0.45f), Mix(s[Aura], s[Deep], 0.4f),
            };
            Color[] light =
            {
                Mix(s[Deep], s[Body], 0.25f), Mix(s[Body], s[Light], 0.3f),
                Mix(s[Light], Color.white, 0.5f), Mix(s[Aura], s[Light], 0.35f),
            };
            float q = Mathf.Clamp01(f) * 2f;
            var outC = new Color[4];
            for (int i = 0; i < 4; i++)
                outC[i] = q < 1f ? Mix(dark[i], s[i], q) : Mix(s[i], light[i], q - 1f);
            float g = BandGain[band];
            outC[Light] = new Color(outC[Light].r * g, outC[Light].g * g, outC[Light].b * g, 1f);
            outC[Aura] = new Color(outC[Aura].r * g, outC[Aura].g * g, outC[Aura].b * g, 1f);
            return outC;
        }

        /// <summary>The palette of a core at a stage, `through` it (0..1).</summary>
        public static Color[] ForStage(int stage, float through)
        {
            int phase = CoreStage.Phase(stage);
            return Palette(CoreStage.Band(stage), (phase + Mathf.Clamp01(through)) / 3f);
        }

        /// <summary>The colour that names a core in text: its body, lifted so it reads on navy.</summary>
        public static Color TextColor(int stage)
        {
            Color[] p = ForStage(stage, 0.5f);
            Color c = CoreStage.Band(stage) == 0 ? Hex("#9a8fbc") : p[Body];
            return Mix(c, Color.white, 0.15f);
        }
    }
}
