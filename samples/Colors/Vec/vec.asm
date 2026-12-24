; =============================================================================
; vec.asm - a SQLite extension, the x64 half: Windows, Linux and macOS.
; vec.s is the ARM64 half, with the same steps.
;
; It adds one SQL function to a SQLite that knows nothing of it:
;
;     vec_distance(a, b)    the Euclidean distance between two vectors, each a blob of
;                           32-bit floats; NULL when either is NULL; an SQL error when their
;                           lengths differ
;
; so that ORDER BY vec_distance(column, :wanted) LIMIT 5 finds the nearest rows.
;
; How SQLite takes an extension: it loads the library, calls sqlite3_vec_init (the name follows
; from the file's: vec.dll, libvec.so, libvec.dylib) and hands over the address of a table of
; its own functions. This library therefore links against nothing: every call goes through that
; table, and the same file works in Python's SQLite, in .NET's and in the sqlite3 program.
; =============================================================================

; struct sqlite3_api_routines of sqlite3ext.h: some 270 function pointers whose order never
; changes, because old extensions depend on it. Only the six used here have a name; each _nn is
; the room of the ones between. The SDK lays the line out and defines sqlite3_api.<field>.
STRUCT sqlite3_api, uint8_t _0[360], void* create_function, uint8_t _46[264], void* result_double, void* result_error, uint8_t _81[24], void* result_null, uint8_t _85[136], void* value_blob, void* value_bytes

; sqlite3.h: text in UTF-8; the same arguments always give the same result, so the query planner
; may factor calls out; and safe to use in views and triggers of a database one did not make.
%define SQLITE_UTF8          0x000000001
%define SQLITE_DETERMINISTIC 0x000000800
%define SQLITE_INNOCUOUS     0x000200000

section .rodata
name:       db "vec_distance", 0
mismatch:   db "vec_distance: the two vectors differ in length", 0

section .bss
alignb 8
; Written by every connection that loads the extension, always with the same values, so two
; threads that load it at once do no harm.
api:        resq 1
kernel:     resq 1                      ; squared_sse or squared_fma: what this CPU can run

section .text

; -----------------------------------------------------------------------------
; int sqlite3_vec_init(sqlite3 *db, char **error, const sqlite3_api_routines *api)
; SQLite's one call into a fresh extension. Returns create_function's result code.
; -----------------------------------------------------------------------------
FUNCTION sqlite3_vec_init, 3, rbx
    sub     rsp, 80                     ; one push: 16-aligned again; room for 8 arguments
    mov     [api], ARG3
    mov     r11, ARG1                   ; db: neither cpuid nor xgetbv touches r11
    mov     r10, ARG3
    mov     r10, [r10 + sqlite3_api.create_function]

    lea     rax, [squared_sse]          ; SSE2 is part of x86-64: always there
    mov     [kernel], rax
    mov     eax, 1
    cpuid                               ; changes ebx, which FUNCTION saves
    and     ecx, (1 << 12) | (1 << 27) | (1 << 28)      ; FMA, OSXSAVE, AVX
    cmp     ecx, (1 << 12) | (1 << 27) | (1 << 28)
    jne     .chosen
    xor     ecx, ecx
    xgetbv
    and     eax, 6                      ; and does the system save the xmm and ymm registers?
    cmp     eax, 6
    jne     .chosen
    lea     rax, [squared_fma]
    mov     [kernel], rax
.chosen:
    ; create_function(db, name, 2 arguments, flags, no user data, distance, no aggregate): eight
    ; arguments, which the two calling conventions place differently.
    lea     rax, [distance]
%ifdef WINDOWS
    mov     rcx, r11
    lea     rdx, [name]
    mov     r8d, 2
    mov     r9d, SQLITE_UTF8 | SQLITE_DETERMINISTIC | SQLITE_INNOCUOUS
    mov     qword [rsp + 32], 0         ; the first four slots are the callee's shadow space
    mov     [rsp + 40], rax
    mov     qword [rsp + 48], 0
    mov     qword [rsp + 56], 0
%else
    mov     rdi, r11
    lea     rsi, [name]
    mov     edx, 2
    mov     ecx, SQLITE_UTF8 | SQLITE_DETERMINISTIC | SQLITE_INNOCUOUS
    xor     r8d, r8d
    mov     r9, rax
    mov     qword [rsp], 0
    mov     qword [rsp + 8], 0
%endif
    call    r10                         ; SQLITE_OK or an error: ours to return as it is
    add     rsp, 80
    RETURN
ENDFUNCTION

; -----------------------------------------------------------------------------
; void distance(sqlite3_context *context, int argc, sqlite3_value **argv)
; What SQLite calls for each row. argc is 2, because create_function said so.
; -----------------------------------------------------------------------------
LOCAL_FUNCTION distance, 3, rbx, rbp, r12, r13, r14, r15
    sub     rsp, SHADOW_SPACE + 8       ; six pushes: 16-aligned again
    mov     rbp, ARG1                   ; the context
    mov     rbx, ARG3                   ; argv
    mov     r15, [api]

    mov     ARG1, [rbx]                 ; the blob first, its length after: the order SQLite asks
    call    [r15 + sqlite3_api.value_blob]      ; for, since either call may convert the value
    mov     r12, rax
    mov     ARG1, [rbx]
    call    [r15 + sqlite3_api.value_bytes]
    mov     r14d, eax
    mov     ARG1, [rbx + 8]
    call    [r15 + sqlite3_api.value_blob]
    mov     r13, rax
    mov     ARG1, [rbx + 8]
    call    [r15 + sqlite3_api.value_bytes]

    test    r12, r12                    ; NULL in, NULL out, as SQL's own functions do; an empty
    jz      .null                       ; blob has no address either
    test    r13, r13
    jz      .null
    cmp     eax, r14d
    jne     .mismatch
    and     r14d, -4                    ; whole floats only

    call    [kernel]                    ; the sum of the squared differences, in xmm0
    sqrtss  xmm0, xmm0
    cvtss2sd xmm1, xmm0
%ifndef WINDOWS
    movaps  xmm0, xmm1                  ; the 2nd argument is xmm1 on Windows, where registers go
%endif                                  ; by position, and the first float register elsewhere
    mov     ARG1, rbp
    call    [r15 + sqlite3_api.result_double]
    jmp     .done
.null:
    mov     ARG1, rbp
    call    [r15 + sqlite3_api.result_null]
    jmp     .done
.mismatch:
    mov     ARG1, rbp
    lea     ARG2, [mismatch]
    mov     ARG3d, -1                   ; up to the zero byte
    call    [r15 + sqlite3_api.result_error]
.done:
    add     rsp, SHADOW_SPACE + 8
    RETURN
ENDFUNCTION

; -----------------------------------------------------------------------------
; The kernels, with a convention of their own: r12 and r13 hold the vectors, r14d their length in
; bytes, a multiple of 4. They return the sum in xmm0 and change only rax, rcx and xmm0 to xmm5,
; which every calling convention lets a function change.
; -----------------------------------------------------------------------------

; squared_fma: 32 floats a step. A fused multiply-add takes four cycles and two can start in each,
; so one running sum would wait for itself; four sums keep both units busy.
squared_fma:
    xor     eax, eax
    vxorps  xmm0, xmm0, xmm0
    vxorps  xmm1, xmm1, xmm1
    vxorps  xmm2, xmm2, xmm2
    vxorps  xmm3, xmm3, xmm3
    mov     ecx, r14d
    and     ecx, -128                   ; the bytes in whole steps of four registers
    jz      .rest
.step:
%assign i 0
%rep 4
    vmovups ymm4, [r12 + rax + i * 32]
    vsubps  ymm4, ymm4, [r13 + rax + i * 32]
    vfmadd231ps ymm %+ i, ymm4, ymm4
%assign i i + 1
%endrep
    add     eax, 128
    cmp     eax, ecx
    jb      .step
    vaddps  ymm0, ymm0, ymm1            ; four sums of eight, into one of four
    vaddps  ymm2, ymm2, ymm3
    vaddps  ymm0, ymm0, ymm2
    vextractf128 xmm1, ymm0, 1
    vaddps  xmm0, xmm0, xmm1
.rest:
    vzeroupper                          ; SSE code follows, here and in SQLite
    jmp     squared_sse.more            ; which finishes what is left, from byte eax on

; squared_sse: 4 floats a step, then the last ones alone.
squared_sse:
    xor     eax, eax
    xorps   xmm0, xmm0
.more:                                  ; xmm0: four sums so far
    mov     ecx, r14d
    and     ecx, -16
    jmp     .check
.step:
    movups  xmm1, [r12 + rax]
    movups  xmm2, [r13 + rax]
    subps   xmm1, xmm2
    mulps   xmm1, xmm1
    addps   xmm0, xmm1
    add     eax, 16
.check:
    cmp     eax, ecx
    jb      .step
    movhlps xmm1, xmm0                  ; the four sums into one
    addps   xmm0, xmm1
    movaps  xmm1, xmm0
    shufps  xmm1, xmm1, 1
    addss   xmm0, xmm1
    jmp     .last
.one:
    movss   xmm1, [r12 + rax]
    subss   xmm1, [r13 + rax]
    mulss   xmm1, xmm1
    addss   xmm0, xmm1
    add     eax, 4
.last:
    cmp     eax, r14d
    jb      .one
    ret
