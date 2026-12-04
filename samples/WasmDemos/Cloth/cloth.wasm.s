// =============================================================================
// cloth.wasm.s - the "Cloth you can tear" Wasm Demo: a sheet of 128 x 80
// points hanging in the wind, or dropped on a ball, which you pull and cut, in
// WebAssembly written by hand, drawing itself (a software rasterizer) into an
// RGBA frame.
//
// Each frame is 8 substeps. In each, every point moves by Verlet integration:
// v = (p - p_old) 0.99^(1/8), p += v + gravity (the moon's, the earth's or
// heavy) + the wind along z (its row's gust, from sines in time and row, times
// its column's factor, a sine across: the sheet billows instead of tilting),
// pinned points (inverse mass 0) staying put; then 3 passes over the distance
// constraints between neighbours (24 a frame: in one long step, 12 passes
// could not hold 80 rows up, and the top rows tore), and the collisions. Each
// constraint pulls its two points toward the rest spacing, shared by their
// inverse masses, and tears (for good) when stretched beyond three times it.
// The constraints are solved in four sets whose members share no point
// (horizontal from even columns, from odd columns; vertical from even rows,
// from odd rows), so each set is solved four constraints per instruction: a
// horizontal pair's two points are split into lanes by i8x16.shuffle and
// woven back after. A torn constraint stays in its lane with a factor of 0, so
// no lane branches. The collisions push every point out of the ball (when the
// cloth was dropped on one) and up onto the floor it rests on, four points at
// a time by lane masks.
//
// Drawn by the module: the world turned 0.5 about the vertical (the sheet
// seen a little from the side), each point projected in perspective (the
// camera at distance D, wheel to change it), shaded by its normal against a
// light (Gouraud: the shade is interpolated); the ball drawn first, then each
// cell whose four constraints hold as two triangles, into a z-buffer, the
// front teal and the back amber; pinned points are dots. The rasterizer steps
// each triangle's barycentric coordinates across a row (three adds a pixel).
//
// A drag with the main button grabs the nearest point (within 30 pixels) and
// pulls it along at its depth; the secondary button cuts every constraint
// whose middle passes within 8 pixels of the pointer.
//
// Exports (demo.map): demo_init, demo_theme, demo_pointer, demo_wheel,
// demo_command (1: a new cloth, as it was, 3: pause or resume, 10 / 11 / 12:
// no wind / a breeze / a storm, 20 / 21: a new cloth hanging / dropped on a
// ball, 30 / 31 / 32: the moon's gravity / the earth's / heavy) and
// demo_frame, which returns the constraints solved (24 passes over 20,352,
// torn ones included, 0 when paused) for the figures.
// =============================================================================

BSS
.p2align 4
cloth:                  // thirteen arrays of 10,560 points (80 rows of 132: columns 128..131 pad
    .skip 549120        // the last SIMD groups), each 42,240 bytes after the one before: x +0,
ENDDATA cloth           // y +42240, z +84480; old x +126720, y +168960, z +211200; inverse mass
                        // +253440; the horizontal constraint to the right +295680 and the vertical
                        // one below +337920 (1.0 holds, 0.0 torn); screen x +380160, y +422400,
                        // depth +464640; shade +506880
.p2align 4
rows:                   // this frame's wind on each row (f32, already times a substep's dt^2)
    .skip 320
ENDDATA rows
.p2align 4
cols:                   // and its factor on each column (f32): the wind on a point is the product
    .skip 512
ENDDATA cols
.p2align 4
state:                  // +0 width, +4 height, +8 paused, +12 dark, +16 frames, +20 wind (0..2),
    .skip 192           // +24 the scene (0 hanging, 1 on the ball), +28 the grabbed point (-1:
ENDDATA state           // none), +32 its inverse mass, +36 its depth, +40 the pointer's x, +44 y
                        // (f32), +48 its buttons, +52 the camera's distance, +56 the focal length,
                        // +60 gravity (f32, times a substep's dt^2); colours as f32 R, G, B: +64
                        // the front, +76 the back, +88 the pins, +104 the ball; +100 the
                        // background pixel; +120 the ball's collision radius, +124 its drawn
                        // radius (0 both: no ball). Past the 128 bytes demo_init clears: +128
                        // the heap (where the z-buffer and the frame live: the memory's end at
                        // the first demo_init), +132 the frame's address, +136 the z-buffer's,
                        // +140 the page's width (demo_init's)

// FRAME, ZBUF: the frame's and the z-buffer's addresses (layout() sets them).
.macro FRAME
    ADDRESS state
    i32.load 132
.endm
.macro ZBUF
    ADDRESS state
    i32.load 136
.endm

// SPLAT value: an f32x4 of four copies of a constant.
.macro SPLAT value
    f32.const \value
    f32x4.splat
.endm

// EVEN a, b / ODD a, b: lanes 0 and 2 of a then of b / lanes 1 and 3 (the left
// and the right points of four horizontal pairs, from eight points in a row).
.macro EVEN a, b
    local.get \a
    local.get \b
    i8x16.shuffle 0, 1, 2, 3, 8, 9, 10, 11, 16, 17, 18, 19, 24, 25, 26, 27
.endm
.macro ODD a, b
    local.get \a
    local.get \b
    i8x16.shuffle 4, 5, 6, 7, 12, 13, 14, 15, 20, 21, 22, 23, 28, 29, 30, 31
.endm

// WEAVE_LO a, b / WEAVE_HI a, b: the four points of pairs 0 and 1 / 2 and 3 in
// row order again (a0, b0, a1, b1 / a2, b2, a3, b3).
.macro WEAVE_LO a, b
    local.get \a
    local.get \b
    i8x16.shuffle 0, 1, 2, 3, 16, 17, 18, 19, 4, 5, 6, 7, 20, 21, 22, 23
.endm
.macro WEAVE_HI a, b
    local.get \a
    local.get \b
    i8x16.shuffle 8, 9, 10, 11, 24, 25, 26, 27, 12, 13, 14, 15, 28, 29, 30, 31
.endm

// -----------------------------------------------------------------------------
// SOLVE4: four distance constraints at once, between points a and b (v128
// locals ax ay az aw / bx by bz bw: coordinates and inverse masses) with
// alive al (1.0 or 0.0). d = b - a, len = sqrt((dx^2 + dy^2) + dz^2); al
// becomes 0 where len > 3 rest (torn for good); k = al (len - rest) / (len +
// 1e-9); inv = 1 / max(wa + wb, 1); a += d (k wa) inv, b -= d (k wb) inv.
// The rest length is 2 / 127. Scratch locals: dx dy dz len k ca cb.
// -----------------------------------------------------------------------------
.macro SOLVE4 ax, ay, az, aw, bx, by, bz, bw, al, dx, dy, dz, len, k, ca, cb
    local.get \bx
    local.get \ax
    f32x4.sub
    local.set \dx
    local.get \by
    local.get \ay
    f32x4.sub
    local.set \dy
    local.get \bz
    local.get \az
    f32x4.sub
    local.set \dz
    local.get \dx
    local.get \dx
    f32x4.mul
    local.get \dy
    local.get \dy
    f32x4.mul
    f32x4.add
    local.get \dz
    local.get \dz
    f32x4.mul
    f32x4.add
    f32x4.sqrt
    local.set \len
    local.get \al
    local.get \len
    SPLAT 0x1.83060cp-5          // 3 rest: the tearing length
    f32x4.le
    v128.and
    local.set \al
    local.get \al
    local.get \len
    SPLAT 0x1.020408p-6          // rest: 2 / 127
    f32x4.sub
    local.get \len
    SPLAT 0x1.12e0bep-30         // 1e-9: no 0 / 0 where two points meet
    f32x4.add
    f32x4.div
    f32x4.mul
    local.set \k
    SPLAT 1.0
    local.get \aw
    local.get \bw
    f32x4.add
    SPLAT 1.0
    f32x4.max
    f32x4.div
    local.set \cb               // 1 / max(wa + wb, 1) for now
    local.get \k
    local.get \aw
    f32x4.mul
    local.get \cb
    f32x4.mul
    local.set \ca
    local.get \k
    local.get \bw
    f32x4.mul
    local.get \cb
    f32x4.mul
    local.set \cb
    local.get \ax
    local.get \dx
    local.get \ca
    f32x4.mul
    f32x4.add
    local.set \ax
    local.get \ay
    local.get \dy
    local.get \ca
    f32x4.mul
    f32x4.add
    local.set \ay
    local.get \az
    local.get \dz
    local.get \ca
    f32x4.mul
    f32x4.add
    local.set \az
    local.get \bx
    local.get \dx
    local.get \cb
    f32x4.mul
    f32x4.sub
    local.set \bx
    local.get \by
    local.get \dy
    local.get \cb
    f32x4.mul
    f32x4.sub
    local.set \by
    local.get \bz
    local.get \dz
    local.get \cb
    f32x4.mul
    f32x4.sub
    local.set \bz
.endm

// -----------------------------------------------------------------------------
// sin_poly(x) -> sin x, to about 2e-4 (as the swarm's and the galaxy's).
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

// -----------------------------------------------------------------------------
// reset(): a sheet 2 units wide at rest, every constraint holding (but the
// right one of the last column and the lower ones of the last row: they join
// nothing). Hanging (state+24 = 0): its top row at y = 0.65, in the plane z =
// 0, pinned along the top. On the ball (1): flat at y = 0.55, its rows along
// z, nothing pinned. The padding columns are pinned and hold nothing, so
// solving them moves nothing.
// Locals: 0 the point's address, 1 its row, 2 its column, 3 a value.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION reset, () -> ()
    .local i32, i32, i32, f32
    ADDRESS cloth
    i32.const 0
    i32.const 549120
    memory.fill 0
    ADDRESS cloth
    local.set 0
    i32.const 0
    local.set 1
    loop                        // each row
        i32.const 0
        local.set 2
        loop                    // each of its 128 columns
            local.get 0         // x = -1 + column spacing
            local.get 2
            f32.convert_i32_s
            f32.const 0x1.020408p-6
            f32.mul
            f32.const -1.0
            f32.add
            local.tee 3
            f32.store 0
            local.get 0
            local.get 3
            f32.store 126720
            ADDRESS state
            i32.load 24
            if                  // on the ball: flat at y = 0.55, rows along z, centred
                local.get 0
                f32.const 0x1.19999ap-1      // 0.55
                f32.store 42240
                local.get 0
                f32.const 0x1.19999ap-1
                f32.store 168960
                local.get 0
                local.get 1
                f32.convert_i32_s
                f32.const 0x1.020408p-6
                f32.mul
                f32.const -0x1.3e7cfap-1     // -(79 rows of spacing) / 2
                f32.add
                local.tee 3
                f32.store 84480
                local.get 0
                local.get 3
                f32.store 211200
            else                // hanging: y = 0.65 - row spacing, in the plane z = 0
                local.get 0
                f32.const 0x1.4cccccp-1
                local.get 1
                f32.convert_i32_s
                f32.const 0x1.020408p-6
                f32.mul
                f32.sub
                local.tee 3
                f32.store 42240
                local.get 0
                local.get 3
                f32.store 168960
            end_if
            // Inverse mass 1, or 0 on the pinned points: the top row while hanging.
            local.get 0
            local.get 1
            i32.eqz
            ADDRESS state
            i32.load 24
            i32.eqz
            i32.and
            if f32
                f32.const 0.0
            else
                f32.const 1.0
            end_if
            f32.store 253440
            local.get 0         // the constraint to the right holds, but from the last column
            local.get 2
            i32.const 127
            i32.lt_s
            f32.convert_i32_s
            f32.store 295680
            local.get 0         // the one below holds, but from the last row
            local.get 1
            i32.const 79
            i32.lt_s
            f32.convert_i32_s
            f32.store 337920
            local.get 0
            i32.const 4
            i32.add
            local.set 0
            local.get 2
            i32.const 1
            i32.add
            local.tee 2
            i32.const 128
            i32.lt_s
            br_if 0
        end_loop
        local.get 0             // over the four padding points (all zero: pinned, holding nothing)
        i32.const 16
        i32.add
        local.set 0
        local.get 1
        i32.const 1
        i32.add
        local.tee 1
        i32.const 80
        i32.lt_s
        br_if 0
    end_loop
    ADDRESS state
    i32.const -1
    i32.store 28
ENDFUNCTION reset

// -----------------------------------------------------------------------------
// wind_rows(): this frame's wind, along +z: on each row, already times a
// substep's dt^2, strength (0.6 + 0.4 sin(1.7 t + 0.23 row)) (0.8 + 0.2 sin(0.37
// t)), the strength 0, 4 or 10 (times dt^2, dt = 1/480) by mode; on each
// column a factor 0.7 + 0.3 sin(1.3 t + 0.17 column); t the time in seconds
// (frames / 60). A point's wind is its row's times its column's: waves both
// ways, so the sheet billows instead of tilting.
// Locals: 0 the row, 1 t, 2 the strength, 3 the gust (the second factor).
// -----------------------------------------------------------------------------
LOCAL_FUNCTION wind_rows, () -> ()
    .local i32, f32, f32, f32
    ADDRESS state
    i32.load 16
    f32.convert_i32_s
    f32.const 0x1.111112p-6      // 1 / 60
    f32.mul
    local.set 1
    f32.const 0.0
    local.set 2
    ADDRESS state
    i32.load 20
    i32.const 1
    i32.eq
    if
        f32.const 0x1.234568p-16     // 4 / 230400 (a substep's dt^2)
        local.set 2
    end_if
    ADDRESS state
    i32.load 20
    i32.const 2
    i32.eq
    if
        f32.const 0x1.6c16c2p-15     // 10 / 230400
        local.set 2
    end_if
    f32.const 0x1.99999ap-1      // 0.8
    f32.const 0x1.99999ap-3      // 0.2
    local.get 1
    f32.const 0x1.7ae148p-2      // 0.37
    f32.mul
    CALL sin_poly
    f32.mul
    f32.add
    local.set 3
    i32.const 0
    local.set 0
    loop
        ADDRESS rows
        local.get 0
        i32.const 2
        i32.shl
        i32.add
        local.get 2
        f32.const 0x1.333334p-1      // 0.6
        f32.const 0x1.99999ap-2      // 0.4
        local.get 1
        f32.const 0x1.b33334p0       // 1.7
        f32.mul
        local.get 0
        f32.convert_i32_s
        f32.const 0x1.d70a3ep-3      // 0.23
        f32.mul
        f32.add
        CALL sin_poly
        f32.mul
        f32.add
        f32.mul
        local.get 3
        f32.mul
        f32.store 0
        local.get 0
        i32.const 1
        i32.add
        local.tee 0
        i32.const 80
        i32.lt_s
        br_if 0
    end_loop
    // The columns: 0.7 + 0.3 sin(1.3 t + 0.17 column), a wave moving across.
    i32.const 0
    local.set 0
    loop
        ADDRESS cols
        local.get 0
        i32.const 2
        i32.shl
        i32.add
        f32.const 0x1.666666p-1      // 0.7
        f32.const 0x1.333334p-2      // 0.3
        local.get 1
        f32.const 0x1.4cccccp0       // 1.3
        f32.mul
        local.get 0
        f32.convert_i32_s
        f32.const 0x1.5c28f6p-3      // 0.17
        f32.mul
        f32.add
        CALL sin_poly
        f32.mul
        f32.add
        f32.store 0
        local.get 0
        i32.const 1
        i32.add
        local.tee 0
        i32.const 128
        i32.lt_s
        br_if 0
    end_loop
ENDFUNCTION wind_rows

// -----------------------------------------------------------------------------
// verlet(): one substep (an eighth of a frame) for every point, four at a
// time: v = (p - old) 0.99^(1/8), old = p, then x += vx w, y += (vy + g) w,
// z += (vz + wind) w, g = -gravity dt^2 (dt = 1/480), the wind its row's
// times its column's, w the inverse mass (0 keeps a pinned point where it
// is).
// Locals: 0 the address, 1 the row, 2 the row's end; v128 3 damping, 4 g,
// 5 the row's wind, 6 w, 7 a value; 8 the columns' factors' address.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION verlet, () -> ()
    .local i32, i32, i32, v128, v128, v128, v128, v128, i32
    SPLAT 0x1.ff5b7p-1           // 0.99^(1/8): 0.99 a frame over its 8 substeps
    local.set 3
    ADDRESS state               // gravity times a substep's dt^2 (moon, earth or heavy)
    f32.load 60
    f32x4.splat
    local.set 4
    ADDRESS cloth
    local.set 0
    i32.const 0
    local.set 1
    loop                        // each row
        ADDRESS rows
        local.get 1
        i32.const 2
        i32.shl
        i32.add
        f32.load 0
        f32x4.splat
        local.set 5
        ADDRESS cols
        local.set 8
        local.get 0
        i32.const 512
        i32.add
        local.set 2
        loop                    // its 128 points, four at a time
            local.get 0
            v128.load 253440
            local.set 6
            local.get 0         // x
            local.get 0
            v128.load 0
            local.tee 7
            local.get 7
            local.get 0
            v128.load 126720
            f32x4.sub
            local.get 3
            f32x4.mul
            local.get 6
            f32x4.mul
            f32x4.add
            v128.store 0
            local.get 0
            local.get 7
            v128.store 126720
            local.get 0         // y
            local.get 0
            v128.load 42240
            local.tee 7
            local.get 7
            local.get 0
            v128.load 168960
            f32x4.sub
            local.get 3
            f32x4.mul
            local.get 4
            f32x4.add
            local.get 6
            f32x4.mul
            f32x4.add
            v128.store 42240
            local.get 0
            local.get 7
            v128.store 168960
            local.get 0         // z
            local.get 0
            v128.load 84480
            local.tee 7
            local.get 7
            local.get 0
            v128.load 211200
            f32x4.sub
            local.get 3
            f32x4.mul
            local.get 5
            local.get 8
            v128.load 0         // the four columns' factors
            f32x4.mul
            f32x4.add
            local.get 6
            f32x4.mul
            f32x4.add
            v128.store 84480
            local.get 0
            local.get 7
            v128.store 211200
            local.get 8
            i32.const 16
            i32.add
            local.set 8
            local.get 0
            i32.const 16
            i32.add
            local.tee 0
            local.get 2
            i32.lt_u
            br_if 0
        end_loop
        local.get 0             // past the row's padding
        i32.const 16
        i32.add
        local.set 0
        local.get 1
        i32.const 1
        i32.add
        local.tee 1
        i32.const 80
        i32.lt_s
        br_if 0
    end_loop
ENDFUNCTION verlet

// -----------------------------------------------------------------------------
// solve_h(start): the horizontal constraints from even columns (start 0) or
// odd ones (start 4, a byte offset: one point on), every row, eight points
// (four pairs) at a time: a pair's left points are the even lanes of two
// loads, its right points the odd ones; woven back after, with each pair's
// alive (from its left point) back in place among the others'.
// Locals: 0 the group's address, 1 the row's end, 2 the rows' end; v128
// 3..10 ax ay az aw bx by bz bw, 11 alive, 12..18 scratch, 19 20 two loads.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION solve_h, (i32) -> ()
    .local i32, i32, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128
    ADDRESS cloth
    local.get 0
    i32.add
    local.set 0                 // the first group, the start's offset in
    local.get 0
    i32.const 42240             // the rows' end: 80 rows of 528 bytes
    i32.add
    local.set 2
    loop                        // each row
        local.get 0
        i32.const 512
        i32.add
        local.set 1
        loop                    // its 16 groups of 8 points
            local.get 0
            v128.load 0
            local.set 19
            local.get 0
            v128.load 16
            local.set 20
            EVEN 19, 20
            local.set 3
            ODD 19, 20
            local.set 7
            local.get 0
            v128.load 42240
            local.set 19
            local.get 0
            v128.load 42256
            local.set 20
            EVEN 19, 20
            local.set 4
            ODD 19, 20
            local.set 8
            local.get 0
            v128.load 84480
            local.set 19
            local.get 0
            v128.load 84496
            local.set 20
            EVEN 19, 20
            local.set 5
            ODD 19, 20
            local.set 9
            local.get 0
            v128.load 253440
            local.set 19
            local.get 0
            v128.load 253456
            local.set 20
            EVEN 19, 20
            local.set 6
            ODD 19, 20
            local.set 10
            local.get 0
            v128.load 295680
            local.set 19
            local.get 0
            v128.load 295696
            local.set 20
            EVEN 19, 20
            local.set 11
            SOLVE4 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18
            local.get 0
            WEAVE_LO 3, 7
            v128.store 0
            local.get 0
            WEAVE_HI 3, 7
            v128.store 16
            local.get 0
            WEAVE_LO 4, 8
            v128.store 42240
            local.get 0
            WEAVE_HI 4, 8
            v128.store 42256
            local.get 0
            WEAVE_LO 5, 9
            v128.store 84480
            local.get 0
            WEAVE_HI 5, 9
            v128.store 84496
            ODD 19, 20          // the other pairs' alive, unchanged, beside this set's
            local.set 12
            local.get 0
            WEAVE_LO 11, 12
            v128.store 295680
            local.get 0
            WEAVE_HI 11, 12
            v128.store 295696
            local.get 0
            i32.const 32
            i32.add
            local.tee 0
            local.get 1
            i32.lt_u
            br_if 0
        end_loop
        local.get 0             // past the padding to the next row
        i32.const 16
        i32.add
        local.tee 0
        local.get 2
        i32.lt_u
        br_if 0
    end_loop
ENDFUNCTION solve_h

// -----------------------------------------------------------------------------
// solve_v(first): the vertical constraints from rows first, first + 2, ...
// (even rows 0..78 or odd rows 1..77) to the row below, four columns at a
// time: straight loads, no shuffles.
// Locals: 1 the group's address, 2 the row's end, 3 the rows' end; v128 4..11
// ax ay az aw bx by bz bw, 12 alive, 13..19 scratch.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION solve_v, (i32) -> ()
    .local i32, i32, i32, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128
    ADDRESS cloth
    local.get 0
    i32.const 528
    i32.mul
    i32.add
    local.set 1
    ADDRESS cloth
    i32.const 41712             // row 79's start: no constraint goes below it
    i32.add
    local.set 3
    loop                        // each row of the set
        local.get 1
        i32.const 512
        i32.add
        local.set 2
        loop                    // its 128 columns, four at a time
            local.get 1
            v128.load 0
            local.set 4
            local.get 1
            v128.load 42240
            local.set 5
            local.get 1
            v128.load 84480
            local.set 6
            local.get 1
            v128.load 253440
            local.set 7
            local.get 1
            v128.load 528
            local.set 8
            local.get 1
            v128.load 42768
            local.set 9
            local.get 1
            v128.load 85008
            local.set 10
            local.get 1
            v128.load 253968
            local.set 11
            local.get 1
            v128.load 337920
            local.set 12
            SOLVE4 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19
            local.get 1
            local.get 4
            v128.store 0
            local.get 1
            local.get 5
            v128.store 42240
            local.get 1
            local.get 6
            v128.store 84480
            local.get 1
            local.get 8
            v128.store 528
            local.get 1
            local.get 9
            v128.store 42768
            local.get 1
            local.get 10
            v128.store 85008
            local.get 1
            local.get 12
            v128.store 337920
            local.get 1
            i32.const 16
            i32.add
            local.tee 1
            local.get 2
            i32.lt_u
            br_if 0
        end_loop
        local.get 1             // two rows on: past the padding and the row the set skips
        i32.const 544
        i32.add
        local.tee 1
        local.get 3
        i32.lt_u
        br_if 0
    end_loop
ENDFUNCTION solve_v

// -----------------------------------------------------------------------------
// pull(): while the main button holds a grabbed point, it goes where the
// pointer is, at the depth it was grabbed at, and is at rest there: in the
// view xr = (px - w/2) d / f, y = (h/2 - py) d / f, zr = d - D; turned back
// into the world, x = c xr - s zr, z = s xr + c zr (the view's 0.5 undone).
// Locals: 0 the point's address, 1 d / f, 2 xr, 3 zr.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION pull, () -> ()
    .local i32, f32, f32, f32
    ADDRESS state
    i32.load 28
    i32.const 0
    i32.lt_s
    if
        return
    end_if
    ADDRESS cloth
    ADDRESS state
    i32.load 28
    i32.const 2
    i32.shl
    i32.add
    local.set 0
    ADDRESS state
    f32.load 36
    ADDRESS state
    f32.load 56
    f32.div
    local.set 1
    ADDRESS state               // in the view: xr, and zr = d - D
    f32.load 40
    ADDRESS state
    i32.load 0
    f32.convert_i32_s
    f32.const 0.5
    f32.mul
    f32.sub
    local.get 1
    f32.mul
    local.set 2
    ADDRESS state
    f32.load 36
    ADDRESS state
    f32.load 52
    f32.sub
    local.set 3
    local.get 0                 // turned back: x = c xr - s zr, z = s xr + c zr
    f32.const 0x1.c1528p-1
    local.get 2
    f32.mul
    f32.const 0x1.eaee88p-2
    local.get 3
    f32.mul
    f32.sub
    f32.store 0
    local.get 0
    ADDRESS state
    i32.load 4
    f32.convert_i32_s
    f32.const 0.5
    f32.mul
    ADDRESS state
    f32.load 44
    f32.sub
    local.get 1
    f32.mul
    f32.store 42240
    local.get 0
    f32.const 0x1.eaee88p-2
    local.get 2
    f32.mul
    f32.const 0x1.c1528p-1
    local.get 3
    f32.mul
    f32.add
    f32.store 84480
    local.get 0
    local.get 0
    f32.load 0
    f32.store 126720
    local.get 0
    local.get 0
    f32.load 42240
    f32.store 168960
    local.get 0
    local.get 0
    f32.load 84480
    f32.store 211200
ENDFUNCTION pull

// -----------------------------------------------------------------------------
// cut(): every constraint whose middle (on screen, from the last projection)
// is within 8 pixels of the pointer tears: 8 pixels of the page's frame, as
// many more as the frame is wider (a full screen's hand cuts as wide a path).
// Locals: 0 a point's address, 1 its row, 2 its column; f32 3 the pointer's
// x, 4 its y, 5 a distance, 6 the reach squared (64 times the scale squared).
// -----------------------------------------------------------------------------
LOCAL_FUNCTION cut, () -> ()
    .local i32, i32, i32, f32, f32, f32, f32
    ADDRESS state
    i32.load 0
    f32.convert_i32_s
    ADDRESS state
    i32.load 140
    f32.convert_i32_s
    f32.div                     // the frame's width over the page's (1 there)
    local.tee 6
    local.get 6
    f32.mul
    f32.const 64.0
    f32.mul
    local.set 6
    ADDRESS state
    f32.load 40
    local.set 3
    ADDRESS state
    f32.load 44
    local.set 4
    ADDRESS cloth
    local.set 0
    i32.const 0
    local.set 1
    loop
        i32.const 0
        local.set 2
        loop
            // To the right: the middle of this point and the next on screen.
            local.get 2
            i32.const 127
            i32.lt_s
            if
                local.get 0
                f32.load 380160
                local.get 0
                f32.load 380164
                f32.add
                f32.const 0.5
                f32.mul
                local.get 3
                f32.sub
                local.tee 5
                local.get 5
                f32.mul
                local.get 0
                f32.load 422400
                local.get 0
                f32.load 422404
                f32.add
                f32.const 0.5
                f32.mul
                local.get 4
                f32.sub
                local.tee 5
                local.get 5
                f32.mul
                f32.add
                local.get 6
                f32.le
                if
                    local.get 0
                    f32.const 0.0
                    f32.store 295680
                end_if
            end_if
            // Below: this point and the one under it.
            local.get 1
            i32.const 79
            i32.lt_s
            if
                local.get 0
                f32.load 380160
                local.get 0
                f32.load 380688
                f32.add
                f32.const 0.5
                f32.mul
                local.get 3
                f32.sub
                local.tee 5
                local.get 5
                f32.mul
                local.get 0
                f32.load 422400
                local.get 0
                f32.load 422928
                f32.add
                f32.const 0.5
                f32.mul
                local.get 4
                f32.sub
                local.tee 5
                local.get 5
                f32.mul
                f32.add
                local.get 6
                f32.le
                if
                    local.get 0
                    f32.const 0.0
                    f32.store 337920
                end_if
            end_if
            local.get 0
            i32.const 4
            i32.add
            local.set 0
            local.get 2
            i32.const 1
            i32.add
            local.tee 2
            i32.const 128
            i32.lt_s
            br_if 0
        end_loop
        local.get 0
        i32.const 16
        i32.add
        local.set 0
        local.get 1
        i32.const 1
        i32.add
        local.tee 1
        i32.const 80
        i32.lt_s
        br_if 0
    end_loop
ENDFUNCTION cut

// -----------------------------------------------------------------------------
// project(): each point on screen, the world seen turned 0.5 about y (xr = c x
// + s z, zr = c z - s x; perspective: depth d = zr + D, x' = w/2 + xr f / d,
// y' = h/2 - y f / d) and its shade: the normal from its neighbours
// (right minus left, cross below minus above; the edge's own point where a
// neighbour is missing), 0.35 + 0.65 |n . light| / |n|, the light from the
// upper left, towards the cloth.
// Locals: 0 the address, 1 the row, 2 the column, 3 the left neighbour's
// offset, 4 the right's, 5 above, 6 below; f32 7 8 9 u (along the row),
// 10 11 12 v (down the column), 13 14 15 n, 16 f / d.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION project, () -> ()
    .local i32, i32, i32, i32, i32, i32, i32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32
    ADDRESS cloth
    local.set 0
    i32.const 0
    local.set 1
    loop
        i32.const 0
        local.set 2
        loop
            local.get 0         // the view turned 0.5 about y (xr = c x + s z, zr = c z - s x):
            f32.const 0x1.c1528p-1       // the depth zr + D first
            local.get 0
            f32.load 84480
            f32.mul
            f32.const 0x1.eaee88p-2
            local.get 0
            f32.load 0
            f32.mul
            f32.sub
            ADDRESS state
            f32.load 52
            f32.add
            f32.store 464640
            ADDRESS state
            f32.load 56
            local.get 0
            f32.load 464640
            f32.div
            local.set 16
            local.get 0
            ADDRESS state
            i32.load 0
            f32.convert_i32_s
            f32.const 0.5
            f32.mul
            f32.const 0x1.c1528p-1       // xr = cos 0.5 x + sin 0.5 z
            local.get 0
            f32.load 0
            f32.mul
            f32.const 0x1.eaee88p-2
            local.get 0
            f32.load 84480
            f32.mul
            f32.add
            local.get 16
            f32.mul
            f32.add
            f32.store 380160
            local.get 0
            ADDRESS state
            i32.load 4
            f32.convert_i32_s
            f32.const 0.5
            f32.mul
            local.get 0
            f32.load 42240
            local.get 16
            f32.mul
            f32.sub
            f32.store 422400
            // The neighbours' byte offsets: a comparison (0 or 1) times the step, so an
            // edge point uses itself where it has no neighbour on that side.
            local.get 2
            i32.const 0
            i32.gt_s
            i32.const -4
            i32.mul
            local.set 3
            local.get 2
            i32.const 127
            i32.lt_s
            i32.const 4
            i32.mul
            local.set 4
            local.get 1
            i32.const 0
            i32.gt_s
            i32.const -528
            i32.mul
            local.set 5
            local.get 1
            i32.const 79
            i32.lt_s
            i32.const 528
            i32.mul
            local.set 6
            // u = right - left, v = below - above.
            local.get 0
            local.get 4
            i32.add
            f32.load 0
            local.get 0
            local.get 3
            i32.add
            f32.load 0
            f32.sub
            local.set 7
            local.get 0
            local.get 4
            i32.add
            f32.load 42240
            local.get 0
            local.get 3
            i32.add
            f32.load 42240
            f32.sub
            local.set 8
            local.get 0
            local.get 4
            i32.add
            f32.load 84480
            local.get 0
            local.get 3
            i32.add
            f32.load 84480
            f32.sub
            local.set 9
            local.get 0
            local.get 6
            i32.add
            f32.load 0
            local.get 0
            local.get 5
            i32.add
            f32.load 0
            f32.sub
            local.set 10
            local.get 0
            local.get 6
            i32.add
            f32.load 42240
            local.get 0
            local.get 5
            i32.add
            f32.load 42240
            f32.sub
            local.set 11
            local.get 0
            local.get 6
            i32.add
            f32.load 84480
            local.get 0
            local.get 5
            i32.add
            f32.load 84480
            f32.sub
            local.set 12
            // n = u x v
            local.get 8
            local.get 12
            f32.mul
            local.get 9
            local.get 11
            f32.mul
            f32.sub
            local.set 13
            local.get 9
            local.get 10
            f32.mul
            local.get 7
            local.get 12
            f32.mul
            f32.sub
            local.set 14
            local.get 7
            local.get 11
            f32.mul
            local.get 8
            local.get 10
            f32.mul
            f32.sub
            local.set 15
            // shade = 0.35 + 0.65 |n . L| / max(|n|, 1e-9)
            local.get 0
            f32.const 0x1.666666p-2      // 0.35
            f32.const 0x1.4cccccp-1      // 0.65
            local.get 13
            f32.const 0x1.65ef5cp-2      // the light: (0.35, 0.55, -0.76), normalized
            f32.mul
            local.get 14
            f32.const 0x1.193c1p-1
            f32.mul
            f32.add
            local.get 15
            f32.const -0x1.849d7ap-1
            f32.mul
            f32.add
            f32.abs
            local.get 13
            local.get 13
            f32.mul
            local.get 14
            local.get 14
            f32.mul
            f32.add
            local.get 15
            local.get 15
            f32.mul
            f32.add
            f32.sqrt
            f32.const 0x1.12e0bep-30     // 1e-9
            f32.max
            f32.div
            f32.mul
            f32.add
            f32.store 506880
            local.get 0
            i32.const 4
            i32.add
            local.set 0
            local.get 2
            i32.const 1
            i32.add
            local.tee 2
            i32.const 128
            i32.lt_s
            br_if 0
        end_loop
        local.get 0
        i32.const 16
        i32.add
        local.set 0
        local.get 1
        i32.const 1
        i32.add
        local.tee 1
        i32.const 80
        i32.lt_s
        br_if 0
    end_loop
ENDFUNCTION project

// -----------------------------------------------------------------------------
// collide(): every point out of the ball and above the floor, four at a time,
// branch-free (bitselect keeps an untouched point's bits exactly). The ball,
// centre (0, -0.15, 0), radius state+120 (0.5 on the ball, 0 while hanging:
// then no point is inside): d = p - c, inside where (dx^2 + dy^2) + dz^2 +
// 1e-12 < r^2, moved to c + d r / |d|. The floor, y = -0.65 (where the ball
// rests): below it, y = -0.65, and the old position takes the new x, z and the
// floor's y, so a point on the floor stops (friction, of a kind).
// Locals: 0 the address, 1 the row, 2 the row's end; v128 3 dx, 4 dy, 5 dz,
// 6 the mask, 7 r / |d|, 8 r^2, 9 r, 10 the floor.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION collide, () -> ()
    .local i32, i32, i32, v128, v128, v128, v128, v128, v128, v128, v128
    ADDRESS state
    f32.load 120
    f32x4.splat
    local.tee 9
    local.get 9
    f32x4.mul
    local.set 8
    SPLAT -0x1.4cccccp-1         // -0.65
    local.set 10
    ADDRESS cloth
    local.set 0
    i32.const 0
    local.set 1
    loop                        // each row
        local.get 0
        i32.const 512
        i32.add
        local.set 2
        loop                    // four points at a time
            local.get 0
            v128.load 0
            local.set 3
            local.get 0
            v128.load 42240
            SPLAT 0x1.333334p-3          // + 0.15: y - the ball's centre
            f32x4.add
            local.set 4
            local.get 0
            v128.load 84480
            local.set 5
            local.get 3
            local.get 3
            f32x4.mul
            local.get 4
            local.get 4
            f32x4.mul
            f32x4.add
            local.get 5
            local.get 5
            f32x4.mul
            f32x4.add
            SPLAT 0x1.197998p-40         // 1e-12: never 0 / 0
            f32x4.add
            local.tee 7
            local.get 8
            f32x4.lt
            local.set 6
            local.get 9
            local.get 7
            f32x4.sqrt
            f32x4.div
            local.set 7
            local.get 0         // x: inside, d r / |d|
            local.get 3
            local.get 7
            f32x4.mul
            local.get 0
            v128.load 0
            local.get 6
            v128.bitselect
            v128.store 0
            local.get 0         // y: inside, d r / |d| - 0.15
            local.get 4
            local.get 7
            f32x4.mul
            SPLAT -0x1.333334p-3
            f32x4.add
            local.get 0
            v128.load 42240
            local.get 6
            v128.bitselect
            v128.store 42240
            local.get 0         // z
            local.get 5
            local.get 7
            f32x4.mul
            local.get 0
            v128.load 84480
            local.get 6
            v128.bitselect
            v128.store 84480
            // The floor: below it, on it, and the old position with it.
            local.get 0
            v128.load 42240
            local.get 10
            f32x4.lt
            local.set 6
            local.get 0
            local.get 10
            local.get 0
            v128.load 42240
            local.get 6
            v128.bitselect
            v128.store 42240
            local.get 0
            local.get 10
            local.get 0
            v128.load 168960
            local.get 6
            v128.bitselect
            v128.store 168960
            local.get 0
            local.get 0
            v128.load 0
            local.get 0
            v128.load 126720
            local.get 6
            v128.bitselect
            v128.store 126720
            local.get 0
            local.get 0
            v128.load 84480
            local.get 0
            v128.load 211200
            local.get 6
            v128.bitselect
            v128.store 211200
            local.get 0
            i32.const 16
            i32.add
            local.tee 0
            local.get 2
            i32.lt_u
            br_if 0
        end_loop
        local.get 0
        i32.const 16
        i32.add
        local.set 0
        local.get 1
        i32.const 1
        i32.add
        local.tee 1
        i32.const 80
        i32.lt_s
        br_if 0
    end_loop
ENDFUNCTION collide

// -----------------------------------------------------------------------------
// ball(): the ball, when there is one, into the frame where nearer than the
// z-buffer: its centre seen at depth D (it is on the view's axis), radius r f
// / D pixels with r the drawn radius (state+124, 0.5: the cloth collides at
// 0.53, so it lies in front of this surface); each pixel of that disc with
// q = (dx^2 + dy^2) / rp^2 < 1 is on its front at depth D - r sqrt(1 - q),
// shaded 0.35 + 0.65 max(0, n . light) with n = (dx, -dy, sqrt(1 - q)) in the
// view and the light (-0.4, 0.6, 0.69).
// Locals: 0 x, 1 y, 2 x0, 3 x1, 4 y1, 5 the pixel's offset; f32 6 the centre's
// screen x, 7 its y, 8 rp, 9 dx, 10 dy, 11 nz, 12 the depth, 13 the shade.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION ball, () -> ()
    .local i32, i32, i32, i32, i32, i32, f32, f32, f32, f32, f32, f32, f32, f32, i32, i32
    ZBUF                        // the z-buffer's and the frame's addresses, once a call
    local.set 14
    FRAME
    local.set 15
    ADDRESS state
    f32.load 124
    f32.const 0.0
    f32.eq
    if
        return
    end_if
    ADDRESS state
    i32.load 0
    f32.convert_i32_s
    f32.const 0.5
    f32.mul
    local.set 6
    ADDRESS state               // y: h/2 + 0.15 f / D
    i32.load 4
    f32.convert_i32_s
    f32.const 0.5
    f32.mul
    f32.const 0x1.333334p-3      // 0.15
    ADDRESS state
    f32.load 56
    f32.mul
    ADDRESS state
    f32.load 52
    f32.div
    f32.add
    local.set 7
    ADDRESS state               // rp = r f / D
    f32.load 124
    ADDRESS state
    f32.load 56
    f32.mul
    ADDRESS state
    f32.load 52
    f32.div
    local.set 8
    local.get 6
    local.get 8
    f32.sub
    f32.const 0.0
    f32.max
    i32.trunc_sat_f32_s
    local.set 2
    local.get 6
    local.get 8
    f32.add
    ADDRESS state
    i32.load 0
    i32.const 1
    i32.sub
    f32.convert_i32_s
    f32.min
    i32.trunc_sat_f32_s
    local.set 3
    local.get 7
    local.get 8
    f32.sub
    f32.const 0.0
    f32.max
    i32.trunc_sat_f32_s
    local.set 1
    local.get 7
    local.get 8
    f32.add
    ADDRESS state
    i32.load 4
    i32.const 1
    i32.sub
    f32.convert_i32_s
    f32.min
    i32.trunc_sat_f32_s
    local.set 4
    loop                        // each row of the box
        local.get 2
        local.set 0
        loop                    // each pixel
            local.get 0
            f32.convert_i32_s
            f32.const 0.5
            f32.add
            local.get 6
            f32.sub
            local.get 8
            f32.div
            local.set 9
            local.get 1
            f32.convert_i32_s
            f32.const 0.5
            f32.add
            local.get 7
            f32.sub
            local.get 8
            f32.div
            local.set 10
            f32.const 1.0
            local.get 9
            local.get 9
            f32.mul
            local.get 10
            local.get 10
            f32.mul
            f32.add
            f32.sub
            local.tee 11
            f32.const 0.0
            f32.gt
            if
                local.get 11
                f32.sqrt
                local.set 11
                ADDRESS state
                f32.load 52
                ADDRESS state
                f32.load 124
                local.get 11
                f32.mul
                f32.sub
                local.set 12
                local.get 1
                ADDRESS state
                i32.load 0
                i32.mul
                local.get 0
                i32.add
                i32.const 2
                i32.shl
                local.set 5
                local.get 12
                local.get 14
                local.get 5
                i32.add
                f32.load 0
                f32.lt
                if
                    local.get 14
                    local.get 5
                    i32.add
                    local.get 12
                    f32.store 0
                    f32.const 0x1.666666p-2      // 0.35 + 0.65 max(0, -0.4 dx - 0.6 dy + 0.69 nz)
                    f32.const 0x1.4cccccp-1
                    local.get 9
                    f32.const -0x1.99999ap-2     // -0.4
                    f32.mul
                    local.get 10
                    f32.const 0x1.333334p-1      // 0.6 (the y axis points down on screen)
                    f32.mul
                    f32.sub
                    local.get 11
                    f32.const 0x1.6147aep-1      // 0.69
                    f32.mul
                    f32.add
                    f32.const 0.0
                    f32.max
                    f32.mul
                    f32.add
                    local.set 13
                    local.get 15
                    local.get 5
                    i32.add
                    ADDRESS state
                    f32.load 104
                    local.get 13
                    f32.mul
                    i32.trunc_sat_f32_u
                    ADDRESS state
                    f32.load 108
                    local.get 13
                    f32.mul
                    i32.trunc_sat_f32_u
                    i32.const 8
                    i32.shl
                    i32.or
                    ADDRESS state
                    f32.load 112
                    local.get 13
                    f32.mul
                    i32.trunc_sat_f32_u
                    i32.const 16
                    i32.shl
                    i32.or
                    i32.const 0xFF000000
                    i32.or
                    i32.store 0
                end_if
            end_if
            local.get 0
            i32.const 1
            i32.add
            local.tee 0
            local.get 3
            i32.le_s
            br_if 0
        end_loop
        local.get 1
        i32.const 1
        i32.add
        local.tee 1
        local.get 4
        i32.le_s
        br_if 0
    end_loop
ENDFUNCTION ball

// -----------------------------------------------------------------------------
// tri(a, b, c): the triangle of the points at addresses a, b, c (in the cloth's
// arrays) into the frame, where it is nearer than the z-buffer: its bounding
// box, row by row; the barycentric coordinates computed at each row's first
// pixel centre (lambda_0 = ((x2 - x1)(py - y1) - (y2 - y1)(px - x1)) / area,
// and so on round), then stepped by their slopes, a pixel inside where all
// three are >= 0; depth and shade interpolated; the colour the front's where
// the screen area is positive, the back's where it is negative.
// Locals: f32 3 x0, 4 y0, 5 x1, 6 y1, 7 x2, 8 y2, 9 1 / area, 10 area; i32
// 11 min x, 12 max x, 13 min y, 14 max y, 15 x, 16 y, 17 the pixel's byte
// offset; f32 18 19 20 lambdas, 21 22 23 their slopes, 24 a depth, 25 a shade,
// 26 27 28 depths, 29 30 31 shades, 32 33 34 the colour, 35 px, 36 py.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION tri, (i32, i32, i32) -> ()
    .local f32, f32, f32, f32, f32, f32, f32, f32, i32, i32, i32, i32, i32, i32, i32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32, i32, i32
    ZBUF                        // the z-buffer's and the frame's addresses, once a call
    local.set 37
    FRAME
    local.set 38
    local.get 0
    f32.load 380160
    local.set 3
    local.get 0
    f32.load 422400
    local.set 4
    local.get 1
    f32.load 380160
    local.set 5
    local.get 1
    f32.load 422400
    local.set 6
    local.get 2
    f32.load 380160
    local.set 7
    local.get 2
    f32.load 422400
    local.set 8
    // area = (x1 - x0)(y2 - y0) - (y1 - y0)(x2 - x0); nothing to draw when it is (nearly) 0.
    local.get 5
    local.get 3
    f32.sub
    local.get 8
    local.get 4
    f32.sub
    f32.mul
    local.get 6
    local.get 4
    f32.sub
    local.get 7
    local.get 3
    f32.sub
    f32.mul
    f32.sub
    local.tee 10
    f32.abs
    f32.const 0x1.0c6f7ap-20     // 1e-6
    f32.lt
    if
        return
    end_if
    f32.const 1.0
    local.get 10
    f32.div
    local.set 9
    local.get 10
    f32.const 0.0
    f32.gt
    if                          // the front's colour, or the back's
        ADDRESS state
        f32.load 64
        local.set 32
        ADDRESS state
        f32.load 68
        local.set 33
        ADDRESS state
        f32.load 72
        local.set 34
    else
        ADDRESS state
        f32.load 76
        local.set 32
        ADDRESS state
        f32.load 80
        local.set 33
        ADDRESS state
        f32.load 84
        local.set 34
    end_if
    local.get 0
    f32.load 464640
    local.set 26
    local.get 1
    f32.load 464640
    local.set 27
    local.get 2
    f32.load 464640
    local.set 28
    local.get 0
    f32.load 506880
    local.set 29
    local.get 1
    f32.load 506880
    local.set 30
    local.get 2
    f32.load 506880
    local.set 31
    // The bounding box, inside the frame.
    local.get 3
    local.get 5
    f32.min
    local.get 7
    f32.min
    f32.floor
    f32.const 0.0
    f32.max
    i32.trunc_sat_f32_s
    local.set 11
    local.get 3
    local.get 5
    f32.max
    local.get 7
    f32.max
    f32.ceil
    ADDRESS state
    i32.load 0
    i32.const 1
    i32.sub
    f32.convert_i32_s
    f32.min
    i32.trunc_sat_f32_s
    local.set 12
    local.get 4
    local.get 6
    f32.min
    local.get 8
    f32.min
    f32.floor
    f32.const 0.0
    f32.max
    i32.trunc_sat_f32_s
    local.set 13
    local.get 4
    local.get 6
    f32.max
    local.get 8
    f32.max
    f32.ceil
    ADDRESS state
    i32.load 4
    i32.const 1
    i32.sub
    f32.convert_i32_s
    f32.min
    i32.trunc_sat_f32_s
    local.set 14
    local.get 11
    local.get 12
    i32.gt_s
    local.get 13
    local.get 14
    i32.gt_s
    i32.or
    if
        return
    end_if
    // The slopes along x: (y1 - y2), (y2 - y0), (y0 - y1), each over the area.
    local.get 6
    local.get 8
    f32.sub
    local.get 9
    f32.mul
    local.set 21
    local.get 8
    local.get 4
    f32.sub
    local.get 9
    f32.mul
    local.set 22
    local.get 4
    local.get 6
    f32.sub
    local.get 9
    f32.mul
    local.set 23
    local.get 13
    local.set 16
    loop                        // each row of the box
        local.get 16
        f32.convert_i32_s
        f32.const 0.5
        f32.add
        local.set 36
        local.get 11
        f32.convert_i32_s
        f32.const 0.5
        f32.add
        local.set 35
        local.get 7             // lambda_0 = ((x2 - x1)(py - y1) - (y2 - y1)(px - x1)) / area
        local.get 5
        f32.sub
        local.get 36
        local.get 6
        f32.sub
        f32.mul
        local.get 8
        local.get 6
        f32.sub
        local.get 35
        local.get 5
        f32.sub
        f32.mul
        f32.sub
        local.get 9
        f32.mul
        local.set 18
        local.get 3             // lambda_1 = ((x0 - x2)(py - y2) - (y0 - y2)(px - x2)) / area
        local.get 7
        f32.sub
        local.get 36
        local.get 8
        f32.sub
        f32.mul
        local.get 4
        local.get 8
        f32.sub
        local.get 35
        local.get 7
        f32.sub
        f32.mul
        f32.sub
        local.get 9
        f32.mul
        local.set 19
        local.get 5             // lambda_2 = ((x1 - x0)(py - y0) - (y1 - y0)(px - x0)) / area
        local.get 3
        f32.sub
        local.get 36
        local.get 4
        f32.sub
        f32.mul
        local.get 6
        local.get 4
        f32.sub
        local.get 35
        local.get 3
        f32.sub
        f32.mul
        f32.sub
        local.get 9
        f32.mul
        local.set 20
        local.get 16
        ADDRESS state
        i32.load 0
        i32.mul
        local.get 11
        i32.add
        i32.const 2
        i32.shl
        local.set 17
        local.get 11
        local.set 15
        loop                    // each pixel of the row
            local.get 18
            f32.const 0.0
            f32.ge
            local.get 19
            f32.const 0.0
            f32.ge
            i32.and
            local.get 20
            f32.const 0.0
            f32.ge
            i32.and
            if
                local.get 18
                local.get 26
                f32.mul
                local.get 19
                local.get 27
                f32.mul
                f32.add
                local.get 20
                local.get 28
                f32.mul
                f32.add
                local.tee 24
                local.get 37
                local.get 17
                i32.add
                f32.load 0
                f32.lt
                if              // nearer: its depth, and its colour times the shade
                    local.get 37
                    local.get 17
                    i32.add
                    local.get 24
                    f32.store 0
                    local.get 18
                    local.get 29
                    f32.mul
                    local.get 19
                    local.get 30
                    f32.mul
                    f32.add
                    local.get 20
                    local.get 31
                    f32.mul
                    f32.add
                    local.set 25
                    local.get 38
                    local.get 17
                    i32.add
                    local.get 32
                    local.get 25
                    f32.mul
                    i32.trunc_sat_f32_u
                    local.get 33
                    local.get 25
                    f32.mul
                    i32.trunc_sat_f32_u
                    i32.const 8
                    i32.shl
                    i32.or
                    local.get 34
                    local.get 25
                    f32.mul
                    i32.trunc_sat_f32_u
                    i32.const 16
                    i32.shl
                    i32.or
                    i32.const 0xFF000000
                    i32.or
                    i32.store 0
                end_if
            end_if
            local.get 18
            local.get 21
            f32.add
            local.set 18
            local.get 19
            local.get 22
            f32.add
            local.set 19
            local.get 20
            local.get 23
            f32.add
            local.set 20
            local.get 17
            i32.const 4
            i32.add
            local.set 17
            local.get 15
            i32.const 1
            i32.add
            local.tee 15
            local.get 12
            i32.le_s
            br_if 0
        end_loop
        local.get 16
        i32.const 1
        i32.add
        local.tee 16
        local.get 14
        i32.le_s
        br_if 0
    end_loop
ENDFUNCTION tri

// -----------------------------------------------------------------------------
// render(): the background, the z-buffer cleared (bytes 0x7f: about 3.4e38),
// the ball (when there is one), every cell whose four constraints hold as two
// triangles, then a dot of the
// pins' colour (3 x 3, over everything) on each pinned point.
// Locals: 0 the address, 1 the end, 2 the row, 3 the column; v128 4 the
// background, four pixels; i32 5 a dot's x, 6 its y, 7 dy, 8 dx, 9 the pins'
// pixel.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION render, () -> ()
    .local i32, i32, i32, i32, v128, i32, i32, i32, i32, i32, i32, i32
    ZBUF                        // the z-buffer's and the frame's addresses, once a call
    local.set 10
    FRAME
    local.set 11
    ADDRESS state
    i32.load 100
    i32x4.splat
    local.set 4
    local.get 11
    local.tee 0
    ADDRESS state
    i32.load 0
    ADDRESS state
    i32.load 4
    i32.mul
    i32.const 2
    i32.shl
    i32.add
    local.set 1
    loop
        local.get 0
        local.get 4
        v128.store 0
        local.get 0
        i32.const 16
        i32.add
        local.tee 0
        local.get 1
        i32.lt_u
        br_if 0
    end_loop
    local.get 10
    i32.const 0x7f
    ADDRESS state
    i32.load 0
    ADDRESS state
    i32.load 4
    i32.mul
    i32.const 2
    i32.shl
    memory.fill 0
    CALL ball
    // The cells: row r and column c to r + 1 and c + 1, drawn when the four constraints round it hold.
    ADDRESS cloth
    local.set 0
    i32.const 0
    local.set 2
    loop
        i32.const 0
        local.set 3
        loop
            local.get 0
            f32.load 295680
            local.get 0
            f32.load 296208
            f32.mul
            local.get 0
            f32.load 337920
            f32.mul
            local.get 0
            f32.load 337924
            f32.mul
            f32.const 0.0
            f32.gt
            if
                local.get 0
                local.get 0
                i32.const 4
                i32.add
                local.get 0
                i32.const 528
                i32.add
                CALL tri
                local.get 0
                i32.const 4
                i32.add
                local.get 0
                i32.const 532
                i32.add
                local.get 0
                i32.const 528
                i32.add
                CALL tri
            end_if
            local.get 0
            i32.const 4
            i32.add
            local.set 0
            local.get 3
            i32.const 1
            i32.add
            local.tee 3
            i32.const 127
            i32.lt_s
            br_if 0
        end_loop
        local.get 0             // the row's last column and its padding
        i32.const 20
        i32.add
        local.set 0
        local.get 2
        i32.const 1
        i32.add
        local.tee 2
        i32.const 79
        i32.lt_s
        br_if 0
    end_loop
    // The pins: every point with inverse mass 0 (the grabbed one too) as a 3 x 3 dot.
    ADDRESS state
    f32.load 88
    i32.trunc_sat_f32_u
    ADDRESS state
    f32.load 92
    i32.trunc_sat_f32_u
    i32.const 8
    i32.shl
    i32.or
    ADDRESS state
    f32.load 96
    i32.trunc_sat_f32_u
    i32.const 16
    i32.shl
    i32.or
    i32.const 0xFF000000
    i32.or
    local.set 9
    ADDRESS cloth
    local.set 0
    i32.const 0
    local.set 2
    loop
        i32.const 0
        local.set 3
        loop
            local.get 0
            f32.load 253440
            f32.const 0.0
            f32.eq
            if
                local.get 0
                f32.load 380160
                i32.trunc_sat_f32_s
                local.set 5
                local.get 0
                f32.load 422400
                i32.trunc_sat_f32_s
                local.set 6
                i32.const -1
                local.set 7
                loop
                    i32.const -1
                    local.set 8
                    loop
                        local.get 5
                        local.get 8
                        i32.add
                        ADDRESS state
                        i32.load 0
                        i32.lt_u
                        local.get 6
                        local.get 7
                        i32.add
                        ADDRESS state
                        i32.load 4
                        i32.lt_u
                        i32.and
                        if
                            local.get 11
                            local.get 6
                            local.get 7
                            i32.add
                            ADDRESS state
                            i32.load 0
                            i32.mul
                            local.get 5
                            local.get 8
                            i32.add
                            i32.add
                            i32.const 2
                            i32.shl
                            i32.add
                            local.get 9
                            i32.store 0
                        end_if
                        local.get 8
                        i32.const 1
                        i32.add
                        local.tee 8
                        i32.const 1
                        i32.le_s
                        br_if 0
                    end_loop
                    local.get 7
                    i32.const 1
                    i32.add
                    local.tee 7
                    i32.const 1
                    i32.le_s
                    br_if 0
                end_loop
            end_if
            local.get 0
            i32.const 4
            i32.add
            local.set 0
            local.get 3
            i32.const 1
            i32.add
            local.tee 3
            i32.const 128
            i32.lt_s
            br_if 0
        end_loop
        local.get 0
        i32.const 16
        i32.add
        local.set 0
        local.get 2
        i32.const 1
        i32.add
        local.tee 2
        i32.const 80
        i32.lt_s
        br_if 0
    end_loop
ENDFUNCTION render

// -----------------------------------------------------------------------------
// grab(x, y): the point nearest the pointer on screen, if within 30 pixels (of
// the page's frame: as many more as the frame is wider), becomes the grabbed
// one: its inverse mass kept aside and set to 0 (so the physics leaves it where
// pull puts it), its depth kept for pull.
// Locals: 2 the address, 3 the best index, 4 the index, 5 the row, 6 the
// column; f32 7 the best distance squared, 8 a distance squared, 9 a value.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION grab, (f32, f32) -> ()
    .local i32, i32, i32, i32, i32, f32, f32, f32
    ADDRESS state
    i32.load 0
    f32.convert_i32_s
    ADDRESS state
    i32.load 140
    f32.convert_i32_s
    f32.div                     // the frame's width over the page's (1 there)
    local.tee 7
    local.get 7
    f32.mul
    f32.const 900.0
    f32.mul
    local.set 7
    i32.const -1
    local.set 3
    ADDRESS cloth
    local.set 2
    i32.const 0
    local.set 4
    i32.const 0
    local.set 5
    loop
        i32.const 0
        local.set 6
        loop
            local.get 2
            f32.load 380160
            local.get 0
            f32.sub
            local.tee 9
            local.get 9
            f32.mul
            local.get 2
            f32.load 422400
            local.get 1
            f32.sub
            local.tee 9
            local.get 9
            f32.mul
            f32.add
            local.tee 8
            local.get 7
            f32.le
            if
                local.get 8
                local.set 7
                local.get 4
                local.set 3
            end_if
            local.get 2
            i32.const 4
            i32.add
            local.set 2
            local.get 4
            i32.const 1
            i32.add
            local.set 4
            local.get 6
            i32.const 1
            i32.add
            local.tee 6
            i32.const 128
            i32.lt_s
            br_if 0
        end_loop
        local.get 2
        i32.const 16
        i32.add
        local.set 2
        local.get 4
        i32.const 4
        i32.add
        local.set 4
        local.get 5
        i32.const 1
        i32.add
        local.tee 5
        i32.const 80
        i32.lt_s
        br_if 0
    end_loop
    local.get 3
    i32.const 0
    i32.lt_s
    if
        return
    end_if
    ADDRESS cloth
    local.get 3
    i32.const 2
    i32.shl
    i32.add
    local.set 2
    ADDRESS state
    local.get 3
    i32.store 28
    ADDRESS state
    local.get 2
    f32.load 253440
    f32.store 32
    ADDRESS state
    local.get 2
    f32.load 464640
    f32.store 36
    local.get 2
    f32.const 0.0
    f32.store 253440
ENDFUNCTION grab

// release(): the grabbed point, if any, gets its inverse mass back and is let go.
LOCAL_FUNCTION release, () -> ()
    ADDRESS state
    i32.load 28
    i32.const 0
    i32.lt_s
    if
        return
    end_if
    ADDRESS cloth
    ADDRESS state
    i32.load 28
    i32.const 2
    i32.shl
    i32.add
    ADDRESS state
    f32.load 32
    f32.store 253440
    ADDRESS state
    i32.const -1
    i32.store 28
ENDFUNCTION release

// demo_theme is defined below; llvm-mc needs its type before demo_init calls it.
EXTERN_FUNCTION demo_theme, (i32) -> ()

// -----------------------------------------------------------------------------
// fits(width, height) -> 1 for a size the module draws: a width that is a
// multiple of 4 (the background is stored four pixels at a time) from 4 to
// 3840, a height from 1 to 2160.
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
// layout(width, height) -> 1 when the frame and the z-buffer fit in memory, 0
// when the memory cannot grow to them (nothing is changed then). They live from
// the heap (+128): the memory's size at the first call, past every static byte;
// the frame first, then the z-buffer, each width x height x 4 bytes. The memory
// grows, whole 64 KiB pages, only when this size needs more than it has (it
// never shrinks). Sets the width, the height and both addresses, and clears
// both (render fills them each frame). Locals: 2 one buffer's bytes, 3 their
// end.
// -----------------------------------------------------------------------------
LOCAL_FUNCTION layout, (i32, i32) -> (i32)
    .local i32, i32
    ADDRESS state
    i32.load 128
    i32.eqz
    if                          // the first call: the heap starts where the memory ends
        ADDRESS state
        memory.size 0
        i32.const 16
        i32.shl
        i32.store 128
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
    i32.load 128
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
    i32.load 128
    i32.store 132
    ADDRESS state
    ADDRESS state
    i32.load 128
    local.get 2
    i32.add
    i32.store 136
    FRAME
    i32.const 0
    local.get 2
    i32.const 1
    i32.shl
    memory.fill 0
    i32.const 1
ENDFUNCTION layout

// -----------------------------------------------------------------------------
// demo_init(width, height) -> the frame's address, or 0 when the module does
// not draw that size (fits) or the memory cannot hold it. A breeze, pinned along the top,
// the camera 3.2 away with a focal length of 0.9 of the width.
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
    i32.const 0
    i32.const 128
    memory.fill 0               // the demo's state; the layout past +128 stays
    ADDRESS state
    local.get 0
    i32.store 140               // the page's width
    ADDRESS state
    local.get 0
    i32.store 0
    ADDRESS state
    local.get 1
    i32.store 4
    ADDRESS state
    i32.const 1
    i32.store 20
    ADDRESS state
    f32.const -0x1.64ce9ep-15    // the earth's gravity, times a substep's dt^2
    f32.store 60
    ADDRESS state
    f32.const 0x1.99999ap1       // 3.2
    f32.store 52
    ADDRESS state
    local.get 0
    f32.convert_i32_s
    f32.const 0x1.ccccccp-1      // 0.9
    f32.mul
    f32.store 56
    CALL reset
    i32.const 0
    CALL demo_theme
    CALL project
    FRAME
ENDFUNCTION demo_init

// -----------------------------------------------------------------------------
// demo_resize(width, height) -> the frame's address at the new size (full
// screen at the screen's own pixels, or back to the page's), or 0 when the
// module does not draw that size or the memory cannot hold it (the old size
// stays). The cloth, the scene and the camera's distance stay; the focal
// length becomes 0.9 of the new width (as demo_init makes it), so the same view
// fills the larger frame; the points are projected again for the pointer.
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
    ADDRESS state
    local.get 0
    f32.convert_i32_s
    f32.const 0x1.ccccccp-1      // 0.9
    f32.mul
    f32.store 56
    CALL project
    FRAME
ENDFUNCTION demo_resize

// demo_state() -> the state block's address (check.mjs reads it).
FUNCTION demo_state, () -> (i32)
    ADDRESS state
ENDFUNCTION demo_state

// -----------------------------------------------------------------------------
// demo_theme(dark): the colours, light (0) or dark (1): the cloth's front teal
// and back amber, the pins, the background (white, or #15191c), the ball grey.
// -----------------------------------------------------------------------------
FUNCTION demo_theme, (i32) -> ()
    ADDRESS state
    local.get 0
    i32.store 12
    local.get 0
    if
        ADDRESS state
        v128.const 40.0, 190.0, 170.0, 230.0        // front (r, g, b), back r ...
        v128.store 64
        ADDRESS state
        v128.const 160.0, 60.0, 205.0, 210.0        // ... back g, b; pins r, g ...
        v128.store 80
        ADDRESS state
        f32.const 205.0
        f32.store 96
        ADDRESS state
        i32.const 0xFF1C1915
        i32.store 100
        ADDRESS state
        v128.const 96.0, 102.0, 106.0, 0.0          // the ball: a grey
        v128.store 104
    else
        ADDRESS state
        v128.const 20.0, 140.0, 130.0, 225.0
        v128.store 64
        ADDRESS state
        v128.const 150.0, 50.0, 45.0, 50.0
        v128.store 80
        ADDRESS state
        f32.const 52.0
        f32.store 96
        ADDRESS state
        i32.const 0xFFFFFFFF
        i32.store 100
        ADDRESS state
        v128.const 165.0, 172.0, 176.0, 0.0
        v128.store 104
    end_if
ENDFUNCTION demo_theme

// -----------------------------------------------------------------------------
// demo_pointer(x, y, buttons): the main button going down grabs the nearest
// point, coming up lets it go; the secondary button held cuts (in demo_frame).
// -----------------------------------------------------------------------------
FUNCTION demo_pointer, (f32, f32, i32) -> ()
    ADDRESS state
    local.get 0
    f32.store 40
    ADDRESS state
    local.get 1
    f32.store 44
    local.get 2
    i32.const 1
    i32.and
    ADDRESS state
    i32.load 48
    i32.const 1
    i32.and
    i32.eqz
    i32.and
    if
        local.get 0
        local.get 1
        CALL grab
    end_if
    local.get 2
    i32.const 1
    i32.and
    i32.eqz
    ADDRESS state
    i32.load 48
    i32.const 1
    i32.and
    i32.and
    if
        CALL release
    end_if
    ADDRESS state
    local.get 2
    i32.store 48
ENDFUNCTION demo_pointer

// demo_wheel(x, y, delta): towards you (delta < 0) brings the camera 1.1 times
// nearer, away farther; its distance stays within 1.6 to 8.
FUNCTION demo_wheel, (f32, f32, f32) -> ()
    ADDRESS state
    ADDRESS state
    f32.load 52
    local.get 2
    f32.const 0.0
    f32.lt
    if f32
        f32.const 0x1.d1745ep-1      // 1 / 1.1
    else
        f32.const 0x1.19999ap0       // 1.1
    end_if
    f32.mul
    f32.const 8.0
    f32.min
    f32.const 0x1.99999ap0       // 1.6
    f32.max
    f32.store 52
ENDFUNCTION demo_wheel

// -----------------------------------------------------------------------------
// demo_command(command): 1 a new cloth (as it was: hanging or on the ball), 3
// pause or resume, 10 / 11 / 12 the wind (none, a breeze, a storm), 20 / 21 a
// new cloth hanging / dropped on a ball, 30 / 31 / 32 gravity (the moon's,
// the earth's, heavy). Anything else is ignored.
// -----------------------------------------------------------------------------
FUNCTION demo_command, (i32) -> ()
    local.get 0
    i32.const 1
    i32.eq
    if
        CALL reset
    end_if
    local.get 0
    i32.const 3
    i32.eq
    if
        ADDRESS state
        ADDRESS state
        i32.load 8
        i32.const 1
        i32.xor
        i32.store 8
    end_if
    local.get 0
    i32.const 10
    i32.sub
    i32.const 3
    i32.lt_u
    if
        ADDRESS state
        local.get 0
        i32.const 10
        i32.sub
        i32.store 20
    end_if
    local.get 0
    i32.const 20
    i32.sub
    i32.const 2
    i32.lt_u
    if                          // 20 hanging, 21 dropped on the ball (0 radii: no ball)
        ADDRESS state
        local.get 0
        i32.const 20
        i32.sub
        i32.store 24
        ADDRESS state           // the collision radius: 0.53, a little more than the drawn 0.5,
        local.get 0             // so the draped cloth always lies in front of the drawn surface
        i32.const 21
        i32.eq
        f32.convert_i32_s
        f32.const 0x1.0f5c28p-1      // 0.53
        f32.mul
        f32.store 120
        ADDRESS state
        local.get 0
        i32.const 21
        i32.eq
        f32.convert_i32_s
        f32.const 0.5
        f32.mul
        f32.store 124
        CALL reset
    end_if
    local.get 0
    i32.const 30
    i32.eq
    if
        ADDRESS state
        f32.const -0x1.d208a6p-18    // the moon's 1.6, times a substep's dt^2
        f32.store 60
    end_if
    local.get 0
    i32.const 31
    i32.eq
    if
        ADDRESS state
        f32.const -0x1.64ce9ep-15    // the earth's 9.8
        f32.store 60
    end_if
    local.get 0
    i32.const 32
    i32.eq
    if
        ADDRESS state
        f32.const -0x1.6c16c2p-14    // heavy: 20
        f32.store 60
    end_if
ENDFUNCTION demo_command

// -----------------------------------------------------------------------------
// demo_frame() -> the constraints solved: unless paused, the wind, the grabbed
// point pulled, the cut, then 8 substeps of a Verlet step, 3 passes of the
// four sets and the collisions (24 passes over 20,352: 488,448); then the
// projection and the drawing.
// Locals: 0 the pass.
// -----------------------------------------------------------------------------
FUNCTION demo_frame, () -> (i32)
    .local i32
    ADDRESS state
    i32.load 8
    i32.eqz
    if
        ADDRESS state
        ADDRESS state
        i32.load 16
        i32.const 1
        i32.add
        i32.store 16
        CALL wind_rows
        CALL pull
        ADDRESS state
        i32.load 48
        i32.const 2
        i32.and
        if
            CALL cut
        end_if
        i32.const 0
        local.set 0
        loop                    // 24 passes in 8 substeps: a short step converges where one long one tears
            local.get 0
            i32.const 3
            i32.rem_u
            i32.eqz
            if
                CALL verlet
            end_if
            i32.const 0
            CALL solve_h
            i32.const 4
            CALL solve_h
            i32.const 0
            CALL solve_v
            i32.const 1
            CALL solve_v
            local.get 0
            i32.const 3
            i32.rem_u
            i32.const 2
            i32.eq
            if                  // a substep's last pass: out of the ball, onto the floor
                CALL collide
            end_if
            local.get 0
            i32.const 1
            i32.add
            local.tee 0
            i32.const 24
            i32.lt_s
            br_if 0
        end_loop
    end_if
    CALL project
    CALL render
    ADDRESS state
    i32.load 8
    if i32
        i32.const 0
    else
        i32.const 488448
    end_if
ENDFUNCTION demo_frame
