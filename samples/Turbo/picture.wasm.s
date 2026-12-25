// picture.wasm.s - work on whole pictures: the copies that are moved by half a pixel, the small one that the encoder
// looks at first, and FFmpeg's scaling to another size.
.include "turbo.inc"


// ---------------------------------------------------------------------------------------------------------------
// 1. Half pixels. A pixel between two others is made of six in a row: 1, -5, 20, 20, -5 and 1 parts of each, 32 in all.

// Moves the pointer in \p on by \bytes.
.macro STEP p, bytes
    local.get \p
    i32.const \bytes
    i32.add
    local.set \p
.endm

// Leaves (outer - 5 middle + 20 inner) on the stack: 5 (4 inner - middle) + outer. Each is the sum of two pixels.
.macro SIX_PARTS outer, middle, inner
    local.get \inner
    i32.const 2
    i16x8.shl
    local.get \middle
    i16x8.sub
    local.tee \inner
    local.get \inner
    i32.const 2
    i16x8.shl
    i16x8.add
    local.get \outer
    i16x8.add
.endm

// Leaves the sum of eight pixels at \p and eight at \q on the stack, as 16-bit numbers.
.macro TWO_ROWS p, q
    local.get \p
    i16x8.load8x8_u 0
    local.get \q
    i16x8.load8x8_u 0
    i16x8.add
.endm

// Leaves the sum of eight pixels \at and \at2 bytes from \p on the stack.
.macro TWO_COLUMNS p, at, at2
    local.get \p
    i16x8.load8x8_u \at
    local.get \p
    i16x8.load8x8_u \at2
    i16x8.add
.endm

// The same with 16-bit numbers.
.macro TWO_NUMBERS p, at, at2
    local.get \p
    v128.load \at
    local.get \p
    v128.load \at2
    i16x8.add
.endm

// Stores (x + 16) / 32 of the eight numbers on the stack as pixels at \to. \half: a local with 16 in every lane.
.macro STORE_32NDS to, half, t
    local.get \half
    i16x8.add
    i32.const 5
    i16x8.shr_s
    local.set \t
    local.get \to
    local.get \t
    local.get \t
    i8x16.narrow_i16x8_u
    v128.store64_lane 0, 0
.endm

// void hpel_filter(uint8_t* right, uint8_t* down, uint8_t* both, const uint8_t* from, intptr_t row, int width,
//                  int height, int16_t* numbers)
// Makes the three copies of a part of a picture. "numbers" has room for a row of 16-bit ones.
// Locals: 8 to 13 six rows, 14 the pixels to go, 15 to 17 where we write, 18 where we read, 19 the numbers, 20 to 22
// the outer, middle and inner sums, 23 for the way there, 24 the number 16, 25 the number 32.
FUNCTION hpel_filter, (i32, i32, i32, i32, i32, i32, i32, i32) -> ()
    .local i32, i32, i32, i32, i32, i32, i32, i32, i32, i32, i32, i32, v128, v128, v128, v128, v128, v128
    i32.const 16
    i16x8.splat
    local.set 24
    i32.const 32
    i16x8.splat
    local.set 25
    loop
        // Down first, from two columns before the row to three after it: "both" needs these numbers unrounded.
        local.get 3
        i32.const 2
        i32.sub
        local.tee 10
        local.get 4
        i32.sub
        local.tee 9
        local.get 4
        i32.sub
        local.set 8
        SET 11, 10, i32.add, 4
        SET 12, 11, i32.add, 4
        SET 13, 12, i32.add, 4
        local.get 1
        i32.const 2
        i32.sub
        local.set 16
        local.get 7
        local.set 19
        local.get 5
        i32.const 5
        i32.add
        local.set 14
        loop
            TWO_ROWS 8, 13
            local.set 20
            TWO_ROWS 9, 12
            local.set 21
            TWO_ROWS 10, 11
            local.set 22
            SIX_PARTS 20, 21, 22
            local.set 23
            local.get 19
            local.get 23
            v128.store 0
            local.get 23
            STORE_32NDS 16, 24, 23
          .irp p, 8, 9, 10, 11, 12, 13, 16
            STEP \p, 8
          .endr
            STEP 19, 16
            local.get 14
            i32.const 8
            i32.sub
            local.tee 14
            i32.const 0
            i32.gt_s
            br_if 0
        end_loop
        local.get 0
        local.set 15
        local.get 2
        local.set 17
        local.get 3
        i32.const 2
        i32.sub
        local.set 18
        local.get 7
        local.set 19
        local.get 5
        local.set 14
        loop
            TWO_COLUMNS 18, 0, 5
            local.set 20
            TWO_COLUMNS 18, 1, 4
            local.set 21
            TWO_COLUMNS 18, 2, 3
            local.set 22
            SIX_PARTS 20, 21, 22
            STORE_32NDS 15, 24, 23
            // "both": the same six parts of the numbers, over 1024. outer - 5 middle + 20 inner needs more than 16
            // bits. ((outer - middle) / 4 + inner - middle) / 4 + inner is a 16th of it, rounded down, and fits.
            TWO_NUMBERS 19, 0, 10
            local.set 20
            TWO_NUMBERS 19, 2, 8
            local.set 21
            TWO_NUMBERS 19, 4, 6
            local.set 22
            local.get 20
            local.get 21
            i16x8.sub
            i32.const 2
            i16x8.shr_s
            local.set 20
            SET 21, 22, i16x8.sub, 21
            local.get 20                // their sum may pass 32,767, so half of it is taken without adding them up
            local.get 21
            v128.and
            local.get 20
            local.get 21
            v128.xor
            i32.const 1
            i16x8.shr_s
            i16x8.add
            i32.const 1
            i16x8.shr_s
            local.get 22
            i16x8.add
            local.get 25
            i16x8.add
            i32.const 6
            i16x8.shr_s
            local.set 23
            local.get 17
            local.get 23
            local.get 23
            i8x16.narrow_i16x8_u
            v128.store64_lane 0, 0
            STEP 15, 8
            STEP 17, 8
            STEP 18, 8
            STEP 19, 16
            local.get 14
            i32.const 8
            i32.sub
            local.tee 14
            i32.const 0
            i32.gt_s
            br_if 0
        end_loop
        SET 0, 0, i32.add, 4
        SET 1, 1, i32.add, 4
        SET 2, 2, i32.add, 4
        SET 3, 3, i32.add, 4
        AGAIN 6, 1
    end_loop
ENDFUNCTION hpel_filter


// ---------------------------------------------------------------------------------------------------------------
// 2. The picture at half its size, four times, each moved by half of its own pixels.

// Averages two rows, and then neighbours: the even results are one small picture, the odd ones the one to its right.
.macro HALF_SIZE row, next, left, right, t
    local.get \row
    v128.load 0
    local.get \next
    v128.load 0
    i8x16.avgr_u
    local.get \row
    v128.load 1
    local.get \next
    v128.load 1
    i8x16.avgr_u
    i8x16.avgr_u
    local.tee \t
    local.get \t
    i8x16.shuffle 0, 2, 4, 6, 8, 10, 12, 14, 1, 3, 5, 7, 9, 11, 13, 15
    local.set \t
    local.get \left
    local.get \t
    v128.store64_lane 0, 0
    local.get \right
    local.get \t
    v128.store64_lane 0, 1
.endm

// void lowres(const uint8_t* from, uint8_t* to, uint8_t* right, uint8_t* down, uint8_t* both, intptr_t rowFrom,
//             intptr_t rowTo, int width, int height)
// Locals: 9 to 11 three rows of the picture, 12 to 15 where we write, 16 the pixels to go, 17 for the way there.
FUNCTION lowres, (i32, i32, i32, i32, i32, i32, i32, i32, i32) -> ()
    .local i32, i32, i32, i32, i32, i32, i32, i32, v128
    loop
        local.get 0
        local.tee 9
        local.get 5
        i32.add
        local.tee 10
        local.get 5
        i32.add
        local.tee 11
        local.set 0
        local.get 1
        local.set 12
        local.get 2
        local.set 13
        local.get 3
        local.set 14
        local.get 4
        local.set 15
        local.get 7
        local.set 16
        loop
            HALF_SIZE 9, 10, 12, 13, 17
            HALF_SIZE 10, 11, 14, 15, 17
          .irp p, 9, 10, 11
            STEP \p, 16
          .endr
          .irp p, 12, 13, 14, 15
            STEP \p, 8
          .endr
            local.get 16
            i32.const 8
            i32.sub
            local.tee 16
            i32.const 0
            i32.gt_s
            br_if 0
        end_loop
        SET 1, 1, i32.add, 6
        SET 2, 2, i32.add, 6
        SET 3, 3, i32.add, 6
        SET 4, 4, i32.add, 6
        AGAIN 8, 1
    end_loop
ENDFUNCTION lowres


// ---------------------------------------------------------------------------------------------------------------
// 3. Scaling to another size, first along the rows and then down the columns. Each new pixel is made of several old
// ones, and each of them has its share.

// One new pixel: adds up pixels times shares, eight at a time. The last group may reach past the last share, so
// \last, a local, has 0 in the lanes that do not count.
// Locals: 7 the bytes of shares per pixel, 8 how far into them, 9 where the pixels are, 12 the last group.
.macro NEW_PIXEL to, t
    local.get 3
    local.get 5
    i32.load 0
    i32.add
    local.set 9
    STEP 5, 4
    v128.const 0, 0
    local.set \to
    i32.const 0
    local.set 8
    block
        loop
            local.get 8
            i32.const 16
            i32.add
            local.get 7
            i32.ge_u
            br_if 1
            local.get 9
            i16x8.load8x8_u 0
            local.get 4
            local.get 8
            i32.add
            v128.load 0
            i32x4.dot_i16x8_s
            local.get \to
            i32x4.add
            local.set \to
            STEP 9, 8
            STEP 8, 16
            br 0
        end_loop
    end_block
    local.get 9
    i16x8.load8x8_u 0
    local.get 4
    local.get 8
    i32.add
    v128.load 0
    local.get 12
    v128.and
    i32x4.dot_i16x8_s
    local.get \to
    i32x4.add
    local.set \to
    SET 4, 4, i32.add, 7
.endm

// Two vectors become one with the sums of their neighbours: a0 + a1, a2 + a3, b0 + b1, b2 + b3.
.macro NEIGHBOURS to, a, b
    local.get \a
    local.get \b
    i8x16.shuffle 0, 1, 2, 3, 8, 9, 10, 11, 16, 17, 18, 19, 24, 25, 26, 27
    local.get \a
    local.get \b
    i8x16.shuffle 4, 5, 6, 7, 12, 13, 14, 15, 20, 21, 22, 23, 28, 29, 30, 31
    i32x4.add
    local.set \to
.endm

// void scale_x(void* unused, int16_t* to, int width, const uint8_t* from, const int16_t* shares, const int32_t* places,
//              int count)
// One row: pixel i is made of "count" old ones that begin at places[i]. The result keeps seven more bits.
FUNCTION scale_x, (i32, i32, i32, i32, i32, i32, i32) -> ()
    .local i32, i32, i32, i32, i32, v128, v128, v128, v128, v128
    local.get 6
    i32.const 1
    i32.shl
    local.set 7
    v128.const 0, 1, 2, 3, 4, 5, 6, 7   // the lanes that count in the last group: those below count - 8 * full groups
    local.get 6
    i32.const 1
    i32.sub
    i32.const 7
    i32.and
    i16x8.splat
    i16x8.le_s
    local.set 12
    block
        loop                            // four new pixels
            local.get 2
            i32.const 4
            i32.lt_s
            br_if 1
          .irp to, 13, 14, 15, 16
            NEW_PIXEL \to
          .endr
            NEIGHBOURS 13, 13, 14
            NEIGHBOURS 15, 15, 16
            NEIGHBOURS 13, 13, 15
            local.get 1
            local.get 13
            i32.const 7
            i32x4.shr_s
            local.tee 13
            local.get 13
            i16x8.narrow_i32x4_s
            v128.store64_lane 0, 0
            STEP 1, 8
            local.get 2
            i32.const 4
            i32.sub
            local.set 2
            br 0
        end_loop
    end_block
    block
        loop                            // and what is left, one by one
            local.get 2
            i32.eqz
            br_if 1
            NEW_PIXEL 13
            NEIGHBOURS 13, 13, 13
            NEIGHBOURS 13, 13, 13
            local.get 1
            local.get 13
            i32.const 7
            i32x4.shr_s
            local.tee 13
            local.get 13
            i16x8.narrow_i32x4_s
            v128.store16_lane 0, 0
            STEP 1, 2
            local.get 2
            i32.const 1
            i32.sub
            local.set 2
            br 0
        end_loop
    end_block
ENDFUNCTION scale_x

// Eight new pixels at once: leaves them in \low and \high, as 32-bit sums. Rows are taken two by two, so that one
// instruction multiplies and adds. An odd last row goes with itself and a share of 0.
// Locals: 7 where we are in the row, in bytes, 8 how far into the shares, 9 and 10 the bytes of all and of pairs.
.macro DOWN_THE_COLUMN low, high
    local.get 12
    local.set \low
    local.get 13
    local.set \high
    i32.const 0
    local.set 8
    block
        loop
            local.get 8
            local.get 9
            i32.ge_u
            br_if 1
            local.get 2                 // two rows: their addresses are four bytes each, the shares two
            local.get 8
            i32.const 1
            i32.shl
            i32.add
            local.tee 11
            i32.load 0
            local.get 7
            i32.add
            v128.load 0
            local.set 16
            local.get 8
            local.get 10
            i32.lt_u
            if
                local.get 11
                i32.load 4
                local.get 7
                i32.add
                v128.load 0
                local.set 17
                local.get 0
                local.get 8
                i32.add
                v128.load32_splat 0
                local.set 18
            else
                v128.const 0, 0
                local.set 17
                local.get 0
                local.get 8
                i32.add
                v128.load16_splat 0
                local.set 18
            end_if
            local.get 16
            local.get 17
            i8x16.shuffle 0, 1, 16, 17, 2, 3, 18, 19, 4, 5, 20, 21, 6, 7, 22, 23
            local.get 18
            i32x4.dot_i16x8_s
            local.get \low
            i32x4.add
            local.set \low
            local.get 16
            local.get 17
            i8x16.shuffle 8, 9, 24, 25, 10, 11, 26, 27, 12, 13, 28, 29, 14, 15, 30, 31
            local.get 18
            i32x4.dot_i16x8_s
            local.get \high
            i32x4.add
            local.set \high
            STEP 8, 4
            br 0
        end_loop
    end_block
.endm

// void scale_y(const int16_t* shares, int count, const int16_t* const* rows, uint8_t* to, int width,
//              const uint8_t* dither, int offset)
// One row of pixels out of "count" rows that scale_x has made. The dither, eight numbers in turn, rounds.
FUNCTION scale_y, (i32, i32, i32, i32, i32, i32, i32) -> ()
    .local i32, i32, i32, i32, i32, v128, v128, v128, v128, v128, v128, v128
    local.get 5                         // the dither, turned round by the offset, times 4,096
    v128.load64_splat 0
    v128.const 0, 1, 2, 3, 4, 5, 6, 7, 0, 0, 0, 0, 0, 0, 0, 0
    local.get 6
    i8x16.splat
    i8x16.add
    v128.const 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7
    v128.and
    i8x16.swizzle
    i16x8.extend_low_i8x16_u
    local.tee 12
    i32x4.extend_high_i16x8_u
    i32.const 12
    i32x4.shl
    local.set 13
    local.get 12
    i32x4.extend_low_i16x8_u
    i32.const 12
    i32x4.shl
    local.set 12
    local.get 1
    i32.const 1
    i32.shl
    local.tee 9
    i32.const -4
    i32.and
    local.set 10
    block
        loop
            local.get 4
            i32.const 0
            i32.le_s
            br_if 1
            DOWN_THE_COLUMN 14, 15
            local.get 14
            i32.const 19
            i32x4.shr_s
            local.get 15
            i32.const 19
            i32x4.shr_s
            i16x8.narrow_i32x4_s
            local.tee 14
            local.get 14
            i8x16.narrow_i16x8_u
            local.set 14
            local.get 4
            i32.const 8
            i32.lt_s
            if                          // the end of the row: 4, 2 and 1 pixels, as many as are left
                local.get 4
                i32.const 4
                i32.and
                if
                    local.get 3
                    local.get 14
                    v128.store32_lane 0, 0
                    STEP 3, 4
                    local.get 14
                    i32.const 32
                    i64x2.shr_u
                    local.set 14
                end_if
                local.get 4
                i32.const 2
                i32.and
                if
                    local.get 3
                    local.get 14
                    v128.store16_lane 0, 0
                    STEP 3, 2
                    local.get 14
                    i32.const 16
                    i64x2.shr_u
                    local.set 14
                end_if
                local.get 4
                i32.const 1
                i32.and
                if
                    local.get 3
                    local.get 14
                    v128.store8_lane 0, 0
                end_if
                return
            end_if
            local.get 3
            local.get 14
            v128.store64_lane 0, 0
            STEP 3, 8
            STEP 7, 16
            local.get 4
            i32.const 8
            i32.sub
            local.set 4
            br 0
        end_loop
    end_block
ENDFUNCTION scale_y
