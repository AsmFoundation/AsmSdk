; =============================================================================
; rain.asm - digital rain, and a hundred and sixty small programs that know nothing of each other.
;
;     rain            until Ctrl+C
;     rain 300        what the 300th tick looks like, once: the same picture on every machine
;
; Each drop is written the way one thinks of it: pick a column, fall, wait, start again. SLEEP, from
; the package Samples.Fibers, makes that possible: it waits in the middle of the loop, and even
; inside a call, while the others go on.
; =============================================================================
%include "fibers.inc"

extern exit
%ifdef WINDOWS
extern _write, Sleep, GetStdHandle, GetConsoleMode, SetConsoleMode
%define WRITE _write
%else
extern write, usleep
%define WRITE write
%endif

%define WIDTH       120                     ; characters a line
%define HEIGHT      34
%define DROPS       160
%define BRIGHTEST   9

section .rodata
glyphs:     db "8D0437C331C04885F67E0F4C63B8909090CC0F05EBFE488D3D"     ; machine code, a digit a time
glyph_count equ $ - glyphs
; The terminal's 256-color palette, from a letter that has faded to one just written.
shades:     db 235, 22, 23, 29, 35, 41, 48, 84, 157, 231
home:       db 27, "[H"                     ; the cursor to the first line; clearing would flicker
home_len    equ $ - home
plain:      db 27, "[0m"                    ; after each frame, so Ctrl+C leaves the terminal as it was
plain_len   equ $ - plain

section .bss
alignb 16
letters:    resb WIDTH * HEIGHT             ; what stands in each place, row by row
light:      resb WIDTH * HEIGHT             ; and how bright it is, 0 to BRIGHTEST
seed:       resd 1
ticks_left: resd 1                          ; until the one picture is drawn; 0: draw every tick
console:    resd 1
screen:     resb 65536                      ; a frame as text: 21 KB on an ordinary one

section .text

; -----------------------------------------------------------------------------
; drop: one raindrop's whole life. Nothing here knows that 159 others are running.
; -----------------------------------------------------------------------------
drop:
    mov     ecx, 60                         ; not all at once
    call    pause
.fall:
    mov     ecx, WIDTH
    call    random
    mov     r12d, eax                       ; its column
    mov     ecx, 3
    call    random
    lea     r14d, [rax + 1]                 ; its pace: ticks a row
    xor     r13d, r13d                      ; its row
.row:
    call    write_letter
    SLEEP   r14d
    inc     r13d
    cmp     r13d, HEIGHT
    jb      .row
    mov     ecx, 40
    call    pause
    jmp     .fall

; pause(ecx most): sleeps for 1 to that many ticks, inside a call: the return address waits too.
pause:
    call    random
    inc     eax
    SLEEP   eax
    ret

; write_letter: a random letter at the drop's place, as bright as they get.
write_letter:
    mov     ecx, glyph_count
    call    random
    lea     rdx, [glyphs]
    mov     al, [rdx + rax]
    imul    ecx, r13d, WIDTH
    add     ecx, r12d
    lea     rdx, [letters]
    mov     [rdx + rcx], al
    lea     rdx, [light]
    mov     byte [rdx + rcx], BRIGHTEST
    ret

; fade: a fiber too. Every other tick, everything gets a little darker.
fade:
    lea     rcx, [light]
    mov     edx, WIDTH * HEIGHT
.place:
    mov     al, [rcx]
    sub     al, 1
    adc     al, 0                           ; 0 stays 0
    mov     [rcx], al
    inc     rcx
    dec     edx
    jnz     .place
    SLEEP   2
    jmp     fade

; random(ecx n) -> eax 0 to n - 1. xorshift32: the same numbers everywhere. Changes rdx besides.
random:
    mov     eax, [seed]
    mov     edx, eax
    shl     edx, 13
    xor     eax, edx
    mov     edx, eax
    shr     edx, 17
    xor     eax, edx
    mov     edx, eax
    shl     edx, 5
    xor     eax, edx
    mov     [seed], eax
    xor     edx, edx
    div     ecx
    mov     eax, edx
    ret

; -----------------------------------------------------------------------------
; int main(int argc, char **argv)
; -----------------------------------------------------------------------------
FUNCTION main, 2, rbx, rsi, rdi
    sub     rsp, 48                         ; three pushes on Windows, one elsewhere: 16-aligned
    mov     dword [seed], 0x2545f491        ; both ways. Any number but 0
    cmp     ARG1d, 2
    jl      .no_number
    mov     rcx, [ARG2 + 8]                 ; argv[1], in decimal; it ends at the first other letter
    xor     eax, eax
.digit:
    movzx   edx, byte [rcx]
    sub     edx, '0'
    cmp     edx, 9
    ja      .number
    lea     eax, [rax + rax * 4]
    lea     eax, [rdx + rax * 2]
    inc     rcx
    jmp     .digit
.number:
    mov     [ticks_left], eax
.no_number:
%ifdef WINDOWS
    ; An older console prints escape sequences as text unless asked to obey them. A pipe has no
    ; mode, so this fails there, and nothing needs to be done.
    mov     ecx, -11                        ; STD_OUTPUT_HANDLE
    call    GetStdHandle
    mov     rbx, rax
    mov     rcx, rax
    lea     rdx, [console]
    call    GetConsoleMode
    test    eax, eax
    jz      .console_ready
    mov     rcx, rbx
    mov     edx, [console]
    or      edx, 4                          ; ENABLE_VIRTUAL_TERMINAL_PROCESSING
    call    SetConsoleMode
.console_ready:
%endif
    mov     ebx, DROPS
.spawn:
    SPAWN   drop, 0
    dec     ebx
    jnz     .spawn
    SPAWN   fade, 0
    lea     ARG1, [after_tick]
    call    fibers_run                      ; the drops fall for ever; after_tick ends the program
    xor     eax, eax
    add     rsp, 48
    RETURN
ENDFUNCTION

; -----------------------------------------------------------------------------
; after_tick: what fibers_run calls between two ticks, on the program's own stack.
; -----------------------------------------------------------------------------
LOCAL_FUNCTION after_tick, 0
    sub     rsp, SHADOW_SPACE + 8
    cmp     dword [ticks_left], 0
    je      .film
    dec     dword [ticks_left]
    jnz     .done
    call    draw
    xor     ARG1d, ARG1d
    call    exit PLT
.film:
    call    draw
%ifdef WINDOWS
    mov     ecx, 16                         ; milliseconds: about sixty frames a second at most
    call    Sleep
%else
    mov     edi, 16000
    call    usleep PLT
%endif
.done:
    add     rsp, SHADOW_SPACE + 8
    RETURN
ENDFUNCTION

; draw: the letters and their light as text, in one write.
LOCAL_FUNCTION draw, 0, rbx, rsi, rdi, r12, r13, r14
    sub     rsp, SHADOW_SPACE + 8
    lea     rdi, [screen]
    lea     rsi, [home]
    mov     ecx, home_len
    rep     movsb
    xor     r12d, r12d                      ; the place
    mov     r14d, -1                        ; the shade the terminal has now
    mov     r13d, HEIGHT
.line:
    mov     ebx, WIDTH
.place:
    lea     rcx, [light]
    movzx   eax, byte [rcx + r12]
    cmp     eax, r14d
    je      .colored
    mov     r14d, eax
    mov     dword [rdi], 27 | ('[' << 8) | ('3' << 16) | ('8' << 24)        ; ESC [38;5;nnnm
    mov     dword [rdi + 4], ';' | ('5' << 8) | (';' << 16)
    add     rdi, 7
    lea     rcx, [shades]
    movzx   eax, byte [rcx + rax]
    mov     ecx, 100
    xor     edx, edx
    div     ecx
    add     al, '0'
    stosb
    mov     eax, edx
    mov     ecx, 10
    xor     edx, edx
    div     ecx
    add     al, '0'
    stosb
    lea     eax, [rdx + '0']
    stosb
    mov     al, 'm'
    stosb
.colored:
    mov     al, ' '
    test    r14d, r14d
    jz      .letter                         ; faded away
    lea     rcx, [letters]
    mov     al, [rcx + r12]
.letter:
    stosb
    inc     r12d
    dec     ebx
    jnz     .place
    mov     al, 10
    stosb
    dec     r13d
    jnz     .line
    lea     rsi, [plain]
    mov     ecx, plain_len
    rep     movsb

    lea     rsi, [screen]                   ; write may take a part: go on from there
    mov     rbx, rdi
    sub     rbx, rsi
    mov     r12, rsi
.write:
    mov     ARG3, rbx
    mov     ARG2, r12
    mov     ARG1d, 1
    call    WRITE PLT
    movsxd  rax, eax
    test    rax, rax
    jle     .written                        ; the terminal is gone; the next Ctrl+C ends this too
    add     r12, rax
    sub     rbx, rax
    jnz     .write
.written:
    add     rsp, SHADOW_SPACE + 8
    RETURN
ENDFUNCTION
