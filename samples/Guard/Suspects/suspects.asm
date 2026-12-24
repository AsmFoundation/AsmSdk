; =============================================================================
; suspects.asm - one job, counting how often a byte occurs in a buffer, written once right and then
; with one mistake each. Every version returns the right count. That is what makes these mistakes
; so hard to find: the function that made one works, and something else breaks.
;
; All of them: uint32_t count_...(const uint8_t* data, size_t length, uint8_t byte). They use a plain
; ret where a mistake is the point; FUNCTION's register list and RETURN would not let it happen.
; =============================================================================

section .text

; The loop they share. It changes rax, r10 and r11, which every convention lets a function change.
%macro COUNT 0
    xor     eax, eax
    xor     r10d, r10d
%%next:
    cmp     r10, ARG2
    jae     %%done
    cmp     byte [ARG1 + r10], ARG3b
    sete    r11b
    movzx   r11d, r11b
    add     eax, r11d
    inc     r10
    jmp     %%next
%%done:
%endmacro

; The right one.
FUNCTION count_right, 3
    COUNT
    RETURN
ENDFUNCTION

; Uses rbx for a moment and never says so: "FUNCTION count_loses_rbx, 3, rbx" and RETURN would save
; and restore it. The caller had something in there.
FUNCTION count_loses_rbx, 3
    mov     rbx, ARG1
    COUNT
    ret
ENDFUNCTION

; Fine on Linux and macOS, where all xmm registers are a function's own. On Windows the caller
; keeps xmm6 to xmm15.
FUNCTION count_loses_xmm6, 3
    movd    xmm6, ARG3d
    punpcklbw xmm6, xmm6
    COUNT
    ret
ENDFUNCTION

; The same trap with rsi: an argument on Linux and macOS, protected on Windows.
FUNCTION count_loses_rsi, 3
    COUNT
    lea     rsi, [rax + 1]
    ret
ENDFUNCTION

; Fine on Windows, where the 32 bytes above the return address are the function's to use. On Linux and
; macOS they are the caller's own variables.
FUNCTION count_borrows_the_stack, 3
    mov     [rsp + 8], ARG1
    COUNT
    ret
ENDFUNCTION

; Counts down once with std and forgets cld. The next memcpy of the C library copies backwards.
FUNCTION count_runs_backwards, 3
    COUNT
    std
    ret
ENDFUNCTION

; Changes how floats round, for everything that runs on this thread from now on.
FUNCTION count_rounds_down, 3
    COUNT
    sub     rsp, 8
    stmxcsr [rsp]
    or      dword [rsp], 0x2000
    ldmxcsr [rsp]
    add     rsp, 8
    ret
ENDFUNCTION

; Not wrong, but slow for others: while the upper halves of ymm registers are in use, older
; processors pay for every SSE instruction that follows.
FUNCTION count_forgets_vzeroupper, 3
    COUNT
    vcmptrueps ymm0, ymm0, ymm0
    ret
ENDFUNCTION

; Leaves an MMX register in use. The x87 unit shares them, and its next result is not a number.
FUNCTION count_forgets_emms, 3
    COUNT
    movd    mm0, eax
    ret
ENDFUNCTION

; Reads 16 bytes at a time, the last ones too, and drops what lies outside. Right, until the
; buffer ends where the next page cannot be read.
FUNCTION count_reads_past_the_end, 3, rbx, rsi
    movd    xmm1, ARG3d
    punpcklbw xmm1, xmm1
    punpcklwd xmm1, xmm1
    pshufd  xmm1, xmm1, 0
    mov     r11, ARG1                       ; the arguments' registers differ; rcx is needed below
    mov     rsi, ARG2
    xor     eax, eax
.next:
    test    rsi, rsi
    jz      .done
    movdqu  xmm0, [r11]
    pcmpeqb xmm0, xmm1
    pmovmskb ebx, xmm0
    cmp     rsi, 16
    jae     .whole
    mov     ecx, esi                        ; keep the first rsi bits of 16
    mov     edx, 1
    shl     edx, cl
    dec     edx
    and     ebx, edx
    mov     esi, 16
.whole:
    popcnt  ebx, ebx
    add     eax, ebx
    add     r11, 16
    sub     rsi, 16
    jmp     .next
.done:
    RETURN
ENDFUNCTION

; Compares all 64 bits of an argument that has 8. Compilers usually leave zeros above it, and
; nothing obliges them to.
FUNCTION count_trusts_the_upper_half, 3
    xor     eax, eax
    xor     r10d, r10d
.next:
    cmp     r10, ARG2
    jae     .done
    movzx   r11d, byte [ARG1 + r10]
    cmp     r11, ARG3
    jne     .skip
    inc     eax
.skip:
    inc     r10
    jmp     .next
.done:
    ret
ENDFUNCTION
