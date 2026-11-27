using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace ManaOdyssey
{
    /// <summary>
    /// BURNING PAWNS KEEP FIGHTING (2026-11-18, the user: "remove the fire pannicking gimmick from pawns when they cant fight
    /// and act properly when on fire ... it just make the fire affinity too OP"; setting <c>burningKeepsFighting</c>, on by
    /// default). The game's BurningResponse think tree has a burning pawn jump in water, beat at the flames or run: its
    /// root is this node (Patches/BurningPawns.xml), which lets that happen only with the setting off. A fire on a pawn
    /// never dies out by itself in the game (only beaten out, rain or vacuum), so with the setting on it goes out
    /// <see cref="BurnOutTicks"/> after it caught, as if swatted out on the move: it still hurts, it no longer disables.
    /// </summary>
    public class ThinkNode_ConditionalBurningPanics : ThinkNode_ConditionalBurning
    {
        protected override bool Satisfied(Pawn pawn) => !(ManaOdysseyMod.Settings?.burningKeepsFighting ?? false) && base.Satisfied(pawn);
    }

    public static class BurningPawns
    {
        public static int BurnOutTicks => UnityEngine.Mathf.RoundToInt(ManaOdysseySettings.Current.burnOutSeconds * 60f);     // shipped 4 s
        private static readonly List<Thing> ended = new List<Thing>();

        public static void Tick(Map map)
        {
            if (!(ManaOdysseyMod.Settings?.burningKeepsFighting ?? false) || !map.IsHashIntervalTick(30)) return;
            List<Thing> fires = map.listerThings.ThingsOfDef(ThingDefOf.Fire);
            for (int i = 0; i < fires.Count; i++)
                if (fires[i] is Fire f && f.parent is Pawn && f.TicksSinceSpawn >= BurnOutTicks) ended.Add(f);
            for (int i = 0; i < ended.Count; i++) if (!ended[i].Destroyed) ended[i].Destroy();
            ended.Clear();
        }
    }
}
