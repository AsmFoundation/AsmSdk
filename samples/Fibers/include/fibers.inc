; =============================================================================
; fibers.inc - three new words for assembly, from a package.
;
;     <PackageReference Include="Samples.Fibers" Version="1.0.0" />        in the project
;     %include "fibers.inc"                                                in the source
;
;     SPAWN routine, argument     starts a fiber: the routine will run with the argument in rbx.
;                                 eax is 0 afterwards, or -1 when 4,096 fibers are alive already
;     YIELD                       lets the others run, and goes on in the next tick
;     SLEEP ticks                 the same, but not before that many ticks have passed (1 or more)
;
;     call fibers_run             runs them all, tick after tick, until the last routine returns.
;                                 ARG1: a function to call after every tick, or 0
;     call fibers_now             eax: how many ticks have passed
;
; A fiber is ordinary code with a stack of its own. It may be deep inside calls and loops when it
; sleeps, and goes on exactly there; that is what makes "fall, wait, fall" a loop instead of a table
; of states. Switching costs about twenty instructions and never asks the operating system.
;
; What a fiber may rely on:
;   - YIELD and SLEEP keep rbx, rbp, rsi, rdi and r12 to r15. Everything else is lost, xmm
;     registers and flags included, as after a call.
;   - Its stack is 4 KB, with nothing below to catch an overflow. Calls into the C library
;     belong in the function given to fibers_run, which runs on the program's own stack.
;   - Fibers take turns; only one runs at a time, and nothing interrupts it.
; =============================================================================
%ifndef FIBERS_INC
%define FIBERS_INC

extern fibers_spawn, fibers_yield, fibers_run, fibers_now

%macro SPAWN 2
    lea     rax, [rel %1]
    mov     rdx, %2
    call    fibers_spawn
%endmacro

%macro YIELD 0
    mov     eax, 1
    call    fibers_yield
%endmacro

%macro SLEEP 1
    mov     eax, %1
    call    fibers_yield
%endmacro

%endif
