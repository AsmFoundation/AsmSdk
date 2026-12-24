; =============================================================================
; guard.asm - calls a function as the strictest caller would, and reports every rule it broke. The x64
; half; guard.s is the ARM64 one.
;
; A calling convention is a contract: which registers a function must give back as it found them,
; which flags it must leave alone, whose stack it may write to. A compiler keeps it without being
; asked. A person writing assembly forgets, the function still returns the right number, and the
; program fails somewhere else, later, on one operating system out of three.
;
; guard_call gives every protected place a value nobody would write by accident, calls the function
; and looks again.
; =============================================================================

; The report. `broken` has a bit per rule: GPR + i for a general register, VECTOR + i for a vector
; register, and the rest by name. before and after hold the general registers, in this order:
; rbx rbp rdi rsi r12 r13 r14 r15 here, x19 to x29 on ARM64.
STRUCT guard_report, uint64_t result, uint64_t broken, uint64_t before[12], uint64_t after[12], uint32_t control_before, uint32_t control_after

%define GPR         0                       ; 8 registers here, room for 12
%define VECTOR      12                      ; xmm6 to xmm15, on Windows
%define CONTROL     22                      ; MXCSR: how floats round, and what they trap on
%define DIRECTION   23                      ; the direction flag: string instructions run backwards
%define UPPER       24                      ; ymm registers left dirty: vzeroupper is missing
%define X87         25                      ; x87 registers left in use: emms is missing
%define STACK       26                      ; the caller's stack was written to

%define CANARY      0xca11ed5afe000000      ; "called safe"; the last byte says which one

%define FRAME       128
%ifdef WINDOWS
%define ABOVE       48                      ; the first bytes the callee may not touch: after its 32
%else                                       ; bytes of shadow space and two arguments on Windows, and
%define ABOVE       0                       ; right above its return address elsewhere
%endif

section .bss
alignb 16
fpu:        resb 512                        ; fxsave's area: MXCSR, x87 state, xmm registers
vectors:    resb 16 * 10
; Not on the stack, because the stack pointer's neighbourhood is what the function may damage. The
; price: one call at a time. Tests that run side by side need a lock around guard_call.
report:     resq 1
has_upper:  resd 1                          ; 1: this processor can say whether ymm is dirty

section .text

; -----------------------------------------------------------------------------
; void guard_call(const void* function, const uint64_t* arguments, guard_report* report)
;
; arguments  six integers or pointers; a function that takes fewer ignores the rest
; report     filled in: the result (rax), the broken rules, and the registers before and after
; -----------------------------------------------------------------------------
PROTO void guard_call(const void* function, const uint64_t* arguments, guard_report* report)
FUNCTION guard_call, 3, rbx, rbp, rdi, rsi, r12, r13, r14, r15, xmm6, xmm7, xmm8, xmm9, xmm10, xmm11, xmm12, xmm13, xmm14, xmm15
    sub     rsp, FRAME + 8
    mov     r12, ARG1                       ; the function
    mov     r13, ARG2                       ; its arguments
    mov     [report], ARG3
    mov     r14, ARG3

    ; Can this processor tell a dirty ymm register? cpuid leaf 13, subleaf 1, bit 2: XGETBV with
    ; ecx = 1. Leaf 1 first: without OSXSAVE there is no XGETBV at all.
    xor     r15d, r15d
    mov     eax, 1
    cpuid
    and     ecx, (1 << 27) | (1 << 28)      ; OSXSAVE, AVX
    cmp     ecx, (1 << 27) | (1 << 28)
    jne     .known
    mov     eax, 13
    mov     ecx, 1
    cpuid
    shr     eax, 2
    and     eax, 1
    mov     r15d, eax
.known:
    mov     [has_upper], r15d

    stmxcsr [r14 + guard_report.control_before]
%assign i 0
%rep 8
    mov     rcx, CANARY + i
    mov     [r14 + guard_report.before + i * 8], rcx
%assign i i + 1
%endrep
    mov     rcx, CANARY + 0xff
    mov     [rsp + ABOVE], rcx
    mov     [rsp + ABOVE + 8], rcx
%ifdef WINDOWS                              ; System V callers expect no vector register back
%assign i 0
%rep 10
    mov     rcx, CANARY + 0x100 + i
    movq    xmm %+ %eval(i + 6), rcx
    punpcklqdq xmm %+ %eval(i + 6), xmm %+ %eval(i + 6)
    movdqa  [vectors + i * 16], xmm %+ %eval(i + 6)
%assign i i + 1
%endrep
%endif
    test    r15d, r15d
    jz      .no_upper
    vzeroupper                              ; clean before, so that dirt afterwards is the function's
.no_upper:

    mov     r10, r13
    mov     r11, r12
%ifdef WINDOWS
    mov     rax, [r10 + 32]                 ; arguments 5 and 6 are on the stack there
    mov     [rsp + 32], rax
    mov     rax, [r10 + 40]
    mov     [rsp + 40], rax
    mov     rcx, [r10]
    mov     rdx, [r10 + 8]
    mov     r8, [r10 + 16]
    mov     r9, [r10 + 24]
    mov     rdi, CANARY + 2                 ; protected there; elsewhere they are arguments
    mov     rsi, CANARY + 3
%else
    mov     rdi, [r10]
    mov     rsi, [r10 + 8]
    mov     rdx, [r10 + 16]
    mov     rcx, [r10 + 24]
    mov     r8, [r10 + 32]
    mov     r9, [r10 + 40]
%endif
    mov     rbx, CANARY + 0
    mov     rbp, CANARY + 1
    mov     r12, CANARY + 4
    mov     r13, CANARY + 5
    mov     r14, CANARY + 6
    mov     r15, CANARY + 7
    call    r11

    ; What the function left behind, taken down before this code disturbs it.
    mov     r11, [report]
    mov     [r11 + guard_report.result], rax
    mov     [r11 + guard_report.after + 0], rbx
    mov     [r11 + guard_report.after + 8], rbp
    mov     [r11 + guard_report.after + 16], rdi
    mov     [r11 + guard_report.after + 24], rsi
    mov     [r11 + guard_report.after + 32], r12
    mov     [r11 + guard_report.after + 40], r13
    mov     [r11 + guard_report.after + 48], r14
    mov     [r11 + guard_report.after + 56], r15
    xor     r9d, r9d                        ; the broken rules
    pushfq
    pop     r10
    cld
    bt      r10, 10
    jnc     .direction_kept
    bts     r9, DIRECTION
.direction_kept:

    cmp     dword [has_upper], 0
    je      .upper_clean
    mov     ecx, 1
    xgetbv                                  ; which registers hold anything but zeros right now
    test    eax, 4                          ; the upper halves of ymm
    jz      .upper_clean
    bts     r9, UPPER
    vzeroupper
.upper_clean:

    fxsave  [fpu]
    cmp     byte [fpu + 4], 0               ; a bit for each x87 register in use
    je      .x87_empty
    bts     r9, X87
    emms
.x87_empty:

    stmxcsr [r11 + guard_report.control_after]
    mov     eax, [r11 + guard_report.control_after]
    xor     eax, [r11 + guard_report.control_before]
    test    eax, 0xffc0                     ; the low six bits only remember what has happened, and
    jz      .control_kept                   ; anyone may add to them
    bts     r9, CONTROL
    ldmxcsr [r11 + guard_report.control_before]
.control_kept:

    mov     rcx, CANARY + 0xff
    cmp     [rsp + ABOVE], rcx
    jne     .stack_broken
    cmp     [rsp + ABOVE + 8], rcx
    je      .stack_kept
.stack_broken:
    bts     r9, STACK
.stack_kept:

%ifdef WINDOWS
%assign i 0
%rep 10
    movdqa  xmm0, [vectors + i * 16]
    pcmpeqb xmm0, xmm %+ %eval(i + 6)
    pmovmskb eax, xmm0
    cmp     eax, 0xffff
    je      .vector_kept_ %+ i
    bts     r9, VECTOR + i
.vector_kept_ %+ i:
%assign i i + 1
%endrep
%endif

%assign i 0
%rep 8
  %assign PROTECTED 1
  %ifndef WINDOWS
    %if i == 2 || i == 3                    ; rdi and rsi are the callee's to change
      %assign PROTECTED 0
    %endif
  %endif
  %if PROTECTED
    mov     rcx, CANARY + i
    cmp     rcx, [r11 + guard_report.after + i * 8]
    je      .register_kept_ %+ i
    bts     r9, GPR + i
.register_kept_ %+ i:
  %endif
%assign i i + 1
%endrep
    mov     [r11 + guard_report.broken], r9
    add     rsp, FRAME + 8
    RETURN                                  ; and guard_call itself keeps every rule it checks
ENDFUNCTION
