// =============================================================================
// vec.s - the SQLite extension's ARM64 half: win-arm64, linux-arm64, linux-musl-arm64, osx-arm64.
// vec.asm is the x64 half and says what the function does and how SQLite takes it; this file
// follows it step by step. One calling convention serves all four platforms here, so it is shorter.
// =============================================================================

.include "asmsdk-gnu.inc"

// The same line as in vec.asm: the SDK lays it out for this file too.
STRUCT sqlite3_api, uint8_t _0[360], void* create_function, uint8_t _46[264], void* result_double, void* result_error, uint8_t _81[24], void* result_null, uint8_t _85[136], void* value_blob, void* value_bytes

.set SQLITE_UTF8,          0x000000001
.set SQLITE_DETERMINISTIC, 0x000000800
.set SQLITE_INNOCUOUS,     0x000200000

RODATA
name:       .asciz "vec_distance"
mismatch:   .asciz "vec_distance: the two vectors differ in length"

.bss
.balign 8
api:        .skip 8                     // written by every connection, always with the same value

// int sqlite3_vec_init(sqlite3 *db, char **error, const sqlite3_api_routines *api)
FUNCTION sqlite3_vec_init
    ADDRESS x9, api
    str     x2, [x9]
    ldr     x9, [x2, #sqlite3_api.create_function]
    // create_function(db, name, 2 arguments, flags, no user data, distance, no aggregate): the
    // eight arguments fill x0 to x7, and the database is in x0 already.
    ADDRESS x1, name
    mov     w2, #2
    movz    w3, #(SQLITE_UTF8 | SQLITE_DETERMINISTIC)
    movk    w3, #(SQLITE_INNOCUOUS >> 16), lsl #16
    mov     x4, #0
    ADDRESS x5, distance
    mov     x6, #0
    mov     x7, #0
    br      x9                          // its result is ours: SQLITE_OK or an error
ENDFUNCTION sqlite3_vec_init

// void distance(sqlite3_context *context, int argc, sqlite3_value **argv): one row's call.
LOCAL_FUNCTION distance
    stp     x29, x30, [sp, #-64]!
    mov     x29, sp
    stp     x19, x20, [sp, #16]
    stp     x21, x22, [sp, #32]
    stp     x23, x24, [sp, #48]
    mov     x19, x0                     // the context
    mov     x20, x2                     // argv
    ADDRESS x21, api
    ldr     x21, [x21]

    ldr     x0, [x20]                   // the blob first, its length after, as SQLite asks
    ldr     x9, [x21, #sqlite3_api.value_blob]
    blr     x9
    mov     x22, x0
    ldr     x0, [x20]
    ldr     x9, [x21, #sqlite3_api.value_bytes]
    blr     x9
    mov     w24, w0
    ldr     x0, [x20, #8]
    ldr     x9, [x21, #sqlite3_api.value_blob]
    blr     x9
    mov     x23, x0
    ldr     x0, [x20, #8]
    ldr     x9, [x21, #sqlite3_api.value_bytes]
    blr     x9

    cbz     x22, 7f                     // NULL in, NULL out
    cbz     x23, 7f
    cmp     w0, w24
    b.ne    8f

    // The sum of the squared differences: 16 floats a step into four sums, which an M-series or
    // Neoverse core can all feed at once; then the last ones alone.
    movi    v0.4s, #0
    movi    v1.4s, #0
    movi    v2.4s, #0
    movi    v3.4s, #0
    lsr     w10, w24, #6                // whole steps of 64 bytes
    cbz     w10, 2f
1:  ld1     {v4.4s, v5.4s, v6.4s, v7.4s}, [x22], #64
    ld1     {v16.4s, v17.4s, v18.4s, v19.4s}, [x23], #64
    fsub    v4.4s, v4.4s, v16.4s
    fsub    v5.4s, v5.4s, v17.4s
    fsub    v6.4s, v6.4s, v18.4s
    fsub    v7.4s, v7.4s, v19.4s
    fmla    v0.4s, v4.4s, v4.4s
    fmla    v1.4s, v5.4s, v5.4s
    fmla    v2.4s, v6.4s, v6.4s
    fmla    v3.4s, v7.4s, v7.4s
    subs    w10, w10, #1
    b.ne    1b
    fadd    v0.4s, v0.4s, v1.4s
    fadd    v2.4s, v2.4s, v3.4s
    fadd    v0.4s, v0.4s, v2.4s
    faddp   v0.4s, v0.4s, v0.4s         // the four sums into one
    faddp   s0, v0.2s
2:  ubfx    w10, w24, #2, #4            // the floats left, up to 15; stray bytes do not count
    cbz     w10, 4f
3:  ldr     s4, [x22], #4
    ldr     s16, [x23], #4
    fsub    s4, s4, s16
    fmadd   s0, s4, s4, s0
    subs    w10, w10, #1
    b.ne    3b
4:  fsqrt   s0, s0
    fcvt    d0, s0
    mov     x0, x19
    ldr     x9, [x21, #sqlite3_api.result_double]
    b       9f
7:  mov     x0, x19
    ldr     x9, [x21, #sqlite3_api.result_null]
    b       9f
8:  mov     x0, x19
    ADDRESS x1, mismatch
    mov     w2, #-1                     // up to the zero byte
    ldr     x9, [x21, #sqlite3_api.result_error]
9:  blr     x9
    ldp     x19, x20, [sp, #16]
    ldp     x21, x22, [sp, #32]
    ldp     x23, x24, [sp, #48]
    ldp     x29, x30, [sp], #64
    ret
ENDFUNCTION distance
