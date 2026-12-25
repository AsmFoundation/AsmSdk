// turbo.inc - the steps that all of Turbo's sources use. In wasm assembly a local has a number and no name, so each
// macro takes the numbers of the locals it works on.

// to = x op y, all of them locals. Most of what follows is such steps, and four lines for each would hide them.
.macro SET to, x, op, y
    local.get \x
    local.get \y
    \op
    local.set \to
.endm

// Leaves the sum of two locals on the stack.
.macro PLUS x, y
    local.get \x
    local.get \y
    i32.add
.endm

// Leaves \x + \y * 2^\bits on the stack: the address of a row further down.
.macro PLUS_SHIFTED x, y, bits
    local.get \x
    local.get \y
    i32.const \bits
    i32.shl
    i32.add
.endm

// Leaves \x + \y * 3 on the stack.
.macro PLUS_THREE x, y
    local.get \x
    local.get \y
    i32.const 3
    i32.mul
    i32.add
.endm

// The end of a loop that counts down: takes \step off \count, and goes round again while something is left.
.macro AGAIN count, step
    local.get \count
    i32.const \step
    i32.sub
    local.tee \count
    br_if 0
.endm

// The four 32-bit numbers of the vector on the stack, added up into one i32. \t: a local for the way there.
.macro TOTAL t
    local.tee \t
    local.get \t
    local.get \t
    i8x16.shuffle 8, 9, 10, 11, 12, 13, 14, 15, 0, 1, 2, 3, 4, 5, 6, 7
    i32x4.add
    local.tee \t
    i32x4.extract_lane 0
    local.get \t
    i32x4.extract_lane 1
    i32.add
.endm

// Loads the next pixels of a block as one vector, and moves the pointer in local \p on: one row of 16 pixels, two
// rows of 8, or four rows of 4. The addresses go on the stack first, under the vector that they are loaded into.
.macro ROWS width, p, row
  .if \width == 16
    local.get \p
    v128.load 0
    SET \p, \p, i32.add, \row
  .elseif \width == 8
    PLUS \p, \row
    local.get \p
    v128.load64_zero 0
    v128.load64_lane 0, 1
    PLUS_SHIFTED \p, \row, 1
    local.set \p
  .else
    PLUS_THREE \p, \row
    PLUS_SHIFTED \p, \row, 1
    PLUS \p, \row
    local.get \p
    v128.load32_zero 0
    v128.load32_lane 0, 1
    v128.load32_lane 0, 2
    v128.load32_lane 0, 3
    PLUS_SHIFTED \p, \row, 2
    local.set \p
  .endif
.endm
