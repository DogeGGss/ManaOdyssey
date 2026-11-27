using System.Collections.Generic;
using System.Linq;
using System.Text;
using LudeonTK;
using ManaOdyssey.Core;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI.Group;

namespace ManaOdyssey.Council
{
    /// <summary>
    /// The Magic Council's notice of the colony, in stars like GTA's (the user, 2026-11-03: stars "in the letter column
    /// persistent (if no warns don't display any stars ofc), up to 6"). Each mage of the colony holds a share of it, in stars;
    /// the colony's stars are the sum, rounded down. What raises and lowers it and every number here are mine (Notion "Magic
    /// Council: how it behaves in RimWorld", The star system). Only the stars exist so far: nothing is sent at any of them.
    /// </summary>
    public class GameComponent_Notoriety : GameComponent
    {
        public const int MaxStars = 6, WarFloor = 3, HostileFrom = 3;
        // The player's settings (shipped: stage 6, 0.1 a day, 15 days).
        public static int CreepStage => ManaOdysseySettings.Current.creepStage;            // a core this strong is noticed by merely living in the colony...
        public static float CreepPerDay => ManaOdysseySettings.Current.creepPerDay;        // ...up to one star, in ten days
        public static float QuietDays => ManaOdysseySettings.Current.quietDays;            // a star fades after this long with nothing new
        /// <summary>The Council is gone for good, or the player has turned it off: no star counts, nothing is sent.</summary>
        public static bool Asleep => GameComponent_MagicCouncil.Disbanded || !ManaOdysseySettings.Current.councilEnabled;
        private const int LogSize = 6;

        private Dictionary<Pawn, float> shares = new Dictionary<Pawn, float>();
        private List<StarNote> notes = new List<StarNote>();
        private int lastRaised;
        private int shown;
        private Letter_Notoriety letter;
        private List<Pawn> who;
        private List<float> how;

        // What the Council sends (CouncilEvents): when next, the warrant's bounty, the mages registered at a census, and the
        // one demand (census or fine) waiting for the player's answer.
        private int nextEvent = -1, bounty;
        private List<Pawn> registered = new List<Pawn>();
        private CouncilEvent demand;
        private int demandFee, demandUntil, demandId;
        private Lord demandLord;
        private List<Pawn> demandMages;

        public GameComponent_Notoriety(Game game) { }

        public static GameComponent_Notoriety Self => Current.Game?.GetComponent<GameComponent_Notoriety>();

        public float Heat
        {
            get { float h = 0f; foreach (float v in shares.Values) h += v; return h; }
        }

        public static bool AtWar => Faction.OfEmpire is Faction e && e.HostileTo(Faction.OfPlayer);

        public int Stars
        {
            get
            {
                if (Asleep) return 0;
                int s = Mathf.Min(MaxStars, Mathf.FloorToInt(Heat + 1e-4f));
                return WarFloorHolds ? Mathf.Max(s, WarFloor) : s;
            }
        }

        // At war with the Empire the Council hunts the colony's mages: a colony with none is not its business (the user,
        // 2026-11-24). Looked up once an hour; a core nobody has read is not rolled from here (this is asked while loading).
        private int mageLook = -999999;
        private bool anyMage;

        public bool WarFloorHolds
        {
            get
            {
                if (!AtWar) return false;
                int now = Find.TickManager.TicksGame;
                if (now - mageLook >= GenDate.TicksPerHour || now < mageLook)
                {
                    mageLook = now;
                    anyMage = PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists.Any(p => p.TryGetComp<CompManaCore>() is CompManaCore c && c.Rolled && c.IsMage);
                }
                return anyMage;
            }
        }

        // ---------------------------------------------------------------------------------------------------------
        // What raises it

        /// <summary>A mage of the colony let a spell go (CompManaCore.Notify_SpellCast): an Emperor spell is felt across the world.</summary>
        public static void Cast(Pawn by, SpellDef spell)
        {
            if (by?.Faction != Faction.OfPlayer || spell == null || spell.tier < SpellTier.Emperor) return;
            bool forbidden = Forbidden(spell);
            float stars = forbidden ? 3f : spell.tier == SpellTier.God ? 2f : 1f;
            string why = (forbidden ? "MO_Stars_Why_Forbidden" : "MO_Stars_Why_Spell").Translate(by.LabelShortCap.Named("PAWN"), spell.LabelCap.Named("SPELL"),
                ("MO_Tier_" + spell.tier).Translate().Named("TIER"));
            Raise(by, stars, why);
        }

        // The arts only the Council's own may use: Hollowing, Blood of Ages, Rewind, Time Stop (and their divergents' copies).
        private static readonly string[] ForbiddenEnds = { "_Hollowing", "_BloodOfAges", "_Rewind", "_TimeStop" };

        public static bool Forbidden(SpellDef spell) => ForbiddenEnds.Any(e => spell.defName.EndsWith(e));

        /// <summary>Someone died (CompManaCore.Notify_Killed): the Council keeps count of its own dead and the Empire's nobles.</summary>
        public static void Killed(Pawn victim, DamageInfo? dinfo)
        {
            // Anything of the colony's: a colonist, a summon, a mech, an animal, and a TURRET or a TRAP too (the user,
            // 2026-11-24: "make it star cost as well"; a killbox was free).
            Thing killer = dinfo?.Instigator;
            if (victim == null || killer == null || killer.Faction != Faction.OfPlayer) return;
            Pawn by = Blamed(killer);
            if (by == null) return;
            string what;
            float stars;
            switch (victim.kindDef?.defName)
            {
                case "MO_Council_Warden":
                    // DEFENDING THE COLONY IS NO CRIME (the user, 2026-11-24, of my options): a warden killed while the Council
                    // hunts the colony costs nothing. A squad was +1.5 to +3.5 stars, the next one came before a star could
                    // fade, and the stars could only climb. A warden of a peaceful squad (census, fine) still counts.
                    if (victim.Faction != null && victim.Faction.HostileTo(Faction.OfPlayer)) return;
                    what = "MO_Stars_Victim_Warden"; stars = 0.25f; break;
                case "MO_Council_General": what = "MO_Stars_Victim_General"; stars = 2f; break;
                case "MO_Council_Elder": what = "MO_Stars_Victim_Elder"; stars = 3f; break;
                default:
                    if (victim.Faction == null || victim.Faction != Faction.OfEmpire || victim.royalty?.MostSeniorTitle == null) return;
                    what = "MO_Stars_Victim_Noble"; stars = 1f; break;
            }
            Raise(by, stars, killer == by
                ? "MO_Stars_Why_Killed".Translate(by.LabelShortCap.Named("PAWN"), victim.LabelShortCap.Named("VICTIM"), what.Translate().Named("WHAT"))
                : "MO_Stars_Why_KilledBy".Translate(killer.LabelShortCap.Named("KILLER"), victim.LabelShortCap.Named("VICTIM"), what.Translate().Named("WHAT"), by.LabelShortCap.Named("PAWN")));
        }

        /// <summary>
        /// Who answers for a kill: a colonist for their own; for a summon, a risen soldier, a mech or an animal, their master
        /// (the share stayed on a summon that had left, named in the Council's letters, and was lost on the next load).
        /// With no living master, and for a turret or a trap, the colony's most wanted, else anyone of it.
        /// </summary>
        private static Pawn Blamed(Thing by)
        {
            Pawn killer = by as Pawn;
            Pawn master = killer == null ? null : Summons.MasterOf(killer) ?? MechMagic.MasterOf(killer) ?? killer.playerSettings?.Master;
            if (killer != null && master == null && killer.RaceProps.Humanlike) return killer;
            if (master != null && !master.Dead && master.Faction == Faction.OfPlayer) return master;
            return Self?.Wanted().Select(kv => kv.Key).FirstOrDefault() ?? PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists.FirstOrDefault();
        }

        public static void Raise(Pawn by, float stars, string why)
        {
            GameComponent_Notoriety n = Self;
            stars *= ManaOdysseySettings.Current.starGain;
            if (n == null || by == null || stars <= 0f || Asleep) return;
            n.Add(by, stars);
            n.lastRaised = Find.TickManager.TicksGame;
            n.Note(why, stars);
            n.Changed(why);
        }

        private void Add(Pawn p, float stars) => shares[p] = (shares.TryGetValue(p, out float v) ? v : 0f) + stars;

        // Every share shrinks alike, so whoever drew most of it keeps most of it.
        private void Lower(float stars, string why)
        {
            float heat = Heat;
            if (heat <= 0f) return;
            float k = Mathf.Max(0f, heat - stars) / heat;
            foreach (Pawn p in shares.Keys.ToList()) shares[p] *= k;
            Note(why, -Mathf.Min(stars, heat));
            Changed(why);
        }

        private void Note(string text, float delta)
        {
            notes.Insert(0, new StarNote { text = text, delta = delta, tick = Find.TickManager.TicksGame });
            if (notes.Count > LogSize) notes.RemoveRange(LogSize, notes.Count - LogSize);
        }

        /// <summary>What moved the stars, newest first.</summary>
        public List<StarNote> Notes => notes;

        // ---------------------------------------------------------------------------------------------------------
        // Time

        public override void GameComponentTick()
        {
            int now = Find.TickManager.TicksGame;
            if (now % GenDate.TicksPerHour != 77) return;
            Prune();
            if (now % GenDate.TicksPerDay == 77) Daily(now);
            Changed(null);
            TickEvents(now);
        }

        // ---------------------------------------------------------------------------------------------------------
        // What the Council sends: a first event 3 to 6 days after the first star, then one every 12 to 18 days while it is
        // peaceful (1, 2 stars) and every 8 to 12 once it is hostile (CouncilEvents.Pick says which).

        private void TickEvents(int now)
        {
            if (Asleep) return;
            if (demand != CouncilEvent.None && (now >= demandUntil || demandLord?.Map == null)) Answer(false);
            int s = Stars;
            if (s < HostileFrom) bounty = 0;
            if (s == 0) { nextEvent = -1; return; }
            float pace = ManaOdysseySettings.Current.councilEventInterval;
            if (nextEvent < 0) nextEvent = now + (int)(Rand.Range(3f, 6f) * pace * GenDate.TicksPerDay);
            if (now < nextEvent) return;
            CouncilEvent e = CouncilEvents.Pick(s);
            bool sent = CouncilEvents.Send(e, Find.AnyPlayerHomeMap);
            float days = !sent ? 1f : (CouncilEvents.Hostile(e) ? Rand.Range(8f, 12f) : Rand.Range(12f, 18f)) * pace;
            nextEvent = now + (int)(days * GenDate.TicksPerDay);
        }

        /// <summary>A census or a fine waits for an answer (it replaces one still waiting); its id goes on the letter.</summary>
        public int Demand(CouncilEvent e, int fee, Lord lord, List<Pawn> mages)
        {
            demand = e;
            demandFee = fee;
            demandLord = lord;
            demandMages = mages;
            demandUntil = Find.TickManager.TicksGame + CouncilEvents.AnswerTicks;
            return demandId = Find.TickManager.TicksGame;
        }

        public bool Pending(int id) => demand != CouncilEvent.None && id == demandId;
        public CouncilEvent DemandKind => demand;
        public int DemandFee => demandFee;
        public Map DemandMap => demandLord?.Map;

        /// <summary>
        /// The answer to the census or the fine (no answer within a day is a refusal). Registering takes the strong mages off
        /// the Council's books (they no longer creep the colony up); paying the fine takes a star off; refusing it is a third
        /// star, and the squad that brought it turns on the colony.
        /// </summary>
        public void Answer(bool pay)
        {
            CouncilEvent was = demand;
            Lord lord = demandLord;
            List<Pawn> mages = demandMages;
            int fee = demandFee;
            if (was == CouncilEvent.None) return;
            if (pay && !CouncilEvents.TakeSilver(lord?.Map, fee)) return;
            demand = CouncilEvent.None;
            demandLord = null;
            demandMages = null;
            // its letter goes with it, however it was answered (by the letter, a day's silence, or the squad gone)
            foreach (ChoiceLetter_CouncilDemand l in Find.LetterStack.LettersListForReading.OfType<ChoiceLetter_CouncilDemand>().Where(l => l.id == demandId).ToList())
                Find.LetterStack.RemoveLetter(l);
            if (was == CouncilEvent.Census)
            {
                if (!pay || mages == null) return;
                registered.AddRange(mages.Where(m => m != null && !registered.Contains(m)));
                Note("MO_Stars_Why_Registered".Translate(mages.Select(m => m.LabelShortCap).ToCommaList(true).Named("PAWNS"), fee.Named("FEE")), 0f);
                Changed(null);
            }
            else if (pay) Lower(1f, "MO_Stars_Why_Paid".Translate(fee.Named("FEE")));
            else
            {
                Pawn by = Wanted().Select(kv => kv.Key).FirstOrDefault() ?? PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists.FirstOrDefault();
                Raise(by, 1f, "MO_Stars_Why_Refused".Translate());
                CouncilEvents.Assault(lord);
            }
        }

        /// <summary>The Council is no more: every star, demand, warrant and the next event go with it.</summary>
        public void Disband()
        {
            shares.Clear();
            registered.Clear();
            demand = CouncilEvent.None;
            demandLord = null;
            demandMages = null;
            nextEvent = -1;
            bounty = 0;
            Note("MO_Stars_Why_Disbanded".Translate(), 0f);
            Changed(null);
        }

        // ---------------------------------------------------------------------------------------------------------
        // A BRIBE AT ANY RANK (the user, 2026-11-24, of my options; the numbers are mine): one star off for silver, the
        // fine's 2% of the colony's wealth (400 at least) times the stars it stands at, once in five days. Never under what
        // a war with the Empire or an unregistered strong mage keeps the colony at.

        public static float BribeDays => ManaOdysseySettings.Current.bribeDays;
        private int lastBribe = -999999;

        public static Map BribeMap => Find.CurrentMap != null && Find.CurrentMap.IsPlayerHome ? Find.CurrentMap : Find.AnyPlayerHomeMap;

        public int BribeFee()
        {
            float wealth = BribeMap?.wealthWatcher.WealthTotal ?? 0f;
            return Mathf.RoundToInt(Mathf.Max(400f, wealth * 0.02f) * Mathf.Max(1, Stars) * ManaOdysseySettings.Current.councilFees / 50f) * 50;
        }

        /// <summary>Why the Council cannot be paid now, or null.</summary>
        public string CannotBribe()
        {
            int s = Stars;
            if (s <= 0 || GameComponent_MagicCouncil.Disbanded) return "MO_Bribe_Nothing".Translate();
            if (WarFloorHolds && s <= WarFloor) return "MO_Bribe_AtWar".Translate(WarFloor.Named("N"));
            float floor = StrongMages().Count > 0 ? 1f : 0f;
            if (Heat <= floor + 1e-4f) return "MO_Bribe_Floor".Translate();
            float wait = BribeDays - (Find.TickManager.TicksGame - lastBribe) / (float)GenDate.TicksPerDay;
            if (wait > 0f) return "MO_Bribe_Wait".Translate(wait.ToString("0.#").Named("DAYS"));
            int fee = BribeFee();
            if (!CouncilEvents.HasSilver(BribeMap, fee)) return "MO_Council_NeedSilver".Translate(fee.Named("FEE"));
            return null;
        }

        public bool Bribe()
        {
            if (CannotBribe() != null) return false;
            int fee = BribeFee();
            if (!CouncilEvents.TakeSilver(BribeMap, fee)) return false;
            lastBribe = Find.TickManager.TicksGame;
            Lower(1f, "MO_Stars_Why_Bribed".Translate(fee.Named("FEE")));
            return true;
        }

        /// <summary>A warrant posted again: the bounty starts at 1,000 silver and grows 500 each time.</summary>
        public int RaiseBounty() => bounty = bounty <= 0 ? 1000 : bounty + 500;

        /// <summary>
        /// Once a day: a strong mage creeps the colony up to one star and keeps it there (the Council's census will be how to
        /// register them); above that, fifteen days with nothing new take a star off.
        /// </summary>
        public void Daily(int now)
        {
            if (Asleep) return;
            List<Pawn> strong = StrongMages();
            float floor = strong.Count > 0 ? 1f : 0f, heat = Heat;
            if (heat < floor - 1e-4f)
            {
                float each = Mathf.Min(CreepPerDay, floor - heat) / strong.Count;
                foreach (Pawn p in strong) Add(p, each);
                if (Heat >= floor - 1e-4f)
                    Note("MO_Stars_Why_Strong".Translate(strong.Select(p => p.LabelShortCap).ToCommaList(true).Named("PAWNS")), 0f);   // crept up over days: no one number
            }
            else if (heat > floor + 1e-4f && now - lastRaised >= QuietDays * GenDate.TicksPerDay)
            {
                lastRaised = now;   // the next star fades fifteen days on
                Lower(Mathf.Min(1f, heat - floor), "MO_Stars_Why_Quiet".Translate());
            }
        }

        /// <summary>For other mods (a bridge): a colonist they count as registered with the Council already (the Guild's members).</summary>
        public static System.Func<Pawn, bool> RegisteredElsewhere;

        // A mage registered at a census is off the Council's books: their strength alone no longer draws its notice.
        public static List<Pawn> StrongMages() => PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists
            .Where(p => p.TryGetComp<CompManaCore>() is CompManaCore c && c.IsMage && c.Stage >= CreepStage && !(Self?.registered.Contains(p) ?? false)
                && RegisteredElsewhere?.Invoke(p) != true).ToList();

        // A mage who is dead, taken (kidnapped: by the Council, the warrant is served) or no longer the colony's takes
        // their share with them (the warrant closes with them).
        private void Prune()
        {
            foreach (Pawn p in shares.Keys.ToList())
            {
                if (p != null && !p.Dead && !p.Destroyed && p.Faction == Faction.OfPlayer && !PawnUtility.IsKidnappedPawn(p)) continue;
                if (p != null && shares[p] >= 0.5f) Note("MO_Stars_Why_Gone".Translate(p.LabelShortCap.Named("PAWN")), -shares[p]);
                shares.Remove(p);
            }
        }

        private void Changed(string why)
        {
            int s = Stars;
            if (s != shown)
            {
                string text = s == 0 ? "MO_Stars_None".Translate().Resolve()
                    : (s > shown ? "MO_Stars_Up" : "MO_Stars_Down").Translate(s.Named("N"), RankName(s).Named("RANK")).Resolve();
                Messages.Message(why.NullOrEmpty() ? text : text + " " + why, s > shown ? MessageTypeDefOf.ThreatSmall : MessageTypeDefOf.PositiveEvent, historical: true);
                shown = s;
            }
            GameComponent_MagicCouncil.FollowEmpire();
            SyncLetter(s);
        }

        // ---------------------------------------------------------------------------------------------------------
        // The row in the letter column

        private void SyncLetter(int s)
        {
            LetterStack stack = Find.LetterStack;
            if (stack == null) return;
            letter = letter ?? stack.LettersListForReading.OfType<Letter_Notoriety>().FirstOrDefault();
            bool listed = letter != null && stack.LettersListForReading.Contains(letter);
            if (s == 0)
            {
                if (listed) stack.RemoveLetter(letter);
                return;
            }
            if (!listed)
            {
                letter = (Letter_Notoriety)LetterMaker.MakeLetter(NotorietyDefOf.MO_CouncilStars);
                letter.Label = "MO_Stars_Label".Translate();
                stack.ReceiveLetter(letter);
            }
            KeepLast();
        }

        // Always the bottom slot, just above the date: every letter that comes is put above it.
        private void KeepLast()
        {
            List<Letter> l = Find.LetterStack?.LettersListForReading;
            if (letter == null || l == null || l.Count < 2 || l[l.Count - 1] == letter || !l.Remove(letter)) return;
            l.Add(letter);
        }

        public override void GameComponentUpdate() => KeepLast();

        public static string RankName(int s) => ("MO_Stars_Rank" + Mathf.Clamp(s, 1, MaxStars)).Translate();

        /// <summary>The row's tip (and, whole, its window): where the colony stands, why, and what comes next.</summary>
        public string Explain(bool whole)
        {
            int s = Stars;
            var b = new StringBuilder();
            b.AppendLine("MO_Stars_Title".Translate(s.Named("N"), RankName(s).Named("RANK")));
            b.AppendLine(CouncilEvents.Does(Mathf.Max(s, 1)));
            if (WarFloorHolds) b.AppendLine().AppendLine("MO_Stars_AtWar".Translate(WarFloor.Named("N")));
            List<KeyValuePair<Pawn, float>> wanted = Wanted();
            if (wanted.Count > 0)
            {
                b.AppendLine().AppendLine("MO_Stars_Wanted".Translate());
                foreach (var kv in whole ? wanted : wanted.Take(3)) b.AppendLine("  " + kv.Key.LabelShortCap + ": " + kv.Value.ToString("0.0#"));
            }
            if (notes.Count > 0)
            {
                b.AppendLine().AppendLine("MO_Stars_Lately".Translate());
                foreach (StarNote l in whole ? notes : notes.Take(3)) b.AppendLine("  " + l);
            }
            if (s < MaxStars) b.AppendLine().AppendLine("MO_Stars_Next".Translate(RankName(s + 1).Named("RANK"), CouncilEvents.Does(s + 1).Named("DOES")));
            float days = FadesInDays();
            if (days >= 0f) b.AppendLine().AppendLine("MO_Stars_Fades".Translate(days.ToString("0.#").Named("DAYS")));
            return b.ToString().TrimEnd();
        }

        /// <summary>The colony's mages by their share of the stars, most wanted first.</summary>
        public List<KeyValuePair<Pawn, float>> Wanted() =>
            shares.Where(kv => kv.Key != null && kv.Value >= 0.01f).OrderByDescending(kv => kv.Value).ToList();

        /// <summary>Days until a quiet spell takes a star off, or -1 when none would (at the floor a strong mage keeps).</summary>
        public float FadesInDays()
        {
            float floor = StrongMages().Count > 0 ? 1f : 0f;
            if (Heat <= floor + 1e-4f) return -1f;
            return Mathf.Max(0f, QuietDays - (Find.TickManager.TicksGame - lastRaised) / (float)GenDate.TicksPerDay);
        }

        // ---------------------------------------------------------------------------------------------------------

        public override void ExposeData()
        {
            base.ExposeData();
            // Two lists rather than a dictionary: a pawn that cannot be found on load comes back null, and a null key breaks one.
            // Fields, not locals: the references are filled in on a later pass than the one that reads them.
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                who = shares.Keys.ToList();
                how = who.Select(p => shares[p]).ToList();
            }
            Scribe_Collections.Look(ref who, "moStarMages", LookMode.Reference);
            Scribe_Collections.Look(ref how, "moStarShares", LookMode.Value);
            Scribe_Collections.Look(ref notes, "moStarNotes", LookMode.Deep);
            Scribe_Values.Look(ref lastRaised, "moStarRaised");
            Scribe_Values.Look(ref shown, "moStarShown");
            Scribe_Values.Look(ref nextEvent, "moCouncilNext", -1);
            Scribe_Values.Look(ref bounty, "moCouncilBounty");
            Scribe_Values.Look(ref lastBribe, "moStarBribed", -999999);
            Scribe_Collections.Look(ref registered, "moCouncilRegistered", LookMode.Reference);
            Scribe_Values.Look(ref demand, "moDemand");
            Scribe_Values.Look(ref demandFee, "moDemandFee");
            Scribe_Values.Look(ref demandUntil, "moDemandUntil");
            Scribe_Values.Look(ref demandId, "moDemandId");
            Scribe_References.Look(ref demandLord, "moDemandLord");
            Scribe_Collections.Look(ref demandMages, "moDemandMages", LookMode.Reference);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                registered = registered?.Where(p => p != null).ToList() ?? new List<Pawn>();
                shares = new Dictionary<Pawn, float>();
                for (int i = 0; who != null && how != null && i < who.Count && i < how.Count; i++)
                    if (who[i] != null) shares[who[i]] = how[i];
                notes = notes ?? new List<StarNote>();
            }
            if (Scribe.mode == LoadSaveMode.Saving || Scribe.mode == LoadSaveMode.PostLoadInit) { who = null; how = null; }
        }

        // ---------------------------------------------------------------------------------------------------------
        // Dev buttons (Debug actions > Magic Council)

        private const string Dev = "Magic Council";

        private static Pawn DevPawn() => Find.Selector.SingleSelectedThing is Pawn p && p.Faction == Faction.OfPlayer ? p
            : PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists.FirstOrDefault();

        [DebugAction(Dev, "Kill the three elders (the Council disbands)", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void DevKillElders()
        {
            foreach (Pawn p in GameComponent_MagicCouncil.Elders) if (!p.Dead) p.Kill(null);
            GameComponent_MagicCouncil.CheckElders();
        }

        [DebugAction(Dev, "Stars +1 (selected colonist)", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void DevRaise() => Raise(DevPawn(), 1f, "MO_Stars_Why_Dev".Translate());

        [DebugAction(Dev, "Stars -1", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void DevLower() => Self?.Lower(1f, "MO_Stars_Why_Dev".Translate());

        [DebugAction(Dev, "Set stars...", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void DevSet()
        {
            var options = new List<DebugMenuOption>();
            for (int i = 0; i <= MaxStars; i++)
            {
                int n = i;
                options.Add(new DebugMenuOption(n + " stars", DebugMenuOptionMode.Action, () =>
                {
                    GameComponent_Notoriety c = Self;
                    if (c == null) return;
                    c.shares.Clear();
                    if (n > 0) Raise(DevPawn(), n, "MO_Stars_Why_Dev".Translate());
                    else c.Changed("MO_Stars_Why_Dev".Translate());
                }));
            }
            Find.WindowStack.Add(new Dialog_DebugOptionListLister(options));
        }

        [DebugAction(Dev, "Pass 15 quiet days", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void DevQuiet()
        {
            GameComponent_Notoriety c = Self;
            if (c == null) return;
            c.lastRaised = Find.TickManager.TicksGame - (int)(QuietDays * GenDate.TicksPerDay);
            c.Daily(Find.TickManager.TicksGame);
            c.Changed(null);
        }

        [DebugAction(Dev, "Pass a day (a strong mage's creep)", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void DevDay()
        {
            GameComponent_Notoriety c = Self;
            if (c == null) return;
            c.Daily(Find.TickManager.TicksGame);
            c.Changed(null);
        }

        [DebugAction(Dev, "War / peace with the Empire", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void DevWar()
        {
            Faction e = Faction.OfEmpire, player = Faction.OfPlayer;
            if (e == null) return;
            int to = e.HostileTo(player) ? 0 : -100;
            e.TryAffectGoodwillWith(player, to - e.GoodwillWith(player), false, false);
            Self?.Changed(null);
        }

        // Each event on demand. A hostile one at a colony the Council is not hostile to first sets the stars to its rank;
        // a peaceful one is refused once the Council is hostile (it would walk in to a fight).
        [DebugAction(Dev, "Send: census (1)", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void DevCensus() => DevSend(CouncilEvent.Census);

        [DebugAction(Dev, "Send: fine (2)", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void DevFine() => DevSend(CouncilEvent.Fine);

        [DebugAction(Dev, "Send: warrant, bounty hunters (3)", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void DevWarrant() => DevSend(CouncilEvent.Warrant);

        [DebugAction(Dev, "Send: kidnap squad (4)", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void DevKidnap() => DevSend(CouncilEvent.Kidnap);

        [DebugAction(Dev, "Send: task force (5)", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void DevTaskForce() => DevSend(CouncilEvent.TaskForce);

        [DebugAction(Dev, "Send: Edict of Erasure (6)", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void DevEdict() => DevSend(CouncilEvent.Edict);

        [DebugAction(Dev, "Send: what the stars draw now", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void DevDraw()
        {
            int s = Self?.Stars ?? 0;
            if (s == 0) Messages.Message("MO_Council_NoStars".Translate(), MessageTypeDefOf.RejectInput, false);
            else DevSend(CouncilEvents.Pick(s));
        }

        [DebugAction(Dev, "Next event within the hour", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void DevSoon()
        {
            if (Self != null) Self.nextEvent = Find.TickManager.TicksGame;
        }

        private static void DevSend(CouncilEvent e)
        {
            GameComponent_Notoriety n = Self;
            Faction council = GameComponent_MagicCouncil.Council;
            if (n == null || council == null) return;
            bool hostile = council.HostileTo(Faction.OfPlayer);
            if (!CouncilEvents.Hostile(e) && hostile)
            {
                Messages.Message("MO_Council_Hostile".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }
            if (CouncilEvents.Hostile(e) && n.Heat < (int)e) Raise(DevPawn(), (int)e - n.Heat, "MO_Stars_Why_Dev".Translate());
            if (!CouncilEvents.Send(e, Find.CurrentMap)) Messages.Message("MO_Council_NotSent".Translate(), MessageTypeDefOf.RejectInput, false);
        }

        [DebugAction(Dev, "Log the stars", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void DevLog() => Log.Message("[ManaOdyssey] " + (Self?.Explain(true) ?? "no notoriety"));
    }

    /// <summary>One line of what moved the stars: what happened, by how many stars (0: no one number), and when.</summary>
    public class StarNote : IExposable
    {
        public string text;
        public float delta;
        public int tick;

        public void ExposeData()
        {
            Scribe_Values.Look(ref text, "text");
            Scribe_Values.Look(ref delta, "delta");
            Scribe_Values.Look(ref tick, "tick");
        }

        public override string ToString() => delta == 0f ? text : text + (delta > 0f ? " (+" : " (-") + Mathf.Abs(delta).ToString("0.##") + ")";
    }

    [DefOf]
    public static class NotorietyDefOf
    {
        public static LetterDef MO_CouncilStars;
        public static LetterDef MO_CouncilDemand;
        public static HediffDef MO_CouncilSpared;

        static NotorietyDefOf() => DefOfHelper.EnsureInitializedInCtor(typeof(NotorietyDefOf));
    }

    [StaticConstructorOnStartup]
    public static class NotorietyTex
    {
        public static readonly Texture2D Lit = ContentFinder<Texture2D>.Get("UI/Council/Star");
        public static readonly Texture2D Dim = ContentFinder<Texture2D>.Get("UI/Council/StarDim");
    }

    /// <summary>
    /// The stars' row: a letter that is never dismissed and always kept in the bottom slot of the letter column, drawn as six
    /// stars, lit up to the colony's count. Hovering says why and what comes next; a click opens the whole of it.
    /// </summary>
    public class Letter_Notoriety : Letter
    {
        private const float Star = 22f, Gap = 1f, Pad = 4f;

        public override bool CanDismissWithRightClick => false;

        private static Rect RectAt(float topY)
        {
            float w = GameComponent_Notoriety.MaxStars * (Star + Gap) - Gap + 2f * Pad;
            return new Rect(UI.screenWidth - 12f - w, topY, w, 30f);
        }

        public override void DrawButtonAt(float topY)
        {
            Rect r = RectAt(topY);
            if (Event.current.type == EventType.Repaint)
            {
                int stars = GameComponent_Notoriety.Self?.Stars ?? 0;
                GUI.DrawTexture(r, TexUI.GrayTextBG);
                for (int i = 0; i < GameComponent_Notoriety.MaxStars; i++)
                    GUI.DrawTexture(new Rect(r.x + Pad + i * (Star + Gap), r.y + (r.height - Star) / 2f, Star, Star), i < stars ? NotorietyTex.Lit : NotorietyTex.Dim);
                if (Mouse.IsOver(r)) Widgets.DrawHighlight(r);
            }
            if (Widgets.ButtonInvisible(r))
            {
                OpenLetter();
                Event.current.Use();
            }
        }

        public override void CheckForMouseOverTextAt(float topY)
        {
            Rect r = RectAt(topY);
            if (!Mouse.IsOver(r)) return;
            Find.LetterStack.Notify_LetterMouseover(this);
            string text = GetMouseoverText();
            if (text.NullOrEmpty()) return;
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.UpperLeft;
            float h = Text.CalcHeight(text, 310f) + 20f;
            Rect info = new Rect(r.x - 330f - 10f, Mathf.Max(topY - h / 2f, 0f), 330f, h);
            Find.WindowStack.ImmediateWindow(48122731, info, WindowLayer.Super, delegate
            {
                Text.Font = GameFont.Small;
                Rect inner = info.AtZero().ContractedBy(10f);
                Widgets.Label(inner, text);
            });
        }

        protected override string GetMouseoverText() => GameComponent_Notoriety.Self?.Explain(false) ?? "";

        public override void OpenLetter() => Hud.Window_CouncilLetter.Open();
    }
}
