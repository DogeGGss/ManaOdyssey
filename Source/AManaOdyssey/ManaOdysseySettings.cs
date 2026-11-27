using System;
using System.Globalization;
using UnityEngine;
using Verse;

namespace ManaOdyssey
{
    /// <summary>How strongly impact frames (see Vfx/VfxScreen.cs) are shown.</summary>
    public enum ImpactFrameMode
    {
        /// <summary>As authored.</summary>
        Full,
        /// <summary>At less than half strength, and without the colour inversion.</summary>
        Soft,
        /// <summary>Not at all.</summary>
        Off,
    }

    /// <summary>
    /// The mod's settings (2026-11-26, the user: "let players customize the mod as much as they want to make their own
    /// balance, leveling pace etc"). EVERY SETTING IS A PUBLIC FIELD whose default is the value the mod shipped with, so a
    /// player who touches nothing plays the mod as it was balanced. The window, the saving, the clamping, the resets and
    /// the presets all walk <see cref="SettingsRegistry"/> (Settings/, the Dungeons' design): a new setting is a field
    /// here, one line there, and two keys in Languages/English/Keyed/Settings.xml (MO_Set_Field, MO_Set_Field_Desc).
    ///
    /// Gameplay code reads <see cref="Current"/>. A Float's default must be an exact multiple of its slider's step: the
    /// slider snaps on every draw, and a default off the step would change by itself the first time its tab is opened.
    /// A change only ever touches what happens NEXT (a point gained, a spell cast): nothing a save already holds is
    /// taken back or recomputed.
    /// </summary>
    public class ManaOdysseySettings : ModSettings
    {
        /// <summary>The live settings, or the defaults before the mod is constructed.</summary>
        public static ManaOdysseySettings Current => ManaOdysseyMod.Settings ?? Defaults;

        /// <summary>A never-edited copy: what "default" means for resets, the changed marks and the presets.</summary>
        public static readonly ManaOdysseySettings Defaults = new ManaOdysseySettings();

        /// <summary>Bumped on every edit, for whatever caches a value worked out from settings.</summary>
        public int Revision { get; private set; }

        public void MarkChanged() => Revision++;

        /// <summary>A window preference, not a setting: no tab, no reset, no preset.</summary>
        public bool showDescriptions = true;

        // ═══ General ═══════════════════════════════════════════════════════════════════
        /// <summary>The Magic Council: its stars, its letters and what it sends (Council/Notoriety.cs).</summary>
        public bool councilEnabled = true;
        /// <summary>Elemental reactions between spells of two natures (ManaCast/Reactions.cs).</summary>
        public bool reactionsEnabled = true;
        /// <summary>Spells in flight and held beams of two enemies break each other (ManaCast/SpellClash.cs).</summary>
        public bool clashesEnabled = true;
        /// <summary>A pawn on fire keeps fighting, and the fire on them goes out by itself (BurningPawns.cs; the user, 2026-11-18).</summary>
        public bool burningKeepsFighting = true;
        /// <summary>Seconds a fire stays on a pawn while burningKeepsFighting is on.</summary>
        public float burnOutSeconds = 4f;
        /// <summary>The mana lore (Lore/ManaLore.cs): the game's psycast words rewritten as mana's. Read while the game starts.</summary>
        public bool manaLore = true;

        // ═══ Mages: who is born one ════════════════════════════════════════════════════
        /// <summary>The share of people born mages (user, 2026-10-25: "about 1/3 of pawns are mages (should be configurable)").</summary>
        public float mageShare = 0.33f;
        /// <summary>The share of mages born with an affinity; the others have raw mana only (user: "50% of the mage pawns have an affinity").</summary>
        public float affinityShare = 0.5f;
        /// <summary>How often each class of affinity is rolled, against the others (1 = as shipped).</summary>
        public float primaryWeight = 1f, secondaryWeight = 1f, primordialWeight = 1f, divergentWeight = 1f;
        /// <summary>The odds of a mage born to two, three or four affinities, and of a mage with no affinity being unattuned.</summary>
        public float dualOdds = 0.025f, triOdds = 0.005f, quadraOdds = 0.001f, unattunedOdds = 0.2f;
        /// <summary>The chance, stage after stage, that a newly rolled core has already come one stage further.</summary>
        public float coreClimbOdds = 0.72f;
        /// <summary>A core's first stage is capped by the threat the storyteller would send now (Core/CompManaCore.StageByThreat).</summary>
        public bool colonistsCappedByThreat = true, strangersCappedByThreat = true;
        /// <summary>The threat points are multiplied by this before the cap is read: above 1, strong cores come earlier.</summary>
        public float threatCapFactor = 1f;

        // ═══ Progression: the leveling pace ════════════════════════════════════════════
        /// <summary>How fast meditating refines a core.</summary>
        public float refineSpeed = 1f;
        /// <summary>Hours of meditation a day the core takes in fully, and what the hours past them are worth.</summary>
        public float fullHoursADay = 4f, pastFullShare = 0.25f;
        /// <summary>Mana sensitivity speeds refining up to this.</summary>
        public float refineSensitivityCap = 2.5f;
        /// <summary>Spell points: a mage's first, a new core stage's, a new band's.</summary>
        public int startingPoints = 3, pointsPerStage = 2, pointsPerBand = 4;
        /// <summary>Meditating: one point about every this many hours (0: none).</summary>
        public float meditationPointHours = 8f;
        /// <summary>Casting: the n-th point comes at this x n (n + 1) / 2 spells cast (0: none).</summary>
        public int castsForFirstPoint = 5;
        /// <summary>Casts count toward points only while something hostile threatens the colony.</summary>
        public bool castPointsOnlyInFights = true;
        /// <summary>A tier of spells opens at a core stage (stageForTier), or with points alone.</summary>
        public bool tiersNeedCore = true;
        /// <summary>The core stage each tier opens at, Novice to God.</summary>
        public int[] stageForTier = { 0, 3, 6, 9, 12, 15, 17 };
        /// <summary>Points a spell of each tier costs to learn, and each of its levels to raise.</summary>
        public int[] learnCostByTier = { 1, 2, 3, 4, 6, 8, 12 };
        /// <summary>Points a passive costs, by its size.</summary>
        public int passiveCostSmall = 1, passiveCostNotable = 2, passiveCostKeystone = 3;
        /// <summary>What each level of a spell adds to its size and strength.</summary>
        public float levelStep = 0.2f;

        // ═══ Mana ══════════════════════════════════════════════════════════════════════
        public float manaReserveFactor = 1f, manaRegenFactor = 1f;
        /// <summary>Meditating gives mana back this many times as fast.</summary>
        public float meditationRegenFactor = 6f;
        public float manaCostFactor = 1f;
        /// <summary>Mana a spell of each tier costs, Novice to God.</summary>
        public float[] manaByTier = { 8f, 14f, 24f, 40f, 70f, 130f, 280f };
        /// <summary>Raw mana's spells cost this much more than an affinity's.</summary>
        public float rawManaFactor = 1.25f;
        /// <summary>A held spell costs this share of its cost a second.</summary>
        public float heldShare = 0.3f;
        /// <summary>Mana a Mana Shield pays for each point of damage it takes.</summary>
        public float shieldManaPerDamage = 1.5f;

        // ═══ Spells ════════════════════════════════════════════════════════════════════
        /// <summary>Magic damage of the colony's mages, and of everyone else's.</summary>
        public float playerSpellDamage = 1f, strangerSpellDamage = 1f;
        public float spellPotency = 1f, castRangeFactor = 1f, spellDuration = 1f;
        public float castSpeedFactor = 1f, cooldownFactor = 1f;
        /// <summary>Seconds a spell of each tier takes to cast, Novice to God (a spell that names its own keeps it).</summary>
        public float[] castTimeByTier = { 0.6f, 1.2f, 2f, 3f, 5f, 8f, 12f };
        /// <summary>Two spells that meet both break when the weaker carries at least this share of the stronger's damage.</summary>
        public float clashEven = 0.6f;
        /// <summary>Inside its mage's Mana Domain a spell's cast time and cooldown are multiplied by these, its potency by that.</summary>
        public float domainCastFactor = 0.3f, domainCooldownFactor = 0.3f, domainPotency = 1.25f;

        // ═══ Summons and the dead ══════════════════════════════════════════════════════
        public float summonPower = 1f;
        /// <summary>Added to how many of a summon a mage may keep at once.</summary>
        public int summonLimitBonus = 0;
        /// <summary>Souls a Death mage can hold: this, and this a core stage.</summary>
        public int soulCapBase = 10, soulCapPerStage = 5;
        /// <summary>Bound soldiers a Death mage can keep before their core adds any.</summary>
        public int soldierCapBase = 2;
        /// <summary>How fast Ankhseram's curse builds.</summary>
        public float curseRate = 1f;

        // ═══ Strangers: mages not of the colony ════════════════════════════════════════
        /// <summary>Mages who are not the player's cast by themselves (ManaCast/ManaCastAI.cs).</summary>
        public bool otherMagesCast = true;
        /// <summary>The share of stranger mages who come with a staff, a robe, a hat, potions, a grimoire.</summary>
        public float staffShare = 0.85f, robeShare = 0.8f, hatShare = 0.4f, potionShare = 0.6f, grimoireShare = 0.15f;
        /// <summary>The odds that a stranger carries an artefact, against the shipped odds.</summary>
        public float artefactOdds = 1f;
        /// <summary>Spells a trained stranger knows at most: this, and one more every two core stages.</summary>
        public int strangerSpellsBase = 3;
        /// <summary>A letter when a mage who knows a God spell walks onto the map.</summary>
        public bool legendaryLetters = true;

        // ═══ The Magic Council ═════════════════════════════════════════════════════════
        /// <summary>Every star gained is multiplied by this.</summary>
        public float starGain = 1f;
        /// <summary>A star fades after this many days with nothing new.</summary>
        public float quietDays = 15f;
        /// <summary>Stars a day a strong mage (creepStage and up) draws by merely living in the colony, up to one.</summary>
        public float creepPerDay = 0.1f;
        public int creepStage = 6;
        /// <summary>From this many stars the Council's blows kill (7: never).</summary>
        public int killsFromStars = 5;
        /// <summary>Days between the Council's events, squad sizes and what it asks in silver, against the shipped values.</summary>
        public float councilEventInterval = 1f, councilSquadSize = 1f, councilFees = 1f;
        /// <summary>Days before the Council takes a second bribe.</summary>
        public float bribeDays = 5f;

        // ═══ Economy ═══════════════════════════════════════════════════════════════════
        public float grimoireValue = 1f, mageValue = 1f, potionStrength = 1f;

        // ═══ Interface ═════════════════════════════════════════════════════════════════
        public ImpactFrameMode impactFrames = ImpactFrameMode.Full;
        /// <summary>The camera shake of spells, and the volume of their sounds.</summary>
        public float cameraShake = 1f, effectVolume = 1f;
        /// <summary>Mages call their spell over their head as they cast it (ManaCast/CastingSpeech.cs; user, 2026-11-13).</summary>
        public bool castingSpeech = true;
        /// <summary>The Mana tab's two titles in Americaine (the Dungeons' display face) instead of Google Sans.</summary>
        public bool decorativeTitles = true;     // on by default (user, 2026-10-13)
        /// <summary>Effect atlases are read by worker threads (VfxDecoder); off, on the main thread as before 2026-11-24.</summary>
        public bool backgroundTextures = true;

        // ═══ Derived ═══════════════════════════════════════════════════════════════════

        // The Forge studio's "Impact frames" control uses the same three values.
        private const float SoftStrength = 0.45f;

        /// <summary>What impact-frame layers are multiplied by: 1, 0.45 or 0.</summary>
        public float ImpactStrength
        {
            get
            {
                switch (impactFrames)
                {
                    case ImpactFrameMode.Off: return 0f;
                    case ImpactFrameMode.Soft: return SoftStrength;
                    default: return 1f;
                }
            }
        }

        /// <summary>A value of a by-tier table, Novice (0) to God (6).</summary>
        public static T ByTier<T>(T[] table, int tier) => table[Mathf.Clamp(tier, 0, table.Length - 1)];

        // ═══ Saving and loading ════════════════════════════════════════════════════════

        public override void ExposeData()
        {
            base.ExposeData();
            foreach (SettingEntry entry in SettingsRegistry.All)
                entry.Scribe(this);
            Scribe_Values.Look(ref showDescriptions, "showDescriptions", true);
            if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                Normalize();
                MarkChanged();
            }
        }

        /// <summary>Every value back inside its range and every table back to its length (a hand-edited config).</summary>
        public void Normalize()
        {
            foreach (SettingEntry entry in SettingsRegistry.All)
                entry.Clamp(this);
            // a tier never opens before the one under it
            for (int i = 1; i < stageForTier.Length; i++)
                if (stageForTier[i] < stageForTier[i - 1]) stageForTier[i] = stageForTier[i - 1];
        }

        public void ResetAll()
        {
            foreach (SettingEntry entry in SettingsRegistry.All)
                entry.Reset(this);
            MarkChanged();
        }

        public void ResetTab(SettingsTab tab)
        {
            foreach (SettingEntry entry in SettingsRegistry.All)
                if (entry.tab == tab) entry.Reset(this);
            Normalize();
            MarkChanged();
        }

        // Tables save as one comma-separated line in the invariant culture, so a config written on a French machine
        // loads on an English one.

        internal static string Join(int[] values) =>
            values == null ? "" : string.Join(",", Array.ConvertAll(values, v => v.ToString(CultureInfo.InvariantCulture)));

        internal static string Join(float[] values) =>
            values == null ? "" : string.Join(",", Array.ConvertAll(values, v => v.ToString("R", CultureInfo.InvariantCulture)));

        internal static int[] ParseInts(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string[] parts = text.Split(',');
            var result = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                if (!int.TryParse(parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out result[i])) return null;
            return result;
        }

        internal static float[] ParseFloats(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string[] parts = text.Split(',');
            var result = new float[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out result[i])) return null;
            return result;
        }
    }
}
