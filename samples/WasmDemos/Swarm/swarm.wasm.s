// =============================================================================
// swarm.wasm.s - the "Particle swarm" Wasm Demo: up to 500,000 particles (the
// page's choice: 120,000, 240,000 or 500,000) pulled towards the pointer, in
// WebAssembly written by hand, drawing itself into an RGBA frame.
//
// The particles are stored as four arrays (x, y and the two velocities, f32),
// so one v128 load brings the same field of four particles and every step of
// the physics is one f32x4 instruction for four of them:
//     d = attractor - p;  f = k / (|d|^2 + 900);  v = (v + d * f) * 0.993;  p += v
// with a bounce off the frame's edges done by lane masks (f32x4.lt, f32x4.ge)
// and v128.bitselect, not by branches. Each particle then adds to a density
// image (one f32 per pixel) that fades by 0.78 a frame, four pixels per
// f32x4.mul: the fade comes first, and each group of four adds its shares right
// after its step, so the positions are not read back (the four pixels' offsets
// come from one i32x4 computation). The density, capped at 255, picks the
// pixel's colour from a 256-entry table that runs from the background through
// the theme's inks, four pixels a loop.
// A particle adds 18 * sqrt(120,000 / count): 18 at 120,000, 12.7 at 240,000,
// 8.8 at 500,000, so a larger swarm draws denser (its total grows as the
// square root of the count) without its core saturating into solid ink, the
// owner's pick of 2026-11-26 between keeping the brightness and adding 18
// each. 500,000 is the room: a million and two million filled the core with
// white ("too much", the owner, 2026-12-01).
//
// Without a pointer over the frame the attractor follows a slow figure of
// eight, cos(0.011 t) across and sin(0.022 t) down: WebAssembly has no sine or
// cosine instruction, so sin_poly below is one, by range reduction and a
// polynomial. The main button held down pushes the swarm away instead, at
// 1.5 times the pull, and the wheel sets the pull k (60 at the start; 1.15
// times harder a notch up, softer a notch down, from 15 to 240: the owner's
// pick of 2026-12-01, so the swarm's controls have scrolling as every demo's
// do).
//
// Full screen draws at the screen's own size (demo_resize, the owner's request
// of 2026-12-01): the physics keeps the page's frame (demo_init's size: the
// bounce, the figure of eight, the ring and the pull are in its pixels), and
// only the drawing changes size: a particle lands on pixel (x sx, y sy), sx and
// sy the drawn size over the page's, and adds its share times sx sy, so the
// picture is the same swarm, as bright, in finer points. The density and the
// frame are not in the BSS: they live past every static byte, from the
// memory's size at the first demo_init, and layout() grows the memory only when
// a size needs more (the page's 960 x 540 takes 4 MB, a 3840 x 2160 screen 66).
//
// Exports (demo.map): demo_init, demo_resize, demo_state, demo_theme,
// demo_pointer (x < 0: the pointer left the frame; in the drawn frame's pixels),
// demo_wheel (the pull), demo_command (1: scatter the swarm
// again, 3: pause or resume, and a multiple of 4 from 4 to 500,000: that
// many particles from now on) and demo_frame, which returns the particles
// moved (the count, or 0 when paused) for the page's figures.
// =============================================================================

BSS
.p2align 4
pos_x:                  // x of each particle (f32), room for 500,000; pos_y, vel_x and
    .skip 2000000       // vel_y follow, each 2,000,000 bytes after the one before, which
ENDDATA pos_x           // the loops' load and store offsets rely on
pos_y:
    .skip 2000000
ENDDATA pos_y
vel_x:
    .skip 2000000
ENDDATA vel_x
vel_y:
    .skip 2000000
ENDDATA vel_y
.p2align 4
colours:                // 256 RGBA words: density 0 (the background) to 255 (the hottest ink)
    .skip 1024
ENDDATA colours
.p2align 4
state:                  // +0 width, +4 height (i32: the page's frame, demo_init's, in which the
    .skip 128           // physics runs), +8 x and +12 y of the pointer (f32, in the page's
                        // frame's pixels; x < 0: none), +16 its buttons, +20 the frame count,
                        // +24 the random state,
ENDDATA state           // +28 paused, +32 dark, +36 the particle count, +40..+52 the four
                        // colour stops, +56 the density a particle adds (f32), +60 the
                        // pull k (f32, 15 to 240), +64 the heap (where the frame and the
                        // density live: the memory's end at the first demo_init), +68 the
                        // frame's address, +72 the density's, +76 the drawn width and +80
                        // height (i32), +84 sx and +88 sy (f32: the drawn size over the
                        // page's), +92 sx sy (f32: what a particle's share is drawn times)

// FRAME, DENSITY: the frame's and the density's addresses (layout() sets them).
.macro FRAME
    ADDRESS state
    i32.load 68
.endm
.macro DENSITY
    ADDRESS state
    i32.load 72
.endm

// ADD_SHARE lane: in demo_frame's physics loop, the particle in that lane adds
// its share (local 21) to its pixel, whose byte offset in the density is lane
// lane of local 17, from the density's address in local 26. Local 2 holds the
// pixel's address.
.macro ADD_SHARE lane
    local.get 26
    local.get 17
    i32x4.extract_lane \lane
    i32.add
    local.tee 2
    local.get 2
    f32.load 0
    local.get 21
    f32.add
    f32.store 0
.endm

// COLOUR lane, at: in demo_frame's colour pass, the pixel in that lane takes the
// colour its density picks (local 17: the four table offsets, density capped
// at 255, times 4), stored at byte at of the four pixels (local 2).
.macro COLOUR lane, at
    local.get 2
    ADDRESS colours
    local.get 17
    i32x4.extract_lane \lane
    i32.add
    i32.load 0
    i32.store \at
.endm

// -----------------------------------------------------------------------------
// sin_poly(x) -> sin x, to about 2e-4: x is brought into [-pi, pi] (minus the
// nearest multiple of 2 pi), folded into [-pi/2, pi/2] (sin(pi - x) = sin x),
// then x - x^3/3! + x^5/5! - x^7/7!, by Horner's rule on x^2.
// Local 1: x^2.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION sin_poly, (f32) -> (f32)
    .local f32
    local.get 0
    local.get 0
    f32.const 0x1.45f306p-3      // 1 / (2 pi)
    f32.mul
    f32.nearest
    f32.const 0x1.921fb6p2       // 2 pi
    f32.mul
    f32.sub
    local.set 0
    local.get 0
    f32.const 0x1.921fb6p0       // pi / 2
    f32.gt
    if
        f32.const 0x1.921fb6p1       // pi
        local.get 0
        f32.sub
        local.set 0
    end_if
    local.get 0
    f32.const -0x1.921fb6p0      // -pi / 2
    f32.lt
    if
        f32.const -0x1.921fb6p1      // -pi
        local.get 0
        f32.sub
        local.set 0
    end_if
    local.get 0
    local.get 0
    f32.mul
    local.set 1
    local.get 0
    f32.const 1.0
    local.get 1
    f32.const -0x1.555556p-3     // -1/3!
    local.get 1
    f32.const 0x1.111112p-7      // 1/5!
    local.get 1
    f32.const -0x1.a01a02p-13    // -1/7!
    f32.mul
    f32.add
    f32.mul
    f32.add
    f32.mul
    f32.add
    f32.mul
ENDFUNCTION sin_poly

// rng_next() -> a 32-bit pseudo-random number (xorshift32), from state+24.
LOCAL_FUNCTION rng_next, () -> (i32)
    .local i32
    ADDRESS state
    i32.load 24
    local.tee 0
    i32.const 13
    i32.shl
    local.get 0
    i32.xor
    local.tee 0
    i32.const 17
    i32.shr_u
    local.get 0
    i32.xor
    local.tee 0
    i32.const 5
    i32.shl
    local.get 0
    i32.xor
    local.set 0
    ADDRESS state
    local.get 0
    i32.store 24
    local.get 0
ENDFUNCTION rng_next

// rand_signed() -> a pseudo-random f32 in [-1, 1): the top 24 bits, scaled.
LOCAL_FUNCTION rand_signed, () -> (f32)
    CALL rng_next
    i32.const 8
    i32.shr_u
    f32.convert_i32_u
    f32.const 0x1p-23            // 2 / 2^24
    f32.mul
    f32.const 1.0
    f32.sub
ENDFUNCTION rand_signed

// -----------------------------------------------------------------------------
// scatter_range(first, end): the particles from byte offset first up to end
// (four bytes a particle; nothing when end is not past first), each at a
// random point of a disc around the frame's centre (radius 0.42 of the frame's
// smaller side, the middle 7% left empty), moving round it at 1.4 pixels a
// frame. Points are drawn in the square and kept when inside the ring: no
// trigonometry needed. The random state carries on from call to call, so the
// particles a larger count adds differ from the ones already there.
// Locals: 0 the particle's byte offset (from first), 1 end, 2 u, 3 v,
// 4 u^2 + v^2, 5 the radius, 6 the length of (u, v).
// -----------------------------------------------------------------------------
LOCAL_FUNCTION scatter_range, (i32, i32) -> ()
    .local f32, f32, f32, f32, f32
    // The loop below runs at least once, so an empty range must not reach it: it
    // would write one particle past the end (for a smaller count, into the ones
    // that count drops, which is harmless; at the capacity, into pos_y).
    local.get 0
    local.get 1
    i32.ge_u
    if
        return
    end_if
    ADDRESS state
    i32.load 0
    ADDRESS state
    i32.load 4
    i32.lt_s
    if f32                      // the smaller side
        ADDRESS state
        i32.load 0
        f32.convert_i32_s
    else
        ADDRESS state
        i32.load 4
        f32.convert_i32_s
    end_if
    f32.const 0x1.ae147ap-2      // 0.42
    f32.mul
    local.set 5
    loop                        // each particle
        loop                    // until (u, v) falls inside the ring
            CALL rand_signed
            local.tee 2
            local.get 2
            f32.mul
            CALL rand_signed
            local.tee 3
            local.get 3
            f32.mul
            f32.add
            local.tee 4
            f32.const 1.0
            f32.ge
            local.get 4
            f32.const 0x1.41205cp-8      // 0.0049: the middle 7% (0.07^2) stays empty
            f32.le
            i32.or
            br_if 0
        end_loop
        local.get 4
        f32.sqrt
        local.set 6
        ADDRESS pos_x
        local.get 0
        i32.add
        ADDRESS state
        i32.load 0
        f32.convert_i32_s
        f32.const 0.5
        f32.mul
        local.get 2
        local.get 5
        f32.mul
        f32.add
        f32.store 0             // x
        ADDRESS pos_x
        local.get 0
        i32.add
        ADDRESS state
        i32.load 4
        f32.convert_i32_s
        f32.const 0.5
        f32.mul
        local.get 3
        local.get 5
        f32.mul
        f32.add
        f32.store 2000000       // y
        ADDRESS pos_x
        local.get 0
        i32.add
        local.get 3
        f32.neg
        local.get 6
        f32.div
        f32.const 0x1.666666p0       // 1.4
        f32.mul
        f32.store 4000000       // vx: along the tangent (-v, u)
        ADDRESS pos_x
        local.get 0
        i32.add
        local.get 2
        local.get 6
        f32.div
        f32.const 0x1.666666p0       // 1.4
        f32.mul
        f32.store 6000000       // vy
        local.get 0
        i32.const 4
        i32.add
        local.tee 0
        local.get 1
        i32.lt_u
        br_if 0
    end_loop
ENDFUNCTION scatter_range

// scatter(): the whole swarm (the current count) anew, and an empty density
// image, so the old swarm leaves no trail.
LOCAL_FUNCTION scatter, () -> ()
    i32.const 0
    ADDRESS state
    i32.load 36
    i32.const 2
    i32.shl
    CALL scatter_range
    DENSITY
    i32.const 0
    ADDRESS state
    i32.load 76
    ADDRESS state
    i32.load 80
    i32.mul
    i32.const 2
    i32.shl
    memory.fill 0
ENDFUNCTION scatter

// set_count(n): n particles from now on (a multiple of 4 from 4 to 500,000:
// demo_command checks). A larger count scatters only the particles it adds, on
// the ring, so the swarm on screen carries on and the newcomers stream into
// it; a smaller one leaves the particles it drops in memory, unmoved and
// undrawn. Each particle's share of the density becomes
// 18 * sqrt(120,000 / n), in this order of f32 operations (check.mjs repeats
// it): exactly 18 at 120,000, so the default looks as it always did.
LOCAL_FUNCTION set_count, (i32) -> ()
    ADDRESS state
    i32.load 36
    i32.const 2
    i32.shl                     // from the first particle the old count lacks...
    local.get 0
    i32.const 2
    i32.shl                     // ...to the new count's end (nothing when n is smaller)
    CALL scatter_range
    ADDRESS state
    local.get 0
    i32.store 36
    ADDRESS state
    f32.const 120000.0
    local.get 0
    f32.convert_i32_s
    f32.div
    f32.sqrt
    f32.const 18.0
    f32.mul
    f32.store 56
ENDFUNCTION set_count

// -----------------------------------------------------------------------------
// build_colours(dark): the 256 colours, in three equal runs between four stops,
// each channel mixed in integers: (a * (255 - f) + b * f) / 255.
//   light: white, mint #3eea8c, teal #06706d, ink #062f2e
//   dark:  #15191c, teal #06706d, mint #3eea8c, #f2f5f4
// Locals: 1 i, 2 the run (0..2), 3 f, 4 the colour, 5 the channel's shift,
// 6 the run's first stop, 7 its second.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION build_colours, (i32) -> ()
    .local i32, i32, i32, i32, i32, i32, i32
    local.get 0
    if
        ADDRESS state
        i32.const 0xFF1C1915
        i32.store 40
        ADDRESS state
        i32.const 0xFF6D7006
        i32.store 44
        ADDRESS state
        i32.const 0xFF8CEA3E
        i32.store 48
        ADDRESS state
        i32.const 0xFFF4F5F2
        i32.store 52
    else
        ADDRESS state
        i32.const 0xFFFFFFFF
        i32.store 40
        ADDRESS state
        i32.const 0xFF8CEA3E
        i32.store 44
        ADDRESS state
        i32.const 0xFF6D7006
        i32.store 48
        ADDRESS state
        i32.const 0xFF2E2F06
        i32.store 52
    end_if
    i32.const 0
    local.set 1
    loop                        // i = 0..255
        local.get 1
        i32.const 3
        i32.mul
        local.tee 3
        i32.const 255
        i32.div_u
        local.tee 2
        i32.const 2
        i32.gt_u
        if
            i32.const 2         // i = 255 lands on 3: the last run's end
            local.set 2
        end_if
        local.get 3
        local.get 2
        i32.const 255
        i32.mul
        i32.sub
        local.set 3             // f, 0..255 within the run
        ADDRESS state
        local.get 2
        i32.const 2
        i32.shl
        i32.add
        local.tee 6
        i32.load 44
        local.set 7
        local.get 6
        i32.load 40
        local.set 6
        i32.const 0xFF000000
        local.set 4
        i32.const 0
        local.set 5
        loop                    // the channels at shifts 0, 8 and 16
            local.get 4
            local.get 6
            local.get 5
            i32.shr_u
            i32.const 255
            i32.and
            i32.const 255
            local.get 3
            i32.sub
            i32.mul
            local.get 7
            local.get 5
            i32.shr_u
            i32.const 255
            i32.and
            local.get 3
            i32.mul
            i32.add
            i32.const 255
            i32.div_u
            local.get 5
            i32.shl
            i32.or
            local.set 4
            local.get 5
            i32.const 8
            i32.add
            local.tee 5
            i32.const 24
            i32.lt_u
            br_if 0
        end_loop
        ADDRESS colours
        local.get 1
        i32.const 2
        i32.shl
        i32.add
        local.get 4
        i32.store 0
        local.get 1
        i32.const 1
        i32.add
        local.tee 1
        i32.const 256
        i32.lt_u
        br_if 0
    end_loop
ENDFUNCTION build_colours

// -----------------------------------------------------------------------------
// fits(width, height) -> 1 for a size the module draws: a width that is a
// multiple of 4 (the density loops go four pixels at a time) from 4 to 3840, a
// height from 1 to 2160.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION fits, (i32, i32) -> (i32)
    local.get 0
    i32.const 4
    i32.ge_s
    local.get 0
    i32.const 3840
    i32.le_s
    i32.and
    local.get 0
    i32.const 3
    i32.and
    i32.eqz
    i32.and
    local.get 1
    i32.const 1
    i32.ge_s
    i32.and
    local.get 1
    i32.const 2160
    i32.le_s
    i32.and
ENDFUNCTION fits

// -----------------------------------------------------------------------------
// layout(width, height) -> 1 when the drawn frame and its density fit in
// memory, 0 when the memory cannot grow to them (nothing is changed then). They
// live from the heap (+64): the memory's size at the first call, past every
// static byte; the frame first, then the density, each width x height x 4
// bytes. The memory grows, whole 64 KiB pages, only when this size needs more
// than it has (it never shrinks). Sets the drawn size (+76, +80) and both
// addresses, and clears both. Locals: 2 one buffer's bytes, 3 their end.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION layout, (i32, i32) -> (i32)
    .local i32, i32
    ADDRESS state
    i32.load 64
    i32.eqz
    if                          // the first call: the heap starts where the memory ends
        ADDRESS state
        memory.size 0
        i32.const 16
        i32.shl
        i32.store 64
    end_if
    local.get 0
    local.get 1
    i32.mul
    i32.const 2
    i32.shl
    local.tee 2
    i32.const 1
    i32.shl
    ADDRESS state
    i32.load 64
    i32.add
    local.tee 3
    memory.size 0
    i32.const 16
    i32.shl
    i32.gt_u
    if                          // grow by the pages it lacks; -1 is a refusal
        local.get 3
        memory.size 0
        i32.const 16
        i32.shl
        i32.sub
        i32.const 65535
        i32.add
        i32.const 16
        i32.shr_u
        memory.grow 0
        i32.const -1
        i32.eq
        if
            i32.const 0
            return
        end_if
    end_if
    ADDRESS state
    local.get 0
    i32.store 76
    ADDRESS state
    local.get 1
    i32.store 80
    ADDRESS state
    ADDRESS state
    i32.load 64
    i32.store 68
    ADDRESS state
    ADDRESS state
    i32.load 64
    local.get 2
    i32.add
    i32.store 72
    FRAME
    i32.const 0
    local.get 2
    i32.const 1
    i32.shl
    memory.fill 0
    i32.const 1
ENDFUNCTION layout

// scales(): sx and sy, the drawn size over the page's (+84, +88), and their
// product (+92), from the sizes in the state. Exactly 1 at the page's size.
LOCAL_FUNCTION scales, () -> ()
    ADDRESS state
    ADDRESS state
    i32.load 76
    f32.convert_i32_s
    ADDRESS state
    i32.load 0
    f32.convert_i32_s
    f32.div
    f32.store 84
    ADDRESS state
    ADDRESS state
    i32.load 80
    f32.convert_i32_s
    ADDRESS state
    i32.load 4
    f32.convert_i32_s
    f32.div
    f32.store 88
    ADDRESS state
    ADDRESS state
    f32.load 84
    ADDRESS state
    f32.load 88
    f32.mul
    f32.store 92
ENDFUNCTION scales

// -----------------------------------------------------------------------------
// demo_init(width, height) -> the frame's address, or 0 when the module does
// not draw that size (fits) or the memory cannot hold it. The size is the
// page's: the physics runs in it, and it is drawn at it until demo_resize. Scatters a swarm of 120,000, the
// module's own count (a second call starts over at 120,000 too); the page's
// Particles choice, sent once at its start, then sets the count it shows.
// -----------------------------------------------------------------------------
FUNCTION demo_init, (i32, i32) -> (i32)
    local.get 0
    local.get 1
    CALL fits
    i32.eqz
    if
        i32.const 0
        return
    end_if
    local.get 0
    local.get 1
    CALL layout
    i32.eqz
    if
        i32.const 0
        return
    end_if
    ADDRESS state
    local.get 0
    i32.store 0
    ADDRESS state
    local.get 1
    i32.store 4
    ADDRESS state
    f32.const -1.0
    f32.store 8                 // no pointer yet
    ADDRESS state
    i32.const 0
    i32.store 16
    ADDRESS state
    i32.const 0
    i32.store 20
    ADDRESS state
    i32.const 0x2545F491
    i32.store 24
    ADDRESS state
    i32.const 0
    i32.store 28
    ADDRESS state
    i32.const 120000
    i32.store 36
    ADDRESS state
    f32.const 18.0              // 18 * sqrt(120,000 / 120,000), as set_count would make it
    f32.store 56
    ADDRESS state
    f32.const 60.0              // the pull, until the wheel sets another
    f32.store 60
    CALL scales                 // the page's size: 1, 1 and 1
    CALL scatter
    i32.const 0
    CALL build_colours
    FRAME
ENDFUNCTION demo_init

// -----------------------------------------------------------------------------
// demo_resize(width, height) -> the frame's address at the new drawn size (full
// screen at the screen's own pixels, or back to the page's), or 0 when the
// module does not draw that size or the memory cannot hold it (the old size
// stays). The swarm and its physics stay in the page's frame; the density
// starts empty at the new size (the trails rebuild in a few frames).
// -----------------------------------------------------------------------------
FUNCTION demo_resize, (i32, i32) -> (i32)
    local.get 0
    local.get 1
    CALL fits
    i32.eqz
    if
        i32.const 0
        return
    end_if
    local.get 0
    local.get 1
    CALL layout
    i32.eqz
    if
        i32.const 0
        return
    end_if
    CALL scales
    FRAME
ENDFUNCTION demo_resize

// demo_state() -> the state block's address (check.mjs reads it).
FUNCTION demo_state, () -> (i32)
    ADDRESS state
ENDFUNCTION demo_state

// demo_theme(dark): the colours, light (0) or dark (1).
FUNCTION demo_theme, (i32) -> ()
    ADDRESS state
    local.get 0
    i32.store 32
    local.get 0
    CALL build_colours
ENDFUNCTION demo_theme

// demo_pointer(x, y, buttons): where the swarm goes (x < 0: the pointer left), and
// whether it is pushed away (the main button). x and y are in the drawn frame's
// pixels; the swarm's are the page's, so they are divided by sx and sy (by
// exactly 1 at the page's size).
FUNCTION demo_pointer, (f32, f32, i32) -> ()
    ADDRESS state
    local.get 0
    ADDRESS state
    f32.load 84
    f32.div                     // the drawn frame's pixels to the page's (x / 1 there)
    f32.store 8
    ADDRESS state
    local.get 1
    ADDRESS state
    f32.load 88
    f32.div
    f32.store 12
    ADDRESS state
    local.get 2
    i32.store 16
ENDFUNCTION demo_pointer

// demo_wheel(x, y, delta): the pull, 1.15 times harder for a notch up (delta <
// 0), 1 / 1.15 for a notch down, kept within 15 to 240; where the pointer is
// does not matter. The fluid's brush wheel does the same, with the same two
// constants, in the same order (check.mjs repeats it).
FUNCTION demo_wheel, (f32, f32, f32) -> ()
    ADDRESS state
    ADDRESS state
    f32.load 60
    local.get 2
    f32.const 0.0
    f32.lt
    if f32
        f32.const 0x1.266666p0       // 1.15
    else
        f32.const 0x1.bd37a6p-1      // 1 / 1.15
    end_if
    f32.mul
    f32.const 240.0
    f32.min
    f32.const 15.0
    f32.max
    f32.store 60
ENDFUNCTION demo_wheel

// demo_command(command): 1 scatters the swarm again, 3 pauses or resumes it, and
// a multiple of 4 from 4 to 500,000 makes that the particle count (the page's
// choices send 120000, 240000 and 500000). Any other command is ignored: a count past
// the arrays' room, or one the four-wide physics loop cannot step.
FUNCTION demo_command, (i32) -> ()
    local.get 0
    i32.const 1
    i32.eq
    if
        CALL scatter
    end_if
    local.get 0
    i32.const 3
    i32.eq
    if
        ADDRESS state
        ADDRESS state
        i32.load 28
        i32.const 1
        i32.xor
        i32.store 28
    end_if
    local.get 0
    i32.const 4
    i32.ge_s
    local.get 0
    i32.const 500000
    i32.le_s
    i32.and
    local.get 0
    i32.const 3
    i32.and
    i32.eqz
    i32.and
    if
        local.get 0
        CALL set_count
    end_if
ENDFUNCTION demo_command

// -----------------------------------------------------------------------------
// demo_frame() -> the particles moved: unless paused, the density's fade, then
// one step of the swarm, each group of four adding its shares as it goes; then
// the frame's colours. The physics is in the page's frame (width and height
// below); the fade, the shares' pixels and the colours in the drawn one.
// Locals: 0 the byte offset, 1 the end, 2 a pixel's address; v128 3 the
// attractor's x, 4 its y, 5 k, 6 0.993, 7 900, 8 zero, 9 width - 1,
// 10 height - 1, 11 width, 12 height, 13 x, 14 y, 15 vx, 16 vy, 17 dx (then
// the four pixels' offsets, and in the colour pass the four colours'), 18 dy,
// 19 f (then 255 four times), 24 the drawn width as i32x4, 25 sx four times,
// 27 sy four times; f32 20 the attractor's x, 21 its y (then a particle's
// share of the density, times sx sy); i32 22 the frame count, 23 width, 26
// the density's address.
// -----------------------------------------------------------------------------
FUNCTION demo_frame, () -> (i32)
    .local i32, i32, i32, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, f32, f32, i32, i32, v128, v128, i32, v128
    ADDRESS state
    i32.load 0
    local.set 23
    ADDRESS state
    i32.load 28
    i32.eqz
    if
        ADDRESS state
        ADDRESS state
        i32.load 20
        i32.const 1
        i32.add
        local.tee 22
        i32.store 20
        // The attractor: the pointer, or the figure of eight.
        ADDRESS state
        f32.load 8
        f32.const 0.0
        f32.ge
        if
            ADDRESS state
            f32.load 8
            local.set 20
            ADDRESS state
            f32.load 12
            local.set 21
        else
            local.get 23
            f32.convert_i32_s
            f32.const 0.5
            f32.mul
            local.get 22
            f32.convert_i32_s
            f32.const 0x1.6872bp-7       // 0.011
            f32.mul
            f32.const 0x1.921fb6p0       // cos t = sin(t + pi / 2)
            f32.add
            CALL sin_poly
            local.get 23
            f32.convert_i32_s
            f32.const 0x1.333334p-2      // 0.3
            f32.mul
            f32.mul
            f32.add
            local.set 20
            ADDRESS state
            i32.load 4
            f32.convert_i32_s
            f32.const 0.5
            f32.mul
            local.get 22
            f32.convert_i32_s
            f32.const 0x1.6872bp-6       // 0.022
            f32.mul
            CALL sin_poly
            ADDRESS state
            i32.load 4
            f32.convert_i32_s
            f32.const 0x1.1eb852p-2      // 0.28
            f32.mul
            f32.mul
            f32.add
            local.set 21
        end_if
        local.get 20
        f32x4.splat
        local.set 3
        local.get 21
        f32x4.splat
        local.set 4
        ADDRESS state
        f32.load 60                 // pulled at k (the wheel's); pushed at -1.5 k while
        local.set 20                // the main button is down (-90 at the start's 60)
        ADDRESS state
        i32.load 16
        i32.const 1
        i32.and
        if
            local.get 20
            f32.const -1.5
            f32.mul
            local.set 20
        end_if
        local.get 20
        f32x4.splat
        local.set 5
        f32.const 0x1.fc6a7ep-1      // 0.993
        f32x4.splat
        local.set 6
        f32.const 900.0
        f32x4.splat
        local.set 7
        f32.const 0.0
        f32x4.splat
        local.set 8
        local.get 23
        f32.convert_i32_s
        local.tee 20
        f32.const 1.0
        f32.sub
        f32x4.splat
        local.set 9
        local.get 20
        f32x4.splat
        local.set 11
        ADDRESS state
        i32.load 4
        f32.convert_i32_s
        local.tee 20
        f32.const 1.0
        f32.sub
        f32x4.splat
        local.set 10
        local.get 20
        f32x4.splat
        local.set 12

        // The density fades first, four pixels at a time (the step below adds
        // to it; the fade does not depend on the positions, so its place before
        // the step changes no value).
        f32.const 0x1.8f5c28p-1      // 0.78
        f32x4.splat
        local.set 17
        DENSITY
        local.tee 0
        ADDRESS state
        i32.load 76
        ADDRESS state
        i32.load 80
        i32.mul
        i32.const 2
        i32.shl
        i32.add
        local.set 1
        loop
            local.get 0
            local.get 0
            v128.load 0
            local.get 17
            f32x4.mul
            v128.store 0
            local.get 0
            i32.const 16
            i32.add
            local.tee 0
            local.get 1
            i32.lt_u
            br_if 0
        end_loop
        ADDRESS state
        f32.load 56
        ADDRESS state
        f32.load 92
        f32.mul
        local.set 21                // the density a particle adds (18 at 120,000), times sx sy
        ADDRESS state
        i32.load 76
        i32x4.splat
        local.set 24                // the drawn width, for the four pixels' offsets
        ADDRESS state
        f32.load 84
        f32x4.splat
        local.set 25                // sx
        ADDRESS state
        f32.load 88
        f32x4.splat
        local.set 27                // sy
        DENSITY
        local.set 26

        // The physics, four particles per instruction, over the current count
        // (a multiple of 4, so the loop ends on a whole vector); each group
        // then adds its four shares, in particle order, so the density's sums
        // are the ones a separate pass over the stored positions would make.
        ADDRESS pos_x
        local.set 0
        ADDRESS pos_x
        ADDRESS state
        i32.load 36
        i32.const 2
        i32.shl
        i32.add
        local.set 1
        loop
            local.get 3
            local.get 0
            v128.load 0
            local.tee 13
            f32x4.sub
            local.set 17            // dx
            local.get 4
            local.get 0
            v128.load 2000000
            local.tee 14
            f32x4.sub
            local.set 18            // dy
            local.get 5
            local.get 17
            local.get 17
            f32x4.mul
            local.get 18
            local.get 18
            f32x4.mul
            f32x4.add
            local.get 7
            f32x4.add
            f32x4.div
            local.set 19            // f = k / (dx^2 + dy^2 + 900)
            local.get 0
            v128.load 4000000
            local.get 17
            local.get 19
            f32x4.mul
            f32x4.add
            local.get 6
            f32x4.mul
            local.set 15            // vx = (vx + dx f) 0.993
            local.get 0
            v128.load 6000000
            local.get 18
            local.get 19
            f32x4.mul
            f32x4.add
            local.get 6
            f32x4.mul
            local.set 16            // vy
            local.get 13
            local.get 15
            f32x4.add
            local.set 13            // x += vx
            local.get 14
            local.get 16
            f32x4.add
            local.set 14            // y += vy
            // Off the left or right edge: the velocity turns back, the position is clamped.
            local.get 15
            f32x4.neg
            local.get 15
            local.get 13
            local.get 8
            f32x4.lt
            local.get 13
            local.get 11
            f32x4.ge
            v128.or
            v128.bitselect
            local.set 15
            local.get 16
            f32x4.neg
            local.get 16
            local.get 14
            local.get 8
            f32x4.lt
            local.get 14
            local.get 12
            f32x4.ge
            v128.or
            v128.bitselect
            local.set 16
            local.get 0
            local.get 13
            local.get 8
            f32x4.max
            local.get 9
            f32x4.min
            local.tee 13            // x, clamped: stored, and its pixel below
            v128.store 0
            local.get 0
            local.get 14
            local.get 8
            f32x4.max
            local.get 10
            f32x4.min
            local.tee 14            // y, clamped
            v128.store 2000000
            local.get 0
            local.get 15
            v128.store 4000000
            local.get 0
            local.get 16
            v128.store 6000000
            // The four pixels, trunc(y sy) drawn width + trunc(x sx), in bytes; each
            // takes its share. x and y are clamped to the page's frame, so x sx < drawn
            // width and y sy < drawn height: every pixel is inside the drawn frame.
            local.get 14
            local.get 27
            f32x4.mul
            i32x4.trunc_sat_f32x4_s
            local.get 24
            i32x4.mul
            local.get 13
            local.get 25
            f32x4.mul
            i32x4.trunc_sat_f32x4_s
            i32x4.add
            i32.const 2
            i32x4.shl
            local.set 17
            ADD_SHARE 0
            ADD_SHARE 1
            ADD_SHARE 2
            ADD_SHARE 3
            local.get 0
            i32.const 16
            i32.add
            local.tee 0
            local.get 1
            i32.lt_u
            br_if 0
        end_loop

    end_if

    // The colours: density 0..255 picks one of the 256, four pixels a loop (the
    // width is a multiple of 4): min(density, 255), truncated, times 4.
    f32.const 255.0
    f32x4.splat
    local.set 19
    DENSITY
    local.set 0
    FRAME
    local.set 2
    DENSITY
    ADDRESS state
    i32.load 76
    ADDRESS state
    i32.load 80
    i32.mul
    i32.const 2
    i32.shl
    i32.add
    local.set 1
    loop
        local.get 0
        v128.load 0
        local.get 19
        f32x4.min
        i32x4.trunc_sat_f32x4_u
        i32.const 2
        i32x4.shl
        local.set 17
        COLOUR 0, 0
        COLOUR 1, 4
        COLOUR 2, 8
        COLOUR 3, 12
        local.get 2
        i32.const 16
        i32.add
        local.set 2
        local.get 0
        i32.const 16
        i32.add
        local.tee 0
        local.get 1
        i32.lt_u
        br_if 0
    end_loop
    ADDRESS state
    i32.load 28
    if i32
        i32.const 0
    else
        ADDRESS state
        i32.load 36             // the count, which every step moved
    end_if
ENDFUNCTION demo_frame
