// =============================================================================
// fluid.wasm.s - the "Fluid you stir" Wasm Demo: Jos Stam's stable fluids on
// a grid of 480 x 270 cells, stirred by the pointer and carrying coloured dye,
// in WebAssembly written by hand, drawing itself into a 960 x 540 RGBA frame.
//
// Each frame (time in frames, distances in cells):
//   - the pointer's stroke: along its path since the last frame, soft splats
//     (weight w = (1 - d^2 / r^2)^2 within the brush's r) pull the velocity
//     toward the stroke's (u += w (stroke - u)) and pour dye (+= w colour);
//     left alone for two seconds, the fluid stirs itself with random bursts;
//   - viscosity, when chosen: Stam's implicit diffusion of the velocity, x =
//     (x0 + a (sum of the four neighbours)) / (1 + 4a), by Jacobi sweeps;
//   - vorticity confinement: the curl, ((v right - v left) - (u below - u
//     above)) / 2, and a push along the gradient of |curl|, turned a quarter,
//     which feeds the swirls the grid's coarseness would smear out;
//   - the projection: the divergence ((u right - u left) + (v below - v
//     above)) / 2; the pressure, last frame's kept at 0.8 as a head start,
//     then 30 Jacobi sweeps p = ((p left + p right) + (p above + p below) -
//     div) / 4, the walls copying their neighbours; its gradient taken from the
//     velocity, which leaves it (nearly) free of divergence;
//   - the carrying (semi-Lagrangian): each cell traced back along its velocity
//     and the velocity and dye sampled there bilinearly, the velocity kept at
//     0.999 and the dye at 0.995 a frame.
// The stencil passes go four cells per f32x4 instruction. The carrying traces
// four cells at once too, then gathers each one's samples: u and v together
// (two 64-bit loads per row of the sample: u's pair and v's pair in one
// f32x4), and the dye's three channels as one f32x4 (a cell's dye is r, g, b,
// 0).
//
// A fan, when the page puts one out: its jet pulls the fluid in front of it
// toward the way it faces, every frame; the main button on its knob turns it,
// on its housing moves it, and the wheel over it sets its power (1 to 9). The
// module draws it over the fluid: a housing, four curved blades turning with
// its power, a hub, and the knob on a stem in front.
//
// Drawn by the module: every cell's dye mapped once for the theme (dark: the
// dye added to the background; light: the dye's colour with its strongest
// channel lifted to white, as ink thins on paper; on both, heavy dye scaled
// back to a strongest channel of 255, so it keeps its hue), then the frame at
// twice the grid: even pixels are cells, odd ones halfway between two (rows
// alike), packed four pixels per store.
//
// Exports (demo.map): demo_init (960 x 540 only), demo_theme, demo_pointer,
// demo_wheel, demo_command (1: clear, 3: pause or resume, 10 / 11 / 12: no
// curl / swirly / wild, 20 / 21 / 22: rainbow / two inks / fire and ice, 30 /
// 31 / 32: water / syrup / honey, 40: the fan out or away, 41 / 42: its power
// down / up) and demo_frame, which returns the cell
// updates (129,600 cells times its passes over them, 0 when paused) for the
// page's figures.
// =============================================================================

BSS
.p2align 4
fields:                 // a 2,048-byte guard, then eight fields of 484 x 272 f32: 480 x 270 cells,
    .skip 4214784       // a ring of walls round them, and two columns of padding so every row is
ENDDATA fields          // 1,936 bytes (a multiple of 16). Each field is 526,592 bytes: u +2048, v
                        // +528640, u2 +1055232, v2 +1581824 (the carried velocity, and the
                        // diffusion's start), p +2108416, p2 +2635008 (the sweeps' other half),
                        // div +3161600, curl +3688192. The guard puts every field 2,048 bytes
                        // or more after the label, so a cell's neighbours above (-1,936) and to
                        // the left (-4) are always non-negative offsets from the cell's address
                        // (wasm offsets cannot be negative). Cell (i, j) is at j x 1936 + i x 4.
.p2align 4
dye:                    // the dye, 16 bytes a cell (r, g, b, 0 as f32), on the same grid of 484 x
    .skip 4212736       // 272: rows of 7,744 bytes; the dye +0, the carried dye +2106368. A cell's
ENDDATA dye             // dye is at four times its offset in a field. Its walls stay 0.
.p2align 4
mapped:                 // this frame's colour of every cell (f32 r, g, b, a), mapped for the theme,
    .skip 2106368       // on the dye's grid; column 481 and row 271 repeat 480 and 270, so the
ENDDATA mapped          // last pixels, halfway to them, are the edge cells' own
.p2align 4
blend:                  // an odd frame row's colours, per grid column: halfway between two rows of
    .skip 7744          // mapped
ENDDATA blend
.p2align 4
frame:                  // RGBA, 960 x 540, row by row
    .skip 2073600
ENDDATA frame
.p2align 4
state:                  // +0 frames, +4 paused, +8 the curl's strength (f32), +12 the brush's
    .skip 192           // radius (cells, f32), +16 the pointer's x, +20 y (frame pixels, f32),
ENDDATA state           // +24 its buttons, +28 x, +32 y where the last frame left it, +36 frames
                        // without a button, +40 the random state, +44 the viscosity a (f32), +48
                        // its sweeps (even; 0: none), +52 1 / (1 + 4a), +56 the colours (0
                        // rainbow, 1 two inks, 2 fire and ice); f32x4 each: +64 K, what the
                        // strongest channel lifts (1 on paper, 0 on the dark), +80 B, the
                        // background (and alpha 255), +96 the strongest channel's ceiling
                        // (255), +112 the main button's dye, +128 the secondary button's
                        // (already times the pour); the fan: +144 out (1) or not, +148 x,
                        // +152 y (grid, f32), +156 +160 the way it faces (a unit vector),
                        // +164 its power (1..9), +168 its blades' turn (radians, f32), +172
                        // the drag (0 a stroke, 1 moving the fan, 2 turning it), +176 +180
                        // where it was grabbed (the fan less the pointer, grid), +184 its
                        // colour, +188 its knob's (RGBA words)

// SPLAT value: an f32x4 of four copies of a constant.
.macro SPLAT value
    f32.const \value
    f32x4.splat
.endm

// CARRY at, broadcast: one cell of advect's group of four: its sample's
// address from lane at of the offsets (local 7); this lane's fx and fy
// broadcast (broadcast: the shuffle's 16 byte indices, the lane's 4 bytes four
// times); u and v sampled together, (u00, u10, v00, v10) and (u01, u11, v01,
// v11) from two 64-bit loads each, blended down by fy, then the left pair
// (u0, v0) and the right (u1, v1) blended across by fx, times 0.999, into u2
// and v2; the dye blended down, then across, times 0.995, into the carried
// dye. uo, vo, do: this cell's offsets from the group's first (4 at, 4 at, 16
// at), already added to u2's, v2's and the carried dye's.
.macro CARRY at, uo, vo, do, b0, b1, b2, b3
    local.get 7
    i32x4.extract_lane \at
    local.tee 8
    i32.const 2
    i32.shl
    ADDRESS dye
    i32.add
    local.set 9                 // the sample's dye
    ADDRESS fields
    local.get 8
    i32.add
    local.set 8                 // the sample's address in the fields
    local.get 5
    local.get 5
    i8x16.shuffle \b0, \b1, \b2, \b3, \b0, \b1, \b2, \b3, \b0, \b1, \b2, \b3, \b0, \b1, \b2, \b3
    local.set 11                // fx, four times
    local.get 6
    local.get 6
    i8x16.shuffle \b0, \b1, \b2, \b3, \b0, \b1, \b2, \b3, \b0, \b1, \b2, \b3, \b0, \b1, \b2, \b3
    local.set 12                // fy, four times
    local.get 8
    local.get 8
    v128.load64_zero 2048       // u00, u10
    v128.load64_lane 528640, 1  // v00, v10
    local.tee 13
    local.get 12
    local.get 8
    local.get 8
    v128.load64_zero 3984       // u01, u11 (a row down)
    v128.load64_lane 530576, 1  // v01, v11
    local.get 13
    f32x4.sub
    f32x4.mul
    f32x4.add                   // (u0, u1, v0, v1): blended down
    local.tee 13
    local.get 13
    i8x16.shuffle 0, 1, 2, 3, 8, 9, 10, 11, 0, 1, 2, 3, 8, 9, 10, 11
    local.tee 14                // (u0, v0, u0, v0): the left
    local.get 11
    local.get 13
    local.get 13
    i8x16.shuffle 4, 5, 6, 7, 12, 13, 14, 15, 4, 5, 6, 7, 12, 13, 14, 15
    local.get 14                // (u1, v1, ...): the right
    f32x4.sub
    f32x4.mul
    f32x4.add                   // (u, v, u, v): blended across
    SPLAT 0x1.ff7ceep-1          // 0.999
    f32x4.mul
    local.set 13
    local.get 0
    local.get 13
    f32x4.extract_lane 0
    f32.store \uo
    local.get 0
    local.get 13
    f32x4.extract_lane 1
    f32.store \vo
    local.get 10                // the dye: left = d00 + fy (d01 - d00), right alike, then across
    local.get 9
    v128.load 0
    local.get 12
    local.get 9
    v128.load 7744
    local.get 9
    v128.load 0
    f32x4.sub
    f32x4.mul
    f32x4.add
    local.tee 13
    local.get 11
    local.get 9
    v128.load 16
    local.get 12
    local.get 9
    v128.load 7760
    local.get 9
    v128.load 16
    f32x4.sub
    f32x4.mul
    f32x4.add
    local.get 13
    f32x4.sub
    f32x4.mul
    f32x4.add
    SPLAT 0x1.fd70a4p-1          // 0.995
    f32x4.mul
    v128.store \do
.endm

// -----------------------------------------------------------------------------
// sin_poly(x) -> sin x, to about 2e-4 (as the swarm's, the galaxy's and the
// cloth's).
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

// rng_next() -> a 32-bit pseudo-random number (xorshift32), from state+40.
LOCAL_FUNCTION rng_next, () -> (i32)
    .local i32
    ADDRESS state
    i32.load 40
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
    i32.store 40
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
// clear(): every field and all the dye back to 0 (the walls with them: they
// stay 0 for the velocity and the dye, which nothing else writes there).
// -----------------------------------------------------------------------------
LOCAL_FUNCTION clear, () -> ()
    ADDRESS fields
    i32.const 0
    i32.const 4214784
    memory.fill 0
    ADDRESS dye
    i32.const 0
    i32.const 4212736
    memory.fill 0
ENDFUNCTION clear

// -----------------------------------------------------------------------------
// splat(gx, gy, fx, fy, r, colour): a soft splat at grid point (gx, gy) over
// the cells (1..480, 1..270) within r: w = (1 - (dx^2 + dy^2) / r^2)^2 where
// that is inside; the velocity pulled toward (fx, fy) by w (u += w (fx - u):
// the fluid under the brush moves with the stroke, never faster, however
// often it is splatted), the dye += w colour. A centre off the grid splats
// nothing (the box is empty).
// Locals: 6 i, 7 j, 8 the first i, 9 the last i, 10 the last j, 11 the cell's
// address in the fields, 16 its dye's (i32); 12 r^2, 13 dy^2, 14 w, 15 dx.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION splat, (f32, f32, f32, f32, f32, v128) -> ()
    .local i32, i32, i32, i32, i32, i32, f32, f32, f32, f32, i32
    local.get 0
    local.get 4
    f32.sub
    f32.floor
    f32.const 1.0
    f32.max
    i32.trunc_sat_f32_s
    local.set 8
    local.get 0
    local.get 4
    f32.add
    f32.ceil
    f32.const 480.0
    f32.min
    i32.trunc_sat_f32_s
    local.set 9
    local.get 1
    local.get 4
    f32.sub
    f32.floor
    f32.const 1.0
    f32.max
    i32.trunc_sat_f32_s
    local.set 7
    local.get 1
    local.get 4
    f32.add
    f32.ceil
    f32.const 270.0
    f32.min
    i32.trunc_sat_f32_s
    local.set 10
    local.get 8
    local.get 9
    i32.gt_s
    local.get 7
    local.get 10
    i32.gt_s
    i32.or
    if                          // the brush lies wholly off the grid
        return
    end_if
    local.get 4
    local.get 4
    f32.mul
    local.set 12
    loop                        // each row j of the box
        local.get 7
        f32.convert_i32_s
        local.get 1
        f32.sub
        local.tee 13
        local.get 13
        f32.mul
        local.set 13
        local.get 8
        local.set 6
        loop                    // each cell i
            f32.const 1.0
            local.get 6
            f32.convert_i32_s
            local.get 0
            f32.sub
            local.tee 15
            local.get 15
            f32.mul
            local.get 13
            f32.add
            local.get 12
            f32.div
            f32.sub
            local.tee 14
            f32.const 0.0
            f32.gt
            if                  // inside the brush
                local.get 14
                local.get 14
                f32.mul
                local.set 14
                local.get 7
                i32.const 1936
                i32.mul
                local.get 6
                i32.const 2
                i32.shl
                i32.add
                local.tee 11
                i32.const 2
                i32.shl
                ADDRESS dye
                i32.add
                local.set 16
                ADDRESS fields
                local.get 11
                i32.add
                local.set 11
                local.get 11
                local.get 11
                f32.load 2048
                local.get 14
                local.get 2
                local.get 11
                f32.load 2048
                f32.sub
                f32.mul
                f32.add
                f32.store 2048
                local.get 11
                local.get 11
                f32.load 528640
                local.get 14
                local.get 3
                local.get 11
                f32.load 528640
                f32.sub
                f32.mul
                f32.add
                f32.store 528640
                local.get 16
                local.get 16
                v128.load 0
                local.get 5
                local.get 14
                f32x4.splat
                f32x4.mul
                f32x4.add
                v128.store 0
            end_if
            local.get 6
            i32.const 1
            i32.add
            local.tee 6
            local.get 9
            i32.le_s
            br_if 0
        end_loop
        local.get 7
        i32.const 1
        i32.add
        local.tee 7
        local.get 10
        i32.le_s
        br_if 0
    end_loop
ENDFUNCTION splat

// -----------------------------------------------------------------------------
// palette(): this frame's dye for the two buttons (state+112, +128), already
// times the pour (1.5 of a full colour a frame at the brush's centre), from
// the colours chosen and the time t = frames x 0.02:
//   rainbow: the main button a hue turning with t, 191.25 (1 + sin(t + k 2pi /
//     3)) for r, g, b (k = 0, 1, 2), the secondary the opposite hue (t + pi);
//   two inks: teal (40, 190, 170) and amber (230, 160, 60), times 1.5;
//   fire and ice: (255, 90 + 70 sin 1.3t, 20) and (30, 140 + 60 sin 1.1t,
//     255), times 1.5.
// Lane 3 of each stays 0 (state is cleared at init), so the dye's does.
// Locals: 0 t, 1 the colours chosen.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION palette, () -> ()
    .local f32, i32
    ADDRESS state
    i32.load 0
    f32.convert_i32_s
    f32.const 0x1.47ae14p-6      // 0.02
    f32.mul
    local.set 0
    ADDRESS state
    i32.load 56
    local.tee 1
    i32.eqz
    if                          // rainbow
        ADDRESS state
        f32.const 191.25
        f32.const 191.25
        local.get 0
        CALL sin_poly
        f32.mul
        f32.add
        f32.store 112
        ADDRESS state
        f32.const 191.25
        f32.const 191.25
        local.get 0
        f32.const 0x1.0c1524p1       // 2 pi / 3
        f32.add
        CALL sin_poly
        f32.mul
        f32.add
        f32.store 116
        ADDRESS state
        f32.const 191.25
        f32.const 191.25
        local.get 0
        f32.const 0x1.0c1524p2       // 4 pi / 3
        f32.add
        CALL sin_poly
        f32.mul
        f32.add
        f32.store 120
        local.get 0             // the secondary button: the opposite hue
        f32.const 0x1.921fb6p1       // pi
        f32.add
        local.set 0
        ADDRESS state
        f32.const 191.25
        f32.const 191.25
        local.get 0
        CALL sin_poly
        f32.mul
        f32.add
        f32.store 128
        ADDRESS state
        f32.const 191.25
        f32.const 191.25
        local.get 0
        f32.const 0x1.0c1524p1
        f32.add
        CALL sin_poly
        f32.mul
        f32.add
        f32.store 132
        ADDRESS state
        f32.const 191.25
        f32.const 191.25
        local.get 0
        f32.const 0x1.0c1524p2
        f32.add
        CALL sin_poly
        f32.mul
        f32.add
        f32.store 136
    end_if
    local.get 1
    i32.const 1
    i32.eq
    if                          // two inks: teal and amber
        ADDRESS state
        v128.const 60.0, 285.0, 255.0, 0.0
        v128.store 112
        ADDRESS state
        v128.const 345.0, 240.0, 90.0, 0.0
        v128.store 128
    end_if
    local.get 1
    i32.const 2
    i32.eq
    if                          // fire and ice: their middle channels flicker
        ADDRESS state
        v128.const 382.5, 0.0, 30.0, 0.0
        v128.store 112
        ADDRESS state
        f32.const 135.0
        f32.const 105.0
        local.get 0
        f32.const 0x1.4cccccp0       // 1.3
        f32.mul
        CALL sin_poly
        f32.mul
        f32.add
        f32.store 116
        ADDRESS state
        v128.const 45.0, 0.0, 382.5, 0.0
        v128.store 128
        ADDRESS state
        f32.const 210.0
        f32.const 90.0
        local.get 0
        f32.const 0x1.19999ap0       // 1.1
        f32.mul
        CALL sin_poly
        f32.mul
        f32.add
        f32.store 132
    end_if
ENDFUNCTION palette

// -----------------------------------------------------------------------------
// stroke(): the pointer's stroke this frame (a button is down): from where the
// last frame left it to where it is, in grid units (x / 2 + 0.75: the pixel
// shows the cell the drawing puts under it), as n = ceil(length / r) splats
// (1 to 8) spaced along it, so a fast stroke leaves no gaps; each pulls the
// velocity toward the stroke's (its length a frame) and pours the main
// button's dye, or the secondary's when that one is down.
// Locals: 0 x0, 1 y0, 2 fx, 3 fy, 4 r, 8 t (f32); 5 n, 6 k (i32); 7 the dye.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION stroke, () -> ()
    .local f32, f32, f32, f32, f32, i32, i32, v128, f32
    ADDRESS state
    f32.load 12
    local.set 4
    ADDRESS state
    f32.load 28
    f32.const 0.5
    f32.mul
    f32.const 0.75
    f32.add
    local.set 0
    ADDRESS state
    f32.load 32
    f32.const 0.5
    f32.mul
    f32.const 0.75
    f32.add
    local.set 1
    ADDRESS state
    f32.load 16
    f32.const 0.5
    f32.mul
    f32.const 0.75
    f32.add
    local.get 0
    f32.sub
    local.set 2
    ADDRESS state
    f32.load 20
    f32.const 0.5
    f32.mul
    f32.const 0.75
    f32.add
    local.get 1
    f32.sub
    local.set 3
    local.get 2
    local.get 2
    f32.mul
    local.get 3
    local.get 3
    f32.mul
    f32.add
    f32.sqrt
    local.get 4
    f32.div
    f32.ceil
    f32.const 1.0
    f32.max
    f32.const 8.0
    f32.min
    i32.trunc_sat_f32_s
    local.set 5
    ADDRESS state               // the secondary button's dye (16 bytes on) when that is down
    ADDRESS state
    i32.load 24
    i32.const 2
    i32.and
    i32.const 3
    i32.shl
    i32.add
    v128.load 112
    local.set 7
    i32.const 1
    local.set 6
    loop                        // splat k of n, at k / n of the way: the last where the pointer is
        local.get 6
        f32.convert_i32_s
        local.get 5
        f32.convert_i32_s
        f32.div
        local.set 8
        local.get 0
        local.get 2
        local.get 8
        f32.mul
        f32.add
        local.get 1
        local.get 3
        local.get 8
        f32.mul
        f32.add
        local.get 2
        local.get 3
        local.get 4
        local.get 7
        CALL splat
        local.get 6
        i32.const 1
        i32.add
        local.tee 6
        local.get 5
        i32.le_s
        br_if 0
    end_loop
ENDFUNCTION stroke

// -----------------------------------------------------------------------------
// stir(): a burst, while the fluid is left alone: from a random place in the
// middle of the grid (x 80..400, y 50..220), in a random direction at 12 cells
// a frame, a brush of 16 cells, three times a frame's dye of the main colour
// or the secondary one, at random. The random numbers are drawn in that order:
// direction, x, y, colour.
// Locals: 0 the direction, 1 x, 2 y.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION stir, () -> ()
    .local f32, f32, f32
    CALL rand01
    f32.const 0x1.921fb6p2       // 2 pi
    f32.mul
    local.set 0
    CALL rand01
    f32.const 320.0
    f32.mul
    f32.const 80.0
    f32.add
    local.set 1
    CALL rand01
    f32.const 170.0
    f32.mul
    f32.const 50.0
    f32.add
    local.set 2
    local.get 1
    local.get 2
    f32.const 12.0
    local.get 0
    f32.const 0x1.921fb6p0       // + pi / 2: the cosine
    f32.add
    CALL sin_poly
    f32.mul
    f32.const 12.0
    local.get 0
    CALL sin_poly
    f32.mul
    f32.const 16.0
    ADDRESS state               // bit 4 of the next number picks the colour
    CALL rng_next
    i32.const 16
    i32.and
    i32.add
    v128.load 112
    SPLAT 3.0
    f32x4.mul
    CALL splat
ENDFUNCTION stir

// -----------------------------------------------------------------------------
// visc_sweep(src, dst, start, a, c): one Jacobi sweep of the implicit
// diffusion, dst = (start + a ((left + right) + (above + below))) c over the
// cells, the neighbours from src, four cells at a time; src, dst and start are
// fields (offsets in fields), a and c four copies each of a and 1 / (1 + 4a).
// dst must not be src (a sweep reads the old values all round). Walls are not
// written: the velocity's stay 0.
// Locals: 5 the cell's address, 6 the row's end, 7 the rows' end, 8 the
// cell's address in src, a row up (so every neighbour is a positive offset).
// -----------------------------------------------------------------------------
LOCAL_FUNCTION visc_sweep, (i32, i32, i32, v128, v128) -> ()
    .local i32, i32, i32, i32
    local.get 0
    i32.const 1936
    i32.sub
    local.set 0
    ADDRESS fields
    i32.const 1940              // cell (1, 1)
    i32.add
    local.tee 5
    i32.const 522720            // 270 rows of 1,936 bytes
    i32.add
    local.set 7
    loop                        // each row
        local.get 5
        i32.const 1920
        i32.add
        local.set 6
        loop                    // four cells at a time
            local.get 5
            local.get 1
            i32.add
            local.get 5
            local.get 2
            i32.add
            v128.load 0
            local.get 3
            local.get 5
            local.get 0
            i32.add
            local.tee 8
            v128.load 1932      // left
            local.get 8
            v128.load 1940      // right
            f32x4.add
            local.get 8
            v128.load 0         // above
            local.get 8
            v128.load 3872      // below
            f32x4.add
            f32x4.add
            f32x4.mul
            f32x4.add
            local.get 4
            f32x4.mul
            v128.store 0
            local.get 5
            i32.const 16
            i32.add
            local.tee 5
            local.get 6
            i32.lt_u
            br_if 0
        end_loop
        local.get 5             // past the right wall and the padding to the next row's cell 1
        i32.const 16
        i32.add
        local.tee 5
        local.get 7
        i32.lt_u
        br_if 0
    end_loop
ENDFUNCTION visc_sweep

// -----------------------------------------------------------------------------
// diffuse(field, start, spare): the viscosity on one velocity field: the field
// copied to start (x0, which every sweep reads), then the sweeps (state+48,
// even) back and forth through spare, ending in the field. Only called with
// sweeps; start and spare must be free (u2 / v2 and div / curl are, before the
// curl and the projection compute theirs).
// Locals: 3 pairs of sweeps left; 4 a, 5 1 / (1 + 4a) (four copies each).
// -----------------------------------------------------------------------------
LOCAL_FUNCTION diffuse, (i32, i32, i32) -> ()
    .local i32, v128, v128
    ADDRESS fields
    local.get 1
    i32.add
    ADDRESS fields
    local.get 0
    i32.add
    i32.const 526592
    memory.copy 0, 0
    ADDRESS state
    f32.load 44
    f32x4.splat
    local.set 4
    ADDRESS state
    f32.load 52
    f32x4.splat
    local.set 5
    ADDRESS state
    i32.load 48
    i32.const 1
    i32.shr_u
    local.set 3
    loop
        local.get 0
        local.get 2
        local.get 1
        local.get 4
        local.get 5
        CALL visc_sweep
        local.get 2
        local.get 0
        local.get 1
        local.get 4
        local.get 5
        CALL visc_sweep
        local.get 3
        i32.const 1
        i32.sub
        local.tee 3
        br_if 0
    end_loop
ENDFUNCTION diffuse

// -----------------------------------------------------------------------------
// curl_force(): the curl of every cell, ((v right - v left) - (u below - u
// above)) / 2; then, when the strength e (state+8) is not 0, the confinement:
// n = ((|curl| right - |curl| left), (|curl| below - |curl| above)) / 2,
// len = sqrt(n_x^2 + n_y^2) + 1e-5 (never 0 / 0), u += ((n_y / len) curl) e,
// v -= ((n_x / len) curl) e: a push round each swirl's centre, the way it
// already turns. Four cells per instruction, two passes (the second reads the
// curl of the cells round each).
// Locals: 0 the cell's address, 1 the row's end, 2 the rows' end; v128 3 the
// curl, 4 n_x, 5 n_y, 6 len, 7 e.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION curl_force, () -> ()
    .local i32, i32, i32, v128, v128, v128, v128, v128
    ADDRESS fields
    i32.const 1940
    i32.add
    local.tee 0
    i32.const 522720
    i32.add
    local.set 2
    loop
        local.get 0
        i32.const 1920
        i32.add
        local.set 1
        loop
            local.get 0
            local.get 0
            v128.load 528644    // v right
            local.get 0
            v128.load 528636    // v left
            f32x4.sub
            local.get 0
            v128.load 3984      // u below
            local.get 0
            v128.load 112       // u above
            f32x4.sub
            f32x4.sub
            SPLAT 0.5
            f32x4.mul
            v128.store 3688192  // curl
            local.get 0
            i32.const 16
            i32.add
            local.tee 0
            local.get 1
            i32.lt_u
            br_if 0
        end_loop
        local.get 0
        i32.const 16
        i32.add
        local.tee 0
        local.get 2
        i32.lt_u
        br_if 0
    end_loop
    ADDRESS state
    f32.load 8
    f32.const 0.0
    f32.eq
    if                          // no confinement chosen
        return
    end_if
    ADDRESS state
    f32.load 8
    f32x4.splat
    local.set 7
    ADDRESS fields
    i32.const 1940
    i32.add
    local.set 0
    loop
        local.get 0
        i32.const 1920
        i32.add
        local.set 1
        loop
            local.get 0
            v128.load 3688196   // |curl| right - |curl| left
            f32x4.abs
            local.get 0
            v128.load 3688188
            f32x4.abs
            f32x4.sub
            SPLAT 0.5
            f32x4.mul
            local.set 4
            local.get 0
            v128.load 3690128   // |curl| below - |curl| above
            f32x4.abs
            local.get 0
            v128.load 3686256
            f32x4.abs
            f32x4.sub
            SPLAT 0.5
            f32x4.mul
            local.set 5
            local.get 4
            local.get 4
            f32x4.mul
            local.get 5
            local.get 5
            f32x4.mul
            f32x4.add
            f32x4.sqrt
            SPLAT 0x1.4f8b58p-17         // 1e-5
            f32x4.add
            local.set 6
            local.get 0
            v128.load 3688192
            local.set 3
            local.get 0
            local.get 0
            v128.load 2048
            local.get 5
            local.get 6
            f32x4.div
            local.get 3
            f32x4.mul
            local.get 7
            f32x4.mul
            f32x4.add
            v128.store 2048
            local.get 0
            local.get 0
            v128.load 528640
            local.get 4
            local.get 6
            f32x4.div
            local.get 3
            f32x4.mul
            local.get 7
            f32x4.mul
            f32x4.sub
            v128.store 528640
            local.get 0
            i32.const 16
            i32.add
            local.tee 0
            local.get 1
            i32.lt_u
            br_if 0
        end_loop
        local.get 0
        i32.const 16
        i32.add
        local.tee 0
        local.get 2
        i32.lt_u
        br_if 0
    end_loop
ENDFUNCTION curl_force

// -----------------------------------------------------------------------------
// divergence(): ((u right - u left) + (v below - v above)) / 2 for every cell,
// four at a time.
// Locals: 0 the cell's address, 1 the row's end, 2 the rows' end.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION divergence, () -> ()
    .local i32, i32, i32
    ADDRESS fields
    i32.const 1940
    i32.add
    local.tee 0
    i32.const 522720
    i32.add
    local.set 2
    loop
        local.get 0
        i32.const 1920
        i32.add
        local.set 1
        loop
            local.get 0
            local.get 0
            v128.load 2052      // u right
            local.get 0
            v128.load 2044      // u left
            f32x4.sub
            local.get 0
            v128.load 530576    // v below
            local.get 0
            v128.load 526704    // v above
            f32x4.sub
            f32x4.add
            SPLAT 0.5
            f32x4.mul
            v128.store 3161600  // div
            local.get 0
            i32.const 16
            i32.add
            local.tee 0
            local.get 1
            i32.lt_u
            br_if 0
        end_loop
        local.get 0
        i32.const 16
        i32.add
        local.tee 0
        local.get 2
        i32.lt_u
        br_if 0
    end_loop
ENDFUNCTION divergence

// -----------------------------------------------------------------------------
// edges(field): a field's walls copied from the cells beside them, so its
// gradient across a wall is 0 (nothing pushes through): column 0 from column 1
// and column 481 from 480 on every row of cells, then row 0 from row 1 and row
// 271 from row 270 whole (walls included: the corners follow).
// Locals: 1 the row's address, 2 the rows' end.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION edges, (i32) -> ()
    .local i32, i32
    ADDRESS fields
    local.get 0
    i32.add
    i32.const 1936
    i32.add
    local.tee 1
    i32.const 522720
    i32.add
    local.set 2
    loop
        local.get 1
        local.get 1
        f32.load 4
        f32.store 0
        local.get 1
        local.get 1
        f32.load 1920
        f32.store 1924
        local.get 1
        i32.const 1936
        i32.add
        local.tee 1
        local.get 2
        i32.lt_u
        br_if 0
    end_loop
    ADDRESS fields
    local.get 0
    i32.add
    local.tee 1
    local.get 1
    i32.const 1936
    i32.add
    i32.const 1928              // columns 0..481
    memory.copy 0, 0
    local.get 1
    i32.const 524656            // row 271
    i32.add
    local.get 1
    i32.const 522720            // row 270
    i32.add
    i32.const 1928
    memory.copy 0, 0
ENDFUNCTION edges

// -----------------------------------------------------------------------------
// jacobi(src, dst): one sweep of the pressure, dst = ((left + right) + (above
// + below) - div) / 4 over the cells from src's neighbours, four at a time;
// then dst's walls. dst must not be src.
// Locals: 2 the cell's address, 3 the row's end, 4 the rows' end, 5 the
// cell's address in src, a row up.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION jacobi, (i32, i32) -> ()
    .local i32, i32, i32, i32
    local.get 0
    i32.const 1936
    i32.sub
    local.set 0
    ADDRESS fields
    i32.const 1940
    i32.add
    local.tee 2
    i32.const 522720
    i32.add
    local.set 4
    loop
        local.get 2
        i32.const 1920
        i32.add
        local.set 3
        loop
            local.get 2
            local.get 1
            i32.add
            local.get 2
            local.get 0
            i32.add
            local.tee 5
            v128.load 1932      // left
            local.get 5
            v128.load 1940      // right
            f32x4.add
            local.get 5
            v128.load 0         // above
            local.get 5
            v128.load 3872      // below
            f32x4.add
            f32x4.add
            local.get 2
            v128.load 3161600   // div
            f32x4.sub
            SPLAT 0.25
            f32x4.mul
            v128.store 0
            local.get 2
            i32.const 16
            i32.add
            local.tee 2
            local.get 3
            i32.lt_u
            br_if 0
        end_loop
        local.get 2
        i32.const 16
        i32.add
        local.tee 2
        local.get 4
        i32.lt_u
        br_if 0
    end_loop
    local.get 1
    CALL edges
ENDFUNCTION jacobi

// -----------------------------------------------------------------------------
// pressure(): last frame's pressure kept at 0.8 (walls and all: a head start,
// most of the field changes little between frames), then 30 Jacobi sweeps,
// back and forth through p2, ending in p.
// Locals: 0 the address, 1 the end, 2 the pair of sweeps.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION pressure, () -> ()
    .local i32, i32, i32
    ADDRESS fields
    i32.const 2108416
    i32.add
    local.tee 0
    i32.const 526592
    i32.add
    local.set 1
    loop
        local.get 0
        local.get 0
        v128.load 0
        SPLAT 0x1.99999ap-1          // 0.8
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
    i32.const 0
    local.set 2
    loop
        i32.const 2108416       // p to p2
        i32.const 2635008
        CALL jacobi
        i32.const 2635008       // and back
        i32.const 2108416
        CALL jacobi
        local.get 2
        i32.const 1
        i32.add
        local.tee 2
        i32.const 15
        i32.lt_s
        br_if 0
    end_loop
ENDFUNCTION pressure

// -----------------------------------------------------------------------------
// gradient(): the pressure's gradient taken from the velocity, u -= (p right -
// p left) / 2, v -= (p below - p above) / 2, four cells at a time.
// Locals: 0 the cell's address, 1 the row's end, 2 the rows' end.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION gradient, () -> ()
    .local i32, i32, i32
    ADDRESS fields
    i32.const 1940
    i32.add
    local.tee 0
    i32.const 522720
    i32.add
    local.set 2
    loop
        local.get 0
        i32.const 1920
        i32.add
        local.set 1
        loop
            local.get 0
            local.get 0
            v128.load 2048      // u
            local.get 0
            v128.load 2108420   // p right
            local.get 0
            v128.load 2108412   // p left
            f32x4.sub
            SPLAT 0.5
            f32x4.mul
            f32x4.sub
            v128.store 2048
            local.get 0
            local.get 0
            v128.load 528640    // v
            local.get 0
            v128.load 2110352   // p below
            local.get 0
            v128.load 2106480   // p above
            f32x4.sub
            SPLAT 0.5
            f32x4.mul
            f32x4.sub
            v128.store 528640
            local.get 0
            i32.const 16
            i32.add
            local.tee 0
            local.get 1
            i32.lt_u
            br_if 0
        end_loop
        local.get 0
        i32.const 16
        i32.add
        local.tee 0
        local.get 2
        i32.lt_u
        br_if 0
    end_loop
ENDFUNCTION gradient

// -----------------------------------------------------------------------------
// advect(): each cell traced back along its velocity, x = clamp(i - u, 1,
// 480), y = clamp(j - v, 1, 270) (the clamp keeps the samples off the walls;
// one at x = 480 reads column 481 with weight 0), four cells at a time: their
// x and y, the whole parts i0 and j0, the fractions fx and fy, and the
// samples' offsets j0 x 1936 + i0 x 4, all as f32x4 and i32x4; then each
// cell's samples gathered and blended (CARRY): the velocity times 0.999 into
// u2 and v2, the dye times 0.995 into the carried dye; then both copied back.
// Locals: 0 the group's address, 1 the row's end, 2 the rows' end, 8 a
// sample's address, 9 its dye's, 10 the group's dye (in the carried dye, less
// that field's offset); v128 3 the four columns i (f32), 4 the row j, 5 fx, 6
// fy, 7 i0 then the offsets, 11 and 12 one cell's fx and fy, 13 and 14 temps.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION advect, () -> ()
    .local i32, i32, i32, v128, v128, v128, v128, v128, i32, i32, i32, v128, v128, v128, v128
    ADDRESS fields
    i32.const 1940
    i32.add
    local.tee 0
    i32.const 522720
    i32.add
    local.set 2
    SPLAT 1.0
    local.set 4
    loop                        // each row j
        local.get 0
        i32.const 1920
        i32.add
        local.set 1
        v128.const 1.0, 2.0, 3.0, 4.0
        local.set 3
        loop                    // four cells at a time
            local.get 3         // x, its whole part and fraction
            local.get 0
            v128.load 2048
            f32x4.sub
            SPLAT 1.0
            f32x4.max
            SPLAT 480.0
            f32x4.min
            local.tee 5
            local.get 5
            i32x4.trunc_sat_f32x4_s
            local.tee 7
            f32x4.convert_i32x4_s
            f32x4.sub
            local.set 5
            local.get 4         // y
            local.get 0
            v128.load 528640
            f32x4.sub
            SPLAT 1.0
            f32x4.max
            SPLAT 270.0
            f32x4.min
            local.tee 6
            local.get 6
            i32x4.trunc_sat_f32x4_s
            local.tee 13
            f32x4.convert_i32x4_s
            f32x4.sub
            local.set 6
            local.get 13        // the samples' offsets, j0 x 1936 + i0 x 4
            i32.const 1936
            i32x4.splat
            i32x4.mul
            local.get 7
            i32.const 2
            i32x4.shl
            i32x4.add
            local.set 7
            local.get 0         // the group's dye: four times its offset
            ADDRESS fields
            i32.sub
            i32.const 2
            i32.shl
            ADDRESS dye
            i32.add
            local.set 10
            CARRY 0, 1055232, 1581824, 2106368, 0, 1, 2, 3
            CARRY 1, 1055236, 1581828, 2106384, 4, 5, 6, 7
            CARRY 2, 1055240, 1581832, 2106400, 8, 9, 10, 11
            CARRY 3, 1055244, 1581836, 2106416, 12, 13, 14, 15
            local.get 3
            SPLAT 4.0
            f32x4.add
            local.set 3
            local.get 0
            i32.const 16
            i32.add
            local.tee 0
            local.get 1
            i32.lt_u
            br_if 0
        end_loop
        local.get 4
        SPLAT 1.0
        f32x4.add
        local.set 4
        local.get 0
        i32.const 16
        i32.add
        local.tee 0
        local.get 2
        i32.lt_u
        br_if 0
    end_loop
    // Copied back: u and v lie together, and so do u2 and v2; the walls come
    // along (0: nothing writes them).
    ADDRESS fields
    i32.const 2048
    i32.add
    ADDRESS fields
    i32.const 1055232
    i32.add
    i32.const 1053184
    memory.copy 0, 0
    ADDRESS dye
    ADDRESS dye
    i32.const 2106368
    i32.add
    i32.const 2106368
    memory.copy 0, 0
ENDFUNCTION advect

// -----------------------------------------------------------------------------
// shade(): every cell's dye mapped for the theme into mapped: m = the
// strongest of its four lanes (lane 3 is 0 and the dye never negative, so m =
// max(r, g, b)), found by two shuffles; then (v - K m) S + B, with S = min(1,
// 255 / m) (K, B and 255 four times at state+64, +80, +96). Heavy dye, whose
// strongest channel passes 255, is scaled back to 255 there, so it keeps its
// hue on either theme. On paper (K = 1, B white) that is 255 - (m - c) for
// faint dye: ink thinning on white (unscaled, heavy cyan would turn deep
// blue). On the dark (K = 0, B #15191c) it is the dye added to the
// background (unscaled, heavy dye clipped channel by channel to white blobs,
// and the colours chosen washed out). m = 0 gives 255 / 0 = inf, S = 1. Then
// column 481 repeats 480 on every row, and row 271 repeats 270.
// Locals: 0 the cell's dye, 1 the row's end, 2 the rows' end, 3 its mapped
// colour's address; v128 4 K, 5 B, 6 255 four times, 7 v, 8 m, 9 the colour.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION shade, () -> ()
    .local i32, i32, i32, i32, v128, v128, v128, v128, v128, v128
    ADDRESS state
    v128.load 64
    local.set 4
    ADDRESS state
    v128.load 80
    local.set 5
    ADDRESS state
    v128.load 96
    local.set 6
    ADDRESS mapped
    i32.const 7760              // cell (1, 1)
    i32.add
    local.set 3
    ADDRESS dye
    i32.const 7760
    i32.add
    local.tee 0
    i32.const 2090880           // 270 rows of 7,744 bytes
    i32.add
    local.set 2
    loop                        // each row
        local.get 0
        i32.const 7680          // 480 cells
        i32.add
        local.set 1
        loop                    // each cell
            local.get 3
            local.get 0
            v128.load 0
            local.tee 7
            local.get 7
            local.get 7
            local.get 7
            i8x16.shuffle 4, 5, 6, 7, 0, 1, 2, 3, 12, 13, 14, 15, 8, 9, 10, 11
            f32x4.max           // lanes 0 and 1 swapped, 2 and 3: the max of each pair
            local.tee 8
            local.get 8
            local.get 8
            i8x16.shuffle 8, 9, 10, 11, 12, 13, 14, 15, 0, 1, 2, 3, 4, 5, 6, 7
            f32x4.max           // halves swapped: the max of all four, in every lane
            local.tee 8
            local.get 4
            f32x4.mul
            f32x4.sub           // v - K m
            SPLAT 1.0
            local.get 6
            local.get 8
            f32x4.div
            f32x4.min           // S
            f32x4.mul
            local.get 5
            f32x4.add
            local.tee 9
            v128.store 0
            local.get 3
            i32.const 16
            i32.add
            local.set 3
            local.get 0
            i32.const 16
            i32.add
            local.tee 0
            local.get 1
            i32.lt_u
            br_if 0
        end_loop
        local.get 3             // column 481: column 480's colour again
        local.get 9
        v128.store 0
        local.get 3             // on to the next row's cell 1 (past 481, the padding, wall 0)
        i32.const 64
        i32.add
        local.set 3
        local.get 0
        i32.const 64
        i32.add
        local.tee 0
        local.get 2
        i32.lt_u
        br_if 0
    end_loop
    ADDRESS mapped              // row 271: row 270's colours again (columns 1..481)
    i32.const 2098640
    i32.add
    ADDRESS mapped
    i32.const 2090896
    i32.add
    i32.const 7696
    memory.copy 0, 0
ENDFUNCTION shade

// -----------------------------------------------------------------------------
// draw_row(src, out): one frame row of 960 pixels from a row of 481 colours
// (src: the first's address, cell 1): pixel 2c is cell c + 1, pixel 2c + 1
// halfway to cell c + 2, (a + b) x 0.5; four pixels a store, each truncated
// and packed by two saturating narrowings (to 16 bits, signed; to bytes,
// unsigned: below 0 is 0, above 255 is 255).
// Locals: 2 the row's end; v128 3 a (the group's first cell, then the next
// group's), 4 b, 5 0.5 four times.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION draw_row, (i32, i32) -> ()
    .local i32, v128, v128, v128
    SPLAT 0.5
    local.set 5
    local.get 1
    i32.const 3840
    i32.add
    local.set 2
    local.get 0
    v128.load 0
    local.set 3
    loop                        // four pixels: a, halfway to b, b, halfway to the next a
        local.get 1
        local.get 3
        i32x4.trunc_sat_f32x4_s
        local.get 3
        local.get 0
        v128.load 16
        local.tee 4
        f32x4.add
        local.get 5
        f32x4.mul
        i32x4.trunc_sat_f32x4_s
        i16x8.narrow_i32x4_s
        local.get 4
        i32x4.trunc_sat_f32x4_s
        local.get 4
        local.get 0
        v128.load 32
        local.tee 3
        f32x4.add
        local.get 5
        f32x4.mul
        i32x4.trunc_sat_f32x4_s
        i16x8.narrow_i32x4_s
        i8x16.narrow_i16x8_u
        v128.store 0
        local.get 0
        i32.const 32
        i32.add
        local.set 0
        local.get 1
        i32.const 16
        i32.add
        local.tee 1
        local.get 2
        i32.lt_u
        br_if 0
    end_loop
ENDFUNCTION draw_row

// -----------------------------------------------------------------------------
// fan_power(step): the fan's power, one step up (1) or down (-1), kept within
// 1 to 9.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION fan_power, (i32) -> ()
    .local i32
    ADDRESS state
    i32.load 164
    local.get 0
    i32.add
    local.tee 1
    i32.const 1
    i32.lt_s
    if
        i32.const 1
        local.set 1
    end_if
    local.get 1
    i32.const 9
    i32.gt_s
    if
        i32.const 9
        local.set 1
    end_if
    ADDRESS state
    local.get 1
    i32.store 164
ENDFUNCTION fan_power

// -----------------------------------------------------------------------------
// fan_blow(): the fan's jet: a splat 9 cells in front of the fan (just past
// its housing, 8 cells across) of radius 6 that pulls the fluid there toward
// the fan's direction at its speed, 0.75 cells a frame per power step, and
// pours no dye (its colour is 0, which adds nothing). The flow round it comes
// from the projection: fluid drawn in from the sides and from behind.
// Locals: 0 the speed.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION fan_blow, () -> ()
    .local f32
    ADDRESS state
    i32.load 164
    f32.convert_i32_s
    f32.const 0.75
    f32.mul
    local.set 0
    ADDRESS state
    f32.load 148
    ADDRESS state
    f32.load 156
    f32.const 9.0
    f32.mul
    f32.add
    ADDRESS state
    f32.load 152
    ADDRESS state
    f32.load 160
    f32.const 9.0
    f32.mul
    f32.add
    ADDRESS state
    f32.load 156
    local.get 0
    f32.mul
    ADDRESS state
    f32.load 160
    local.get 0
    f32.mul
    f32.const 6.0
    v128.const 0.0, 0.0, 0.0, 0.0
    CALL splat
ENDFUNCTION fan_blow

// BLADE_PAIR bx, by: in draw_fan, whether the pixel (rel in locals 10, 11,
// already turned for the blades' curve) is on one of the two opposite blades
// along the axis (local bx, local by): |rel x b| < 7 / 32 |rel . b| + 1, two
// narrow wedges widening outward from the hub. Straight wedges drew the
// radiation sign (three of 53 degrees in the ring) or a notched disc (four);
// the curve makes them a fan's. Takes the pixel (local 19 = the fan's colour,
// then br 1 out of draw_fan's test block) when it is.
.macro BLADE_PAIR bx, by
    local.get 10
    local.get \bx
    f32.mul
    local.get 11
    local.get \by
    f32.mul
    f32.add
    f32.abs
    local.set 17
    local.get 10
    local.get \by
    f32.mul
    local.get 11
    local.get \bx
    f32.mul
    f32.sub
    f32.abs
    local.set 18
    local.get 18
    local.get 17
    f32.const 0x1.cp-3          // 7 / 32
    f32.mul
    f32.const 1.0
    f32.add
    f32.lt
    if
        ADDRESS state
        i32.load 184
        local.set 19
        br 1
    end_if
.endm

// -----------------------------------------------------------------------------
// draw_fan(): the fan over the drawn fluid, in frame pixels: its centre (px,
// py) = ((x - 0.75) 2, (y - 0.75) 2), the grid's point x / 2 + 0.75 read
// back. For each pixel of the box 33 pixels round it, inside the frame, rel =
// its centre less the fan's, and the first of these that holds paints it: the
// knob, |rel - 26 d| <= 6 (d the direction), in the knob's colour; the
// housing, 13 <= |rel| <= 16; the stem out to the knob, 16 <= rel . d <= 20
// and |rel x d| <= 1.5; the hub, |rel| <= 3.5; inside the housing, four
// curved blades, two opposite pairs a quarter turn apart, turning with the
// phase (BLADE_PAIR on rel turned by 3 / 512 |rel|^2, to first order: rel +
// theta perp(rel)), all in the fan's colour. Other pixels keep the fluid.
// Locals: 0 x, 1 y, 2 the last x, 3 the last y, 4 the first x; f32 5 px, 6
// py, 7 dx, 8 dy, 9 r^2, 10 rel x, 11 rel y, 12 13 the first pair's axis, 14
// 15 the second's (the first turned a quarter), 16 t (scratch), 17 a dot, 18
// a cross; i32 19 the pixel's colour (0: none).
// -----------------------------------------------------------------------------
LOCAL_FUNCTION draw_fan, () -> ()
    .local i32, i32, i32, i32, i32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32, i32
    ADDRESS state
    f32.load 148
    f32.const 0.75
    f32.sub
    f32.const 2.0
    f32.mul
    local.set 5
    ADDRESS state
    f32.load 152
    f32.const 0.75
    f32.sub
    f32.const 2.0
    f32.mul
    local.set 6
    ADDRESS state
    f32.load 156
    local.set 7
    ADDRESS state
    f32.load 160
    local.set 8
    // The blade pairs' axes: (cos p, sin p), and the same turned a quarter,
    // (-sin p, cos p).
    ADDRESS state
    f32.load 168
    f32.const 0x1.921fb6p0       // + pi / 2: the cosine
    f32.add
    CALL sin_poly
    local.set 12
    ADDRESS state
    f32.load 168
    CALL sin_poly
    local.set 13
    local.get 13
    f32.neg
    local.set 14
    local.get 12
    local.set 15
    // The box, kept inside the frame.
    local.get 5
    f32.const 33.0
    f32.sub
    f32.const 0.0
    f32.max
    i32.trunc_sat_f32_s
    local.set 4
    local.get 5
    f32.const 33.0
    f32.add
    f32.const 959.0
    f32.min
    i32.trunc_sat_f32_s
    local.set 2
    local.get 6
    f32.const 33.0
    f32.sub
    f32.const 0.0
    f32.max
    i32.trunc_sat_f32_s
    local.set 1
    local.get 6
    f32.const 33.0
    f32.add
    f32.const 539.0
    f32.min
    i32.trunc_sat_f32_s
    local.set 3
    loop                        // each row of the box
        local.get 4
        local.set 0
        loop                    // each pixel
            local.get 0
            f32.convert_i32_s
            f32.const 0.5
            f32.add
            local.get 5
            f32.sub
            local.set 10
            local.get 1
            f32.convert_i32_s
            f32.const 0.5
            f32.add
            local.get 6
            f32.sub
            local.set 11
            i32.const 0
            local.set 19
            block               // the tests, the first that holds leaves with the colour
                local.get 10    // the knob
                local.get 7
                f32.const 26.0
                f32.mul
                f32.sub
                local.tee 16
                local.get 16
                f32.mul
                local.get 11
                local.get 8
                f32.const 26.0
                f32.mul
                f32.sub
                local.tee 16
                local.get 16
                f32.mul
                f32.add
                f32.const 36.0
                f32.le
                if
                    ADDRESS state
                    i32.load 188
                    local.set 19
                    br 1
                end_if
                local.get 10    // the housing
                local.get 10
                f32.mul
                local.get 11
                local.get 11
                f32.mul
                f32.add
                local.tee 9
                f32.const 169.0
                f32.ge
                local.get 9
                f32.const 256.0
                f32.le
                i32.and
                if
                    ADDRESS state
                    i32.load 184
                    local.set 19
                    br 1
                end_if
                local.get 10    // the stem: along d from 16 to 20, 1.5 either side
                local.get 7
                f32.mul
                local.get 11
                local.get 8
                f32.mul
                f32.add
                local.set 17
                local.get 10
                local.get 8
                f32.mul
                local.get 11
                local.get 7
                f32.mul
                f32.sub
                f32.abs
                local.set 18
                local.get 17
                f32.const 16.0
                f32.ge
                local.get 17
                f32.const 20.0
                f32.le
                i32.and
                local.get 18
                f32.const 1.5
                f32.le
                i32.and
                if
                    ADDRESS state
                    i32.load 184
                    local.set 19
                    br 1
                end_if
                local.get 9     // the hub
                f32.const 12.25
                f32.le
                if
                    ADDRESS state
                    i32.load 184
                    local.set 19
                    br 1
                end_if
                local.get 9     // the blades, inside the housing
                f32.const 169.0
                f32.lt
                i32.eqz
                br_if 0
                // The blades curve: rel turns by theta = 3 / 512 r^2 (local 16), to
                // first order, rel' = (x - theta y, y + theta x); rel is not read
                // again for this pixel, so rel' takes its locals.
                local.get 9
                f32.const 0x1.8p-8      // 3 / 512
                f32.mul
                local.set 16
                local.get 10
                local.get 16
                local.get 11
                f32.mul
                f32.sub                 // x - theta y (on the stack)
                local.get 11
                local.get 16
                local.get 10
                f32.mul
                f32.add                 // y + theta x, from the old x
                local.set 11
                local.set 10
                BLADE_PAIR 12, 13
                BLADE_PAIR 14, 15
            end_block
            local.get 19
            if                  // a fan pixel: over the fluid
                ADDRESS frame
                local.get 1
                i32.const 960
                i32.mul
                local.get 0
                i32.add
                i32.const 2
                i32.shl
                i32.add
                local.get 19
                i32.store 0
            end_if
            local.get 0
            i32.const 1
            i32.add
            local.tee 0
            local.get 2
            i32.le_s
            br_if 0
        end_loop
        local.get 1
        i32.const 1
        i32.add
        local.tee 1
        local.get 3
        i32.le_s
        br_if 0
    end_loop
ENDFUNCTION draw_fan

// -----------------------------------------------------------------------------
// render(): the frame, at twice the grid: the colours mapped (shade); then
// for each grid row k + 1 (k = 0..269), frame row 2k is that row, frame row 2k
// + 1 halfway to the next (blend: (a + b) x 0.5 for columns 1..481; row 271
// repeats 270, so the last frame row is row 270's own); then the fan, when
// it is out.
// Locals: 0 k, 1 the frame row's address, 2 the mapped row (its cell 1), 3
// the column (byte offset); v128 4 0.5 four times.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION render, () -> ()
    .local i32, i32, i32, i32, v128
    CALL shade
    SPLAT 0.5
    local.set 4
    ADDRESS frame
    local.set 1
    ADDRESS mapped
    i32.const 7760
    i32.add
    local.set 2
    i32.const 0
    local.set 0
    loop                        // each pair of frame rows
        local.get 2
        local.get 1
        CALL draw_row
        i32.const 0
        local.set 3
        loop                    // the odd row: halfway down, column by column
            ADDRESS blend
            local.get 3
            i32.add
            local.get 2
            local.get 3
            i32.add
            v128.load 0
            local.get 2
            local.get 3
            i32.add
            v128.load 7744
            f32x4.add
            local.get 4
            f32x4.mul
            v128.store 16
            local.get 3
            i32.const 16
            i32.add
            local.tee 3
            i32.const 7696      // 481 columns
            i32.lt_u
            br_if 0
        end_loop
        ADDRESS blend
        i32.const 16
        i32.add
        local.get 1
        i32.const 3840
        i32.add
        CALL draw_row
        local.get 1
        i32.const 7680
        i32.add
        local.set 1
        local.get 2
        i32.const 7744
        i32.add
        local.set 2
        local.get 0
        i32.const 1
        i32.add
        local.tee 0
        i32.const 270
        i32.lt_s
        br_if 0
    end_loop
    ADDRESS state
    i32.load 144
    if
        CALL draw_fan
    end_if
ENDFUNCTION render

// demo_theme is defined below; llvm-mc needs its type before demo_init calls it.
EXTERN_FUNCTION demo_theme, (i32) -> ()

// -----------------------------------------------------------------------------
// demo_init(width, height) -> the frame's address, or 0 unless the frame is
// 960 x 540 (the drawing is twice the grid, pixel for cell). Swirly, water,
// the rainbow, a brush of 7 cells, no fan, the fluid empty and about to stir
// itself.
// -----------------------------------------------------------------------------
FUNCTION demo_init, (i32, i32) -> (i32)
    local.get 0
    i32.const 960
    i32.ne
    local.get 1
    i32.const 540
    i32.ne
    i32.or
    if
        i32.const 0
        return
    end_if
    ADDRESS state
    i32.const 0
    i32.const 192
    memory.fill 0
    ADDRESS state
    f32.const 0.25               // swirly
    f32.store 8
    ADDRESS state
    f32.const 7.0
    f32.store 12
    ADDRESS state
    i32.const 119               // the first frame stirs (see demo_frame)
    i32.store 36
    ADDRESS state
    i32.const 0x2545F491
    i32.store 40
    ADDRESS state
    f32.const 1.0               // 1 / (1 + 4a) with a = 0 (water)
    f32.store 52
    CALL clear
    i32.const 0
    CALL demo_theme
    CALL render
    ADDRESS frame
ENDFUNCTION demo_init

// -----------------------------------------------------------------------------
// demo_theme(dark): the colour mapping, light (0) or dark (1) (see shade): on
// paper K = 1 and B white, on the dark K = 0 and B #15191c; the strongest
// channel's ceiling is 255 on both. The fan: dark grey with a teal knob on
// paper, light grey with a mint knob on the dark. Takes effect at the next
// drawing.
// -----------------------------------------------------------------------------
FUNCTION demo_theme, (i32) -> ()
    local.get 0
    if
        ADDRESS state
        v128.const 0.0, 0.0, 0.0, 0.0
        v128.store 64
        ADDRESS state
        v128.const 21.0, 25.0, 28.0, 255.0
        v128.store 80
        ADDRESS state
        i32.const 0xFFD2CDC8        // the fan: (200, 205, 210)
        i32.store 184
        ADDRESS state
        i32.const 0xFF8CEA3E        // its knob: mint #3eea8c
        i32.store 188
    else
        ADDRESS state
        v128.const 1.0, 1.0, 1.0, 0.0
        v128.store 64
        ADDRESS state
        v128.const 255.0, 255.0, 255.0, 255.0
        v128.store 80
        ADDRESS state
        i32.const 0xFF46423C        // the fan: (60, 66, 70)
        i32.store 184
        ADDRESS state
        i32.const 0xFF6D7006        // its knob: teal #06706d
        i32.store 188
    end_if
    ADDRESS state
    v128.const 255.0, 255.0, 255.0, 255.0
    v128.store 96
ENDFUNCTION demo_theme

// -----------------------------------------------------------------------------
// demo_pointer(x, y, buttons): the pointer as it is now. A button going down
// starts the stroke where the pointer is, not where the last frame left it
// (the pointer may have come from outside the frame since). With the fan out,
// the main button going down on its knob (within 4.5 cells of it, 13 cells in
// front of the fan) starts turning the fan, and on its housing (within 9 cells
// of its centre) starts moving it; such a drag pours and pushes nothing (see
// demo_frame). While it lasts: turning faces the fan toward the pointer (unless
// the pointer is within a cell of its centre); moving puts the fan where the
// pointer is plus where it was grabbed, at least 8 cells inside the grid.
// Letting the main button go ends it.
// Locals: f32 3 4 the pointer on the grid (x / 2 + 0.75), 5 6 a difference,
// 7 a length.
// -----------------------------------------------------------------------------
FUNCTION demo_pointer, (f32, f32, i32) -> ()
    .local f32, f32, f32, f32, f32
    local.get 0
    f32.const 0.5
    f32.mul
    f32.const 0.75
    f32.add
    local.set 3
    local.get 1
    f32.const 0.5
    f32.mul
    f32.const 0.75
    f32.add
    local.set 4
    local.get 2                 // the main button going down, with the fan out
    i32.const 1
    i32.and
    ADDRESS state
    i32.load 24
    i32.const 1
    i32.and
    i32.eqz
    i32.and
    ADDRESS state
    i32.load 144
    i32.and
    if
        local.get 3             // on the knob?
        ADDRESS state
        f32.load 148
        ADDRESS state
        f32.load 156
        f32.const 13.0
        f32.mul
        f32.add
        f32.sub
        local.tee 5
        local.get 5
        f32.mul
        local.get 4
        ADDRESS state
        f32.load 152
        ADDRESS state
        f32.load 160
        f32.const 13.0
        f32.mul
        f32.add
        f32.sub
        local.tee 6
        local.get 6
        f32.mul
        f32.add
        f32.const 20.25
        f32.le
        if
            ADDRESS state
            i32.const 2
            i32.store 172
        else
            local.get 3         // on the housing?
            ADDRESS state
            f32.load 148
            f32.sub
            local.tee 5
            local.get 5
            f32.mul
            local.get 4
            ADDRESS state
            f32.load 152
            f32.sub
            local.tee 6
            local.get 6
            f32.mul
            f32.add
            f32.const 81.0
            f32.le
            if
                ADDRESS state
                i32.const 1
                i32.store 172
                ADDRESS state   // where it was grabbed: the fan less the pointer
                local.get 5
                f32.neg
                f32.store 176
                ADDRESS state
                local.get 6
                f32.neg
                f32.store 180
            end_if
        end_if
    end_if
    local.get 2
    i32.const 1
    i32.and
    i32.eqz
    if                          // the main button up: no drag of the fan
        ADDRESS state
        i32.const 0
        i32.store 172
    end_if
    ADDRESS state
    i32.load 172
    i32.const 1
    i32.eq
    if                          // moving it
        ADDRESS state
        local.get 3
        ADDRESS state
        f32.load 176
        f32.add
        f32.const 8.0
        f32.max
        f32.const 472.0
        f32.min
        f32.store 148
        ADDRESS state
        local.get 4
        ADDRESS state
        f32.load 180
        f32.add
        f32.const 8.0
        f32.max
        f32.const 262.0
        f32.min
        f32.store 152
    end_if
    ADDRESS state
    i32.load 172
    i32.const 2
    i32.eq
    if                          // turning it toward the pointer
        local.get 3
        ADDRESS state
        f32.load 148
        f32.sub
        local.tee 5
        local.get 5
        f32.mul
        local.get 4
        ADDRESS state
        f32.load 152
        f32.sub
        local.tee 6
        local.get 6
        f32.mul
        f32.add
        f32.sqrt
        local.tee 7
        f32.const 1.0
        f32.gt
        if
            ADDRESS state
            local.get 5
            local.get 7
            f32.div
            f32.store 156
            ADDRESS state
            local.get 6
            local.get 7
            f32.div
            f32.store 160
        end_if
    end_if
    local.get 2
    i32.const 3
    i32.and
    i32.const 0
    i32.ne
    ADDRESS state
    i32.load 24
    i32.const 3
    i32.and
    i32.eqz
    i32.and
    if
        ADDRESS state
        local.get 0
        f32.store 28
        ADDRESS state
        local.get 1
        f32.store 32
    end_if
    ADDRESS state
    local.get 0
    f32.store 16
    ADDRESS state
    local.get 1
    f32.store 20
    ADDRESS state
    local.get 2
    i32.store 24
ENDFUNCTION demo_pointer

// demo_wheel(x, y, delta): over the fan (within 9 cells of its centre, when it
// is out), its power, one step up towards you (delta < 0) and down away;
// elsewhere the brush, towards you 1.15 times larger, away 1.15 times smaller,
// its radius within 4 to 48 cells.
// Locals: f32 3 4 the pointer's offset from the fan (grid).
FUNCTION demo_wheel, (f32, f32, f32) -> ()
    .local f32, f32
    ADDRESS state
    i32.load 144
    if
        local.get 0
        f32.const 0.5
        f32.mul
        f32.const 0.75
        f32.add
        ADDRESS state
        f32.load 148
        f32.sub
        local.tee 3
        local.get 3
        f32.mul
        local.get 1
        f32.const 0.5
        f32.mul
        f32.const 0.75
        f32.add
        ADDRESS state
        f32.load 152
        f32.sub
        local.tee 4
        local.get 4
        f32.mul
        f32.add
        f32.const 81.0
        f32.le
        if
            local.get 2
            f32.const 0.0
            f32.lt
            if i32
                i32.const 1
            else
                i32.const -1
            end_if
            CALL fan_power
            return
        end_if
    end_if
    ADDRESS state
    ADDRESS state
    f32.load 12
    local.get 2
    f32.const 0.0
    f32.lt
    if f32
        f32.const 0x1.266666p0       // 1.15
    else
        f32.const 0x1.bd37a6p-1      // 1 / 1.15
    end_if
    f32.mul
    f32.const 48.0
    f32.min
    f32.const 4.0
    f32.max
    f32.store 12
ENDFUNCTION demo_wheel

// -----------------------------------------------------------------------------
// demo_command(command): 1 clear (the fluid stirs itself again after two
// seconds), 3 pause or resume, 10 / 11 / 12 the curl's strength (none,
// swirly 0.25, wild 0.6), 20 / 21 / 22 the colours (rainbow, two inks, fire
// and ice), 30 / 31 / 32 the viscosity (water: none; syrup: a = 0.5 in 4
// sweeps; honey: a = 3 in 16), 40 the fan out (at (120, 135), facing right,
// power 4) or away, 41 / 42 its power one step down / up (1 to 9). Anything
// else is ignored.
// -----------------------------------------------------------------------------
FUNCTION demo_command, (i32) -> ()
    local.get 0
    i32.const 1
    i32.eq
    if
        CALL clear
        ADDRESS state
        i32.const 0
        i32.store 36
    end_if
    local.get 0
    i32.const 3
    i32.eq
    if
        ADDRESS state
        ADDRESS state
        i32.load 4
        i32.const 1
        i32.xor
        i32.store 4
    end_if
    local.get 0
    i32.const 10
    i32.eq
    if
        ADDRESS state
        f32.const 0.0
        f32.store 8
    end_if
    local.get 0
    i32.const 11
    i32.eq
    if
        ADDRESS state
        f32.const 0.25
        f32.store 8
    end_if
    local.get 0
    i32.const 12
    i32.eq
    if
        ADDRESS state
        f32.const 0x1.333334p-1      // 0.6
        f32.store 8
    end_if
    local.get 0
    i32.const 20
    i32.sub
    i32.const 3
    i32.lt_u
    if
        ADDRESS state
        local.get 0
        i32.const 20
        i32.sub
        i32.store 56
    end_if
    local.get 0
    i32.const 30
    i32.sub
    i32.const 3
    i32.lt_u
    if                          // the viscosity: a, its sweeps, and 1 / (1 + 4a)
        ADDRESS state
        local.get 0
        i32.const 30
        i32.eq
        if f32
            f32.const 0.0
        else
            local.get 0
            i32.const 31
            i32.eq
            if f32
                f32.const 0.5
            else
                f32.const 3.0
            end_if
        end_if
        f32.store 44
        ADDRESS state
        local.get 0
        i32.const 30
        i32.eq
        if i32
            i32.const 0
        else
            local.get 0
            i32.const 31
            i32.eq
            if i32
                i32.const 4
            else
                i32.const 16
            end_if
        end_if
        i32.store 48
        ADDRESS state
        f32.const 1.0
        f32.const 1.0
        f32.const 4.0
        ADDRESS state
        f32.load 44
        f32.mul
        f32.add
        f32.div
        f32.store 52
    end_if
    local.get 0
    i32.const 40
    i32.eq
    if                          // the fan out, where it starts, or away
        ADDRESS state
        ADDRESS state
        i32.load 144
        i32.const 1
        i32.xor
        i32.store 144
        ADDRESS state
        f32.const 120.0
        f32.store 148
        ADDRESS state
        f32.const 135.0
        f32.store 152
        ADDRESS state
        f32.const 1.0
        f32.store 156
        ADDRESS state
        f32.const 0.0
        f32.store 160
        ADDRESS state
        i32.const 4
        i32.store 164
        ADDRESS state
        i32.const 0
        i32.store 172
    end_if
    local.get 0
    i32.const 41
    i32.eq
    if
        i32.const -1
        CALL fan_power
    end_if
    local.get 0
    i32.const 42
    i32.eq
    if
        i32.const 1
        CALL fan_power
    end_if
ENDFUNCTION demo_command

// -----------------------------------------------------------------------------
// demo_frame() -> the cell updates: unless paused, the dye for this frame; the
// stroke while a button is down (not while the main button drags the fan),
// or, left alone for 120 frames (two seconds), a burst every 30; the fan's jet
// and its blades' turn (0.04 radians a frame per power step), when it is out;
// the viscosity (when chosen) on u, then v; the curl and its
// push; the divergence, the pressure and its gradient; the carrying. Then the
// stroke's next start (the pointer as it is) and the drawing. The updates:
// 129,600 cells times the passes over them (the curl, the divergence, 30
// pressure sweeps, the gradient and the carrying: 34; the push when there is
// curl; two per viscosity sweep), 0 when paused.
// Locals: 0 frames without a button, then the updates.
// -----------------------------------------------------------------------------
FUNCTION demo_frame, () -> (i32)
    .local i32
    ADDRESS state
    i32.load 4
    i32.eqz
    if
        ADDRESS state
        ADDRESS state
        i32.load 0
        i32.const 1
        i32.add
        i32.store 0
        CALL palette
        ADDRESS state
        i32.load 24
        i32.const 3
        i32.and
        if
            ADDRESS state
            i32.load 172
            i32.eqz
            if                  // a stroke, unless the drag is the fan's
                CALL stroke
            end_if
            ADDRESS state
            i32.const 0
            i32.store 36
        else
            ADDRESS state
            ADDRESS state
            i32.load 36
            i32.const 1
            i32.add
            local.tee 0
            i32.store 36
            local.get 0
            i32.const 120
            i32.ge_u
            local.get 0
            i32.const 120
            i32.sub
            i32.const 30
            i32.rem_u
            i32.eqz
            i32.and
            if
                CALL stir
            end_if
        end_if
        ADDRESS state
        i32.load 144
        if                      // the fan blows, and its blades turn
            CALL fan_blow
            ADDRESS state
            ADDRESS state
            f32.load 168
            ADDRESS state
            i32.load 164
            f32.convert_i32_s
            f32.const 0x1.47ae14p-5      // 0.04
            f32.mul
            f32.add
            f32.store 168
        end_if
        ADDRESS state
        i32.load 48
        if
            i32.const 2048      // u, from u2, through div
            i32.const 1055232
            i32.const 3161600
            CALL diffuse
            i32.const 528640    // v, from v2, through curl
            i32.const 1581824
            i32.const 3688192
            CALL diffuse
        end_if
        CALL curl_force
        CALL divergence
        CALL pressure
        CALL gradient
        CALL advect
        i32.const 34
        ADDRESS state
        f32.load 8
        f32.const 0.0
        f32.ne
        i32.add
        ADDRESS state
        i32.load 48
        i32.const 1
        i32.shl
        i32.add
        i32.const 129600
        i32.mul
        local.set 0
    end_if
    ADDRESS state
    ADDRESS state
    f32.load 16
    f32.store 28
    ADDRESS state
    ADDRESS state
    f32.load 20
    f32.store 32
    CALL render
    local.get 0
ENDFUNCTION demo_frame
