// texture.wasm.s - measures with squares, and with transforms of 8 by 8 pixels. The encoder uses them to keep the
// grain of a picture, and to choose the size of its transform.
.include "turbo.inc"


// ---------------------------------------------------------------------------------------------------------------
// 1. The sum of squared differences.

// Adds the squares of the eight 16-bit differences on the stack to the four sums in \sums.
.macro SQUARES sums, t
    local.tee \t
    local.get \t
    i32x4.dot_i16x8_s
    local.get \sums
    i32x4.add
    local.set \sums
.endm

// Leaves the differences of eight pixels on the stack, \at_a and \at_b bytes from the two pointers.
.macro EIGHT_DIFFERENCES a, at_a, b, at_b
    local.get \a
    i16x8.load8x8_u \at_a
    local.get \b
    i16x8.load8x8_u \at_b
    i16x8.sub
.endm

// int ssd_WxH(const uint8_t* a, intptr_t rowA, const uint8_t* b, intptr_t rowB)
// Locals: 4 the sums, 5 for the way there, 6 the rows to go.
.macro SSD width, height
FUNCTION ssd_\width\()x\height, (i32, i32, i32, i32) -> (i32)
    .local v128, v128, i32
    i32.const \height
    local.set 6
    loop
      .if \width == 4
        local.get 0
        v128.load32_zero 0
        i16x8.extend_low_i8x16_u
        local.get 2
        v128.load32_zero 0
        i16x8.extend_low_i8x16_u
        i16x8.sub
      .else
        EIGHT_DIFFERENCES 0, 0, 2, 0
      .endif
        SQUARES 4, 5
      .if \width == 16
        EIGHT_DIFFERENCES 0, 8, 2, 8
        SQUARES 4, 5
      .endif
        SET 0, 0, i32.add, 1
        SET 2, 2, i32.add, 3
        AGAIN 6, 1
    end_loop
    local.get 4
    TOTAL 5
ENDFUNCTION ssd_\width\()x\height
.endm
SSD 16, 16
SSD 16, 8
SSD 8, 16
SSD 8, 8
SSD 8, 4
SSD 4, 16
SSD 4, 8
SSD 4, 4

// Leaves squares - sum * sum / 2^\shift on the stack: the squared differences without their average.
.macro VARIANCE squares, sum, shift
    local.get \squares
    local.get \sum
    local.get \sum
    i32.mul
    i32.const \shift
    i32.shr_u
    i32.sub
.endm

// int var2_8xH(const uint8_t* block, const uint8_t* other, int32_t squares[2]): blue and red at once. Red is 8 bytes
// after blue in the block, whose rows are 16 bytes apart, and 16 bytes after it in the prediction, with rows of 32.
// Locals: 3 the rows to go, 4 and 5 the squares, 6 and 7 the sums, 8 for the way there, 9 to 11 the numbers.
.macro VAR2 height, shift
FUNCTION var2_8x\height, (i32, i32, i32) -> (i32)
    .local i32, v128, v128, v128, v128, v128, i32, i32, i32
    i32.const \height
    local.set 3
    loop
        EIGHT_DIFFERENCES 0, 0, 1, 0
        local.tee 8
        local.get 6
        i16x8.add
        local.set 6
        local.get 8
        SQUARES 4, 8
        EIGHT_DIFFERENCES 0, 8, 1, 16
        local.tee 8
        local.get 7
        i16x8.add
        local.set 7
        local.get 8
        SQUARES 5, 8
        local.get 0
        i32.const 16
        i32.add
        local.set 0
        local.get 1
        i32.const 32
        i32.add
        local.set 1
        AGAIN 3, 1
    end_loop
    local.get 2
    local.get 4
    TOTAL 8
    local.tee 9
    i32.store 0
    local.get 2
    local.get 5
    TOTAL 8
    local.tee 10
    i32.store 4
    local.get 6
    i32x4.extadd_pairwise_i16x8_s
    TOTAL 8
    local.set 11
    VARIANCE 9, 11, \shift
    local.get 7
    i32x4.extadd_pairwise_i16x8_s
    TOTAL 8
    local.set 11
    VARIANCE 10, 11, \shift
    i32.add
ENDFUNCTION var2_8x\height
.endm
VAR2 8, 6
VAR2 16, 7


// ---------------------------------------------------------------------------------------------------------------
// 2. The Hadamard transform of 8 by 8 pixels: three steps along the rows and three along the columns. The first one
// along the row stays inside a vector, as in compare.wasm.s, and its results fill two vectors for each row of pixels.
// All functions below keep them in the same locals: 8 to 15 the sums of eight rows, 16 to 23 their differences, and
// 24 and 25 for the way there. A row of 16 pixels is two blocks of 8, side by side.

// Two steps along the columns: \r0 gets the sum of the four rows, the others the three other combinations.
.macro FOUR_DOWN r0, r1, r2, r3
    SET 24, \r0, i16x8.sub, \r1
    SET \r0, \r0, i16x8.add, \r1
    SET 25, \r2, i16x8.sub, \r3
    SET \r2, \r2, i16x8.add, \r3
    SET \r3, 24, i16x8.sub, 25
    SET \r1, 24, i16x8.add, 25
    SET 24, \r0, i16x8.sub, \r2
    SET \r0, \r0, i16x8.add, \r2
    local.get 24
    local.set \r2
.endm

// The third step: x + y and x - y, in place.
.macro HALVES x, y
    SET 24, \x, i16x8.sub, \y
    SET \x, \x, i16x8.add, \y
    local.get 24
    local.set \y
.endm

// The two steps along the row that are left, and the absolute values of their result, added to the four sums in
// \total. The very last step is not done: |x + y| + |x - y| is the larger one of |x| and |y| twice, once for each.
// \signs: a local with 1 and -1 in turn.
.macro ALONG_THE_ROW total, r, signs
    local.get \r
    i32x4.extadd_pairwise_i16x8_s
    i32x4.abs
    TWICE_THE_LARGER \total
    local.get \r
    local.get \signs
    i32x4.dot_i16x8_s
    i32x4.abs
    TWICE_THE_LARGER \total
.endm
.macro TWICE_THE_LARGER total
    local.tee 24
    local.get 24
    local.get 24
    i8x16.shuffle 4, 5, 6, 7, 0, 1, 2, 3, 12, 13, 14, 15, 8, 9, 10, 11
    i32x4.max_u
    local.get \total
    i32x4.add
    local.set \total
.endm

// Both halves of eight rows, from the first four and the last four, and then along the rows.
.macro EIGHT_BY_EIGHT total, signs
  .irp first, 8, 9, 10, 11, 16, 17, 18, 19
    HALVES_FROM \first
  .endr
  .irp r, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23
    ALONG_THE_ROW \total, \r, \signs
  .endr
.endm
.macro HALVES_FROM first
  .if \first == 8
    HALVES 8, 12
  .elseif \first == 9
    HALVES 9, 13
  .elseif \first == 10
    HALVES 10, 14
  .elseif \first == 11
    HALVES 11, 15
  .elseif \first == 16
    HALVES 16, 20
  .elseif \first == 17
    HALVES 17, 21
  .elseif \first == 18
    HALVES 18, 22
  .else
    HALVES 19, 23
  .endif
.endm

// The next row of both pictures: \sums gets (a0 - b0) + (a1 - b1) for each pair of neighbours, \diffs the difference.
// Locals: 5 the mask of the even pixels.
.macro ROW_OF_DIFFERENCES width, sums, diffs
    local.get 0
  .if \width == 16
    v128.load 0
  .else
    v128.load64_zero 0
  .endif
    local.tee 24
    local.get 5
    v128.and
    local.get 2
  .if \width == 16
    v128.load 0
  .else
    v128.load64_zero 0
  .endif
    local.tee 25
    local.get 5
    v128.and
    i16x8.sub
    local.set \diffs
    local.get 24
    i32.const 8
    i16x8.shr_u
    local.get 25
    i32.const 8
    i16x8.shr_u
    i16x8.sub
    local.set 24
    SET \sums, \diffs, i16x8.add, 24
    SET \diffs, \diffs, i16x8.sub, 24
    SET 0, 0, i32.add, 1
    SET 2, 2, i32.add, 3
.endm

// int sa8d_WxH(const uint8_t* a, intptr_t rowA, const uint8_t* b, intptr_t rowB): the absolute values of the
// transform of the differences, added up and divided by 4.
// Locals: 4 the groups of eight rows to go, 6 the signs, 7 the total.
.macro SA8D width, height, groups
FUNCTION sa8d_\width\()x\height, (i32, i32, i32, i32) -> (i32)
    .local i32, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128
    i32.const 255
    i16x8.splat
    local.set 5
    v128.const 1, -1, 1, -1, 1, -1, 1, -1
    local.set 6
    i32.const \groups
    local.set 4
    loop
        ROW_OF_DIFFERENCES \width, 8, 16
        ROW_OF_DIFFERENCES \width, 9, 17
        ROW_OF_DIFFERENCES \width, 10, 18
        ROW_OF_DIFFERENCES \width, 11, 19
        ROW_OF_DIFFERENCES \width, 12, 20
        ROW_OF_DIFFERENCES \width, 13, 21
        ROW_OF_DIFFERENCES \width, 14, 22
        ROW_OF_DIFFERENCES \width, 15, 23
        FOUR_DOWN 8, 9, 10, 11
        FOUR_DOWN 12, 13, 14, 15
        FOUR_DOWN 16, 17, 18, 19
        FOUR_DOWN 20, 21, 22, 23
        EIGHT_BY_EIGHT 7, 6
        AGAIN 4, 1
    end_loop
    local.get 7
    TOTAL 24
    i32.const 2
    i32.add
    i32.const 2
    i32.shr_u
ENDFUNCTION sa8d_\width\()x\height
.endm
SA8D 16, 16, 2
SA8D 8, 8, 1

// The next row of one picture, or for 8 by 16 pixels two rows that are eight apart, side by side.
// Locals: 0 the picture, 1 its row distance, 2 the groups to go, 3 eight times the row distance, 5 the mask.
.macro ROW_OF_PIXELS width, height, sums, diffs
  .if \width == 16
    local.get 0
    v128.load 0
  .elseif \height == 16
    PLUS 0, 3
    local.get 0
    v128.load64_zero 0
    v128.load64_lane 0, 1
  .else
    local.get 0
    v128.load64_zero 0
  .endif
    local.tee 24
    local.get 5
    v128.and
    local.set \diffs
    local.get 24
    i32.const 8
    i16x8.shr_u
    local.set 24
    SET \sums, \diffs, i16x8.add, 24
    SET \diffs, \diffs, i16x8.sub, 24
    SET 0, 0, i32.add, 1
.endm

// The last step of a 4 by 4 transform along the row: adds the larger of |x| and |y| for each pair of neighbours to
// the even lanes of local 4.
.macro FOUR_BY_FOUR r
    local.get \r
    i16x8.abs
    local.tee 24
    local.get 24
    i32.const 16
    i32x4.shr_u
    i16x8.max_u
    local.get 4
    i16x8.add
    local.set 4
.endm

// uint64_t hadamard_ac_WxH(const uint8_t* pixels, intptr_t row): how much texture a block has. The upper half of the
// result is a quarter of the 8 by 8 transform's absolute values, the lower one half of the 4 by 4 transform's, both
// without the averages of the blocks.
// Locals: 4 the 4 by 4 total, 6 the signs, 7 the 8 by 8 total, 26 the averages, 27 all averages added up.
.macro HADAMARD_AC width, height, groups
FUNCTION hadamard_ac_\width\()x\height, (i32, i32) -> (i64)
    .local i32, i32, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, i32
    i32.const 255
    i16x8.splat
    local.set 5
    v128.const 1, -1, 1, -1, 1, -1, 1, -1
    local.set 6
    local.get 1
    i32.const 3
    i32.shl
    local.set 3
    i32.const \groups
    local.set 2
    loop
        ROW_OF_PIXELS \width, \height, 8, 16
        ROW_OF_PIXELS \width, \height, 9, 17
        ROW_OF_PIXELS \width, \height, 10, 18
        ROW_OF_PIXELS \width, \height, 11, 19
        ROW_OF_PIXELS \width, \height, 12, 20
        ROW_OF_PIXELS \width, \height, 13, 21
        ROW_OF_PIXELS \width, \height, 14, 22
        ROW_OF_PIXELS \width, \height, 15, 23
        FOUR_DOWN 8, 9, 10, 11
        FOUR_DOWN 12, 13, 14, 15
        FOUR_DOWN 16, 17, 18, 19
        FOUR_DOWN 20, 21, 22, 23
      .irp r, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23
        FOUR_BY_FOUR \r
      .endr
        EIGHT_BY_EIGHT 7, 6
        local.get 8                     // the sum of all eight rows: the averages are what this adds up to
        i32x4.extadd_pairwise_i16x8_u
        local.get 26
        i32x4.add
        local.set 26
        AGAIN 2, 1
    end_loop
    local.get 26
    TOTAL 24
    local.set 27
    local.get 7
    TOTAL 24
    local.get 27
    i32.sub
    i32.const 2
    i32.shr_u
    i64.extend_i32_u
    i64.const 32
    i64.shl
    local.get 4
    v128.const 65535, 65535, 65535, 65535
    v128.and
    TOTAL 24
    i32.const 1
    i32.shl
    local.get 27
    i32.sub
    i32.const 1
    i32.shr_u
    i64.extend_i32_u
    i64.or
ENDFUNCTION hadamard_ac_\width\()x\height
.endm
HADAMARD_AC 16, 16, 2
HADAMARD_AC 16, 8, 1
HADAMARD_AC 8, 16, 1
HADAMARD_AC 8, 8, 1
