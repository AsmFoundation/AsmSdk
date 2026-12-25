; bars.linux.asm - a whole cloud function: a link goes in, a chart comes out.
;
;   https://.../?Tea=12&Coffee=30.5     gives an SVG picture with two bars, for a README or an e-mail
;
; The event is JSON. This function reads one part of it, "rawQueryString": the text after the "?".
extern lambda_run

%define SYS_WRITE       1
%define SYS_EXIT_GROUP  231
%assign MOST            16              ; bars in one chart
%assign ROW             34              ; pixels from one bar to the next
%assign LONGEST         358             ; pixels of the longest bar

STRUCT bar, uint32_t name, uint32_t value, uint32_t value_end, uint32_t thousandths

section .rodata
; TEXT name, "...": some text, and name_len for its length.
%macro TEXT 2+
%1:     db %2
%1_len  equ $ - %1
%endmacro
TEXT variable, "AWS_LAMBDA_RUNTIME_API="
TEXT query,    '"rawQueryString":'
TEXT opening,  `{"statusCode":200,"headers":{"content-type":"image/svg+xml"},"body":"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 720 `
TEXT style,    `' font-family='sans-serif' font-size='15' fill='#5b6668'>`
TEXT name_at,  `<text x='250' text-anchor='end' y='`
TEXT bar_at,   `</text><rect x='262' height='24' rx='3' fill='#`
TEXT mint,     "3eea8c"                 ; the first bar
TEXT teal,     "06706d"                 ; and the others
TEXT and_y,    `' y='`
TEXT width,    `' width='`
TEXT value_at, `'/><text x='`
TEXT end_tag,  `'>`
TEXT row_end,  `</text>`
TEXT closing,  `</svg>"}`
TEXT too_long, `{"errorType":"TooLong","errorMessage":"an event of more than 64 KB"}`
TEXT alone,    "bootstrap: AWS Lambda starts this program, or its emulator does", 10

section .bss
alignb 16
bars:       resb MOST * bar_size

section .text

global _start:function
_start:                                 ; the stack: argc, the arguments, 0, the environment, 0
    mov     rcx, [rsp]
    lea     rbx, [rsp + 8 * rcx + 16]
.variable:
    mov     rsi, [rbx]
    add     rbx, 8
    test    rsi, rsi
    jz      .alone
    lea     rdi, [variable]
    mov     ecx, variable_len
    repe    cmpsb
    jne     .variable
    mov     rdi, rsi                    ; "127.0.0.1:9001"
    lea     rsi, [chart]
    call    lambda_run
    jmp     .exit
.alone:                                 ; somebody typed its name
    mov     edi, 2
    lea     rsi, [alone]
    mov     edx, alone_len
    mov     eax, SYS_WRITE
    syscall
.exit:
    mov     edi, 1
    mov     eax, SYS_EXIT_GROUP
    syscall

; PUT name: copies one of the texts above to rdi, which moves on.
%macro PUT 1
    lea     rsi, [%1]
    mov     ecx, %1_len
    rep     movsb
%endmacro

; int32_t chart(const uint8_t* event, int32_t length, uint8_t* reply, int32_t room): the answer.
LOCAL_FUNCTION chart, 4, rbx, rbp, r12, r13, r14, r15
    push    ARG3                        ; the reply's start
    mov     r12, ARG1                   ; the event; places in it are kept as distances from here
    xor     r13d, r13d                  ; how many bars
    xor     r14d, r14d                  ; the largest value
    cmp     ARG2d, 64 << 10
    ja      .refuse

    ; ---- first the names and the values ----
    lea     r15, [bars]
    mov     rbx, ARG1
    lea     rdx, [ARG1 + ARG2 - query_len]
.find:
    cmp     rbx, rdx
    jae     .draw                       ; no query at all: an empty chart
    mov     rdi, rbx
    inc     rbx
    lea     rsi, [query]
    mov     ecx, query_len
    repe    cmpsb
    jne     .find
    mov     al, '"'                     ; its value starts after the next quote
    mov     ecx, 8
    repne   scasb
    mov     rbx, rdi
.bar:
    cmp     r13d, MOST
    je      .draw
    mov     eax, ebx
    sub     eax, r12d
    mov     [r15 + bar.name], eax
.name:
    call    next
    jz      .draw
    cmp     eax, "&"
    je      .bar                        ; a name without a value: leave it out
    cmp     eax, "="
    jne     .name
    mov     eax, ebx
    sub     eax, r12d
    mov     [r15 + bar.value], eax
    xor     ebp, ebp                    ; the value, in thousandths
    mov     r8d, -1                     ; digits after the point; -1 before it
.digit:
    mov     r9, rbx
    call    next
    cmp     eax, "."
    je      .point
    lea     ecx, [rax - "0"]
    cmp     ecx, 9
    ja      .number
    cmp     r8d, 3
    je      .digit                      ; finer than a thousandth: shown, not counted
    imul    ebp, ebp, 10
    add     ebp, ecx
    test    r8d, r8d
    js      .digit
.point:
    inc     r8d
    jmp     .digit
.number:
    sub     r9d, r12d
    mov     [r15 + bar.value_end], r9d
    mov     ecx, 3                      ; as many zeros as it takes to reach thousandths
    test    r8d, r8d
    js      .scale
    sub     ecx, r8d
    jz      .scaled
.scale:
    imul    ebp, ebp, 10
    dec     ecx
    jnz     .scale
.scaled:
    mov     [r15 + bar.thousandths], ebp
    cmp     r14d, ebp
    cmovb   r14d, ebp
    add     r15, bar_size
    inc     r13d
.rest:                                  ; to the next "&", past whatever was no number
    cmp     eax, "&"
    je      .bar
    test    eax, eax
    jz      .draw
    call    next
    jmp     .rest

    ; ---- then the picture ----
.draw:
    mov     rdi, [rsp]
    PUT     opening
    imul    eax, r13d, ROW
    add     eax, 10
    call    decimal
    PUT     style
    lea     r15, [bars]
    mov     ebp, 9                      ; the top of this bar; its text sits 17 lower
.row:
    dec     r13d
    js      .finish
    PUT     name_at
    lea     eax, [rbp + 17]
    call    decimal
    PUT     end_tag
    mov     ebx, [r15 + bar.name]
    add     rbx, r12
.letter:
    call    next
    cmp     eax, "="
    je      .named
    call    letter
    jmp     .letter
.named:
    PUT     bar_at
    cmp     ebp, 9
    jne     .others
    PUT     mint
    jmp     .colored
.others:
    PUT     teal
.colored:
    PUT     and_y
    mov     eax, ebp
    call    decimal
    PUT     width
    mov     eax, [r15 + bar.thousandths]
    imul    rax, rax, LONGEST
    xor     edx, edx
    test    r14d, r14d
    jz      .nothing                    ; every value is zero
    div     r14
.nothing:
    lea     ebx, [rax + 1]
    mov     eax, ebx
    call    decimal
    PUT     value_at
    lea     eax, [rbx + 270]
    call    decimal
    PUT     and_y
    lea     eax, [rbp + 17]
    call    decimal
    PUT     end_tag
    mov     esi, [r15 + bar.value]
    mov     ecx, [r15 + bar.value_end]
    sub     ecx, esi
    add     rsi, r12
    rep     movsb                       ; the value, as it was written
    PUT     row_end
    add     r15, bar_size
    add     ebp, ROW
    jmp     .row
.finish:
    PUT     closing
    mov     rax, rdi
    pop     rdi
    sub     eax, edi
    RETURN
.refuse:
    mov     rdi, [rsp]
    PUT     too_long
    pop     rdi
    mov     eax, -too_long_len          ; below zero: Lambda gets it as an error
    RETURN
ENDFUNCTION

; next: the query's next character in eax, 256 higher when it was written as %41, so that a coded "&"
; is not mistaken for one that separates. 0 at the end. The text is inside JSON: "&" may be \u0026.
next:
    movzx   eax, byte [rbx]
    inc     rbx
    cmp     al, '"'
    je      .end
    cmp     al, "\"
    jne     .plain
    movzx   eax, byte [rbx]
    inc     rbx
    cmp     al, "u"
    jne     .plain
    add     rbx, 2
    call    hex_pair
.plain:
    cmp     al, "+"
    je      .space
    cmp     al, "%"
    je      .coded
    test    eax, eax
    ret
.space:
    mov     al, " "
    or      eax, 256
    ret
.coded:
    call    hex_pair
    or      eax, 256
    ret
.end:
    dec     rbx
    xor     eax, eax
    ret

; hex_pair: "4a" at rbx becomes 0x4a in eax. A letter's lowest four bits are 9 below its value.
hex_pair:
    movzx   eax, word [rbx]
    add     rbx, 2
    mov     ecx, eax
    shr     ecx, 6
    and     ecx, 0x0101                 ; 1 in each byte that holds a letter
    lea     ecx, [rcx + 8 * rcx]
    and     eax, 0x0f0f
    add     eax, ecx
    shl     al, 4
    or      al, ah
    movzx   eax, al
    ret

; letter(al): one character of a name, made safe for XML that is inside JSON.
letter:
    cmp     al, "<"
    je      .less
    cmp     al, "&"
    je      .and
    cmp     al, '"'
    je      .escape
    cmp     al, "\"
    je      .escape
    cmp     al, " "
    jae     .plain
    mov     al, " "
.plain:
    stosb
    ret
.escape:
    mov     ah, al
    mov     al, "\"
    stosw
    ret
.less:
    mov     eax, "&lt;"
    stosd
    ret
.and:
    mov     eax, "&amp"
    stosd
    mov     al, ";"
    stosb
    ret

; decimal(eax): writes a number. The digits come out last one first, so they wait on the stack, on top
; of a 10, which is no digit.
decimal:
    mov     ecx, 10
    push    rcx
.divide:
    xor     edx, edx
    div     ecx
    push    rdx
    test    eax, eax
    jnz     .divide
.write:
    pop     rax
    cmp     eax, 10
    je      .done
    add     al, "0"
    stosb
    jmp     .write
.done:
    ret
