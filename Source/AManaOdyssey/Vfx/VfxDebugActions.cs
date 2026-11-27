using System.Collections.Generic;
using System.Text;
using LudeonTK;
using RimWorld;
using UnityEngine;
using Verse;

namespace ManaOdyssey.Vfx
{
    /// <summary>
    /// Dev-mode tools for looking at effects in the real game, under the
    /// "Mana Odyssey VFX" category of the debug actions menu. The Forge studio
    /// is where effects are authored; these exist to check that the game
    /// agrees with it.
    /// </summary>
    public static class VfxDebugActions
    {
        private const string Category = "Mana Odyssey VFX";

        // How long a looping effect is held before the tools release it.
        private const float HoldSeconds = 2f;

        // The spell level the tools below play at. Not saved.
        private static int level = 1;

        [DebugAction(Category, "Set spell level for these tools...",
                     actionType = DebugActionType.Action,
                     allowedGameStates = AllowedGameStates.Playing)]
        private static void SetLevel()
        {
            var options = new List<DebugMenuOption>();
            for (int l = 1; l <= VfxLevels.MaxLevel; l++)
            {
                int chosen = l;   // fresh local for the closure
                options.Add(new DebugMenuOption($"Level {l} ({VfxLevels.Scale(l):0.##}x)", DebugMenuOptionMode.Action, () =>
                {
                    level = chosen;
                    Messages.Message($"VFX tools now play at spell level {chosen}.", MessageTypeDefOf.NeutralEvent, historical: false);
                }));
            }
            Find.WindowStack.Add(new Dialog_DebugOptionListLister(options));
        }

        [DebugAction(Category, "Play effect at cell...",
                     actionType = DebugActionType.Action,
                     allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void PlayAtCell()
        {
            PickEffect(def =>
            {
                Map map = Find.CurrentMap;
                if (map == null) return;
                VfxHandle handle = VfxPlayer.Play(def, map, UI.MouseCell().ToVector3Shifted(), level: level);
                if (def.Comp != null && def.Comp.hasLoop)
                    map.GetComponent<MapComponent_Vfx>().After(HoldSeconds, () => handle.Release());
            });
        }

        /// <summary>
        /// For projectile effects (Ember Bolt, Fireball, Meteor): pick one, then
        /// click targets. It flies from the selected pawn, or from eight cells
        /// west of the click, and is released when it arrives.
        /// </summary>
        [DebugAction(Category, "Play effect as projectile...",
                     actionType = DebugActionType.Action,
                     allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void PlayAsProjectile()
        {
            PickEffect(def =>
            {
                Map map = Find.CurrentMap;
                if (map == null) return;
                Vector3 target = UI.MouseCell().ToVector3Shifted();
                Vector3 origin = OriginFor(map, target);
                float flight = Mathf.Max(0.2f, (target - origin).MagnitudeHorizontal() / 14f);
                VfxHandle handle = VfxPlayer.PlayTravel(def, map, origin, target, flight, level: level);
                map.GetComponent<MapComponent_Vfx>().After(flight, () => handle.Release(immediate: true));
            });
        }

        /// <summary>
        /// For beam effects (Flame Lance): pick one, then click targets. The
        /// beam runs from the selected pawn, or from eight cells west of the click.
        /// </summary>
        [DebugAction(Category, "Play effect as beam...",
                     actionType = DebugActionType.Action,
                     allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void PlayAsBeam()
        {
            PickEffect(def =>
            {
                Map map = Find.CurrentMap;
                if (map == null) return;
                Vector3 target = UI.MouseCell().ToVector3Shifted();
                VfxHandle handle = VfxPlayer.PlaySpan(def, map, OriginFor(map, target), target, level: level);
                if (def.Comp != null && def.Comp.hasLoop)
                    map.GetComponent<MapComponent_Vfx>().After(HoldSeconds, () => handle.Release());
            });
        }

        /// <summary>
        /// The whole Fireball in one click: the Adept circle under the selected
        /// pawn (or eight cells west of the click), the fireball across, the
        /// explosion where it lands. Pure visuals, no damage.
        /// </summary>
        [DebugAction(Category, "Fireball demo (click target)",
                     actionType = DebugActionType.ToolMap,
                     allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void FireSpellDemo()
        {
            Map map = Find.CurrentMap;
            VfxDef cast = DefDatabase<VfxDef>.GetNamedSilentFail("MO_Fire_Cast_Adept");
            VfxDef ball = DefDatabase<VfxDef>.GetNamedSilentFail("MO_Fire_Fireball");
            VfxDef impact = DefDatabase<VfxDef>.GetNamedSilentFail("MO_Fire_Impact");
            if (map == null || cast?.Comp == null || ball?.Comp == null || impact?.Comp == null)
            {
                Messages.Message("Fire VFX defs are missing or failed to parse (see log).", MessageTypeDefOf.RejectInput, historical: false);
                return;
            }

            Vector3 target = UI.MouseCell().ToVector3Shifted();
            Vector3 origin = OriginFor(map, target);
            MapComponent_Vfx vfx = map.GetComponent<MapComponent_Vfx>();
            float warmup = (float)cast.Comp.loopEnd;      // hold the circle to the end of its first loop
            float flight = Mathf.Max(0.2f, (target - origin).MagnitudeHorizontal() / 14f);

            VfxHandle circle = VfxPlayer.Play(cast, map, origin, level: level);
            vfx.After(warmup, () =>
            {
                circle.Release(immediate: true);
                VfxHandle fireball = VfxPlayer.PlayTravel(ball, map, origin, target, flight, level: level);
                vfx.After(flight, () =>
                {
                    fireball.Release(immediate: true);
                    VfxPlayer.Play(impact, map, target, level: level);
                });
            });
        }

        private static Vector3 OriginFor(Map map, Vector3 target)
        {
            Thing caster = Find.Selector.SingleSelectedThing;
            return caster != null && caster.Spawned && caster.Map == map
                ? caster.DrawPos
                : target + new Vector3(-8f, 0f, 0f);
        }

        // Lists every effect; the chosen one becomes a click-on-the-map tool.
        private static void PickEffect(System.Action<VfxDef> onClick)
        {
            var options = new List<DebugMenuOption>();
            foreach (VfxDef d in DefDatabase<VfxDef>.AllDefsListForReading)
            {
                VfxDef def = d;   // fresh local for the closure
                options.Add(new DebugMenuOption(def.defName, DebugMenuOptionMode.Tool, () => onClick(def)));
            }
            Find.WindowStack.Add(new Dialog_DebugOptionListLister(options));
        }

        [DebugAction(Category, "Reload VFX from disk",
                     actionType = DebugActionType.Action,
                     allowedGameStates = AllowedGameStates.Playing)]
        private static void Reload()
        {
            Messages.Message("VFX: " + VfxPlayer.ReloadFromDisk(), MessageTypeDefOf.NeutralEvent, historical: false);
        }

        /// <summary>
        /// How much video memory the effect atlases hold right now, and what
        /// reading them has cost since launch: how many, how long each, and how
        /// many were read at draw time (a hitch) and not by the warm-up.
        /// </summary>
        [DebugAction(Category, "Log VFX texture memory",
                     actionType = DebugActionType.Action,
                     allowedGameStates = AllowedGameStates.Playing)]
        private static void LogTextureMemory()
        {
            string report = VfxTextures.Report();
            Log.Message($"{ManaOdysseyMod.LogPrefix} VFX textures: {report}");
            Messages.Message("VFX textures: " + report, MessageTypeDefOf.NeutralEvent, historical: false);
        }

        /// <summary>
        /// Logs what the Forge studio assumes about the renderer, as this
        /// running game reports it. If a game update ever changes a queue or a
        /// colour space, this is where it shows.
        /// </summary>
        [DebugAction(Category, "Log renderer facts",
                     actionType = DebugActionType.Action,
                     allowedGameStates = AllowedGameStates.Playing)]
        private static void LogRendererFacts()
        {
            var sb = new StringBuilder();
            sb.AppendLine($"{ManaOdysseyMod.LogPrefix} renderer facts (the studio assumes: gamma; Mote 3000, TransparentPostLight 3150, MoteGlow 3151)");
            sb.AppendLine($"  colour space: {QualitySettings.activeColorSpace}");
            sb.AppendLine($"  Map/Mote queue: {ShaderDatabase.Mote.renderQueue}");
            sb.AppendLine($"  Map/TransparentPostLight queue: {ShaderDatabase.TransparentPostLight.renderQueue}");
            sb.AppendLine($"  Map/MoteGlow queue: {ShaderDatabase.MoteGlow.renderQueue}");
            sb.AppendLine($"  graphics API: {SystemInfo.graphicsDeviceType}, screen {Screen.width}x{Screen.height}");
            sb.AppendLine($"  impact frames: {VfxScreen.Describe()}");
            if (Find.CurrentMap != null)
            {
                float size = Find.CameraDriver.RootSize;
                sb.AppendLine($"  camera root size {size:0.0} -> {Screen.height / (2f * size):0.0} px per cell");
                sb.AppendLine($"  effects playing on this map: {Find.CurrentMap.GetComponent<MapComponent_Vfx>()?.ActiveCount ?? 0}");
            }
            foreach (VfxElementDef el in DefDatabase<VfxElementDef>.AllDefsListForReading)
            {
                Material m = el.MaterialFor(Core.VfxComp.ModePost);
                Texture t = m != null ? m.mainTexture : null;
                sb.AppendLine(t == null
                    ? $"  {el.defName}: TEXTURE MISSING"
                    : $"  {el.defName}: {t.width}x{t.height} {(t as Texture2D)?.format} mips {(t as Texture2D)?.mipmapCount} {t.filterMode}");
            }
            Log.Message(sb.ToString());
        }
    }
}
