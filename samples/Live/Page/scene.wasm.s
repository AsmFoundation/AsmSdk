// =============================================================================
// scene.wasm.s - the picture of ../Scene/scene.asm for a web page, where the reader
// can change it while it runs.
//
// Five balls drift across a field. Each one is felt everywhere, more the nearer it
// is, and the sum of what a pixel feels decides its color. scene_look, right below,
// decides how. The page puts other instructions into that one function of the
// built module, and swaps the module between two pictures.
//
// The balls, the clock and the pixels are in a memory that the page made, so a new
// version goes on where the old one was.
// =============================================================================

// -----------------------------------------------------------------------------
// scene_look: what four pixels look like.
//   0 what each of them feels: the sum of reach / distance^2 over the five balls
//   1 the time in seconds, four times
//   2 to 5 are free
// Leaves how bright each of them is: 0 is night, 1 is mint, and far above is white.
// -----------------------------------------------------------------------------
FUNCTION scene_look, (v128, v128) -> (v128)
    .local v128, v128, v128, v128
    local.get 0
    local.get 0
    f32x4.mul               // soft balls that melt together
ENDFUNCTION scene_look

// FOUR value: the value for four pixels.
.macro FOUR value
    v128.const \value, \value, \value, \value
.endm

// BALL x, y: adds what the four pixels feel of one ball, whose place is behind `state` at these offsets.
//   Locals: 3 state, 7 y of the row, 8 x of each pixel, 9 the sum, 10 for the macro.
.macro BALL x, y
    local.get 9
    FOUR 0x1.9652bep-8      // reach: 0.0062, how far a ball is felt
    local.get 3
    v128.load32_splat \x
    local.get 8
    f32x4.sub
    local.tee 10
    local.get 10
    f32x4.mul
    local.get 3
    v128.load32_splat \y
    local.get 7
    f32x4.sub
    local.tee 10
    local.get 10
    f32x4.mul
    f32x4.add
    f32x4.div
    f32x4.add
    local.set 9
.endm

// CHANNEL mint, night, bits: one color of four pixels, moved to its place in 0xAABBGGRR.
//   night + value * mint + white, up to 255. A pixel on a ball's center is not a number: 255 then.
.macro CHANNEL mint, night, bits
    FOUR 0x1.fep+7
    local.get 9
    FOUR \mint
    f32x4.mul
    FOUR \night
    f32x4.add
    local.get 10
    f32x4.add
    f32x4.pmin
    f32x4.nearest
    i32x4.trunc_sat_f32x4_s
    i32.const \bits
    i32x4.shl
    v128.or
.endm

// -----------------------------------------------------------------------------
// scene_frame: draws one picture, row by row, four bytes a pixel as a canvas takes them.
//
// 0 pixels    where to
// 1 2         the width, a multiple of four, and the height
// 3 state     the time in seconds, the height over the width, then five balls as x and y. The picture is
//             1 wide in these units, so a ball is round whatever the size.
//
// The other locals: 4 the row, 5 the column, 6 the size of a pixel, 7 to 10 as BALL says, 11 the time.
// -----------------------------------------------------------------------------
FUNCTION scene_frame, (i32, i32, i32, i32) -> ()
    .local i32, i32, v128, v128, v128, v128, v128, v128
    f32.const 0x1p+0
    local.get 1
    f32.convert_i32_s
    f32.div
    f32x4.splat
    local.set 6
    local.get 3
    v128.load32_splat 0
    local.set 11
    i32.const 0
    local.set 4
    loop
        local.get 4
        f32.convert_i32_s
        f32x4.splat
        local.get 6
        f32x4.mul
        local.set 7
        i32.const 0
        local.set 5
        loop
            local.get 5
            f32.convert_i32_s
            f32x4.splat
            v128.const 0x0p+0, 0x1p+0, 0x1p+1, 0x1.8p+1
            f32x4.add
            local.get 6
            f32x4.mul
            local.set 8
            FOUR 0x0p+0
            local.set 9
            BALL 8, 12
            BALL 16, 20
            BALL 24, 28
            BALL 32, 36
            BALL 40, 44

            local.get 9
            local.get 11
            CALL scene_look
            local.tee 9

            local.get 9             // into 0 to 1: v / (1 + v)
            FOUR 0x1p+0
            f32x4.add
            f32x4.div
            local.tee 9
            local.get 9
            f32x4.mul
            local.get 9
            f32x4.mul
            local.tee 10
            local.get 10
            f32x4.mul               // and its sixth power, the white heart
            FOUR 0x1.7cp+7
            f32x4.mul
            local.set 10

            local.get 0
            i32.const 0xff000000    // nothing shines through
            i32x4.splat
            CHANNEL 0x1.dp+5, 0x1p+2, 0
            CHANNEL 0x1.acp+7, 0x1.4p+4, 8
            CHANNEL 0x1.04p+7, 0x1.6p+4, 16
            v128.store 0
            local.get 0
            i32.const 16
            i32.add
            local.set 0
            local.get 5
            i32.const 4
            i32.add
            local.tee 5
            local.get 1
            i32.lt_u
            br_if 0
        end_loop
        local.get 4
        i32.const 1
        i32.add
        local.tee 4
        local.get 2
        i32.lt_u
        br_if 0
    end_loop
ENDFUNCTION scene_frame
