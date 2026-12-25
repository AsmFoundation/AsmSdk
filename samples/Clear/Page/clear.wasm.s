// =============================================================================
// clear.wasm.s - the effect of ../clear.asm for a web page. It makes murky video
// clear, in two steps:
//   1. Color. The water tints everything: half of the frame's average color is
//      taken out.
//   2. Contrast. The haze pushes all brightness together: each of 64 tiles gets the
//      curve that spreads its own pixels out again, and every pixel follows a blend
//      of the four curves around it.
//
// It rounds where clear.asm rounds, so both make the same bytes of a picture. Two
// things differ. A canvas has red, green, blue and alpha, where frei0r has blue
// first. And there is no malloc: the page asks how much memory an effect needs and
// says where it is.
//
// An effect in memory:
//       0  contrast, a double: 0.3 is usual   16  width    24  a tile's width
//       8  color, a double: 0.5 is usual      20  height   28  a tile's height
//      32  where the brightness plane begins
//      64  counts, 256 numbers: how many pixels of a tile have each brightness
//    1088  curves, 8 x 8 x 256 bytes: the new brightness for every old one, tile by tile
//   17472  blended, 9 x 256 x 4 bytes: for each gap between two columns of tiles, one brightness in
//          the upper left, lower left, upper right and lower right curves
//   26688  columns, 16 bytes each: the left tile's share, the right one's, where the gap's part of
//          `blended` begins; then the brightness plane, a byte a pixel
//
// The page about this example runs it (docs/examples/clear.md).
// =============================================================================

// NUMBER offset: one of the effect's whole numbers. The effect is local 0 everywhere.
.macro NUMBER offset
    local.get 0
    i32.load \offset
.endm

// GAP number, size, way, gap: a row or column (a local), and 1 / the size of a tile (a local). Out, in
// two more locals: which of the nine gaps between tile centers it lies in (the first and the last are the
// picture's borders), and how far into it.
.macro GAP number, size, way, gap
    local.get \number
    f32.convert_i32_s
    local.get \size
    f32.mul
    f32.const 0x1p-1
    f32.sub
    local.tee \way
    f32.floor
    i32.trunc_sat_f32_s
    i32.const 1
    i32.add
    local.tee \gap
    i32.const 8                     // rows are left over when the height is no multiple of 8
    i32.gt_s
    if
        i32.const 8
        local.set \gap
    end_if
    local.get \way
    local.get \way
    f32.floor
    f32.sub
    local.set \way
.endm

// clear_size(width, height): the bytes that an effect needs. Both have to be 8 or more, and the pixels a
// multiple of four and at most 8,421,504.
FUNCTION clear_size, (i32, i32) -> (i32)
    local.get 1
    i32.const 16
    i32.add
    local.get 0
    i32.mul
    i32.const 26688
    i32.add
ENDFUNCTION clear_size

// -----------------------------------------------------------------------------
// clear_construct(effect, width, height): makes an effect in memory that the page has set aside, aligned to 16.
//   3 a column   4 its entry   5 one over a tile's width   6 how far into the gap   7 the gap
// -----------------------------------------------------------------------------
FUNCTION clear_construct, (i32, i32, i32) -> ()
    .local i32, i32, f32, f32, i32
    local.get 0
    f64.const 0x1.3333333333333p-2  // 0.3
    f64.store 0
    local.get 0
    f64.const 0x1p-1
    f64.store 8
    local.get 0
    local.get 1
    i32.store 16
    local.get 0
    local.get 2
    i32.store 20
    local.get 0
    local.get 1
    i32.const 3
    i32.shr_u
    i32.store 24
    local.get 0
    local.get 2
    i32.const 3
    i32.shr_u
    i32.store 28
    local.get 0
    i32.const 26688
    i32.add
    local.set 4
    local.get 0
    local.get 4
    local.get 1
    i32.const 4
    i32.shl
    i32.add
    i32.store 32
    f32.const 0x1p+0
    NUMBER 24
    f32.convert_i32_s
    f32.div
    local.set 5
    loop
        GAP 3, 5, 6, 7
        local.get 4
        f32.const 0x1p+0
        local.get 6
        f32.sub
        f32.store 0
        local.get 4
        local.get 6
        f32.store 4
        local.get 4
        local.get 7
        i32.const 10
        i32.shl
        i32.store 8
        local.get 4
        i32.const 16
        i32.add
        local.set 4
        local.get 3
        i32.const 1
        i32.add
        local.tee 3
        local.get 1
        i32.lt_u
        br_if 0
    end_loop
ENDFUNCTION clear_construct

// SHIFT lane, weight: how far a color is from grey, times the slider, to the nearest whole number, as one lane of local 6.
.macro SHIFT average, lane
    local.get 13
    local.get \average
    f32.sub
    local.get 14
    f32.mul
    f32.nearest
    i32.trunc_sat_f32_s
    i32x4.replace_lane \lane
.endm

// AVERAGE lane, to: the frame's average of one color.
.macro AVERAGE lane, to
    local.get 5
    i32x4.extract_lane \lane
    f32.convert_i32_s
    local.get 3
    f32.convert_i32_s
    f32.div
    local.set \to
.endm

// BYTES: four whole numbers in a vector become bytes from 0 to 255, for each of four pixels.
.macro BYTES of
    local.get \of
    local.get \of
    i16x8.narrow_i32x4_s
    local.tee \of
    local.get \of
    i8x16.narrow_i16x8_u
    local.set \of
.endm

// -----------------------------------------------------------------------------
// tint(effect, in, out): the first step, and the brightness of what comes out of it.
//   3 the pixels   4 a pixel   5 the sums   6 what to add to red, green and blue   7 what to subtract
//   8 9 pixels   10 11 12 the average red, green and blue   13 how bright that is   14 the slider
//   15 the brightness plane
// -----------------------------------------------------------------------------
LOCAL_FUNCTION tint, (i32, i32, i32) -> ()
    .local i32, i32, v128, v128, v128, v128, v128, f32, f32, f32, f32, f32, i32
    NUMBER 16
    NUMBER 20
    i32.mul
    local.set 3
    NUMBER 32
    local.set 15
    loop                            // the average pixel
        local.get 5
        local.get 1
        local.get 4
        i32.const 2
        i32.shl
        i32.add
        v128.load 0:p2align=2
        local.tee 8
        local.get 8
        i8x16.shuffle 0, 4, 8, 12, 1, 5, 9, 13, 2, 6, 10, 14, 3, 7, 11, 15
        i16x8.extadd_pairwise_i8x16_u
        i32x4.extadd_pairwise_i16x8_u
        i32x4.add
        local.set 5
        local.get 4
        i32.const 4
        i32.add
        local.tee 4
        local.get 3
        i32.lt_u
        br_if 0
    end_loop
    AVERAGE 0, 10
    AVERAGE 1, 11
    AVERAGE 2, 12
    local.get 12                    // how bright it is. In this order, because the order decides the last digit
    f32.const 0x1.d2ep-4
    f32.mul
    local.get 11
    f32.const 0x1.2c8cp-1
    f32.mul
    f32.add
    local.get 10
    f32.const 0x1.323p-2
    f32.mul
    f32.add
    local.set 13
    local.get 0
    f64.load 8
    f32.demote_f64
    local.set 14
    local.get 6
    SHIFT 10, 0
    SHIFT 11, 1
    SHIFT 12, 2
    local.tee 6
    i32x4.neg
    local.set 7
    BYTES 6
    BYTES 7

    i32.const 0
    local.set 4
    loop
        local.get 2
        local.get 1
        v128.load 0:p2align=2
        local.get 6
        i8x16.add_sat_u
        local.get 7
        i8x16.sub_sat_u
        local.tee 8
        v128.store 0:p2align=2
        local.get 8                 // and the brightness of the result
        i16x8.extend_low_i8x16_u
        v128.const 9798, 19235, 3735, 0, 9798, 19235, 3735, 0
        i32x4.dot_i16x8_s
        local.tee 9
        local.get 8
        i16x8.extend_high_i8x16_u
        v128.const 9798, 19235, 3735, 0, 9798, 19235, 3735, 0
        i32x4.dot_i16x8_s
        local.tee 8
        i8x16.shuffle 0, 1, 2, 3, 8, 9, 10, 11, 16, 17, 18, 19, 24, 25, 26, 27
        local.get 9
        local.get 8
        i8x16.shuffle 4, 5, 6, 7, 12, 13, 14, 15, 20, 21, 22, 23, 28, 29, 30, 31
        i32x4.add
        v128.const 16384, 16384, 16384, 16384
        i32x4.add
        i32.const 15
        i32x4.shr_u
        local.set 8
        BYTES 8
        local.get 15
        local.get 8
        v128.store32_lane 0:p2align=0, 0
        local.get 15
        i32.const 4
        i32.add
        local.set 15
        local.get 1
        i32.const 16
        i32.add
        local.set 1
        local.get 2
        i32.const 16
        i32.add
        local.set 2
        local.get 4
        i32.const 4
        i32.add
        local.tee 4
        local.get 3
        i32.lt_u
        br_if 0
    end_loop
ENDFUNCTION tint

// COUNT i: the address of one of the 256 counts, of the brightness in a local.
.macro COUNT i
    local.get \i
    i32.const 2
    i32.shl
    local.get 0
    i32.add
.endm

// -----------------------------------------------------------------------------
// make_curves(effect): fills the curves of the 8 x 8 tiles from the brightness plane.
//   1 where the next curve goes   2 the first pixel of a row of tiles   3 of a tile   4 a pixel
//   5 6 rows of tiles and tiles that are left   7 a brightness   8 rows of pixels that are left
//   9 the end of a tile's row   10 no brightness may count for more pixels than this   11 the pixels above it
//   12 a number   13 pixels counted become brightness   14 how far apart the left-over ones are
// -----------------------------------------------------------------------------
LOCAL_FUNCTION make_curves, (i32) -> ()
    .local i32, i32, i32, i32, i32, i32, i32, i32, i32, i32, i32, i32, f32, i32
    NUMBER 24
    NUMBER 28
    i32.mul
    local.set 12
    f32.const 0x1.fep+7
    local.get 12
    f32.convert_i32_s
    f32.div
    local.set 13
    local.get 0                     // first times ten, as 0.3 is no exact number and ten times it is: in another
    f64.load 0                      // order a limit of 108 becomes 107.99999999999999, and then 107
    f64.const 0x1.4p+3
    f64.mul
    local.get 12
    f64.convert_i32_s
    f64.mul
    f64.const 0x1p-8
    f64.mul
    i32.trunc_sat_f64_s
    local.tee 10
    i32.eqz
    if
        i32.const 1
        local.set 10
    end_if
    local.get 0
    i32.const 1088
    i32.add
    local.set 1
    NUMBER 32
    local.set 2
    i32.const 8
    local.set 5
    loop                            // a row of tiles
        local.get 2
        local.set 3
        i32.const 8
        local.set 6
        loop                        // a tile
            local.get 0
            i32.const 64
            i32.add
            i32.const 0
            i32.const 1024
            memory.fill 0
            local.get 3
            local.set 4
            NUMBER 28
            local.set 8
            loop
                local.get 4
                NUMBER 24
                i32.add
                local.set 9
                loop
                    local.get 4
                    i32.load8_u 0
                    local.set 7
                    COUNT 7
                    COUNT 7
                    i32.load 64
                    i32.const 1
                    i32.add
                    i32.store 64
                    local.get 4
                    i32.const 1
                    i32.add
                    local.tee 4
                    local.get 9
                    i32.lt_u
                    br_if 0
                end_loop
                local.get 4         // the same columns, one row down
                NUMBER 16
                i32.add
                NUMBER 24
                i32.sub
                local.set 4
                local.get 8
                i32.const -1
                i32.add
                local.tee 8
                br_if 0
            end_loop

            i32.const 0
            local.set 11
            i32.const 0
            local.set 7
            loop                    // the pixels above the limit
                COUNT 7
                i32.load 64
                local.get 10
                i32.sub
                local.tee 12
                i32.const 0
                i32.gt_s
                if
                    local.get 11
                    local.get 12
                    i32.add
                    local.set 11
                    COUNT 7
                    local.get 10
                    i32.store 64
                end_if
                local.get 7
                i32.const 1
                i32.add
                local.tee 7
                i32.const 256
                i32.lt_u
                br_if 0
            end_loop
            local.get 11            // are handed out again: a 256th to every brightness, and
            i32.const 255           // the few that are left over at even distances
            i32.and
            local.tee 12
            if
                i32.const 256
                local.get 12
                i32.div_u
                local.set 14
                i32.const 0
                local.set 7
                loop
                    COUNT 7
                    COUNT 7
                    i32.load 64
                    i32.const 1
                    i32.add
                    i32.store 64
                    local.get 7
                    local.get 14
                    i32.add
                    local.set 7
                    local.get 12
                    i32.const -1
                    i32.add
                    local.tee 12
                    br_if 0
                end_loop
            end_if
            local.get 11
            i32.const 8
            i32.shr_u
            local.set 11

            i32.const 0
            local.set 12
            i32.const 0
            local.set 7
            loop                    // the curve: how many pixels are this dark or darker
                local.get 1
                local.get 12
                local.get 11
                i32.add
                COUNT 7
                i32.load 64
                i32.add
                local.tee 12
                f32.convert_i32_s
                local.get 13
                f32.mul
                f32.nearest
                i32.trunc_sat_f32_s
                i32.store8 0
                local.get 1
                i32.const 1
                i32.add
                local.set 1
                local.get 7
                i32.const 1
                i32.add
                local.tee 7
                i32.const 256
                i32.lt_u
                br_if 0
            end_loop

            local.get 3
            NUMBER 24
            i32.add
            local.set 3
            local.get 6
            i32.const -1
            i32.add
            local.tee 6
            br_if 0
        end_loop
        local.get 2
        NUMBER 16
        NUMBER 28
        i32.mul
        i32.add
        local.set 2
        local.get 5
        i32.const -1
        i32.add
        local.tee 5
        br_if 0
    end_loop
ENDFUNCTION make_curves

// nearest(gap) -> the tile before it: 0, 0, 1, 2 ... 7. With gap + 1: the tile after it, and 7 for the last.
LOCAL_FUNCTION nearest, (i32) -> (i32)
    local.get 0
    i32.const -1
    i32.add
    local.tee 0
    i32.const 0
    i32.lt_s
    if i32
        i32.const 0
    else
        local.get 0
        i32.const 7
        i32.gt_s
        if i32
            i32.const 7
        else
            local.get 0
        end_if
    end_if
ENDFUNCTION nearest

// CURVE gap, tile, to: loads sixteen entries of the curve in the row of tiles at a local and the column of tiles at
// another, from the brightness in local 7 on.
.macro CURVE row, column, to
    local.get \row
    local.get \column
    i32.add
    local.get 7
    i32.add
    v128.load 1088:p2align=0
    local.set \to
.endm

// PAIRS a, b, half: the bytes of two locals in turns, for their lower or upper half.
.macro LOWER a, b
    local.get \a
    local.get \b
    i8x16.shuffle 0, 16, 1, 17, 2, 18, 3, 19, 4, 20, 5, 21, 6, 22, 7, 23
.endm
.macro UPPER a, b
    local.get \a
    local.get \b
    i8x16.shuffle 8, 24, 9, 25, 10, 26, 11, 27, 12, 28, 13, 29, 14, 30, 15, 31
.endm

// STORE_FOURS offset: writes eight entries of four bytes: the pairs in local 12 and those in local 13, in turns.
.macro STORE_FOURS offset, second
    local.get 6
    local.get 12
    local.get 13
    i8x16.shuffle 0, 1, 16, 17, 2, 3, 18, 19, 4, 5, 20, 21, 6, 7, 22, 23
    v128.store \offset:p2align=0
    local.get 6
    local.get 12
    local.get 13
    i8x16.shuffle 8, 9, 24, 25, 10, 11, 26, 27, 12, 13, 28, 29, 14, 15, 30, 31
    v128.store \second:p2align=0
.endm

// -----------------------------------------------------------------------------
// blend(effect, gap): brings the curves of two rows of tiles together, for all nine gaps between columns.
//   2 3 the tiles above and below, from the effect   4 5 left and right   6 where to   7 a brightness
//   8 to 11 sixteen entries of the four curves   12 13 pairs of them   14 the gap between columns
// -----------------------------------------------------------------------------
LOCAL_FUNCTION blend, (i32, i32) -> ()
    .local i32, i32, i32, i32, i32, i32, v128, v128, v128, v128, v128, v128, i32
    local.get 1
    CALL nearest
    i32.const 11                    // a row is eight curves of 256 bytes
    i32.shl
    local.get 0
    i32.add
    local.set 2
    local.get 1
    i32.const 1
    i32.add
    CALL nearest
    i32.const 11
    i32.shl
    local.get 0
    i32.add
    local.set 3
    local.get 0
    i32.const 17472
    i32.add
    local.set 6
    loop
        local.get 14
        CALL nearest
        i32.const 8
        i32.shl
        local.set 4
        local.get 14
        i32.const 1
        i32.add
        CALL nearest
        i32.const 8
        i32.shl
        local.set 5
        i32.const 0
        local.set 7
        loop
            CURVE 2, 4, 8
            CURVE 3, 4, 9
            CURVE 2, 5, 10
            CURVE 3, 5, 11
            LOWER 8, 9
            local.set 12
            LOWER 10, 11
            local.set 13
            STORE_FOURS 0, 16
            UPPER 8, 9
            local.set 12
            UPPER 10, 11
            local.set 13
            STORE_FOURS 32, 48
            local.get 6
            i32.const 64
            i32.add
            local.set 6
            local.get 7
            i32.const 16
            i32.add
            local.tee 7
            i32.const 256
            i32.lt_u
            br_if 0
        end_loop
        local.get 14
        i32.const 1
        i32.add
        local.tee 14
        i32.const 9
        i32.lt_u
        br_if 0
    end_loop
ENDFUNCTION blend

// CHANGE by, instruction: moves red, green and blue of the pixel on the stack, up or down, and not past 0 or 255.
.macro CHANGE by, instruction
    local.get \by
    i8x16.splat
    v128.const 0x00ffffff, 0, 0, 0  // alpha stays
    v128.and
    \instruction
.endm

// -----------------------------------------------------------------------------
// clear_update(effect, in, out): reads one picture and writes one, 32 bits a pixel. `in` and `out` may be the same.
//   3 a line   4 the gap that the blended curves are for   5 one over a tile's height   6 how far into the gap
//   7 the gap   8 a column's entry   9 the end of the line's columns   10 the brightness plane   11 a pixel's
//   brightness   12 the new one   13 four answers   14 the upper and the lower tiles' share
// -----------------------------------------------------------------------------
FUNCTION clear_update, (i32, i32, i32) -> ()
    .local i32, i32, f32, f32, i32, i32, i32, i32, i32, i32, v128, v128
    local.get 0
    local.get 1
    local.get 2
    CALL tint
    local.get 0
    CALL make_curves

    // Each pixel follows the four curves around it, nearer tiles more.
    f32.const 0x1p+0
    NUMBER 28
    f32.convert_i32_s
    f32.div
    local.set 5
    NUMBER 32
    local.set 10
    i32.const -1
    local.set 4
    loop
        GAP 3, 5, 6, 7
        f32.const 0x1p+0
        local.get 6
        f32.sub
        f32x4.splat
        local.get 6
        f32x4.replace_lane 1
        local.set 14
        local.get 7
        local.get 4
        i32.ne
        if
            local.get 0
            local.get 7
            CALL blend
            local.get 7
            local.set 4
        end_if
        local.get 0
        i32.const 26688
        i32.add
        local.tee 8
        NUMBER 16
        i32.const 4
        i32.shl
        i32.add
        local.set 9
        loop
            local.get 10
            i32.load8_u 0
            local.tee 11
            i32.const 2
            i32.shl
            local.get 8
            i32.load 8
            i32.add
            local.get 0
            i32.add
            v128.load32_zero 17472  // four curves' answers for this brightness
            i16x8.extend_low_i8x16_u
            i32x4.extend_low_i16x8_u
            f32x4.convert_i32x4_s
            local.get 8
            v128.load64_zero 0
            local.tee 13
            local.get 13            // left, left, right, right
            i8x16.shuffle 0, 1, 2, 3, 0, 1, 2, 3, 4, 5, 6, 7, 4, 5, 6, 7
            f32x4.mul
            local.tee 13
            local.get 13
            local.get 13
            i8x16.shuffle 8, 9, 10, 11, 12, 13, 14, 15, 8, 9, 10, 11, 12, 13, 14, 15
            f32x4.add               // the upper tiles' answer, the lower tiles' answer
            local.get 14
            f32x4.mul
            local.tee 13
            f32x4.extract_lane 0
            local.get 13
            f32x4.extract_lane 1
            f32.add
            f32.nearest
            i32.trunc_sat_f32_s
            local.set 12

            local.get 2
            local.get 2
            v128.load32_zero 0
            local.get 12            // brighter by this much, or darker
            local.get 11
            i32.gt_s
            if (v128) -> (v128)
                local.get 12
                local.get 11
                i32.sub
                local.set 12
                CHANGE 12, i8x16.add_sat_u
            else
                local.get 11
                local.get 12
                i32.sub
                local.set 12
                CHANGE 12, i8x16.sub_sat_u
            end_if
            v128.store32_lane 0, 0
            local.get 2
            i32.const 4
            i32.add
            local.set 2
            local.get 10
            i32.const 1
            i32.add
            local.set 10
            local.get 8
            i32.const 16
            i32.add
            local.tee 8
            local.get 9
            i32.lt_u
            br_if 0
        end_loop
        local.get 3
        i32.const 1
        i32.add
        local.tee 3
        NUMBER 20
        i32.lt_u
        br_if 0
    end_loop
ENDFUNCTION clear_update
