// motion.wasm.s - predicts a block from another picture, moved by whole, half, quarter or eighth pixels.
.include "turbo.inc"


// ---------------------------------------------------------------------------------------------------------------
// 1. A quarter of a pixel is the average of two pictures that are half a pixel apart.

// Averages \count pixels at \a and \b into \to, rounding halves up. \at: how far into the row.
.macro AVERAGE count, to, a, b, at
    local.get \to
  .if \count == 16
    local.get \a
    v128.load \at
    local.get \b
    v128.load \at
    i8x16.avgr_u
    v128.store \at
  .elseif \count == 8
    local.get \a
    v128.load64_zero \at
    local.get \b
    v128.load64_zero \at
    i8x16.avgr_u
    v128.store64_lane \at, 0
  .elseif \count == 4
    local.get \a
    v128.load32_zero \at
    local.get \b
    v128.load32_zero \at
    i8x16.avgr_u
    v128.store32_lane \at, 0
  .else
    local.get \a
    v128.load16_splat \at
    local.get \b
    v128.load16_splat \at
    i8x16.avgr_u
    v128.store16_lane \at, 0
  .endif
.endm

// All rows of a block whose width is \wide or \wide + \rest. Locals 0 to 5: to, its row distance, a, its, b, its.
// Local 7: the rows to go.
.macro AVERAGE_ROWS wide, rest
    loop
        AVERAGE \wide, 0, 2, 4, 0
      .if \rest > 0
        AVERAGE \rest, 0, 2, 4, \wide
      .endif
        SET 0, 0, i32.add, 1
        SET 2, 2, i32.add, 3
        SET 4, 4, i32.add, 5
        AGAIN 7, 1
    end_loop
.endm

// Does a block of \width pixels, when that is what local 6 asks for, and returns.
.macro IF_WIDTH width, wide, rest
    local.get 6
    i32.const \width
    i32.eq
    if
        AVERAGE_ROWS \wide, \rest
        return
    end_if
.endm

// void average(uint8_t* to, intptr_t rowTo, const uint8_t* a, intptr_t rowA, const uint8_t* b, intptr_t rowB,
//              int width, int height)
// The widths that the encoder asks for, the usual ones first.
HIDDEN_FUNCTION average, (i32, i32, i32, i32, i32, i32, i32, i32) -> ()
    IF_WIDTH 16, 16, 0
    IF_WIDTH 8, 8, 0
    IF_WIDTH 4, 4, 0
    IF_WIDTH 20, 16, 4
    IF_WIDTH 12, 8, 4
    AVERAGE_ROWS 2, 0
ENDFUNCTION average


// ---------------------------------------------------------------------------------------------------------------
// 2. Weights: a picture that fades is predicted from a brighter or darker one.

// Loads \count pixels, 8, 4 or 2, as 16-bit numbers.
.macro WIDENED count, from, at
    local.get \from
  .if \count == 8
    i16x8.load8x8_u \at
  .elseif \count == 4
    v128.load32_zero \at
    i16x8.extend_low_i8x16_u
  .else
    v128.load16_splat \at
    i16x8.extend_low_i8x16_u
  .endif
.endm

// Stores the first \count of the eight 16-bit numbers in \x as pixels, 0 and 255 being the limits.
.macro NARROWED count, to, at, x
    local.get \to
    local.get \x
    local.get \x
    i8x16.narrow_i16x8_u
  .if \count == 8
    v128.store64_lane \at, 0
  .elseif \count == 4
    v128.store32_lane \at, 0
  .else
    v128.store16_lane \at, 0
  .endif
.endm

// The next \count pixels of a row: ((pixel * scale + half) >> shift) + offset. Locals: 7 scale, 8 half, 9 offset,
// 10 shift, 11 and 12 where we are in the row, 13 pixels to go, 14 for the way there.
.macro WEIGH count
    WIDENED \count, 12, 0
    local.get 7
    i16x8.mul
    local.get 8
    i16x8.add
    local.get 10
    i16x8.shr_s
    local.get 9
    i16x8.add
    local.set 14
    NARROWED \count, 11, 0, 14
    MOVE \count
.endm

// Moves both pointers of a row on by \count pixels.
.macro MOVE count
    local.get 11
    i32.const \count
    i32.add
    local.set 11
    local.get 12
    i32.const \count
    i32.add
    local.set 12
.endm

// void weigh(uint8_t* to, intptr_t rowTo, const uint8_t* from, intptr_t rowFrom, const weight* how, int width, int height)
// The weight's shift is 32 bytes into its record, the scale 36, and the offset 40.
HIDDEN_FUNCTION weigh, (i32, i32, i32, i32, i32, i32, i32) -> ()
    .local v128, v128, v128, i32, i32, i32, i32, v128
    local.get 4
    i32.load 36
    i16x8.splat
    local.set 7
    i32.const 1                         // half of 2^shift, and 0 when there is no shift
    local.get 4
    i32.load 32
    local.tee 10
    i32.shl
    i32.const 1
    i32.shr_u
    i16x8.splat
    local.set 8
    local.get 4
    i32.load 40
    i16x8.splat
    local.set 9
    loop
        local.get 0
        local.set 11
        local.get 2
        local.set 12
        local.get 5
        i32.const 8
        i32.ge_s
        if
            local.get 5
            local.set 13
            loop
                WEIGH 8
                local.get 13
                i32.const 8
                i32.sub
                local.tee 13
                i32.const 8
                i32.ge_s
                br_if 0
            end_loop
        end_if
        local.get 5
        i32.const 4
        i32.and
        if
            WEIGH 4
        end_if
        local.get 5
        i32.const 2
        i32.and
        if
            WEIGH 2
        end_if
        SET 0, 0, i32.add, 1
        SET 2, 2, i32.add, 3
        AGAIN 6, 1
    end_loop
ENDFUNCTION weigh

// The next \count pixels from two pictures: (a * weight + b * (64 - weight) + 32) >> 6.
// Locals: 9 and 10 the weights, 11 the number 32, 12 for the way there.
.macro BLEND count, at
    WIDENED \count, 2, \at
    local.get 9
    i16x8.mul
    WIDENED \count, 4, \at
    local.get 10
    i16x8.mul
    i16x8.add
    local.get 11
    i16x8.add
    i32.const 6
    i16x8.shr_s
    local.set 12
    NARROWED \count, 0, \at, 12
.endm

// void avg_WxH(uint8_t* to, intptr_t rowTo, const uint8_t* a, intptr_t rowA, const uint8_t* b, intptr_t rowB, int weight)
// The average of two predictions. A weight of 32 is an even one, and by far the most usual.
.macro AVG width, height
FUNCTION avg_\width\()x\height, (i32, i32, i32, i32, i32, i32, i32) -> ()
    .local i32, i32, v128, v128, v128, v128
    i32.const \height
    local.set 7
    local.get 6
    i32.const 32
    i32.eq
    if
        AVERAGE_ROWS \width, 0
        return
    end_if
    local.get 6
    i16x8.splat
    local.set 9
    i32.const 64
    local.get 6
    i32.sub
    i16x8.splat
    local.set 10
    i32.const 32
    i16x8.splat
    local.set 11
    loop
      .if \width == 16
        BLEND 8, 0
        BLEND 8, 8
      .else
        BLEND \width, 0
      .endif
        SET 0, 0, i32.add, 1
        SET 2, 2, i32.add, 3
        SET 4, 4, i32.add, 5
        AGAIN 7, 1
    end_loop
ENDFUNCTION avg_\width\()x\height
.endm
AVG 16, 16
AVG 16, 8
AVG 8, 16
AVG 8, 8
AVG 8, 4
AVG 4, 16
AVG 4, 8
AVG 4, 4


// ---------------------------------------------------------------------------------------------------------------
// 3. Brightness, moved by quarters of a pixel. The encoder keeps each picture four times: as it is, and moved by half
// a pixel to the right, down, and both. Each of the sixteen quarter positions is one of these or an average of two.

// The number of a picture for local \position, out of a list of sixteen in one constant: two bits for each, the first
// position in the lowest two. The pictures: 0 as it is, 1 moved to the right, 2 down, 3 both.
.macro PICTURE_FOR list, position
    i32.const \list
    local.get \position
    i32.const 1
    i32.shl
    i32.shr_u
    i32.const 3
    i32.and
.endm

// Finds the two blocks that a motion needs. In: 2 the four pictures, 3 their row distance, 4 and 5 the motion to the
// right and down, in quarters. Out: 9 the position within a pixel, quarters to the right plus four times those down;
// 10 the block in the first picture; 11 the one in the second.
//   position       0  1  2  3   4  5  6  7   8  9 10 11  12 13 14 15
//   first picture  0  1  1  1   0  1  1  1   2  3  3  3   0  1  1  1
//   second         0  0  1  0   2  2  3  2   2  2  3  2   2  2  3  2
.macro FIND_PICTURES
    local.get 4
    i32.const 3
    i32.and
    local.get 5
    i32.const 3
    i32.and
    i32.const 2
    i32.shl
    i32.or
    local.set 9
    local.get 5                         // whole pixels: rows down times the row distance, plus columns
    i32.const 2
    i32.shr_s
    local.get 3
    i32.mul
    local.get 4
    i32.const 2
    i32.shr_s
    i32.add
    local.set 12
    local.get 2                         // the first picture; three quarters down, it is one row further
    PICTURE_FOR 0x54fe5454, 9
    i32.const 2
    i32.shl
    i32.add
    i32.load 0
    local.get 12
    i32.add
    local.get 3
    i32.const 0
    local.get 9
    i32.const 12
    i32.and
    i32.const 12
    i32.eq
    i32.select
    i32.add
    local.set 10
    local.get 2                         // the second one; three quarters to the right, it is one column further
    PICTURE_FOR -1162167792, 9
    i32.const 2
    i32.shl
    i32.add
    i32.load 0
    local.get 12
    i32.add
    local.get 9
    i32.const 3
    i32.and
    i32.const 3
    i32.eq
    i32.add
    local.set 11
.endm

// uint8_t* get_ref(uint8_t* to, intptr_t* rowTo, uint8_t* pictures[4], intptr_t row, int right, int down, int width,
//                  int height, const weight* how)
// Returns the block, and its row distance through rowTo: the picture's own pixels when one picture is enough, or
// else what was written to "to". A weight has a function 44 bytes into its record, or 0 there.
FUNCTION get_ref, (i32, i32, i32, i32, i32, i32, i32, i32, i32) -> (i32)
    .local i32, i32, i32, i32
    FIND_PICTURES
    local.get 9
    i32.const 5
    i32.and
    if
        local.get 0
        local.get 1
        i32.load 0
        local.get 10
        local.get 3
        local.get 11
        local.get 3
        local.get 6
        local.get 7
        CALL average
        local.get 8
        i32.load 44
        if
            local.get 0
            local.get 1
            i32.load 0
            local.get 0
            local.get 1
            i32.load 0
            local.get 8
            local.get 6
            local.get 7
            CALL weigh
        end_if
        local.get 0
        return
    end_if
    local.get 8
    i32.load 44
    if
        local.get 0
        local.get 1
        i32.load 0
        local.get 10
        local.get 3
        local.get 8
        local.get 6
        local.get 7
        CALL weigh
        local.get 0
        return
    end_if
    local.get 1
    local.get 3
    i32.store 0
    local.get 10
ENDFUNCTION get_ref

// void mc_luma(uint8_t* to, intptr_t rowTo, uint8_t* pictures[4], intptr_t row, int right, int down, int width,
//              int height, const weight* how)
// The same, but the block always goes to "to".
FUNCTION mc_luma, (i32, i32, i32, i32, i32, i32, i32, i32, i32) -> ()
    .local i32, i32, i32, i32
    FIND_PICTURES
    local.get 9
    i32.const 5
    i32.and
    i32.eqz
    if
        local.get 10                    // one picture: its average with itself is a copy
        local.set 11
        local.get 8
        i32.load 44
        if
            local.get 0
            local.get 1
            local.get 10
            local.get 3
            local.get 8
            local.get 6
            local.get 7
            CALL weigh
            return
        end_if
    end_if
    local.get 0
    local.get 1
    local.get 10
    local.get 3
    local.get 11
    local.get 3
    local.get 6
    local.get 7
    CALL average
    local.get 8
    i32.load 44
    if
        local.get 0
        local.get 1
        local.get 0
        local.get 1
        local.get 8
        local.get 6
        local.get 7
        CALL weigh
    end_if
ENDFUNCTION mc_luma


// ---------------------------------------------------------------------------------------------------------------
// 4. Color, moved by eighths of a pixel: each pixel is made of the four around it, the nearer ones counting more.
// Blue and red are side by side in the picture, and go to two places.

// The part along the row: four pairs of blue and red \at bytes into the row at local 3, with the pair to their right.
// Locals 9 and 10: how much the left and the right one count, 8 together.
.macro ALONG to, at, next
    local.get 3
    i16x8.load8x8_u \at
    local.get 9
    i16x8.mul
    local.get 3
    i16x8.load8x8_u \next
    local.get 10
    i16x8.mul
    i16x8.add
    local.set \to
.endm

// The part down the column, and the division by 64. Locals 11 and 12: how much the upper and the lower row count.
.macro DOWN upper, lower
    local.get \upper
    local.get 11
    i16x8.mul
    local.get \lower
    local.get 12
    i16x8.mul
    i16x8.add
    local.get 13
    i16x8.add
    i32.const 6
    i16x8.shr_u
.endm

// All rows for a width of \width: 8, 4 or 2. Locals 14 and 15: the upper row, 16 and 17: the lower one.
.macro COLOR_ROWS width
    ALONG 14, 0, 2
  .if \width == 8
    ALONG 15, 8, 10
  .endif
    loop
        SET 3, 3, i32.add, 4
        ALONG 16, 0, 2
      .if \width == 8
        ALONG 17, 8, 10
        DOWN 14, 16
        DOWN 15, 17
      .else
        DOWN 14, 16
        local.tee 14
        local.get 14
      .endif
        i8x16.narrow_i16x8_u
        local.tee 18
        local.get 18                    // blue in the first half, red in the second
        i8x16.shuffle 0, 2, 4, 6, 8, 10, 12, 14, 1, 3, 5, 7, 9, 11, 13, 15
        local.set 18
        local.get 0
        local.get 18
      .if \width == 8
        v128.store64_lane 0, 0
      .elseif \width == 4
        v128.store32_lane 0, 0
      .else
        v128.store16_lane 0, 0
      .endif
        local.get 1
        local.get 18
      .if \width == 8
        v128.store64_lane 0, 1
      .elseif \width == 4
        v128.store32_lane 0, 2
      .else
        v128.store16_lane 0, 4
      .endif
        local.get 16
        local.set 14
      .if \width == 8
        local.get 17
        local.set 15
      .endif
        SET 0, 0, i32.add, 2
        SET 1, 1, i32.add, 2
        AGAIN 8, 1
    end_loop
.endm

// Puts \motion & 7 into every lane of \far, and 8 minus that into every lane of \near.
.macro SHARES motion, near, far
    local.get \motion
    i32.const 7
    i32.and
    i16x8.splat
    local.set \far
    i32.const 8
    i16x8.splat
    local.get \far
    i16x8.sub
    local.set \near
.endm

// void mc_chroma(uint8_t* toBlue, uint8_t* toRed, intptr_t rowTo, const uint8_t* from, intptr_t row, int right,
//                int down, int width, int height)
FUNCTION mc_chroma, (i32, i32, i32, i32, i32, i32, i32, i32, i32) -> ()
    .local v128, v128, v128, v128, v128, v128, v128, v128, v128, v128
    SHARES 5, 9, 10
    SHARES 6, 11, 12
    i32.const 32
    i16x8.splat
    local.set 13
    local.get 3                         // whole pixels first; two bytes for each column
    local.get 6
    i32.const 3
    i32.shr_s
    local.get 4
    i32.mul
    i32.add
    local.get 5
    i32.const 3
    i32.shr_s
    i32.const 1
    i32.shl
    i32.add
    local.set 3
    local.get 7
    i32.const 8
    i32.eq
    if
        COLOR_ROWS 8
        return
    end_if
    local.get 7
    i32.const 4
    i32.eq
    if
        COLOR_ROWS 4
        return
    end_if
    COLOR_ROWS 2
ENDFUNCTION mc_chroma
