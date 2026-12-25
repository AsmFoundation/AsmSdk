; runtime.linux.asm - the part of a cloud function that talks to the cloud, in Linux system calls.
;
; AWS Lambda starts a program and gives it the address of a small web server. The program asks that
; server for the next event, sends its answer back, and asks again. lambda_run is that loop. What to
; answer is up to the function it is given: C#, assembly, or anything that can be called from C.

%define SYS_READ        0
%define SYS_WRITE       1
%define SYS_MADVISE     28
%define SYS_SOCKET      41
%define SYS_CONNECT     42
%define SYS_SETSOCKOPT  54

%assign LARGEST     6 << 20             ; Lambda's own limit for an event and for an answer
%assign HEAD_ROOM   256                 ; for what goes in front of the answer

section .rodata
ask:        db "GET /2018-06-01/runtime/invocation/next HTTP/1.1", 13, 10, "Host: lambda", 13, 10, 13, 10
ask_len     equ $ - ask
post:       db "POST /2018-06-01/runtime/invocation/"
post_len    equ $ - post
answered:   db "/response HTTP/1.1", 13, 10, "Host: lambda", 13, 10, "Content-Length: "
answered_len equ $ - answered
failed:     db "/error HTTP/1.1", 13, 10, "Host: lambda", 13, 10, "Content-Length: "
failed_len  equ $ - failed
blank:      db 13, 10, 13, 10
id_name:    db "lambda-runtime-aws-request-id: ", 0     ; in small letters: names have no case
length_name: db "content-length: ", 0
chunked_name: db "transfer-encoding: chunked", 0
align 4
one:        dd 1

section .bss                            ; costs no memory until something is written to it
alignb 16
address:    resb 16
inbox:      resb LARGEST + (1 << 20)    ; what the server said: its headers, then the event
inbox_end:
            resb HEAD_ROOM
reply:      resb LARGEST
everything  equ $ - address

section .text

; PREPEND [place], length: puts these bytes in front of rdi, which moves down with them.
%macro PREPEND 2
    lea     rsi, %1
    mov     ecx, %2
    sub     rdi, rcx
    push    rdi
    rep     movsb
    pop     rdi
%endmacro

; Runs until the connection ends, then returns -1. `api` is that server's address, "127.0.0.1:9001".
; `answer` gets the event and room for its reply, and returns the reply's size, or minus the size of an
; error in Lambda's JSON format.
PROTO int32_t lambda_run(const char* api, int32_t (*answer)(const uint8_t* event, int32_t size, uint8_t* reply, int32_t room))
HIDDEN_FUNCTION lambda_run, 2, rbx, rbp, r12, r13, r14, r15
    sub     rsp, 8
    mov     r13, ARG2

    ; The address's text into the 16 bytes that connect() wants.
    mov     rsi, ARG1
    lea     rdi, [address]
    mov     word [rdi], 2               ; AF_INET
    xor     edx, edx                    ; which of the five numbers
.number:
    xor     eax, eax
.digit:
    movzx   ecx, byte [rsi]
    inc     rsi
    sub     ecx, "0"
    cmp     ecx, 9
    ja      .number_done
    imul    eax, eax, 10
    add     eax, ecx
    jmp     .digit
.number_done:
    cmp     edx, 4
    je      .port
    mov     [rdi + 4 + rdx], al
    inc     edx
    jmp     .number
.port:
    xchg    al, ah
    mov     [rdi + 2], ax

    ; madvise(from, length, MADV_NOHUGEPAGE): 13 MB of room, of which an event uses a few KB. Linux would
    ; hand it out in pages of 2 MB, and clearing one of those takes longer than everything else here.
    lea     rdi, [address]
    and     rdi, -4096
    mov     esi, everything
    mov     edx, 15
    mov     eax, SYS_MADVISE
    syscall
    mov     edi, 2                      ; socket(AF_INET, SOCK_STREAM, 0)
    mov     esi, 1
    xor     edx, edx
    mov     eax, SYS_SOCKET
    syscall
    mov     r12d, eax
    mov     edi, r12d
    lea     rsi, [address]
    mov     edx, 16
    mov     eax, SYS_CONNECT
    syscall
    test    eax, eax
    js      .gone
    mov     edi, r12d                   ; setsockopt(IPPROTO_TCP, TCP_NODELAY, 1): send at once
    mov     esi, 6
    mov     edx, 1
    lea     r10, [one]
    mov     r8d, 4
    mov     eax, SYS_SETSOCKOPT
    syscall

.next_event:
    lea     rsi, [ask]
    mov     edx, ask_len
    call    send
    js      .gone
    call    receive                     ; r14: the event, r15: its length, rbx: its id
    js      .gone
    mov     rdi, r14
    mov     esi, r15d
    lea     rdx, [reply]
    mov     ecx, LARGEST
    call    r13                         ; the function itself

    ; The request around the reply is written from its end to its beginning, so that it ends where the
    ; reply begins and one system call sends both.
    lea     rdi, [reply]
    lea     r9, [answered]
    mov     r10d, answered_len
    test    eax, eax
    jns     .good
    neg     eax
    lea     r9, [failed]
    mov     r10d, failed_len
.good:
    mov     ebp, eax
    PREPEND [blank], 4
    mov     ecx, 10
.decimal:                               ; the length, last digit first
    xor     edx, edx
    div     ecx
    add     edx, "0"
    dec     rdi
    mov     [rdi], dl
    test    eax, eax
    jnz     .decimal
    PREPEND [r9], r10d
    PREPEND [rbx], 36                   ; an id is a UUID
    PREPEND [post], post_len
    mov     rsi, rdi
    lea     rdx, [reply]
    sub     rdx, rdi
    add     rdx, rbp
    call    send
    js      .gone
    call    receive                     ; "202 Accepted"
    jns     .next_event
.gone:
    mov     eax, -1
    add     rsp, 8
    RETURN
ENDFUNCTION

; send(rsi, rdx): all of it, however little the socket takes at a time. Sign flag: the connection is gone.
send:
    mov     edi, r12d
    mov     eax, SYS_WRITE
    syscall
    cmp     rax, -4                     ; a signal came first: once more
    je      send
    test    rax, rax
    js      .done
    add     rsi, rax
    sub     rdx, rax
    jnz     send
.done:
    ret

; want(rdx): reads until everything before rdx has arrived. r8 is the end of what has.
want:
    cmp     r8, rdx
    jae     .have
    push    rdx
    mov     edi, r12d
    mov     rsi, r8
    lea     rdx, [inbox_end]
    sub     rdx, r8
    mov     eax, SYS_READ
    syscall
    pop     rdx
    cmp     rax, -4
    je      want
    add     r8, rax
    dec     rax                         ; 0 is the end, below it an error
    jns     want
    ret
.have:
    xor     eax, eax
    ret

; receive: one HTTP message. r14 its body, r15 the body's length, rbx the event's id. Sign flag: gone.
receive:
    lea     r8, [inbox]
    mov     r9, r8                      ; r9: the start of the line
    xor     r15d, r15d
    xor     ebp, ebp                    ; 1 when the body comes in chunks
.line:
    mov     r14, r9
.byte:
    lea     rdx, [r14 + 1]
    call    want
    js      .gone
    inc     r14
    cmp     byte [r14 - 1], 10
    jne     .byte
    cmp     byte [r9], 13               ; an empty line: the body starts at r14
    je      .body
    lea     rsi, [length_name]
    call    header
    je      .length
    lea     rsi, [id_name]
    call    header
    cmove   rbx, rdx
    lea     rsi, [chunked_name]
    call    header
    jne     .next_line
    inc     ebp
.next_line:
    mov     r9, r14
    jmp     .line
.length:
    movzx   eax, byte [rdx]
    inc     rdx
    sub     eax, "0"
    js      .next_line                  ; the carriage return after the last digit
    imul    r15d, r15d, 10
    add     r15d, eax
    jmp     .length
.body:
    test    ebp, ebp
    jnz     .chunks
    lea     rdx, [r14 + r15]
    call    want
.gone:
    ret

    ; Chunks: "186ab", a line end, that many bytes, a line end, and so on until a chunk of 0. The
    ; pieces move down over the lines between them.
.chunks:
    mov     r9, r14
.chunk:
    xor     r10d, r10d
.hex:
    lea     rdx, [r9 + 1]
    call    want
    js      .gone
    movzx   eax, byte [r9]
    inc     r9
    sub     eax, "0"
    js      .hex_end
    cmp     eax, 9
    jbe     .hex_digit
    and     eax, 15                     ; "a" is 97, 49 above "0", and so on
    add     eax, 9
.hex_digit:
    shl     r10d, 4
    add     r10d, eax
    jmp     .hex
.hex_end:
    lea     rdx, [r9 + r10 + 3]         ; the line feed, the chunk, its own line end
    call    want
    js      .gone
    lea     rsi, [r9 + 1]
    lea     rdi, [r14 + r15]
    mov     ecx, r10d
    add     r15, rcx
    rep     movsb
    lea     r9, [rsi + 2]
    test    r10d, r10d
    jnz     .chunk
    ret

; header(rsi): equal when the line at r9 starts with this name; rdx is then its value.
header:
    mov     rdx, r9
.next:
    lodsb
    test    al, al
    jz      .done
    mov     ah, [rdx]
    or      ah, 0x20
    inc     rdx
    cmp     al, ah
    je      .next
.done:
    ret
