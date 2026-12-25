; tracer.asm - runs a function one instruction at a time and keeps the registers after each one.
;
; The CPU has a flag for this, the trap flag: while it is set, the operating system gets control after every
; instruction. A debugger uses it from another process. This library uses it from inside: trace_call sets the
; flag and calls the function, and on_step, called by the operating system in the same thread, copies the
; registers into the next record and lets the function go on.
;
; What it costs: one round trip through the kernel an instruction, a few microseconds. It is for a test's
; small inputs, not for a program at work. One call at a time: the state below belongs to the whole process.

; One record: the registers as they were just before the instruction at rip ran.
; gpr: rax rcx rdx rbx rsp rbp rsi rdi r8 to r15, the order the CPU numbers them in. xmm: sixteen registers of
; sixteen bytes; the upper halves of ymm are not kept. memory: a copy of the watched bytes, so a store shows in the next record.
STRUCT trace_step, uint64_t rip, uint64_t flags, uint64_t gpr[16], uint8_t xmm[256], uint8_t memory[128]

%define TRAP_FLAG       0x100
%define WATCH_LIMIT     128             ; the room for watched bytes in a record

section .bss
alignb 16
next_step:      resq 1                  ; the record on_step fills next
room:           resq 1                  ; how many records are still free
seen:           resq 1                  ; how many instructions ran, recorded or not
watch_at:       resq 1                  ; the watched bytes, and how many
watch_size:     resq 1
home:           resq 1                  ; the address the function returns to: there the stepping ends
%ifdef LINUX
old_action:     resb 32                 ; the SIGTRAP handler that was there before (.NET has one)
new_action:     resb 32
%endif

section .text

%ifdef WINDOWS
extern AddVectoredExceptionHandler
extern RemoveVectoredExceptionHandler
; Where Windows keeps the registers of a stopped thread: a CONTEXT.
%define SAVED_FLAGS     0x44
%define SAVED_RIP       0xF8
%define SAVED_GPR       0x78            ; all sixteen, already in the CPU's order
%define SINGLE_STEP     0x80000004
%else
; Where Linux keeps them: the ucontext_t a signal handler gets.
%define SAVED_FLAGS     176
%define SAVED_RIP       168
%define SAVED_FPU       224             ; a pointer to the xmm registers' area
%define SYS_RT_SIGACTION 13
%define SYS_RT_SIGRETURN 15
%define SIGTRAP         5
%define SA_SIGINFO      4
%define SA_RESTORER     0x04000000
%endif
%define SAVED_XMM       0xA0            ; xmm0 within the area FXSAVE writes, on both

; int64_t trace_call(const void* function, const uint64_t* arguments, const void* watch, size_t watched,
;                    trace_step* steps, int64_t capacity)
; Calls function with the six integers at arguments and fills steps, one record an instruction, plus a last one
; for the state it returned with. watch: watched bytes (at most 128) copied into every record.
; Returns how many records the run needed. More than capacity means that the end was not recorded: the function
; still ran to its end. The function must not catch SIGTRAP or single-step exceptions itself.
PROTO int64_t trace_call(const void* function, const uint64_t* arguments, const void* watch, size_t watched, trace_step* steps, int64_t capacity)
FUNCTION trace_call, 6, rbx, rbp, rdi, rsi, r12, r13, r14, r15, xmm6, xmm7, xmm8, xmm9, xmm10, xmm11, xmm12, xmm13, xmm14, xmm15
    mov     rbp, rsp                    ; the frame on_step never sees: it stays below the caller's data
    sub     rsp, 64
    and     rsp, -16
    mov     [next_step], ARG5
    mov     [room], ARG6
    mov     [watch_at], ARG3
    mov     eax, WATCH_LIMIT            ; a longer watch would run into the next record
    cmp     ARG4, rax
    cmova   ARG4, rax
    mov     [watch_size], ARG4
    mov     qword [seen], 0
    lea     rax, [.home]
    mov     [home], rax
    mov     rbx, ARG1
    mov     r12, ARG2

%ifdef WINDOWS
    mov     ecx, 1                      ; before every other handler: .NET would take the step for a debugger's
    lea     rdx, [on_step]
    call    AddVectoredExceptionHandler
    mov     r13, rax
%else
    lea     rsi, [new_action]
    lea     rax, [on_step]
    mov     [rsi], rax
    mov     qword [rsi + 8], SA_SIGINFO | SA_RESTORER
    lea     rax, [restore]
    mov     [rsi + 16], rax
    mov     qword [rsi + 24], 0
    lea     rdx, [old_action]
    mov     edi, SIGTRAP
    mov     r10d, 8                     ; the size of a signal set
    mov     eax, SYS_RT_SIGACTION
    syscall
%endif

    mov     r11, r12
%ifdef WINDOWS
    mov     rax, [r11 + 32]             ; arguments five and six go on the stack here
    mov     [rsp + 32], rax
    mov     rax, [r11 + 40]
    mov     [rsp + 40], rax
%else
    mov     ARG5, [r11 + 32]
    mov     ARG6, [r11 + 40]
%endif
    mov     ARG1, [r11]
    mov     ARG2, [r11 + 8]
    mov     ARG3, [r11 + 16]
    mov     ARG4, [r11 + 24]
    pushfq
    or      qword [rsp], TRAP_FLAG
    popfq                               ; from here on: one stop after every instruction, this call included
    call    rbx
.home:                                  ; on_step has cleared the flag again

%ifdef WINDOWS
    mov     rcx, r13
    call    RemoveVectoredExceptionHandler
%else
    lea     rsi, [old_action]
    xor     edx, edx
    mov     edi, SIGTRAP
    mov     r10d, 8
    mov     eax, SYS_RT_SIGACTION
    syscall
%endif
    mov     rax, [seen]
    mov     rsp, rbp
    RETURN
ENDFUNCTION

; on_step: called by the operating system after every instruction of the traced function.
; Windows: LONG on_step(EXCEPTION_POINTERS*), a vectored exception handler. Linux: a SIGTRAP handler,
; void on_step(int, siginfo_t*, ucontext_t*).
LOCAL_FUNCTION on_step, 0, rdi, rsi, rbx
%ifdef WINDOWS
    mov     rax, [rcx]                  ; the exception's record: is this a step at all?
    cmp     dword [rax], SINGLE_STEP
    jne     .not_ours
    mov     rbx, [rcx + 8]              ; the CONTEXT
    lea     r9, [rbx + 0x100]           ; the FXSAVE area inside it
%else
    mov     rbx, rdx                    ; the ucontext_t
    mov     r9, [rbx + SAVED_FPU]
%endif
    inc     qword [seen]
    cmp     qword [room], 0             ; no record left: the function still runs to its end
    jle     .recorded
    dec     qword [room]
    mov     rdi, [next_step]
    mov     rax, [rbx + SAVED_RIP]
    mov     [rdi + trace_step.rip], rax
    mov     eax, [rbx + SAVED_FLAGS]
    mov     [rdi + trace_step.flags], rax
%ifdef WINDOWS
%assign i 0
%rep 16
    mov     rax, [rbx + SAVED_GPR + i * 8]
    mov     [rdi + trace_step.gpr + i * 8], rax
%assign i i + 1
%endrep
%else
    ; Linux keeps r8 to r15, rdi, rsi, rbp, rbx, rdx, rax, rcx and rsp, from byte 40 on.
%assign i 0
%rep 8
    mov     rax, [rbx + 40 + i * 8]
    mov     [rdi + trace_step.gpr + (8 + i) * 8], rax
%assign i i + 1
%endrep
%macro KEEP 2                           ; KEEP the register's number, its place in the ucontext_t
    mov     rax, [rbx + %2]
    mov     [rdi + trace_step.gpr + %1 * 8], rax
%endmacro
    KEEP    0, 144
    KEEP    1, 152
    KEEP    2, 136
    KEEP    3, 128
    KEEP    4, 160
    KEEP    5, 120
    KEEP    6, 112
    KEEP    7, 104
%endif
%assign i 0
%rep 16
    movups  xmm0, [r9 + SAVED_XMM + i * 16]
    movups  [rdi + trace_step.xmm + i * 16], xmm0
%assign i i + 1
%endrep
    lea     rax, [rdi + trace_step_size]
    mov     [next_step], rax
    mov     rsi, [watch_at]
    mov     rcx, [watch_size]
    add     rdi, trace_step.memory
    rep movsb
.recorded:
    mov     rax, [rbx + SAVED_RIP]      ; back in trace_call: stop. Anywhere else: one more instruction.
    cmp     rax, [home]
    je      .stop
    or      dword [rbx + SAVED_FLAGS], TRAP_FLAG    ; Windows clears it for every step
    jmp     .continue
.stop:
    and     dword [rbx + SAVED_FLAGS], ~TRAP_FLAG
.continue:
    mov     eax, -1                     ; Windows: go on where the thread was. Linux ignores the value.
    RETURN
%ifdef WINDOWS
.not_ours:                              ; an access violation, a C++ exception: someone else's
    xor     eax, eax
    RETURN
%endif
ENDFUNCTION

%ifdef LINUX
; restore: where on_step returns to. Linux wants every handler to end with this call.
restore:
    mov     eax, SYS_RT_SIGRETURN
    syscall
%endif
