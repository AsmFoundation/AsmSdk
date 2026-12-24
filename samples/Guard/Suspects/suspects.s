// =============================================================================
// suspects.s - the suspects for ARM64: the same job as in suspects.asm, once right and then with one
// mistake each, and every version returns the right count. ARM64 has fewer traps than x64, and the
// ones it has are the same on every system.
//
// All of them: uint32_t count_...(const uint8_t* data, size_t length, uint8_t byte).
// =============================================================================

.include "asmsdk-gnu.inc"

// The loop they share. It changes x9 to x11, which every function may change; the count is in w0.
.macro COUNT
    mov     x9, x0
    mov     w0, #0
    and     w2, w2, #0xff                   // a byte argument says nothing about the bits above it
    cbz     x1, 2f
    add     x10, x9, x1
1:  ldrb    w11, [x9], #1
    cmp     w11, w2
    cinc    w0, w0, eq
    cmp     x9, x10
    b.ne    1b
2:
.endm

// The right one.
FUNCTION count_right
    COUNT
    ret
ENDFUNCTION count_right

// Uses x19 and never saves it. The caller had something in there.
FUNCTION count_loses_x19
    mov     x19, x0
    COUNT
    ret
ENDFUNCTION count_loses_x19

// The low halves of v8 to v15 are the caller's. The other vector registers are not, which is why this
// one is so easy to miss.
FUNCTION count_loses_d8
    dup     v8.16b, w2
    COUNT
    ret
ENDFUNCTION count_loses_d8

// Stores above its own stack: these bytes are the caller's variables.
FUNCTION count_borrows_the_stack
    str     x0, [sp]
    COUNT
    ret
ENDFUNCTION count_borrows_the_stack

// Changes how floats round, for everything that runs on this thread from now on.
FUNCTION count_rounds_down
    COUNT
    mrs     x9, fpcr
    orr     x9, x9, #(2 << 22)              // toward minus infinity
    msr     fpcr, x9
    ret
ENDFUNCTION count_rounds_down

// Reads 16 bytes at a time, the last ones too, and drops what lies outside. Right, until the
// buffer ends where the next page cannot be read.
FUNCTION count_reads_past_the_end
    dup     v1.16b, w2
    mov     x9, x0
    mov     w0, #0
    ADDRESS x12, first_bytes
1:  cbz     x1, 3f
    ldr     q0, [x9], #16
    cmeq    v0.16b, v0.16b, v1.16b
    cmp     x1, #16
    b.hs    2f
    sub     x13, x12, x1                    // a mask of x1 ones, then zeros
    ldr     q2, [x13, #16]
    and     v0.16b, v0.16b, v2.16b
    mov     x1, #16
2:  movi    v3.16b, #1
    and     v0.16b, v0.16b, v3.16b
    addv    b0, v0.16b
    umov    w11, v0.b[0]
    add     w0, w0, w11
    sub     x1, x1, #16
    b       1b
3:  ret
ENDFUNCTION count_reads_past_the_end

// Compares all 32 bits of an argument that has 8. Compilers usually leave zeros above it; Apple's
// convention promises them, the others do not.
FUNCTION count_trusts_the_upper_half
    mov     x9, x0
    mov     w0, #0
    cbz     x1, 2f
    add     x10, x9, x1
1:  ldrb    w11, [x9], #1
    cmp     w11, w2
    cinc    w0, w0, eq
    cmp     x9, x10
    b.ne    1b
2:  ret
ENDFUNCTION count_trusts_the_upper_half

RODATA
.balign 16
first_bytes:
    .fill   16, 1, 0xff
    .fill   16, 1, 0
