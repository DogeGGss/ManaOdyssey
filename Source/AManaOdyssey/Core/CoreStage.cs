using UnityEngine;
using Verse;

namespace ManaOdyssey.Core
{
    /// <summary>
    /// The mana core's stages, after The Beginning After the End: six bands
    /// (Black, Red, Orange, Yellow, Silver, White), each crossed in three
    /// phases (Dark, Solid, Light): 18 stages, 0 (Dark Black) to 17 (Light
    /// White). A core is refined by meditating; each stage asks for more hours
    /// than the last. Every number here is a PLACEHOLDER.
    /// </summary>
    public static class CoreStage
    {
        public const int Bands = 6;
        public const int Count = Bands * 3;

        private static readonly string[] BandKeys = { "Black", "Red", "Orange", "Yellow", "Silver", "White" };
        private static readonly string[] PhaseKeys = { "Dark", "Solid", "Light" };

        /// <summary>The effect level each band plays the core at: what rings, halo and star it gets.</summary>
        public static readonly int[] BandLevel = { 1, 1, 2, 3, 4, 5 };

        /// <summary>
        /// Hours of meditation (at sensitivity 1) for the first stage; each next one takes 1.22 times as long. 9 since the
        /// balance pass of 2026-11-15 (it was 4, and a God spell came by day 15): a mage who meditates four hours a day reaches
        /// the last stage about the fifth year (AManaOdyssey-Dev/Balance/BALANCE.md). A core saved with the old base is
        /// scaled on load (CompManaCore.PostExposeData), so it keeps its stage.
        /// </summary>
        public const float FirstStageHours = 9f, OldFirstStageHours = 4f;

        /// <summary>Hours of meditation (at sensitivity 1) to clear stage i.</summary>
        public static float HoursFor(int stage) => FirstStageHours * Mathf.Pow(1.22f, stage);

        /// <summary>Hours to reach the start of a stage, from a new core.</summary>
        public static float HoursTo(int stage)
        {
            float sum = 0f;
            for (int i = 0; i < stage && i < Count; i++) sum += HoursFor(i);
            return sum;
        }

        /// <summary>The stage at a total of refinement hours, and how far through it (0..1; 1 at the last).</summary>
        public static int At(float hours, out float through)
        {
            for (int i = 0; i < Count; i++)
            {
                float need = HoursFor(i);
                if (hours < need) { through = Mathf.Clamp01(hours / need); return i; }
                hours -= need;
            }
            through = 1f;
            return Count - 1;
        }

        public static int Band(int stage) => Mathf.Clamp(stage / 3, 0, Bands - 1);
        public static int Phase(int stage) => Mathf.Clamp(stage % 3, 0, 2);

        public static string BandLabel(int band) => ("MO_Core_Band_" + BandKeys[band]).Translate();
        public static string PhaseLabel(int phase) => ("MO_Core_Phase_" + PhaseKeys[phase]).Translate();

        /// <summary>"Solid Orange".</summary>
        public static string Label(int stage) =>
            "MO_Core_StageLabel".Translate(PhaseLabel(Phase(stage)).Named("PHASE"), BandLabel(Band(stage)).Named("BAND"));
    }
}
