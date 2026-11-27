using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace ManaOdyssey.Core
{
    /// <summary>
    /// MAGIC GENES (Biotech, 2026-11-23, the user: "add genes related to the magic affinities, so people can build a lineage
    /// around a specific affinity"). Defs/Genes/Genes_Magic.xml, written by AManaOdyssey-Dev/Genes/make_genes.py:
    /// MO_Gene_&lt;Affinity&gt; for each of the 17 affinities (shared exclusion tag: one a pawn) and MO_Gene_MageBorn.
    /// A carrier is a mage; an affinity gene's carrier is BORN to it (or now and then to one of its divergents, at the roll's
    /// own odds), and one who already had another affinity holds this one too, outside their slots. They pass to children
    /// whether carried as endogenes or xenogenes (vanilla never passes a xenogene on, and a player can only implant those):
    /// half a chance from one parent, sure from both. The rules and every number are MINE.
    /// </summary>
    public class Gene_Magic : Gene
    {
        public const string Prefix = "MO_Gene_";

        /// <summary>The affinity it carries, or null (the mage-born gene).</summary>
        public string Affinity => MagicGenes.AffinityOf(def);

        public override void PostAdd()
        {
            base.PostAdd();
            pawn?.TryGetComp<CompManaCore>()?.Notify_GenesChanged();
        }

        public override void PostRemove()
        {
            base.PostRemove();
            pawn?.TryGetComp<CompManaCore>()?.Notify_GenesChanged();
        }
    }

    public static class MagicGenes
    {
        public static bool IsMagic(GeneDef g) => g?.geneClass != null && typeof(Gene_Magic).IsAssignableFrom(g.geneClass);

        public static string AffinityOf(GeneDef g)
        {
            if (!IsMagic(g) || !g.defName.StartsWith(Gene_Magic.Prefix)) return null;
            string key = g.defName.Substring(Gene_Magic.Prefix.Length);
            return Affinities.Get(key).HasValue ? key : null;
        }

        /// <summary>What their active magic genes make them: a mage or not, and the affinity of the first affinity gene.</summary>
        public static void Read(Pawn p, out bool mage, out string affinity)
        {
            mage = false;
            affinity = null;
            List<Gene> genes = p?.genes?.GenesListForReading;
            if (genes == null) return;
            for (int i = 0; i < genes.Count; i++)
            {
                if (!(genes[i] is Gene_Magic g) || !g.Active) continue;
                mage = true;
                if (affinity == null) affinity = g.Affinity;
            }
        }

        /// <summary>An affinity or, at the roll's own odds, one of its divergents.</summary>
        public static string Family(string key)
        {
            float total = 0f;
            foreach (Affinities.Info a in Affinities.All) if (a.key == key || a.parent == key) total += Affinities.WeightOf(a);
            float pick = Rand.Range(0f, total);
            foreach (Affinities.Info a in Affinities.All)
            {
                if (a.key != key && a.parent != key) continue;
                float w = Affinities.WeightOf(a);
                if (pick < w) return a.key;
                pick -= w;
            }
            return key;
        }

        /// <summary>Born to that affinity's family (itself or one of its divergents).</summary>
        public static bool InFamily(string affinity, string key) =>
            affinity != null && (affinity == key || Affinities.Get(affinity)?.parent == key);

        // Every magic gene a parent carries, endogene or xenogene, active or not (a carrier passes it on).
        internal static IEnumerable<GeneDef> Carried(Pawn p)
        {
            List<Gene> genes = p?.genes?.GenesListForReading;
            if (genes == null) yield break;
            for (int i = 0; i < genes.Count; i++) if (genes[i] is Gene_Magic) yield return genes[i].def;
        }
    }

    /// <summary>
    /// A child's magic genes: vanilla passes endogenes only (and never archite ones, as the primordial affinities' are), so
    /// its draw of them is replaced by ours, over both kinds: half a chance from one parent, sure from both; of two
    /// different affinity genes that both pass, one at random (they exclude each other). Embryos and pregnancies alike
    /// (both draw here).
    /// </summary>
    [HarmonyPatch(typeof(PregnancyUtility), nameof(PregnancyUtility.GetInheritedGenes),
        new[] { typeof(Pawn), typeof(Pawn), typeof(bool) }, new[] { ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Out })]
    public static class MagicGenes_Inherit
    {
        static void Postfix(Pawn father, Pawn mother, List<GeneDef> __result)
        {
            if (__result == null) return;
            __result.RemoveAll(MagicGenes.IsMagic);
            var fromFather = new HashSet<GeneDef>(MagicGenes.Carried(father));
            var fromMother = new HashSet<GeneDef>(MagicGenes.Carried(mother));
            var carried = new HashSet<GeneDef>(fromFather);
            carried.UnionWith(fromMother);
            GeneDef affinity = null;
            int seen = 0;
            foreach (GeneDef g in carried)
            {
                if (!Rand.Chance(fromFather.Contains(g) && fromMother.Contains(g) ? 1f : 0.5f)) continue;
                if (MagicGenes.AffinityOf(g) == null) { __result.Add(g); continue; }
                // of the affinity genes that pass, each is kept with an even chance (reservoir of one)
                if (Rand.Chance(1f / ++seen)) affinity = g;
            }
            if (affinity != null) __result.Add(affinity);
        }
    }
}
