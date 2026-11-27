using System.Collections.Generic;
using System.Globalization;
using ManaOdyssey.Vfx.Core;
using Verse;

namespace ManaOdyssey.Vfx
{
    /// <summary>
    /// What an effect SOUNDS like, on its own timeline (Defs/Sfx/Sfx_Cues.xml, WRITTEN by
    /// AManaOdyssey-Dev/Sfx/make_sfx.py; its defName is the effect's). "t:Sound" plays the SoundDef t seconds into
    /// the effect, a time after its loop once it is let go, as its shakes do; "loop:Sound" is a sustain held while it
    /// loops. The Forge studio plays the same cues (studio/sfx.js).
    /// </summary>
    public class VfxSoundDef : Def
    {
        public string cues;
    }

    public struct VfxSoundCue
    {
        public float time;
        public SoundDef sound;
    }

    [StaticConstructorOnStartup]
    public static class VfxSounds
    {
        static VfxSounds()
        {
            // A divergent's effects are its parent's renamed (PatchOperationVariants): they sound as their parent's.
            var parents = new List<KeyValuePair<string, string>>();
            foreach (AffinityVariantDef v in DefDatabase<AffinityVariantDef>.AllDefsListForReading)
                if (!v.parent.NullOrEmpty()) parents.Add(new KeyValuePair<string, string>("MO_" + v.defName + "_", "MO_" + v.parent + "_"));
            int n = 0;
            foreach (VfxDef fx in DefDatabase<VfxDef>.AllDefsListForReading)
            {
                VfxSoundDef s = DefDatabase<VfxSoundDef>.GetNamedSilentFail(fx.defName);
                if (s == null)
                    foreach (KeyValuePair<string, string> p in parents)
                        if (fx.defName.StartsWith(p.Key))
                        {
                            s = DefDatabase<VfxSoundDef>.GetNamedSilentFail(p.Value + fx.defName.Substring(p.Key.Length));
                            break;
                        }
                if (s != null && Attach(fx, s)) n++;
            }
            if (Prefs.DevMode) Log.Message($"{ManaOdysseyMod.LogPrefix} SFX: {n} effects have sounds.");
        }

        private static bool Attach(VfxDef fx, VfxSoundDef s)
        {
            var list = new List<VfxSoundCue>();
            foreach (string part in (s.cues ?? "").Split(','))
            {
                int c = part.IndexOf(':');
                if (c <= 0) continue;
                string at = part.Substring(0, c).Trim(), name = part.Substring(c + 1).Trim();
                SoundDef sound = DefDatabase<SoundDef>.GetNamedSilentFail(name);
                if (sound == null)
                {
                    Log.Warning($"{ManaOdysseyMod.LogPrefix} {s.defName}: no SoundDef named {name}.");
                    continue;
                }
                if (at == "loop") fx.loopSound = sound;
                else if (float.TryParse(at, NumberStyles.Float, CultureInfo.InvariantCulture, out float t)) list.Add(new VfxSoundCue { time = t, sound = sound });
            }
            fx.sounds = list.Count > 0 ? list.ToArray() : null;
            fx.OrderSounds();
            return fx.sounds != null || fx.loopSound != null;
        }
    }
}
