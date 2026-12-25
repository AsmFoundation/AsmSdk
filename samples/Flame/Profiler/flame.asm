; flame.asm - a .NET profiler: writes down every call and every return of every C# method.
;
; .NET loads this library when three environment variables name it, and from then on calls `on_call` and
; `on_return` around each method it compiles. Those two run between any two instructions of a program that
; does not know about them, so they may not change a single register. C cannot promise that. Assembly can.
;
; The notes go into a file that is mapped into memory: the one that the variable FLAME_FILE names, or
; app.flame in the current folder. The system writes it to the disk by itself, so it is complete even when the
; program is killed. It holds:
;       0   what a reader needs to know: the clock, how many notes there are
;    4096   the names of the methods, in UTF-16
;   16 MB   the notes: eight rings of a million each, in which the newest replace the oldest
%include "com.inc"

STRUCT flame_file, uint64_t magic, uint64_t names, uint64_t ticks0, uint64_t clock0, uint64_t ticks1, uint64_t clock1

%assign RINGS       8                   ; threads take turns to get one, so that few have to share
%assign RING_BITS   20                  ; two to this power notes in each: it wraps with one AND
%assign COUNTERS_AT 1024                ; how many notes each ring has seen, 128 bytes apart
%assign NAMES_AT    4096
%assign NOTES_AT    16 << 20
%assign FILE_SIZE   NOTES_AT + (RINGS << (RING_BITS + 4))
%assign RETURNED    0x40000000          ; marks a return; without it the note is a call
%assign THREADS     4096                ; places in the table that says which ring a thread writes to
%assign PATH_ROOM   1024                ; characters of FLAME_FILE on Windows; a longer path is not used

; Methods of .NET's profiling interfaces, by their place in the interface (corprof.idl, cor.h).
%define QueryInterface                  0
%define Release                         2
%define SetEventMask                    16
%define GetTokenAndMetaDataFromFunction 19
%define SetFunctionIDMapper2            59
%define SetEnterLeaveFunctionHooks3     61
%define GetTypeDefProps                 12
%define GetMethodProps                  30
%define GetNestedClassProps             62
%define ExceptionUnwindFunctionLeave    63      ; the one event that this profiler needs

%define COR_PRF_MONITOR_EXCEPTIONS      0x40
%define COR_PRF_MONITOR_ENTERLEAVE      0x1000

section .data
align 8
factory:            dq factory_methods          ; two objects, as C++ would lay them out:
profiler:           dq profiler_methods         ; a pointer to a table of functions
factory_methods:    dq query, one, one, create, nothing
profiler_methods:   dq query, one, one, start
                    times ExceptionUnwindFunctionLeave - 4 dq nothing
                    dq unwound
                    times 40 dq nothing         ; .NET has events for much more than this

section .rodata
align 4
info_id:    dd 0xB555ED4F               ; ICorProfilerInfo3
            dw 0x452A, 0x4E54
            db 0x8B, 0x39, 0xB5, 0x36, 0x0B, 0xAD, 0x32, 0xA0
import_id:  dd 0x7DAC8207               ; IMetaDataImport
            dw 0xD3AE, 0x4C75
            db 0x9B, 0x67, 0x92, 0x80, 0x1A, 0x49, 0x7D, 0x44
path:       db TEXT("app.flame"), 0
path_name:  db TEXT("FLAME_FILE"), 0

section .bss
alignb 8
info:       resq 1                      ; .NET's side: the interface that answers questions
file:       resq 1                      ; where the notes are in memory
ring_of:    resb THREADS                ; by the end of a thread's number: its ring, counted from 1; 0 is new
given:      resd 1                      ; how many threads have got one
%ifdef WINDOWS
chosen:     resw PATH_ROOM              ; what FLAME_FILE says
%endif

section .text

; ---- what .NET asks for when it starts ----

; int32_t DllGetClassObject(const GUID* class, const GUID* interface, void** out)
; The first call. Gives the object that makes profilers; returns 0, "fine", as all of these do.
FUNCTION DllGetClassObject, 3
    lea     rax, [factory]
    mov     [ARG3], rax
    xor     eax, eax
    RETURN
ENDFUNCTION

; int32_t create(void* this, void* outer, const GUID* interface, void** out)
; "Make me a profiler." There is one, and it is always the same.
LOCAL_FUNCTION create, 4
    lea     rax, [profiler]
    mov     [ARG4], rax
    xor     eax, eax
    RETURN
ENDFUNCTION

; int32_t query(void* this, const GUID* interface, void** out)
; "Are you also one of those?" Yes to the three interfaces .NET cannot do without, no to all newer ones:
; it then never calls what we do not have.
LOCAL_FUNCTION query, 3
    mov     eax, [ARG2]
    mov     [ARG3], ARG1
    cmp     eax, 1                      ; IUnknown begins with 0, IClassFactory with 1
    jbe     .yes
    cmp     eax, 0x8A8CC829             ; ICorProfilerCallback2
    je      .yes
    mov     qword [ARG3], 0
    mov     eax, 0x80004002             ; E_NOINTERFACE
    RETURN
.yes:
    xor     eax, eax
    RETURN
ENDFUNCTION

LOCAL_FUNCTION one                      ; AddRef and Release: both objects live as long as the process
    mov     eax, 1
    RETURN
ENDFUNCTION

LOCAL_FUNCTION nothing                  ; an event we do not need: "fine"
    xor     eax, eax
    RETURN
ENDFUNCTION

; int32_t start(void* this, IUnknown* runtime)
; .NET is about to run the program. Returns E_FAIL when the file cannot be made: .NET then goes on without
; the profiler.
LOCAL_FUNCTION start, 2, rbx
    sub     rsp, CALL_FRAME
    mov     rbx, ARG2
    COM     rbx, QueryInterface, [info_id], [info]
    test    eax, eax
    js      .done
    call    open_file
    test    rax, rax
    jle     .failed
    mov     [file], rax
    mov     dword [rax + flame_file.magic], "FLAM"
    mov     qword [rax + flame_file.names], NAMES_AT
    lea     r10, [rax + flame_file.ticks0]
    call    note_time
    mov     rbx, [info]
    COM     rbx, SetEventMask, COR_PRF_MONITOR_ENTERLEAVE | COR_PRF_MONITOR_EXCEPTIONS
    COM     rbx, SetEnterLeaveFunctionHooks3, [on_call], [on_return], [on_return]
    COM     rbx, SetFunctionIDMapper2, [name_method], 0
    jmp     .done
.failed:
    mov     eax, 0x80004005
.done:
    add     rsp, CALL_FRAME
    RETURN
ENDFUNCTION

; ---- the two hooks ----

; ring_of_new_thread(rdx its place in ring_of): r8d gets the ring after the last one given. Two threads with
; the same place may both come here; the first to write decides for both.
ring_of_new_thread:
    push    rcx
    mov     ecx, 1
    lock xadd [given], ecx
    and     ecx, RINGS - 1
    inc     ecx
    lea     r8, [ring_of]
    xor     eax, eax
    lock cmpxchg [r8 + rdx], cl
    movzx   r8d, byte [r8 + rdx]
    pop     rcx
    ret

; on_call(method), on_return(method): one note of 16 bytes: the time, the method, the thread. Any number of
; threads may be here at once: LOCK XADD gives each a place that nobody else gets.
%macro HOOK 3                           ; its name, the register that holds the method, the mark
%1:
    push    rax
    push    rdx
    push    r8
    push    r9
    mov     r9d, [THIS_THREAD]
    mov     edx, r9d
    shr     edx, THREAD_SHIFT
    and     edx, THREADS - 1
    lea     r8, [ring_of]
    movzx   r8d, byte [r8 + rdx]        ; a thread always writes to the same ring
    test    r8d, r8d
    jnz     %%ring
    call    ring_of_new_thread
%%ring:
    dec     r8d
    mov     eax, r8d
    shl     eax, 7
    add     rax, [file]
    mov     edx, 1
    lock xadd [rax + COUNTERS_AT], rdx
    and     edx, (1 << RING_BITS) - 1
    shl     r8d, RING_BITS
    add     r8d, edx                    ; the note's number among all eight million
    shl     r8, 4
    add     r8, [file]
    rdtsc                               ; the time, half in edx and half in eax
    mov     [r8 + NOTES_AT], eax
    mov     [r8 + NOTES_AT + 4], edx
    lea     eax, [%2 + %3]              ; the method, as name_method answered below
    mov     [r8 + NOTES_AT + 8], eax
    mov     [r8 + NOTES_AT + 12], r9d
    pop     r9
    pop     r8
    pop     rdx
    pop     rax
    ret
%endmacro

align 16
HOOK on_call, CALLED_METHOD, 0
align 16
HOOK on_return, ARG1, RETURNED

; int32_t unwound(void* this)
; An exception has ended a method, so it will never return. This writes a return without a name, which means: the
; innermost call of this thread that is still open. Without it, whatever runs next would seem to be inside it.
LOCAL_FUNCTION unwound
    xor     ARG1d, ARG1d
    call    on_return
    xor     eax, eax
    RETURN
ENDFUNCTION

; ---- the names ----

; uint64_t name_method(FunctionID function, void* data, int32_t* hook)
; Asked once each time .NET compiles a method. Writes its name into the file, as "Method", "Type" and the
; types around that one, each ending in a zero, and one zero more. Returns the place of the name, which is
; what on_call and on_return will get; 0 when the names have no room left.
%assign PART        256                 ; characters a name may have; a longer one is cut
%assign FRAME       CALL_FRAME + 32 + 2 * 4 * PART
%define MY(offset)  rsp + CALL_FRAME + offset
%define IMPORT      0                   ; the module's metadata: an IMetaDataImport
%define TOKEN       8                   ; the method's number in it
%define TYPE        12                  ; the type's number
%define LENGTH      16
%define NAME        32

; NEXT_PART: rbp moves behind the text that was just written there. LENGTH counts its final zero, and is the
; full length even when the text was cut.
%macro NEXT_PART 0
    mov     eax, [MY(LENGTH)]
    mov     ecx, PART
    cmp     eax, ecx
    cmova   eax, ecx
    lea     rbp, [rbp + 2 * rax]
%endmacro

LOCAL_FUNCTION name_method, 3, rbx, rbp, rdi, rsi, r12
    sub     rsp, FRAME
    mov     dword [ARG3], 1             ; yes, hook this one
    mov     r12, ARG1
    lea     rbp, [MY(NAME)]             ; where the next part goes
    mov     rbx, [info]
    COM     rbx, GetTokenAndMetaDataFromFunction, r12, [import_id], [MY(IMPORT)], [MY(TOKEN)]
    test    eax, eax
    js      .nameless
    mov     rbx, [MY(IMPORT)]
    mov     r12d, [MY(TOKEN)]
    COM     rbx, GetMethodProps, r12, [MY(TYPE)], rbp, PART, [MY(LENGTH)], 0, 0, 0, 0, 0
    NEXT_PART
.type:
    mov     r12d, [MY(TYPE)]
    COM     rbx, GetTypeDefProps, r12, rbp, PART, [MY(LENGTH)], 0, 0
    NEXT_PART
    lea     rax, [MY(NAME) + 2 * 3 * PART]
    cmp     rbp, rax
    jae     .named                      ; no room for another
    COM     rbx, GetNestedClassProps, r12, [MY(TYPE)]
    test    eax, eax
    jns     .type                       ; it is inside another type
.named:
    COM     rbx, Release
    jmp     .copy
.nameless:
    mov     dword [rbp], "?"
    add     rbp, 4
.copy:
    mov     word [rbp], 0
    lea     rsi, [MY(NAME)]
    lea     rcx, [rbp + 2]
    sub     rcx, rsi
    mov     rbx, [file]
    mov     rax, rcx
    lock xadd [rbx + flame_file.names], rax
    lea     rdx, [rax + rcx]
    mov     ebp, 0
    cmp     rdx, NOTES_AT
    ja      .full
    lea     rdi, [rbx + rax]
    mov     ebp, eax
    rep     movsb
    lea     r10, [rbx + flame_file.ticks1]      ; the time by both clocks, once more: from the two
    call    note_time                           ; readings a reader learns how long a tick is
.full:
    mov     eax, ebp
    add     rsp, FRAME
    RETURN
ENDFUNCTION

; ---- the operating system's part ----

; void* open_file(): the file for the notes, empty and mapped into memory; 0 or below when that fails.
; It also fails while another program writes there. A program that the watched one starts gets the same
; variables, and must not wipe out its parent's notes: it runs unwatched.
%ifdef WINDOWS
extern GetEnvironmentVariableW, CreateFileW, CreateFileMappingW, MapViewOfFile, GetSystemTimePreciseAsFileTime

LOCAL_FUNCTION open_file, 0
    sub     rsp, CALL_FRAME + 8
    CALL_C  GetEnvironmentVariableW, [path_name], [chosen], PATH_ROOM
    lea     r10, [chosen]
    lea     r11, [path]
    dec     eax                         ; its length: 0 when it is not set, more than the room when it is too long
    cmp     eax, PATH_ROOM - 1
    cmovae  r10, r11
    CALL_C  CreateFileW, r10, 0xC0000000, 1, 0, 2, 0, 0     ; to read and write; others may only read
    cmp     rax, -1
    je      .done
    CALL_C  CreateFileMappingW, rax, 0, 4, 0, FILE_SIZE, 0
    CALL_C  MapViewOfFile, rax, 2, 0, 0, 0
.done:
    add     rsp, CALL_FRAME + 8
    RETURN
ENDFUNCTION

; note_time(r10 where): the processor's clock, then the system's in steps of 100 ns.
LOCAL_FUNCTION note_time, 0
    sub     rsp, CALL_FRAME + 8
    mov     [rsp + CALL_FRAME], r10
    lea     rcx, [r10 + 8]
    call    GetSystemTimePreciseAsFileTime
    rdtsc
    mov     r10, [rsp + CALL_FRAME]
    mov     [r10], eax
    mov     [r10 + 4], edx
    add     rsp, CALL_FRAME + 8
    RETURN
ENDFUNCTION

%else
extern getenv, open, flock, ftruncate, mmap, clock_gettime

LOCAL_FUNCTION open_file, 0, rbx
    sub     rsp, CALL_FRAME
    CALL_C  getenv, [path_name]
    lea     r10, [path]
    test    rax, rax
    cmovz   rax, r10
    CALL_C  open, rax, OPEN_FLAGS, 0o644
    movsxd  rbx, eax
    CALL_C  flock, rbx, 6               ; LOCK_EX | LOCK_NB: ours alone until the process ends, or not at all
    test    eax, eax
    js      .taken
    CALL_C  ftruncate, rbx, 0           ; the last run's notes go
    CALL_C  ftruncate, rbx, FILE_SIZE
    CALL_C  mmap, 0, FILE_SIZE, 3, 1, rbx, 0
    add     rsp, CALL_FRAME
    RETURN
.taken:
    xor     eax, eax
    add     rsp, CALL_FRAME
    RETURN
ENDFUNCTION

LOCAL_FUNCTION note_time, 0, rbx
    sub     rsp, CALL_FRAME
    mov     rbx, r10
    CALL_C  clock_gettime, 4, [rsp]     ; CLOCK_MONOTONIC_RAW: the others are slowed down and sped up
    imul    rax, [rsp], 10000000        ; seconds and nanoseconds to steps of 100 ns
    mov     [rbx + 8], rax
    mov     rax, [rsp + 8]
    xor     edx, edx
    mov     ecx, 100
    div     rcx
    add     [rbx + 8], rax
    rdtsc
    mov     [rbx], eax
    mov     [rbx + 4], edx
    add     rsp, CALL_FRAME
    RETURN
ENDFUNCTION
%endif
