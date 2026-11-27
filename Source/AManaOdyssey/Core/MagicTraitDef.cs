using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace ManaOdyssey.Core
{
    /// <summary>
    /// A trait of a mage's core, shown in the Mana tab. Its factors are applied
    /// by <see cref="CompManaCore"/> (meditation, mana) and the spell sizing
    /// (sensitivity). PLACEHOLDER set and numbers.
    /// </summary>
    public class MagicTraitDef : Def
    {
        /// <summary>How often it is rolled, relative to the others.</summary>
        public float commonality = 1f;
        public bool negative;

        public float meditationFactor = 1f;
        public float maxManaFactor = 1f;
        public float regenFactor = 1f;
        public float sensitivityOffset;

        /// <summary>Traits that cannot be held together.</summary>
        public List<MagicTraitDef> conflicts = new List<MagicTraitDef>();

        public Color LabelColor => negative ? new Color(0.92f, 0.55f, 0.5f) : new Color(0.95f, 0.85f, 0.6f);

        public bool ConflictsWith(MagicTraitDef other) =>
            other == this || conflicts.Contains(other) || other.conflicts.Contains(this);
    }

    /// <summary>
    /// The affinities a mage can be born with. The 15 the spell trees have are kept in code, by class (Star, the
    /// 14th, since 2026-10-20; Time, the 15th, since 2026-10-22, rarer than the other primordials), and the
    /// DIVERGENT affinities are read from their Defs (<see cref="AffinityVariantDef"/>, since 2026-10-24): each is
    /// rolled like any affinity, at a share of its parent's weight (the user: rolled, not awakened). A pawn's roll
    /// is saved, so adding one only changes pawns rolled after it.
    ///
    /// THE RARITY LADDER (the user, 2026-10-24: rarity "determined by the strongests ones", the classes named
    /// Primordial and Divergent, a divergent "one star above parent"): Primary three stars, Secondary four,
    /// Primordial five, a Divergent one more than its parent (four, five or six). The Grimoire shows it.
    /// </summary>
    public static class Affinities
    {
        public enum Kind { Primary, Secondary, Primordial, Divergent }

        public struct Info
        {
            public string key;          // also SpellDef.affinity
            public Kind kind;
            public Color color;
            public float weight;
            /// <summary>A divergent affinity's parent; null for the others.</summary>
            public string parent;
        }

        private static Info[] all;

        /// <summary>Every affinity, the divergent ones last. Built the first time it is asked for, once the Defs exist.</summary>
        public static Info[] All => all ?? (all = Build());

        private static Info[] Build()
        {
            var list = new List<Info>(Base);
            foreach (AffinityVariantDef v in DefDatabase<AffinityVariantDef>.AllDefsListForReading)
            {
                int p = list.FindIndex(a => a.key == v.parent && a.kind != Kind.Divergent);
                if (p < 0) continue;
                list.Add(new Info { key = v.defName, kind = Kind.Divergent, color = v.Color, weight = list[p].weight * v.share, parent = v.parent });
            }
            return list.ToArray();
        }

        private static readonly Info[] Base =
        {
            Make("Fire", Kind.Primary, "#ff6a2a", 10f),
            Make("Water", Kind.Primary, "#3fa2ff", 10f),
            Make("Earth", Kind.Primary, "#c49a5a", 10f),
            Make("Wind", Kind.Primary, "#6fe3b8", 10f),
            Make("Wood", Kind.Secondary, "#7fbf4a", 3f),
            Make("Lightning", Kind.Secondary, "#b59cff", 3f),
            Make("Cloud", Kind.Secondary, "#e8eef6", 3f),
            Make("Explosion", Kind.Secondary, "#ff3b3b", 3f),
            Make("Metal", Kind.Secondary, "#c9d2dc", 3f),
            Make("Ice", Kind.Secondary, "#9fe8ff", 3f),
            Make("Blood", Kind.Secondary, "#d1213a", 3f),
            // Primordials halved on 2026-11-17 (the user: "yes we should make them twice rarer"): 1 in 54 affinity mages, was 27.
            Make("Light", Kind.Primordial, "#ffd76a", 0.3f),
            Make("Dark", Kind.Primordial, "#c35bff", 0.3f),
            Make("Star", Kind.Primordial, "#8f9cff", 0.3f),
            Make("Time", Kind.Primordial, "#f0a830", 0.2f),
            // Death (2026-11-13): BLACK, the user's colour; as rare as Time.
            Make("Death", Kind.Primordial, "#26262e", 0.2f),
            // Anti-Magic (2026-11-14): black with chalk-white cuts, the user's; a counter to every other magic, as rare as Death.
            Make("AntiMagic", Kind.Primordial, "#16161a", 0.2f),
        };

        private static Info Make(string key, Kind kind, string hex, float weight)
        {
            ColorUtility.TryParseHtmlString(hex, out Color c);
            return new Info { key = key, kind = kind, color = c, weight = weight };
        }

        public static Info? Get(string key)
        {
            for (int i = 0; i < All.Length; i++) if (All[i].key == key) return All[i];
            return null;
        }

        /// <summary>
        /// What an affinity weighs in a roll NOW: its own weight times the player's rarity for its class (a divergent: its
        /// parent's class, then the divergents' own). Every roll and the Grimoire's "1 mage in N" read this, never
        /// <see cref="Info.weight"/> alone.
        /// </summary>
        public static float WeightOf(Info a)
        {
            ManaOdysseySettings s = ManaOdysseySettings.Current;
            Kind kind = a.kind == Kind.Divergent ? (Get(a.parent)?.kind ?? Kind.Primary) : a.kind;
            float w = a.weight * (kind == Kind.Primary ? s.primaryWeight : kind == Kind.Secondary ? s.secondaryWeight : s.primordialWeight);
            return a.kind == Kind.Divergent ? w * s.divergentWeight : w;
        }

        /// <summary>Born to one affinity mage in this many (0: never rolled).</summary>
        public static int OddsOf(string key)
        {
            float total = 0f, own = 0f;
            for (int i = 0; i < All.Length; i++)
            {
                float w = WeightOf(All[i]);
                total += w;
                if (All[i].key == key) own = w;
            }
            return own > 0f ? Mathf.RoundToInt(total / own) : 0;
        }

        /// <summary>An affinity's name: from the language files, or a divergent affinity's own Def.</summary>
        public static string Label(string key)
        {
            AffinityVariantDef v = AffinityVariantDef.Named(key);
            return v != null ? v.LabelCap.ToString() : ("MO_Affinity_" + key).Translate().ToString();
        }

        public static string KindLabel(Kind kind) => ("MO_AffinityKind_" + kind).Translate();

        /// <summary>What kind of affinity it is, said in full: "Secondary", or for a divergent one "Divergent of Fire".</summary>
        public static string KindText(Info a) => a.kind == Kind.Divergent
            ? "MO_AffinityKind_DivergentOf".Translate(Label(a.parent).Named("PARENT")).ToString()
            : KindLabel(a.kind).ToString();

        /// <summary>Its rarity, in stars: Primary 3, Secondary 4, Primordial 5, a Divergent its parent's and one more.</summary>
        public static int Stars(Info a)
        {
            switch (a.kind)
            {
                case Kind.Primary: return 3;
                case Kind.Secondary: return 4;
                case Kind.Primordial: return 5;
                default:
                    Info? p = a.parent != null ? Get(a.parent) : null;
                    return (p.HasValue && p.Value.kind != Kind.Divergent ? Stars(p.Value) : 4) + 1;
            }
        }
    }
}
