// compare.wasm.s - how much two blocks of pixels differ. The encoder asks this more often than anything else.
.include "turbo.inc"


// ---------------------------------------------------------------------------------------------------------------
// 1. The distance between two blocks: the sum of |a - b| over all pixels. The search for motion starts with it.

// Adds |a - b| of sixteen pixels to the eight 16-bit sums in local \sums.
.macro DISTANCE sums, a, b
    local.get \a
    local.get \b
    i8x16.max_u
    local.get \a
    local.get \b
    i8x16.min_u
    i8x16.sub
    i16x8.extadd_pairwise_i8x16_u
    local.get \sums
    i16x8.add
    local.set \sums
.endm

// int sad_WxH(const uint8_t* a, intptr_t rowA, const uint8_t* b, intptr_t rowB)
// Locals: 4 the sums, 5 and 6 pixels, 7 the vectors to go.
.macro SAD width, height, vectors
FUNCTION sad_\width\()x\height, (i32, i32, i32, i32) -> (i32)
    .local v128, v128, v128, i32
    i32.const \vectors
    local.set 7
    loop
        ROWS \width, 0, 1
        local.set 5
        ROWS \width, 2, 3
        local.set 6
        DISTANCE 4, 5, 6
        AGAIN 7, 1
    end_loop
    local.get 4
    i32x4.extadd_pairwise_i16x8_u
    TOTAL 5
ENDFUNCTION sad_\width\()x\height
.endm
SAD 16, 16, 16
SAD 16, 8, 8
SAD 8, 16, 8
SAD 8, 8, 4
SAD 8, 4, 2
SAD 4, 16, 4
SAD 4, 8, 2
SAD 4, 4, 1

// Compares the next pixels of one more block with those in local \block. \other: a local for them.
.macro COMPARE width, p, row, block, other, sums
    ROWS \width, \p, \row
    local.set \other
    DISTANCE \sums, \block, \other
.endm

// Writes one block's total to the array in local \to, \at bytes from its start.
.macro REPORT to, at, sums, t
    local.get \to
    local.get \sums
    i32x4.extadd_pairwise_i16x8_u
    TOTAL \t
    i32.store \at
.endm

// void sad_x3_WxH(const uint8_t* block, const uint8_t* b0, .. b2, intptr_t row, int32_t sums[3])
// The distance from one block to three others. The block's own rows are 16 bytes apart.
// Locals: 6 to 8 the sums, 9 and 10 pixels, 11 the vectors to go, 12 the number 16.
.macro SAD_X3 width, height, vectors
FUNCTION sad_x3_\width\()x\height, (i32, i32, i32, i32, i32, i32) -> ()
    .local v128, v128, v128, v128, v128, i32, i32
    i32.const \vectors
    local.set 11
    i32.const 16
    local.set 12
    loop
        ROWS \width, 0, 12
        local.set 9
        COMPARE \width, 1, 4, 9, 10, 6
        COMPARE \width, 2, 4, 9, 10, 7
        COMPARE \width, 3, 4, 9, 10, 8
        AGAIN 11, 1
    end_loop
    REPORT 5, 0, 6, 10
    REPORT 5, 4, 7, 10
    REPORT 5, 8, 8, 10
ENDFUNCTION sad_x3_\width\()x\height
.endm
SAD_X3 16, 16, 16
SAD_X3 16, 8, 8
SAD_X3 8, 16, 8
SAD_X3 8, 8, 4
SAD_X3 8, 4, 2
SAD_X3 4, 8, 2
SAD_X3 4, 4, 1

// void sad_x4_WxH(const uint8_t* block, const uint8_t* b0, .. b3, intptr_t row, int32_t sums[4])
// Locals: 7 to 10 the sums, 11 and 12 pixels, 13 the vectors to go, 14 the number 16.
.macro SAD_X4 width, height, vectors
FUNCTION sad_x4_\width\()x\height, (i32, i32, i32, i32, i32, i32, i32) -> ()
    .local v128, v128, v128, v128, v128, v128, i32, i32
    i32.const \vectors
    local.set 13
    i32.const 16
    local.set 14
    loop
        ROWS \width, 0, 14
        local.set 11
        COMPARE \width, 1, 5, 11, 12, 7
        COMPARE \width, 2, 5, 11, 12, 8
        COMPARE \width, 3, 5, 11, 12, 9
        COMPARE \width, 4, 5, 11, 12, 10
        AGAIN 13, 1
    end_loop
    REPORT 6, 0, 7, 12
    REPORT 6, 4, 8, 12
    REPORT 6, 8, 9, 12
    REPORT 6, 12, 10, 12
ENDFUNCTION sad_x4_\width\()x\height
.endm
SAD_X4 16, 16, 16
SAD_X4 16, 8, 8
SAD_X4 8, 16, 8
SAD_X4 8, 8, 4
SAD_X4 8, 4, 2
SAD_X4 4, 8, 2
SAD_X4 4, 4, 1


// ---------------------------------------------------------------------------------------------------------------
// 2. The cost of a difference: SATD. Every 4 by 4 block of differences goes through a Hadamard transform, and the
// absolute values of its result are added up and halved. It says how many bits the difference will take, which the
// plain distance does not, and it is where the encoder spends the most time.
//
// The transform is two steps of additions and subtractions along each row, and two along each column. Their order is
// free. So the first step along the row comes first, because it stays inside one vector: the even pixels are the low
// bytes of its 16-bit lanes, and the odd ones the high bytes. The last step along the row is never done, because
// |x + y| + |x - y| is twice the larger of |x| and |y|, and the total is halved anyway. Nothing has to be shuffled.

// One vector of 16 pixels of each picture: \sums gets (a0 - b0) + (a1 - b1) for each pair of neighbours, and \diffs
// (a0 - b0) - (a1 - b1). \low: a local with 255 in every 16-bit lane. \a is used up.
.macro PAIRS sums, diffs, a, b, low
    local.get \a
    local.get \low
    v128.and
    local.get \b
    local.get \low
    v128.and
    i16x8.sub
    local.set \diffs                    // the even pixels
    local.get \a
    i32.const 8
    i16x8.shr_u
    local.get \b
    i32.const 8
    i16x8.shr_u
    i16x8.sub
    local.set \a                        // the odd ones
    SET \sums, \diffs, i16x8.add, \a
    SET \diffs, \diffs, i16x8.sub, \a
.endm

// The last step along the row for x op y: adds the larger of each pair of neighbours to \total. Only the even lanes
// of \total mean anything afterwards. For 16 by 16 pixels they reach 65,280 at most, so 16 bits are enough.
.macro LARGER total, x, op, y, t
    local.get \x
    local.get \y
    \op
    i16x8.abs
    local.tee \t
    local.get \t
    i32.const 16
    i32x4.shr_u
    i16x8.max_u
    local.get \total
    i16x8.add
    local.set \total
.endm

// Both steps along the columns of four rows, and then LARGER.
.macro COLUMNS total, r0, r1, r2, r3, t, u
    SET \t, \r0, i16x8.sub, \r1
    SET \r0, \r0, i16x8.add, \r1
    SET \r1, \r2, i16x8.sub, \r3
    SET \r2, \r2, i16x8.add, \r3
    LARGER \total, \r0, i16x8.add, \r2, \u
    LARGER \total, \r0, i16x8.sub, \r2, \u
    LARGER \total, \t, i16x8.add, \r1, \u
    LARGER \total, \t, i16x8.sub, \r1, \u
.endm

// Loads the rows that go through the transform side by side, one of each group of four: 16 pixels, or two rows of 8
// that are four rows apart, or up to four rows of 4. Moves the pointer on by one row. \four: four times \row.
.macro GROUP width, height, p, row, four
  .if \width == 16
    local.get \p
    v128.load 0
  .elseif \width == 8
   .if \height == 4
    local.get \p
    v128.load64_zero 0
   .else
    PLUS \p, \four
    local.get \p
    v128.load64_zero 0
    v128.load64_lane 0, 1
   .endif
  .elseif \height == 4
    local.get \p
    v128.load32_zero 0
  .elseif \height == 8
    PLUS \p, \four
    local.get \p
    v128.load32_zero 0
    v128.load32_lane 0, 1
  .else
    PLUS_THREE \p, \four
    PLUS_SHIFTED \p, \four, 1
    PLUS \p, \four
    local.get \p
    v128.load32_zero 0
    v128.load32_lane 0, 1
    v128.load32_lane 0, 2
    v128.load32_lane 0, 3
  .endif
    SET \p, \p, i32.add, \row
.endm

// One such row of both pictures: loads it and takes PAIRS of it.
.macro ROW_PAIRS width, height, sums, diffs
    GROUP \width, \height, 0, 1, 4
    local.set 16
    GROUP \width, \height, 2, 3, 5
    local.set 17
    PAIRS \sums, \diffs, 16, 17, 15
.endm

// int satd_WxH(const uint8_t* a, intptr_t rowA, const uint8_t* b, intptr_t rowB)
// Locals: 4 and 5 four times the row distances, 6 the groups to go, 7 to 10 the sums of four rows, 11 to 14 their
// differences, 15 the mask of the even pixels, 16 and 17 pixels, 18 the total.
.macro SATD width, height, groups
FUNCTION satd_\width\()x\height, (i32, i32, i32, i32) -> (i32)
    .local i32, i32, i32, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128
    local.get 1
    i32.const 2
    i32.shl
    local.set 4
    local.get 3
    i32.const 2
    i32.shl
    local.set 5
    i32.const 255
    i16x8.splat
    local.set 15
    i32.const \groups
    local.set 6
    loop
        ROW_PAIRS \width, \height, 7, 11
        ROW_PAIRS \width, \height, 8, 12
        ROW_PAIRS \width, \height, 9, 13
        ROW_PAIRS \width, \height, 10, 14
        COLUMNS 18, 7, 8, 9, 10, 16, 17
        COLUMNS 18, 11, 12, 13, 14, 16, 17
      .if \width == 8                   // each pair of rows held one from four rows further down: they are done too
        SET 0, 0, i32.add, 4
        SET 2, 2, i32.add, 5
      .endif
        AGAIN 6, 1
    end_loop
    local.get 18
    v128.const 65535, 65535, 65535, 65535
    v128.and
    TOTAL 16
ENDFUNCTION satd_\width\()x\height
.endm
SATD 16, 16, 4
SATD 16, 8, 2
SATD 8, 16, 2
SATD 8, 8, 1
SATD 8, 4, 1
SATD 4, 16, 1
SATD 4, 8, 1
SATD 4, 4, 1

// void satd_x3_WxH(const uint8_t* block, const uint8_t* b0, .. b2, intptr_t row, int32_t costs[3])
// void satd_x4_WxH(const uint8_t* block, const uint8_t* b0, .. b3, intptr_t row, int32_t costs[4])
.macro ONE_SATD width, height, p, row, to, at
    local.get \to
    local.get 0
    i32.const 16
    local.get \p
    local.get \row
    CALL satd_\width\()x\height
    i32.store \at
.endm
.macro SATD_X width, height
FUNCTION satd_x3_\width\()x\height, (i32, i32, i32, i32, i32, i32) -> ()
    ONE_SATD \width, \height, 1, 4, 5, 0
    ONE_SATD \width, \height, 2, 4, 5, 4
    ONE_SATD \width, \height, 3, 4, 5, 8
ENDFUNCTION satd_x3_\width\()x\height
FUNCTION satd_x4_\width\()x\height, (i32, i32, i32, i32, i32, i32, i32) -> ()
    ONE_SATD \width, \height, 1, 5, 6, 0
    ONE_SATD \width, \height, 2, 5, 6, 4
    ONE_SATD \width, \height, 3, 5, 6, 8
    ONE_SATD \width, \height, 4, 5, 6, 12
ENDFUNCTION satd_x4_\width\()x\height
.endm
SATD_X 16, 16
SATD_X 16, 8
SATD_X 8, 16
SATD_X 8, 8
SATD_X 8, 4
SATD_X 4, 8
SATD_X 4, 4
