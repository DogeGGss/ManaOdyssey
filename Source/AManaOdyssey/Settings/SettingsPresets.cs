using System.Collections.Generic;
using Set = ManaOdyssey.ManaOdysseySettings;

namespace ManaOdyssey
{
    /// <summary>
    /// A named starting point: every setting back to default, then a short
    /// list of overrides. Presets never stack. Applying one always starts from
    /// defaults, so what a preset does is exactly what its list says.
    /// </summary>
    public sealed class SettingsPreset
    {
        public readonly string id;
        public readonly Dictionary<string, object> overrides;

        public SettingsPreset(string id, Dictionary<string, object> overrides)
        {
            this.id = id;
            this.overrides = overrides;
        }

        public string LabelKey => "MO_SetPreset_" + id;
        public string DescKey => LabelKey + "_Desc";
    }

    public static class SettingsPresets
    {
        // MINE, all of them: starting points a player can then move by hand.
        public static readonly List<SettingsPreset> All = new List<SettingsPreset>
        {
            new SettingsPreset("Default", new Dictionary<string, object>()),

            // a core in a third of the time, points twice as often
            new SettingsPreset("Quick", new Dictionary<string, object>
            {
                { nameof(Set.refineSpeed), 3f },
                { nameof(Set.fullHoursADay), 8f },
                { nameof(Set.pointsPerStage), 3 },
                { nameof(Set.pointsPerBand), 6 },
                { nameof(Set.meditationPointHours), 4f },
                { nameof(Set.castsForFirstPoint), 3 },
                { nameof(Set.castPointsOnlyInFights), false },
            }),

            // the long road: twice as slow, dearer mana
            new SettingsPreset("Slow", new Dictionary<string, object>
            {
                { nameof(Set.refineSpeed), 0.5f },
                { nameof(Set.startingPoints), 2 },
                { nameof(Set.meditationPointHours), 12f },
                { nameof(Set.castsForFirstPoint), 8 },
                { nameof(Set.manaRegenFactor), 0.75f },
            }),

            // magic everywhere: most people are mages, strangers come strong and geared
            new SettingsPreset("HighMagic", new Dictionary<string, object>
            {
                { nameof(Set.mageShare), 0.7f },
                { nameof(Set.affinityShare), 0.75f },
                { nameof(Set.dualOdds), 0.1f },
                { nameof(Set.threatCapFactor), 2f },
                { nameof(Set.staffShare), 1f },
                { nameof(Set.robeShare), 1f },
                { nameof(Set.artefactOdds), 2f },
            }),

            // a rare gift: one person in ten, no second affinity
            new SettingsPreset("LowMagic", new Dictionary<string, object>
            {
                { nameof(Set.mageShare), 0.1f },
                { nameof(Set.affinityShare), 0.3f },
                { nameof(Set.dualOdds), 0f },
                { nameof(Set.triOdds), 0f },
                { nameof(Set.quadraOdds), 0f },
                { nameof(Set.artefactOdds), 0.5f },
            }),

            // enemy mages hit harder and come stronger; the colony's mana is tighter
            new SettingsPreset("Hard", new Dictionary<string, object>
            {
                { nameof(Set.strangerSpellDamage), 1.5f },
                { nameof(Set.threatCapFactor), 1.5f },
                { nameof(Set.manaRegenFactor), 0.75f },
                { nameof(Set.starGain), 1.5f },
                { nameof(Set.councilSquadSize), 1.5f },
            }),

            new SettingsPreset("NoCouncil", new Dictionary<string, object>
            {
                { nameof(Set.councilEnabled), false },
            }),
        };

        /// <summary>Defaults first, then the preset's list. Window preferences survive.</summary>
        public static void Apply(Set s, SettingsPreset preset)
        {
            bool descriptions = s.showDescriptions;
            s.ResetAll();
            foreach (KeyValuePair<string, object> kv in preset.overrides)
                SettingsRegistry.Find(kv.Key)?.SetFromObject(s, kv.Value);
            s.showDescriptions = descriptions;
            s.Normalize();
            s.MarkChanged();
        }
    }
}
