using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Verse;
using Set = ManaOdyssey.ManaOdysseySettings;

namespace ManaOdyssey
{
    public enum SettingsTab { General, Mages, Progression, Mana, Spells, Summons, Strangers, Council, Economy, Interface }

    public enum SettingKind { Toggle, Float, Int, Choice, IntTable, FloatTable }

    /// <summary>How a value reads in the window. Storage is always the raw number.</summary>
    public enum SettingUnit { Plain, Multiplier, Percent, Days, Hours, Seconds, Stars }

    /// <summary>What the columns of a table stand for.</summary>
    public enum TableColumns { Tiers }

    /// <summary>
    /// One setting: a field on <see cref="ManaOdysseySettings"/> plus everything the window, the scribe and the clamp
    /// need to know about it. Built only by <see cref="SettingsRegistry"/>. (The Dungeons' design, copied: Mana Odyssey
    /// references no other mod.)
    /// </summary>
    public sealed class SettingEntry
    {
        public readonly string field;
        public readonly SettingsTab tab;
        public readonly string section;
        public readonly SettingKind kind;
        public readonly FieldInfo info;

        public float min;
        public float max;
        public float step = -1f;
        public SettingUnit unit;
        public string format = "0.##";
        public bool zeroIsOff;
        public TableColumns columns;
        public int length;
        /// <summary>The game must be started again for a change to show (the mana lore).</summary>
        public bool restart;

        internal SettingEntry(string field, SettingsTab tab, string section, SettingKind kind)
        {
            this.field = field;
            this.tab = tab;
            this.section = section;
            this.kind = kind;
            info = typeof(Set).GetField(field, BindingFlags.Public | BindingFlags.Instance);
            if (info == null)
                throw new ArgumentException($"ManaOdysseySettings has no public field '{field}'.");
        }

        public string LabelKey => "MO_Set_" + char.ToUpperInvariant(this.field[0]) + this.field.Substring(1);
        public string DescKey => LabelKey + "_Desc";
        public string SectionKey => "MO_SetSection_" + section;

        public bool IsTable => kind == SettingKind.IntTable || kind == SettingKind.FloatTable;

        /// <summary>Chainable: zero reads as Off.</summary>
        public SettingEntry Off() { zeroIsOff = true; return this; }
        public SettingEntry Format(string f) { format = f; return this; }
        public SettingEntry Restart() { restart = true; return this; }

        // ── Values ──

        public bool GetBool(Set s) => (bool)info.GetValue(s);
        public void SetBool(Set s, bool v) => info.SetValue(s, v);

        public float GetFloat(Set s)
        {
            object o = info.GetValue(s);
            if (o is int i) return i;
            if (o is Enum e) return Convert.ToInt32(e);
            return (float)o;
        }

        public void SetFloat(Set s, float v)
        {
            switch (kind)
            {
                case SettingKind.Int: info.SetValue(s, Mathf.RoundToInt(v)); break;
                case SettingKind.Choice: info.SetValue(s, Enum.ToObject(info.FieldType, Mathf.Clamp(Mathf.RoundToInt(v), 0, Mathf.RoundToInt(max)))); break;
                default: info.SetValue(s, v); break;
            }
        }

        /// <summary>The name of a Choice's option, for its text key (MO_Set_Field_Option).</summary>
        public string OptionKey(int i) => LabelKey + "_" + Enum.GetName(info.FieldType, i);

        public int[] GetInts(Set s) => (int[])info.GetValue(s);
        public float[] GetFloats(Set s) => (float[])info.GetValue(s);

        /// <summary>A float as the stored type would round it; lets presets hand ints in as numbers.</summary>
        public void SetFromObject(Set s, object value)
        {
            switch (kind)
            {
                case SettingKind.Toggle: SetBool(s, Convert.ToBoolean(value)); break;
                case SettingKind.IntTable: info.SetValue(s, ((int[])value).Clone()); break;
                case SettingKind.FloatTable: info.SetValue(s, ((float[])value).Clone()); break;
                default: SetFloat(s, Convert.ToSingle(value)); break;
            }
        }

        /// <summary>Tolerance for "is this still the default": floats drift through slider rounding.</summary>
        private float Epsilon => step > 0f ? step * 0.01f : 1e-4f;

        public bool IsChanged(Set s)
        {
            Set d = Set.Defaults;
            switch (kind)
            {
                case SettingKind.Toggle:
                    return GetBool(s) != GetBool(d);
                case SettingKind.IntTable:
                {
                    int[] a = GetInts(s), b = GetInts(d);
                    if (a == null || a.Length != b.Length) return true;
                    for (int i = 0; i < a.Length; i++)
                        if (a[i] != b[i]) return true;
                    return false;
                }
                case SettingKind.FloatTable:
                {
                    float[] a = GetFloats(s), b = GetFloats(d);
                    if (a == null || a.Length != b.Length) return true;
                    for (int i = 0; i < a.Length; i++)
                        if (Mathf.Abs(a[i] - b[i]) > 1e-4f) return true;
                    return false;
                }
                default:
                    return Mathf.Abs(GetFloat(s) - GetFloat(d)) > Epsilon;
            }
        }

        public void Reset(Set s)
        {
            Set d = Set.Defaults;
            switch (kind)
            {
                case SettingKind.IntTable: info.SetValue(s, GetInts(d).Clone()); break;
                case SettingKind.FloatTable: info.SetValue(s, GetFloats(d).Clone()); break;
                default: info.SetValue(s, info.GetValue(d)); break;
            }
        }

        public void Clamp(Set s)
        {
            switch (kind)
            {
                case SettingKind.Toggle:
                    return;
                case SettingKind.Float:
                    SetFloat(s, float.IsNaN(GetFloat(s)) ? GetFloat(Set.Defaults) : Mathf.Clamp(GetFloat(s), min, max));
                    return;
                case SettingKind.Int:
                case SettingKind.Choice:
                    SetFloat(s, Mathf.Clamp(Mathf.Round(GetFloat(s)), min, max));
                    return;
                case SettingKind.IntTable:
                {
                    int[] v = GetInts(s);
                    if (v == null || v.Length != length) { Reset(s); return; }
                    for (int i = 0; i < v.Length; i++)
                        v[i] = Mathf.Clamp(v[i], Mathf.RoundToInt(min), Mathf.RoundToInt(max));
                    return;
                }
                case SettingKind.FloatTable:
                {
                    float[] v = GetFloats(s);
                    if (v == null || v.Length != length) { Reset(s); return; }
                    for (int i = 0; i < v.Length; i++)
                        v[i] = float.IsNaN(v[i]) ? min : Mathf.Clamp(v[i], min, max);
                    return;
                }
            }
        }

        /// <summary>The field's name is its key in the config file (so the settings saved before 2026-11-26 load unchanged).</summary>
        public void Scribe(Set s)
        {
            Set d = Set.Defaults;
            switch (kind)
            {
                case SettingKind.Toggle:
                {
                    bool v = GetBool(s);
                    Scribe_Values.Look(ref v, field, GetBool(d));
                    SetBool(s, v);
                    return;
                }
                case SettingKind.Float:
                {
                    float v = (float)info.GetValue(s);
                    Scribe_Values.Look(ref v, field, (float)info.GetValue(d));
                    info.SetValue(s, v);
                    return;
                }
                case SettingKind.Int:
                {
                    int v = (int)info.GetValue(s);
                    Scribe_Values.Look(ref v, field, (int)info.GetValue(d));
                    info.SetValue(s, v);
                    return;
                }
                case SettingKind.Choice:
                {
                    // by name, as the game writes an enum ("Full", "Soft", "Off")
                    string v = info.GetValue(s).ToString();
                    Scribe_Values.Look(ref v, field, info.GetValue(d).ToString());
                    if (Verse.Scribe.mode == LoadSaveMode.LoadingVars)
                        info.SetValue(s, v != null && Enum.IsDefined(info.FieldType, v) ? Enum.Parse(info.FieldType, v) : info.GetValue(d));
                    return;
                }
                case SettingKind.IntTable:
                {
                    string text = Set.Join(GetInts(s));
                    Scribe_Values.Look(ref text, field, Set.Join(GetInts(d)));
                    if (Verse.Scribe.mode == LoadSaveMode.LoadingVars)
                        info.SetValue(s, Set.ParseInts(text) ?? (int[])GetInts(d).Clone());
                    return;
                }
                case SettingKind.FloatTable:
                {
                    string text = Set.Join(GetFloats(s));
                    Scribe_Values.Look(ref text, field, Set.Join(GetFloats(d)));
                    if (Verse.Scribe.mode == LoadSaveMode.LoadingVars)
                        info.SetValue(s, Set.ParseFloats(text) ?? (float[])GetFloats(d).Clone());
                    return;
                }
            }
        }
    }

    /// <summary>
    /// Every setting, in the order the window shows them.
    ///
    /// Registration order IS layout order: tabs in enum order, sections in the order they first appear, entries in the
    /// order they are added. A new setting is a field on ManaOdysseySettings, one line here, and two keys in
    /// Languages/English/Keyed/Settings.xml. Bench scenario `settings` checks all three agree.
    /// </summary>
    public static class SettingsRegistry
    {
        public static readonly List<SettingEntry> All = new List<SettingEntry>();

        private static SettingsTab tab;
        private static string section;

        static SettingsRegistry()
        {
            Build();
        }

        /// <summary>Entries of one tab, in order.</summary>
        public static IEnumerable<SettingEntry> InTab(SettingsTab t)
        {
            for (int i = 0; i < All.Count; i++)
                if (All[i].tab == t) yield return All[i];
        }

        public static SettingEntry Find(string field)
        {
            for (int i = 0; i < All.Count; i++)
                if (All[i].field == field) return All[i];
            return null;
        }

        // ── Builders ──

        private static void Tab(SettingsTab t) => tab = t;
        private static void Section(string id) => section = tab + "_" + id;

        private static SettingEntry Add(string field, SettingKind kind)
        {
            var e = new SettingEntry(field, tab, section, kind);
            All.Add(e);
            return e;
        }

        private static SettingEntry Toggle(string field) => Add(field, SettingKind.Toggle);

        private static SettingEntry Float(string field, float min, float max, float step, SettingUnit unit = SettingUnit.Plain)
        {
            SettingEntry e = Add(field, SettingKind.Float);
            e.min = min;
            e.max = max;
            e.step = step;
            e.unit = unit;
            return e;
        }

        /// <summary>A multiplier on something shipped: x1 is the mod as it was balanced.</summary>
        private static SettingEntry Times(string field, float min = 0.25f, float max = 4f) => Float(field, min, max, 0.05f, SettingUnit.Multiplier);

        private static SettingEntry Share(string field, float max = 1f, float step = 0.05f) => Float(field, 0f, max, step, SettingUnit.Percent);

        private static SettingEntry Int(string field, int min, int max, SettingUnit unit = SettingUnit.Plain)
        {
            SettingEntry e = Add(field, SettingKind.Int);
            e.min = min;
            e.max = max;
            e.step = 1f;
            e.unit = unit;
            e.format = "0";
            return e;
        }

        private static SettingEntry Choice(string field)
        {
            SettingEntry e = Add(field, SettingKind.Choice);
            e.min = 0;
            e.max = Enum.GetValues(e.info.FieldType).Length - 1;
            e.step = 1f;
            return e;
        }

        private static SettingEntry Ints(string field, int min, int max)
        {
            SettingEntry e = Add(field, SettingKind.IntTable);
            e.columns = TableColumns.Tiers;
            e.length = 7;
            e.min = min;
            e.max = max;
            e.format = "0";
            return e;
        }

        private static SettingEntry Floats(string field, float min, float max, string format = "0.##")
        {
            SettingEntry e = Add(field, SettingKind.FloatTable);
            e.columns = TableColumns.Tiers;
            e.length = 7;
            e.min = min;
            e.max = max;
            e.format = format;
            return e;
        }

        private static void Build()
        {
            // ═══ General ═══
            Tab(SettingsTab.General);
            Section("Features");
            Toggle(nameof(Set.councilEnabled));
            Toggle(nameof(Set.reactionsEnabled));
            Toggle(nameof(Set.clashesEnabled));
            Toggle(nameof(Set.otherMagesCast));
            Toggle(nameof(Set.manaLore)).Restart();
            Section("Fire");
            Toggle(nameof(Set.burningKeepsFighting));
            Float(nameof(Set.burnOutSeconds), 1f, 30f, 0.5f, SettingUnit.Seconds);

            // ═══ Mages ═══
            Tab(SettingsTab.Mages);
            Section("Births");
            Share(nameof(Set.mageShare), 1f, 0.01f);
            Share(nameof(Set.affinityShare), 1f, 0.01f);
            Section("Rarity");
            Times(nameof(Set.primaryWeight), 0f, 5f);
            Times(nameof(Set.secondaryWeight), 0f, 5f);
            Times(nameof(Set.primordialWeight), 0f, 5f);
            Times(nameof(Set.divergentWeight), 0f, 5f);
            Section("Slots");
            Share(nameof(Set.dualOdds), 0.5f, 0.005f);
            Share(nameof(Set.triOdds), 0.25f, 0.001f);
            Share(nameof(Set.quadraOdds), 0.1f, 0.001f);
            Share(nameof(Set.unattunedOdds), 1f, 0.01f);
            Section("Cores");
            Share(nameof(Set.coreClimbOdds), 0.95f, 0.01f);
            Toggle(nameof(Set.colonistsCappedByThreat));
            Toggle(nameof(Set.strangersCappedByThreat));
            Float(nameof(Set.threatCapFactor), 0.1f, 10f, 0.1f, SettingUnit.Multiplier);

            // ═══ Progression ═══
            Tab(SettingsTab.Progression);
            Section("Core");
            Times(nameof(Set.refineSpeed), 0.1f, 10f);
            Float(nameof(Set.fullHoursADay), 0f, 24f, 0.5f, SettingUnit.Hours);
            Share(nameof(Set.pastFullShare));
            Float(nameof(Set.refineSensitivityCap), 1f, 10f, 0.1f, SettingUnit.Multiplier);
            Section("Points");
            Int(nameof(Set.startingPoints), 0, 50);
            Int(nameof(Set.pointsPerStage), 0, 20);
            Int(nameof(Set.pointsPerBand), 0, 40);
            Float(nameof(Set.meditationPointHours), 0f, 100f, 0.5f, SettingUnit.Hours).Off();
            Int(nameof(Set.castsForFirstPoint), 0, 100).Off();
            Toggle(nameof(Set.castPointsOnlyInFights));
            Section("Learning");
            Toggle(nameof(Set.tiersNeedCore));
            Ints(nameof(Set.stageForTier), 0, Core.CoreStage.Count - 1);
            Ints(nameof(Set.learnCostByTier), 0, 99);
            Int(nameof(Set.passiveCostSmall), 0, 20);
            Int(nameof(Set.passiveCostNotable), 0, 20);
            Int(nameof(Set.passiveCostKeystone), 0, 20);
            Share(nameof(Set.levelStep), 0.5f, 0.01f);

            // ═══ Mana ═══
            Tab(SettingsTab.Mana);
            Section("Reserve");
            Times(nameof(Set.manaReserveFactor), 0.1f, 10f);
            Times(nameof(Set.manaRegenFactor), 0f, 10f);
            Float(nameof(Set.meditationRegenFactor), 1f, 50f, 0.5f, SettingUnit.Multiplier);
            Section("Costs");
            Times(nameof(Set.manaCostFactor), 0f, 5f);
            Floats(nameof(Set.manaByTier), 0f, 5000f, "0.#");
            Times(nameof(Set.rawManaFactor), 0.5f, 3f);
            Share(nameof(Set.heldShare));
            Float(nameof(Set.shieldManaPerDamage), 0.1f, 10f, 0.1f);

            // ═══ Spells ═══
            Tab(SettingsTab.Spells);
            Section("Strength");
            Times(nameof(Set.playerSpellDamage), 0.1f, 5f);
            Times(nameof(Set.strangerSpellDamage), 0.1f, 5f);
            Times(nameof(Set.spellPotency));
            Times(nameof(Set.castRangeFactor));
            Times(nameof(Set.spellDuration));
            Section("Tempo");
            Times(nameof(Set.castSpeedFactor), 0.25f, 5f);
            Times(nameof(Set.cooldownFactor), 0f, 5f);
            Floats(nameof(Set.castTimeByTier), 0f, 60f);
            Section("Clashes");
            Share(nameof(Set.clashEven));
            Section("Domains");
            Times(nameof(Set.domainCastFactor), 0.05f, 1f);
            Times(nameof(Set.domainCooldownFactor), 0.05f, 1f);
            Times(nameof(Set.domainPotency), 1f, 3f);

            // ═══ Summons and the dead ═══
            Tab(SettingsTab.Summons);
            Section("Summons");
            Times(nameof(Set.summonPower), 0.25f, 5f);
            Int(nameof(Set.summonLimitBonus), 0, 10);
            Section("Death");
            Int(nameof(Set.soulCapBase), 0, 200);
            Int(nameof(Set.soulCapPerStage), 0, 50);
            Int(nameof(Set.soldierCapBase), 0, 50);
            Times(nameof(Set.curseRate), 0f, 5f);

            // ═══ Strangers ═══
            Tab(SettingsTab.Strangers);
            Section("Gear");
            Share(nameof(Set.staffShare));
            Share(nameof(Set.robeShare));
            Share(nameof(Set.hatShare));
            Share(nameof(Set.potionShare));
            Share(nameof(Set.grimoireShare));
            Float(nameof(Set.artefactOdds), 0f, 10f, 0.1f, SettingUnit.Multiplier);
            Section("Training");
            Int(nameof(Set.strangerSpellsBase), 1, 30);
            Section("Letters");
            Toggle(nameof(Set.legendaryLetters));

            // ═══ The Magic Council ═══
            Tab(SettingsTab.Council);
            Section("Stars");
            Times(nameof(Set.starGain), 0f, 5f);
            Float(nameof(Set.quietDays), 1f, 120f, 1f, SettingUnit.Days);
            Float(nameof(Set.creepPerDay), 0f, 1f, 0.01f, SettingUnit.Stars);
            Int(nameof(Set.creepStage), 0, Core.CoreStage.Count - 1);
            Section("Events");
            Int(nameof(Set.killsFromStars), 1, 7, SettingUnit.Stars);
            Times(nameof(Set.councilEventInterval), 0.25f, 5f);
            Times(nameof(Set.councilSquadSize));
            Times(nameof(Set.councilFees), 0f, 5f);
            Float(nameof(Set.bribeDays), 0f, 60f, 1f, SettingUnit.Days);

            // ═══ Economy ═══
            Tab(SettingsTab.Economy);
            Section("Value");
            Times(nameof(Set.grimoireValue), 0.1f, 5f);
            Times(nameof(Set.mageValue), 0f, 5f);
            Section("Potions");
            Times(nameof(Set.potionStrength));

            // ═══ Interface ═══
            Tab(SettingsTab.Interface);
            Section("Effects");
            Choice(nameof(Set.impactFrames));
            Share(nameof(Set.cameraShake), 2f);
            Share(nameof(Set.effectVolume), 2f);
            Toggle(nameof(Set.backgroundTextures));
            Section("Text");
            Toggle(nameof(Set.castingSpeech));
            Toggle(nameof(Set.decorativeTitles));
        }
    }
}
