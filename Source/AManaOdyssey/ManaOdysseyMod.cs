using System;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace ManaOdyssey
{
    /// <summary>
    /// Entry point for Mana Odyssey.
    ///
    /// The mod needs Royalty and, since 2026-11-17, Harmony: a few small patches let the player draft
    /// summons (ManaCast/SummonDraft.cs). Everything else rides vanilla extension points (Defs, comps,
    /// map components, Graphics.DrawMesh with the game's own shaders). Each patch class is applied on its
    /// own, so one that no longer fits a game version is logged and the others still apply.
    /// </summary>
    public class ManaOdysseyMod : Mod
    {
        public const string PackageId = "JellyCreative.AManaOdyssey";
        public const string LogPrefix = "[Mana Odyssey]";

        /// <summary>The mod's own content pack, for reading files it ships outside Textures/.</summary>
        public static ModContentPack Pack { get; private set; }

        /// <summary>The player's settings. Never null once the mod is constructed.</summary>
        public static ManaOdysseySettings Settings { get; private set; }

        public ManaOdysseyMod(ModContentPack content) : base(content)
        {
            Pack = content;
            Settings = GetSettings<ManaOdysseySettings>();
        }

        public override string SettingsCategory()
        {
            return "MO_SettingsCategory".Translate();
        }

        public override void DoSettingsWindowContents(Rect inRect)
        {
            SettingsWindow.Draw(inRect, Settings);
        }
    }

    /// <summary>
    /// The Harmony patches, each applied on its own, ONCE DEFS ARE LOADED and never in the Mod constructor: on Unity
    /// (RimWorld 1.6) patching a method runs its class's static initialiser, and PregnancyUtility's keys a dictionary by
    /// DefOf entries, which are null that early. The class then threw for good: no pawn could be generated, so no world
    /// (first 1.6 launch, 2026-11-25; 1.7's runtime does not run the initialiser, which hid it).
    /// </summary>
    [StaticConstructorOnStartup]
    static class ManaOdysseyPatches
    {
        static ManaOdysseyPatches()
        {
            var harmony = new Harmony(ManaOdysseyMod.PackageId);
            foreach (Type t in typeof(ManaOdysseyMod).Assembly.GetTypes())
            {
                if (t.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 0) continue;
                try { harmony.CreateClassProcessor(t).Patch(); }
                catch (Exception e) { Log.Error($"{ManaOdysseyMod.LogPrefix} patch {t.Name} could not be applied: {e.Message}"); }
            }
        }
    }
}
