using System;
using System.Linq;
using System.Collections.Generic;
using ManaOdyssey.Variants;
using UnityEngine;
using Verse;

namespace ManaOdyssey.Core
{
    /// <summary>
    /// A MAGIC TREE: an affinity's spells and passives as one tree, where each stands, what it grows out of, and the
    /// rules of learning it. The window that shows it is <see cref="Hud.Window_MagicTree"/>; what a mage has learned is
    /// kept by their <see cref="CompManaCore"/>.
    ///
    /// Since 2026-10-24 a tree is AUTHORED DATA, a <see cref="MagicTreeDef"/> (Defs/MagicTrees/), the very file the
    /// page the trees are designed in reads (AManaOdyssey-Dev/VfxForge/studio/magic_tree.html). A divergent affinity
    /// reads its parent's tree with its own spells in its parent's places. An affinity with no tree at all (a new one)
    /// gets a plain one worked out from its spells (<see cref="BuildPlain"/>), so it can still be learned.
    ///
    /// Spells are the ACTIVE nodes (square in the window), the rest are PASSIVES (round: small ones along the links,
    /// named notables, keystones). A node opens when it is linked to a learned node BELOW it, or to the core: the tree
    /// is only ever climbed (Path of Exile's rule, the user's ask). Every number here is a PLACEHOLDER of mine: what a
    /// spell costs by tier, five levels raised with the same points, a small passive 1, a notable 2, a keystone 3.
    /// </summary>
    public class MagicTree
    {
        public class Node
        {
            public int index;
            public string id;
            /// <summary>A spell node's spell. Null for a passive.</summary>
            public SpellDef spell;
            public PassiveSize passive;
            /// <summary>A notable's or a keystone's name, as written (lower case).</summary>
            public string label;
            public List<PassiveEffect> effects;
            public int tier;
            public string path;
            /// <summary>In pixels of the tree, y down.</summary>
            public float x, y;
            /// <summary>What it is linked to below it: learning one of them opens it.</summary>
            public readonly List<Node> below = new List<Node>();
            /// <summary>Linked to the core: open from the start.</summary>
            public bool fromCore;
            /// <summary>A God spell: drawn larger.</summary>
            public bool crown;

            public bool IsSpell => spell != null;
            public bool Notable => passive >= PassiveSize.Notable;
            public bool Keystone => passive == PassiveSize.Keystone;
        }

        /// <summary>A link, from the lower node up to the higher: light climbs it.</summary>
        public class Link
        {
            /// <summary>Null: the core.</summary>
            public Node from;
            public Node to;
            public string path;
            /// <summary>Its two ends, and its length (pixels of the tree).</summary>
            public Vector2 a, b;
            public float length;
        }

        public const int TierCount = 7;
        public static int[] LearnCost => ManaOdysseySettings.Current.learnCostByTier;      // the player's settings; shipped 1, 2, 3, 4, 6, 8, 12
        public const int MaxLevel = 5;

        /// <summary>The paths raw mana's navigator lists, in its order (Fire's and others' are in their Defs).</summary>
        private static readonly string[] ManaNav = { "Force", "Motion", "Ward", "Mind", "Weave", "Body" };

        public readonly string affinity;
        /// <summary>The Def it was read from (a divergent's: its parent's). Null when it was worked out from the spells.</summary>
        public readonly MagicTreeDef def;
        public readonly float tierHeight = 560f;
        public readonly Vector2 root;
        public readonly List<Node> nodes = new List<Node>();
        public readonly List<Link> links = new List<Link>();
        /// <summary>Left to right (by where their spells stand).</summary>
        public readonly List<string> paths = new List<string>();
        /// <summary>As the navigator lists them.</summary>
        public readonly List<string> navPaths = new List<string>();
        /// <summary>A path's nodes, spells and passives.</summary>
        public readonly Dictionary<string, List<Node>> byPath = new Dictionary<string, List<Node>>();
        /// <summary>The tree's extent, pixels of the tree (the core included).</summary>
        public Rect bounds;
        private readonly Dictionary<SpellDef, Node> bySpell = new Dictionary<SpellDef, Node>();
        private readonly Dictionary<string, Node> byId = new Dictionary<string, Node>();

        private static readonly Dictionary<string, MagicTree> trees = new Dictionary<string, MagicTree>();

        /// <summary>The raw mana tree: the magic every mage has.</summary>
        public static MagicTree Mana => For(AffinityBook.ManaKey);

        public static MagicTree For(string affinity)
        {
            if (affinity == null) return null;
            if (!trees.TryGetValue(affinity, out MagicTree t)) trees[affinity] = t = new MagicTree(affinity);
            return t;
        }

        public Node NodeOf(SpellDef spell) => spell != null && bySpell.TryGetValue(spell, out Node n) ? n : null;

        public Node NodeById(string id) => id != null && byId.TryGetValue(id, out Node n) ? n : null;

        /// <summary>The line a tier's name runs along, a little under its lowest row (magic_tree.html lineY).</summary>
        public float LineY(int tier) => -tier * tierHeight + 28f;

        private int TierAt(float y) => Mathf.Clamp(Mathf.FloorToInt((28f - y) / tierHeight), 0, TierCount - 1);

        private MagicTree(string affinity)
        {
            this.affinity = affinity;
            def = MagicTreeDef.For(affinity);
            string parent = null;
            if (def == null && AffinityVariantDef.Named(affinity) is AffinityVariantDef v && !v.parent.NullOrEmpty())
            {
                // A divergent affinity: its parent's tree, its own spells in its parent's places.
                def = MagicTreeDef.For(v.parent);
                if (def != null) parent = v.parent;
            }
            if (def != null)
            {
                tierHeight = Mathf.Max(100f, def.tierHeight);
                root = def.core;
                Read(def, parent);
            }
            else
            {
                root = new Vector2(0f, 336f);
                BuildPlain();
            }
            AddDomain();
            Finish();
        }

        /// <summary>
        /// THE MANA DOMAIN (2026-11-22, the user: "a peak of the mastery of the affinity"): its node above the tree's God
        /// spells, open once one of them is learned; a God tier spell, so the last core stage too. A divergent's tree has its
        /// own (MO_Spell_FrozenFire_ManaDomain). Added here, not in the 17 tree Defs.
        /// </summary>
        private void AddDomain()
        {
            SpellDef spell = DefDatabase<SpellDef>.GetNamedSilentFail("MO_Spell_" + affinity + "_ManaDomain");
            if (spell == null || bySpell.ContainsKey(spell)) return;
            var crowns = nodes.FindAll(n => n.IsSpell && n.tier == TierCount - 1);
            if (crowns.Count == 0) return;
            var n = new Node { id = "ManaDomain", spell = spell, tier = TierCount - 1, path = crowns[0].path };
            n.x = crowns.Average(c => c.x);
            n.y = crowns.Min(c => c.y) - 320f;
            Add(n);
            foreach (Node c in crowns) Join(c, n);
        }

        private void Read(MagicTreeDef d, string parent)
        {
            foreach (MagicTreeNodeDef nd in d.nodes)
            {
                var n = new Node { id = nd.id, x = nd.pos.x, y = nd.pos.y, passive = nd.passive };
                if (!nd.spell.NullOrEmpty())
                {
                    n.spell = DefDatabase<SpellDef>.GetNamedSilentFail(SpellIn(nd.spell, parent));
                    if (n.spell == null)
                    {
                        Log.WarningOnce($"{ManaOdysseyMod.LogPrefix} the {affinity} tree has no spell for '{nd.id}' ({SpellIn(nd.spell, parent)}).", ("MO_TreeSpell" + affinity + nd.id).GetHashCode());
                        continue;
                    }
                    n.passive = PassiveSize.None;
                    n.tier = Mathf.Clamp((int)n.spell.tier, 0, TierCount - 1);
                    n.path = n.spell.path ?? "";
                }
                else
                {
                    if (n.passive == PassiveSize.None) n.passive = PassiveSize.Small;
                    n.label = nd.label;
                    n.path = nd.path ?? "";
                    n.effects = nd.effects ?? new List<PassiveEffect>();
                    n.tier = TierAt(n.y);
                }
                Add(n);
            }
            foreach (string l in d.links)
            {
                string[] ab = (l ?? "").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (ab.Length != 2) continue;
                Node a = ab[0] == "core" ? null : NodeById(ab[0]), b = ab[1] == "core" ? null : NodeById(ab[1]);
                if ((a == null && ab[0] != "core") || (b == null && ab[1] != "core") || a == b) continue;
                // drawn and learned upward: the lower end first (the core is lowest of all)
                bool aLow = a == null || (b != null && a.y > b.y);
                Join(aLow ? a : b, aLow ? b : a);
            }
        }

        /// <summary>A spell of the parent's tree, as the divergent's own: MO_Spell_Fire_X is MO_Spell_FrozenFire_X.</summary>
        private string SpellIn(string defName, string parent)
        {
            string from = "MO_Spell_" + parent + "_";
            return parent != null && defName.StartsWith(from) ? "MO_Spell_" + affinity + "_" + defName.Substring(from.Length) : defName;
        }

        private void Add(Node n)
        {
            n.index = nodes.Count;
            nodes.Add(n);
            if (n.spell != null) bySpell[n.spell] = n;
            if (n.id != null) byId[n.id] = n;
        }

        private void Join(Node lower, Node higher)
        {
            if (higher == null) return;
            if (lower == null) higher.fromCore = true;
            else if (!higher.below.Contains(lower)) higher.below.Add(lower);
            Vector2 a = lower != null ? new Vector2(lower.x, lower.y) : root, b = new Vector2(higher.x, higher.y);
            links.Add(new Link { from = lower, to = higher, path = higher.path, a = a, b = b, length = Vector2.Distance(a, b) });
        }

        /// <summary>
        /// A tree for an affinity that has none: its spells alone, a column a path and a tier a band of rows, each spell
        /// growing out of the nearest one under it in its path (or, at a path's foot, the nearest one under it at all).
        /// </summary>
        private void BuildPlain()
        {
            var all = new List<SpellDef>();
            foreach (SpellDef s in DefDatabase<SpellDef>.AllDefsListForReading)
                if (s.affinity == affinity) all.Add(s);
            var order = new List<string>();
            foreach (SpellDef s in all) if (!order.Contains(s.path ?? "")) order.Add(s.path ?? "");
            all.Sort((a, b) => a.tier != b.tier ? a.tier.CompareTo(b.tier) : string.CompareOrdinal(a.defName, b.defName));
            var countAt = new Dictionary<string, int>();
            foreach (SpellDef s in all)
            {
                string p = s.path ?? "";
                int t = Mathf.Clamp((int)s.tier, 0, TierCount - 1), k = countAt.TryGetValue(p + t, out int c) ? c : 0;
                countAt[p + t] = k + 1;
                var n = new Node { id = s.defName, spell = s, tier = t, path = p };
                n.x = (order.IndexOf(p) - (order.Count - 1) / 2f) * 360f + (k % 2 == 0 ? -1f : 1f) * (k > 0 ? 100f : 0f);
                n.y = LineY(t) - 140f - (k % 2) * 210f;
                Add(n);
            }
            foreach (Node n in nodes)
            {
                Node near = null;
                foreach (Node m in nodes)
                    if (m.tier < n.tier && m.path == n.path && (near == null || m.tier > near.tier || (m.tier == near.tier && Mathf.Abs(m.x - n.x) < Mathf.Abs(near.x - n.x))))
                        near = m;
                if (near == null && n.tier > 0)
                    foreach (Node m in nodes)
                        if (m.tier < n.tier && (near == null || m.tier > near.tier || (m.tier == near.tier && Mathf.Abs(m.x - n.x) < Mathf.Abs(near.x - n.x))))
                            near = m;
                Join(near, n);
            }
        }

        private void Finish()
        {
            foreach (Node n in nodes) n.crown = n.IsSpell && n.tier == TierCount - 1;

            // The paths, left to right as their spells stand; the navigator's order is the Def's, raw mana's, or the
            // largest first.
            var meanX = new Dictionary<string, float>();
            var count = new Dictionary<string, int>();
            foreach (Node n in nodes)
            {
                if (!n.IsSpell) continue;
                meanX[n.path] = (meanX.TryGetValue(n.path, out float m) ? m : 0f) + n.x;
                count[n.path] = (count.TryGetValue(n.path, out int c) ? c : 0) + 1;
            }
            paths.AddRange(count.Keys);
            paths.Sort((a, b) => (meanX[a] / count[a]).CompareTo(meanX[b] / count[b]));
            IEnumerable<string> written = def != null && def.nav.Count > 0 ? def.nav : affinity == AffinityBook.ManaKey ? ManaNav : null;
            if (written != null) foreach (string p in written) if (paths.Contains(p)) navPaths.Add(p);
            var rest = paths.FindAll(p => !navPaths.Contains(p));
            rest.Sort((a, b) => count[b] != count[a] ? count[b].CompareTo(count[a]) : paths.IndexOf(a).CompareTo(paths.IndexOf(b)));
            navPaths.AddRange(rest);
            foreach (string p in paths) byPath[p] = new List<Node>();
            foreach (Node n in nodes)
            {
                if (!byPath.TryGetValue(n.path, out List<Node> list)) byPath[n.path] = list = new List<Node>();
                list.Add(n);
            }

            float x0 = root.x, x1 = root.x, y0 = root.y, y1 = root.y;
            foreach (Node n in nodes)
            {
                x0 = Mathf.Min(x0, n.x); x1 = Mathf.Max(x1, n.x);
                y0 = Mathf.Min(y0, n.y); y1 = Mathf.Max(y1, n.y);
            }
            bounds = Rect.MinMaxRect(x0, y0, x1, y1);
        }

        // -- The rules. PLACEHOLDERS. ---------------------------------------------------------

        /// <summary>
        /// The core stage a tier is learned from (balance pass 2026-11-15; until then nothing but points stood between a new
        /// mage and a God spell): a band a tier, Novice at once, Adept at Dark Red, Expert Dark Orange, Saint Dark Yellow,
        /// King Dark Silver, Emperor Dark White, God at the last stage, Light White. A passive by the tier of its row.
        /// Grimoires keep to it too.
        /// </summary>
        public static int[] StageForTier => ManaOdysseySettings.Current.tiersNeedCore ? ManaOdysseySettings.Current.stageForTier : NoStages;      // shipped 0, 3, 6, 9, 12, 15, 17
        private static readonly int[] NoStages = new int[TierCount];

        public static int StageFor(Node n) => StageForTier[Mathf.Clamp(n.tier, 0, StageForTier.Length - 1)];

        public static int CostOf(Node n) => n.IsSpell ? LearnCost[Mathf.Clamp(n.tier, 0, LearnCost.Length - 1)] : n.Keystone ? ManaOdysseySettings.Current.passiveCostKeystone : n.Notable ? ManaOdysseySettings.Current.passiveCostNotable : ManaOdysseySettings.Current.passiveCostSmall;

        /// <summary>How many times it can be learned: a spell is raised to its fifth level, a passive is learned once.</summary>
        public static int MaxLevelOf(Node n) => n.IsSpell ? MaxLevel : 1;

        /// <summary>Within reach: linked to the core, or to something learned below it. `levelOf`: 0 when not learned.</summary>
        public bool Open(Func<Node, int> levelOf, Node n)
        {
            if (n.fromCore) return true;
            foreach (Node b in n.below) if (levelOf(b) > 0) return true;
            return false;
        }

        public bool CanLearn(CompManaCore core, Node n)
        {
            return n != null && core.LevelOf(this, n) < MaxLevelOf(n) && Open(m => core.LevelOf(this, m), n) && core.SpellPoints >= CostOf(n)
                && core.Stage >= StageFor(n);
        }

        public int Learned(CompManaCore core, string path = null)
        {
            int c = 0;
            foreach (Node n in path == null ? nodes : byPath[path]) if (core.LevelOf(this, n) > 0) c++;
            return c;
        }

        /// <summary>The key a learned passive is kept under: its tree's affinity and its id.</summary>
        public string KeyOf(Node n) => affinity + "/" + n.id;
    }
}
