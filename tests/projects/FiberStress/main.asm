; main.asm - 4,096 fibers at once, and 1,365 more in the stacks of finished ones.
;
; Each worker holds a value of its own in every register that SLEEP promises to keep, sleeps three
; times two calls deep, and checks them each time. The function between the ticks destroys every
; register a function may. A stack or a register that got mixed up shows as a wrong count.
%include "fibers.inc"
extern printf

%define ROOM    4096                        ; fibers.asm's FIBER_MAX
%define TOO_MANY 4                          ; how many more are asked for; each must be refused
%define SECOND  10000                       ; added to the number of a worker started by another one

section .rodata
result:     db "refused %d, finished %d, sum %llu, damaged %d, ticks seen %s", 10, 0
yes:        db "by all", 0
no:         db "differently", 0

section .bss
alignb 8
sum:        resq 1
refused:    resd 1
finished:   resd 1
damaged:    resd 1
ticks:      resd 1

section .text

FUNCTION main, 0, rbx
    sub     rsp, 48                         ; one push: 16-aligned; room for six arguments
    xor     ebx, ebx
.spawn:
    SPAWN   worker, rbx
    sub     [refused], eax                  ; -1 when there was no room
    inc     ebx
    cmp     ebx, ROOM + TOO_MANY
    jb      .spawn
    lea     ARG1, [between]
    call    fibers_run
    call    fibers_now
    lea     rcx, [yes]                      ; the scheduler's count of ticks, and ours
    lea     rdx, [no]
    cmp     eax, [ticks]
    cmove   rdx, rcx
    mov     rax, rdx
%ifdef WINDOWS
    mov     [rsp + 40], rax
    mov     eax, [damaged]
    mov     [rsp + 32], eax
    mov     r9, [sum]
    mov     r8d, [finished]
    mov     edx, [refused]
    lea     rcx, [result]
%else
    mov     r9, rax
    mov     r8d, [damaged]
    mov     rcx, [sum]
    mov     edx, [finished]
    mov     esi, [refused]
    lea     rdi, [result]
    xor     eax, eax                        ; no floating-point argument
%endif
    call    printf PLT
    xor     eax, eax
    add     rsp, 48
    RETURN
ENDFUNCTION

; between: the function fibers_run calls after each tick. Everything a callee may change, it does.
LOCAL_FUNCTION between, 0
    inc     dword [ticks]
    mov     rax, 0xdead0001
    mov     rcx, rax
    mov     rdx, rax
%ifndef WINDOWS                             ; the caller's own on Windows, free elsewhere
    mov     rsi, rax
    mov     rdi, rax
%endif
    mov     r8, rax
    mov     r9, rax
    mov     r10, rax
    mov     r11, rax
    RETURN
ENDFUNCTION

; worker(rbx its number)
worker:
    lea     rbp, [rbx + rbx * 2 + 1]
    lea     rsi, [rbx + 7]
    lea     rdi, [rbx + 9]
    mov     r12, rbx
    not     r12
    mov     r13, rbx
    shl     r13, 20
    mov     r14d, 3                         ; sleeps to go
    mov     r15, rsp
.again:
    call    deeper
    lea     rax, [rbx + rbx * 2 + 1]
    cmp     rbp, rax
    jne     .damaged
    lea     rax, [rbx + 7]
    cmp     rsi, rax
    jne     .damaged
    lea     rax, [rbx + 9]
    cmp     rdi, rax
    jne     .damaged
    mov     rax, rbx
    not     rax
    cmp     r12, rax
    jne     .damaged
    mov     rax, rbx
    shl     rax, 20
    cmp     r13, rax
    jne     .damaged
    cmp     r15, rsp
    jne     .damaged
    dec     r14d
    jnz     .again
    add     [sum], rbx
    inc     dword [finished]
    cmp     ebx, SECOND
    jae     .done                           ; one that was started by another starts no more
    mov     eax, ebx                        ; every third one starts one more, in the freed stacks
    xor     edx, edx
    mov     ecx, 3
    div     ecx
    test    edx, edx
    jnz     .done
    lea     rcx, [rbx + SECOND]
    SPAWN   worker, rcx
    sub     [refused], eax                  ; the very first one to finish finds no free stack yet:
    jmp     .done                           ; it is still standing on its own
.damaged:
    inc     dword [damaged]
.done:
    ret

deeper:                                     ; sleeps two calls below the worker, 1 to 8 ticks
    call    .deepest
    ret
.deepest:
    mov     ecx, ebx
    and     ecx, 7
    inc     ecx
    SLEEP   ecx
    ret
