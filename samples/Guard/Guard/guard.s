// =============================================================================
// guard.s - guard.asm's ARM64 half: win-arm64, linux-arm64, linux-musl-arm64, osx-arm64. guard.asm says
// what it is for. What a function has to keep is the same on all four: x19 to x29 and the low halves of
// v8 to v15 belong to the caller, and there is no direction flag, no x87 and nothing to clean up after.
// =============================================================================

.include "asmsdk-gnu.inc"

// The same report as in guard.asm.
STRUCT guard_report, uint64_t result, uint64_t broken, uint64_t before[12], uint64_t after[12], uint32_t control_before, uint32_t control_after

.set GPR,     0                             // x19 to x29: 11 registers
.set VECTOR,  12                            // d8 to d15
.set CONTROL, 22                            // FPCR: how floats round, and what they trap on
.set STACK,   26                            // the caller's stack was written to

// LOAD register, value: a 64-bit constant, 16 bits at a time.
.macro LOAD reg, value
    movz    \reg, #((\value) & 0xffff)
    movk    \reg, #(((\value) >> 16) & 0xffff), lsl #16
    movk    \reg, #(((\value) >> 32) & 0xffff), lsl #32
    movk    \reg, #(((\value) >> 48) & 0xffff), lsl #48
.endm

.set CANARY, 0xca11ed5afe000000             // "called safe"; the last byte says which one

.bss
.balign 8
report:     .skip 8                         // one call at a time, as in guard.asm

// void guard_call(const void* function, const uint64_t* arguments, guard_report* report)
PROTO void guard_call(const void* function, const uint64_t* arguments, guard_report* report)
FUNCTION guard_call
    stp     x29, x30, [sp, #-176]!
    mov     x29, sp
    stp     x19, x20, [sp, #16]
    stp     x21, x22, [sp, #32]
    stp     x23, x24, [sp, #48]
    stp     x25, x26, [sp, #64]
    stp     x27, x28, [sp, #80]
    stp     d8, d9, [sp, #96]
    stp     d10, d11, [sp, #112]
    stp     d12, d13, [sp, #128]
    stp     d14, d15, [sp, #144]
    sub     sp, sp, #16                     // the canary: right above the function's own stack

    ADDRESS x9, report
    str     x2, [x9]
    mov     x16, x0                         // the function
    mov     x17, x1                         // its arguments
    mrs     x9, fpcr
    str     w9, [x2, #guard_report.control_before]

    LOAD    x10, CANARY
    add     x11, x10, #0xff
    stp     x11, x11, [sp]
    add     x12, x2, #guard_report.before
    mov     x13, #0
1:  add     x14, x10, x13                   // x19 to x28 will hold CANARY + 0 to CANARY + 9
    str     x14, [x12, x13, lsl #3]
    add     x13, x13, #1
    cmp     x13, #10
    b.ne    1b
    str     x29, [x12, #80]                 // x29 keeps pointing at a real frame, which debuggers and
                                            // macOS expect at all times
    ldp     x19, x20, [x12]
    ldp     x21, x22, [x12, #16]
    ldp     x23, x24, [x12, #32]
    ldp     x25, x26, [x12, #48]
    ldp     x27, x28, [x12, #64]
    fmov    d8, x19                         // and d8 to d15 the first eight of the same values
    fmov    d9, x20
    fmov    d10, x21
    fmov    d11, x22
    fmov    d12, x23
    fmov    d13, x24
    fmov    d14, x25
    fmov    d15, x26

    ldp     x0, x1, [x17]
    ldp     x2, x3, [x17, #16]
    ldp     x4, x5, [x17, #32]
    blr     x16

    // What the function left behind.
    ADDRESS x9, report
    ldr     x9, [x9]
    str     x0, [x9, #guard_report.result]
    add     x12, x9, #guard_report.after
    stp     x19, x20, [x12]
    stp     x21, x22, [x12, #16]
    stp     x23, x24, [x12, #32]
    stp     x25, x26, [x12, #48]
    stp     x27, x28, [x12, #64]
    str     x29, [x12, #80]

    mov     x15, #0                         // the broken rules
    add     x11, x9, #guard_report.before
    mov     x13, #0
2:  ldr     x10, [x11, x13, lsl #3]         // x19 to x29
    ldr     x14, [x12, x13, lsl #3]
    cmp     x10, x14
    b.eq    3f
    mov     x10, #1
    lsl     x10, x10, x13
    orr     x15, x15, x10
3:  add     x13, x13, #1
    cmp     x13, #11
    b.ne    2b

.macro CHECK_VECTOR register, index
    fmov    x10, \register
    ldr     x14, [x11, #(8 * \index)]
    cmp     x10, x14
    b.eq    4f
    orr     x15, x15, #(1 << (VECTOR + \index))
4:
.endm
    CHECK_VECTOR d8, 0
    CHECK_VECTOR d9, 1
    CHECK_VECTOR d10, 2
    CHECK_VECTOR d11, 3
    CHECK_VECTOR d12, 4
    CHECK_VECTOR d13, 5
    CHECK_VECTOR d14, 6
    CHECK_VECTOR d15, 7

    mrs     x10, fpcr
    str     w10, [x9, #guard_report.control_after]
    ldr     w14, [x9, #guard_report.control_before]
    cmp     w10, w14
    b.eq    5f
    orr     x15, x15, #(1 << CONTROL)
    msr     fpcr, x14
5:
    ldp     x10, x14, [sp]
    LOAD    x13, CANARY + 0xff
    cmp     x10, x13
    ccmp    x14, x13, #0, eq
    b.eq    6f
    orr     x15, x15, #(1 << STACK)
6:
    str     x15, [x9, #guard_report.broken]

    // From sp, not from x29: the function may have lost it, and sp is back where it was or this
    // code would not be running.
    add     sp, sp, #16
    ldp     x19, x20, [sp, #16]
    ldp     x21, x22, [sp, #32]
    ldp     x23, x24, [sp, #48]
    ldp     x25, x26, [sp, #64]
    ldp     x27, x28, [sp, #80]
    ldp     d8, d9, [sp, #96]
    ldp     d10, d11, [sp, #112]
    ldp     d12, d13, [sp, #128]
    ldp     d14, d15, [sp, #144]
    ldp     x29, x30, [sp], #176
    ret
ENDFUNCTION guard_call
