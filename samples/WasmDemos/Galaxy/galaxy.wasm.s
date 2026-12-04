// =============================================================================
// galaxy.wasm.s - the "Galaxy collision" Wasm Demo: two spiral galaxies meet,
// and every body pulls on every other, in WebAssembly written by hand, drawing
// itself into an RGBA frame.
//
// Each galaxy is a heavy core with a disk of stars on circular orbits around
// it (more of them near the middle, thicker further out), the second disk
// tilted against the first; they come together on a near-parabolic orbit.
// Gravity is computed for all pairs, softened (G = 1):
//     a_i = sum over j of m_j (p_j - p_i) / (|p_j - p_i|^2 + 0.0025)^(3/2)
// one body against four others per instruction: the three differences, the
// distance (one f32x4.sqrt) and the factor (one f32x4.div) for four pairs at
// once, four lanes of sums that are added at the end, (0 + 1) + (2 + 3). A
// body's pull on itself is zero (its differences are), so no pair is skipped.
// Then v += a dt and p += v dt (symplectic Euler: orbits keep their energy).
// The work is (8 + stars)^2 pairs a frame: 4.2 million at 2,048 stars.
//
// Drawn as light: each body adds its kind's colour to its pixel in three
// planes of f32 (red, green, blue) that fade by 0.72 a frame, so a moving star
// leaves a short trail; cores and black holes light 3 x 3 pixels. Each plane's
// light, capped at 255, picks the pixel's channel from a table, 255 i / (i + 40)
// (a soft saturation) over the theme's background: added to the dark one,
// taken from white in the light one (where the colours are inks). While
// paused, a frame adds 0.28 (1 - 0.72) of the colour, so a still star's light
// settles at its own colour and the picture keeps its colours (at the full
// colour every frame it would settle at 3.6 times it: near white).
//
// The view turns on its own until you drag (yaw, then pitch, an orthographic
// projection); the wheel zooms; the secondary button drops a black hole where
// you press, on the plane through the middle facing you (up to six, the oldest
// moved first).
//
// Exports (demo.map): demo_init, demo_theme, demo_pointer, demo_wheel,
// demo_command (1: the encounter again, 3: pause or resume, 5, 6, 7: a merger,
// a flyby with the second galaxy turning the other way, a head-on collision,
// and a multiple of 4 from 64 to 4,096: that many stars, starting over) and
// demo_frame, which returns the pairs it computed ((8 + stars)^2, 0 when
// paused) for the page's figures.
// =============================================================================

BSS
.p2align 4
bodies:                 // eleven arrays of 4,104 bodies (8 cores and black holes, then up to
    .skip 180576        // 4,096 stars), each 16,416 bytes after the one before, which the loops'
ENDDATA bodies          // offsets rely on: pos x +0, y +16416, z +32832; vel x +49248,
                        // y +65664, z +82080; mass +98496; acc x +114912, y +131328,
                        // z +147744; kind (i32: 0 galaxy A, 1 galaxy B, 2 core, 3 hole) +164160
.p2align 4
tones:                  // three tables of 256 bytes (red, green, blue): a light level 0..255 to
    .skip 768           // the channel's byte for the theme
ENDDATA tones
.p2align 4
colours:                // the light a body adds, by kind (f32 red, green, blue at +12 kind):
    .skip 96            // galaxy A, galaxy B, a core, a black hole; at +48 the same times 0.28
ENDDATA colours         // (1 - 0.72), what a frame adds while paused: a still star then settles
                        // at its own colour (the sum of 0.28 c 0.72^k is c), not at 3.6 times it,
                        // which the tones show as near white
.p2align 4
state:                  // +0 width, +4 height, +8 stars, +12 bodies (8 + stars), +16 paused,
    .skip 128           // +20 dark, +24 the random state, +28 the encounter (5, 6, 7), +32 yaw,
ENDDATA state           // +36 pitch, +40 zoom (f32 pixels a unit of the page's frame: drawn
                        // times s), +44 turning on its own (i32), +48 the pointer's last x,
                        // +52 its last y (f32), +56 its last buttons, +60 the next black
                        // hole's slot (0..5), +64 the background pixel, +68 the heap (where
                        // the frame and the light live: the memory's end at the first
                        // demo_init), +72 the frame's address, +76 the red light plane's
                        // (green and blue follow, a plane of width x height x 4 bytes apart),
                        // +80 the page's width (demo_init's), +84 s (f32: the frame's width
                        // over the page's), +88 s^2 (f32: what a body's light is drawn times)

// FRAME, LIGHT: the frame's and the red light plane's addresses (layout() sets them).
.macro FRAME
    ADDRESS state
    i32.load 72
.endm
.macro LIGHT
    ADDRESS state
    i32.load 76
.endm

// SPLAT value: an f32x4 of four copies of a constant.
.macro SPLAT value
    f32.const \value
    f32x4.splat
.endm

// HSUM v: leaves the f32 sum of v128 local v's lanes, added (0 + 1) + (2 + 3).
.macro HSUM v
    local.get \v
    f32x4.extract_lane 0
    local.get \v
    f32x4.extract_lane 1
    f32.add
    local.get \v
    f32x4.extract_lane 2
    local.get \v
    f32x4.extract_lane 3
    f32.add
    f32.add
.endm

// -----------------------------------------------------------------------------
// sin_poly(x) -> sin x, to about 2e-4: x is brought into [-pi, pi] (minus the
// nearest multiple of 2 pi), folded into [-pi/2, pi/2] (sin(pi - x) = sin x),
// then x - x^3/3! + x^5/5! - x^7/7!, by Horner's rule on x^2 (as the swarm's).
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

// cos_poly(x) -> cos x = sin(x + pi/2).
LOCAL_FUNCTION cos_poly, (f32) -> (f32)
    local.get 0
    f32.const 0x1.921fb6p0       // pi / 2
    f32.add
    CALL sin_poly
ENDFUNCTION cos_poly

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

// rand01() -> a pseudo-random f32 in [0, 1): the top 24 bits, scaled.
LOCAL_FUNCTION rand01, () -> (f32)
    CALL rng_next
    i32.const 8
    i32.shr_u
    f32.convert_i32_u
    f32.const 0x1p-24
    f32.mul
ENDFUNCTION rand01

// -----------------------------------------------------------------------------
// place_disk(core, first, count, M, mstar, rmin, rmax, incl, node, cx, cz, cvx,
// spin, kind): a galaxy. Its core (slot core) of mass M at (cx, 0, cz), moving
// (cvx, 0, 0); stars first .. first + count - 1 of mass mstar on circular
// orbits from rmin to rmax (r = rmin + (rmax - rmin) u^2: more near the middle),
// the disk a little thicker further out, tilted by incl about x, turned by
// node about y, spinning one way or the other (spin +1 or -1). The circular
// speed holds the star up against the core (softened, as the forces are) and
// the stars inside its radius (their share of the disk's mass, as if at the
// middle): v^2 = r (M r / (r^2 + 0.0025)^(3/2) + mstar count sqrt(f) / r^2),
// f = (r - rmin) / (rmax - rmin).
// Locals: 14 a star's byte offset, 15 the end, 16 r, 17 sin, 18 cos of its
// angle, 19 its height, 20 its speed, 21 x, 22 y, 23 z, 24 ux, 25 uy, 26 uz,
// 27 cos incl, 28 sin incl, 29 cos node, 30 sin node, 31 q, 32 a scratch value.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION place_disk, (i32, i32, i32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32, i32) -> ()
    .local i32, i32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32
    // The core.
    ADDRESS bodies
    local.get 0
    i32.const 2
    i32.shl
    i32.add
    local.tee 14
    local.get 9
    f32.store 0
    local.get 14
    f32.const 0.0
    f32.store 16416
    local.get 14
    local.get 10
    f32.store 32832
    local.get 14
    local.get 11
    f32.store 49248
    local.get 14
    f32.const 0.0
    f32.store 65664
    local.get 14
    f32.const 0.0
    f32.store 82080
    local.get 14
    local.get 3
    f32.store 98496
    local.get 14
    i32.const 2
    i32.store 164160
    // The disk's two turns.
    local.get 7
    CALL cos_poly
    local.set 27
    local.get 7
    CALL sin_poly
    local.set 28
    local.get 8
    CALL cos_poly
    local.set 29
    local.get 8
    CALL sin_poly
    local.set 30
    ADDRESS bodies
    local.get 1
    i32.const 2
    i32.shl
    i32.add
    local.tee 14
    local.get 2
    i32.const 2
    i32.shl
    i32.add
    local.set 15
    loop                        // each star
        // r = rmin + (rmax - rmin) u^2
        local.get 5
        local.get 6
        local.get 5
        f32.sub
        CALL rand01
        local.tee 32
        local.get 32
        f32.mul
        f32.mul
        f32.add
        local.set 16
        // its angle: sin and cos of 2 pi u
        CALL rand01
        f32.const 0x1.921fb6p2       // 2 pi
        f32.mul
        local.tee 32
        CALL sin_poly
        local.set 17
        local.get 32
        CALL cos_poly
        local.set 18
        // its height: ((u + u') - 1) 0.03 (1 + r)
        CALL rand01
        CALL rand01
        f32.add
        f32.const 1.0
        f32.sub
        f32.const 0x1.eb851ep-6      // 0.03
        f32.mul
        f32.const 1.0
        local.get 16
        f32.add
        f32.mul
        local.set 19
        // its speed: sqrt(r (M r / (q sqrt q) + mstar count sqrt(f) / r^2)) spin, q = r^2 + 0.0025
        local.get 16
        local.get 16
        f32.mul
        f32.const 0x1.47ae14p-9      // 0.0025
        f32.add
        local.set 31
        local.get 3
        local.get 16
        f32.mul
        local.get 31
        local.get 31
        f32.sqrt
        f32.mul
        f32.div
        local.get 4
        local.get 2
        f32.convert_i32_s
        f32.mul
        local.get 16
        local.get 5
        f32.sub
        local.get 6
        local.get 5
        f32.sub
        f32.div
        f32.sqrt
        f32.mul
        local.get 16
        local.get 16
        f32.mul
        f32.div
        f32.add
        local.get 16
        f32.mul
        f32.sqrt
        local.get 12
        f32.mul
        local.set 20
        // In the disk's plane (x, z), y up: p = (r cos, h, r sin), u = (-v sin, 0, v cos).
        local.get 16
        local.get 18
        f32.mul
        local.set 21
        local.get 19
        local.set 22
        local.get 16
        local.get 17
        f32.mul
        local.set 23
        local.get 20
        local.get 17
        f32.mul
        f32.neg
        local.set 24
        local.get 20
        local.get 18
        f32.mul
        local.set 26
        // Tilted about x: y' = ci y - si z, z' = si y + ci z; for u (uy = 0): uy' = -si uz, uz' = ci uz.
        local.get 27
        local.get 22
        f32.mul
        local.get 28
        local.get 23
        f32.mul
        f32.sub
        local.get 28
        local.get 22
        f32.mul
        local.get 27
        local.get 23
        f32.mul
        f32.add
        local.set 23
        local.set 22
        local.get 28
        local.get 26
        f32.mul
        f32.neg
        local.set 25
        local.get 27
        local.get 26
        f32.mul
        local.set 26
        // Turned about y: x'' = cn x + sn z', z'' = cn z' - sn x (and the same for u).
        local.get 29
        local.get 21
        f32.mul
        local.get 30
        local.get 23
        f32.mul
        f32.add
        local.get 29
        local.get 23
        f32.mul
        local.get 30
        local.get 21
        f32.mul
        f32.sub
        local.set 23
        local.set 21
        local.get 29
        local.get 24
        f32.mul
        local.get 30
        local.get 26
        f32.mul
        f32.add
        local.get 29
        local.get 26
        f32.mul
        local.get 30
        local.get 24
        f32.mul
        f32.sub
        local.set 26
        local.set 24
        // Stored: moved to the galaxy's place and speed.
        local.get 14
        local.get 9
        local.get 21
        f32.add
        f32.store 0
        local.get 14
        local.get 22
        f32.store 16416
        local.get 14
        local.get 10
        local.get 23
        f32.add
        f32.store 32832
        local.get 14
        local.get 11
        local.get 24
        f32.add
        f32.store 49248
        local.get 14
        local.get 25
        f32.store 65664
        local.get 14
        local.get 26
        f32.store 82080
        local.get 14
        local.get 4
        f32.store 98496
        local.get 14
        local.get 13
        i32.store 164160
        local.get 14
        i32.const 4
        i32.add
        local.tee 14
        local.get 15
        i32.lt_u
        br_if 0
    end_loop
ENDFUNCTION place_disk

// -----------------------------------------------------------------------------
// setup(): the encounter state+28 names, with the stars state+8 holds: 60% in
// galaxy A (mass 1, radii 0.08 to 1.1), the rest in galaxy B (mass 0.6, 0.06 to 0.8,
// tilted 1.05 and turned 0.6), each a multiple of 4. B comes from 4.6 to the
// right and 1.3 aside (a merger), 2.6 aside (a flyby, B turning the other way)
// or straight on (head-on), at 0.92 of the parabolic speed sqrt(2 (1 + 0.6) /
// d); the two move about their barycentre, which stays at the origin. Slots 2
// to 7 (black holes) are emptied, and so is the light.
// Locals: 0 stars of A, 1 of B, 2 the offset across, 3 the speed, 4 B's spin.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION setup, () -> ()
    .local i32, i32, f32, f32, f32
    ADDRESS state
    i32.load 8
    i32.const 3
    i32.mul
    i32.const 20
    i32.div_u
    i32.const 2
    i32.shl                     // A: (3 stars / 20) * 4, a multiple of 4 near 60%
    local.set 0
    ADDRESS state
    i32.load 8
    local.get 0
    i32.sub
    local.set 1
    f32.const 0x1.4cccccp0       // 1.3: the merger's offset across
    local.set 2
    f32.const 1.0
    local.set 4
    ADDRESS state
    i32.load 28
    i32.const 6
    i32.eq
    if
        f32.const 0x1.4cccccp1       // 2.6
        local.set 2
        f32.const -1.0
        local.set 4
    end_if
    ADDRESS state
    i32.load 28
    i32.const 7
    i32.eq
    if
        f32.const 0.0
        local.set 2
    end_if
    // v = 0.92 sqrt(3.2 / sqrt(4.6^2 + offset^2))
    f32.const 0x1.99999ap1       // 3.2
    f32.const 0x1.266666p2       // 4.6
    f32.const 0x1.266666p2
    f32.mul
    local.get 2
    local.get 2
    f32.mul
    f32.add
    f32.sqrt
    f32.div
    f32.sqrt
    f32.const 0x1.d70a3ep-1      // 0.92
    f32.mul
    local.set 3
    ADDRESS bodies
    i32.const 0
    i32.const 180576
    memory.fill 0
    // Galaxy A: core 0, at -0.375 of the offsets (B's share of the mass), moving +0.375 v.
    i32.const 0
    i32.const 8
    local.get 0
    f32.const 1.0
    f32.const 0x1.333334p-3      // 0.15 of mass in stars, shared out
    local.get 0
    f32.convert_i32_s
    f32.div
    f32.const 0x1.47ae14p-4      // rmin 0.08
    f32.const 0x1.19999ap0       // rmax 1.1
    f32.const 0.25               // tilted 0.25
    f32.const 0.0
    f32.const 0x1.266666p2       // -4.6 * 0.375
    f32.const -0.375
    f32.mul
    local.get 2
    f32.const -0.375
    f32.mul
    local.get 3
    f32.const 0.375
    f32.mul
    f32.const 1.0
    i32.const 0
    CALL place_disk
    // Galaxy B: core 1, at +0.625 of the offsets, moving -0.625 v.
    i32.const 1
    local.get 0
    i32.const 8
    i32.add
    local.get 1
    f32.const 0x1.333334p-1      // 0.6
    f32.const 0x1.47ae14p-4      // 0.08 of mass in stars, shared out
    local.get 1
    f32.convert_i32_s
    f32.div
    f32.const 0x1.eb851ep-5      // rmin 0.06
    f32.const 0x1.99999ap-1      // rmax 0.8
    f32.const 0x1.0cccccp0       // tilted 1.05
    f32.const 0x1.333334p-1      // turned 0.6
    f32.const 0x1.266666p2       // 4.6 * 0.625
    f32.const 0.625
    f32.mul
    local.get 2
    f32.const 0.625
    f32.mul
    local.get 3
    f32.const -0.625
    f32.mul
    local.get 4
    i32.const 1
    CALL place_disk
    // Slots 2..7: black holes to come (mass 0 pulls nothing and is not drawn).
    ADDRESS bodies
    i64.const 0x0000000300000003
    i64.store 164168
    ADDRESS bodies
    i64.const 0x0000000300000003
    i64.store 164176
    ADDRESS bodies
    i64.const 0x0000000300000003
    i64.store 164184
    ADDRESS state
    ADDRESS state
    i32.load 8
    i32.const 8
    i32.add
    i32.store 12
    ADDRESS state
    i32.const 0
    i32.store 60
    LIGHT
    i32.const 0
    ADDRESS state
    i32.load 0
    ADDRESS state
    i32.load 4
    i32.mul
    i32.const 12                // three planes of 4 bytes a pixel
    i32.mul
    memory.fill 0
ENDFUNCTION setup

// -----------------------------------------------------------------------------
// accelerations(): every body's acceleration from all of them, into acc x/y/z.
// One body against four per instruction; four lanes of sums, added at the end.
// Locals: 0 body i's address, 1 body j's (four at a time), 2 the end; v128
// 3 4 5 i's x, y, z; 6 7 8 the sums; 9 10 11 dx, dy, dz; 12 r^2 + eps^2;
// 13 m / (r2 sqrt r2); 14 eps^2.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION accelerations, () -> ()
    .local i32, i32, i32, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128
    SPLAT 0x1.47ae14p-9          // 0.0025
    local.set 14
    ADDRESS bodies
    local.tee 0
    ADDRESS state
    i32.load 12
    i32.const 2
    i32.shl
    i32.add
    local.set 2
    loop                        // each body i
        local.get 0
        f32.load 0
        f32x4.splat
        local.set 3
        local.get 0
        f32.load 16416
        f32x4.splat
        local.set 4
        local.get 0
        f32.load 32832
        f32x4.splat
        local.set 5
        v128.const 0, 0, 0, 0
        local.tee 6
        local.tee 7
        local.set 8
        ADDRESS bodies
        local.set 1
        loop                    // four bodies j at a time
            local.get 1
            v128.load 0
            local.get 3
            f32x4.sub
            local.tee 9
            local.get 9
            f32x4.mul
            local.get 1
            v128.load 16416
            local.get 4
            f32x4.sub
            local.tee 10
            local.get 10
            f32x4.mul
            f32x4.add
            local.get 1
            v128.load 32832
            local.get 5
            f32x4.sub
            local.tee 11
            local.get 11
            f32x4.mul
            f32x4.add
            local.get 14
            f32x4.add
            local.set 12        // r^2 + eps^2: ((dx^2 + dy^2) + dz^2) + eps^2
            local.get 1
            v128.load 98496     // m_j / (r2 sqrt r2)
            local.get 12
            local.get 12
            f32x4.sqrt
            f32x4.mul
            f32x4.div
            local.set 13
            local.get 6
            local.get 9
            local.get 13
            f32x4.mul
            f32x4.add
            local.set 6
            local.get 7
            local.get 10
            local.get 13
            f32x4.mul
            f32x4.add
            local.set 7
            local.get 8
            local.get 11
            local.get 13
            f32x4.mul
            f32x4.add
            local.set 8
            local.get 1
            i32.const 16
            i32.add
            local.tee 1
            local.get 2
            i32.lt_u
            br_if 0
        end_loop
        local.get 0
        HSUM 6
        f32.store 114912
        local.get 0
        HSUM 7
        f32.store 131328
        local.get 0
        HSUM 8
        f32.store 147744
        local.get 0
        i32.const 4
        i32.add
        local.tee 0
        local.get 2
        i32.lt_u
        br_if 0
    end_loop
ENDFUNCTION accelerations

// -----------------------------------------------------------------------------
// integrate(): v += a dt, then p += v dt (dt 0.01), four bodies at a time (the
// body count is a multiple of 4).
// Locals: 0 the address, 1 the end; v128 2 dt, 3 the new velocity.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION integrate, () -> ()
    .local i32, i32, v128, v128
    SPLAT 0x1.47ae14p-7          // 0.01
    local.set 2
    ADDRESS bodies
    local.tee 0
    ADDRESS state
    i32.load 12
    i32.const 2
    i32.shl
    i32.add
    local.set 1
    loop
        local.get 0
        local.get 0
        v128.load 49248
        local.get 0
        v128.load 114912
        local.get 2
        f32x4.mul
        f32x4.add
        local.tee 3
        v128.store 49248
        local.get 0
        local.get 0
        v128.load 0
        local.get 3
        local.get 2
        f32x4.mul
        f32x4.add
        v128.store 0
        local.get 0
        local.get 0
        v128.load 65664
        local.get 0
        v128.load 131328
        local.get 2
        f32x4.mul
        f32x4.add
        local.tee 3
        v128.store 65664
        local.get 0
        local.get 0
        v128.load 16416
        local.get 3
        local.get 2
        f32x4.mul
        f32x4.add
        v128.store 16416
        local.get 0
        local.get 0
        v128.load 82080
        local.get 0
        v128.load 147744
        local.get 2
        f32x4.mul
        f32x4.add
        local.tee 3
        v128.store 82080
        local.get 0
        local.get 0
        v128.load 32832
        local.get 3
        local.get 2
        f32x4.mul
        f32x4.add
        v128.store 32832
        local.get 0
        i32.const 16
        i32.add
        local.tee 0
        local.get 1
        i32.lt_u
        br_if 0
    end_loop
ENDFUNCTION integrate

// -----------------------------------------------------------------------------
// build_tones(dark): the three tables, level i to 255 i / (i + 40) rounded to
// nearest (f32): added to the dark background #15191c; or, on white, 255 minus
// it. And the colours each kind adds: light in the dark theme
// (amber, mint, white cores, violet holes), inks in the light one; then the
// paused set, each times 0.28.
// Locals: 1 i, 2 the curve's value, 3 a table entry's address.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION build_tones, (i32) -> ()
    .local i32, i32, i32
    i32.const 0
    local.set 1
    loop
        local.get 1
        f32.convert_i32_s
        f32.const 255.0
        f32.mul
        local.get 1
        f32.convert_i32_s
        f32.const 40.0
        f32.add
        f32.div
        f32.nearest
        i32.trunc_sat_f32_s
        local.set 2
        ADDRESS tones
        local.get 1
        i32.add
        local.set 3
        local.get 0
        if
            // Red 21 + c, green 25 + c, blue 28 + c: no cap needed, since the curve's largest
            // value is round(255 * 255 / 295) = 220 and 220 + 28 = 248.
            local.get 3
            local.get 2
            i32.const 21
            i32.add
            i32.store8 0
            local.get 3
            local.get 2
            i32.const 25
            i32.add
            i32.store8 256
            local.get 3
            local.get 2
            i32.const 28
            i32.add
            i32.store8 512
        else
            local.get 3         // white, less the ink: 255 - c in every channel
            i32.const 255
            local.get 2
            i32.sub
            i32.store8 0
            local.get 3
            i32.const 255
            local.get 2
            i32.sub
            i32.store8 256
            local.get 3
            i32.const 255
            local.get 2
            i32.sub
            i32.store8 512
        end_if
        local.get 1
        i32.const 1
        i32.add
        local.tee 1
        i32.const 256
        i32.lt_s
        br_if 0
    end_loop
    // The background pixel (level 0 in all three), which render stores four at a time.
    ADDRESS state
    ADDRESS tones
    i32.load8_u 0
    ADDRESS tones
    i32.load8_u 256
    i32.const 8
    i32.shl
    i32.or
    ADDRESS tones
    i32.load8_u 512
    i32.const 16
    i32.shl
    i32.or
    i32.const 0xFF000000
    i32.or
    i32.store 64
    local.get 0
    if
        ADDRESS colours
        v128.const 150.0, 104.0, 48.0, 44.0         // A amber, B mint (r, g, b) ...
        v128.store 0
        ADDRESS colours
        v128.const 130.0, 118.0, 255.0, 255.0       // ... B, then the cores white ...
        v128.store 16
        ADDRESS colours
        v128.const 255.0, 200.0, 90.0, 255.0        // ... and the holes violet
        v128.store 32
    else
        ADDRESS colours
        v128.const 24.0, 62.0, 130.0, 130.0         // the inks that leave amber, teal ...
        v128.store 0
        ADDRESS colours
        v128.const 60.0, 64.0, 200.0, 200.0         // ... dark grey cores ...
        v128.store 16
        ADDRESS colours
        v128.const 200.0, 90.0, 200.0, 60.0         // ... and violet holes, on white
        v128.store 32
    end_if
    // The paused set: every colour times 0.28 (see colours), twelve f32 in three instructions.
    ADDRESS colours
    ADDRESS colours
    v128.load 0
    SPLAT 0x1.1eb852p-2          // 0.28
    f32x4.mul
    v128.store 48
    ADDRESS colours
    ADDRESS colours
    v128.load 16
    SPLAT 0x1.1eb852p-2
    f32x4.mul
    v128.store 64
    ADDRESS colours
    ADDRESS colours
    v128.load 32
    SPLAT 0x1.1eb852p-2
    f32x4.mul
    v128.store 80
ENDFUNCTION build_tones

// -----------------------------------------------------------------------------
// render(): the light fades by 0.72; each body with mass adds its kind's colour
// (0.28 of it while paused, from the colours' paused set) at its place in the
// view (yaw about y, then pitch about x, orthographic, zoom pixels a unit, the
// origin in the middle; cores and holes 3 x 3 pixels); then each pixel's three
// levels (capped at 255) pick its bytes from the tables.
// Locals: 0 an address, 1 the end, 2 the body's address, 3 the bodies' end,
// 4 x, 5 y (pixels), 6 the splat's radius, 7 dy, 8 dx, 9 a pixel offset,
// 10 the colour's address, 11 width, 12 height; f32 13 cos yaw, 14 sin yaw,
// 15 cos pitch, 16 sin pitch, 17 x1, 18 z1, 19 zoom (times s); v128 20 the
// fade; i32 21 a plane's bytes (green is red + it, blue red + twice it), 22 a
// green or blue pixel's address, 23 the red plane's address; f32 24 what a
// body's light is drawn times (s^2).
// -----------------------------------------------------------------------------
LOCAL_FUNCTION render, () -> ()
    .local i32, i32, i32, i32, i32, i32, i32, i32, i32, i32, i32, i32, i32, f32, f32, f32, f32, f32, f32, f32, v128, i32, i32, i32, f32
    ADDRESS state
    i32.load 0
    local.set 11
    ADDRESS state
    i32.load 4
    local.set 12
    local.get 11
    local.get 12
    i32.mul
    i32.const 2
    i32.shl
    local.set 21
    LIGHT
    local.set 23
    ADDRESS state
    f32.load 88
    local.set 24
    // The fade, four pixels per instruction in each plane.
    SPLAT 0x1.70a3d8p-1          // 0.72
    local.set 20
    local.get 23
    local.tee 0
    local.get 11
    local.get 12
    i32.mul
    i32.const 2
    i32.shl
    i32.add
    local.set 1
    loop
        local.get 0
        local.get 0
        v128.load 0
        local.get 20
        f32x4.mul
        v128.store 0
        local.get 0
        local.get 21
        i32.add
        local.tee 22            // the green plane's four pixels
        local.get 22
        v128.load 0
        local.get 20
        f32x4.mul
        v128.store 0
        local.get 22
        local.get 21
        i32.add
        local.tee 22            // the blue plane's
        local.get 22
        v128.load 0
        local.get 20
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
    // The view's turns.
    ADDRESS state
    f32.load 32
    CALL cos_poly
    local.set 13
    ADDRESS state
    f32.load 32
    CALL sin_poly
    local.set 14
    ADDRESS state
    f32.load 36
    CALL cos_poly
    local.set 15
    ADDRESS state
    f32.load 36
    CALL sin_poly
    local.set 16
    ADDRESS state
    f32.load 40
    ADDRESS state
    f32.load 84
    f32.mul                     // the page's zoom times s: the same view on any frame
    local.set 19
    // Each body: x1 = cy x + sy z, z1 = cy z - sy x, y2 = cp y - sp z1.
    ADDRESS bodies
    local.tee 2
    ADDRESS state
    i32.load 12
    i32.const 2
    i32.shl
    i32.add
    local.set 3
    loop
        local.get 2
        f32.load 98496
        f32.const 0.0
        f32.gt
        if
            local.get 13
            local.get 2
            f32.load 0
            f32.mul
            local.get 14
            local.get 2
            f32.load 32832
            f32.mul
            f32.add
            local.set 17
            local.get 13
            local.get 2
            f32.load 32832
            f32.mul
            local.get 14
            local.get 2
            f32.load 0
            f32.mul
            f32.sub
            local.set 18
            local.get 11        // x = trunc(w / 2 + zoom x1)
            f32.convert_i32_s
            f32.const 0.5
            f32.mul
            local.get 19
            local.get 17
            f32.mul
            f32.add
            i32.trunc_sat_f32_s
            local.set 4
            local.get 12        // y = trunc(h / 2 - zoom (cp y - sp z1))
            f32.convert_i32_s
            f32.const 0.5
            f32.mul
            local.get 19
            local.get 15
            local.get 2
            f32.load 16416
            f32.mul
            local.get 16
            local.get 18
            f32.mul
            f32.sub
            f32.mul
            f32.sub
            i32.trunc_sat_f32_s
            local.set 5
            ADDRESS colours     // its kind's colour; the paused set (48 bytes on) while paused
            local.get 2
            i32.load 164160
            i32.const 12
            i32.mul
            i32.add
            ADDRESS state
            i32.load 16
            i32.const 48
            i32.mul
            i32.add
            local.set 10
            local.get 2         // cores and holes: radius 1 (3 x 3), stars: 0
            i32.load 164160
            i32.const 2
            i32.ge_s
            local.set 6
            i32.const 0
            local.get 6
            i32.sub
            local.set 7
            loop                // dy from -radius to radius
                i32.const 0
                local.get 6
                i32.sub
                local.set 8
                loop            // dx likewise
                    local.get 4
                    local.get 8
                    i32.add
                    local.tee 9
                    local.get 11
                    i32.lt_u    // 0 <= x + dx < width (unsigned: a negative is huge)
                    local.get 5
                    local.get 7
                    i32.add
                    local.get 12
                    i32.lt_u
                    i32.and
                    if
                        local.get 5
                        local.get 7
                        i32.add
                        local.get 11
                        i32.mul
                        local.get 9
                        i32.add
                        i32.const 2
                        i32.shl
                        local.get 23
                        i32.add
                        local.tee 9
                        local.get 9
                        f32.load 0
                        local.get 10
                        f32.load 0
                        local.get 24
                        f32.mul         // the light times s^2 (1 at the page's size)
                        f32.add
                        f32.store 0
                        local.get 9
                        local.get 21
                        i32.add
                        local.tee 22    // the green plane's pixel
                        local.get 22
                        f32.load 0
                        local.get 10
                        f32.load 4
                        local.get 24
                        f32.mul
                        f32.add
                        f32.store 0
                        local.get 22
                        local.get 21
                        i32.add
                        local.tee 22    // the blue plane's
                        local.get 22
                        f32.load 0
                        local.get 10
                        f32.load 8
                        local.get 24
                        f32.mul
                        f32.add
                        f32.store 0
                    end_if
                    local.get 8
                    i32.const 1
                    i32.add
                    local.tee 8
                    local.get 6
                    i32.le_s
                    br_if 0
                end_loop
                local.get 7
                i32.const 1
                i32.add
                local.tee 7
                local.get 6
                i32.le_s
                br_if 0
            end_loop
        end_if
        local.get 2
        i32.const 4
        i32.add
        local.tee 2
        local.get 3
        i32.lt_u
        br_if 0
    end_loop
    // The tones, four pixels at a time. Where all three planes are below 1 in all
    // four (most of space), the four are the background, one store; otherwise each
    // pixel's levels, capped at 255, pick its bytes from the tables (the same
    // bytes the background gets for levels below 1).
    SPLAT 1.0
    local.set 20
    local.get 23
    local.set 0
    FRAME
    local.set 2
    loop
        local.get 0
        v128.load 0
        local.get 0
        local.get 21
        i32.add
        v128.load 0             // green
        f32x4.max
        local.get 0
        local.get 21
        i32.const 1
        i32.shl
        i32.add
        v128.load 0             // blue
        f32x4.max
        local.get 20
        f32x4.lt
        i32x4.all_true
        if
            local.get 2
            ADDRESS state
            i32.load 64
            i32x4.splat
            v128.store 0
        else
            i32.const 0
            local.set 9
            loop                // the four pixels, local 9 their byte offset
                local.get 2
                local.get 9
                i32.add
                ADDRESS tones
                local.get 0
                local.get 9
                i32.add
                f32.load 0
                f32.const 255.0
                f32.min
                i32.trunc_sat_f32_u
                i32.add
                i32.load8_u 0
                ADDRESS tones
                local.get 0
                local.get 9
                i32.add
                local.get 21
                i32.add
                f32.load 0              // green
                f32.const 255.0
                f32.min
                i32.trunc_sat_f32_u
                i32.add
                i32.load8_u 256
                i32.const 8
                i32.shl
                i32.or
                ADDRESS tones
                local.get 0
                local.get 9
                i32.add
                local.get 21
                i32.const 1
                i32.shl
                i32.add
                f32.load 0              // blue
                f32.const 255.0
                f32.min
                i32.trunc_sat_f32_u
                i32.add
                i32.load8_u 512
                i32.const 16
                i32.shl
                i32.or
                i32.const 0xFF000000
                i32.or
                i32.store 0
                local.get 9
                i32.const 4
                i32.add
                local.tee 9
                i32.const 16
                i32.lt_u
                br_if 0
            end_loop
        end_if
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
ENDFUNCTION render

// -----------------------------------------------------------------------------
// drop_hole(x, y): a black hole of mass 0.5 at rest where the pointer is, on
// the plane through the origin facing the viewer: the view's turns undone,
// py = cp y2, z1 = -sp y2, px = cy x1 - sy z1, pz = sy x1 + cy z1, with x1 and
// y2 the pointer's offset from the middle in units. Slots 2..7 in turn.
// Locals: 2 the slot's address; f32 3 x1, 4 y2, 5 z1, 6 cy, 7 sy, 8 cp, 9 sp.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION drop_hole, (f32, f32) -> ()
    .local i32, f32, f32, f32, f32, f32, f32, f32
    ADDRESS state
    f32.load 32
    CALL cos_poly
    local.set 6
    ADDRESS state
    f32.load 32
    CALL sin_poly
    local.set 7
    ADDRESS state
    f32.load 36
    CALL cos_poly
    local.set 8
    ADDRESS state
    f32.load 36
    CALL sin_poly
    local.set 9
    local.get 0
    ADDRESS state
    i32.load 0
    f32.convert_i32_s
    f32.const 0.5
    f32.mul
    f32.sub
    ADDRESS state
    f32.load 40
    ADDRESS state
    f32.load 84
    f32.mul
    f32.div
    local.set 3
    ADDRESS state
    i32.load 4
    f32.convert_i32_s
    f32.const 0.5
    f32.mul
    local.get 1
    f32.sub
    ADDRESS state
    f32.load 40
    ADDRESS state
    f32.load 84
    f32.mul
    f32.div
    local.set 4
    local.get 9
    local.get 4
    f32.mul
    f32.neg
    local.set 5
    ADDRESS bodies
    ADDRESS state
    i32.load 60
    i32.const 2
    i32.add
    i32.const 2
    i32.shl
    i32.add
    local.tee 2
    local.get 6
    local.get 3
    f32.mul
    local.get 7
    local.get 5
    f32.mul
    f32.sub
    f32.store 0
    local.get 2
    local.get 8
    local.get 4
    f32.mul
    f32.store 16416
    local.get 2
    local.get 7
    local.get 3
    f32.mul
    local.get 6
    local.get 5
    f32.mul
    f32.add
    f32.store 32832
    local.get 2
    f32.const 0.0
    f32.store 49248
    local.get 2
    f32.const 0.0
    f32.store 65664
    local.get 2
    f32.const 0.0
    f32.store 82080
    local.get 2
    f32.const 0.5
    f32.store 98496
    ADDRESS state
    ADDRESS state
    i32.load 60
    i32.const 1
    i32.add
    i32.const 6
    i32.rem_u
    i32.store 60
ENDFUNCTION drop_hole

// -----------------------------------------------------------------------------
// fits(width, height) -> 1 for a size the module draws: a width that is a
// multiple of 4 (the fade goes four pixels at a time) from 4 to 3840, a height
// from 1 to 2160.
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
// layout(width, height) -> 1 when the frame and the three light planes fit in
// memory, 0 when the memory cannot grow to them (nothing is changed then). They
// live from the heap (+68): the memory's size at the first call, past every
// static byte; the frame, then red, green and blue, each width x height x 4
// bytes. The memory grows, whole 64 KiB pages, only when this size needs more
// than it has (it never shrinks). Sets the width, the height and the two
// addresses, and clears all four. Locals: 2 one buffer's bytes, 3 their end.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION layout, (i32, i32) -> (i32)
    .local i32, i32
    ADDRESS state
    i32.load 68
    i32.eqz
    if                          // the first call: the heap starts where the memory ends
        ADDRESS state
        memory.size 0
        i32.const 16
        i32.shl
        i32.store 68
    end_if
    local.get 0
    local.get 1
    i32.mul
    i32.const 2
    i32.shl
    local.tee 2
    i32.const 2
    i32.shl                     // four buffers
    ADDRESS state
    i32.load 68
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
    i32.store 0
    ADDRESS state
    local.get 1
    i32.store 4
    ADDRESS state
    ADDRESS state
    i32.load 68
    i32.store 72
    ADDRESS state
    ADDRESS state
    i32.load 68
    local.get 2
    i32.add
    i32.store 76
    FRAME
    i32.const 0
    local.get 2
    i32.const 2
    i32.shl
    memory.fill 0
    i32.const 1
ENDFUNCTION layout

// scales(): s, the frame's width over the page's (+84), and s^2 (+88). Exactly
// 1 at the page's size.
LOCAL_FUNCTION scales, () -> ()
    ADDRESS state
    ADDRESS state
    i32.load 0
    f32.convert_i32_s
    ADDRESS state
    i32.load 80
    f32.convert_i32_s
    f32.div
    f32.store 84
    ADDRESS state
    ADDRESS state
    f32.load 84
    ADDRESS state
    f32.load 84
    f32.mul
    f32.store 88
ENDFUNCTION scales

// -----------------------------------------------------------------------------
// demo_init(width, height) -> the frame's address, or 0 when the module does
// not draw that size (fits) or the memory cannot hold it. 2,048 stars (the page's Stars choice, sent once
// at its start, then makes them 3,072), the merger, the light theme; the zoom
// is 112 pixels a unit at 960 pixels wide, in proportion to the width.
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
    i32.store 80                // the page's width
    ADDRESS state
    local.get 0
    i32.store 0
    ADDRESS state
    local.get 1
    i32.store 4
    ADDRESS state
    i32.const 2048
    i32.store 8
    ADDRESS state
    i32.const 0
    i32.store 16
    ADDRESS state
    i32.const 0x2545F491
    i32.store 24
    ADDRESS state
    i32.const 5
    i32.store 28
    ADDRESS state
    f32.const 0x1.666666p-2      // yaw 0.35
    f32.store 32
    ADDRESS state
    f32.const 0.75               // pitch
    f32.store 36
    ADDRESS state
    local.get 0
    f32.convert_i32_s
    f32.const 0x1.dddddep-4      // 112 / 960
    f32.mul
    f32.store 40
    ADDRESS state
    i32.const 1
    i32.store 44
    ADDRESS state
    i32.const 0
    i32.store 56
    CALL setup
    ADDRESS state
    i32.const 0
    i32.store 20
    i32.const 0
    CALL build_tones
    CALL scales                 // the page's size: 1 and 1
    FRAME
ENDFUNCTION demo_init

// -----------------------------------------------------------------------------
// demo_resize(width, height) -> the frame's address at the new size (full
// screen at the screen's own pixels, or back to the page's), or 0 when the
// module does not draw that size or the memory cannot hold it (the old size
// stays). The bodies, the view and the zoom stay (the zoom is drawn times s);
// the light starts dark at the new size (the trails rebuild in a few frames).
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

// demo_theme(dark): the tables and colours, light (0) or dark (1).
FUNCTION demo_theme, (i32) -> ()
    ADDRESS state
    local.get 0
    i32.store 20
    local.get 0
    CALL build_tones
ENDFUNCTION demo_theme

// -----------------------------------------------------------------------------
// demo_pointer(x, y, buttons): a drag with the main button turns the view
// (0.01 radian a pixel; the pitch kept within 1.5 of level) and stops it
// turning on its own; pressing the secondary button drops a black hole.
// -----------------------------------------------------------------------------
FUNCTION demo_pointer, (f32, f32, i32) -> ()
    local.get 2
    ADDRESS state
    i32.load 56
    i32.and
    i32.const 1
    i32.and
    if                          // the main button was down and still is: a drag
        ADDRESS state
        ADDRESS state
        f32.load 32
        local.get 0
        ADDRESS state
        f32.load 48
        f32.sub
        f32.const 0x1.47ae14p-7      // 0.01
        f32.mul
        ADDRESS state
        f32.load 84
        f32.div                      // a pixel of the page's frame (s: 1 there)
        f32.add
        f32.store 32
        ADDRESS state
        ADDRESS state
        f32.load 36
        local.get 1
        ADDRESS state
        f32.load 52
        f32.sub
        f32.const 0x1.47ae14p-7
        f32.mul
        ADDRESS state
        f32.load 84
        f32.div
        f32.add
        f32.const 1.5
        f32.min
        f32.const -1.5
        f32.max
        f32.store 36
        ADDRESS state
        i32.const 0
        i32.store 44
    end_if
    local.get 2                 // bit 1 (the secondary button) as 0 or 1, so the and below
    i32.const 1                 // compares like with like
    i32.shr_u
    i32.const 1
    i32.and
    ADDRESS state
    i32.load 56
    i32.const 2
    i32.and
    i32.eqz
    i32.and
    if                          // the secondary button just went down
        local.get 0
        local.get 1
        CALL drop_hole
    end_if
    ADDRESS state
    local.get 0
    f32.store 48
    ADDRESS state
    local.get 1
    f32.store 52
    ADDRESS state
    local.get 2
    i32.store 56
ENDFUNCTION demo_pointer

// demo_wheel(x, y, delta): towards you (delta < 0) zooms in 1.12 times, away out;
// the zoom stays within 30 to 700 pixels a unit.
FUNCTION demo_wheel, (f32, f32, f32) -> ()
    ADDRESS state
    ADDRESS state
    f32.load 40
    local.get 2
    f32.const 0.0
    f32.lt
    if f32
        f32.const 0x1.1eb852p0       // 1.12
    else
        f32.const 0x1.c92492p-1      // 1 / 1.12
    end_if
    f32.mul
    f32.const 700.0
    f32.min
    f32.const 30.0
    f32.max
    f32.store 40
ENDFUNCTION demo_wheel

// -----------------------------------------------------------------------------
// demo_command(command): 1 the encounter again, 3 pause or resume, 5 / 6 / 7 a
// merger / a flyby / head-on, and a multiple of 4 from 64 to 4,096 that many
// stars (both start over). Anything else is ignored.
// -----------------------------------------------------------------------------
FUNCTION demo_command, (i32) -> ()
    local.get 0
    i32.const 1
    i32.eq
    if
        CALL setup
    end_if
    local.get 0
    i32.const 3
    i32.eq
    if
        ADDRESS state
        ADDRESS state
        i32.load 16
        i32.const 1
        i32.xor
        i32.store 16
    end_if
    local.get 0
    i32.const 5
    i32.ge_s
    local.get 0
    i32.const 7
    i32.le_s
    i32.and
    if
        ADDRESS state
        local.get 0
        i32.store 28
        CALL setup
    end_if
    local.get 0
    i32.const 64
    i32.ge_s
    local.get 0
    i32.const 4096
    i32.le_s
    i32.and
    local.get 0
    i32.const 3
    i32.and
    i32.eqz
    i32.and
    if
        ADDRESS state
        local.get 0
        i32.store 8
        CALL setup
    end_if
ENDFUNCTION demo_command

// demo_frame() -> the pairs computed: one step (unless paused), the view's own
// turn (until a drag), one drawn frame.
FUNCTION demo_frame, () -> (i32)
    ADDRESS state
    i32.load 16
    i32.eqz
    if
        CALL accelerations
        CALL integrate
    end_if
    ADDRESS state
    i32.load 44
    if
        ADDRESS state
        ADDRESS state
        f32.load 32
        f32.const 0x1.0624dep-9      // 0.002
        f32.add
        f32.store 32
    end_if
    CALL render
    ADDRESS state
    i32.load 16
    if i32
        i32.const 0
    else
        ADDRESS state
        i32.load 12
        ADDRESS state
        i32.load 12
        i32.mul
    end_if
ENDFUNCTION demo_frame
