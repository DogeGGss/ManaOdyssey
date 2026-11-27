using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;
using Verse;

namespace ManaOdyssey.Core
{
    /// <summary>
    /// Works out while the game loads what the Grimoire and the Magic Tree would otherwise work out on the frame they
    /// are first opened: the book of affinities, their two texture sets, which only look their files up (no texture is
    /// read until it is drawn), and their code, compiled now and not when first run. Measured on the bench (1.7, the
    /// mod in OneDrive): 5, 10 and 44 ms here, and the Grimoire's first frame went from 57 to 36 ms.
    /// </summary>
    [StaticConstructorOnStartup]
    internal static class GrimoireAtStartup
    {
        static GrimoireAtStartup()
        {
            try
            {
                _ = AffinityBook.All;
                _ = Hud.GrimoireTex.Get();
                _ = Hud.TreeTex.Get();
                Compile(typeof(Hud.Window_Grimoire), typeof(Hud.Window_MagicTree), typeof(Hud.Window_Spellforge), typeof(Hud.SpellRehearsal),
                    typeof(Forge.Spellforge), typeof(Forge.SpellComposer), typeof(Hud.GrimoireArt), typeof(Hud.GrimoireTex),
                    typeof(Hud.TreeTex), typeof(Hud.Lod), typeof(Hud.UiLoad), typeof(Hud.UiText), typeof(Hud.BitmapFont), typeof(Hud.UiTex),
                    typeof(Hud.VfxGui));
            }
            catch (Exception e)
            {
                Log.Error($"{ManaOdysseyMod.LogPrefix} the Grimoire could not be prepared while loading: {e}");
            }
        }

        private static void Compile(params Type[] types)
        {
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            var todo = new Stack<Type>(types);
            while (todo.Count > 0)
            {
                Type t = todo.Pop();
                // nested types too: the closures and iterators the compiler made of their lambdas and loops
                foreach (Type n in t.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)) todo.Push(n);
                if (t.ContainsGenericParameters) continue;
                foreach (MethodInfo m in t.GetMethods(all)) Compile(m);
                foreach (ConstructorInfo c in t.GetConstructors(all)) if (!c.IsStatic) Compile(c);
            }
        }

        private static void Compile(MethodBase m)
        {
            if (m.IsAbstract || m.ContainsGenericParameters) return;
            try
            {
                // .NET (RimWorld 1.7's runtime) compiles a method when asked to prepare it; Mono (1.6) when asked for
                // its code's address.
                RuntimeHelpers.PrepareMethod(m.MethodHandle);
                m.MethodHandle.GetFunctionPointer();
            }
            catch (Exception)
            {
                // compiled when first called, as without this
            }
        }
    }

    /// <summary>
    /// What the Grimoire (<see cref="Hud.Window_Grimoire"/>) says of every affinity a mage can be born with, and of raw
    /// mana: its class and rarity, its colour, how rare it is to be born with it, what it is for, how many spells it
    /// has and in which paths, the affinity a divergent one diverges from and the divergent ones of each. Worked out
    /// once, from <see cref="Affinities"/> and the Defs, while the game loads (<see cref="GrimoireAtStartup"/>).
    ///
    /// The words are the page's (AManaOdyssey-Dev/VfxForge/studio/magic_tree.html, AFF_WORDS): what an affinity is
    /// FOR is mostly the user's (2026-10-12: Water and Cloud heal, Metal and Wood support and build, Fire and Blood
    /// fight up close, Lightning moves, Star strikes areas), the rest and every line are mine. A divergent affinity has
    /// its parent's role and its own Def's description.
    /// </summary>
    public static class AffinityBook
    {
        public sealed class Entry
        {
            public string key;
            /// <summary>A divergent's parent affinity; null for the others.</summary>
            public string parent;
            public bool raw;
            public Affinities.Kind kind;
            public int stars;
            public Color color;
            /// <summary>Born to one mage in this many; 0 for raw mana, which every mage has.</summary>
            public int odds;
            public string label, line, role;
            public int spells;
            public readonly List<string> paths = new List<string>();
            public readonly List<Entry> divergents = new List<Entry>();
            /// <summary>Its index in <see cref="All"/>.</summary>
            public int index;
        }

        public const string ManaKey = "Mana";

        private static List<Entry> all;
        private static Dictionary<string, Entry> byKey;
        private static Entry mana;

        /// <summary>Raw mana first, then every affinity as <see cref="Affinities.All"/> has them (the divergent ones last).</summary>
        public static List<Entry> All { get { Build(); return all; } }

        public static Entry Mana { get { Build(); return mana; } }

        public static Entry Get(string key)
        {
            Build();
            return key != null && byKey.TryGetValue(key, out Entry e) ? e : null;
        }

        private static void Build()
        {
            if (all != null) return;
            all = new List<Entry>();
            byKey = new Dictionary<string, Entry>();

            // Spells and paths, a pass over the spells.
            var counts = new Dictionary<string, int>();
            var paths = new Dictionary<string, List<string>>();
            foreach (SpellDef s in DefDatabase<SpellDef>.AllDefsListForReading)
            {
                if (s.affinity == null) continue;
                counts[s.affinity] = counts.TryGetValue(s.affinity, out int n) ? n + 1 : 1;
                if (!paths.TryGetValue(s.affinity, out List<string> list)) paths[s.affinity] = list = new List<string>();
                if (!s.path.NullOrEmpty() && !list.Contains(s.path)) list.Add(s.path);
            }

            float total = 0f;
            foreach (Affinities.Info a in Affinities.All) total += a.weight;

            mana = new Entry
            {
                key = ManaKey, raw = true, kind = Affinities.Kind.Primary, stars = 0, color = new Color(74 / 255f, 186 / 255f, 1f),
                label = "MO_Grimoire_RawMana".Translate(), line = "MO_Grimoire_Line_Mana".Translate(), role = "",
            };
            Add(mana, counts, paths);

            foreach (Affinities.Info a in Affinities.All)
            {
                string src = a.parent ?? a.key;
                AffinityVariantDef v = a.kind == Affinities.Kind.Divergent ? AffinityVariantDef.Named(a.key) : null;
                string roleKey = "MO_Grimoire_Role_" + src, lineKey = "MO_Grimoire_Line_" + a.key;
                var e = new Entry
                {
                    key = a.key, parent = a.parent, kind = a.kind, stars = Affinities.Stars(a), color = a.color,
                    odds = a.weight > 0f ? Mathf.RoundToInt(total / a.weight) : 0,
                    label = Affinities.Label(a.key),
                    role = roleKey.CanTranslate() ? roleKey.Translate().ToString() : "",
                    line = v != null ? v.description : lineKey.CanTranslate() ? lineKey.Translate().ToString() : "",
                };
                Add(e, counts, paths);
            }
            foreach (Entry e in all)
                if (e.parent != null && byKey.TryGetValue(e.parent, out Entry p)) p.divergents.Add(e);
        }

        private static void Add(Entry e, Dictionary<string, int> counts, Dictionary<string, List<string>> paths)
        {
            e.index = all.Count;
            e.spells = counts.TryGetValue(e.key, out int n) ? n : 0;
            if (paths.TryGetValue(e.key, out List<string> list)) e.paths.AddRange(list);
            all.Add(e);
            byKey[e.key] = e;
        }
    }
}
