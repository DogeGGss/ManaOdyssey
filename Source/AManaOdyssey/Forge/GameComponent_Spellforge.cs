using System.Collections.Generic;
using System.Reflection;
using ManaOdyssey.Core;
using RimWorld;
using Verse;

namespace ManaOdyssey.Forge
{
    /// <summary>
    /// The spells of their own the mages of this game have inscribed (the Spellforge's spellbook). Only the RECIPES are
    /// saved: each is made into a SpellDef again (<see cref="SpellComposer"/>) and put in the database as this is read,
    /// which is before the world and the maps (Game.LoadGame reads its small components first), so the mages' learned
    /// spells, cooldowns and cast jobs, which name their Defs, find them. A new game or another save clears them first.
    /// </summary>
    public class GameComponent_Spellforge : GameComponent
    {
        private List<SpellRecipe> recipes = new List<SpellRecipe>();
        private int nextId = 1;

        public static GameComponent_Spellforge Get => Current.Game?.GetComponent<GameComponent_Spellforge>();

        public GameComponent_Spellforge(Game game)
        {
            Unregister();       // the last game's spells, if any: this game has its own
            // ...and what else the last game left in statics: a Mana Domain that was open stood on in the game loaded after
            // it, and the AI's memory of what it had cast, stamped with a later tick, kept the same mages from casting
            ManaDomain.Active.Clear();
            DomainClashes.Clear();
            ManaCastAI.Forget();
            Reactions.Forget();
            ManaGate.Forget();
        }

        public IReadOnlyList<SpellRecipe> All => recipes;

        /// <summary>A mage's spellbook: what they have inscribed, oldest first.</summary>
        public List<SpellRecipe> BookOf(Pawn mage)
        {
            var book = new List<SpellRecipe>();
            foreach (SpellRecipe r in recipes) if (r.owner == mage) book.Add(r);
            return book;
        }

        public SpellRecipe RecipeOf(SpellDef spell)
        {
            if (!Spellforge.IsForged(spell)) return null;
            foreach (SpellRecipe r in recipes) if (r.DefName == spell.defName) return r;
            return null;
        }

        /// <summary>Why the mage cannot inscribe it now, or null.</summary>
        public static string CannotInscribe(SpellRecipe shaped, Pawn mage)
        {
            CompManaCore core = mage?.TryGetComp<CompManaCore>();
            if (core == null || !core.IsMage) return "MO_Forge_No_NotMage".Translate(mage?.LabelShortCap ?? "?");
            if (shaped.tier > Spellforge.Known(mage)) return "MO_Forge_No_Tier".Translate();
            if (core.SpellPoints < Spellforge.Cost(shaped)) return "MO_Forge_No_Points".Translate(Spellforge.Cost(shaped).Named("N"));
            foreach (SpellLink l in shaped.links)
                if (l.Look == null) return "MO_Forge_No_Look".Translate();
            return null;
        }

        /// <summary>
        /// Writes the spell into the mage's spellbook: it costs what a tree spell of its tier costs, and the mage knows
        /// it from now on (its button is theirs). Null when it cannot be (<see cref="CannotInscribe"/>).
        /// </summary>
        public SpellDef Inscribe(SpellRecipe shaped, Pawn mage)
        {
            if (CannotInscribe(shaped, mage) != null) return null;
            SpellRecipe r = shaped.Copy();
            r.id = nextId++;
            r.owner = mage;
            SpellDef def = Register(r);
            if (def == null) return null;
            if (!mage.TryGetComp<CompManaCore>().LearnForged(def, Spellforge.Cost(r))) { Unregister(def); return null; }
            recipes.Add(r);
            return def;
        }

        public override void ExposeData()
        {
            Scribe_Values.Look(ref nextId, "nextId", 1);
            Scribe_Collections.Look(ref recipes, "recipes", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                if (recipes == null) recipes = new List<SpellRecipe>();
                recipes.RemoveAll(r => r == null || r.links.NullOrEmpty());
                // Now, while nothing that names them has been read yet.
                foreach (SpellRecipe r in recipes) Register(r);
            }
        }

        // ── The Defs ─────────────────────────────────────────────────────────

        private static readonly List<SpellDef> registered = new List<SpellDef>();
        private static MethodInfo remove;

        private static SpellDef Register(SpellRecipe r)
        {
            SpellDef def;
            try { def = SpellComposer.Compose(r); }
            catch (System.Exception e)
            {
                Log.Error($"{ManaOdysseyMod.LogPrefix} the spell of one's own \"{Spellforge.NameOf(r)}\" could not be made: {e}");
                return null;
            }
            if (def == null)
            {
                Log.Warning($"{ManaOdysseyMod.LogPrefix} the spell of one's own \"{Spellforge.NameOf(r)}\" wears a look that is gone: it is left out.");
                return null;
            }
            SpellDef old = DefDatabase<SpellDef>.GetNamedSilentFail(def.defName);
            if (old != null) Unregister(old);
            DefDatabase<SpellDef>.Add(def);
            registered.Add(def);
            if (Prefs.DevMode)
                foreach (string e in def.ConfigErrors())
                    if (!e.Contains("has no <fx>")) Log.Warning($"{ManaOdysseyMod.LogPrefix} {def.defName} ({def.label}): {e}");
            return def;
        }

        private static void Unregister(SpellDef def)
        {
            if (remove == null) remove = typeof(DefDatabase<SpellDef>).GetMethod("Remove", BindingFlags.NonPublic | BindingFlags.Static);
            remove?.Invoke(null, new object[] { def });
            registered.Remove(def);
        }

        private static void Unregister()
        {
            foreach (SpellDef def in registered.ToArray()) Unregister(def);
            registered.Clear();
        }
    }
}
