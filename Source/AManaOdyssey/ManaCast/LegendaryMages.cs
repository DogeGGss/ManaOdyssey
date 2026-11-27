using System.Collections.Generic;
using System.Linq;
using System.Text;
using ManaOdyssey.Core;
using RimWorld;
using Verse;

namespace ManaOdyssey
{
    /// <summary>
    /// A letter whenever a LEGENDARY mage (one who has learned a God spell) comes onto a map the player is on (the user,
    /// 2026-10-25: one letter for a hostile mage, one for a neutral one, one for an ally). Looked for every 2 s; each
    /// mage once while they stay on the map, and again if they leave and come back. Those who arrive together share a
    /// letter.
    /// </summary>
    public class MapComponent_LegendaryMages : MapComponent
    {
        private const int Every = 120;
        private enum Side { Hostile, Neutral, Ally }

        private HashSet<int> announced = new HashSet<int>();       // legends on the map who have had their letter (saved)
        private readonly HashSet<int> looked = new HashSet<int>();  // looked at already; not saved, so looked at again after a load
        private readonly HashSet<int> spawned = new HashSet<int>();
        private readonly List<Pawn> fresh = new List<Pawn>();

        public MapComponent_LegendaryMages(Map map) : base(map) { }

        public override void MapComponentTick()
        {
            if (Find.TickManager.TicksGame % Every != 0 || !ManaOdysseySettings.Current.legendaryLetters) return;
            if (!map.IsPlayerHome && map.mapPawns.FreeColonistsSpawnedCount == 0) return;
            IReadOnlyList<Pawn> all = map.mapPawns.AllPawnsSpawned;
            spawned.Clear();
            for (int i = 0; i < all.Count; i++) spawned.Add(all[i].thingIDNumber);
            announced.RemoveWhere(id => !spawned.Contains(id));
            looked.RemoveWhere(id => !spawned.Contains(id));
            for (int i = 0; i < all.Count; i++)
            {
                Pawn p = all[i];
                if (!p.RaceProps.Humanlike || p.Dead || p.Faction == Faction.OfPlayer || p.IsPrisonerOfColony || p.IsSlaveOfColony) continue;
                if (announced.Contains(p.thingIDNumber) || !looked.Add(p.thingIDNumber)) continue;
                CompManaCore core = p.TryGetComp<CompManaCore>();
                bool divine = Artefacts.ArtefactSources.DivineOf(p) != null;      // a Divine artefact's holder is one too
                if (!divine && (core == null || !core.IsMage || core.GodSpells().Count == 0)) continue;
                announced.Add(p.thingIDNumber);
                fresh.Add(p);
            }
            if (fresh.Count == 0) return;
            foreach (IGrouping<Side, Pawn> g in fresh.GroupBy(SideOf)) Send(g.Key, g.ToList());
            fresh.Clear();
        }

        private static Side SideOf(Pawn p)
        {
            if (p.HostileTo(Faction.OfPlayer)) return Side.Hostile;
            return p.Faction != null && p.Faction.PlayerRelationKind == FactionRelationKind.Ally ? Side.Ally : Side.Neutral;
        }

        private void Send(Side side, List<Pawn> mages)
        {
            var lines = new StringBuilder();
            foreach (Pawn p in mages)
            {
                CompManaCore core = p.TryGetComp<CompManaCore>();
                string faction0 = p.Faction != null ? p.Faction.Name : "MO_Legend_NoFaction".Translate().ToString();
                if (Artefacts.ArtefactSources.DivineOf(p) is Artefacts.CompArtefact art && (core == null || !core.IsMage || core.GodSpells().Count == 0))
                {
                    lines.AppendLine("MO_Legend_ArtefactLine".Translate(p.LabelShort.Named("NAME"), faction0.Named("FACTION"), art.parent.LabelNoCount.Named("ARTEFACT"),
                        art.Props.spells.Select(s => s.LabelCap.ToString()).ToCommaList(true).Named("SPELLS")));
                    continue;
                }
                string aff = core.Affinity != null ? Affinities.Label(core.Affinity) : "MO_MageValue_RawMana".Translate().ToString();
                string faction = p.Faction != null ? p.Faction.Name : "MO_Legend_NoFaction".Translate().ToString();
                string gods = core.GodSpells().Select(s => s.LabelCap.ToString()).ToCommaList(true);
                lines.AppendLine("MO_Legend_Line".Translate(p.LabelShort.Named("NAME"), faction.Named("FACTION"), aff.Named("AFFINITY"),
                    CoreStage.Label(core.Stage).Named("CORE"), gods.Named("SPELLS")));
            }
            string key = "MO_Legend_" + side + (mages.Count > 1 ? "_Many" : "");
            LetterDef def = side == Side.Hostile ? LetterDefOf.ThreatBig : side == Side.Ally ? LetterDefOf.PositiveEvent : LetterDefOf.NeutralEvent;
            Find.LetterStack.ReceiveLetter((key + "_Label").Translate(), (key + "_Text").Translate(lines.ToString().TrimEndNewlines().Named("MAGES")),
                def, new LookTargets(mages));
        }

        public override void ExposeData()
        {
            Scribe_Collections.Look(ref announced, "moLegendsAnnounced", LookMode.Value);
            if (announced == null) announced = new HashSet<int>();
        }
    }
}
