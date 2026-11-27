using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace ManaOdyssey
{
    /// <summary>What a passive is: a small one along a link, a named NOTABLE, or a KEYSTONE (a gain with its price).</summary>
    public enum PassiveSize
    {
        None,
        Small,
        Notable,
        Keystone,
    }

    /// <summary>
    /// What a passive raises, in percent, but <see cref="Kept"/>, a count. IgniteChance to Kept came with Fire's tree
    /// (2026-10-18): points added to every chance a spell has to set alight, more of the ground a spell leaves
    /// burning, longer stuns and staggers, one more spirit, mine or light kept at once. Area to Years came with the
    /// other affinities' trees (2026-10-24), each shared by the affinities whose role it is.
    /// </summary>
    public enum PassiveStat
    {
        MaxMana,
        Regen,
        Cost,
        CastTime,
        Cooldown,
        Potency,
        Range,
        HeldCost,
        Duration,
        IgniteChance,
        GroundFire,
        Stun,
        Kept,
        /// <summary>The size of a spell: its areas, its reach and its picture with them (<see cref="SpellContext.Size"/>).</summary>
        Area,
        /// <summary>How far a spell throws or drags.</summary>
        Knockback,
        /// <summary>Points of the damage a blow does that come back to the caster as health.</summary>
        Leech,
        /// <summary>How much a spell heals.</summary>
        Healing,
        /// <summary>How much a ward, a shield or a barrier holds before it breaks. Nothing reads it yet: no affinity's ward is cast for real.</summary>
        Ward,
        /// <summary>The years a spell costs its caster or takes from its target (Time). Nothing reads it yet.</summary>
        Years,
        // The six below are what a spell's own levels add (SpellLevels); no tree's passive uses them yet.
        /// <summary>How hard it hits (<see cref="SpellContext.Damage"/>).</summary>
        Damage,
        /// <summary>A count: strikes of a barrage, jumps of a chain, marks kept.</summary>
        Count,
        /// <summary>A count: enemies a straight flight cuts through before it stops.</summary>
        Pierce,
        /// <summary>Percent: the spell happens again a second later at that strength (a mastery).</summary>
        Echo,
        /// <summary>Cells: what it lays on its caster or an ally, allies that near them get too (a mastery).</summary>
        Shared,
        /// <summary>Cells: what it lays on an enemy, enemies that near them get too (a mastery).</summary>
        Spread,
        /// <summary>A count: mech bandwidth a mechanitor mage gains (Metal's Mechanist path; Biotech's MechBandwidth stat).</summary>
        Bandwidth,
        /// <summary>A count: mech control groups a mechanitor mage gains (Biotech's MechControlGroups stat).</summary>
        ControlGroups,
    }

    /// <summary>One thing a passive does. Path: only that path's spells; notPath: every spell but that path's.</summary>
    public class PassiveEffect
    {
        public PassiveStat stat;
        public float value;
        public string path;
        public string notPath;

        /// <summary>The mage's own pool, not their spells': a path means nothing to it.</summary>
        public bool MageWide => stat == PassiveStat.MaxMana || stat == PassiveStat.Regen || stat == PassiveStat.Bandwidth || stat == PassiveStat.ControlGroups;

        public bool Covers(SpellDef spell) =>
            spell != null && (path.NullOrEmpty() || spell.path == path) && (notPath.NullOrEmpty() || spell.path != notPath);
    }

    /// <summary>A node as the tree's Def writes it: a spell, or a passive.</summary>
    public class MagicTreeNodeDef
    {
        public string id;
        /// <summary>A spell node: the SpellDef's defName (a divergent's tree puts its own spell in its parent's place).</summary>
        public string spell;
        public PassiveSize passive;
        /// <summary>A notable's or a keystone's name, lower case.</summary>
        public string label;
        /// <summary>The path a passive stands in (a spell's is its own).</summary>
        public string path;
        /// <summary>In pixels of the tree, y down, as magic_tree.html places it.</summary>
        public Vector2 pos;
        public List<PassiveEffect> effects = new List<PassiveEffect>();
    }

    /// <summary>
    /// A MAGIC TREE AS AUTHORED DATA (2026-10-18, brought into the game 2026-10-24): every spell and passive placed by
    /// hand, the links between them, the core they grow from. Read by <see cref="Core.MagicTree"/> (the game) and by
    /// AManaOdyssey-Dev/VfxForge/studio/magic_tree.html (the page the trees are designed in): one file for both.
    ///
    /// The rules the trees are written by (the user's, 2026-10-18): spells are square and passives round; every link
    /// CLIMBS, so a node opens only from a learned node below it (the lowest from the core); nothing stands on a tier's
    /// line. First written by AManaOdyssey-Dev/UI/gen_tree_*.py (tree_gen.py checks those rules); a designed tree is
    /// hand-edited after that and is the source of truth. A divergent affinity has no tree of its own: it reads its
    /// parent's, its own spells in its parent's places.
    /// </summary>
    public class MagicTreeDef : Def
    {
        public string affinity;
        /// <summary>A tier's height, in pixels of the tree: 4 rows of 140.</summary>
        public float tierHeight = 560f;
        /// <summary>Where the core stands.</summary>
        public Vector2 core = new Vector2(0f, 336f);
        /// <summary>The paths as the navigator lists them. Empty: the largest first.</summary>
        public List<string> nav = new List<string>();
        /// <summary>Not designed: laid out by AManaOdyssey-Dev/UI/gen_tree_auto.py from the affinity's spells alone.</summary>
        public bool auto;
        public List<MagicTreeNodeDef> nodes = new List<MagicTreeNodeDef>();
        /// <summary>"a b": a link between two nodes' ids ("core" is the core). It runs from the lower up to the higher.</summary>
        public List<string> links = new List<string>();

        public static MagicTreeDef For(string affinity)
        {
            foreach (MagicTreeDef d in DefDatabase<MagicTreeDef>.AllDefsListForReading)
                if (d.affinity == affinity) return d;
            return null;
        }

        public override IEnumerable<string> ConfigErrors()
        {
            foreach (string e in base.ConfigErrors()) yield return e;
            if (affinity.NullOrEmpty()) yield return "no affinity";
            var ids = new HashSet<string>();
            foreach (MagicTreeNodeDef n in nodes)
            {
                if (n.id.NullOrEmpty()) { yield return "a node with no id"; continue; }
                if (n.id == "core" || !ids.Add(n.id)) yield return "node id '" + n.id + "' is used twice (or is the core's)";
                if (n.spell.NullOrEmpty() == (n.passive == PassiveSize.None)) yield return "node '" + n.id + "' must be a spell or a passive";
                else if (!n.spell.NullOrEmpty() && DefDatabase<SpellDef>.GetNamedSilentFail(n.spell) == null) yield return "node '" + n.id + "' names no spell (" + n.spell + ")";
            }
            foreach (string l in links)
            {
                string[] ab = (l ?? "").Split(new[] { ' ', '\t' }, System.StringSplitOptions.RemoveEmptyEntries);
                if (ab.Length != 2) { yield return "link '" + l + "' is not two ids"; continue; }
                foreach (string id in ab)
                    if (id != "core" && !ids.Contains(id)) yield return "link '" + l + "' names no node (" + id + ")";
            }
        }
    }
}
