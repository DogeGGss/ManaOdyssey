using System;
using System.Collections.Generic;
using System.Text;
using ManaOdyssey.Core;
using UnityEngine;
using Verse;

namespace ManaOdyssey.Forge
{
    /// <summary>The shapes a link of a spell of one's own can take (the page's FORMS).</summary>
    public enum Form : byte { Bolt, Burst, Beam, Cone, Wall, Zone, Rain, Strike, Dash, Aura }

    /// <summary>One link of a spell of one's own: its affinity, its form, the spell whose picture it wears, its dials.</summary>
    public sealed class SpellLink : IExposable
    {
        public string affinity = AffinityBook.ManaKey;
        public Form form;
        /// <summary>The defName of the spell it looks like (one of that affinity's spells of that form).</summary>
        public string look;
        /// <summary>-2 very focused (stronger, smaller) to 2 very wide.</summary>
        public int focus;
        /// <summary>Which stop of its form's dial (<see cref="Spellforge.DialOf"/>).</summary>
        public int n;
        /// <summary>0 none, 1 or 2: one of its affinity's two riders.</summary>
        public int rider;
        /// <summary>The first link's style (a bolt thrown, from the sky, from all round; a burst placed or around the mage), or an aura's gift.</summary>
        public int style;

        public SpellDef Look => look == null ? null : DefDatabase<SpellDef>.GetNamedSilentFail(look);
        public SpellLink Copy() => (SpellLink)MemberwiseClone();

        public void ExposeData()
        {
            Scribe_Values.Look(ref affinity, "affinity");
            Scribe_Values.Look(ref form, "form");
            Scribe_Values.Look(ref look, "look");
            Scribe_Values.Look(ref focus, "focus");
            Scribe_Values.Look(ref n, "n");
            Scribe_Values.Look(ref rider, "rider");
            Scribe_Values.Look(ref style, "style");
        }
    }

    /// <summary>
    /// A spell of one's own (the SPELLFORGE): one to three links, a tier, a speed and a name. It is nothing else: the
    /// SpellDef the game casts is made from it (<see cref="SpellComposer"/>) whenever a game is loaded.
    /// </summary>
    public sealed class SpellRecipe : IExposable
    {
        /// <summary>Its number in the game (<see cref="GameComponent_Spellforge"/>); -1 while it is only being shaped.</summary>
        public int id = -1;
        public int tier;
        /// <summary>-2 very quick to 2 very heavy: slower to cast, harder hitting.</summary>
        public int speed;
        /// <summary>The three words of its name chosen by hand; null where the word is worked out from the chain.</summary>
        public List<string> words = new List<string> { null, null, null };
        public List<SpellLink> links = new List<SpellLink>();
        /// <summary>The mage who inscribed it.</summary>
        public Pawn owner;

        public string DefName => "MO_Forged_" + id;
        public SpellLink this[int i] => links[i];
        public int Count => links.Count;

        public SpellRecipe Copy()
        {
            var r = (SpellRecipe)MemberwiseClone();
            r.words = new List<string>(words);
            r.links = new List<SpellLink>();
            foreach (SpellLink l in links) r.links.Add(l.Copy());
            return r;
        }

        /// <summary>Same chain, dials, tier, speed and name: the window knows a spell of the book is being looked at again.</summary>
        public bool SameAs(SpellRecipe o)
        {
            if (o == null || o.tier != tier || o.speed != speed || o.links.Count != links.Count) return false;
            for (int i = 0; i < 3; i++) if (Spellforge.WordsOf(this)[i] != Spellforge.WordsOf(o)[i]) return false;
            for (int i = 0; i < links.Count; i++)
            {
                SpellLink a = links[i], b = o.links[i];
                if (a.affinity != b.affinity || a.form != b.form || a.look != b.look || a.focus != b.focus || a.n != b.n || a.rider != b.rider || a.style != b.style) return false;
            }
            return true;
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref id, "id", -1);
            Scribe_Values.Look(ref tier, "tier");
            Scribe_Values.Look(ref speed, "speed");
            Scribe_Collections.Look(ref words, "words", LookMode.Value);
            Scribe_Collections.Look(ref links, "links", LookMode.Deep);
            Scribe_References.Look(ref owner, "owner");
            if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                if (words == null) words = new List<string>();
                while (words.Count < 3) words.Add(null);
                for (int i = 0; i < words.Count; i++) if (words[i] == "") words[i] = null;
                if (links == null) links = new List<SpellLink>();
                links.RemoveAll(l => l == null);
            }
        }
    }

    /// <summary>
    /// THE SPELLFORGE'S RULES, the game's twin of the page that designed it (AManaOdyssey-Dev/VfxForge/studio/
    /// spellforge.html: FORMS, dialOf, stylesOf, formAllowed, RIDERS, the names, numbersOf, describe): CHANGE BOTH.
    /// Every number is a placeholder (mine). A link's LOOK is one of its affinity's own spells of its form, read off the
    /// spell's &lt;cast&gt; as the page reads it (<see cref="FormOf"/>): only the plain shapes, so what heals, summons,
    /// raises the dead, builds a real wall, teleports or stops time stays in the trees.
    /// </summary>
    public static class Spellforge
    {
        public const int MaxLinks = 3;
        /// <summary>What inscribing a spell of each tier costs, as a tree spell of that tier does.</summary>
        public static int[] LearnCost => Core.MagicTree.LearnCost;
        /// <summary>A cast's damage at level 1, by tier, and its cooldown, by tier.</summary>
        public static readonly float[] Power = { 10f, 18f, 30f, 48f, 75f, 115f, 175f };
        public static readonly float[] CooldownByTier = { 2f, 4f, 8f, 14f, 24f, 40f, 90f };
        /// <summary>How a chain shares its power among its links.</summary>
        public static readonly float[][] Shares = { new[] { 1f }, new[] { 0.65f, 0.35f }, new[] { 0.5f, 0.3f, 0.2f } };
        /// <summary>A circle held out in front, by tier: its scale and how far ahead it stands.</summary>
        public static readonly Vector2[] Stand = { new Vector2(0.75f, 0.8f), new Vector2(0.62f, 0.85f), new Vector2(0.54f, 0.95f), new Vector2(0.44f, 1.05f), new Vector2(0.38f, 1.15f), new Vector2(0.33f, 1.25f), new Vector2(0.29f, 1.35f) };

        // ── The forms ────────────────────────────────────────────────────────

        public sealed class FormInfo
        {
            public Form key;
            /// <summary>Its damage against a bolt's.</summary>
            public float k;
            /// <summary>Its range at Novice (two more a tier); 0 for a form that is not aimed far.</summary>
            public float reach;
            /// <summary>Its cooldown against its tier's.</summary>
            public float cd;
            public bool held;
            public int[] values;
            public int start;
            public string unit;
        }

        public static readonly FormInfo[] Forms =
        {
            new FormInfo { key = Form.Bolt, k = 1f, reach = 20f, cd = 1f, values = new[] { 1, 2, 3, 5, 8, 12 }, start = 0, unit = "" },
            new FormInfo { key = Form.Burst, k = 0.85f, reach = 22f, cd = 1.2f, values = new[] { 1, 2, 3, 4, 5 }, start = 0, unit = "" },
            new FormInfo { key = Form.Beam, k = 0.45f, reach = 18f, cd = 1.5f, held = true, values = new[] { 1, 2, 3, 4, 6 }, start = 2, unit = "s" },
            new FormInfo { key = Form.Cone, k = 0.4f, reach = 7f, cd = 1f, held = true, values = new[] { 1, 2, 3, 4, 6 }, start = 1, unit = "s" },
            new FormInfo { key = Form.Wall, k = 0.25f, reach = 18f, cd = 2f, values = new[] { 3, 5, 7, 9, 13 }, start = 3, unit = "cells" },
            new FormInfo { key = Form.Zone, k = 0.22f, reach = 20f, cd = 2.5f, values = new[] { 4, 8, 12, 20, 30 }, start = 1, unit = "s" },
            new FormInfo { key = Form.Rain, k = 1.1f, reach = 24f, cd = 2f, values = new[] { 3, 5, 8, 12, 20 }, start = 2, unit = "" },
            new FormInfo { key = Form.Strike, k = 1.25f, reach = 0f, cd = 0.7f, values = new[] { 1, 2, 3, 5, 8 }, start = 0, unit = "" },
            new FormInfo { key = Form.Dash, k = 0.6f, reach = 0f, cd = 1.5f, values = new[] { 4, 6, 8, 10, 14 }, start = 1, unit = "cells" },
            new FormInfo { key = Form.Aura, k = 0f, reach = 0f, cd = 3f, values = new[] { 10, 20, 30, 45, 60 }, start = 1, unit = "s" },
        };

        public static FormInfo Of(Form f) => Forms[(int)f];
        public static string Label(Form f) => ("MO_Forge_Form_" + f).Translate();
        /// <summary>What the form is when it is cast ("thrown at someone").</summary>
        public static string Note(Form f) => ("MO_Forge_FormNote_" + f).Translate();
        /// <summary>What it does where the link before struck ("splits into bolts"); empty for a form that only comes first.</summary>
        public static string Then(Form f) => ("MO_Forge_FormThen_" + f).Translate();

        /// <summary>A link's own dial, as the window shows it: a bolt later in the chain splits, a beam forks.</summary>
        public sealed class Dial
        {
            public string label, lo, hi, unit;
            public int[] values;
            public int start;
        }

        private static readonly int[] SplitValues = { 2, 3, 4, 6, 8 }, ForkValues = { 1, 2, 3, 4, 6 };

        public static Dial DialOf(SpellLink l, int i)
        {
            if (i > 0 && l.form == Form.Bolt) return new Dial { label = "MO_Forge_Dial_Split".Translate(), lo = "MO_Forge_Dial_Split_Lo".Translate(), hi = "MO_Forge_Dial_Split_Hi".Translate(), values = SplitValues, start = 1, unit = "" };
            if (i > 0 && l.form == Form.Beam) return new Dial { label = "MO_Forge_Dial_Fork".Translate(), lo = "MO_Forge_Dial_Fork_Lo".Translate(), hi = "MO_Forge_Dial_Fork_Hi".Translate(), values = ForkValues, start = 1, unit = "" };
            FormInfo F = Of(l.form);
            string k = "MO_Forge_Dial_" + l.form;
            return new Dial { label = k.Translate(), lo = (k + "_Lo").Translate(), hi = (k + "_Hi").Translate(), values = F.values, start = F.start, unit = F.unit };
        }

        /// <summary>The number its dial stands at: how many bolts, how many seconds, how many cells.</summary>
        public static int CountOf(SpellLink l, int i)
        {
            int[] v = i > 0 && l.form == Form.Bolt ? SplitValues : i > 0 && l.form == Form.Beam ? ForkValues : Of(l.form).values;
            return v[Mathf.Clamp(l.n, 0, v.Length - 1)];
        }

        /// <summary>A dial's value with its unit: "3 s", "7 cells", "5".</summary>
        public static string WithUnit(int v, string unit) => unit == "s" ? "MO_Forge_Unit_Seconds".Translate(v.Named("N")).ToString()
            : unit == "cells" ? "MO_Forge_Unit_Cells".Translate(v.Named("N")).ToString() : v.ToString();

        /// <summary>
        /// New pictures out of old pieces, for the first link: a bolt thrown, called down, or thrown in from a ring of
        /// circles round the target; a burst placed or out of the mage. An aura's style is what it gives. 0: none.
        /// </summary>
        public static int StyleCount(SpellLink l, int i)
        {
            if (l.form == Form.Aura) return 4;
            if (i > 0) return 0;
            return l.form == Form.Bolt ? 3 : l.form == Form.Burst ? 2 : 0;
        }

        public static string StyleLabel(SpellLink l, int s) => ("MO_Forge_Style_" + l.form + "_" + s).Translate();

        /// <summary>A blow and a dash are the mage's own, so first; an aura ends the chain.</summary>
        public static bool FormAllowed(Form f, int i, int count)
        {
            if (f == Form.Strike || f == Form.Dash) return i == 0;
            if (f == Form.Aura) return i == count - 1;
            return true;
        }

        // ── Looks: the spells a form can wear ────────────────────────────────

        private static readonly Dictionary<SpellDef, Form?> forms = new Dictionary<SpellDef, Form?>();
        private static readonly Dictionary<string, List<SpellDef>> looks = new Dictionary<string, List<SpellDef>>();
        private static readonly string[] NotPlain = { "Heal", "Resurrect", "Spirit", "Spawn", "Teleport", "Recall", "StopAll", "Rewind", "TakeAffinity" };

        /// <summary>A spell's form, read off its &lt;cast&gt; as the page reads it. Null: not a plain shape, or not castable.</summary>
        public static Form? FormOf(SpellDef s)
        {
            if (s == null) return null;
            if (forms.TryGetValue(s, out Form? f)) return f;
            f = Read(s);
            forms[s] = f;
            return f;
        }

        private static Form? Read(SpellDef s)
        {
            SpellCast cast = s.cast;
            if (cast == null || IsForged(s) || s.steps.NullOrEmpty()) return null;
            var eff = new HashSet<string>();
            if (cast.effects != null)
                foreach (SpellEffect e in cast.effects)
                    if (e != null) eff.Add(e.GetType().Name.Replace("SpellEffect_", ""));
            bool Has(params string[] k) { foreach (string x in k) if (eff.Contains(x)) return true; return false; }
            bool flies = !cast.flights.NullOrEmpty(), lined = cast.aim == SpellAim.Line;
            foreach (SpellStep st in s.steps)
            {
                if (st.to != SpellAnchor.None && !st.span) flies = true;
                if (st.line != null) lined = true;
            }
            if (Has(NotPlain)) return null;
            if (cast.melee || Has("FlashStrike")) return Form.Strike;
            if (Has("Dash", "Leap")) return Form.Dash;
            if (cast.aim == SpellAim.Self && Has("Hediff") && !Has("Burst", "Strike", "Cone", "Beam", "Zone", "Sweep")) return Form.Aura;
            if (Has("Beam", "Lance")) return Form.Beam;
            if (Has("Cone")) return Form.Cone;
            if (lined && Has("Zone", "Burst", "Strike", "Sweep")) return Form.Wall;
            if (Has("Barrage")) return Form.Rain;
            if (Has("Zone")) return Form.Zone;
            if (flies && Has("Strike", "Burst")) return Form.Bolt;
            if (Has("Burst")) return Form.Burst;
            return null;
        }

        /// <summary>The looks an affinity has for a form: its own spells of that form, the lowest tier first.</summary>
        public static List<SpellDef> LooksOf(string affinity, Form f)
        {
            string key = affinity + "/" + f;
            if (looks.TryGetValue(key, out List<SpellDef> list)) return list;
            list = new List<SpellDef>();
            foreach (SpellDef s in DefDatabase<SpellDef>.AllDefsListForReading)
                if (s.affinity == affinity && FormOf(s) == f) list.Add(s);
            list.Sort((a, b) => a.tier != b.tier ? a.tier.CompareTo(b.tier) : string.Compare(a.label, b.label, StringComparison.Ordinal));
            looks[key] = list;
            return list;
        }

        /// <summary>The look nearest the spell's tier: what a newcomer to a form sees first.</summary>
        public static string NearestLook(string a, Form f, int tier)
        {
            SpellDef best = null;
            foreach (SpellDef s in LooksOf(a, f))
                if (best == null || Mathf.Abs((int)s.tier - tier) < Mathf.Abs((int)best.tier - tier)) best = s;
            return best?.defName;
        }

        /// <summary>The first form that may stand there and that the affinity has a look for, the preferred ones first.</summary>
        public static Form FirstForm(string a, int i, int count, params Form[] prefer)
        {
            foreach (Form f in prefer) if (FormAllowed(f, i, count) && LooksOf(a, f).Count > 0) return f;
            foreach (FormInfo F in Forms) if (FormAllowed(F.key, i, count) && LooksOf(a, F.key).Count > 0) return F.key;
            return Form.Burst;
        }

        public static bool IsForged(SpellDef s) => s != null && s.defName != null && s.defName.StartsWith("MO_Forged_");

        /// <summary>The spell whose picture a spell of one's own wears as its icon: its first link's look.</summary>
        public static SpellDef IconOf(SpellDef forged) => GameComponent_Spellforge.Get?.RecipeOf(forged)?.links[0].Look;

        // ── The mage ─────────────────────────────────────────────────────────

        /// <summary>What a mage can forge with: raw mana, and every affinity they are attuned to.</summary>
        public static List<string> Own(Pawn pawn)
        {
            var own = new List<string> { AffinityBook.ManaKey };
            CompManaCore core = pawn?.TryGetComp<CompManaCore>();
            if (core == null) return own;
            foreach (string k in core.AttunedAffinities)
                if (k != null && !own.Contains(k)) own.Add(k);
            return own;
        }

        /// <summary>The highest tier the mage knows: a spell of their own goes no higher (at least Novice).</summary>
        public static int Known(Pawn pawn)
        {
            CompManaCore core = pawn?.TryGetComp<CompManaCore>();
            return Mathf.Clamp(core != null ? core.HighestTierKnown() : 0, 0, 6);
        }

        // ── Shaping it (the page's newLink, chooseAffinity, chooseForm, addLink, removeLink) ──

        public static SpellLink NewLink(string a, Form f, int i, int tier)
        {
            var l = new SpellLink { affinity = a, form = f };
            l.n = DialOf(l, i).start;
            l.look = NearestLook(a, f, tier);
            return l;
        }

        /// <summary>
        /// What a mage first finds in the forge: a bolt of their affinity, bursting where it strikes in another of
        /// theirs when they have one (so the two react).
        /// </summary>
        public static SpellRecipe Default(Pawn pawn)
        {
            List<string> own = Own(pawn);
            var R = new SpellRecipe { tier = 0 };
            string a = own.Count > 1 ? own[1] : AffinityBook.ManaKey, b = a;
            foreach (string k in own)
                if (k != AffinityBook.ManaKey && k != a && ReactionOf(a, k) != Reactions.Kind.None) { b = k; break; }
            R.links.Add(NewLink(a, FirstForm(a, 0, 1, Form.Bolt), 0, R.tier));
            R.links.Add(NewLink(b, FirstForm(b, 1, 2, Form.Burst, Form.Zone), 1, R.tier));
            return R;
        }

        public static void ChooseAffinity(SpellRecipe R, int i, string a)
        {
            SpellLink l = R.links[i];
            if (a == l.affinity) return;
            l.affinity = a;
            l.rider = 0;
            if (i == 0) R.words[1] = null;
            if (LooksOf(a, l.form).Count == 0)
            {
                l.form = FirstForm(a, i, R.Count, l.form);
                l.n = DialOf(l, i).start;
                l.style = 0;
                if (i == R.Count - 1) R.words[2] = null;
            }
            l.look = NearestLook(a, l.form, R.tier);
        }

        public static bool ChooseForm(SpellRecipe R, int i, Form f)
        {
            SpellLink l = R.links[i];
            if (f == l.form || LooksOf(l.affinity, f).Count == 0 || !FormAllowed(f, i, R.Count)) return false;
            l.form = f;
            l.n = DialOf(l, i).start;
            l.style = 0;
            l.focus = 0;
            if (i == R.Count - 1) R.words[2] = null;
            l.look = NearestLook(l.affinity, f, R.tier);
            return true;
        }

        public static bool CanAddLink(SpellRecipe R) => R.Count < MaxLinks && R.links[R.Count - 1].form != Form.Aura;

        /// <summary>The next link: another affinity of the mage's when there is one, so the two react; a burst where it can be.</summary>
        public static bool AddLink(SpellRecipe R, Pawn pawn)
        {
            if (!CanAddLink(R)) return false;
            int i = R.Count;
            SpellLink prev = R.links[i - 1];
            string a = prev.affinity;
            foreach (string k in Own(pawn))
                if (k != AffinityBook.ManaKey && k != prev.affinity && ReactionOf(prev.affinity, k) != Reactions.Kind.None) { a = k; break; }
            R.links.Add(NewLink(a, FirstForm(a, i, i + 1, Form.Burst, Form.Zone, Form.Rain), i, R.tier));
            R.words[2] = null;
            return true;
        }

        public static bool RemoveLink(SpellRecipe R, int i)
        {
            if (i <= 0 || i >= R.Count) return false;
            R.links.RemoveAt(i);
            for (int k = 0; k < R.Count; k++)
            {
                SpellLink l = R.links[k];
                if (!FormAllowed(l.form, k, R.Count))
                {
                    l.form = FirstForm(l.affinity, k, R.Count);
                    l.look = NearestLook(l.affinity, l.form, R.tier);
                }
                l.n = Mathf.Clamp(l.n, 0, DialOf(l, k).values.Length - 1);
            }
            R.words[2] = null;
            return true;
        }

        // ── Where two links meet ─────────────────────────────────────────────

        /// <summary>The reaction of two affinities (<see cref="Reactions"/>'s table); None when they share a nature.</summary>
        public static Reactions.Kind ReactionOf(string a, string b)
        {
            if (a == null || b == null || a == b) return Reactions.Kind.None;
            Reactions.Nature na = Reactions.NatureOf(a), nb = Reactions.NatureOf(b);
            return na == nb ? Reactions.Kind.None : Reactions.Between(na, nb);
        }

        /// <summary>The reaction where link <paramref name="i"/> meets the one before (None for the first).</summary>
        public static Reactions.Kind ReactionAt(SpellRecipe R, int i) => i <= 0 || i >= R.Count ? Reactions.Kind.None : ReactionOf(R.links[i - 1].affinity, R.links[i].affinity);

        public static string ReactionName(Reactions.Kind k) => ("MO_ReactionName_" + k).Translate();
        /// <summary>The page's words for what it does in a chain ("the second strikes half again as hard...").</summary>
        public static string ReactionText(Reactions.Kind k) => ("MO_Forge_ReactionText_" + k).Translate();
        public static string ReactionShort(Reactions.Kind k) => ("MO_Forge_ReactionShort_" + k).Translate();

        // ── What it does, in numbers ─────────────────────────────────────────

        /// <summary>How much larger than its look's own tier a link is drawn and reaches: focus, tier, Resonance.</summary>
        public static float SizeOf(SpellLink l, SpellRecipe R, Reactions.Kind x) =>
            Mathf.Pow(1.22f, l.focus) * (1f + 0.12f * R.tier) * (x == Reactions.Kind.Resonance ? 1.25f : 1f);

        public static float ShareOf(SpellRecipe R, int i) => Shares[Mathf.Clamp(R.Count - 1, 0, 2)][Mathf.Clamp(i, 0, R.Count - 1)];

        /// <summary>
        /// One hit of link <paramref name="i"/> worth <paramref name="k"/> bolts. With <paramref name="reacted"/> it counts
        /// what the reaction where it starts adds (Melt and Vaporize half again, Eclipse twice): what the window shows.
        /// The cast deals it without (the reaction itself adds the rest, <see cref="Reactions.Joint"/>).
        /// </summary>
        public static float Hit(SpellRecipe R, int i, float k, bool reacted = true) =>
            Mathf.Max(1f, Mathf.Round(Power[Mathf.Clamp(R.tier, 0, 6)] * k * Mathf.Pow(1.22f, -R.links[i].focus) * Mult(R, i, reacted)));

        /// <summary>What a hit of link i is multiplied by, focus apart: its share of the chain, the speed, a rider, the reaction where it starts.</summary>
        private static float Mult(SpellRecipe R, int i, bool reacted)
        {
            float mult = ShareOf(R, i) * Mathf.Pow(1.1f, R.speed) * (R.links[i].rider > 0 ? 0.85f : 1f);
            Reactions.Kind x = ReactionAt(R, i);
            if (reacted && (x == Reactions.Kind.Melt || x == Reactions.Kind.Vaporize)) mult *= 1.5f;
            if (reacted && x == Reactions.Kind.Eclipse) mult *= 2f;
            return mult;
        }

        /// <summary>
        /// One of <paramref name="m"/> hits that share <paramref name="k"/> bolts' worth: more is less each, but a little
        /// more in all (Arcane Odyssey's "more damage overall").
        /// </summary>
        public static float HitOf(SpellRecipe R, int i, float k, int m, bool reacted = true) =>
            m > 1 ? Hit(R, i, k * (1f + 0.06f * (m - 1)) / m, reacted) : Hit(R, i, k, reacted);

        /// <summary>An aura's gain in percent, or its ward's points (style 3): the same power, spent over less time, is stronger.</summary>
        public static int AuraGain(SpellRecipe R, int i)
        {
            int n = CountOf(R.links[i], i), t = Mathf.Clamp(R.tier, 0, 6);
            float shorter = Mathf.Pow(30f / n, 0.35f);
            return R.links[i].style == 3 ? Mathf.RoundToInt(Power[t] * 1.5f * shorter) : Mathf.RoundToInt((8 + 3 * t) * shorter);
        }

        public static float CastTime(SpellRecipe R) => ManaCastUtility.TierCastTime((SpellTier)Mathf.Clamp(R.tier, 0, 6)) * Mathf.Pow(1.3f, R.speed) * (1f + 0.15f * (R.Count - 1));

        // ── What it costs: the price of what it does ─────────────────────────
        // 2026-11-10, the user: "those spells should cost more the faster they are, powerful they are etc. Make a proper
        // balance around the spell forge". A spell's WORTH is counted in bolts of its tier: every link's damage in all,
        // times how many it can catch, twice for an Echo, a little more for a rider, a reaction, a dash's way, an aura.
        // Its STRENGTH is that worth against the same chain at its shapes' standard (every dial at its start, no rider, no
        // reaction, balanced speed): at the standard it costs what a tree spell of its tier costs, and every choice that
        // makes it hit harder, longer, wider or more often adds to it; a quick spell pays for its speed (tempo), a heavy
        // one saves a little for its wait, a chain a tenth more a link, nothing under half its tier's price. Every number
        // MINE. Twin: linkWorth / numbersOf in spellforge.html: CHANGE BOTH.

        private const float WallLife = 8f, Extra = 0.15f;

        /// <summary>How many an area catches: one, and up to three and a half more, the larger the fewer more.</summary>
        private static float Catches(float cells) => 1f + 2.5f * (1f - Mathf.Exp(-cells / 30f));
        /// <summary>How long anyone stands in what lingers: a few seconds of a short one, never much more than ten.</summary>
        private static float StoodIn(float seconds) => 12f * (1f - Mathf.Exp(-seconds / 20f));

        /// <summary>What link i is worth, in bolts of its tier on one enemy.</summary>
        public static float LinkWorth(SpellRecipe R, int i)
        {
            SpellLink l = R.links[i];
            FormInfo F = Of(l.form);
            int n = CountOf(l, i);
            Reactions.Kind x = ReactionAt(R, i);
            float s = SizeOf(l, R, x), m = Mathf.Pow(1.22f, -l.focus) * Mult(R, i, true), more = 1f + 0.06f * (n - 1);
            float w;
            switch (l.form)
            {
                case Form.Bolt: w = F.k * more * m; break;      // a volley, or the bolts it splits into: every one counted
                case Form.Burst: w = F.k * more * m * Catches(Mathf.PI * 2.56f * s * s); break;
                // held first: one second of it, the hold pays as it goes (HeldShare); later: the forks, every one counted
                case Form.Beam: w = i > 0 ? 2f * F.k * more * m : F.k * m * Catches(F.reach + 2f * R.tier); break;
                case Form.Cone: w = F.k * m * (i > 0 ? StoodIn(n) : 1f) * Catches(Mathf.PI * 6f * s * s); break;
                case Form.Wall: w = F.k * m * StoodIn(WallLife) * Catches(n); break;
                case Form.Zone: w = F.k * m * StoodIn(n) * Catches(Mathf.PI * 5.76f * s * s); break;
                case Form.Rain: w = F.k * more * m; break;
                case Form.Strike: w = F.k * more * m * 0.8f; break;  // struck by hand: the mage must walk up to them
                case Form.Dash: w = F.k * m + 0.03f * n; break;
                case Form.Aura: w = 0.5f * Mathf.Pow(n / 30f, 0.65f); break;
                default: w = 0f; break;
            }
            if (x == Reactions.Kind.Echo) w *= 2f;
            if (x != Reactions.Kind.None) w += Extra;
            if (l.rider > 0 && l.form != Form.Aura) w += Extra;
            return w;
        }

        public static float Worth(SpellRecipe R)
        {
            float w = 0f;
            for (int i = 0; i < R.Count; i++) w += LinkWorth(R, i);
            return w;
        }

        /// <summary>Its worth against the same chain at its shapes' standard: 1 there, more for every choice that makes it stronger.</summary>
        public static float Strength(SpellRecipe R)
        {
            SpellRecipe s = R.Copy();
            s.speed = 0;
            for (int i = 0; i < s.Count; i++)
            {
                SpellLink l = s.links[i];
                l.focus = 0;
                l.rider = 0;
                l.n = i > 0 && (l.form == Form.Bolt || l.form == Form.Beam) ? 1 : Of(l.form).start;   // DialOf's starts
                l.affinity = s.links[0].affinity;    // no reaction
            }
            return Worth(R) / Mathf.Max(0.01f, Worth(s));
        }

        /// <summary>Quick costs dearly (×1.37 at the quickest), heavy saves a little (×0.88 at the heaviest).</summary>
        public static float Tempo(SpellRecipe R) => Mathf.Pow(1.3f, -(R.speed < 0 ? 0.6f : 0.25f) * R.speed);

        public static float ManaCost(SpellRecipe R)
        {
            float m = ManaCastUtility.ManaByTier[Mathf.Clamp(R.tier, 0, 6)] * (R.links[0].affinity == AffinityBook.ManaKey ? ManaCastUtility.RawManaFactor : 1f)
                * Mathf.Max(0.5f, Strength(R) * Tempo(R) * (1f + 0.1f * (R.Count - 1)));
            return RoundEven(m);
        }

        /// <summary>Why it costs what it does: its strength, then its speed and its chain when they count.</summary>
        public static string PriceLine(SpellRecipe R)
        {
            var parts = new List<string> { "MO_Forge_Price_Power".Translate(Strength(R).ToString("0.##").Named("N")).ToString() };
            if (R.speed != 0) parts.Add((R.speed < 0 ? "MO_Forge_Price_Quick" : "MO_Forge_Price_Heavy").Translate(Tempo(R).ToString("0.##").Named("N")).ToString());
            if (R.Count > 1) parts.Add("MO_Forge_Price_Chain".Translate((1f + 0.1f * (R.Count - 1)).ToString("0.##").Named("N")).ToString());
            return string.Join(" · ", parts);
        }

        public static float Cooldown(SpellRecipe R) => CooldownByTier[Mathf.Clamp(R.tier, 0, 6)] * Of(R.links[0].form).cd * (1f + 0.2f * (R.Count - 1));

        /// <summary>How far it is cast; 0 for a spell on the mage, by hand, or a dash (whose dial is its distance).</summary>
        public static float Range(SpellRecipe R)
        {
            FormInfo F = Of(R.links[0].form);
            if (R.links[0].form == Form.Burst && R.links[0].style == 1) return 0f;
            return F.reach > 0f ? F.reach + 2f * R.tier : 0f;
        }

        public static int Cost(SpellRecipe R) => LearnCost[Mathf.Clamp(R.tier, 0, 6)];

        // Unity's Mathf.Round rounds half to even, as the page's roundEven does.
        private static float RoundEven(float v) => Mathf.Round(v);

        private static string N1(float v) => (Mathf.Round(v * 10f) / 10f).ToString("0.#");

        /// <summary>What link <paramref name="i"/> does, as the window's line of numbers says it.</summary>
        public static string LinkLine(SpellRecipe R, int i)
        {
            SpellLink l = R.links[i];
            FormInfo F = Of(l.form);
            int n = CountOf(l, i);
            Reactions.Kind x = ReactionAt(R, i);
            float size = SizeOf(l, R, x);
            string twice = x == Reactions.Kind.Echo ? "MO_Forge_N_Twice".Translate().ToString() : "";
            string Dmg(float k, int m) => m > 1 ? "MO_Forge_N_Times".Translate(HitOf(R, i, k, m).Named("HIT"), m.Named("N")).ToString() : Hit(R, i, k).ToString();
            string PerSecond(float k) => "MO_Forge_N_PerSecond".Translate(Hit(R, i, k).Named("HIT")).ToString();
            string Sep(params string[] parts) => string.Join(" · ", parts);
            switch (l.form)
            {
                case Form.Bolt:
                    if (i > 0) return Sep(Dmg(F.k, n), "MO_Forge_N_CellsOut".Translate(N1(2.6f * size).Named("N"))) + twice;
                    return l.style == 2 ? Sep(Dmg(F.k, n), "MO_Forge_N_Circles".Translate(n.Named("N"))) : Dmg(F.k, n);
                case Form.Burst: return Sep(Dmg(F.k, n), "MO_Forge_N_Radius".Translate(N1(1.6f * size).Named("N"))) + twice;
                case Form.Beam:
                    if (i > 0) return Sep(Dmg(F.k * 2f, n), "MO_Forge_N_Cells".Translate(N1(3f * size).Named("N"))) + twice;
                    return Sep(PerSecond(F.k), WithUnit(n, "s"));
                case Form.Cone: return Sep(PerSecond(F.k), "MO_Forge_N_Cells".Translate(N1(6f * size).Named("N")), WithUnit(n, "s"));
                case Form.Wall: return Sep(PerSecond(F.k), "MO_Forge_N_Long".Translate(n.Named("N"))) + twice;
                case Form.Zone: return Sep(PerSecond(F.k), "MO_Forge_N_Radius".Translate(N1(2.4f * size).Named("N")), WithUnit(n, "s")) + twice;
                case Form.Rain: return Sep(Dmg(F.k, n), "MO_Forge_N_Across".Translate(N1(3f * size).Named("N"))) + twice;
                case Form.Strike: return Sep(Dmg(F.k, n), "MO_Forge_N_ByHand".Translate());
                case Form.Dash: return Sep(Hit(R, i, F.k).ToString(), WithUnit(n, "cells"));
                case Form.Aura:
                    return l.style == 3 ? Sep("MO_Forge_N_Ward".Translate(AuraGain(R, i).Named("N")), WithUnit(n, "s"))
                        : Sep("MO_Forge_N_AuraGain".Translate(AuraGain(R, i).Named("N"), ("MO_Forge_AuraStat_" + l.style).Translate().Named("STAT")), WithUnit(n, "s"));
            }
            return "";
        }

        /// <summary>A row of the window's numbers: what it costs first, then each link and each reaction.</summary>
        public struct Row
        {
            public string key, value;
            /// <summary>The reaction a row names, or None.</summary>
            public Reactions.Kind reaction;
            /// <summary>The link a row is about, or -1.</summary>
            public int link;
        }

        public static List<Row> Rows(SpellRecipe R)
        {
            var rows = new List<Row>();
            FormInfo F0 = Of(R.links[0].form);
            float mana = ManaCost(R);
            rows.Add(new Row { key = "MO_Forge_Row_Mana".Translate(), value = F0.held ? "MO_Forge_N_Held".Translate(mana.Named("N"), N1(mana * ManaCastUtility.HeldShare).Named("HELD")).ToString() : mana.ToString(), link = -1 });
            rows.Add(new Row { key = "MO_Forge_Row_Price".Translate(), value = PriceLine(R), link = -1 });
            rows.Add(new Row { key = "MO_Forge_Row_Cast".Translate(), value = "MO_Forge_Unit_SecondsF".Translate(N1(CastTime(R)).Named("N")), link = -1 });
            rows.Add(new Row { key = "MO_Forge_Row_Cooldown".Translate(), value = "MO_Forge_Unit_SecondsF".Translate(N1(Cooldown(R)).Named("N")), link = -1 });
            float range = Range(R);
            if (range > 0f) rows.Add(new Row { key = "MO_Forge_Row_Range".Translate(), value = "MO_Forge_N_Cells".Translate(range.Named("N")), link = -1 });
            for (int i = 0; i < R.Count; i++)
            {
                Reactions.Kind x = ReactionAt(R, i);
                if (x != Reactions.Kind.None) rows.Add(new Row { key = ReactionName(x), value = ReactionShort(x), reaction = x, link = -1 });
                SpellLink l = R.links[i];
                rows.Add(new Row { key = "MO_Forge_Row_Link".Translate((i + 1).Named("I"), Label(l.form).Named("FORM"), AffinityWord(l.affinity).Named("AFFINITY")), value = LinkLine(R, i), link = i });
            }
            return rows;
        }

        // ── In words ─────────────────────────────────────────────────────────

        /// <summary>An affinity's name in lower case, as a sentence uses it ("raw mana", "fire", "frozen fire").</summary>
        public static string AffinityWord(string a) => a == AffinityBook.ManaKey ? "MO_Forge_RawMana".Translate().ToString() : Affinities.Label(a).ToLowerInvariant();

        public static string RiderLabel(string a, int r) => r <= 0 ? "MO_Forge_RiderNone".Translate().ToString() : ("MO_Forge_Rider_" + RiderKey(a) + "_" + r).Translate().ToString();
        public static string RiderText(string a, int r) => r <= 0 ? "" : ("MO_Forge_RiderText_" + RiderKey(a) + "_" + r).Translate().ToString();
        /// <summary>A divergent affinity rides as its parent does.</summary>
        public static string RiderKey(string a) => AffinityVariantDef.Named(a)?.parent ?? a;

        /// <summary>The spell in one sentence, the page's describe(): what each link does and what happens where they meet.</summary>
        public static string Describe(SpellRecipe R)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < R.Count; i++)
            {
                SpellLink l = R.links[i];
                string part = Part(l, i);
                if (i == 0) sb.Append(part.CapitalizeFirst());
                else sb.Append(i == 2 ? "MO_Forge_Then2".Translate(part.Named("PART")).ToString() : "MO_Forge_Then1".Translate(part.Named("PART")).ToString());
                Reactions.Kind x = ReactionAt(R, i);
                if (x != Reactions.Kind.None) sb.Append(' ').Append("MO_Forge_ReactionAside".Translate(ReactionName(x).ToUpperInvariant().Named("REACTION"), ReactionText(x).Named("TEXT")).ToString());
            }
            sb.Append('.');
            var ride = new List<string>();
            foreach (SpellLink l in R.links)
                if (l.form != Form.Aura && l.rider > 0)
                {
                    string w = RiderLabel(l.affinity, l.rider);
                    if (!ride.Contains(w)) ride.Add(w);
                }
            if (ride.Count > 0) sb.Append(' ').Append("MO_Forge_Riders".Translate(string.Join(" " + "MO_Forge_And".Translate() + " ", ride).Named("RIDERS")).ToString());
            return sb.ToString();
        }

        private static string Part(SpellLink l, int i)
        {
            string A = AffinityWord(l.affinity);
            int n = CountOf(l, i);
            NamedArgument a = A.Named("A"), nn = n.Named("N");
            string K(string key) => ("MO_Forge_Says_" + key).Translate(a, nn).ToString();
            if (i == 0)
            {
                switch (l.form)
                {
                    case Form.Bolt:
                        if (l.style == 1) return K(n > 1 ? "SkyMany" : "SkyOne");
                        if (l.style == 2) return K("Ring");
                        return K(n >= 5 ? "ThrownCurving" : n > 1 ? "ThrownMany" : "ThrownOne");
                    case Form.Burst: return K((l.style == 1 ? "Around" : "Placed") + (n > 1 ? "Many" : "One"));
                    case Form.Strike: return K(n > 1 ? "StrikeMany" : "StrikeOne");
                    case Form.Aura: return "MO_Forge_Says_Aura".Translate(a, nn, ("MO_Forge_AuraText_" + l.style).Translate().Named("GIFT")).ToString();
                    default: return K(l.form.ToString());
                }
            }
            switch (l.form)
            {
                case Form.Burst: return K(n > 1 ? "ThenBurstMany" : "ThenBurstOne");
                case Form.Beam: return K(n > 1 ? "ThenBeamMany" : "ThenBeamOne");
                case Form.Aura: return "MO_Forge_Says_ThenAura".Translate(a, nn, ("MO_Forge_AuraText_" + l.style).Translate().Named("GIFT")).ToString();
                default: return K("Then" + l.form);
            }
        }

        // ── The name: three words, as in Arcane Odyssey (an adjective, a word of the magic, a noun) ──

        private static string[] Words(string key) => key.Translate().ToString().Split(',');

        public static string[] TierWords => Words("MO_Forge_Words_Tier");

        public static List<string> Adjectives()
        {
            var list = new List<string>(TierWords);
            for (int k = 1; k <= (int)Reactions.Kind.Resonance; k++) list.Add(("MO_Forge_ReactionAdj_" + (Reactions.Kind)k).Translate());
            list.AddRange(Words("MO_Forge_Words_Adj"));
            return list;
        }

        public static string[] AffinityWords(string a)
        {
            string key = "MO_Forge_Words_" + RiderKey(a);
            return key.CanTranslate() ? Words(key) : Words("MO_Forge_Words_Mana");
        }

        public static string[] Nouns(Form f) => Words("MO_Forge_Words_" + f);

        /// <summary>The name worked out from the chain (the page's autoWords).</summary>
        public static string[] AutoWords(SpellRecipe R)
        {
            SpellLink l0 = R.links[0], last = R.links[R.Count - 1];
            int n0 = CountOf(l0, 0), nl = CountOf(last, R.Count - 1);
            Reactions.Kind x = Reactions.Kind.None;
            for (int i = 1; i < R.Count && x == Reactions.Kind.None; i++) x = ReactionAt(R, i);
            string[] adj = Words("MO_Forge_Words_Adj");
            string a = TierWords[Mathf.Clamp(R.tier, 0, 6)];
            if (x != Reactions.Kind.None) a = ("MO_Forge_ReactionAdj_" + x).Translate();
            else if (l0.form == Form.Bolt && n0 == 2) a = adj[2];               // Twin
            else if (l0.form == Form.Bolt && n0 == 3) a = adj[3];               // Triple
            else if ((l0.form == Form.Bolt || l0.form == Form.Strike || l0.form == Form.Rain) && n0 >= 8) a = adj[4];   // Hundred
            else if (l0.form == Form.Bolt && l0.style == 1) a = adj[8];        // Falling
            else if (R.speed <= -2) a = adj[0];                                 // Swift
            else if (R.speed >= 2) a = adj[1];                                  // Heavy
            else if (l0.focus >= 2) a = adj[5];                                 // Great
            else if (l0.focus <= -2) a = adj[6];                                // Piercing
            string[] nouns = Nouns(last.form);
            string noun = nouns[0];
            if (last.form == Form.Bolt) noun = R.Count > 1 ? nouns[2] : nl > 1 ? nouns[1] : nouns[0];      // Scatter, Volley, Bolt
            if (last.form == Form.Beam && R.Count > 1) noun = nouns[1];                                    // Fork
            if (last.form == Form.Strike && nl >= 3) noun = nouns[4];                                      // Flurry
            if (last.form == Form.Burst && last.style == 1 && R.Count == 1) noun = nouns[5];               // Heart
            return new[] { a, AffinityWords(l0.affinity)[0], noun };
        }

        public static string[] WordsOf(SpellRecipe R)
        {
            string[] auto = AutoWords(R);
            for (int i = 0; i < 3; i++) if (i < R.words.Count && !R.words[i].NullOrEmpty()) auto[i] = R.words[i];
            return auto;
        }

        public static string NameOf(SpellRecipe R) => string.Join(" ", WordsOf(R));

        /// <summary>The words word <paramref name="k"/> of the name can be clicked through.</summary>
        public static List<string> ListFor(SpellRecipe R, int k)
        {
            if (k == 0) return Adjectives();
            if (k == 2) return new List<string>(Nouns(R.links[R.Count - 1].form));
            var list = new List<string>();
            foreach (SpellLink l in R.links)
                foreach (string w in AffinityWords(l.affinity))
                    if (!list.Contains(w)) list.Add(w);
            return list;
        }

        public static void NextWord(SpellRecipe R, int k)
        {
            List<string> list = ListFor(R, k);
            int at = list.IndexOf(WordsOf(R)[k]);
            R.words[k] = list[(at + 1) % list.Count];
        }

        public static void RollName(SpellRecipe R)
        {
            for (int k = 0; k < 3; k++)
            {
                List<string> list = ListFor(R, k);
                R.words[k] = list[Rand.Range(0, list.Count)];
            }
        }
    }
}
