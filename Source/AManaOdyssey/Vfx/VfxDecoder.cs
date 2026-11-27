using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;
using UnityEngine;

namespace ManaOdyssey.Vfx
{
    /// <summary>
    /// Reads effect atlases OFF the main thread (2026-11-24, the optimisation pass: decoding them on it was most of what a
    /// fight cost, 13 ms a megapixel on a fast machine, a hitch a spell on a slow one).
    ///
    /// A worker reads the file, decodes the PNG itself (<see cref="VfxPng"/>), recolours it if it is a divergent's
    /// (<see cref="Variants.VariantLook.Recolour"/>, plain arithmetic on bytes) and hands back the texels in Unity's own
    /// order. The main thread is left with the one thing only it may do: giving them to a texture
    /// (<see cref="VfxElementDef.Finish"/>). The texels are the file's own, to the bit: the picture is the one
    /// Texture2D.LoadImage gives, which is still what an atlas nobody warmed is read with at the moment it is drawn.
    ///
    /// Nothing here touches Unity: no Texture, no Time, no Log. A job that fails says why and its atlas is read the old
    /// way, on the main thread.
    /// </summary>
    internal static class VfxDecoder
    {
        internal sealed class Job
        {
            /// <summary>Not an atlas: an effect whose layers are to be read (VfxDef.EnsureBuilt). Nothing comes back.</summary>
            public VfxDef read;
            public VfxElementDef el;
            public bool glow;
            public string path;
            // a divergent's element: what its texels go through (read on the main thread, used here)
            public Variants.VariantLook look;
            public Dictionary<string, Variants.VariantLook.Pixels> tiles;
            public int cols, rows;
            public string role, source;
            /// <summary>This game's loader spreads colour into transparent texels (RimWorld 1.7's does): so does the worker.</summary>
            public bool bleed;
            /// <summary>Set by the main thread when it read the atlas itself meanwhile: the worker skips it.</summary>
            public volatile bool cancelled;
            /// <summary>Set by the worker once the answer below is whole and counted: only then may the main thread take it.</summary>
            public volatile bool ready;
            /// <summary>The worker that has begun reading it (null: still in the queue).</summary>
            public volatile Thread worker;
            // the answer
            public Color32[] pixels;
            public int w, h;
            public string error;
            public double ms;
        }

        // Texels decoded and not yet given to a texture: past this the workers wait (a volley of great atlases would
        // otherwise sit in memory all at once).
        private const long HeldCap = 12L * 1024 * 1024;

        private static readonly Queue<Job> queue = new Queue<Job>();
        private static readonly List<Job> done = new List<Job>();
        private static long held;                       // guarded by `done`
        private static Thread[] workers;
        private static bool failed;

        /// <summary>False once a worker could not be started: everything is then read on the main thread, as before.</summary>
        public static bool Available => !failed;

        /// <summary>An effect that is about to be wanted: a worker reads its layers. The caller watches VfxDef.Built.</summary>
        public static void Read(VfxDef def)
        {
            if (workers == null && !Start()) return;        // then whoever asks for it reads it
            lock (queue)
            {
                queue.Enqueue(new Job { read = def });
                Monitor.Pulse(queue);
            }
        }

        public static void Submit(Job job)
        {
            if (workers == null && !Start()) { job.error = "no worker"; job.ready = true; lock (done) done.Add(job); return; }
            lock (queue)
            {
                queue.Enqueue(job);
                Monitor.Pulse(queue);
            }
        }

        private static bool Start()
        {
            if (failed) return false;
            try
            {
                // one worker, two on a machine with cores to spare: the game's own threads come first
                int n = Environment.ProcessorCount >= 6 ? 2 : 1;
                var made = new Thread[n];
                for (int i = 0; i < n; i++)
                {
                    made[i] = new Thread(Work) { IsBackground = true, Name = "Mana Odyssey atlas decoder " + i, Priority = System.Threading.ThreadPriority.BelowNormal };
                    made[i].Start();
                }
                workers = made;
                return true;
            }
            catch (Exception)
            {
                failed = true;
                return false;
            }
        }

        /// <summary>The jobs finished since the last call, in the order they finished (main thread).</summary>
        public static void TakeDone(List<Job> into)
        {
            lock (done)
            {
                if (done.Count == 0) return;
                into.AddRange(done);
                done.Clear();
            }
        }

        /// <summary>
        /// The main thread needs this atlas NOW (it is being drawn). A worker already at it is waited for: what is left of
        /// its reading is less than reading it again from the start. False when no worker has begun it, or the worker is
        /// gone, or two seconds have passed: the caller then reads it itself.
        /// </summary>
        public static bool WaitFor(Job job)
        {
            if (job.ready) return true;
            Thread w = job.worker;
            if (w == null) return false;
            long until = System.Diagnostics.Stopwatch.GetTimestamp() + 2 * System.Diagnostics.Stopwatch.Frequency;
            lock (done)
            {
                while (!job.ready)
                {
                    if (!w.IsAlive || System.Diagnostics.Stopwatch.GetTimestamp() > until) return false;
                    Monitor.Wait(done, 10);
                }
            }
            return true;
        }

        /// <summary>Nothing has been read for a while (VfxTextures' sweep): the texel arrays kept for reuse are let go.</summary>
        public static void Idle() => Pool.Clear();

        /// <summary>For the dev report.</summary>
        public static string Stats => Pool.Stats;

        /// <summary>The main thread has done with a job's texels: they go back to the pool and the workers may go on.</summary>
        public static void Release(Job job)
        {
            Color32[] px = job.pixels;
            if (px == null) return;
            job.pixels = null;
            Pool.Give(px);
            lock (done)
            {
                held -= px.Length * 4L;
                Monitor.PulseAll(done);
            }
        }

        // A worker's own buffers, kept from one atlas to the next.
        private sealed class Scratch
        {
            public byte[] file = new byte[0], raw = new byte[0];
            public int[] queue = new int[0];
            public bool[] seen = new bool[0];

            // a great atlas's buffers are not kept for the small ones that follow
            public void Trim()
            {
                if (raw.Length > 16 * 1024 * 1024) raw = new byte[0];
                if (file.Length > 4 * 1024 * 1024) file = new byte[0];
                if (queue.Length > 4 * 1024 * 1024) { queue = new int[0]; seen = new bool[0]; }
            }
        }

        private static void Work()
        {
            var s = new Scratch();
            while (true)
            {
                Job job;
                lock (queue)
                {
                    // half a minute with nothing to read: the buffers go (they are megabytes, and the next fight may be an hour away)
                    while (queue.Count == 0)
                        if (!Monitor.Wait(queue, 30000) && queue.Count == 0) s = new Scratch();
                    job = queue.Dequeue();
                }
                if (job.read != null)
                {
                    try { job.read.EnsureBuilt(); }
                    catch (Exception) { }       // it says so itself, and whoever asks for it finds it read
                    continue;
                }
                if (!job.cancelled)
                {
                    job.worker = Thread.CurrentThread;
                    long started = System.Diagnostics.Stopwatch.GetTimestamp();
                    try { Decode(job, s); }
                    catch (Exception e)
                    {
                        job.pixels = null;
                        job.error = e.GetType().Name + ": " + e.Message;
                    }
                    job.ms = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    s.Trim();
                }
                lock (done)
                {
                    done.Add(job);
                    if (job.pixels != null) held += job.pixels.Length * 4L;
                    job.ready = true;
                    Monitor.PulseAll(done);     // the main thread may be waiting for this very atlas (WaitFor)
                    // wait for the main thread to take what is ready (it wakes us), a quarter second at a time
                    while (held > HeldCap) Monitor.Wait(done, 250);
                }
            }
        }

        private static void Decode(Job job, Scratch s)
        {
            byte[] file = s.file;
            int length;
            using (var fs = new FileStream(job.path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, false))
            {
                long size = fs.Length;
                if (size > 256L * 1024 * 1024) throw new InvalidDataException("file too large");
                length = (int)size;
                if (file.Length < length) s.file = file = new byte[length];
                int got = 0;
                while (got < length)
                {
                    int n = fs.Read(file, got, length - got);
                    if (n <= 0) throw new EndOfStreamException("file ended early");
                    got += n;
                }
            }
            VfxPng.Decode(file, length, ref s.raw, out int w, out int h);
            byte[] raw = s.raw;
            if (job.cancelled) return;
            if (job.bleed) VfxPng.Bleed(raw, w, h, ref s.queue, ref s.seen);
            if (job.look != null) job.look.Recolour(raw, w, h, job.cols, job.rows, job.role ?? "body", job.glow, job.source, job.glow ? null : job.tiles);
            // rows from the top (the file's) to rows from the bottom (Unity's)
            Color32[] px = Pool.Take(w * h);
            for (int y = 0; y < h; y++)
            {
                int from = y * w * 4, to = (h - 1 - y) * w;
                for (int x = 0; x < w; x++, from += 4)
                    px[to + x] = new Color32(raw[from], raw[from + 1], raw[from + 2], raw[from + 3]);
            }
            job.w = w;
            job.h = h;
            job.pixels = px;
        }

        /// <summary>
        /// Texel arrays, kept by size to be used again: the same atlases are read again and again over a game (they are
        /// dropped after a few idle minutes), and an array of megabytes made anew each time is what makes the game's
        /// memory collector stop the world.
        /// </summary>
        private static class Pool
        {
            private const long Cap = 48L * 1024 * 1024;
            private static readonly Dictionary<int, Stack<Color32[]>> bySize = new Dictionary<int, Stack<Color32[]>>();
            private static readonly Queue<int> order = new Queue<int>();
            private static long kept;
            private static int reused, made;

            public static string Stats { get { lock (bySize) return $"texel arrays: {reused} reused, {made} made, {kept / 1048576.0:0.0} MB kept"; } }

            public static void Clear()
            {
                lock (bySize)
                {
                    bySize.Clear();
                    order.Clear();
                    kept = 0;
                }
            }

            public static Color32[] Take(int texels)
            {
                lock (bySize)
                {
                    if (bySize.TryGetValue(texels, out Stack<Color32[]> s) && s.Count > 0)
                    {
                        kept -= texels * 4L;
                        reused++;
                        return s.Pop();
                    }
                    made++;
                }
                return new Color32[texels];
            }

            public static void Give(Color32[] px)
            {
                long bytes = px.Length * 4L;
                if (bytes > Cap / 2) return;
                lock (bySize)
                {
                    if (!bySize.TryGetValue(px.Length, out Stack<Color32[]> s)) bySize[px.Length] = s = new Stack<Color32[]>();
                    s.Push(px);
                    order.Enqueue(px.Length);
                    kept += bytes;
                    // over the cap: the oldest given go first
                    while (kept > Cap && order.Count > 0)
                    {
                        int size = order.Dequeue();
                        if (bySize.TryGetValue(size, out Stack<Color32[]> old) && old.Count > 0)
                        {
                            old.Pop();
                            kept -= size * 4L;
                        }
                    }
                    if (order.Count > 4096) order.Clear();
                }
            }
        }
    }

    /// <summary>
    /// A PNG decoder for the one kind of PNG the Forge bakes: 8 bits a channel, RGBA, not interlaced. Anything else is
    /// refused (the caller then reads the file with Unity's own loader). Inflating is the runtime's own
    /// (System.IO.Compression) where it works, the game's own copy of Ionic.Zlib where it does not (the game itself
    /// only ever uses that one, for its saves); the rest is the PNG filters, undone a row at a time.
    /// </summary>
    internal static class VfxPng
    {
        // 0 not tried yet, 1 the runtime's inflater, 2 the game's.
        private static int inflater;

        // 288 bytes that say what they are (i * 7 + i / 8, three times over), deflated.
        private static readonly byte[] Sample = { 0x63, 0x60, 0xE7, 0x13, 0x95, 0x51, 0xD6, 0x32, 0xB4, 0x74, 0x70, 0xF7, 0x0B, 0x8D, 0x49, 0xCE, 0x2A, 0xAA, 0x6C, 0x68, 0xEF, 0x9B, 0x3A, 0x67, 0xF1, 0xEA, 0x4D, 0x3B, 0x0F, 0x1C, 0x3F, 0x77, 0xF5, 0xCE, 0x93, 0xD7, 0x9F, 0x7E, 0x32, 0x00, 0xD5, 0xC8, 0xAA, 0x68, 0x1B, 0x81, 0xD4, 0x84, 0xC5, 0xA6, 0x64, 0x83, 0xD4, 0xF4, 0x4F, 0x9B, 0xBB, 0x04, 0xA4, 0xE6, 0xC4, 0xF9, 0x6B, 0x77, 0x41, 0x6A, 0x18, 0x39, 0xF8, 0xC5, 0x40, 0x6A, 0xAC, 0x1C, 0x3D, 0xFC, 0x41, 0x6A, 0x8A, 0xAB, 0x1A, 0x3B, 0x40, 0x6A, 0x18, 0x86, 0xB8, 0xF9, 0x00 };

        private static Stream Inflate(Stream packed)
        {
            if (inflater == 0) inflater = RuntimeInflates() ? 1 : 2;
            return inflater == 1 ? RuntimeInflater(packed) : new Ionic.Zlib.DeflateStream(packed, Ionic.Zlib.CompressionMode.Decompress);
        }

        /// <summary>Which inflater is in use, for the dev report.</summary>
        internal static string InflaterName => inflater == 1 ? "the runtime's" : inflater == 2 ? "the game's" : "none yet";

        // On its own, never inlined: a runtime that does not have the class says so here, inside the caller's try.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static Stream RuntimeInflater(Stream packed) => new DeflateStream(packed, CompressionMode.Decompress);

        // The runtime's inflater is the quicker (native), but not every build of the game's runtime has its native half:
        // it is tried once on a sample, and anything short of the right answer leaves it aside.
        private static bool RuntimeInflates()
        {
            try
            {
                var got = new byte[289];
                int n = 0;
                using (Stream s = RuntimeInflater(new MemoryStream(Sample)))
                {
                    int read;
                    while (n < got.Length && (read = s.Read(got, n, got.Length - n)) > 0) n += read;
                }
                if (n != 288) return false;
                for (int i = 0; i < 288; i++)
                {
                    int k = i % 96;
                    if (got[i] != (byte)(k * 7 + (k >> 3))) return false;
                }
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// The file's texels into <paramref name="raw"/> as RGBA bytes, rows from the top (the buffer is grown if it is too
        /// small, and may be larger than the picture). Throws InvalidDataException for a file it does not read.
        /// </summary>
        public static void Decode(byte[] file, int length, ref byte[] raw, out int w, out int h)
        {
            if (length < 57 || file[0] != 0x89 || file[1] != 0x50 || file[2] != 0x4E || file[3] != 0x47 || file[4] != 0x0D || file[5] != 0x0A || file[6] != 0x1A || file[7] != 0x0A)
                throw new InvalidDataException("not a PNG");
            if (Int(file, 8) != 13 || file[12] != 'I' || file[13] != 'H' || file[14] != 'D' || file[15] != 'R') throw new InvalidDataException("no IHDR");
            w = Int(file, 16);
            h = Int(file, 20);
            if (w <= 0 || h <= 0 || (long)w * h > 64L * 1024 * 1024) throw new InvalidDataException("size " + w + "x" + h);
            if (file[24] != 8 || file[25] != 6 || file[26] != 0 || file[27] != 0 || file[28] != 0)
                throw new InvalidDataException("not 8-bit RGBA, not interlaced");

            // the image data: every IDAT chunk, end to end
            var parts = new List<ArraySegment<byte>>(1);
            int at = 8;
            while (at + 12 <= length)
            {
                int size = Int(file, at);
                if (size < 0 || at + 12 + size > length) throw new InvalidDataException("a chunk runs past the file");
                if (file[at + 4] == 'I' && file[at + 5] == 'D' && file[at + 6] == 'A' && file[at + 7] == 'T') parts.Add(new ArraySegment<byte>(file, at + 8, size));
                else if (file[at + 4] == 'I' && file[at + 5] == 'E' && file[at + 6] == 'N' && file[at + 7] == 'D') break;
                at += 12 + size;
            }
            if (parts.Count == 0) throw new InvalidDataException("no image data");

            int stride = w * 4, need = stride * h;
            if (raw.Length < need) raw = new byte[need];
            byte[] r = raw;         // a local: the loops below are the whole cost, and a ref is read anew at every use
            var filter = new byte[1];
            // a zlib stream: two bytes of header, the deflate data, four of checksum
            using (var packed = new Parts(parts, 2))
            using (Stream inflate = Inflate(packed))
            {
                for (int y = 0; y < h; y++)
                {
                    int o = y * stride, end = o + stride;
                    Fill(inflate, filter, 0, 1);
                    Fill(inflate, r, o, stride);
                    switch (filter[0])
                    {
                        case 0: break;
                        case 1:     // Sub: the texel to the left
                            for (int i = o + 4; i < end; i++) r[i] = (byte)(r[i] + r[i - 4]);
                            break;
                        case 2:     // Up: the texel above
                            if (y > 0) for (int i = o, p = o - stride; i < end; i++, p++) r[i] = (byte)(r[i] + r[p]);
                            break;
                        case 3:     // Average of the two
                            if (y > 0)
                            {
                                int p = o - stride, i = o;
                                for (int k = 0; k < 4; k++, i++, p++) r[i] = (byte)(r[i] + (r[p] >> 1));
                                for (; i < end; i++, p++) r[i] = (byte)(r[i] + ((r[i - 4] + r[p]) >> 1));
                            }
                            else for (int i = o + 4; i < end; i++) r[i] = (byte)(r[i] + (r[i - 4] >> 1));
                            break;
                        case 4:     // Paeth: whichever of left, above, above-left is nearest to left + above - above-left
                            if (y > 0)
                            {
                                int p = o - stride, i = o;
                                for (int k = 0; k < 4; k++, i++, p++) r[i] = (byte)(r[i] + r[p]);
                                for (; i < end; i++, p++)
                                {
                                    int a = r[i - 4], b = r[p], c = r[p - 4];
                                    int pa = b - c, pb = a - c, pc = pa + pb;
                                    if (pa < 0) pa = -pa;
                                    if (pb < 0) pb = -pb;
                                    if (pc < 0) pc = -pc;
                                    r[i] = (byte)(r[i] + (pa <= pb && pa <= pc ? a : pb <= pc ? b : c));
                                }
                            }
                            else for (int i = o + 4; i < end; i++) r[i] = (byte)(r[i] + r[i - 4]);
                            break;
                        default:
                            throw new InvalidDataException("row filter " + filter[0]);
                    }
                }
            }
        }

        /// <summary>
        /// What RimWorld 1.7's loader does to every picture it reads (Waylith's GpuTextureService.BleedTransparentPixels,
        /// read off the 1.7.4985 build): the colour of each visible texel is spread into the fully transparent texels
        /// next to it, and on from those, until every transparent texel has a colour; their alpha stays 0. Rows from the
        /// top, the visible texels first in that order: the same answer to the bit, checked against the loader before a
        /// single atlas is read this way (<see cref="VfxTextures.Probe"/>). Unity's loader leaves the file's own colours.
        /// </summary>
        public static void Bleed(byte[] rgba, int w, int h, ref int[] queue, ref bool[] seen)
        {
            int n = w * h, visible = 0;
            for (int i = 0; i < n; i++) if (rgba[i * 4 + 3] != 0) visible++;
            if (visible == 0 || visible == n) return;
            if (queue.Length < n) queue = new int[n];
            if (seen.Length < n) seen = new bool[n];
            int[] q = queue;
            bool[] s = seen;
            int tail = 0;
            for (int i = 0; i < n; i++)
                if (s[i] = rgba[i * 4 + 3] != 0) q[tail++] = i;
            for (int k = 0; k < tail; k++)
            {
                int at = q[k], row = at / w, col = at - row * w, from = at * 4;
                if (col > 0 && !s[at - 1]) Spread(rgba, s, q, ref tail, from, at - 1);
                if (col < w - 1 && !s[at + 1]) Spread(rgba, s, q, ref tail, from, at + 1);
                if (row > 0 && !s[at - w]) Spread(rgba, s, q, ref tail, from, at - w);
                if (row < h - 1 && !s[at + w]) Spread(rgba, s, q, ref tail, from, at + w);
            }
        }

        private static void Spread(byte[] rgba, bool[] seen, int[] queue, ref int tail, int from, int to)
        {
            int o = to * 4;
            rgba[o] = rgba[from];
            rgba[o + 1] = rgba[from + 1];
            rgba[o + 2] = rgba[from + 2];
            seen[to] = true;
            queue[tail++] = to;
        }

        private static int Int(byte[] b, int at) => (b[at] << 24) | (b[at + 1] << 16) | (b[at + 2] << 8) | b[at + 3];

        private static void Fill(Stream from, byte[] into, int at, int count)
        {
            while (count > 0)
            {
                int n = from.Read(into, at, count);
                if (n <= 0) throw new InvalidDataException("the image data ended early");
                at += n;
                count -= n;
            }
        }

        // Several stretches of one array read as one stream, the first `skip` bytes left out.
        private sealed class Parts : Stream
        {
            private readonly List<ArraySegment<byte>> parts;
            private int part, offset;

            public Parts(List<ArraySegment<byte>> parts, int skip)
            {
                this.parts = parts;
                offset = skip;
                while (part < parts.Count && offset >= parts[part].Count) { offset -= parts[part].Count; part++; }
            }

            public override int Read(byte[] buffer, int at, int count)
            {
                int read = 0;
                while (count > 0 && part < parts.Count)
                {
                    ArraySegment<byte> p = parts[part];
                    int n = Math.Min(count, p.Count - offset);
                    Buffer.BlockCopy(p.Array, p.Offset + offset, buffer, at, n);
                    offset += n; at += n; count -= n; read += n;
                    if (offset >= p.Count) { part++; offset = 0; }
                }
                return read;
            }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
