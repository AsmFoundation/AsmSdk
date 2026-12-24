; =============================================================================
; server.linux.asm - a website in one program: the pages are inside it, ready to send.
;
;     postcard [port]          serves on that port of every address, 8080 when none is given
;
; pack.cs compressed every file of www/ and put its HTTP answer in front of it while the project was
; built (site.inc). Serving a page is therefore one read and one write, no file is opened at run
; time, and the container around the program needs nothing else in it.
;
; One thread serves everybody: epoll says which connection has something to read or room to write.
; There is no C library; every system call is made here.
;
; What it answers: GET and HEAD, HTTP/1.1 and 1.0, with connections kept open, several requests in
; one packet, and requests that arrive in pieces. What it leaves to a proxy in front of it, which a
; public site wants anyway: TLS, HTTP/2, and time limits for visitors who connect and say nothing.
; =============================================================================
%include "site.inc"                     ; routes, route_count, ROUTE_size, NOT_FOUND, NOT_ALLOWED

; System calls, by number (x86-64). A call takes rdi, rsi, rdx, r10, r8, r9, returns rax (a negative
; error number when it fails) and changes rcx and r11 besides.
%define SYS_READ            0
%define SYS_WRITE           1
%define SYS_CLOSE           3
%define SYS_RT_SIGPROCMASK  14
%define SYS_NANOSLEEP       35
%define SYS_SOCKET          41
%define SYS_BIND            49
%define SYS_LISTEN          50
%define SYS_SETSOCKOPT      54
%define SYS_EXIT_GROUP      231
%define SYS_EPOLL_WAIT      232
%define SYS_EPOLL_CTL       233
%define SYS_ACCEPT4         288
%define SYS_SIGNALFD4       289
%define SYS_EPOLL_CREATE1   291

%define EAGAIN              11
%define EPOLLIN             1
%define EPOLLOUT            4
%define EPOLL_CTL_ADD       1
%define EPOLL_CTL_MOD       3
%define SOCK_NONBLOCK       0o4000

%define CONNECTIONS         1024        ; a connection is known by its descriptor, below this
%define REQUEST_MAX         4096        ; the longest request, headers included

; Registers with one meaning everywhere below. System calls keep all of them.
%define CONNECTION          r15d        ; the connection an event is about
%define LISTENER            r12d
%define EPOLL               r13d
%define SIGNALS             ebp

section .rodata
align 8
; Sets of signals, a bit each, the first signal in bit 0. The program ends on SIGINT and SIGTERM.
; Writing to a visitor who has just left raises SIGPIPE, which would end it too: blocked, and the
; write's own error says enough.
stop_signals: dq (1 << (2 - 1)) | (1 << (15 - 1))
our_signals:  dq (1 << (2 - 1)) | (1 << (15 - 1)) | (1 << (13 - 1))
ten_ms:       dq 0, 10_000_000          ; struct timespec
one:          dd 1
ready:        db "postcard: listening on "
ready_len     equ $ - ready

section .data
align 8
port_name:  dq port_text                ; what the first line prints: argv[1] when there is one
port_text:  db "8080", 0
align 4
; struct sockaddr_in: IPv4, the port in network order, every address.
address:    dw 2
port:       db 8080 >> 8, 8080 & 255
            dd 0, 0, 0

section .bss
alignb 64
events:     resb 12 * 64                ; struct epoll_event, packed on x86-64: flags, then data
event:      resb 12
alignb 8
; One of each per connection. Untouched pages cost no memory, so room for 1,024 is free.
rest_at:    resq CONNECTIONS            ; the part of an answer the socket had no room for
rest:       resd CONNECTIONS            ; its length
kept:       resd CONNECTIONS            ; bytes in `requests` that are not answered yet
last:       resb CONNECTIONS            ; 1: close once everything is sent
alignb 64
requests:   resb REQUEST_MAX * CONNECTIONS + 8  ; names are compared eight bytes at a time: see .header

section .text

; SYSTEM number: the arguments are in place already.
%macro SYSTEM 1
    mov     eax, %1
    syscall
%endmacro

global _start:function
_start:
    mov     rax, [rsp]                  ; argc
    cmp     rax, 2
    jl      .port_ready
    mov     rsi, [rsp + 16]             ; argv[1]
    mov     [port_name], rsi
    call    set_port
.port_ready:

    ; As a container's first process the program would never see SIGTERM: the kernel drops signals
    ; that process 1 does not ask for, and `docker stop` waits ten seconds before it kills. So
    ; they are blocked and arrive as something to read, like a request.
    xor     edi, edi                    ; SIG_BLOCK
    lea     rsi, [our_signals]
    xor     edx, edx
    mov     r10d, 8
    SYSTEM  SYS_RT_SIGPROCMASK
    mov     edi, -1
    lea     rsi, [stop_signals]
    mov     edx, 8
    mov     r10d, SOCK_NONBLOCK
    SYSTEM  SYS_SIGNALFD4
    mov     SIGNALS, eax

    mov     edi, 2                      ; socket(AF_INET, SOCK_STREAM | SOCK_NONBLOCK, 0)
    mov     esi, 1 | SOCK_NONBLOCK
    xor     edx, edx
    SYSTEM  SYS_SOCKET
    test    eax, eax
    js      fail
    mov     LISTENER, eax
    mov     esi, 1                      ; SOL_SOCKET, SO_REUSEADDR: a restart may take the port at once
    mov     edx, 2
    call    set_option
    mov     esi, 6                      ; IPPROTO_TCP, TCP_NODELAY: accepted connections inherit it
    mov     edx, 1
    call    set_option
    mov     edi, LISTENER
    lea     rsi, [address]
    mov     edx, 16
    SYSTEM  SYS_BIND
    test    eax, eax
    js      fail
    mov     edi, LISTENER
    mov     esi, 512                    ; how many visitors may wait to be accepted
    SYSTEM  SYS_LISTEN
    xor     edi, edi
    SYSTEM  SYS_EPOLL_CREATE1
    mov     EPOLL, eax
    mov     esi, LISTENER
    mov     edx, EPOLLIN
    mov     r8d, EPOLL_CTL_ADD
    call    watch
    mov     esi, SIGNALS
    mov     edx, EPOLLIN
    mov     r8d, EPOLL_CTL_ADD
    call    watch

    mov     edi, 1                      ; "postcard: listening on 8080", so a log or a test can wait
    lea     rsi, [ready]
    mov     edx, ready_len
    SYSTEM  SYS_WRITE
    mov     rsi, [port_name]
    mov     rdi, rsi
    call    length
    mov     byte [rsi + rdx], 10        ; the port's end becomes the line's
    inc     edx
    mov     edi, 1
    SYSTEM  SYS_WRITE

; ---- the loop: wait for something to happen, and deal with each thing that did ----
wait_for_work:
    mov     edi, EPOLL
    lea     rsi, [events]
    mov     edx, 64
    mov     r10d, -1
    SYSTEM  SYS_EPOLL_WAIT
    test    eax, eax
    js      wait_for_work               ; interrupted, by a debugger for example
    mov     r14d, eax
    lea     rbx, [events]
.event:
    mov     CONNECTION, [rbx + 4]
    cmp     CONNECTION, LISTENER
    je      .visitor
    cmp     CONNECTION, SIGNALS
    je      .stop
    test    dword [rbx], EPOLLOUT
    jz      .readable
    call    send_rest
    jmp     .next
.readable:
    call    receive
    jmp     .next

.visitor:
    mov     edi, LISTENER
    xor     esi, esi
    xor     edx, edx
    mov     r10d, SOCK_NONBLOCK
    SYSTEM  SYS_ACCEPT4
    cmp     eax, -EAGAIN
    je      .next                       ; gone again before we came
    test    eax, eax
    js      .full
    mov     CONNECTION, eax
    cmp     eax, CONNECTIONS
    jae     .turn_away
    lea     rcx, [kept]                 ; an earlier connection may have had this descriptor
    mov     dword [rcx + rax * 4], 0
    lea     rcx, [last]
    mov     byte [rcx + rax], 0
    mov     esi, eax
    mov     edx, EPOLLIN
    mov     r8d, EPOLL_CTL_ADD
    call    watch
    jmp     .next
.turn_away:
    mov     edi, CONNECTION
    SYSTEM  SYS_CLOSE
    jmp     .next
.full:                                  ; no descriptor is free: the visitor stays in the queue, and
    lea     rdi, [ten_ms]               ; asking again at once would keep a core busy for nothing
    xor     esi, esi
    SYSTEM  SYS_NANOSLEEP
.next:
    add     rbx, 12
    dec     r14d
    jnz     .event
    jmp     wait_for_work

.stop:
    xor     edi, edi
    SYSTEM  SYS_EXIT_GROUP

fail:                                   ; the port is taken, or not ours to take
    mov     edi, 1
    SYSTEM  SYS_EXIT_GROUP

; -----------------------------------------------------------------------------
; receive: CONNECTION has something to read. Everything it completes is answered.
; The functions below keep rbx, rbp and r12 to r15, and may change every other register.
; -----------------------------------------------------------------------------
receive:
    call    buffer                      ; r8 its buffer, ecx the bytes in it
    lea     rsi, [r8 + rcx]
    mov     edx, REQUEST_MAX
    sub     edx, ecx
    jz      hang_up                     ; the buffer is full and holds no whole request: too long
    mov     edi, CONNECTION
    SYSTEM  SYS_READ
    cmp     eax, -EAGAIN
    je      .nothing
    test    eax, eax
    jle     hang_up                     ; 0: the visitor left; negative: the connection broke
    lea     rdx, [kept]
    mov     ecx, CONNECTION
    add     [rdx + rcx * 4], eax
    jmp     answer
.nothing:
    ret

; answer: every whole request in the buffer, in the order they came.
answer:
    call    buffer
    mov     rsi, r8
    call    read_request                ; eax the first request's length
    test    eax, eax
    jz      .wait                       ; its end has not arrived yet
    push    rax
    call    find                        ; rsi its answer, edx the bytes to send
    pop     rax

    push    rsi                         ; the bytes after it move to the front
    push    rdx
    call    buffer
    sub     ecx, eax
    mov     rdi, r8
    lea     rsi, [r8 + rax]
    lea     rdx, [kept]
    mov     eax, CONNECTION
    mov     [rdx + rax * 4], ecx
    rep     movsb
    pop     rdx
    pop     rsi

    mov     edi, CONNECTION
    SYSTEM  SYS_WRITE
    cmp     eax, -EAGAIN
    jne     .written
    xor     eax, eax                    ; no room at all: the same as a part
.written:
    test    eax, eax
    js      hang_up
    cmp     eax, edx
    jb      .part
    mov     ecx, CONNECTION
    lea     rdx, [last]
    cmp     byte [rdx + rcx], 0
    jne     hang_up                     ; it asked for the end after this one
    jmp     answer
.part:                                  ; a slow reader: keep the rest, and wait for room instead
    mov     ecx, CONNECTION
    add     rsi, rax
    sub     edx, eax
    lea     r8, [rest_at]
    mov     [r8 + rcx * 8], rsi
    lea     r8, [rest]
    mov     [r8 + rcx * 4], edx
    mov     esi, CONNECTION
    mov     edx, EPOLLOUT
    mov     r8d, EPOLL_CTL_MOD
    jmp     watch
.wait:
    ret

; send_rest: CONNECTION has room again for the answer it could not take whole.
send_rest:
    mov     ecx, CONNECTION
    lea     r8, [rest_at]
    lea     r9, [rest]
    mov     rsi, [r8 + rcx * 8]
    mov     edx, [r9 + rcx * 4]
    mov     edi, ecx
    SYSTEM  SYS_WRITE
    cmp     eax, -EAGAIN
    je      .later
    test    eax, eax
    jle     hang_up
    mov     ecx, CONNECTION             ; the system call changed rcx
    add     [r8 + rcx * 8], rax
    sub     [r9 + rcx * 4], eax
    jnz     .later
    lea     rdx, [last]
    cmp     byte [rdx + rcx], 0
    jne     hang_up
    mov     esi, ecx                    ; all sent: read again, and answer what waited meanwhile
    mov     edx, EPOLLIN
    mov     r8d, EPOLL_CTL_MOD
    call    watch
    jmp     answer
.later:
    ret

; hang_up: closing a descriptor also takes it out of the epoll set.
hang_up:
    mov     edi, CONNECTION
    SYSTEM  SYS_CLOSE
    ret

; buffer -> r8 CONNECTION's buffer, ecx the bytes kept in it. Changes nothing else.
buffer:
    mov     ecx, CONNECTION
    mov     r8d, ecx
    imul    r8, r8, REQUEST_MAX
    lea     r9, [requests]
    add     r8, r9
    lea     r9, [kept]
    mov     ecx, [r9 + rcx * 4]
    ret

; -----------------------------------------------------------------------------
; read_request(rsi buffer, ecx bytes in it) -> eax the length of the request at its start, up to and
; with the empty line, or 0 when that has not arrived. Sets last[CONNECTION] when the connection
; must end after it: the visitor asks for that, speaks HTTP/1.0, or announces a body. A GET with a body is legal and
; useless; reading on would take the body for the next request.
; -----------------------------------------------------------------------------
read_request:
    lea     r8, [rsi + rcx]             ; the end of what arrived
    mov     rdi, rsi
    mov     r10, 0x2020202020202020     ; turns capital letters into small ones
.line:
    mov     r9, rdi                     ; this line's start
    mov     rcx, r8
    sub     rcx, rdi
    jz      .incomplete
    mov     al, 10
    repne   scasb                       ; rdi: after the line feed
    jne     .incomplete
    mov     rax, rdi
    sub     rax, r9
    cmp     eax, 2
    jbe     .end                        ; the empty line
    cmp     r9, rsi
    jne     .header
    cmp     dword [rdi - 5], '1.0' | (13 << 24)         ; the first line ends in the version
    je      .last
    jmp     .line
.header:
    mov     rax, [r9]                   ; the name's first eight bytes; the buffers are one array with
    or      rax, r10                    ; room behind it, so reading past a short line is no fault
    mov     rdx, 'content-'             ; Content-Length, Content-Type
    cmp     rax, rdx
    je      .last
    mov     rdx, 'transfer'             ; Transfer-Encoding
    cmp     rax, rdx
    je      .last
    mov     rdx, 'connecti'             ; Connection: close
    cmp     rax, rdx
    jne     .line
    mov     eax, [r9 + 12]
    or      eax, r10d
    cmp     eax, 'clos'
    jne     .line
.last:
    lea     rdx, [last]
    mov     eax, CONNECTION
    mov     byte [rdx + rax], 1
    jmp     .line
.end:
    mov     rax, rdi
    sub     rax, rsi
    ret
.incomplete:
    xor     eax, eax
    ret

; -----------------------------------------------------------------------------
; find(rsi request) -> rsi its answer, edx the bytes of it to send: all, or the head for HEAD.
; -----------------------------------------------------------------------------
find:
    lea     r8, [routes]                ; everything in the table is relative to it
    xor     r10d, r10d                  ; 1: only the head
    lea     r11, [rsi + 4]
    cmp     dword [rsi], 'GET '
    je      .known
    inc     r10d
    inc     r11                         ; the path starts one byte later
    cmp     dword [rsi], 'HEAD'
    jne     .refuse
    cmp     byte [rsi + 4], ' '
    jne     .refuse
.known:
    lea     r9, [r8 + ROUTES]
    mov     eax, route_count
.route:
    mov     ecx, [r9 + ROUTE.path_length]
    mov     edi, [r9 + ROUTE.path]
    add     rdi, r8
    mov     rsi, r11
    repe    cmpsb
    jne     .other
    cmp     byte [rsi], ' '             ; the whole path, not only its beginning
    je      .found
    cmp     byte [rsi], '?'             ; what follows a question mark is not ours to read
    je      .found
.other:
    add     r9, ROUTE_size
    dec     eax
    jnz     .route
    lea     r9, [r8 + NOT_FOUND]
.found:
    mov     esi, [r9 + ROUTE.answer]
    add     rsi, r8
    mov     edx, [r9 + ROUTE.answer_length]
    test    r10d, r10d
    cmovnz  edx, [r9 + ROUTE.head_length]
    ret
.refuse:                                ; POST and the rest: 405, and no more on this connection,
    lea     rdx, [last]                 ; because a body may follow
    mov     eax, CONNECTION
    mov     byte [rdx + rax], 1
    lea     r9, [r8 + NOT_ALLOWED]
    xor     r10d, r10d
    jmp     .found

; ---- small helpers ----

; watch(esi descriptor, edx events, r8d ADD or MOD): its events come back with its number.
watch:
    lea     r10, [event]
    mov     [r10], edx
    mov     [r10 + 4], esi
    mov     edx, esi
    mov     esi, r8d
    mov     edi, EPOLL
    SYSTEM  SYS_EPOLL_CTL
    ret

; set_option(esi level, edx option): switches it on for the listening socket.
set_option:
    mov     edi, LISTENER
    lea     r10, [one]
    mov     r8d, 4
    SYSTEM  SYS_SETSOCKOPT
    ret

; length(rdi text) -> edx the bytes before its zero.
length:
    xor     edx, edx
.byte:
    cmp     byte [rdi + rdx], 0
    je      .done
    inc     edx
    jmp     .byte
.done:
    ret

; set_port(rsi decimal text): into the address, in network order. Anything but a number from 1 to
; 65535 ends the program: a server on a port nobody asked for is worse than none.
set_port:
    xor     eax, eax
.digit:
    movzx   ecx, byte [rsi]
    test    ecx, ecx
    jz      .end
    sub     ecx, '0'
    cmp     ecx, 9
    ja      fail
    imul    eax, eax, 10
    add     eax, ecx
    cmp     eax, 65535
    ja      fail
    inc     rsi
    jmp     .digit
.end:
    test    eax, eax
    jz      fail
    xchg    al, ah
    mov     [port], ax
    ret
