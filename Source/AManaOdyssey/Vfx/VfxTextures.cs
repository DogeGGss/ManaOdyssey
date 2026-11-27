using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace ManaOdyssey.Vfx
{
    /// <summary>
    /// Decides which effect atlases are in video memory.
    ///
    /// The whole kit is hundreds of megabytes uncompressed, and a colony only
    /// ever uses a corner of it at a time. So an atlas is decoded when it is
    /// needed and dropped again once nothing has drawn it for
    /// <see cref="IdleSeconds"/>: what is held is what was cast lately, however
    /// many affinities the mod grows to.
    ///
    /// Decoding costs a few milliseconds to a few tens per atlas, which is a
    /// visible hitch on the main thread. The warm-up is what prevents that:
    /// whoever knows a spell is coming (<see cref="SpellCaster"/>, when the
    /// player starts aiming and again when the cast begins; an effect, the
    /// moment it starts playing) hands its effects to <see cref="Warm"/>, and
    /// their atlases are read by workers off the main thread
    /// (<see cref="VfxDecoder"/>, since 2026-11-24), which then only gives the
    /// texels to a texture, a little per frame. An atlas nobody warmed, or one
    /// drawn before its worker is done, is still decoded on the main thread the
    /// moment it is drawn, exactly as before; so is everything when the
    /// player turns background loading off.
    ///
    /// Nothing here is saved, and nothing here changes what is drawn.
    /// </summary>
    public static class VfxTextures
    {
        /// <summary>
        /// Real seconds an atlas may go undrawn before it is dropped. Long
        /// enough that a spell on a mage's usual rotation never reloads;
        /// short enough that one cast an hour ago holds nothing.
        /// </summary>
        public const float IdleSeconds = 180f;

        private const float SweepSeconds = 15f;
        /// <summary>
        /// What the atlases in memory may weigh before the ones left idle are dropped early, the longest idle first (never
        /// one drawn or asked for in the last <see cref="CapIdleSeconds"/>): a long fight between many mages held well
        /// over half a gigabyte of them for three minutes after its last spell. What is dropped is read again in the
        /// background the next time its spell is cast.
        /// </summary>
        private const long SoftCapBytes = 384L * 1024 * 1024;
        private const float CapIdleSeconds = 20f;
        private static readonly List<VfxElementDef> idle = new List<VfxElementDef>();
        private static readonly System.Comparison<VfxElementDef> LongestIdleFirst = (a, c) => a.lastUsed.CompareTo(c.lastUsed);
        // Once the warm-up has decoded one atlas this frame, it only takes another while under this.
        private const double WarmBudgetMs = 4.0;

        /// <summary>Real time, read once a frame. Elements stamp themselves with it when drawn.</summary>
        internal static float Now;

        private static int frame = -1;
        private static float nextSweep;
        private static readonly List<VfxElementDef> loaded = new List<VfxElementDef>();
        private static readonly Queue<VfxElementDef> warm = new Queue<VfxElementDef>();
        // Effects whose layers a worker is reading, to be warmed once they are.
        private static readonly List<VfxDef> unread = new List<VfxDef>();
        // Elements with an atlas at the workers, and what the workers have handed back and waits for its texture.
        private static readonly List<VfxElementDef> inFlight = new List<VfxElementDef>();
        private static readonly List<VfxDecoder.Job> ready = new List<VfxDecoder.Job>();

        // Since the game started, for the dev report.
        private static int decodes, lateDecodes, drops, background;
        private static double decodeMs, worstMs, workerMs;
        private static string worstName;

        // HOW THIS GAME'S LOADER READS AN ATLAS, learnt from the first ones it reads (VfxElementDef.LoadTexture): whether
        // the texture keeps a mip chain (Unity's does, RimWorld 1.7's does not) and what becomes of the colour under
        // fully transparent texels (Unity leaves the file's, 1.7 spreads the neighbours' into them). The workers' atlases
        // are made the same way. Until an atlas has shown, texel for texel, that the workers' answer IS the loader's,
        // nothing is read in the background; a loader that does something else again keeps it off for good.
        private enum Loader { Unknown, Plain, Bleeds, Other }
        private static Loader loader;
        private static bool mipChain;
        private static int probes;
        private static float lastDecode;
        private const int ProbeTexels = 512 * 512, ProbeTries = 400;

        internal static bool MipChain => mipChain;
        internal static bool Bleeds => loader == Loader.Bleeds;

        /// <summary>An atlas the game's loader has just read, with the file it read it from (main thread, still readable).</summary>
        internal static void Probe(byte[] file, Texture2D read)
        {
            mipChain = read.mipmapCount > 1;
            if (loader != Loader.Unknown) return;
            int w = read.width, h = read.height;
            if (w * h > ProbeTexels) return;        // a small one will come: this costs a second decode
            if (++probes > ProbeTries) { Decide(Loader.Other, "no atlas told how it reads them"); return; }
            try
            {
                byte[] raw = new byte[0];
                VfxPng.Decode(file, file.Length, ref raw, out int dw, out int dh);
                if (dw != w || dh != h) { Decide(Loader.Other, "another size"); return; }
                Color32[] theirs = read.GetPixels32();
                var bled = new byte[w * h * 4];
                System.Buffer.BlockCopy(raw, 0, bled, 0, bled.Length);
                int[] queue = new int[0];
                bool[] seen = new bool[0];
                VfxPng.Bleed(bled, w, h, ref queue, ref seen);
                bool plain = Same(theirs, raw, w, h), spread = Same(theirs, bled, w, h);
                if (plain && spread) return;        // this atlas reads the same both ways: the next one
                if (plain) Decide(Loader.Plain, null);
                else if (spread) Decide(Loader.Bleeds, null);
                else Decide(Loader.Other, "its texels are not the file's");
            }
            catch (System.Exception e)
            {
                Decide(Loader.Other, e.GetType().Name + ": " + e.Message);
            }
        }

        // The loader's texels (rows from the bottom) against decoded bytes (rows from the top).
        private static bool Same(Color32[] theirs, byte[] raw, int w, int h)
        {
            if (theirs == null || theirs.Length != w * h) return false;
            for (int y = 0; y < h; y++)
            {
                int from = y * w * 4, to = (h - 1 - y) * w;
                for (int x = 0; x < w; x++, from += 4)
                {
                    Color32 c = theirs[to + x];
                    if (c.r != raw[from] || c.g != raw[from + 1] || c.b != raw[from + 2] || c.a != raw[from + 3]) return false;
                }
            }
            return true;
        }

        private static void Decide(Loader what, string why)
        {
            loader = what;
            if (what == Loader.Other)
                Verse.Log.Message($"{ManaOdysseyMod.LogPrefix} effect textures are read on the main thread: this game's loader does not read them as the mod's own does ({why}).");
            else if (Verse.Prefs.DevMode)
                Verse.Log.Message($"{ManaOdysseyMod.LogPrefix} effect textures are read in the background (this game's loader: {(mipChain ? "mip chain" : "no mip chain")}, {(what == Loader.Bleeds ? "spreads colour under transparent texels" : "keeps the file's texels")}).");
        }

        // Atlases go to the workers once it is known that theirs are the loader's own, unless the player said no.
        private static bool Background => (loader == Loader.Plain || loader == Loader.Bleeds) && VfxDecoder.Available && (ManaOdysseyMod.Settings?.backgroundTextures ?? true);

        /// <summary>For the dev report and the bench: Unknown, Plain, Bleeds or Other.</summary>
        public static string LoaderKind => loader.ToString();

        /// <summary>
        /// Asks for an effect's atlases to be in memory soon. Returns at once;
        /// the decoding is spread over the next frames. Safe to call for an
        /// effect that is already loaded (it only marks it as wanted).
        /// </summary>
        public static void Warm(VfxDef def)
        {
            // An effect nobody has asked for yet: its layers are read by a worker first, its atlases asked for when
            // they are (Pump). Whoever needs it sooner reads it there and then.
            if (def != null && !def.Built && Background)
            {
                if (!unread.Contains(def))
                {
                    unread.Add(def);
                    VfxDecoder.Read(def);
                }
                return;
            }
            WarmOne(def?.ground?.el);
            WarmOne(def?.ground?.lightEl);
            VfxElementDef[] elements = def?.Elements;
            if (elements == null) return;
            for (int i = 0; i < elements.Length; i++)
            {
                VfxElementDef el = elements[i];
                if (el == null) continue;
                el.lastUsed = Now;
                if (el.warming || el.FullyDecoded) continue;
                el.warming = true;
                warm.Enqueue(el);
            }
        }

        // A ground's tiles are no layer's: warmed by name.
        private static void WarmOne(VfxElementDef el)
        {
            if (el == null) return;
            el.lastUsed = Now;
            if (el.warming || el.FullyDecoded) return;
            el.warming = true;
            warm.Enqueue(el);
        }

        /// <summary>Whether every atlas of an effect is in memory, so that drawing it decodes nothing.</summary>
        public static bool IsWarm(VfxDef def)
        {
            VfxElementDef[] elements = def?.Elements;
            if (elements == null) return true;
            for (int i = 0; i < elements.Length; i++)
                if (elements[i] != null && !elements[i].FullyDecoded) return false;
            return true;
        }

        /// <summary>Marks an effect's atlases as in use without drawing them (an effect playing off screen).</summary>
        internal static void Keep(VfxDef def)
        {
            if (def.ground?.el != null) def.ground.el.lastUsed = Now;
            if (def.ground?.lightEl != null) def.ground.lightEl.lastUsed = Now;
            VfxElementDef[] elements = def.Elements;
            if (elements == null) return;
            for (int i = 0; i < elements.Length; i++)
                if (elements[i] != null) elements[i].lastUsed = Now;
        }

        /// <summary>Once a frame, from whichever map updates first.</summary>
        internal static void Update()
        {
            int f = Time.frameCount;
            if (f == frame) return;
            frame = f;
            Now = Time.realtimeSinceStartup;

            if (warm.Count > 0 || inFlight.Count > 0 || ready.Count > 0 || unread.Count > 0) Pump();

            if (Now < nextSweep) return;
            nextSweep = Now + SweepSeconds;
            // nothing read for half a minute: what the decoder kept to read the next atlas into is let go
            if (lastDecode > 0f && Now - lastDecode > 30f && inFlight.Count == 0 && ready.Count == 0)
            {
                lastDecode = 0f;
                VfxDecoder.Idle();
            }
            long bytes = 0;
            for (int i = loaded.Count - 1; i >= 0; i--)
            {
                VfxElementDef el = loaded[i];
                if (el.InMemory && (el.warming || Now - el.lastUsed < IdleSeconds))
                {
                    bytes += el.BytesInMemory(out _);
                    continue;
                }
                if (el.InMemory)
                {
                    el.ReleaseTextures();
                    drops++;
                }
                el.listed = false;
                loaded.RemoveAt(i);
            }
            if (bytes <= SoftCapBytes) return;

            // Over the cap: what has not been drawn or asked for lately goes, the longest idle first.
            idle.Clear();
            for (int i = 0; i < loaded.Count; i++)
                if (!loaded[i].warming && Now - loaded[i].lastUsed >= CapIdleSeconds) idle.Add(loaded[i]);
            idle.Sort(LongestIdleFirst);
            for (int i = 0; i < idle.Count && bytes > SoftCapBytes; i++)
            {
                VfxElementDef el = idle[i];
                bytes -= el.BytesInMemory(out _);
                el.ReleaseTextures();
                el.listed = false;
                loaded.Remove(el);
                drops++;
            }
            idle.Clear();
        }

        // What was asked for goes to the workers; what they have read is given its textures, a little per frame.
        private static void Pump()
        {
            long start = Stopwatch.GetTimestamp();
            for (int i = unread.Count - 1; i >= 0; i--)
            {
                if (!unread[i].Built) continue;
                VfxDef read = unread[i];
                unread.RemoveAt(i);
                Warm(read);
            }
            while (warm.Count > 0)
            {
                VfxElementDef el = warm.Peek();
                if (Background)
                {
                    warm.Dequeue();
                    el.Request();
                    if (el.Pending) inFlight.Add(el);
                    else el.warming = false;        // nothing to read: it is in, or its file is missing (the draw says so)
                    continue;
                }
                // On this thread, a little per frame: the first atlas of all (it tells how textures are made here), and
                // every one when there are no workers.
                if (!el.DecodeNext(warming: true))
                {
                    el.warming = false;
                    warm.Dequeue();
                    continue;       // nothing was decoded: costs nothing, look at the next
                }
                if ((Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency >= WarmBudgetMs) break;
            }

            VfxDecoder.TakeDone(ready);
            int taken = 0;
            while (taken < ready.Count)
            {
                VfxDecoder.Job job = ready[taken++];
                bool cost;
                try { cost = job.el.Finish(job); }
                catch (System.Exception e)
                {
                    Verse.Log.ErrorOnce($"{ManaOdysseyMod.LogPrefix} an atlas read in the background could not be made a texture: {e}", 77120651);
                    VfxDecoder.Release(job);
                    cost = false;
                }
                if (cost && (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency >= WarmBudgetMs) break;
            }
            if (taken > 0) ready.RemoveRange(0, taken);

            for (int i = inFlight.Count - 1; i >= 0; i--)
            {
                if (inFlight[i].Pending) continue;
                inFlight[i].warming = false;
                inFlight.RemoveAt(i);
            }
        }

        /// <summary>An element reports that it has just made a texture of an atlas: read here (<paramref name="worker"/> 0) or by a worker.</summary>
        internal static void Decoded(VfxElementDef el, string name, double ms, bool warming, double worker = 0)
        {
            if (!el.listed)
            {
                el.listed = true;
                loaded.Add(el);
            }
            decodes++;
            lastDecode = Now;
            if (!warming) lateDecodes++;
            if (worker > 0) { background++; workerMs += worker; }
            decodeMs += ms;
            if (ms > worstMs) { worstMs = ms; worstName = name; }
        }

        /// <summary>What is in memory right now and what decoding has cost so far. Dev only.</summary>
        public static string Report()
        {
            long bytes = 0;
            int atlases = 0;
            foreach (VfxElementDef el in loaded)
            {
                bytes += el.BytesInMemory(out int n);
                atlases += n;
            }
            return $"{atlases} atlases of {loaded.Count} elements in memory, {bytes / 1048576.0:0.0} MB. "
                + $"Since launch: {decodes} atlases made textures in {decodeMs:0} ms of the main thread ({(decodes > 0 ? decodeMs / decodes : 0):0.0} ms each, "
                + $"worst {worstMs:0.0} ms: {worstName ?? "none"}), {background} of them read by the workers ({workerMs:0} ms of theirs), "
                + $"{lateDecodes} at draw time and not by the warm-up, "
                + $"{drops} elements dropped (idle {IdleSeconds:0} s, or {CapIdleSeconds:0} s when over {SoftCapBytes / 1048576} MB). {warm.Count} waiting to warm, {inFlight.Count} at the workers. Loader: {loader}, {(mipChain ? "mip chain" : "no mip chain")}; inflater: {VfxPng.InflaterName}; {VfxDecoder.Stats}.";
        }
    }
}
