// transform.wasm.s - turns differences into frequencies, and rounds those to the few numbers that a file holds.
.include "turbo.inc"


// ---------------------------------------------------------------------------------------------------------------
// 1. H.264's transform of 4 by 4 differences, two blocks side by side. It is the same for rows and columns, and adds
// whole numbers only, so the columns can go first: they need no shuffling. The encoder wants the result with rows
// and columns swapped, which is how it comes out of the second round.

// Row \n of the differences: the block at \block, 16 bytes a row, minus the prediction at \other, 32 bytes a row.
.macro DIFFERENCE to, block, at, other, other_at
    local.get \block
    i16x8.load8x8_u \at
    local.get \other
    i16x8.load8x8_u \other_at
    i16x8.sub
    local.set \to
.endm

// One round on four vectors, in place: r0 + r1 + r2 + r3, 2 r0 + r1 - r2 - 2 r3, r0 - r1 - r2 + r3,
// r0 - 2 r1 + 2 r2 - r3. \s and \t: locals for the way there.
.macro ROUND4 r0, r1, r2, r3, s, t
    SET \s, \r0, i16x8.add, \r3         // the outer two: their sum, and their difference in r0
    SET \r0, \r0, i16x8.sub, \r3
    SET \t, \r1, i16x8.add, \r2         // the inner two: their sum, and their difference in r3
    SET \r3, \r1, i16x8.sub, \r2
    SET \r2, \s, i16x8.sub, \t
    local.get \r0
    local.get \r0
    i16x8.add
    local.get \r3
    i16x8.add
    local.set \r1
    local.get \r0
    local.get \r3
    i16x8.sub
    local.get \r3
    i16x8.sub
    local.set \r3
    SET \r0, \s, i16x8.add, \t
.endm

// Weaves the numbers of two vectors: \lows gets a0 b0 a1 b1 a2 b2 a3 b3, and \highs the other half.
.macro WEAVE16 lows, highs, a, b, t
    local.get \a
    local.get \b
    i8x16.shuffle 8, 9, 24, 25, 10, 11, 26, 27, 12, 13, 28, 29, 14, 15, 30, 31
    local.set \t
    local.get \a
    local.get \b
    i8x16.shuffle 0, 1, 16, 17, 2, 3, 18, 19, 4, 5, 20, 21, 6, 7, 22, 23
    local.set \lows
    local.get \t
    local.set \highs
.endm

// The same with pairs of numbers.
.macro WEAVE32 lows, highs, a, b, t
    local.get \a
    local.get \b
    i8x16.shuffle 8, 9, 10, 11, 24, 25, 26, 27, 12, 13, 14, 15, 28, 29, 30, 31
    local.set \t
    local.get \a
    local.get \b
    i8x16.shuffle 0, 1, 2, 3, 16, 17, 18, 19, 4, 5, 6, 7, 20, 21, 22, 23
    local.set \lows
    local.get \t
    local.set \highs
.endm

// The same with four at a time: the first halves of a and b, and their second halves.
.macro WEAVE64 lows, highs, a, b, t
    local.get \a
    local.get \b
    i8x16.shuffle 8, 9, 10, 11, 12, 13, 14, 15, 24, 25, 26, 27, 28, 29, 30, 31
    local.set \t
    local.get \a
    local.get \b
    i8x16.shuffle 0, 1, 2, 3, 4, 5, 6, 7, 16, 17, 18, 19, 20, 21, 22, 23
    local.set \lows
    local.get \t
    local.set \highs
.endm

// void transform_two(int16_t to[2][16], const uint8_t* block, const uint8_t* other): two 4 by 4 blocks, side by side.
// Locals: 3 to 6 the rows, 7 and 8 for the way there.
HIDDEN_FUNCTION transform_two, (i32, i32, i32) -> ()
    .local v128, v128, v128, v128, v128, v128
    DIFFERENCE 3, 1, 0, 2, 0
    DIFFERENCE 4, 1, 16, 2, 32
    DIFFERENCE 5, 1, 32, 2, 64
    DIFFERENCE 6, 1, 48, 2, 96
    ROUND4 3, 4, 5, 6, 7, 8
    WEAVE16 3, 4, 3, 4, 7               // columns become rows, in both blocks at once
    WEAVE16 5, 6, 5, 6, 7
    WEAVE32 3, 5, 3, 5, 7
    WEAVE32 4, 6, 4, 6, 7
    WEAVE64 3, 4, 3, 4, 7
    WEAVE64 5, 6, 5, 6, 7
    ROUND4 3, 4, 5, 6, 7, 8
    WEAVE64 3, 4, 3, 4, 7               // the first halves are the left block, the second halves the right one
    WEAVE64 5, 6, 5, 6, 7
    local.get 0
    local.get 3
    v128.store 0
    local.get 0
    local.get 5
    v128.store 16
    local.get 0
    local.get 4
    v128.store 32
    local.get 0
    local.get 6
    v128.store 48
ENDFUNCTION transform_two

// Two blocks of a larger one: \at bytes into the coefficients, the block and the prediction.
.macro TWO at, block, other
    local.get 0
    i32.const \at
    i32.add
    local.get 1
    i32.const \block
    i32.add
    local.get 2
    i32.const \other
    i32.add
    CALL transform_two
.endm

// void sub8x8_dct(int16_t to[4][16], const uint8_t* block, const uint8_t* other)
FUNCTION sub8x8_dct, (i32, i32, i32) -> ()
    TWO 0, 0, 0
    TWO 64, 64, 128
ENDFUNCTION sub8x8_dct

// void sub16x16_dct(int16_t to[16][16], const uint8_t* block, const uint8_t* other): four times 8 by 8.
FUNCTION sub16x16_dct, (i32, i32, i32) -> ()
    TWO 0, 0, 0
    TWO 64, 64, 128
    TWO 128, 8, 8
    TWO 192, 72, 136
    TWO 256, 128, 256
    TWO 320, 192, 384
    TWO 384, 136, 264
    TWO 448, 200, 392
ENDFUNCTION sub16x16_dct

// void sub4x4_dct(int16_t to[16], const uint8_t* block, const uint8_t* other): the right half goes along unused.
FUNCTION sub4x4_dct, (i32, i32, i32) -> ()
    .local v128, v128, v128, v128, v128, v128
    DIFFERENCE 3, 1, 0, 2, 0
    DIFFERENCE 4, 1, 16, 2, 32
    DIFFERENCE 5, 1, 32, 2, 64
    DIFFERENCE 6, 1, 48, 2, 96
    ROUND4 3, 4, 5, 6, 7, 8
    WEAVE16 3, 4, 3, 4, 7
    WEAVE16 5, 6, 5, 6, 7
    WEAVE32 3, 5, 3, 5, 7
    WEAVE64 3, 4, 3, 3, 7
    WEAVE64 5, 6, 5, 5, 7
    ROUND4 3, 4, 5, 6, 7, 8
    WEAVE64 3, 4, 3, 4, 7
    WEAVE64 5, 6, 5, 6, 7
    local.get 0
    local.get 3
    v128.store 0
    local.get 0
    local.get 5
    v128.store 16
ENDFUNCTION sub4x4_dct


// ---------------------------------------------------------------------------------------------------------------
// 2. The transform of 8 by 8 differences, for smooth areas.

// Leaves \x + \x / 2 on the stack, the half rounded down.
.macro AND_A_HALF x
    local.get \x
    local.get \x
    i32.const 1
    i16x8.shr_s
    i16x8.add
.endm

// Leaves \x + \y / 2^\bits on the stack.
.macro PLUS_PART x, op, y, bits
    local.get \x
    local.get \y
    i32.const \bits
    i16x8.shr_s
    \op
.endm

// One round on eight vectors, in place. The even results come from the sums of opposite rows, the odd ones from
// their differences. \s to \v: locals for the way there.
.macro ROUND8 r0, r1, r2, r3, r4, r5, r6, r7, s, t, u, v
    SET \s, \r0, i16x8.sub, \r7         // differences: s, t, u, v from the outside in; the sums stay in r0 to r3
    SET \t, \r1, i16x8.sub, \r6
    SET \u, \r2, i16x8.sub, \r5
    SET \v, \r3, i16x8.sub, \r4
    SET \r0, \r0, i16x8.add, \r7
    SET \r1, \r1, i16x8.add, \r6
    SET \r2, \r2, i16x8.add, \r5
    SET \r3, \r3, i16x8.add, \r4
    SET \r4, \r0, i16x8.add, \r3        // the even half: the sums of sums, and their differences
    SET \r5, \r1, i16x8.add, \r2
    SET \r6, \r0, i16x8.sub, \r3
    SET \r7, \r1, i16x8.sub, \r2
    SET \r0, \r4, i16x8.add, \r5
    SET \r4, \r4, i16x8.sub, \r5
    PLUS_PART \r6, i16x8.add, \r7, 1
    local.set \r2
    local.get \r6
    i32.const 1
    i16x8.shr_s
    local.get \r7
    i16x8.sub
    local.set \r6
    local.get \t                        // the odd half: t + u + 1.5 s
    local.get \u
    i16x8.add
    AND_A_HALF \s
    i16x8.add
    local.set \r1
    local.get \s                        // s - v - 1.5 u
    local.get \v
    i16x8.sub
    AND_A_HALF \u
    i16x8.sub
    local.set \r3
    local.get \s                        // s + v - 1.5 t
    local.get \v
    i16x8.add
    AND_A_HALF \t
    i16x8.sub
    local.set \r5
    local.get \t                        // t - u + 1.5 v
    local.get \u
    i16x8.sub
    AND_A_HALF \v
    i16x8.add
    local.set \r7
    PLUS_PART \r1, i16x8.add, \r7, 2    // each of them with a quarter of its partner
    local.set \s
    PLUS_PART \r3, i16x8.add, \r5, 2
    local.set \t
    PLUS_PART \r5, i16x8.sub, \r3, 2
    local.set \r5
    local.get \r1
    i32.const 2
    i16x8.shr_s
    local.get \r7
    i16x8.sub
    local.set \r7
    local.get \s
    local.set \r1
    local.get \t
    local.set \r3
.endm

.macro STORE to, at, value
    local.get \to
    local.get \value
    v128.store \at
.endm

// void transform_eight(int16_t to[64], const uint8_t* block, const uint8_t* other)
// Locals: 3 to 10 the rows, 11 to 14 for the way there.
HIDDEN_FUNCTION transform_eight, (i32, i32, i32) -> ()
    .local v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128
    DIFFERENCE 3, 1, 0, 2, 0
    DIFFERENCE 4, 1, 16, 2, 32
    DIFFERENCE 5, 1, 32, 2, 64
    DIFFERENCE 6, 1, 48, 2, 96
    DIFFERENCE 7, 1, 64, 2, 128
    DIFFERENCE 8, 1, 80, 2, 160
    DIFFERENCE 9, 1, 96, 2, 192
    DIFFERENCE 10, 1, 112, 2, 224
    ROUND8 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14
    WEAVE16 3, 7, 3, 7, 11              // rows four apart, three times over: that swaps rows and columns
    WEAVE16 4, 8, 4, 8, 11
    WEAVE16 5, 9, 5, 9, 11
    WEAVE16 6, 10, 6, 10, 11
    WEAVE16 3, 5, 3, 5, 11
    WEAVE16 4, 6, 4, 6, 11
    WEAVE16 7, 9, 7, 9, 11
    WEAVE16 8, 10, 8, 10, 11
    WEAVE16 3, 4, 3, 4, 11
    WEAVE16 5, 6, 5, 6, 11
    WEAVE16 7, 8, 7, 8, 11
    WEAVE16 9, 10, 9, 10, 11
    ROUND8 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14
    STORE 0, 0, 3
    STORE 0, 16, 4
    STORE 0, 32, 5
    STORE 0, 48, 6
    STORE 0, 64, 7
    STORE 0, 80, 8
    STORE 0, 96, 9
    STORE 0, 112, 10
ENDFUNCTION transform_eight

// void sub8x8_dct8(int16_t to[64], const uint8_t* block, const uint8_t* other)
FUNCTION sub8x8_dct8, (i32, i32, i32) -> ()
    local.get 0
    local.get 1
    local.get 2
    CALL transform_eight
ENDFUNCTION sub8x8_dct8

.macro EIGHT at, block, other
    local.get 0
    i32.const \at
    i32.add
    local.get 1
    i32.const \block
    i32.add
    local.get 2
    i32.const \other
    i32.add
    CALL transform_eight
.endm

// void sub16x16_dct8(int16_t to[4][64], const uint8_t* block, const uint8_t* other)
FUNCTION sub16x16_dct8, (i32, i32, i32) -> ()
    EIGHT 0, 0, 0
    EIGHT 128, 8, 8
    EIGHT 256, 128, 256
    EIGHT 384, 136, 264
ENDFUNCTION sub16x16_dct8


// ---------------------------------------------------------------------------------------------------------------
// 3. Quantizing: each frequency becomes (|x| + bias) * factor / 65536 with the sign of x. Most of them become 0, and
// the encoder wants to know which blocks have anything left.

// Quantizes the eight numbers \at bytes into \numbers. \factors and \biases: locals with eight each. \found
// collects whatever is not 0. \x, \t: locals for the way there.
.macro QUANTIZE numbers, at, factors, biases, found, x, t
    local.get \numbers
    local.get \numbers
    v128.load \at
    local.tee \x
    i16x8.abs
    local.get \biases
    i16x8.add_sat_u
    local.tee \t
    local.get \factors
    i32x4.extmul_low_i16x8_u
    local.get \t
    local.get \factors
    i32x4.extmul_high_i16x8_u
    i8x16.shuffle 2, 3, 6, 7, 10, 11, 14, 15, 18, 19, 22, 23, 26, 27, 30, 31    // the upper half of each product
    local.get \x
    i32.const 15
    i16x8.shr_s
    local.tee \x                        // -1 where the number was negative: turning all bits and adding 1 negates
    v128.xor
    local.get \x
    i16x8.sub
    local.tee \t
    v128.store \at
    SET \found, \found, v128.or, \t
.endm

// int quant_4x4(int16_t numbers[16], const uint16_t factors[16], const uint16_t biases[16]): 1 if anything is left.
FUNCTION quant_4x4, (i32, i32, i32) -> (i32)
    .local v128, v128, v128, v128, v128
    local.get 1
    v128.load 0
    local.set 6
    local.get 2
    v128.load 0
    local.set 7
    QUANTIZE 0, 0, 6, 7, 3, 4, 5
    local.get 1
    v128.load 16
    local.set 6
    local.get 2
    v128.load 16
    local.set 7
    QUANTIZE 0, 16, 6, 7, 3, 4, 5
    local.get 3
    v128.any_true
ENDFUNCTION quant_4x4

// Quantizes block \n of four, and leaves a bit for it on the stack: 2^\n if anything is left.
.macro BLOCK_OF_FOUR n, at, at2
    v128.const 0, 0
    local.set 3
    QUANTIZE 0, \at, 6, 7, 3, 4, 5
    QUANTIZE 0, \at2, 8, 9, 3, 4, 5
    local.get 3
    v128.any_true
    i32.const \n
    i32.shl
.endm

// int quant_4x4x4(int16_t numbers[4][16], const uint16_t factors[16], const uint16_t biases[16]): a bit for each block.
// Locals: 3 what was found, 4 and 5 for the way there, 6 to 9 the factors and biases.
FUNCTION quant_4x4x4, (i32, i32, i32) -> (i32)
    .local v128, v128, v128, v128, v128, v128, v128
    local.get 1
    v128.load 0
    local.set 6
    local.get 2
    v128.load 0
    local.set 7
    local.get 1
    v128.load 16
    local.set 8
    local.get 2
    v128.load 16
    local.set 9
    BLOCK_OF_FOUR 0, 0, 16
    BLOCK_OF_FOUR 1, 32, 48
    i32.or
    BLOCK_OF_FOUR 2, 64, 80
    i32.or
    BLOCK_OF_FOUR 3, 96, 112
    i32.or
ENDFUNCTION quant_4x4x4

.macro EIGHT_WITH_THEIR_OWN at
    local.get 1
    v128.load \at
    local.set 6
    local.get 2
    v128.load \at
    local.set 7
    QUANTIZE 0, \at, 6, 7, 3, 4, 5
.endm

// int quant_8x8(int16_t numbers[64], const uint16_t factors[64], const uint16_t biases[64]): 1 if anything is left.
FUNCTION quant_8x8, (i32, i32, i32) -> (i32)
    .local v128, v128, v128, v128, v128
  .irp at, 0, 16, 32, 48, 64, 80, 96, 112
    EIGHT_WITH_THEIR_OWN \at
  .endr
    local.get 3
    v128.any_true
ENDFUNCTION quant_8x8

// int quant_4x4_dc(int16_t numbers[16], int factor, int bias): one factor and one bias for all sixteen.
FUNCTION quant_4x4_dc, (i32, i32, i32) -> (i32)
    .local v128, v128, v128, v128, v128
    local.get 1
    i16x8.splat
    local.set 6
    local.get 2
    i16x8.splat
    local.set 7
    QUANTIZE 0, 0, 6, 7, 3, 4, 5
    QUANTIZE 0, 16, 6, 7, 3, 4, 5
    local.get 3
    v128.any_true
ENDFUNCTION quant_4x4_dc
