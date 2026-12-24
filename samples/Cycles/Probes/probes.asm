; =============================================================================
; probes.asm - runs one generated loop and says how long it took.
;
; The loops themselves are not here: generate.cs writes them into loops.inc from instructions.txt
; during the build. This file gives them registers they can rely on, reads the clock around them, and
; hands their names to C#.
; =============================================================================
%include "loops.inc"                        ; probe_names, probe_loops, probe_total, CHAINED, ALONE

section .bss
alignb 64
ring:       resq 64

section .text

; int32_t probe_count(): how many instructions the list holds.
PROTO int32_t probe_count()
FUNCTION probe_count, 0
    mov     eax, probe_total
    RETURN
ENDFUNCTION

; int32_t probe_copies(kind): how often a loop repeats its instruction, 0 chained, 1 on its own.
PROTO int32_t probe_copies(int32_t kind)
FUNCTION probe_copies, 1
    mov     ecx, ARG1d
    mov     eax, CHAINED
    mov     edx, ALONE
    test    ecx, ecx
    cmovnz  eax, edx
    RETURN
ENDFUNCTION

; const uint8_t* probe_name_list(): the names, one after another, each ending in a zero byte.
PROTO const uint8_t* probe_name_list()
FUNCTION probe_name_list, 0
    lea     rax, [probe_names]
    RETURN
ENDFUNCTION

; -----------------------------------------------------------------------------
; probe_run: takes the loop `kind` (0 chained, 1 on its own) of instruction `index` `rounds` times
; around, 1 or more, and returns how far the processor's time stamp counter moved.
;
; That counter runs at a fixed rate while the core's own clock rises and falls, so its number means
; nothing alone. The C# side compares it with a loop whose cost is known: adds that wait for each
; other, one core cycle each.
; -----------------------------------------------------------------------------
PROTO uint64_t probe_run(int32_t index, int32_t kind, uint64_t rounds)
FUNCTION probe_run, 3, rbx, rsi, rdi, rbp, r12, r13, r14, r15, xmm6, xmm7, xmm8, xmm9, xmm10, xmm11, xmm12, xmm13, xmm14, xmm15
    mov     eax, ARG1d
    mov     r12d, ARG2d
    mov     rbp, ARG3
    lea     r13, [probe_loops]
    lea     eax, [r12 + rax * 2]
    movsxd  r14, dword [r13 + rax * 4]
    add     r14, r13                        ; the loop's address

    ; A ring of pointers, each to the one 23 places on. A chained load that always read the same
    ; address would be answered from the core's memory of the last one, faster than the cache.
    lea     rsi, [ring]
    xor     ecx, ecx
.pointer:
    lea     edx, [rcx + 23]
    and     edx, 63
    lea     rdx, [rsi + rdx * 8]
    mov     [rsi + rcx * 8], rdx
    inc     ecx
    cmp     ecx, 64
    jb      .pointer

    lfence                                  ; everything before is done; the clock starts here
    rdtsc
    shl     rdx, 32
    or      rdx, rax
    mov     r15, rdx                        ; no loop touches r15
    mov     rax, rsi                        ; what instructions.txt promises, and odd numbers in
    mov     rbx, 3                          ; the rest: zeros and ones can be quicker than others
    mov     edi, 5
    mov     rdx, 7
    mov     r8, 9
    mov     r9, 11
    mov     r10, 13
    mov     r11, 15
    mov     ecx, __float32__(1.0000001)     ; near 1, so no chain grows out of range
    vmovd   xmm15, ecx
    vbroadcastss ymm15, xmm15
%assign i 0
%rep 15
    vmovaps ymm %+ i, ymm15
%assign i i + 1
%endrep
    mov     rcx, rbp
    call    r14
    rdtscp                                  ; waits until the loop is done
    shl     rdx, 32
    or      rax, rdx
    sub     rax, r15
    vzeroupper
    RETURN
ENDFUNCTION
