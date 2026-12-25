// =============================================================================
// orbit.wasm.s - the engine of silk.cs for a web page: follows points through a
// Clifford attractor and counts where they land.
//
//     x' = sin(a y) + c cos(a x)            y' = sin(b x) + d cos(b y)
//
// It is orbit.asm once more, function and arguments included. A v128 holds four
// points where a ymm register holds eight, so each step moves two of them. The
// two versions draw the same shape and not the same points: x64 rounds once
// where WebAssembly rounds twice, and here every rounding sends a point elsewhere.
//
// The page of this example runs it (docs/examples/silk.md).
// =============================================================================

    RODATA
    .p2align 4
seeds:                  // where the random numbers start, one for each point
    .int32 0x9e3779b9
    .int32 0x3c6ef372
    .int32 0xdaa66d2b
    .int32 0x78dde6e4
    .int32 0x1715609d
    .int32 0xb54cda56
    .int32 0x5384540f
    .int32 0xf1bbcdc8
ENDDATA seeds

    BSS
    .p2align 2
nowhere:                // the counter for landings outside the picture, which nobody reads
    .skip 4
ENDDATA nowhere

// FOUR value: the value for four points. A float is written in hex, as llvm-mc wants it exact.
.macro FOUR value
    v128.const \value, \value, \value, \value
.endm

// SINE quarter: takes four angles in radians from the stack and leaves their sines, or their cosines
// when `quarter` is the quarter of a turn that lies between the two. Good to seven digits.
//   sin(-t) = -sin(t) and sin(1/2 - t) = sin(t) fold t, in turns, into the quarter turn where the
//   polynomial t (s1 + s3 t^2 + s5 t^4 + ...) holds. Changes the locals 19, 20 and 21.
.macro SINE quarter
    FOUR 0x1.45f306p-3      // 1 / 2 pi: from radians to turns
    f32x4.mul
.ifnb \quarter
    FOUR \quarter
    f32x4.add
.endif
    local.tee 19
    local.get 19
    f32x4.nearest
    f32x4.sub               // without its whole turns: from -1/2 to 1/2
    local.tee 19
    f32x4.abs
    local.tee 21
    local.get 19
    v128.xor
    local.set 20            // its sign bit alone
    local.get 21
    FOUR 0x1p-1
    local.get 21
    f32x4.sub
    f32x4.pmin
    local.tee 19
    local.get 19
    f32x4.mul
    local.set 21
    local.get 21
    FOUR 0x1.507834p+5      // s9 = 42.058693945
    f32x4.mul
    FOUR -0x1.32d2ccp+6     // s7 = -76.705859753
    f32x4.add
    local.get 21
    f32x4.mul
    FOUR 0x1.466bc6p+6      // s5 = 81.605249276
    f32x4.add
    local.get 21
    f32x4.mul
    FOUR -0x1.4abbcep+5     // s3 = -41.341702240
    f32x4.add
    local.get 21
    f32x4.mul
    FOUR 0x1.921fb6p+2      // s1 = 6.283185307
    f32x4.add
    local.get 19
    f32x4.mul
    local.get 20
    v128.xor                // and the sign again
.endm

// SHIFT random, instruction, bits: one of xorshift32's three steps, on four numbers.
.macro SHIFT random, instruction, bits
    local.get \random
    local.get \random
    i32.const \bits
    \instruction
    v128.xor
    local.set \random
.endm

// LAND lane: counts one point's landing. One at a time, because two may hit the same pixel.
.macro LAND lane
    local.get 19
    i32x4.extract_lane \lane
    local.tee 27
    local.get 27
    i32.load 0
    i32.const 1
    i32.add
    i32.store 0
.endm

// MOVE x, y, random: one step for four points, whose places and random numbers are in three locals.
.macro MOVE x, y, random
    local.get \y            // the new x: sin(a y) + c cos(a x)
    local.get 6
    f32x4.mul
    SINE
    local.get \x
    local.get 6
    f32x4.mul
    SINE 0x1p-2
    local.get 8
    f32x4.mul
    f32x4.add
    local.set 22
    local.get \x            // the new y: sin(b x) + d cos(b y)
    local.get 7
    f32x4.mul
    SINE
    local.get \y
    local.get 7
    f32x4.mul
    SINE 0x1p-2
    local.get 9
    f32x4.mul
    f32x4.add
    local.set \y

    // With 32-bit floats a walk soon meets a place it has been to before, repeats itself from there
    // and draws one thin line for ever. A random nudge keeps it wandering over the whole shape.
    SHIFT \random, i32x4.shl, 13
    SHIFT \random, i32x4.shr_u, 17
    SHIFT \random, i32x4.shl, 5
    local.get \random       // 23 random bits, as a number from 1 to 2
    i32.const 9
    i32x4.shr_u
    FOUR 0x1p+0
    v128.or
    FOUR 0x1.8p+0
    f32x4.sub
    FOUR 0x1p-18            // far below a pixel
    f32x4.mul
    local.get 22
    f32x4.add
    local.set \x

    local.get \x            // the pixel, across and down
    local.get 10
    f32x4.mul
    local.get 11
    f32x4.add
    i32x4.trunc_sat_f32x4_s
    local.set 19
    local.get \y
    local.get 10
    f32x4.mul
    local.get 12
    f32x4.add
    i32x4.trunc_sat_f32x4_s
    local.set 20
    local.get 20            // the address of its counter
    local.get 23
    i32x4.mul
    local.get 19
    i32x4.add
    i32.const 2
    i32x4.shl
    local.get 25
    i32x4.add
    local.get 26            // or nowhere. Compared as unsigned, a negative number is large
    local.get 19
    local.get 23
    i32x4.lt_u
    local.get 20
    local.get 24
    i32x4.lt_u
    v128.and
    v128.bitselect
    local.set 19
    LAND 0
    LAND 1
    LAND 2
    LAND 3
.endm

// SPLAT_SHAPE offset, to: one of the seven numbers behind `shape`, for four points.
.macro SPLAT_SHAPE offset, to
    local.get 1
    v128.load32_splat \offset
    local.set \to
.endm

// -----------------------------------------------------------------------------
// orbit_run: moves eight points `steps` times and counts each landing.
//
// 0 density   width * height counters, row by row; the landings are added to them
// 1 shape     a, b, c, d, then the picture: pixels per unit, and the pixel of the origin, across and down
// 2 points    eight x, then eight y; read, and written back at the end, so a walk can go on later
// 3 steps     1 or more
// 4 5         the picture's width and height
// A landing outside the picture is not counted.
//
// The other locals: 6 to 9 a, b, c, d; 10 to 12 the rest of the shape; 13 14 15 the first four points'
// x, y and random numbers, 16 17 18 the others'; 19 to 22 and 27 for the macros; 23 24 the width and the
// height; 25 where the counters begin; 26 the address of `nowhere`.
// -----------------------------------------------------------------------------
PROTO void orbit_run(uint32_t* density, const float* shape, float* points, uint64_t steps, int32_t width, int32_t height)
FUNCTION orbit_run, (i32, i32, i32, i64, i32, i32) -> ()
    .local v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, i32
    SPLAT_SHAPE 0, 6
    SPLAT_SHAPE 4, 7
    SPLAT_SHAPE 8, 8
    SPLAT_SHAPE 12, 9
    SPLAT_SHAPE 16, 10
    SPLAT_SHAPE 20, 11
    SPLAT_SHAPE 24, 12
    local.get 4
    i32x4.splat
    local.set 23
    local.get 5
    i32x4.splat
    local.set 24
    local.get 0
    i32x4.splat
    local.set 25
    ADDRESS nowhere
    i32x4.splat
    local.set 26
    local.get 2
    v128.load 0
    local.set 13
    local.get 2
    v128.load 16
    local.set 16
    local.get 2
    v128.load 32
    local.set 14
    local.get 2
    v128.load 48
    local.set 17
    ADDRESS seeds           // the random numbers start from the points, so two walks that start
    v128.load 0             // apart stay apart
    local.get 13
    v128.xor
    local.set 15
    ADDRESS seeds
    v128.load 16
    local.get 16
    v128.xor
    local.set 18
    loop
        MOVE 13, 14, 15
        MOVE 16, 17, 18
        local.get 3
        i64.const -1
        i64.add
        local.tee 3
        i64.const 0
        i64.ne
        br_if 0
    end_loop
    local.get 2
    local.get 13
    v128.store 0
    local.get 2
    local.get 16
    v128.store 16
    local.get 2
    local.get 14
    v128.store 32
    local.get 2
    local.get 17
    v128.store 48
ENDFUNCTION
