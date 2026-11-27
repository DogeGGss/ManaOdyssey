using System.Collections.Generic;
using System.IO;
using System.Xml;
using ManaOdyssey.Variants;
using UnityEngine;
using Verse;

// In ManaOdyssey, not ManaOdyssey.Variants: a Def's XML tag is its full type name, ManaOdyssey.AffinityVariantDef.
namespace ManaOdyssey
{
    /// <summary>
    /// An affinity VARIANT: a spin-off of an affinity (Frozen Fire, Amaterasu ...), its parent's spells, shapes and
    /// timing in a palette of its own, with one texture touch and one twist. The user, 2026-10-23: "for the Fire, you
    /// will have the Frozen Fire affinity (which freeze), that is a blue coloration of the fire spells, the Amaterasu
    /// affinity, that is a black coloration of the fire spells (It burns the ennemy forever)".
    ///
    /// GENERATED (Defs/Variants, by AManaOdyssey-Dev/VfxForge/variants/make_variants.py): never edit by hand. These
    /// Defs are all of a variant that exists on disk. Its elements, effects and spells, and the hediffs and things its
    /// spells use, are its parent's, copied under its own names by <see cref="PatchOperationVariants"/> before the
    /// game builds its Defs; its elements read the parent's PNGs and recolour them (<see cref="VariantLook"/>).
    /// </summary>
    public class AffinityVariantDef : Def
    {
        /// <summary>The affinity it is a variant of: "Fire".</summary>
        public string parent;
        /// <summary>Its colour in lists and text.</summary>
        public string color = "#ffffff";
        /// <summary>Its weight in a mage's roll, as a share of its parent's (the user, 2026-10-24: rolled like any affinity).</summary>
        public float share = 0.1f;
        /// <summary>The word a summoned spirit takes in front of its name ("frost" salamander), and what labels a copy it has no name for.</summary>
        public string word;
        /// <summary>"Element:role, ...": the parent's elements it has its own recoloured copy of.</summary>
        public string elements;
        public XmlKeep look;
        public XmlKeep rules;
        public List<VariantSpellName> spells;

        [Unsaved] private VariantLook parsed;
        [Unsaved] private Dictionary<string, VariantLook.Pixels> tiles;
        [Unsaved] private Color? shown;
        [Unsaved] private string rulesXml;

        public VariantLook Look => parsed ?? (parsed = VariantLook.FromXml(look?.node, defName));

        /// <summary>The &lt;rules&gt; as written (the patch has applied them to the casts; what is read at play time reads this).</summary>
        public string RulesXml => rulesXml ?? rules?.node?.OuterXml;

        [Unsaved] private Dictionary<string, string> sets;

        /// <summary>A value of the &lt;set&gt; of its rules that is read at play time, not written into its casts.</summary>
        public string SetRule(string key)
        {
            if (sets == null)
            {
                sets = new Dictionary<string, string>();
                System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(RulesXml ?? "", "<set>(.*?)</set>");
                if (m.Success)
                    foreach (string part in m.Groups[1].Value.Split(','))
                    {
                        int i = part.IndexOf(':');
                        if (i > 0) sets[part.Substring(0, i).Trim()] = part.Substring(i + 1).Trim();
                    }
            }
            return sets.TryGetValue(key, out string v) ? v : null;
        }

        /// <summary>A number of the &lt;set&gt; read at play time (Monarch's soldiers, Duat's curse), or <paramref name="none"/>.</summary>
        public float SetNumber(string key, float none) =>
            float.TryParse(SetRule(key), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v) ? v : none;

        /// <summary>Potency by day ~ in the dark (Moonlight): <see cref="ManaCastUtility.InTheDark"/>.</summary>
        public FloatRange? DarkPotency
        {
            get
            {
                string s = SetRule("darkPotency");
                return s == null ? (FloatRange?)null : FloatRange.FromString(s);
            }
        }

        /// <summary>Seconds without casting after which a mage of it is unseen (Penumbra); 0 for none.</summary>
        public float Stillness => float.TryParse(SetRule("stillness"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v) ? v : 0f;

        private static HediffDef stillnessHediff;
        private static bool stillnessLooked;

        /// <summary>What a still mage wears: the game's invisibility.</summary>
        public static HediffDef StillnessHediff
        {
            get
            {
                if (!stillnessLooked)
                {
                    stillnessLooked = true;
                    stillnessHediff = DefDatabase<HediffDef>.GetNamedSilentFail("MO_Penumbra_Unseen");
                }
                return stillnessHediff;
            }
        }

        public override void ResolveReferences()
        {
            base.ResolveReferences();
            parsed = VariantLook.FromXml(look?.node, defName);
            rulesXml = rules?.node?.OuterXml;
            // A node keeps the whole document it was read from alive: keep what was read out of it instead.
            look = null;
            rules = null;
        }

        public Color Color
        {
            get
            {
                if (shown == null)
                {
                    ColorUtility.TryParseHtmlString(color, out Color c);
                    shown = c;
                }
                return shown.Value;
            }
        }

        public static AffinityVariantDef Named(string key) => key.NullOrEmpty() ? null : DefDatabase<AffinityVariantDef>.GetNamedSilentFail(key);

        /// <summary>The touch's tiles, read once, the first time one of its elements is decoded.</summary>
        public Dictionary<string, VariantLook.Pixels> Tiles
        {
            get
            {
                if (tiles != null) return tiles;
                tiles = new Dictionary<string, VariantLook.Pixels>();
                foreach (VariantLook.Touch t in Look.touch)
                {
                    if (t.kind != "tile" || t.tile.NullOrEmpty() || tiles.ContainsKey(t.tile)) continue;
                    tiles[t.tile] = ReadPixels(Path.Combine(ManaOdysseyMod.Pack.RootDir, t.tile));
                }
                return tiles;
            }
        }

        /// <summary>A PNG as RGBA bytes, rows from the top (as the studio reads it), or null.</summary>
        public static VariantLook.Pixels ReadPixels(string path)
        {
            if (!File.Exists(path)) return null;
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!t.LoadImage(File.ReadAllBytes(path))) return null;
                return FromTexture(t);
            }
            finally
            {
                Object.Destroy(t);
            }
        }

        /// <summary>A readable texture's texels as RGBA bytes, rows from the top.</summary>
        public static VariantLook.Pixels FromTexture(Texture2D t)
        {
            Color32[] c = t.GetPixels32();
            int w = t.width, h = t.height;
            var data = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
            {
                int from = (h - 1 - y) * w, to = y * w * 4;
                for (int x = 0; x < w; x++)
                {
                    Color32 p = c[from + x];
                    int o = to + x * 4;
                    data[o] = p.r; data[o + 1] = p.g; data[o + 2] = p.b; data[o + 3] = p.a;
                }
            }
            return new VariantLook.Pixels { data = data, w = w, h = h };
        }

        /// <summary>Writes RGBA bytes, rows from the top, back into a readable texture.</summary>
        public static void ToTexture(VariantLook.Pixels p, Texture2D t)
        {
            var c = new Color32[p.w * p.h];
            for (int y = 0; y < p.h; y++)
            {
                int to = (p.h - 1 - y) * p.w, from = y * p.w * 4;
                for (int x = 0; x < p.w; x++)
                {
                    int o = from + x * 4;
                    c[to + x] = new Color32(p.data[o], p.data[o + 1], p.data[o + 2], p.data[o + 3]);
                }
            }
            t.SetPixels32(c);
        }

        public override IEnumerable<string> ConfigErrors()
        {
            foreach (string e in base.ConfigErrors()) yield return e;
            if (parent.NullOrEmpty()) yield return "no <parent>";
            if (parsed == null && look?.node == null) yield return "no <look>";
        }
    }

    /// <summary>A variant's name and description of one of its parent's spells.</summary>
    public class VariantSpellName
    {
        /// <summary>The PARENT spell's defName.</summary>
        public string spell;
        public string label;
        public string description;
    }

    /// <summary>
    /// A part of a Def kept as written: RimWorld hands it over whole (LoadDataFromXmlCustom) instead of mapping its
    /// fields. Its owner reads it when it needs it, with the same reader the patch used before any Def existed.
    /// </summary>
    public class XmlKeep
    {
        public XmlNode node;

        public void LoadDataFromXmlCustom(XmlNode xmlRoot)
        {
            node = xmlRoot;
        }
    }
}
