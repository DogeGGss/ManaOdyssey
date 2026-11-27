using RimWorld;
using Verse;

namespace ManaOdyssey.Core
{
    /// <summary>
    /// A hidden part of every scenario (Patches/MagicTraits.xml adds it to the scenarios no other inherits from, so all
    /// of the game's): starting colonists get their magic traits as they are generated, so the Create characters page
    /// shows who is a mage (<see cref="CompManaCore.SyncTraits"/>). Everyone else gets theirs when they first spawn: a
    /// stranger's core is rolled then, under the raid cap of that moment, as before.
    /// </summary>
    public class ScenPart_MagicTraits : ScenPart
    {
        public override void Notify_PawnGenerated(Pawn pawn, PawnGenerationContext context, bool redressed)
        {
            if (context == PawnGenerationContext.PlayerStarter) pawn.TryGetComp<CompManaCore>()?.SyncTraits();
        }
    }

    /// <summary>After a load, once the game is up: every pawn on a map gets its magic traits (saves made before them too).</summary>
    public class GameComponent_MagicTraits : GameComponent
    {
        public GameComponent_MagicTraits(Game game) { }

        public override void LoadedGame()
        {
            foreach (Map map in Find.Maps)
                foreach (Pawn p in map.mapPawns.AllPawnsSpawned)
                    p.TryGetComp<CompManaCore>()?.SyncTraits();
        }
    }
}
