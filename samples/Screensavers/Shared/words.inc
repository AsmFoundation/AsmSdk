// =============================================================================
// words.inc - short words for what the three modules write most often.
//
// WebAssembly is a stack machine: "c = a + b" takes four lines, two that put
// the values on the stack, one that adds them and one that takes the sum off
// again. LET says it in one line and in the order of a sum. The machine code is
// the same, because a browser's compiler sees no difference between a local and
// a place on the stack.
//
// Locals have numbers in WebAssembly and no names. The large functions of these
// modules get names all the same: their body is a macro whose parameters are
// the names and whose defaults are the numbers. Inside, \grain is local 12.
// =============================================================================

// LET out, a, do, b: out = a do b. All three are locals, and out may be one of the other two.
.macro LET out, a, do, b
    local.get \a
    local.get \b
    \do
    local.set \out
.endm

// LETC out, a, do, type, number: out = a do number, for a number that is known now.
.macro LETC out, a, do, type, number
    local.get \a
    \type\().const \number
    \do
    local.set \out
.endm

// LET1 out, do, a: out = do(a).
.macro LET1 out, do, a
    local.get \a
    \do
    local.set \out
.endm

// MOVE out, a: out = a.
.macro MOVE out, a
    local.get \a
    local.set \out
.endm

// NUMBER out, type, number: out = number.
.macro NUMBER out, type, number
    \type\().const \number
    local.set \out
.endm

// LOAD out, do, address, offset: out = what stands in memory at a local's address plus a number.
.macro LOAD out, do, address, offset=0
    local.get \address
    \do \offset
    local.set \out
.endm

// STORE do, address, offset, value: puts a local into memory.
.macro STORE do, address, offset, value
    local.get \address
    local.get \value
    \do \offset
.endm

// LOOK out, table, index: sixteen lookups at once in a table of sixteen bytes. An index above 15 finds 0.
.macro LOOK out, table, index
    local.get \table
    local.get \index
    i8x16.swizzle
    local.set \out
.endm

// SWAP a, b, where, t: exchanges two registers in the lanes where a mask is set. t is overwritten.
.macro SWAP a, b, where, t
    local.get \a
    local.get \b
    v128.xor
    local.get \where
    v128.and
    local.tee \t
    local.get \a
    v128.xor
    local.set \a
    local.get \t
    local.get \b
    v128.xor
    local.set \b
.endm

// CHANCE s, t: the next sixteen random bytes. Four generators of the kind called xorshift run side by side in s;
// none of the four may ever be 0, because it would stay 0. t is overwritten.
.macro CHANCE s, t
    local.get \s
    i32.const 13
    i32x4.shl
    local.get \s
    v128.xor
    local.tee \s
    i32.const 17
    i32x4.shr_u
    local.get \s
    v128.xor
    local.tee \s
    i32.const 5
    i32x4.shl
    local.get \s
    v128.xor
    local.set \s
.endm

// SPLAT out, number: four copies of a number that is known now.
.macro SPLAT out, number
    v128.const \number, \number, \number, \number
    local.set \out
.endm

// FLIP a, b, c, d, t0, t1, t2, t3: four registers with four numbers each trade rows for columns. t0 to t3 are overwritten.
.macro FLIP a, b, c, d, t0, t1, t2, t3
    local.get \a
    local.get \b
    i8x16.shuffle 0, 1, 2, 3, 16, 17, 18, 19, 4, 5, 6, 7, 20, 21, 22, 23
    local.set \t0
    local.get \c
    local.get \d
    i8x16.shuffle 0, 1, 2, 3, 16, 17, 18, 19, 4, 5, 6, 7, 20, 21, 22, 23
    local.set \t1
    local.get \a
    local.get \b
    i8x16.shuffle 8, 9, 10, 11, 24, 25, 26, 27, 12, 13, 14, 15, 28, 29, 30, 31
    local.set \t2
    local.get \c
    local.get \d
    i8x16.shuffle 8, 9, 10, 11, 24, 25, 26, 27, 12, 13, 14, 15, 28, 29, 30, 31
    local.set \t3
    local.get \t0
    local.get \t1
    i8x16.shuffle 0, 1, 2, 3, 4, 5, 6, 7, 16, 17, 18, 19, 20, 21, 22, 23
    local.set \a
    local.get \t0
    local.get \t1
    i8x16.shuffle 8, 9, 10, 11, 12, 13, 14, 15, 24, 25, 26, 27, 28, 29, 30, 31
    local.set \b
    local.get \t2
    local.get \t3
    i8x16.shuffle 0, 1, 2, 3, 4, 5, 6, 7, 16, 17, 18, 19, 20, 21, 22, 23
    local.set \c
    local.get \t2
    local.get \t3
    i8x16.shuffle 8, 9, 10, 11, 12, 13, 14, 15, 24, 25, 26, 27, 28, 29, 30, 31
    local.set \d
.endm

// RANDOM seed: puts a random number from 0 to 1 on the stack. seed is an i32 that must not be 0.
.macro RANDOM seed
    local.get \seed
    i32.const 13
    i32.shl
    local.get \seed
    i32.xor
    local.tee \seed
    i32.const 17
    i32.shr_u
    local.get \seed
    i32.xor
    local.tee \seed
    i32.const 5
    i32.shl
    local.get \seed
    i32.xor
    local.tee \seed
    i32.const 8
    i32.shr_u
    f32.convert_i32_u
    f32.const 0x1p-24
    f32.mul
.endm
