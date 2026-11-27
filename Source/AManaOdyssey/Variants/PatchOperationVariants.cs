using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Xml;
using Verse;

namespace ManaOdyssey.Variants
{
    /// <summary>
    /// Makes the affinity VARIANTS out of their parents' Defs, in the game's XML before any Def is built
    /// (Patches/Variants.xml runs it). For each ManaOdyssey.AffinityVariantDef it copies, under the variant's names:
    ///   the parent's coloured elements (the copy keeps the parent's PNG and says how to recolour it: &lt;variant&gt;,
    ///     &lt;role&gt;, &lt;source&gt;; <see cref="Vfx.VfxElementDef"/> does it when it decodes),
    ///   the parent's effects (MO_&lt;Parent&gt;_*), every colour mapped (<see cref="VariantLook.MapColour"/>),
    ///   the parent's spells, with the variant's own name and description, and its RULES applied to their casts,
    ///   the hediffs that play one of the parent's effects (a buff's aura) and the things its spells summon.
    /// So nothing of a variant is on disk but its one Def, and a fix to a parent reaches its variants.
    ///
    /// TWIN of VfxForge/core/variants.js (expandVariants), which makes the same copies for the studio: change both.
    /// The rules (what a variant's casts do differently) are the game's only: the studio does not read casts.
    /// The copies are built by RimWorld as if they had been written, so a hand patch that comes after this one
    /// (Patches/Variants_Overrides.xml) can change any of them.
    /// </summary>
    public class PatchOperationVariants : PatchOperation
    {
        private const string VariantTag = "ManaOdyssey.AffinityVariantDef";
        private const string ElementTag = "ManaOdyssey.Vfx.VfxElementDef";
        private const string VfxTag = "ManaOdyssey.Vfx.VfxDef";
        private const string SpellTag = "ManaOdyssey.SpellDef";

        // RimWorld 1.7's runtime keeps, for queries such as Defs/X[defName="Y"], an index of a node's children by key, and
        // catches it up one changed node at a time: each of the thousands of Defs appended here then walked all the new
        // ones after it, 0.9 s of the next patch that asked (any mod's). Dropped before they are appended, it is built
        // again whole by that next query, in a few milliseconds. A cache of that runtime's own: Unity's (1.6) has no such
        // field, and there is nothing to do there.
        private static readonly FieldInfo ChildKeyIndex = typeof(XmlDocument).GetField("ChildKeyIndex", BindingFlags.Instance | BindingFlags.NonPublic);

        protected override bool ApplyWorker(XmlDocument xml)
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            try { ChildKeyIndex?.SetValue(xml, null); } catch (Exception) { }
            XmlElement root = xml.DocumentElement;
            // Every Def of every mod is here. The few kinds a variant is made out of are picked out ONCE, with their names
            // (each variant used to read the name of all of them twice: two and a half million lookups).
            var variants = new List<XmlElement>();
            var tops = new Tops();
            foreach (XmlNode n in root.ChildNodes)
            {
                if (!(n is XmlElement e)) continue;
                switch (e.Name)
                {
                    case VariantTag: variants.Add(e); break;
                    case ElementTag: tops.elements.Add(new Top(e)); break;
                    case VfxTag: tops.effects.Add(new Top(e)); break;
                    case SpellTag: tops.spells.Add(new Top(e) { affinity = Text(e, "affinity") }); break;
                    case "HediffDef": tops.hediffs.Add(new Top(e)); break;
                    case "ThingDef": tops.things.Add(new Top(e)); break;
                }
            }
            int made = 0;
            foreach (XmlElement v in variants)
            {
                try { made += Expand(root, tops, v); }
                catch (Exception e) { Log.Error($"{ManaOdysseyMod.LogPrefix} variant {Text(v, "defName")}: {e}"); }
            }
            if (Prefs.DevMode && made > 0) Log.Message($"{ManaOdysseyMod.LogPrefix} affinity variants: {made} Defs made out of their parents' in {(System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0} ms.");
            return true;
        }

        // A Def of the document and its defName, read once.
        private struct Top
        {
            public XmlElement node;
            public string name, affinity;
            public Top(XmlElement n) { node = n; name = Text(n, "defName") ?? ""; affinity = null; }
        }

        // The Defs variants are made out of, each kind in the order of the document.
        private sealed class Tops
        {
            public readonly List<Top> elements = new List<Top>(), effects = new List<Top>(), spells = new List<Top>(), hediffs = new List<Top>(), things = new List<Top>();
        }

        // -- XML ---------------------------------------------------------------------

        private static string Text(XmlNode n, string tag)
        {
            XmlNode c = n?[tag];
            return c?.InnerText.Trim();
        }

        private static void SetChild(XmlNode n, string tag, string value)
        {
            XmlNode c = n[tag];
            if (c == null)
            {
                c = n.OwnerDocument.CreateElement(tag);
                n.AppendChild(c);
            }
            c.InnerText = value;
        }

        private static bool IsLeaf(XmlNode n)
        {
            foreach (XmlNode c in n.ChildNodes)
                if (c.NodeType == XmlNodeType.Element) return false;
            return true;
        }

        private static IEnumerable<XmlElement> Elements(XmlNode n)
        {
            foreach (XmlNode c in n.ChildNodes)
                if (c is XmlElement e) yield return e;
        }

        private static bool AnyText(XmlNode n, Predicate<string> test)
        {
            if (n is XmlElement && IsLeaf(n) && test(n.InnerText.Trim())) return true;
            foreach (XmlElement c in Elements(n))
                if (AnyText(c, test)) return true;
            return false;
        }

        private static void Walk(XmlNode n, Action<XmlElement> visit)
        {
            foreach (XmlElement c in Elements(n))
            {
                visit(c);
                Walk(c, visit);
            }
        }

        private static string Num(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);

        private static Dictionary<string, string> Pairs(string text)
        {
            var d = new Dictionary<string, string>();
            if (text.NullOrEmpty()) return d;
            foreach (string part in text.Split(','))
            {
                int i = part.IndexOf(':');
                if (i > 0) d[part.Substring(0, i).Trim()] = part.Substring(i + 1).Trim();
            }
            return d;
        }

        private static float Float(string s, float fallback) =>
            float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;

        // -- names -------------------------------------------------------------------

        // Which of a variant's renames a text is looked up in, by the tag that holds it: an effect and a hediff can
        // share a name (MO_Fire_FlameCloak is both), and a spell's <hediff> is renamed only when that hediff has a copy.
        // An entry of a list (<li>) is looked up by the list's tag: <things> holds things, <cure> hediffs.
        private static string KindOf(string tag, string own)
        {
            switch (tag)
            {
                case "defName": return own;
                case "element": return "element";
                case "lightElement": return "element";
                case "hediff": return "hediff";
                case "cure": return "hediff";
                case "thing": return "thing";
                case "things": return "thing";
                case "casts": return "spell";
                default: return "fx";
            }
        }

        private static void RenameAll(XmlNode n, Dictionary<string, Dictionary<string, string>> names, string own)
        {
            Walk(n, e =>
            {
                if (!IsLeaf(e)) return;
                string t = e.InnerText.Trim();
                if (t.Length == 0) return;
                string tag = e.Name == "li" && e.ParentNode is XmlElement list ? list.Name : e.Name;
                if (names.TryGetValue(KindOf(tag, own), out Dictionary<string, string> m) && m.TryGetValue(t, out string to)) e.InnerText = to;
            });
        }

        private static string VariantElement(string key, string parent, string name) =>
            key + "_" + (name.StartsWith(parent + "_") ? name.Substring(parent.Length + 1) : name);

        private static string VariantDef(string key, string parent, string name)
        {
            string spell = "MO_Spell_" + parent + "_", own = "MO_" + parent + "_";
            if (name.StartsWith(spell)) return "MO_Spell_" + key + "_" + name.Substring(spell.Length);
            if (name.StartsWith(own)) return "MO_" + key + "_" + name.Substring(own.Length);
            return "MO_" + key + "_" + (name.StartsWith("MO_") ? name.Substring(3) : name);
        }

        // -- the expansion -----------------------------------------------------------

        private int Expand(XmlElement root, Tops tops, XmlElement vNode)
        {
            string key = Text(vNode, "defName"), parent = Text(vNode, "parent");
            if (key.NullOrEmpty() || parent.NullOrEmpty()) return 0;
            VariantLook look = VariantLook.FromXml(vNode["look"], key);
            Dictionary<string, string> roles = Pairs(Text(vNode, "elements"));
            string word = Text(vNode, "word") ?? key.ToLowerInvariant();
            var own = new Dictionary<string, (string label, string description)>();
            XmlNode spellNames = vNode["spells"];
            if (spellNames != null)
                foreach (XmlElement li in Elements(spellNames))
                    own[Text(li, "spell") ?? ""] = (Text(li, "label"), Text(li, "description"));

            var els = new List<XmlElement>();
            var fxs = new List<XmlElement>();
            var spells = new List<XmlElement>();
            var hediffs = new List<XmlElement>();
            var things = new List<XmlElement>();
            var parentFx = new HashSet<string>();
            string prefix = "MO_" + parent + "_";
            foreach (Top t in tops.elements) if (roles.ContainsKey(t.name)) els.Add(t.node);
            foreach (Top t in tops.effects) if (t.name.StartsWith(prefix)) { fxs.Add(t.node); parentFx.Add(t.name); }
            foreach (Top t in tops.spells) if (t.affinity == parent) spells.Add(t.node);
            var wanted = new HashSet<string>();
            foreach (XmlElement s in spells)
                Walk(s, e => { if (e.Name == "thing" && IsLeaf(e)) wanted.Add(e.InnerText.Trim()); });
            foreach (Top t in tops.hediffs) if (t.name.StartsWith(prefix) && AnyText(t.node, x => parentFx.Contains(x))) hediffs.Add(t.node);
            foreach (Top t in tops.things) if (wanted.Contains(t.name) && t.node.Attributes?["Abstract"] == null) things.Add(t.node);
            var names = new Dictionary<string, Dictionary<string, string>>
            {
                ["element"] = new Dictionary<string, string>(), ["fx"] = new Dictionary<string, string>(), ["spell"] = new Dictionary<string, string>(),
                ["hediff"] = new Dictionary<string, string>(), ["thing"] = new Dictionary<string, string>(),
            };
            foreach (XmlElement n in els) names["element"][Text(n, "defName")] = VariantElement(key, parent, Text(n, "defName"));
            foreach (XmlElement n in fxs) names["fx"][Text(n, "defName")] = VariantDef(key, parent, Text(n, "defName"));
            foreach (XmlElement n in spells) names["spell"][Text(n, "defName")] = VariantDef(key, parent, Text(n, "defName"));
            foreach (XmlElement n in hediffs) names["hediff"][Text(n, "defName")] = VariantDef(key, parent, Text(n, "defName"));
            foreach (XmlElement n in things) names["thing"][Text(n, "defName")] = VariantDef(key, parent, Text(n, "defName"));

            var rules = new Rules(vNode["rules"]);
            int made = 0;
            XmlElement Copy(XmlElement n, string kind)
            {
                var c = (XmlElement)n.CloneNode(true);
                c.RemoveAttribute("Name");                   // a copy is nobody's parent
                RenameAll(c, names, kind);
                root.AppendChild(c);
                made++;
                return c;
            }

            foreach (XmlElement n in els)
            {
                string src = Text(n, "defName");
                XmlElement c = Copy(n, "element");
                SetChild(c, "variant", key);
                SetChild(c, "role", roles[src]);
                SetChild(c, "source", src);
            }
            foreach (XmlElement n in fxs)
            {
                string src = Text(n, "defName");
                int shell = ShellOf(look, key, src);
                if (CopyLayers)
                {
                    XmlElement whole = Copy(n, "fx");
                    MapLayerColours(look, roles, whole["layers"], shell);
                    MapFormColours(look, whole, shell);
                    continue;
                }
                // Everything of the effect but its layers: those are the parent's, renamed and recoloured the first time
                // the effect is asked for (LayersOf, from VfxDef.EnsureBuilt). Copied here they were most of what a
                // variant weighs in XML (800,000 nodes for the 48), and of what loading the mod cost.
                var c = (XmlElement)n.CloneNode(false);
                foreach (XmlNode child in n.ChildNodes)
                    if (!(child is XmlElement ce && ce.Name == "layers")) c.AppendChild(child.CloneNode(true));
                c.RemoveAttribute("Name");
                RenameAll(c, names, "fx");
                MapFormColours(look, c, shell);
                SetChild(c, "variantOf", src);
                SetChild(c, "variant", key);
                root.AppendChild(c);
                made++;
            }
            // Who uses a hediff or a thing: in the variant, its label and description are that spell's.
            var user = new Dictionary<string, string>();
            foreach (XmlElement s in spells)
            {
                string sName = Text(s, "defName");
                Walk(s, e => { if ((e.Name == "hediff" || e.Name == "thing") && IsLeaf(e) && !user.ContainsKey(e.InnerText.Trim())) user[e.InnerText.Trim()] = sName; });
            }
            foreach (XmlElement n in hediffs)
            {
                XmlElement c = Copy(n, "hediff");
                Relabel(c, n, user, own, word);
                MapLabelColour(look, c);
                XmlNode comps = c["comps"];
                if (comps != null)
                    foreach (XmlElement li in Elements(comps)) rules.ApplyTo(li, null);
                rules.ApplyToHediff(c);
            }
            foreach (XmlElement n in things)
            {
                XmlElement c = Copy(n, "thing");
                Relabel(c, n, user, own, word);
            }
            foreach (XmlElement n in spells)
            {
                string src = Text(n, "defName");
                XmlElement c = Copy(n, "spell");
                SetChild(c, "affinity", key);
                if (own.TryGetValue(src, out var name) && !name.label.NullOrEmpty())
                {
                    SetChild(c, "label", name.label);
                    SetChild(c, "description", name.description ?? "");
                }
                rules.ApplyToSpell(c, key);
            }
            return made;
        }

        private static void Relabel(XmlElement copy, XmlElement original, Dictionary<string, string> user, Dictionary<string, (string label, string description)> own, string word)
        {
            if (user.TryGetValue(Text(original, "defName") ?? "", out string spell) && own.TryGetValue(spell, out var name) && !name.label.NullOrEmpty())
            {
                SetChild(copy, "label", name.label);
                SetChild(copy, "description", name.description ?? "");
            }
            else SetChild(copy, "label", (word + " " + (Text(original, "label") ?? "")).Trim());
        }

        // Which of the variant's shells an effect wears (-1: it has none), from the PARENT effect's name.
        private static int ShellOf(VariantLook look, string key, string parentFx) =>
            look.shells.Count > 0 ? (int)(VariantLook.Crc32(key + "/" + parentFx) % (uint)look.shells.Count) : -1;

        /// <summary>
        /// Testing only (command line -moCopyVariantEffects): a variant's effects are whole copies made here, layers and
        /// all, as they were before 2026-11-24. The bench compares the two ways effect by effect (scenario variant_effects).
        /// </summary>
        private static readonly bool CopyLayers = GenCommandLine.CommandLineArgPassed("moCopyVariantEffects");

        // What a variant's layers are made with, worked out once a variant, at run time, as Expand works it out.
        private sealed class Derivation
        {
            public VariantLook look;
            public Dictionary<string, string> roles;
            public Dictionary<string, Dictionary<string, string>> names;
        }
        private static readonly Dictionary<string, Derivation> derivations = new Dictionary<string, Derivation>();

        private static Derivation DerivationOf(AffinityVariantDef v)
        {
            lock (derivations)
            {
                if (derivations.TryGetValue(v.defName, out Derivation d)) return d;
                string key = v.defName, parent = v.parent, prefix = "MO_" + parent + "_";
                d = new Derivation { look = v.Look, roles = Pairs(v.elements?.Trim()) };
                d.names = new Dictionary<string, Dictionary<string, string>>
                {
                    ["element"] = new Dictionary<string, string>(), ["fx"] = new Dictionary<string, string>(), ["spell"] = new Dictionary<string, string>(),
                    ["hediff"] = new Dictionary<string, string>(), ["thing"] = new Dictionary<string, string>(),
                };
                // the parent's own elements and effects: what was in the document before any variant was made
                foreach (Vfx.VfxElementDef e in DefDatabase<Vfx.VfxElementDef>.AllDefsListForReading)
                    if (e.variant.NullOrEmpty() && d.roles.ContainsKey(e.defName)) d.names["element"][e.defName] = VariantElement(key, parent, e.defName);
                foreach (Vfx.VfxDef fx in DefDatabase<Vfx.VfxDef>.AllDefsListForReading)
                    if (fx.variantOf.NullOrEmpty() && fx.defName.StartsWith(prefix)) d.names["fx"][fx.defName] = VariantDef(key, parent, fx.defName);
                derivations[v.defName] = d;
                return d;
            }
        }

        /// <summary>
        /// A variant's effect out of its parent's: the parent's layers (a fresh copy, under one element named "layers")
        /// renamed and recoloured in place, exactly as Expand did when it copied them into the document. Any thread.
        /// </summary>
        internal static void LayersOf(AffinityVariantDef v, XmlNode layers, string parentFx)
        {
            Derivation d = DerivationOf(v);
            RenameAll(layers, d.names, "fx");
            MapLayerColours(d.look, d.roles, layers, ShellOf(d.look, v.defName, parentFx));
        }

        /// <summary>Every colour of an effect's layers, layer by layer (core/variants.js, mapEffectColours).</summary>
        private static void MapLayerColours(VariantLook look, Dictionary<string, string> roles, XmlNode layers, int shell)
        {
            if (layers != null)
            foreach (XmlElement li in Elements(layers))
            {
                string element = Text(li, "element") ?? "";
                string mode = Text(li, "mode") ?? "Post";
                bool ownElement = roles.ContainsKey(element);
                string how = ownElement ? "neutral" : mode == "Add" || mode == "OverAdd" ? "light" : "sprite";
                void Map(XmlNode node, string h)
                {
                    if (node != null) node.InnerText = look.MapColours(node.InnerText, h, shell);
                }
                Map(li["color"], how);
                Map(li["glowColor"], ownElement ? "neutral" : "light");
                XmlNode emitter = li["emitter"];
                if (emitter != null) Map(emitter["colorOverLife"], how);
            }
        }

        // A form's colours (Vfx/VfxGround.cs): its body as a solid thing, its halo and heart as light.
        private static void MapFormColours(VariantLook look, XmlElement fx, int shell)
        {
            XmlNode form = fx["form"];
            if (form != null)
            {
                foreach (string tag in new[] { "fill", "glow", "core" })
                {
                    XmlNode c = form[tag];
                    if (c != null) c.InnerText = look.MapColours(c.InnerText, tag == "fill" ? "sprite" : "light", shell);
                }
            }
        }

        /// <summary>A hediff's label colour in the health tab, "(r, g, b)", mapped as a solid colour.</summary>
        private static void MapLabelColour(VariantLook look, XmlElement hediff)
        {
            XmlNode c = hediff["defaultLabelColor"];
            if (c == null) return;
            string[] p = c.InnerText.Trim().Trim('(', ')').Split(',');
            if (p.Length < 3) return;
            string hex = VariantLook.ToHex(Float(p[0], 1f), Float(p[1], 1f), Float(p[2], 1f));
            float[] m = VariantLook.Hex(look.MapColour(hex, "sprite"));
            // A label is read on the dark tab: a colour turned dark (a black fire) would not be.
            float lum = m[0] * 0.2126f + m[1] * 0.7152f + m[2] * 0.0722f;
            if (lum < 0.35f) for (int i = 0; i < 3; i++) m[i] = m[i] * 0.4f + 0.6f;
            c.InnerText = $"({Num(m[0])}, {Num(m[1])}, {Num(m[2])})";
        }

        // -- the rules ---------------------------------------------------------------

        /// <summary>
        /// What a variant's casts do differently (the &lt;rules&gt; of its Def), laid on the copies of its parent's
        /// casts: the damage types (an effect that names none deals Flame, or what its class says with
        /// <see cref="DefaultDamageAttribute"/>), multipliers, values forced or added, a hediff laid on whatever its
        /// effects harm (onHit), what its zones become. A rule only touches a field the effect's class has.
        /// </summary>
        private class Rules
        {
            private readonly Dictionary<string, string> damage, set;
            private readonly Dictionary<string, float> scale = new Dictionary<string, float>(), add = new Dictionary<string, float>();
            private readonly string onHitHediff, onHitSeverity, onHitFilth;
            private readonly XmlNode zone;
            // The spell whose effects are being read is a GIFT (cast on the caster or on their side): "buffDuration" is its hediffs' only.
            private bool gift;

            public Rules(XmlNode node)
            {
                damage = Pairs(Text(node, "damage"));
                set = Pairs(Text(node, "set"));
                foreach (var kv in Pairs(Text(node, "scale"))) scale[kv.Key] = Float(kv.Value, 1f);
                foreach (var kv in Pairs(Text(node, "add"))) add[kv.Key] = Float(kv.Value, 0f);
                XmlNode hit = node?["onHit"];
                onHitHediff = Text(hit, "hediff");
                onHitSeverity = Text(hit, "severity") ?? "1";
                onHitFilth = Text(hit, "filth");
                zone = node?["zone"];
            }

            // A scale's key and the fields it multiplies (on any class that has them; "Class.field" on that class only).
            private static readonly Dictionary<string, string[]> ScaleFields = new Dictionary<string, string[]>
            {
                ["damage"] = new[] { "damage" }, ["stun"] = new[] { "stun", "wallStun" }, ["stagger"] = new[] { "stagger" },
                ["knockback"] = new[] { "distance", "push" }, ["radius"] = new[] { "radius" }, ["duration"] = new[] { "duration" },
                ["count"] = new[] { "hits", "SpellEffect_Barrage.count" },
                ["leech"] = new[] { "leech" },
                ["heal"] = new[] { "SpellEffect_Heal.amount", "HediffCompProperties_Regen.amount" },
                // Time's divergents (2026-11-24). A "+" before a field: only where it is above 0 (a price or a harm, never a
                // gain: Time Steal's years given BACK to the caster and Rejuvenate's years taken off are left as they are).
                ["years"] = new[] { "+SpellEffect_Age.casterYears" }, ["aging"] = new[] { "+SpellEffect_Age.years" },
                ["stopDuration"] = new[] { "SpellEffect_StopAll.duration" }, ["rewind"] = new[] { "SpellEffect_Rewind.seconds" },
                ["buffPower"] = new[] { "+HediffCompProperties_Borrowed.skillLevels", "+HediffCompProperties_Borrowed.coreStages" },
            };

            private float Scale(string key) => scale.TryGetValue(key, out float v) ? v : 1f;

            // A scale's key whose value DIVIDES these fields: "count" strikes more often where an effect strikes on a clock
            // (a zone, a lance, a cone, a beam, a flurry: three times as many hits, each a third as hard, with damage:0.33).
            private static readonly Dictionary<string, string[]> ScaleInverse = new Dictionary<string, string[]>
            {
                ["count"] = new[] { "SpellEffect_Zone.interval", "SpellEffect_Lance.interval", "SpellEffect_Cone.interval", "SpellEffect_Beam.interval", "SpellEffect_Flurry.interval" },
            };

            // A rule's key that is not a field's name: what it means on the classes that have that field instead.
            private static readonly Dictionary<string, string> Aliases = new Dictionary<string, string> { ["chain"] = "jumps" };

            private static FieldInfo Named(Type type, string key, out string name)
            {
                name = key;
                FieldInfo f = Field(type, key);
                if (f == null && Aliases.TryGetValue(key, out string alias) && (f = Field(type, alias)) != null) name = alias;
                return f;
            }

            // A value set on a field: "true" on a count means without end (a flight that pierces everyone).
            private static string SetValue(FieldInfo f, string value) => f.FieldType == typeof(int) && value == "true" ? "99" : value;

            // Damage types that harm no one (a stun, an EMP, water on a fire): a damage map's "*" leaves them as they are.
            private static readonly HashSet<string> NotHarm = new HashSet<string> { "Stun", "EMP", "Extinguish", "Smoke" };

            private static readonly Dictionary<Type, object> Blank = new Dictionary<Type, object>();

            private static float Default(Type type, FieldInfo f)
            {
                if (!Blank.TryGetValue(type, out object o))
                {
                    try { o = Activator.CreateInstance(type); } catch { o = null; }
                    Blank[type] = o;
                }
                return o != null && f.FieldType == typeof(float) ? (float)f.GetValue(o) : 0f;
            }

            private static FieldInfo Field(Type type, string name)
            {
                FieldInfo f = type.GetField(name, BindingFlags.Public | BindingFlags.Instance);
                return f != null && (f.FieldType == typeof(float) || f.FieldType == typeof(bool) || f.FieldType == typeof(int) || typeof(Def).IsAssignableFrom(f.FieldType)) ? f : null;
            }

            /// <summary>The rules on one effect (or hediff comp) of a cast, by its class.</summary>
            public void ApplyTo(XmlElement li, string zoneKind)
            {
                string cls = li.GetAttribute("Class");
                if (cls.NullOrEmpty()) return;
                Type type = GenTypes.GetTypeInAnyAssembly(cls);
                if (type == null) return;

                FieldInfo dmg = Field(type, "damageDef");
                if (dmg != null && damage.Count > 0)
                {
                    string now = Text(li, "damageDef") ?? (type.GetCustomAttribute<DefaultDamageAttribute>(true)?.def ?? "Flame");
                    if (damage.TryGetValue(now, out string to) || (!NotHarm.Contains(now) && damage.TryGetValue("*", out to))) SetChild(li, "damageDef", to);
                }
                foreach (var kv in scale)
                {
                    if (ScaleInverse.TryGetValue(kv.Key, out string[] inverse) && kv.Value > 0f)
                        foreach (string spec in inverse)
                        {
                            int dot = spec.IndexOf('.');
                            if (type.Name != spec.Substring(0, dot)) continue;
                            string name = spec.Substring(dot + 1);
                            FieldInfo f = Field(type, name);
                            if (f == null || f.FieldType != typeof(float)) continue;
                            SetChild(li, name, Num(Float(Text(li, name), Default(type, f)) / kv.Value));
                        }
                    if (!ScaleFields.TryGetValue(kv.Key, out string[] fields)) continue;
                    foreach (string raw in fields)
                    {
                        bool above0 = raw[0] == '+';
                        string spec = above0 ? raw.Substring(1) : raw;
                        string name = spec;
                        int dot = spec.IndexOf('.');
                        if (dot > 0)
                        {
                            if (type.Name != spec.Substring(0, dot)) continue;
                            name = spec.Substring(dot + 1);
                        }
                        FieldInfo f = Field(type, name);
                        if (f == null) continue;
                        if (above0 && Float(Text(li, name), f.FieldType == typeof(int) ? DefaultInt(type, f) : Default(type, f)) <= 0f) continue;
                        if (f.FieldType == typeof(int))
                        {
                            int n = (int)Math.Round(Float(Text(li, name), DefaultInt(type, f)) * kv.Value);
                            SetChild(li, name, Math.Max(1, n).ToString(CultureInfo.InvariantCulture));
                            continue;
                        }
                        if (f.FieldType != typeof(float)) continue;
                        float v = Float(Text(li, name), Default(type, f));
                        SetChild(li, name, Num(v * kv.Value));
                    }
                }
                // A hediff laid by a spell: the one stop that is a hediff (Freeze Frame) lasts by "stopDuration", a gift's by "buffDuration".
                if (type.Name == "SpellEffect_Hediff")
                {
                    float by = (Text(li, "hediff") ?? "").EndsWith("_FrozenInTime") ? Scale("stopDuration") : gift ? Scale("buffDuration") : 1f;
                    if (by != 1f) SetChild(li, "duration", Num(Float(Text(li, "duration"), Default(type, Field(type, "duration"))) * by));
                }
                SetAndAdd(li, type);
                if ((!onHitHediff.NullOrEmpty() || !onHitFilth.NullOrEmpty()) && type.GetField("onHit", BindingFlags.Public | BindingFlags.Instance) != null)
                {
                    // The spell's own mark is kept: it goes on as the new one's `also`.
                    XmlNode old = li["onHit"];
                    if (old != null) li.RemoveChild(old);
                    XmlElement hit = li.OwnerDocument.CreateElement("onHit");
                    if (!onHitHediff.NullOrEmpty())
                    {
                        SetChild(hit, "hediff", onHitHediff);
                        SetChild(hit, "severity", onHitSeverity);
                    }
                    if (!onHitFilth.NullOrEmpty()) SetChild(hit, "filth", onHitFilth);
                    if (old is XmlElement kept)
                    {
                        XmlElement also = li.OwnerDocument.CreateElement("also");
                        foreach (XmlNode c in kept.ChildNodes.Cast<XmlNode>().ToList()) also.AppendChild(c);
                        hit.AppendChild(also);
                    }
                    li.AppendChild(hit);
                }
                if (zone != null && type.Name == "SpellEffect_Zone")
                {
                    string d = Text(zone, "damage"), h = Text(zone, "hediff");
                    if (!d.NullOrEmpty()) SetChild(li, "damageDef", d);
                    if (!h.NullOrEmpty()) SetChild(li, "hediff", h);
                    string dur = Text(zone, "duration");
                    if (!dur.NullOrEmpty())
                    {
                        FieldInfo f = Field(type, "duration");
                        if (f != null) SetChild(li, "duration", Num(Float(Text(li, "duration"), Default(type, f)) * Float(dur, 1f)));
                    }
                    string iv = Text(zone, "interval");
                    if (!iv.NullOrEmpty()) SetChild(li, "interval", iv);
                    if (Text(zone, "alliesOnly") == "true" && Field(type, "alliesOnly") != null) SetChild(li, "alliesOnly", "true");
                    if (Text(zone, "enemiesOnly") == "true" && Field(type, "enemiesOnly") != null) SetChild(li, "enemiesOnly", "true");
                }
                // The effects one carries inside it (a barrage's strikes) follow the same rules.
                XmlNode nested = li["effects"];
                if (nested != null)
                    foreach (XmlElement inner in Elements(nested)) ApplyTo(inner, zoneKind);
            }

            // The rules' set and add on one element of a cast, by its class: an effect, or a flight.
            private void SetAndAdd(XmlElement li, Type type)
            {
                foreach (var kv in set)
                {
                    FieldInfo f = Named(type, kv.Key, out string name);
                    if (f != null) SetChild(li, name, SetValue(f, kv.Value));
                }
                foreach (var kv in add)
                {
                    FieldInfo f = Named(type, kv.Key, out string name);
                    if (f == null) continue;
                    if (f.FieldType == typeof(float))
                    {
                        float v = Math.Max(0f, Float(Text(li, name), Default(type, f)));
                        SetChild(li, name, Num(v + kv.Value));
                    }
                    else if (f.FieldType == typeof(int))
                    {
                        int v = Math.Max(0, (int)Math.Round(Float(Text(li, name), DefaultInt(type, f))));
                        SetChild(li, name, ((int)Math.Round(v + kv.Value)).ToString(CultureInfo.InvariantCulture));
                    }
                }
            }

            private static int DefaultInt(Type type, FieldInfo f)
            {
                if (!Blank.TryGetValue(type, out object o))
                {
                    try { o = Activator.CreateInstance(type); } catch { o = null; }
                    Blank[type] = o;
                }
                return o != null && f.FieldType == typeof(int) ? (int)f.GetValue(o) : 0;
            }

            /// <summary>The rules on a copied spell: its cast's cost and times, then every effect of its cast.</summary>
            public void ApplyToSpell(XmlElement spell, string key)
            {
                if (scale.TryGetValue("range", out float rf))
                {
                    string r = Text(spell, "range");
                    if (!r.NullOrEmpty()) SetChild(spell, "range", Num(Float(r, 0f) * rf));
                }
                XmlNode cast = spell["cast"];
                if (cast == null) return;
                SpellTier tier = SpellTier.Novice;
                Enum.TryParse(Text(spell, "tier") ?? "Novice", out tier);
                if (scale.TryGetValue("mana", out float mf))
                {
                    // a cost the parent names is scaled here; its tier's cost is scaled when it is read (the player's table)
                    float m = Float(Text(cast, "mana"), -1f);
                    if (m < 0f) SetChild(cast, "manaFactor", Num(mf));
                    else SetChild(cast, "mana", Num((float)Math.Round(m * mf)));
                }
                if (scale.TryGetValue("castTime", out float cf))
                {
                    float c = Float(Text(cast, "castTime"), -1f);
                    if (c < 0f) SetChild(cast, "castTimeFactor", Num(cf));
                    else SetChild(cast, "castTime", Num(c * cf));
                }
                if (scale.TryGetValue("cooldown", out float kf))
                {
                    string c = Text(cast, "cooldown");
                    if (!c.NullOrEmpty()) SetChild(cast, "cooldown", Num(Float(c, 0f) * kf));
                }
                // How its flights fly (a flight that goes on through everyone).
                XmlNode flights = cast["flights"];
                if (flights != null)
                    foreach (XmlElement li in Elements(flights)) SetAndAdd(li, typeof(SpellFlight));
                XmlNode effects = cast["effects"];
                if (effects == null) return;
                gift = Text(cast, "who") == "Allies" || Text(cast, "aim") == "Self";
                foreach (XmlElement li in Elements(effects)) ApplyTo(li, null);
                gift = false;
                // A stop that is HELD (Stasis Field) is held that much longer or shorter.
                string held = Text(cast, "channel");
                if (Scale("stopDuration") != 1f && !held.NullOrEmpty() && Elements(effects).Any(e => e.GetAttribute("Class").EndsWith("SpellEffect_StopAll")))
                    SetChild(cast, "channel", Num(Float(held, 0f) * Scale("stopDuration")));
            }

            /// <summary>
            /// "buffPower" on a copied hediff that is a gift (isBad false): what its stages give is that much more, a
            /// factor by its distance from 1, an offset whole.
            /// </summary>
            public void ApplyToHediff(XmlElement hediff)
            {
                float f = Scale("buffPower");
                XmlNode stages = hediff["stages"];
                if (f == 1f || stages == null || Text(hediff, "isBad") != "false") return;
                foreach (XmlElement stage in Elements(stages))
                {
                    if (stage["statFactors"] != null)
                        foreach (XmlElement n in Elements(stage["statFactors"])) n.InnerText = Num(1f + (Float(n.InnerText, 1f) - 1f) * f);
                    if (stage["statOffsets"] != null)
                        foreach (XmlElement n in Elements(stage["statOffsets"])) n.InnerText = Num(Float(n.InnerText, 0f) * f);
                }
            }
        }
    }

    /// <summary>
    /// The damage type a cast effect deals when it names none (Flame unless it says otherwise): what a variant's
    /// damage map reads to know what it is replacing. Keep it in step with the effect's own `damageDef ?? ...`.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = true)]
    public class DefaultDamageAttribute : Attribute
    {
        public readonly string def;
        public DefaultDamageAttribute(string def) { this.def = def; }
    }
}
