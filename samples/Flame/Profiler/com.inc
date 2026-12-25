; com.inc - calls to C functions and to COM objects, written once for Windows, Linux and macOS.
%ifndef COM_INC
%define COM_INC

; Room for the arguments that do not fit in registers. A multiple of 16: `sub rsp, CALL_FRAME` after
; an odd number of pushes leaves the stack aligned, as every call needs.
%define CALL_FRAME  96

%ifdef WINDOWS
  %define IN_REGISTERS  4
  %define ON_STACK      32              ; above the space Windows wants under every call
  %define THIS_THREAD   gs:0x48         ; the thread's number, a multiple of 4
  %define THREAD_SHIFT  2
  %define CALLED_METHOD rcx             ; where on_call finds its argument
  %define TEXT(t)       __?utf16?__(t), 0   ; Windows' functions take UTF-16
%else
  %define IN_REGISTERS  6
  %define ON_STACK      0
  %define TEXT(t)       t
  %define CALLED_METHOD r14             ; the argument registers still belong to the method called
  %define THREAD_SHIFT  12              ; the address of the thread's own block serves as its number
  %ifdef MACOS
    %define THIS_THREAD gs:0
    %define OPEN_FLAGS  0x1000202       ; O_RDWR | O_CREAT | O_CLOEXEC
  %else
    %define THIS_THREAD fs:0
    %define OPEN_FLAGS  0x80042
  %endif
%endif

; ARGUMENT n, value: puts argument n of a call where this system expects it.
; A register or a number as it is, [place] for the address of a place.
%macro ARGUMENT 2
    %if %1 <= IN_REGISTERS
        %define %%where ARG%1
    %else
        %define %%where rax
    %endif
    %ifid %2
        mov     %%where, %2
    %elifnum %2
        mov     %%where, %2
    %else
        lea     %%where, %2
    %endif
    %if %1 > IN_REGISTERS
        mov     [rsp + ON_STACK + 8 * (%1 - IN_REGISTERS - 1)], rax
    %endif
%endmacro

; COM object, method, argument...: calls a method of a COM object by its place in the interface.
%macro COM 2-*
    %define %%object %1
    %assign %%method %2
    %assign %%n 2
    %rotate 2
    %rep %0 - 2
        ARGUMENT %%n, %1
        %assign %%n %%n + 1
        %rotate 1
    %endrep
    mov     ARG1, %%object
    mov     rax, [ARG1]
    call    [rax + 8 * %%method]
%endmacro

; CALL_C function, argument...
%macro CALL_C 1-*
    %define %%function %1
    %assign %%n 1
    %rotate 1
    %rep %0 - 1
        ARGUMENT %%n, %1
        %assign %%n %%n + 1
        %rotate 1
    %endrep
    call    %%function PLT
%endmacro
%endif
