// The evaluator: (composition, instance state) -> a list of textured quads.
// TWIN OF AManaOdyssey-Dev/VfxForge/core/evaluate.js
//
// This is the whole renderer as far as "what gets drawn where" goes. The game
// and the studio both run it, then each hands the quads to its own GPU with
// the same three blend states. It is STATELESS: nothing is integrated frame to
// frame, every particle is a closed-form function of its own age. That is what
// makes the studio's scrubber honest and keeps the game identical at 30 or
// 240 fps and at any game speed.
//
// Space: cells. x east, y north. Angles in degrees, clockwise, 0 = north, the
// same convention as RimWorld's AngleFlat, so an instance rotation can be the
// cast direction as the game reports it. An effect's own forward is +y.
//
// Every number is a double and every expression keeps the JS's grouping, so
// the two round the same way. Evaluate and Sort run for every live effect on
// every rendered frame and allocate nothing once the draw list has grown; the
// scratch below is static because they only ever run on the main thread.

using System;

namespace ManaOdyssey.Vfx.Core
{
    /// <summary>
    /// One playing effect.
    /// travel* moves the whole effect in a straight line over travelTime seconds
    /// (a projectile's flight). Particles are left behind where they were shed.
    /// bend* BENDS that line into a curve (see HeadAt): the effect follows it
    /// and turns to face the way it is going, and what it sheds is left along
    /// the curve. Zero, the flight is straight. A span layer stays straight
    /// either way: a beam is a line.
    /// release is +Infinity while the effect is held.
    /// level is the spell level, 1 to 5 (anything below 1 counts as 1, so a
    /// state that never set it plays at level 1). Layers can wait for a level
    /// (&lt;fromLevel&gt;) and emitters can throw more per level (&lt;perLevel&gt;);
    /// size is not the evaluator's business, the caller scales.
    /// </summary>
    public struct VfxInstanceState
    {
        public double age, release;
        public uint seed;
        public double rot, scale, travelX, travelY, travelTime;
        public int level;
        public double bendX, bendY;
    }

    /// <summary>
    /// One quad. slot indexes the comp's element table, glow is 1 for the
    /// element's glow companion, (x,y) is the quad's centre.
    /// </summary>
    public struct VfxDraw
    {
        public int slot;
        public int glow;
        public int frame;
        public double x, y, w, h, rot;
        public double r, g, b, a;
        public int mode, plane, order;
        public double key;
    }

    /// <summary>Reused between calls. Read d[0..n-1].</summary>
    public sealed class VfxDrawList
    {
        public VfxDraw[] d = new VfxDraw[64];
        public int n;

        internal void Grow()
        {
            var bigger = new VfxDraw[d.Length * 2];
            Array.Copy(d, bigger, n);
            d = bigger;
        }
    }

    public static class VfxEvaluator
    {
        const double Deg = 0.017453292519943295;
        const double Tau = 6.283185307179586;

        // ── Deterministic randomness ────────────────────────────────────────────
        // Integer hash, identical bit for bit here (uint arithmetic) and in JS
        // (Math.imul + >>> 0). Particles take every random choice from
        // Rand01(layerSeed, particleId, channel), so particle 17 is the same particle
        // in both runtimes and on every frame.

        public static uint Hash32(uint a, uint b)
        {
            unchecked
            {
                uint h = a ^ (b * 0x9E3779B1u);
                h ^= h >> 16; h *= 0x85EBCA6Bu;
                h ^= h >> 13; h *= 0xC2B2AE35u;
                h ^= h >> 16;
                return h;
            }
        }

        public static double Rand01(uint seed, uint id, uint channel)
        {
            return Hash32(Hash32(seed, id), channel) / 4294967296.0;
        }

        // Random channels. Fixed numbers so adding a feature never reshuffles the
        // particles of effects that already exist.
        const uint ChJitter = 1, ChLife = 2, ChShapeA = 3, ChShapeB = 4, ChAngle = 5, ChSpeed = 6,
            ChSize = 7, ChRot = 8, ChSpin = 9, ChFrame = 10, ChSpan = 11;

        // ── Time ────────────────────────────────────────────────────────────────
        // An instance has a raw age (seconds since it was played) and a release age.
        // Comp time is where the timeline's playhead is:
        //   no loop          comp time = age
        //   loop L0~L1       plays 0 -> L1, then cycles L0 -> L1 until released,
        //                    then continues from L1 to the end (the outro)
        // release is +Infinity while the effect is held.

        public static double CompTime(VfxComp comp, double age, double release)
        {
            if (!comp.hasLoop) return age;
            if (age >= release) return comp.loopEnd + (age - release);
            if (age < comp.loopEnd) return age;
            return comp.loopStart + ((age - comp.loopStart) % (comp.loopEnd - comp.loopStart));
        }

        /// <summary>The raw age at which comp time `t` is first reached.</summary>
        static double RawOf(VfxComp comp, double t, double release)
        {
            if (!comp.hasLoop || t <= comp.loopEnd) return t;
            return release + (t - comp.loopEnd);
        }

        /// <summary>True once the playhead has run off the end.</summary>
        public static bool IsFinished(VfxComp comp, double age, double release)
        {
            return CompTime(comp, age, release) >= comp.duration;
        }

        /// <summary>
        /// The release age that ends a looping effect cleanly: the end of the cycle
        /// that is playing at `age`. Pass `age` itself to cut to the outro at once.
        /// </summary>
        public static double GracefulRelease(VfxComp comp, double age)
        {
            if (!comp.hasLoop || age < comp.loopEnd) return !comp.hasLoop ? age : comp.loopEnd;
            double len = comp.loopEnd - comp.loopStart;
            return age + (len - ((age - comp.loopStart) % len));
        }

        // ── Transforms ──────────────────────────────────────────────────────────

        struct Xf
        {
            public double x, y, rot, sx, sy;
        }

        static readonly double[] v2 = new double[2];
        static readonly double[] v4 = new double[4];

        // Layer transform, parents folded in. Writes x, y, rot, sx, sy.
        // t is the comp time the tracks are read at; raw is the instance age that
        // comp time belongs to, which is what <spin> runs on.
        static void Resolve(VfxComp comp, int index, double t, double raw, double release, ref Xf o)
        {
            VfxLayer layer = comp.layers[index];
            if (layer.smoothPath) layer.position.EvalSmooth(t, v2); else layer.position.Eval(t, v2);
            double x = v2[0], y = v2[1];
            layer.scale.Eval(t, v2);
            double sx = v2[0], sy = v2[1];
            double rot = layer.rotation.EvalScalar(t);
            if (layer.spin != 0)
            {
                double since = raw - RawOf(comp, layer.start, release);
                if (since > 0) rot += layer.spin * since;
            }
            if (layer.parent >= 0)
            {
                Resolve(comp, layer.parent, t, raw, release, ref o);
                double a = o.rot * Deg, c = Math.Cos(a), s = Math.Sin(a);
                double px = x * o.sx, py = y * o.sy;
                x = o.x + px * c + py * s;
                y = o.y - px * s + py * c;
                rot += o.rot;
                sx *= o.sx; sy *= o.sy;
            }
            o.x = x; o.y = y; o.rot = rot; o.sx = sx; o.sy = sy;
        }

        static double Clamp01(double v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }

        static void PushDraw(VfxDrawList list, int slot, int glow, int frame, double x, double y, double w, double h,
            double rot, double r, double g, double b, double a, int mode, int plane, int order)
        {
            if (a <= 0 || w <= 0 || h <= 0) return;
            if (list.n == list.d.Length) list.Grow();
            ref VfxDraw d = ref list.d[list.n];
            list.n++;
            d.slot = slot; d.glow = glow; d.frame = frame;
            d.x = x; d.y = y; d.w = w; d.h = h; d.rot = rot;
            d.r = Clamp01(r); d.g = Clamp01(g); d.b = Clamp01(b); d.a = Clamp01(a);
            d.mode = mode; d.plane = plane; d.order = order;
            // Queue first (mode), altitude second (plane), authoring order last.
            d.key = (mode * 2 + plane) * 16777216 + order;
        }

        // One sprite, plus its glow companion when the layer asks for one. (px,py) is
        // where the element's pivot lands; the quad centre follows from the pivot.
        // A centred sprite ignores the pivot: (px,py) is the middle of the quad.
        static void EmitSprite(VfxDrawList list, VfxElementInfo el, int slot, int frame, double px, double py,
            double w, double h, double rot, double r, double g, double b, double a,
            double glowAmount, double glowR, double glowG, double glowB, int mode, int plane, int order, bool centred)
        {
            double ang = rot * Deg, c = Math.Cos(ang), s = Math.Sin(ang);
            double ox = centred ? 0 : (0.5 - el.pivotX) * w, oy = centred ? 0 : (0.5 - el.pivotY) * h;
            double cx = px + ox * c + oy * s;
            double cy = py - ox * s + oy * c;
            PushDraw(list, slot, 0, frame, cx, cy, w, h, rot, r, g, b, a, mode, plane, order);
            if (glowAmount > 0 && el.glowFile != "")
            {
                double gf = VfxJs.Min(el.glowFrames - 1.0, Math.Floor((double)frame * el.glowFrames / el.frames));
                PushDraw(list, slot, 1, (int)gf, cx, cy, w * el.glowSizeX / el.sizeX, h * el.glowSizeY / el.sizeY, rot,
                    glowR, glowG, glowB, glowAmount, mode >= VfxComp.ModeOver ? VfxComp.ModeOverAdd : VfxComp.ModeAdd, plane, order);
            }
        }

        static int FrameOf(int mode, double fps, int hold, VfxTrack track, int frames, double u, double seconds,
            double t, double phase)
        {
            double f;
            switch (mode)
            {
                case VfxComp.FrameFit: f = Math.Floor(u * frames); break;
                case VfxComp.FrameLoop: f = Math.Floor(seconds * fps + phase * frames) % frames; break;
                case VfxComp.FrameHold: f = hold; break;
                case VfxComp.FrameTrack: f = Math.Floor(track.EvalScalar(t) * frames); break;
                case VfxComp.FrameRandom: f = Math.Floor(phase * frames); break;
                default: f = 0; break;
            }
            // A NaN frame stays NaN in the JS. An int cannot hold one: it lands on 0.
            if (f >= frames) return frames - 1;
            return f > 0 ? (int)f : 0;
        }

        static double TravelAt(double travelTime, double raw)
        {
            return travelTime > 0 ? Clamp01(raw / travelTime) : 0;
        }

        // Which way a BENT flight faces at fraction f of its path, as the cosine and sine of its heading and the
        // heading in degrees. Its path is a curve from the origin to the end of the travel vector, pulled toward a
        // point that sits `bend` away from the middle of the straight line (a quadratic Bezier with that control
        // point):
        //   where it is     travel f + bend 2f(1 - f)
        //   where it heads  travel + bend 2(1 - 2f)
        static double headC, headS, headRot;
        static void HeadAt(ref VfxInstanceState inst, double f, double ic, double isn)
        {
            double tx = inst.travelX + inst.bendX * 2 * (1 - 2 * f), ty = inst.travelY + inst.bendY * 2 * (1 - 2 * f);
            double len = Math.Sqrt(tx * tx + ty * ty);
            if (len > 0) { headS = tx / len; headC = ty / len; headRot = VfxJs.Atan2(tx, ty) / Deg; }
            else { headS = isn; headC = ic; headRot = inst.rot; }
        }

        static Xf xf, xfNow;
        static readonly double[] col = new double[4];
        static readonly double[] glowCol = new double[4];

        /// <summary>Fills `list` with the quads of `comp` as instance `inst` shows it. Unsorted: see Sort.</summary>
        public static void Evaluate(VfxComp comp, ref VfxInstanceState inst, VfxDrawList list)
        {
            list.n = 0;
            double age = inst.age, release = inst.release;
            double T = CompTime(comp, age, release);
            if (age < 0 || T >= comp.duration) return;

            double iScale = inst.scale;
            double ia = inst.rot * Deg, ic = Math.Cos(ia), isn = Math.Sin(ia);
            double travelNow = TravelAt(inst.travelTime, age);
            double bendX = inst.bendX, bendY = inst.bendY;
            bool bent = bendX != 0 || bendY != 0;
            int level = inst.level >= 1 ? inst.level : 1;

            VfxLayer[] layers = comp.layers;
            for (int li = 0; li < layers.Length; li++)
            {
                VfxLayer layer = layers[li];
                if (layer.fromLevel > level) continue;
                int order = li * VfxComp.MaxParticlesPerLayer;
                if (layer.screen)
                {
                    // An impact-frame layer: no quad of its own, the renderer fills the
                    // view. Only when, what colour and how opaque come from here.
                    if (T < layer.start || T >= layer.end) continue;
                    double screenOpacity = layer.opacity.EvalScalar(T);
                    layer.color.Eval(T, col);
                    PushDraw(list, -1, 0, 0, 0, 0, 1, 1, 0, col[0], col[1], col[2], col[3] * screenOpacity, layer.mode, VfxComp.PlaneOverhead, order);
                    continue;
                }
                if (layer.slot < 0) continue;
                VfxElementInfo el = comp.elements[layer.slot];

                if (layer.emitter == null)
                {
                    if (T < layer.start || T >= layer.end) continue;
                    Resolve(comp, li, T, age, release, ref xf);
                    double opacity = layer.opacity.EvalScalar(T);
                    layer.color.Eval(T, col);
                    double glowAmount = layer.glow == null ? 0 : layer.glow.EvalScalar(T) * opacity;
                    if (glowAmount > 0) layer.glowColor.Eval(T, glowCol);

                    double lx = xf.x * iScale, ly = xf.y * iScale;
                    double sizeScale = layer.fixedSize ? 1 : iScale;
                    double u = (T - layer.start) / (layer.end - layer.start);
                    double seconds = age - RawOf(comp, layer.start, release);
                    int frame = FrameOf(layer.frameMode, layer.frameFps, layer.frameHold, layer.frameTrack,
                        el.frames, u, seconds, T, 0);
                    if (layer.span)
                    {
                        // A beam. The quad's length is the travel vector's, whatever the
                        // element's own height; the layer's y scale multiplies it. Its
                        // middle sits halfway along, and it always points down the line.
                        // With <along> it reaches only that far along the line, from the origin.
                        double len = Math.Sqrt(inst.travelX * inst.travelX + inst.travelY * inst.travelY);
                        double reach = layer.along == null ? 1 : layer.along.EvalScalar(T);
                        if (len <= 0 || reach <= 0) continue;
                        EmitSprite(list, el, layer.slot, frame,
                            lx * ic + ly * isn + inst.travelX * 0.5 * reach, -lx * isn + ly * ic + inst.travelY * 0.5 * reach,
                            el.sizeX * xf.sx * sizeScale, len * reach * xf.sy, xf.rot + inst.rot,
                            col[0], col[1], col[2], col[3] * opacity,
                            glowAmount * glowCol[3], glowCol[0], glowCol[1], glowCol[2],
                            layer.mode, layer.plane, order, true);
                        continue;
                    }
                    double tf = layer.world ? 0 : (layer.along != null ? layer.along.EvalScalar(T) : travelNow);
                    double hc = ic, hs = isn, hrot = inst.rot;
                    bool curved = bent && !layer.world;
                    if (curved) { HeadAt(ref inst, tf, ic, isn); hc = headC; hs = headS; hrot = headRot; }
                    double px = lx * hc + ly * hs + inst.travelX * tf;
                    double py = -lx * hs + ly * hc + inst.travelY * tf;
                    if (curved) { double kb = 2 * tf * (1 - tf); px += bendX * kb; py += bendY * kb; }
                    double rot = layer.upright ? xf.rot : xf.rot + hrot;
                    EmitSprite(list, el, layer.slot, frame, px, py,
                        el.sizeX * xf.sx * sizeScale, el.sizeY * xf.sy * sizeScale, rot,
                        col[0], col[1], col[2], col[3] * opacity,
                        glowAmount * glowCol[3], glowCol[0], glowCol[1], glowCol[2],
                        layer.mode, layer.plane, order, false);
                    continue;
                }

                // ── Emitter ──
                VfxEmitter em = layer.emitter;
                double rawStart, rawEnd;
                if (!comp.hasLoop)
                {
                    rawStart = em.emitStart; rawEnd = em.emitEnd;
                }
                else if (em.emitStart >= comp.loopEnd)
                {
                    rawStart = release + (em.emitStart - comp.loopEnd);
                    rawEnd = release + (em.emitEnd - comp.loopEnd);
                }
                else
                {
                    // A window that reaches into the loop keeps emitting for as long as
                    // the effect is held, then on into the outro if it was written to.
                    // Released before the window opened: the playhead jumps to the outro,
                    // so the window can only be entered there.
                    rawStart = VfxJs.Min(em.emitStart, release);
                    if (em.emitEnd <= comp.loopStart) rawEnd = VfxJs.Min(em.emitEnd, release);
                    else if (em.emitEnd > comp.loopEnd) rawEnd = release + (em.emitEnd - comp.loopEnd);
                    else rawEnd = release;
                }
                if (age < rawStart || rawEnd <= rawStart) continue;

                uint layerSeed = Hash32(inst.seed, unchecked((uint)(li * 7919 + layer.seed)));
                double maxLife = em.life1;
                double gain = 1 + em.perLevel * (level - 1);
                double rate = em.rate * gain, burst = Math.Floor(em.burst * gain + 0.5);
                double opacityNow = layer.opacity.EvalScalar(T);
                layer.color.Eval(T, col);
                double lr = col[0], lg = col[1], lb = col[2], la = col[3] * opacityNow;
                double glowNow = layer.glow == null ? 0 : layer.glow.EvalScalar(T) * opacityNow;
                if (glowNow > 0) layer.glowColor.Eval(T, glowCol);
                Resolve(comp, li, T, age, release, ref xfNow);

                // Burst particles are ids 0..burst-1, all born at rawStart. Rate particles
                // follow: id burst+j is born in slot j, jittered inside the slot.
                // The counts stay doubles, as in the JS: a long-held emitter counts
                // past what an int holds, and so can a burst once a level has scaled it.
                double jFirst = 0, jLast = -1;
                if (rate > 0)
                {
                    jFirst = VfxJs.Max(0, Math.Floor((age - maxLife - rawStart) * rate) - 1);
                    jLast = Math.Floor((age - rawStart) * rate);
                    if (!double.IsPositiveInfinity(rawEnd))
                        jLast = VfxJs.Min(jLast, Math.Ceiling((rawEnd - rawStart) * rate) - 1);
                    if (jLast - jFirst >= VfxComp.MaxParticlesPerLayer) jFirst = jLast - VfxComp.MaxParticlesPerLayer + 1;
                }
                double burstAlive = age - rawStart < maxLife ? VfxJs.Min(burst, VfxComp.MaxParticlesPerLayer) : 0;
                double total = burstAlive + (jLast >= jFirst ? jLast - jFirst + 1 : 0);

                for (int n = 0; n < total; n++)
                {
                    // rand01(layerSeed, id, channel) is hash32(hash32(layerSeed, id), channel):
                    // the inner hash is the same for every channel, so it is taken once.
                    uint particle;
                    double born;
                    if (n < burstAlive)
                    {
                        particle = Hash32(layerSeed, (uint)n);
                        born = rawStart;
                    }
                    else
                    {
                        double j = jFirst + (n - burstAlive);
                        particle = Hash32(layerSeed, VfxJs.ToUint32(burst + j));
                        born = rawStart + (j + Hash32(particle, ChJitter) / 4294967296.0) / rate;
                        if (born >= rawEnd) continue;
                    }
                    double t = age - born;
                    if (t < 0) continue;
                    double life = em.life0 + (em.life1 - em.life0) * (Hash32(particle, ChLife) / 4294967296.0);
                    if (t >= life) continue;
                    double u = t / life;

                    // Where the emitter was when this particle was born.
                    double Ts = CompTime(comp, born, release);
                    Resolve(comp, li, Ts, born, release, ref xf);

                    double ra = Hash32(particle, ChShapeA) / 4294967296.0, rb = Hash32(particle, ChShapeB) / 4294967296.0;
                    double ox = 0, oy = 0;
                    if (em.shape == VfxComp.ShapeCircle || em.shape == VfxComp.ShapeRing)
                    {
                        double rad = em.shape == VfxComp.ShapeRing ? em.shapeA : em.shapeA * Math.Sqrt(ra);
                        double th = Tau * rb;
                        ox = rad * Math.Sin(th); oy = rad * Math.Cos(th);
                    }
                    else if (em.shape == VfxComp.ShapeBox)
                    {
                        ox = (ra - 0.5) * em.shapeA; oy = (rb - 0.5) * em.shapeB;
                    }

                    // Direction, clockwise from the emitter's forward.
                    double dir = em.angle0 + (em.angle1 - em.angle0) * (Hash32(particle, ChAngle) / 4294967296.0);
                    if (em.radial && (ox != 0 || oy != 0)) dir += VfxJs.Atan2(ox, oy) / Deg;
                    dir += xf.rot;
                    // On a span layer a particle is born at a random point of the line.
                    // With <along>, only on the stretch of it that exists when it is born.
                    double tf = layer.span ? Hash32(particle, ChSpan) / 4294967296.0 * (layer.along != null ? layer.along.EvalScalar(Ts) : 1)
                        : (layer.world ? 0 : (layer.along != null ? layer.along.EvalScalar(em.attached ? T : Ts)
                            : (em.attached ? travelNow : TravelAt(inst.travelTime, born))));
                    // On a bent flight it leaves the way the effect was heading where it was shed.
                    double hc = ic, hs = isn, hrot = inst.rot;
                    bool curved = bent && !layer.world;
                    if (curved) { HeadAt(ref inst, tf, ic, isn); hc = headC; hs = headS; hrot = headRot; }
                    if (!layer.upright) dir += hrot;
                    double speed = (em.speed0 + (em.speed1 - em.speed0) * (Hash32(particle, ChSpeed) / 4294967296.0)) * iScale;
                    double da = dir * Deg;
                    double vx0 = speed * Math.Sin(da), vy0 = speed * Math.Cos(da);

                    // Spawn point: shape offset in the emitter's frame, then the instance's.
                    double ea = xf.rot * Deg, ec = Math.Cos(ea), es = Math.Sin(ea);
                    double sxp = ox * xf.sx, syp = oy * xf.sy;
                    double lx = (xf.x + sxp * ec + syp * es) * iScale;
                    double ly = (xf.y - sxp * es + syp * ec) * iScale;
                    double px = lx * hc + ly * hs + inst.travelX * tf;
                    double py = -lx * hs + ly * hc + inst.travelY * tf;
                    if (curved) { double kb = 2 * tf * (1 - tf); px += bendX * kb; py += bendY * kb; }

                    // Closed-form motion under linear drag k and constant acceleration g.
                    double k = em.drag, gx = em.accelX * iScale, gy = em.accelY * iScale;
                    double vx, vy;
                    // How long the particle has been turning, in seconds of full spin. Under
                    // drag the spin dies with the speed, so what slides to a halt stops
                    // tumbling too; a particle that has landed stops turning where it lies.
                    double turn = t;
                    if (k > 0)
                    {
                        double decay = Math.Exp(-k * t), reach = (1 - decay) / k;
                        double tx = gx / k, ty = gy / k;
                        px += (vx0 - tx) * reach + tx * t;
                        py += (vy0 - ty) * reach + ty * t;
                        vx = (vx0 - tx) * decay + tx;
                        vy = (vy0 - ty) * decay + ty;
                        turn = reach;
                    }
                    else
                    {
                        // <land>: thrown against g, it is back at the height it left from at
                        // 2 (v0 . -g) / |g|^2, and there it stays. Thrown along g it never left.
                        double tm = t;
                        if (em.land)
                        {
                            double gg = gx * gx + gy * gy, up = -(vx0 * gx + vy0 * gy);
                            double tLand = gg > 0 && up > 0 ? 2 * up / gg : 0;
                            if (tm > tLand) tm = tLand;
                            turn = tm;
                        }
                        px += vx0 * tm + 0.5 * gx * tm * tm;
                        py += vy0 * tm + 0.5 * gy * tm * tm;
                        vx = vx0 + gx * tm;
                        vy = vy0 + gy * tm;
                    }

                    double size = (em.size0 + (em.size1 - em.size0) * (Hash32(particle, ChSize) / 4294967296.0))
                        * em.sizeOverLife.EvalScalar(u);
                    double pScale = layer.fixedSize ? 1 : iScale;
                    double w = el.sizeX * size * xfNow.sx * pScale;
                    double h = el.sizeY * size * xfNow.sy * pScale;
                    double rot;
                    if (em.align)
                    {
                        rot = VfxJs.Atan2(vx, vy) / Deg;
                        if (em.stretch > 0) h *= 1 + em.stretch * Math.Sqrt(vx * vx + vy * vy) / iScale;
                    }
                    else
                    {
                        rot = em.rotation0 + (em.rotation1 - em.rotation0) * (Hash32(particle, ChRot) / 4294967296.0)
                            + (em.spin0 + (em.spin1 - em.spin0) * (Hash32(particle, ChSpin) / 4294967296.0)) * turn;
                    }

                    double fade = em.opacityOverLife.EvalScalar(u);
                    em.colorOverLife.Eval(u, v4);
                    int frame = FrameOf(em.frameMode, em.frameFps, em.frameHold, null, el.frames, u, t, 0,
                        Hash32(particle, ChFrame) / 4294967296.0);
                    EmitSprite(list, el, layer.slot, frame, px, py, w, h, rot,
                        lr * v4[0], lg * v4[1], lb * v4[2], la * v4[3] * fade,
                        glowNow * glowCol[3] * fade * v4[3], glowCol[0], glowCol[1], glowCol[2],
                        layer.mode, layer.plane, order + (n % VfxComp.MaxParticlesPerLayer), false);
                }
            }
        }

        /// <summary>Sorts list.d[0..n-1] into draw order. Stable, so ties keep authoring order.</summary>
        public static void Sort(VfxDrawList list)
        {
            VfxDraw[] d = list.d;
            // Insertion sort: the list is nearly sorted already (layers are visited in
            // order) and it must be stable without allocating.
            for (int i = 1; i < list.n; i++)
            {
                if (d[i - 1].key <= d[i].key) continue;
                VfxDraw item = d[i];
                int j = i - 1;
                while (j >= 0 && d[j].key > item.key) { d[j + 1] = d[j]; j--; }
                d[j + 1] = item;
            }
        }
    }
}
