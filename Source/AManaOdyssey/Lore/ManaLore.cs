using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using RimWorld;
using Verse;

namespace ManaOdyssey.Lore
{
    /// <summary>
    /// THE MANA LORE (2026-10-25, the user: a soft patch "to replace all the psycast vocabulary with mana vocabulary",
    /// with "an option to toggle this lore change in the mod options"): the game's psycast words are rewritten in the text
    /// of every def and every interface string, once, while the game starts (so the option takes a restart). Text only:
    /// no rule of the game changes. English only (the words are English); another language is left as it is. Other mods'
    /// text with the same words is rewritten too. Names, paths and keys are never touched. The words are the list agreed
    /// on 2026-10-25; everything psychic outside the psycast system (drones, Anomaly, Biotech's bonds) keeps its name.
    /// </summary>
    [StaticConstructorOnStartup]
    public static class ManaLore
    {
        private struct Rule
        {
            public Regex find;
            public string with;
        }

        // Longest first: "psychically sensitive" before "psychically", "psycasters" before "psycast".
        private static readonly Rule[] Everywhere =
        {
            R("psylink neuroformers", "mana link catalysts"),
            R("psylink neuroformer", "mana link catalyst"),
            R("neuroformers", "mana link catalysts"),
            R("neuroformer", "mana link catalyst"),
            R("psytrainers", "mana imprinters"),
            R("psytrainer", "mana imprinter"),
            R("psychic sensitizers", "mana sensitizers"),
            R("psychic sensitizer", "mana sensitizer"),
            R("psychically hypersensitive", "mana-hypersensitive"),
            R("psychically sensitive", "mana-sensitive"),
            R("psychically dull", "mana-dull"),
            R("psychically deaf", "mana-deaf"),
            R("psychically[- ]conductive", "mana-conductive"),
            R("psy-(?=(deaf|dull|sensitive|hypersensitive)\\b)", "mana-"),
            R("psychic sensitivity", "mana sensitivity"),
            R("psychic breakdown", "mana backlash"),
            R("psychic entropy", "mana strain"),
            R("neural heat", "mana strain"),
            R("psycasters", "mages"),
            R("psycaster", "mage"),
            R("psycasting", "using mana arts"),
            R("psycasts", "mana arts"),
            R("psycast", "mana art"),
            R("psylinks", "mana links"),
            R("psylinked", "mana-linked"),
            R("psylink", "mana link"),
            R("psyfocus", "mana focus"),
        };

        // Only in the psycast family: the psycasts, the conditions they give, the psylink. "Psychic focus" (the Focus
        // psycast's condition) would otherwise read "mana focus", which is psyfocus.
        private static readonly Rule[] InFamily =
        {
            R("psychic powers", "mana arts"),
            R("psychic power", "mana art"),
            R("psychic abilities", "mana arts"),
            R("psychic ability", "mana art"),
            R("psychically", "magically"),
            R("psychic", "arcane"),
        };

        private static Rule R(string phrase, string with) =>
            new Rule { find = new Regex("\\b" + phrase + "\\b", RegexOptions.IgnoreCase), with = with };      // not Compiled: building 21 cost more than the few matches

        // Spans a rewrite never enters: grammar tokens [..], placeholders {..}, rich-text tags <..>.
        private static readonly Regex Protected = new Regex(@"\[[^\]]*\]|\{[^}]*\}|<[^>]*>");

        public static int Rewritten { get; private set; }
        public static long Milliseconds { get; private set; }

        static ManaLore()
        {
            // A mechanic, said whatever the words: the stat is the mage's mana sensitivity too (StatPart_InnateSensitivity).
            StatDef sens = StatDefOf.PsychicSensitivity;
            if (sens != null) sens.description = (sens.description ?? "") + " " + "MO_Sensitivity_StatNote".Translate();
            if (DefDatabase<ThingDef>.GetNamedSilentFail("Apparel_PsychicFoilHelmet") is ThingDef foil) foil.description += " " + "MO_FoilHelmetNote".Translate();

            if (ManaOdysseyMod.Settings?.manaLore == false || LanguageDatabase.activeLanguage != LanguageDatabase.defaultLanguage) return;
            var clock = Stopwatch.StartNew();
            try { Apply(); }
            catch (Exception e) { Log.Error($"{ManaOdysseyMod.LogPrefix} the mana lore could not be applied: {e}"); }
            Milliseconds = clock.ElapsedMilliseconds;
        }

        // ── The pass ───────────────────────────────────────────────────────────────

        private static readonly FieldInfo CachedLabelCap = typeof(Def).GetField("cachedLabelCap", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly Dictionary<Type, FieldInfo[]> fieldsOf = new Dictionary<Type, FieldInfo[]>();
        private static readonly HashSet<object> seen = new HashSet<object>(new SameObject());

        private sealed class SameObject : IEqualityComparer<object>
        {
            public new bool Equals(object a, object b) => ReferenceEquals(a, b);
            public int GetHashCode(object o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
        }

        private static void Apply()
        {
            HashSet<Def> family = Family();
            foreach (Type t in GenDefDatabase.AllDefTypesWithDatabases())
                foreach (Def def in GenDefDatabase.GetAllDefsInDatabaseForDef(t))
                {
                    Visit(def, family.Contains(def), 0);
                    CachedLabelCap?.SetValue(def, default(TaggedString));
                }
            seen.Clear();
            foreach (KeyValuePair<string, LoadedLanguage.KeyedReplacement> k in LanguageDatabase.activeLanguage.keyedReplacements)
                if (k.Value?.value != null && !k.Key.StartsWith("MO_Set_ManaLore")) k.Value.value = Text(k.Value.value, FamilyKey.IsMatch(k.Key));   // the option names the old words
            Items();
        }

        // An interface string of the psycast system's own, where "psychic power" means a psycast (not the Void's).
        private static readonly Regex FamilyKey = new Regex("Psycast|Psylink|Psyfocus|PsychicEntropy|Linking|Neurotrainer|Psytrainer", RegexOptions.IgnoreCase);

        // The two items renamed (the user: their tech pictures stay, "it just need to be mana related"): the psylink
        // neuroformer is the MANA LINK CATALYST, every psytrainer (made by the game at startup, one a psycast) a MANA
        // IMPRINTER. Their names come from the rules; their texts, which the rules cannot mend, are written whole.
        private static void Items()
        {
            if (DefDatabase<ThingDef>.GetNamedSilentFail("PsychicAmplifier") is ThingDef catalyst)
                catalyst.description = "MO_Lore_CatalystDesc".Translate();
            foreach (ThingDef d in DefDatabase<ThingDef>.AllDefsListForReading)
            {
                if (d.comps == null || !d.defName.StartsWith(ThingDefGenerator_Neurotrainer.PsytrainerDefPrefix + "_")) continue;
                AbilityDef art = d.comps.OfType<CompProperties_UseEffect_GainAbility>().FirstOrDefault()?.ability;
                if (art != null) d.description = "MO_Lore_ImprinterDesc".Translate(art.LabelCap.Named("ART"), (art.description ?? "").Named("ARTDESC"));
            }
        }

        /// <summary>The psycasts, what they lay on people, the psylink and its neuroformer.</summary>
        private static HashSet<Def> Family()
        {
            var family = new HashSet<Def>();
            foreach (AbilityDef a in DefDatabase<AbilityDef>.AllDefsListForReading)
            {
                if (!a.IsPsycast) continue;
                family.Add(a);
                if (a.comps == null) continue;
                foreach (AbilityCompProperties c in a.comps)
                    foreach (FieldInfo f in FieldsOf(c.GetType()))
                        if (typeof(HediffDef).IsAssignableFrom(f.FieldType) && f.GetValue(c) is HediffDef h) family.Add(h);
            }
            if (DefDatabase<HediffDef>.GetNamedSilentFail("PsychicAmplifier") is HediffDef link) family.Add(link);
            if (DefDatabase<HediffDef>.GetNamedSilentFail("PsychicLove") is HediffDef love) family.Add(love);      // Word of Love lays it in code
            if (DefDatabase<ThingDef>.GetNamedSilentFail("PsychicAmplifier") is ThingDef former) family.Add(former);
            return family;
        }

        private static FieldInfo[] FieldsOf(Type t)
        {
            if (!fieldsOf.TryGetValue(t, out FieldInfo[] fs))
                fieldsOf[t] = fs = t.GetFields(BindingFlags.Instance | BindingFlags.Public).Where(f => !f.IsInitOnly && !f.IsLiteral).ToArray();
            return fs;
        }

        // A field that holds a name, a path or a key, never text to read.
        private static bool NotText(string name)
        {
            string n = name.ToLowerInvariant();
            return n.Contains("path") || n.Contains("defname") || n.Contains("tag") || n.Contains("key") || n.Contains("sound") || n.Contains("shader")
                || n.Contains("tex") && !n.Contains("text") || n.Contains("class") || n.Contains("packageid") || n.Contains("file") || n.Contains("folder");
        }

        // Text to read has a space, or is one word with no capital inside it ("psylink", "Psyfocus"); a name ("PsycastNoise")
        // or a path is neither.
        private static bool LooksLikeText(string s)
        {
            if (s.IndexOf(' ') >= 0) return true;
            for (int i = 0; i < s.Length; i++)
                if (!(char.IsLetter(s[i]) || s[i] == '-') || i > 0 && char.IsUpper(s[i])) return false;
            return true;
        }

        private enum Kind : byte { Text, Strings, Rules, Walk }
        private struct Slot { public FieldInfo f; public Kind kind; }
        private static readonly Dictionary<Type, Slot[]> slotsOf = new Dictionary<Type, Slot[]>();
        private static readonly Dictionary<Type, bool> walkable = new Dictionary<Type, bool>();

        // The fields of a type that can hold text, sorted out once: numbers, names, paths and other defs are never read.
        private static Slot[] SlotsOf(Type t)
        {
            if (slotsOf.TryGetValue(t, out Slot[] slots)) return slots;
            var list = new List<Slot>();
            foreach (FieldInfo f in FieldsOf(t))
            {
                Type ft = f.FieldType;
                if (ft == typeof(string)) { if (!NotText(f.Name)) list.Add(new Slot { f = f, kind = Kind.Text }); }
                else if (ft == typeof(List<string>)) { if (!NotText(f.Name)) list.Add(new Slot { f = f, kind = f.Name == "rulesStrings" ? Kind.Rules : Kind.Strings }); }
                else if (ft.IsClass && !typeof(Def).IsAssignableFrom(ft) && Walkable(ft))
                {
                    Type inner = ft.IsGenericType ? ft.GetGenericArguments()[0] : null;
                    if (inner == null || !typeof(Def).IsAssignableFrom(inner) && (inner.IsClass && inner != typeof(string)) && (inner.IsAbstract || inner.IsInterface || Walkable(inner)))
                        list.Add(new Slot { f = f, kind = Kind.Walk });
                }
            }
            return slotsOf[t] = list.ToArray();
        }

        private static void Visit(object o, bool family, int depth)
        {
            if (o == null || depth > 16 || !seen.Add(o)) return;      // a quest's nodes go deep
            foreach (Slot slot in SlotsOf(o.GetType()))
            {
                switch (slot.kind)
                {
                    case Kind.Text:
                        if (!(slot.f.GetValue(o) is string s) || s.Length == 0 || !LooksLikeText(s)) break;
                        string to = Text(s, family);
                        if (!ReferenceEquals(to, s)) slot.f.SetValue(o, to);
                        break;
                    case Kind.Strings:
                    case Kind.Rules:
                        if (!(slot.f.GetValue(o) is List<string> list)) break;
                        bool rules = slot.kind == Kind.Rules;
                        for (int i = 0; i < list.Count; i++)
                            if (list[i] != null && (rules || LooksLikeText(list[i]))) list[i] = rules ? RuleText(list[i], family) : Text(list[i], family);
                        break;
                    default:
                        object v = slot.f.GetValue(o);
                        if (v is IList items)
                        {
                            foreach (object item in items)
                                if (item != null && !(item is Def) && Walkable(item.GetType())) Visit(item, family, depth + 1);
                        }
                        else if (v != null && !(v is IEnumerable)) Visit(v, family, depth + 1);
                        break;
                }
            }
        }

        // The game's and the mods' own data classes; never Unity's, the system's or a type's.
        private static bool Walkable(Type t)
        {
            if (!walkable.TryGetValue(t, out bool w)) walkable[t] = w = WalkableType(t);
            return w;
        }

        private static bool WalkableType(Type t)
        {
            if (t.IsPrimitive || t == typeof(string) || typeof(Type).IsAssignableFrom(t) || typeof(Delegate).IsAssignableFrom(t)) return false;
            if (typeof(UnityEngine.Object).IsAssignableFrom(t) || typeof(Graphic).IsAssignableFrom(t)) return false;
            if (t.IsGenericType) return t.GetGenericTypeDefinition() == typeof(List<>);
            string ns = t.Namespace ?? "";
            return !ns.StartsWith("System") && !ns.StartsWith("Unity") && !ns.StartsWith("Mono");
        }

        // A grammar rule "key(conditions)->text": only the text after the arrow is rewritten.
        private static string RuleText(string rule, bool family)
        {
            int arrow = rule.IndexOf("->", StringComparison.Ordinal);
            if (arrow < 0) return rule;
            string text = rule.Substring(arrow + 2), to = Text(text, family);
            return ReferenceEquals(text, to) ? rule : rule.Substring(0, arrow + 2) + to;
        }

        /// <summary>The text with the lore's words; the same instance when nothing changed.</summary>
        public static string Text(string s, bool family)
        {
            if (string.IsNullOrEmpty(s) || s.IndexOf("psy", StringComparison.OrdinalIgnoreCase) < 0 && s.IndexOf("neural heat", StringComparison.OrdinalIgnoreCase) < 0) return s;
            int pos = 0;
            var sb = new System.Text.StringBuilder(s.Length + 16);
            bool changed = false;
            foreach (Match m in Protected.Matches(s))
            {
                changed |= Free(s.Substring(pos, m.Index - pos), family, sb);
                sb.Append(m.Value);
                pos = m.Index + m.Length;
            }
            changed |= Free(s.Substring(pos), family, sb);
            if (!changed) return s;
            Rewritten++;
            return sb.ToString();
        }

        private static bool Free(string part, bool family, System.Text.StringBuilder into)
        {
            string was = part;
            foreach (Rule r in Everywhere) part = r.find.Replace(part, m => Cased(m.Value, r.with));
            if (family) foreach (Rule r in InFamily) part = r.find.Replace(part, m => Cased(m.Value, r.with));
            into.Append(part);
            return !string.Equals(was, part, StringComparison.Ordinal);
        }

        // The case of what it replaces: "Psylink" -> "Mana link", "PSYLINK" -> "MANA LINK".
        private static string Cased(string found, string with)
        {
            if (found.Length > 1 && found.ToUpperInvariant() == found) return with.ToUpperInvariant();
            return char.IsUpper(found[0]) ? char.ToUpperInvariant(with[0]) + with.Substring(1) : with;
        }
    }
}
