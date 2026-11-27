using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace ManaOdyssey.Hud
{
    /// <summary>
    /// The button of a spell, in the mana bar's look, so a spell is told from the game's buttons at a glance: the
    /// bar's navy panel and gold hairline, a well where the spell's picture sits in its affinity's colours,
    /// round it the Magic Tree's square frame of its tier (corner gems from Adept, a second frame from Saint, points
    /// from King, sparkles for a God spell), its level as pips on the frame's foot, its mana cost in a chip, its name
    /// on a plate under it.
    ///
    ///   cooldown        a dark veil over the well that draws back up as it recharges, its edge lit, the time left
    ///   came back       a white light round the frame and a glint (0.7 s)
    ///   short of mana   the picture and its glow dim, the cost turns red
    ///   aiming, casting the frame glows in the affinity's colour, pulsing
    ///   hover           the frame lights up in gold
    ///   disabled        everything grey (the game's own grey material), as a game's button is
    ///
    /// Only the picture: the game's Command still does the clicking, the tooltip, the hotkey and the sounds (the
    /// spell commands give it a clear background and no label, and draw this in DrawIcon). Drawn on Repaint only.
    /// Every animation is a function of real time: OnGUI runs several times a frame.
    ///
    /// The pieces and this layout are baked together by AManaOdyssey-Dev/UI/gen_spell_button.py (its preview
    /// draws the same states): the constants below mirror it.
    /// </summary>
    [StaticConstructorOnStartup]
    public static class SpellButton
    {
        // Layout in button pixels, mirrored from gen_spell_button.py.
        private const float Size = 75f, C = Size / 2f, WellHalf = 28f, FrameW = 3f, Picto = 48f;
        private const float PipGap = 6f, PipSize = 7f, ChipH = 12f, PlateH = 15f;
        private const float PipY = C + WellHalf + FrameW / 2f;

        private const float NamePx = 11f, LinePx = 12f, CostPx = 10f, TimePx = 16f;
        private const float FlashTime = 0.7f, GlintEvery = 7f, GlintCross = 0.9f;

        private static readonly Color Cream = new Color(236 / 255f, 229 / 255f, 216 / 255f);
        private static readonly Color Muted = new Color(165 / 255f, 164 / 255f, 166 / 255f);
        private static readonly Color GoldHi = new Color(246 / 255f, 226 / 255f, 172 / 255f);
        private static readonly Color Short = new Color(0.93f, 0.5f, 0.46f);
        private static readonly Color Shadow = new Color(0.04f, 0.05f, 0.09f, 0.85f);
        private static readonly Color RawMana = new Color(74 / 255f, 186 / 255f, 1f);

        private static readonly Texture2D Panel, Halo, Veil, Edge, Shimmer, Pip, PipOn, Chip, Plate;
        private static readonly Texture2D[] Frames = new Texture2D[7];
        public static readonly bool Ready;

        private static readonly Dictionary<SpellDef, List<string>> names = new Dictionary<SpellDef, List<string>>();

        static SpellButton()
        {
            Texture2D L(string n) => UiTex.Load("SpellButton", n);
            Panel = L("Panel"); Halo = L("Halo"); Veil = L("Veil"); Edge = L("Edge");
            Shimmer = L("Shimmer"); Pip = L("Pip"); PipOn = L("PipOn"); Chip = L("Chip"); Plate = L("Plate");
            Ready = Panel && Halo && Veil && Edge && Shimmer && Pip && PipOn && Chip && Plate;
            foreach (int design in new[] { 0, 1, 3, 4, 6 })
            {
                Texture2D f = L("Frame" + design);
                Ready &= f != null;
                // the tree's tier designs: Novice, Adept-Expert, Saint, King-Emperor, God
                for (int t = 0; t < 7; t++) if (TreeTex.DesignOf(t) == design) Frames[t] = f;
            }
        }

        /// <param name="gray">The game's grey material when it shows the button disabled, else null.</param>
        /// <param name="real">A spell cast for real (costs, cooldowns); false for the dev Magic tab's looks-only casts.</param>
        public static void Draw(Rect r, Pawn pawn, SpellDef spell, int level, Material gray, bool real)
        {
            if (Event.current.type != EventType.Repaint || spell == null) return;
            CompManaCast comp = real ? pawn?.TryGetComp<CompManaCast>() : null;
            int left = comp != null ? comp.CooldownLeft(spell) : 0;
            float cost = real ? ManaCastUtility.ManaCostOf(pawn, spell) : 0f;
            bool poor = comp != null && gray == null && comp.Mana < cost;     // the cost turns red
            bool active = comp != null && (comp.current?.spell == spell || comp.Aiming(spell));
            // an artefact's spell shows its charges where a mana cost would be
            Artefacts.CompArtefact art = real ? Artefacts.Artefact.For(pawn, spell) : null;
            Paint(r, spell, level, gray, left, left > 0 ? Mathf.Max(left, ManaCastUtility.Cooldown(pawn, spell) * 60f) : 1f,
                real && art == null ? cost : -1f, poor || art != null && art.RemainingCharges == 0, active, Flash(comp, spell, left, Time.realtimeSinceStartup), comp != null && comp.autoCast.Contains(spell));
            if (art != null) TextChip(r, art.LabelRemaining.Replace(" ", ""), art.RemainingCharges == 0, gray);
        }

        /// <summary>
        /// A SUMMON's spell (2026-11-18, the user: "make the summon spell button use the spell button style"): the same
        /// button, its own recharge (<paramref name="left"/> of <paramref name="total"/> ticks), no mana chip (it costs none),
        /// glowing while it casts.
        /// </summary>
        public static void DrawSummon(Rect r, SpellDef spell, int level, Material gray, int left, int total, bool active, bool auto = false)
        {
            if (Event.current.type != EventType.Repaint || spell == null) return;
            Paint(r, spell, level, gray, left, Mathf.Max(1, total), -1f, false, active, 0f, auto);
        }

        /// <summary>
        /// The spell's picture as this button draws it, at the size it draws it: also a spell command's `icon`, so no
        /// second size of it is made that nothing would draw.
        /// </summary>
        public static Texture IconFor(SpellDef spell)
        {
            if (!Ready) return SpellIcons.For(spell);
            return SpellIcons.Coloured(spell, Mathf.RoundToInt((SpellIcons.IsTile(spell) ? 2f * WellHalf : Picto) * Prefs.UIScale));
        }

        // cost < 0: no mana chip.
        private static void Paint(Rect r, SpellDef spell, int level, Material gray, int left, float total, float cost, bool poor, bool active, float flash, bool auto)
        {
            float now = Time.realtimeSinceStartup;
            float phase = (spell.shortHash % 97) * 0.37f;
            bool off = gray != null;
            bool shortOf = poor && left == 0;                             // a spell that is ready but cannot be paid dims
            Color tint = Core.Affinities.Get(spell.affinity)?.color ?? RawMana;
            Rect well = new Rect(r.x + C - WellHalf, r.y + C - WellHalf, 2f * WellHalf, 2f * WellHalf);

            Tex(r, Panel, gray, Color.white);
            // its colour is in the picture itself (SpellIcons.Coloured), nothing is laid behind it; a painted tile fills the
            // well (the frame covers its edge), anything else sits in the picture's box; made at its screen size and set on
            // whole screen pixels, one texel a pixel
            float ui = Prefs.UIScale, box = SpellIcons.IsTile(spell) ? 2f * WellHalf : Picto;
            int side = Mathf.RoundToInt(box * ui);
            Texture pic = IconFor(spell);
            if (pic != null)
                Tex(new Rect(Mathf.Round((r.x + C - box / 2f) * ui) / ui, Mathf.Round((r.y + C - box / 2f) * ui) / ui, side / ui, side / ui),
                    pic, gray, new Color(1f, 1f, 1f, off ? 0.55f : shortOf ? 0.5f : 1f));

            if (left > 0) Cooldown(well, left, Mathf.Max(left, total));
            // a glint across the well: now and then, and when the spell comes back
            float glint = flash > 0f ? 1f - flash : ((now + phase) % GlintEvery) / GlintCross;
            if (!off && left == 0 && glint < 1f) Glint(well, glint, flash > 0f ? 0.9f : 0.45f);

            Tex(r, Frames[Mathf.Clamp((int)spell.tier, 0, 6)], gray, Color.white);
            if (flash > 0f) Tex(r, Halo, null, new Color(1f, 1f, 1f, 0.85f * flash));
            else if (active) Tex(r, Halo, null, Alpha(tint, 0.65f + 0.25f * Mathf.Sin(now * 6f)));
            else if (!off && Mouse.IsOver(r)) Tex(r, Halo, null, Alpha(GoldHi, 0.75f));

            List<string> name = NameOf(spell);
            float plateTop = r.yMax - PlateH + 12f - LinePx * (name.Count - 1);
            if (level > 0 && !Forge.Spellforge.IsForged(spell)) Pips(r, Mathf.Min(r.y + PipY, plateTop - 3.5f), level, gray);
            if (cost >= 0f) CostChip(r, cost, poor, gray);
            if (auto) AutoChip(r, gray);
            NamePlate(r, plateTop, name, off);
            GUI.color = Color.white;
        }

        // -- The pieces ---------------------------------------------------------------------------------------------

        private static void Cooldown(Rect well, int left, float total)
        {
            float f = Mathf.Clamp01(left / total);
            // the top of the veil (texture coordinates count up from the bottom)
            GUI.DrawTextureWithTexCoords(new Rect(well.x, well.y, well.width, well.height * f), Veil, new Rect(0f, 1f - f, 1f, f));
            float eh = Edge.height / 2f;
            GUI.DrawTexture(new Rect(well.x, well.y + well.height * f - eh / 2f, well.width, eh), Edge);
            float s = left / 60f;
            string t = s >= 60f ? (int)(s / 60f) + ":" + ((int)(s % 60f)).ToString("00") : s >= 10f ? Mathf.CeilToInt(s).ToString() : s.ToString("0.0");
            Rect at = well;
            at.position += Vector2.one;
            UiText.Label(at, t, TimePx, Shadow, TextAnchor.MiddleCenter);
            UiText.Label(well, t, TimePx, Color.white, TextAnchor.MiddleCenter);
        }

        private static void Glint(Rect well, float t, float alpha)
        {
            float w = Shimmer.width / 2f;           // baked at 2 texels a pixel
            GUI.BeginGroup(well);
            GUI.color = new Color(1f, 1f, 1f, alpha);
            GUI.DrawTexture(new Rect(Mathf.Lerp(-w, well.width, t), 0f, w, well.height), Shimmer);
            GUI.color = Color.white;
            GUI.EndGroup();
        }

        private static void Pips(Rect r, float y, int level, Material gray)
        {
            for (int i = 0; i < 5; i++)
            {
                Rect p = new Rect(r.x + C + (i - 2) * PipGap - PipSize / 2f, y - PipSize / 2f, PipSize, PipSize);
                Tex(p, i < level ? PipOn : Pip, gray, Color.white);
            }
        }

        // The mana a cast costs, top right: the mana bar's sigil and the number.
        private static void CostChip(Rect r, float cost, bool shortOf, Material gray)
        {
            string n = Mathf.RoundToInt(cost).ToString();
            float w = 3f + 9f + 1.5f + UiText.Width(n, CostPx) + 4f;
            Rect chip = new Rect(r.xMax - 2.5f - w, r.y + 2.5f, w, ChipH);
            float cap = ChipH / 2f;
            Slice(new Rect(chip.x, chip.y, cap, ChipH), new Rect(0f, 0f, 0.25f, 1f), gray);
            Slice(new Rect(chip.x + cap, chip.y, w - 2f * cap, ChipH), new Rect(0.25f, 0f, 0.5f, 1f), gray);
            Slice(new Rect(chip.xMax - cap, chip.y, cap, ChipH), new Rect(0.75f, 0f, 0.25f, 1f), gray);
            if (ManaBarTex.Ready) Tex(new Rect(chip.x + 2.5f, chip.y + 1.5f, 9f, 9f), ManaBarTex.Icon, gray, Color.white);
            UiText.Label(new Rect(chip.x + 13f, chip.y, w - 13f, ChipH), n, CostPx, gray != null ? Muted : shortOf ? Short : Cream);
        }

        // An artefact's charges, top right: the cost chip's look, no sigil.
        private static void TextChip(Rect r, string n, bool none, Material gray)
        {
            float w = 4f + UiText.Width(n, CostPx) + 4f, cap = ChipH / 2f;
            Rect chip = new Rect(r.xMax - 2.5f - w, r.y + 2.5f, w, ChipH);
            Slice(new Rect(chip.x, chip.y, cap, ChipH), new Rect(0f, 0f, 0.25f, 1f), gray);
            Slice(new Rect(chip.x + cap, chip.y, w - 2f * cap, ChipH), new Rect(0.25f, 0f, 0.5f, 1f), gray);
            Slice(new Rect(chip.xMax - cap, chip.y, cap, ChipH), new Rect(0.75f, 0f, 0.25f, 1f), gray);
            UiText.Label(chip, n, CostPx, gray != null ? Muted : none ? Short : Cream, TextAnchor.MiddleCenter);
        }

        // A spell set to auto-cast, top left: the cost chip's look, "AUTO" in gold.
        private static void AutoChip(Rect r, Material gray)
        {
            string n = "MO_Auto_Chip".Translate();
            float w = 4f + UiText.Width(n, CostPx) + 4f, cap = ChipH / 2f;
            Rect chip = new Rect(r.x + 2.5f, r.y + 2.5f, w, ChipH);
            Slice(new Rect(chip.x, chip.y, cap, ChipH), new Rect(0f, 0f, 0.25f, 1f), gray);
            Slice(new Rect(chip.x + cap, chip.y, w - 2f * cap, ChipH), new Rect(0.25f, 0f, 0.5f, 1f), gray);
            Slice(new Rect(chip.xMax - cap, chip.y, cap, ChipH), new Rect(0.75f, 0f, 0.25f, 1f), gray);
            UiText.Label(chip, n, CostPx, gray != null ? Muted : GoldHi, TextAnchor.MiddleCenter);
        }

        // The name, under the button as the game's label is (its foot at 12 px under it), one or two lines.
        private static void NamePlate(Rect r, float top, List<string> lines, bool off)
        {
            float h = r.yMax + 12f - top, cap = 5f, v = cap / PlateH;
            GUI.DrawTextureWithTexCoords(new Rect(r.x, top, r.width, cap), Plate, new Rect(0f, 1f - v, 1f, v));
            GUI.DrawTextureWithTexCoords(new Rect(r.x, top + cap, r.width, h - 2f * cap), Plate, new Rect(0f, v, 1f, 1f - 2f * v));
            GUI.DrawTextureWithTexCoords(new Rect(r.x, top + h - cap, r.width, cap), Plate, new Rect(0f, 0f, 1f, v));
            for (int i = 0; i < lines.Count; i++)
                UiText.Label(new Rect(r.x + 3f, top + 1.5f + i * LinePx, r.width - 6f, LinePx), lines[i], NamePx, off ? Muted : Cream, TextAnchor.MiddleCenter);
        }

        private static List<string> NameOf(SpellDef spell)
        {
            if (names.TryGetValue(spell, out List<string> lines)) return lines;
            lines = UiText.Wrap(spell.LabelCap, NamePx, Size - 6f);
            if (lines.Count == 0) lines.Add("");
            if (lines.Count > 2) lines = new List<string> { lines[0], string.Join(" ", lines.GetRange(1, lines.Count - 1)) };
            return names[spell] = lines;
        }

        // 1 when the spell has just come back from its cooldown, down to 0 over FlashTime.
        private static float Flash(CompManaCast comp, SpellDef spell, int left, float now)
        {
            if (comp == null) return 0f;
            Dictionary<SpellDef, float> seen = comp.uiReady;
            if (left > 0)
            {
                seen[spell] = -1f;
                return 0f;
            }
            if (!seen.TryGetValue(spell, out float at)) return 0f;
            if (at < 0f) seen[spell] = at = now;
            return Mathf.Clamp01(1f - (now - at) / FlashTime);
        }

        private static void Slice(Rect at, Rect uv, Material gray)
        {
            GUI.color = Color.white;
            GenUI.DrawTextureWithMaterial(at, Chip, gray, uv);
        }

        private static void Tex(Rect at, Texture tex, Material mat, Color color)
        {
            if (tex == null) return;
            GUI.color = color;
            GenUI.DrawTextureWithMaterial(at, tex, mat);
        }

        private static Color Alpha(Color c, float a) => new Color(c.r, c.g, c.b, a);
    }
}
