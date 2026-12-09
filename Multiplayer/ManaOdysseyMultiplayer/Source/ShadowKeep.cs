using HarmonyLib;
using ManaOdyssey;
using RimworldMultiplayer.Api;
using Verse;

namespace ManaOdysseyMultiplayer;

/// <summary>
/// The Shadow Keep's window calls DeathMagic.Summon and DeathMagic.Dismiss straight from its buttons. On a player's
/// game they ran on that game's copy of the world only: the soldier seemed to come out there, the host never knew,
/// and the host's next world put it back. Now they go to the host. Storing goes through the game's targeter, which
/// Rimworld Multiplayer already sends; it is declared too, for the same reason, in case it is called another way.
///
/// A soldier in the keep is not on any map (it is held in the mage's ThingOwner), so soldiers are sent by ThingID and
/// found again on the host in that keep, or among the mage's soldiers. The army (a mage's own, or an artefact's) is
/// sent as the thing that carries it.
/// </summary>
static class ShadowKeep
{
    public static void Install()
    {
        foreach (string m in new[] { nameof(KeepSummon), nameof(KeepDismiss), nameof(KeepStore) })
            Log.Message($"[ManaOdysseyMultiplayer] sync {m}: {Multiplayer.RegisterSyncMethod(typeof(ShadowKeep), m)}");
        var h = Startup.Harmony;
        h.Patch(AccessTools.Method(typeof(DeathMagic), nameof(DeathMagic.Summon)), prefix: new HarmonyMethod(typeof(ShadowKeep), nameof(BeforeSummon)));
        h.Patch(AccessTools.Method(typeof(DeathMagic), nameof(DeathMagic.Dismiss)), prefix: new HarmonyMethod(typeof(ShadowKeep), nameof(BeforeDismiss)));
        h.Patch(AccessTools.Method(typeof(DeathMagic), nameof(DeathMagic.Store)), prefix: new HarmonyMethod(typeof(ShadowKeep), nameof(BeforeStore)));
    }

    // -- Sync methods: run on the host ---------------------------------------------------------------------

    public static void KeepSummon(Pawn mage, Thing armyHolder, string soldierId)
    {
        Orders.running++;
        try
        {
            CompDeathMagic d = Army(mage, armyHolder);
            Pawn soldier = Find(d, soldierId);
            if (soldier != null) DeathMagic.Summon(mage, soldier, d);
        }
        finally { Orders.running--; }
    }

    public static void KeepDismiss(Pawn mage, Thing armyHolder, string soldierId)
    {
        Orders.running++;
        try
        {
            CompDeathMagic d = Army(mage, armyHolder);
            Pawn soldier = Find(d, soldierId);
            if (soldier != null) DeathMagic.Dismiss(mage, soldier, d);
        }
        finally { Orders.running--; }
    }

    public static void KeepStore(Pawn mage, Thing armyHolder, Pawn soldier)
    {
        Orders.running++;
        try { DeathMagic.Store(mage, soldier, Army(mage, armyHolder)); }
        finally { Orders.running--; }
    }

    static CompDeathMagic Army(Pawn mage, Thing holder) =>
        (holder as ThingWithComps)?.GetComp<CompDeathMagic>() ?? CompDeathMagic.Of(mage);

    static Pawn Find(CompDeathMagic d, string id)
    {
        if (d == null || string.IsNullOrEmpty(id)) return null;
        foreach (Pawn p in d.Keep) if (p != null && p.ThingID == id) return p;
        foreach (Pawn p in d.Soldiers) if (p != null && p.ThingID == id) return p;
        return null;
    }

    static Thing HolderOf(Pawn mage, CompDeathMagic army) => army == null || army == CompDeathMagic.Of(mage) ? null : army.parent;

    // -- On a player's game: send instead of running -------------------------------------------------------

    static bool BeforeSummon(Pawn mage, Pawn soldier, CompDeathMagic army, ref bool __result)
    {
        if (Orders.running > 0 || !Startup.OnPlayer) return true;
        CompDeathMagic d = army ?? CompDeathMagic.Of(mage);
        // Only reads, so the window can answer at once; the host decides.
        __result = d != null && soldier != null && mage != null && mage.Spawned && d.Keep.Contains(soldier);
        if (__result) KeepSummon(mage, HolderOf(mage, army), soldier.ThingID);
        return false;
    }

    static bool BeforeDismiss(Pawn mage, Pawn soldier, CompDeathMagic army)
    {
        if (Orders.running > 0 || !Startup.OnPlayer) return true;
        if (soldier != null) KeepDismiss(mage, HolderOf(mage, army), soldier.ThingID);
        return false;
    }

    static bool BeforeStore(Pawn mage, Pawn soldier, CompDeathMagic army)
    {
        if (Orders.running > 0 || !Startup.OnPlayer) return true;
        if (soldier != null) KeepStore(mage, HolderOf(mage, army), soldier);
        return false;
    }
}
