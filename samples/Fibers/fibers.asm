; =============================================================================
; fibers.asm - a cooperative scheduler: what is behind SPAWN, YIELD and SLEEP (fibers.inc).
;
; To switch, a fiber pushes the registers it may expect back, stores its stack pointer and takes
; the scheduler's; the scheduler does the opposite. Nothing else distinguishes one fiber from
; another, so that is all there is to save.
;
; The functions are HIDDEN: other projects link and call them, and no library that contains them
; exports them.
; =============================================================================

%define FIBER_MAX   4096
%define FIBER_STACK 4096

section .bss
alignb 16
stacks:     resb FIBER_STACK * FIBER_MAX    ; a page nobody touches costs no memory
saved:      resq FIBER_MAX                  ; each fiber's stack pointer while it waits
wake:       resd FIBER_MAX                  ; the tick in which it may go on
; The numbers of the fibers: the first `count` belong to living ones, in the order they take turns,
; and the ones after that, up to `made`, are free to be used again.
ring:       resd FIBER_MAX
count:      resd 1
made:       resd 1
now:        resd 1                          ; ticks so far
current:    resd 1                          ; who is running
scheduler:  resq 1                          ; fibers_run's stack pointer while a fiber runs

section .text

; -----------------------------------------------------------------------------
; fibers_spawn(rax the routine, rdx its argument) -> eax 0, or -1 when there is no room.
; Its convention is SPAWN's own, not C's. Changes rax, rcx, r8 to r11.
;
; The new stack looks as if the fiber had yielded just before the routine's first instruction, so
; that starting one and resuming one are the same thing.
; -----------------------------------------------------------------------------
HIDDEN_FUNCTION fibers_spawn
    mov     r8d, [count]
    lea     r11, [ring]
    cmp     r8d, [made]
    jb      .reuse
    cmp     r8d, FIBER_MAX
    jae     .full
    mov     [r11 + r8 * 4], r8d             ; a number that was never used
    inc     dword [made]
.reuse:
    mov     r9d, [r11 + r8 * 4]             ; the fiber's number, at the end of the living
    inc     dword [count]

    lea     r10, [r9 + 1]                   ; the top of its stack, where the next one begins
    imul    r10, r10, FIBER_STACK
    lea     r11, [stacks]
    add     r10, r11
    lea     r11, [.finished]
    mov     [r10 - 8 * 3], r11              ; where the routine returns to. At its first instruction
    mov     [r10 - 8 * 4], rax              ; rsp is 16n + 8, as after any call
    mov     [r10 - 8 * 5], rdx              ; popped into rbx, the first register pushed
    sub     r10, 8 * 12                     ; the other seven start with whatever is there
    lea     r11, [saved]
    mov     [r11 + r9 * 8], r10
    lea     r11, [wake]
    mov     dword [r11 + r9 * 4], 0         ; ready at once
    xor     eax, eax
    ret
.full:
    mov     eax, -1
    ret
.finished:                                  ; the routine returned: a yield nobody comes back from
    xor     eax, eax
    jmp     fibers_yield
ENDFUNCTION

; -----------------------------------------------------------------------------
; fibers_yield(eax ticks): the running fiber waits. 0 means that it is over.
; -----------------------------------------------------------------------------
HIDDEN_FUNCTION fibers_yield
    push    rbx
    push    rbp
    push    rdi
    push    rsi
    push    r12
    push    r13
    push    r14
    push    r15
    mov     ecx, [current]
    lea     rdx, [saved]
    mov     [rdx + rcx * 8], rsp
    mov     rsp, [scheduler]
    ret                                     ; into fibers_run, at .back, with eax untouched
ENDFUNCTION

; fibers_now() -> eax the ticks so far
HIDDEN_FUNCTION fibers_now
    mov     eax, [now]
    ret
ENDFUNCTION

; -----------------------------------------------------------------------------
; fibers_run(ARG1 the function to call after each tick, or 0): returns when no fiber is left.
; An ordinary C function: it keeps what its caller expects, xmm6 to xmm15 on Windows included,
; which the fibers are free to change.
; -----------------------------------------------------------------------------
HIDDEN_FUNCTION fibers_run, 1, rbx, rbp, rdi, rsi, r12, r13, r14, r15, xmm6, xmm7, xmm8, xmm9, xmm10, xmm11, xmm12, xmm13, xmm14, xmm15
    sub     rsp, SHADOW_SPACE + 8
    mov     rbp, ARG1
    lea     r14, [ring]                     ; in registers that every calling convention keeps:
    lea     r15, [wake]                     ; the function after a tick may change rsi and rdi
    lea     r12, [saved]
.tick:
    xor     ebx, ebx                        ; whose turn it is: a place in the ring
.turn:
    cmp     ebx, [count]                    ; read each time: a fiber may have started others, and
    jae     .tick_over                      ; those begin in this same tick
    mov     r13d, [r14 + rbx * 4]
    mov     eax, [now]
    cmp     [r15 + r13 * 4], eax
    ja      .sleeping
    mov     [current], r13d
    mov     rax, [r12 + r13 * 8]
    call    switch
    test    eax, eax
    jz      .over
    add     eax, [now]
    mov     [r15 + r13 * 4], eax
.sleeping:
    inc     ebx
    jmp     .turn
.over:                                      ; the last living one takes its place and its turn, and
    mov     ecx, [count]                    ; its number becomes the first free one
    dec     ecx
    mov     edx, [r14 + rcx * 4]
    mov     [r14 + rbx * 4], edx
    mov     [r14 + rcx * 4], r13d
    mov     [count], ecx
    jmp     .turn
.tick_over:
    inc     dword [now]
    test    rbp, rbp
    jz      .no_hook
    call    rbp
.no_hook:
    cmp     dword [count], 0
    jne     .tick
    add     rsp, SHADOW_SPACE + 8
    RETURN
ENDFUNCTION

; switch(rax a fiber's stack pointer) -> eax what it passed to fibers_yield. Leaves fibers_run's
; registers and the place to come back to on the program's own stack, and takes the fiber's.
switch:
    push    rbx
    push    rbp
    push    rdi
    push    rsi
    push    r12
    push    r13
    push    r14
    push    r15
    lea     rcx, [.back]
    push    rcx
    mov     [scheduler], rsp
    mov     rsp, rax
    pop     r15
    pop     r14
    pop     r13
    pop     r12
    pop     rsi
    pop     rdi
    pop     rbp
    pop     rbx
    ret                                     ; into the fiber, where it left off
.back:
    pop     r15
    pop     r14
    pop     r13
    pop     r12
    pop     rsi
    pop     rdi
    pop     rbp
    pop     rbx
    ret
