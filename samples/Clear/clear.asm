; clear.asm - a video effect for the programs that load frei0r plugins: ffmpeg, and MLT, the engine of the
; video editors Kdenlive and Shotcut.
;
; It makes murky video clear, in two steps:
;   1. Color. The water tints everything: half of the frame's average color is taken out.
;   2. Contrast. The haze pushes all brightness together: each of 64 tiles gets the curve that spreads its
;      own pixels out again, and every pixel follows a blend of the four curves around it. (Its name in the
;      books, and in OpenCV, is contrast limited adaptive histogram equalization.)

; What the host asks for before it shows the effect in its menu.
STRUCT plugin_info, const char* name, const char* author, int32_t kind, int32_t pixels, int32_t frei0r, int32_t major, int32_t minor, int32_t sliders, const char* about
STRUCT slider_info, const char* name, int32_t kind, const char* about

; One effect on one video. The columns (16 bytes each) and the brightness plane follow it in memory.
STRUCT effect, double contrast, double color, int32_t width, int32_t height, int32_t tile_width, int32_t tile_height, uint8_t* grey, int32_t counts[256], uint8_t curves[16384], uint8_t blended[9216]

extern malloc, free

section .rodata
align 16
grey_weights:   times 2 dw 3735, 19235, 9798, 0                 ; blue, green and red in brightness, of 32768
grey_shares:    dd 0.113983154296875, 0.587005615234375, 0.2990112304687500, 0.0
rounding:       times 4 dd 1 << 14
not_alpha:      dd -1, -1, -1, 0
to_colors:      times 4 db 0, 0, 0, 0x80                        ; one byte for blue, green and red
nearest:        db 0, 0, 1, 2, 3, 4, 5, 6, 7, 7                 ; between tiles: gap n is after nearest[n]
half:           dd 0.5
one:            dd 1.0
whole:          dd 255.0
ten:            dq 10.0                                         ; a slider at 0.3 is OpenCV's limit 3
each_level:     dq 0.00390625                                   ; 1 / 256
usual_contrast: dq 0.3
usual_color:    dq 0.5

name:           db "Clear", 0
author:         db "AsmSdk examples", 0
about:          db "Clears murky video: water, fog, haze", 0
contrast_name:  db "Contrast", 0
contrast_about: db "How far each part of the picture is spread from dark to bright", 0
color_name:     db "Color", 0
color_about:    db "How much of the average tint is taken out", 0

section .text

; ---- What the host calls once --------------------------------------------------------------------------

; int f0r_init(void) - 1: ready. 0: this CPU is too old, and the host says the effect did not load.
FUNCTION f0r_init, 0, rbx
    mov     eax, 1
    cpuid
    xor     eax, eax
    bt      ecx, 19                         ; SSE4.1
    setc    al
    RETURN
ENDFUNCTION

; void f0r_deinit(void) - the host is done with the file. Nothing is kept outside an effect, so nothing is freed.
FUNCTION f0r_deinit
    RETURN
ENDFUNCTION

; void f0r_get_plugin_info(plugin_info *info) - the effect's name and kind, and how many sliders it has.
FUNCTION f0r_get_plugin_info, 1
    lea     rax, [name]
    mov     [ARG1 + plugin_info.name], rax
    lea     rax, [author]
    mov     [ARG1 + plugin_info.author], rax
    lea     rax, [about]
    mov     [ARG1 + plugin_info.about], rax
    mov     dword [ARG1 + plugin_info.kind], 0          ; a filter: one picture in, one out
    mov     dword [ARG1 + plugin_info.pixels], 0        ; blue, green, red, alpha
    mov     dword [ARG1 + plugin_info.frei0r], 1
    mov     dword [ARG1 + plugin_info.major], 1
    mov     dword [ARG1 + plugin_info.minor], 0
    mov     dword [ARG1 + plugin_info.sliders], 2
    RETURN
ENDFUNCTION

; void f0r_get_param_info(slider_info *info, int slider) - 0: contrast, 1: color. Hosts draw the sliders from this.
FUNCTION f0r_get_param_info, 2
    lea     rax, [contrast_name]
    lea     r10, [contrast_about]
    test    ARG2d, ARG2d
    jz      .store
    lea     rax, [color_name]
    lea     r10, [color_about]
.store:
    mov     [ARG1 + slider_info.name], rax
    mov     [ARG1 + slider_info.about], r10
    mov     dword [ARG1 + slider_info.kind], 1          ; a number from 0 to 1
    RETURN
ENDFUNCTION

; ---- What it calls for each video -----------------------------------------------------------------------

; void *f0r_construct(unsigned width, unsigned height) - one effect, to be freed with f0r_destruct. NULL, and the
; host reports an error, when there is no memory for it or the size is not one it can do: below 8 x 8, above
; 8,421,504 pixels (a little over 4K: a sum of them would not fit in 31 bits), or not a multiple of four pixels.
FUNCTION f0r_construct, 2, rbx, rbp, r12
    sub     rsp, SHADOW_SPACE
    mov     ebx, ARG1d
    mov     ebp, ARG2d
    mov     eax, ebx
    imul    rax, rbp
    cmp     rax, 8421504
    ja      .refuse
    test    al, 3
    jnz     .refuse
    cmp     ebx, 8
    jb      .refuse
    cmp     ebp, 8
    jb      .refuse
    mov     r12d, ebx                       ; the columns
    shl     r12, 4
    lea     ARG1, [r12 + rax + effect_size]
    call    malloc PLT
    test    rax, rax
    jz      .done
    mov     [rax + effect.width], ebx
    mov     [rax + effect.height], ebp
    shr     ebp, 3
    mov     [rax + effect.tile_height], ebp
    mov     edx, ebx
    shr     edx, 3
    mov     [rax + effect.tile_width], edx
    lea     r10, [rax + effect_size]
    add     r12, r10
    mov     [rax + effect.grey], r12
    mov     r11, [usual_contrast]
    mov     [rax + effect.contrast], r11
    mov     r11, [usual_color]
    mov     [rax + effect.color], r11

    ; For each column of pixels: which two tiles it lies between, and how much each of them counts.
    movss   xmm3, [one]
    cvtsi2ss xmm4, edx
    movss   xmm2, xmm3
    divss   xmm2, xmm4
    xor     ecx, ecx
.column:
    mov     edx, ecx
    call    between
    subss   xmm3, xmm0
    movss   [r10], xmm3                     ; the left tile's share, then the right one's
    movss   [r10 + 4], xmm0
    movss   xmm3, [one]
    shl     edx, 10
    mov     [r10 + 8], edx                  ; where this gap's blended curves are
    add     r10, 16
    inc     ecx
    cmp     ecx, ebx
    jb      .column
.done:
    add     rsp, SHADOW_SPACE
    RETURN
.refuse:
    xor     eax, eax
    jmp     .done
ENDFUNCTION

; between: edx = a row or column, xmm2 = 1 / the size of a tile. Out: edx = which of the nine gaps between
; tile centres it lies in (the first and the last are the picture's borders), xmm0 = how far into the gap.
between:
    xorps   xmm0, xmm0                      ; all of it: a leftover in the upper lanes that happens to be a
    cvtsi2ss xmm0, edx                      ; denormal number slows every multiplication there tenfold
    mulss   xmm0, xmm2
    subss   xmm0, [half]
    roundss xmm1, xmm0, 1                   ; down
    subss   xmm0, xmm1
    cvtss2si edx, xmm1
    inc     edx
    cmp     edx, 8                          ; rows left over when the height is no multiple of 8
    jbe     .inside
    mov     edx, 8
.inside:
    ret

; void f0r_destruct(void *effect) - the video is over.
FUNCTION f0r_destruct, 1
    sub     rsp, SHADOW_SPACE + 8
    call    free PLT
    add     rsp, SHADOW_SPACE + 8
    RETURN
ENDFUNCTION

; void f0r_set_param_value(void *effect, void *value, int slider) - a slider was moved: value is a double from 0
; to 1, used from the next frame on. Hosts keep to the two sliders they were told about.
FUNCTION f0r_set_param_value, 3
    mov     rax, [ARG2]
    movsxd  r10, ARG3d
    mov     [ARG1 + 8 * r10], rax
    RETURN
ENDFUNCTION

; void f0r_get_param_value(void *effect, void *value, int slider) - where a slider stands, as a double at value.
FUNCTION f0r_get_param_value, 3
    movsxd  r10, ARG3d
    mov     rax, [ARG1 + 8 * r10]
    mov     [ARG2], rax
    RETURN
ENDFUNCTION

; ---- What it calls for each frame -----------------------------------------------------------------------

; void f0r_update(void *effect, double time, const uint32_t *in, uint32_t *out) - reads one frame and writes
; one, 32 bits a pixel. The time does not matter to this effect. Different videos may run in different threads.
; rbx: the effect. rsi, rdi: the two frames. r12: the brightness plane. r13d: the pixels in a frame.
FUNCTION f0r_update, 4, rbx, rbp, rsi, rdi, r12, r13, r14, r15, xmm6, xmm7
    mov     rbx, ARG1
%ifdef WINDOWS
    mov     rsi, ARG3                       ; Windows counts "time" among the arguments, though it
    mov     rdi, ARG4                       ; travels in a floating-point register
%else
    mov     rdi, ARG3                       ; the others do not: "in" is already in rsi
%endif
    mov     r12, [rbx + effect.grey]
    mov     r13d, [rbx + effect.width]
    imul    r13d, [rbx + effect.height]

    ; 1. Color: the average pixel, how bright it is, and how far each of its colors is from that grey.
    pxor    xmm0, xmm0
    xor     eax, eax
.sum:
    pmovzxbd xmm1, [rsi + 4 * rax]
    paddd   xmm0, xmm1
    inc     eax
    cmp     eax, r13d
    jb      .sum
    cvtdq2ps xmm0, xmm0
    cvtsi2ss xmm1, r13d
    shufps  xmm1, xmm1, 0
    divps   xmm0, xmm1
    movaps  xmm1, xmm0
    dpps    xmm1, [grey_shares], 0x7F
    subps   xmm1, xmm0
    cvtsd2ss xmm2, [rbx + effect.color]
    shufps  xmm2, xmm2, 0
    mulps   xmm1, xmm2
    cvtps2dq xmm1, xmm1
    pand    xmm1, [not_alpha]
    pxor    xmm2, xmm2
    psubd   xmm2, xmm1
    packssdw xmm1, xmm1
    packuswb xmm1, xmm1                     ; what to add to blue, green and red, four pixels at a time
    packssdw xmm2, xmm2
    packuswb xmm2, xmm2                     ; and what to subtract

    pxor    xmm5, xmm5
    mov     ecx, r13d
.shift:
    sub     ecx, 4
    movdqu  xmm0, [rsi + 4 * rcx]
    paddusb xmm0, xmm1
    psubusb xmm0, xmm2
    movdqu  [rdi + 4 * rcx], xmm0
    movdqa  xmm3, xmm0                      ; and the brightness of the result
    punpcklbw xmm0, xmm5
    punpckhbw xmm3, xmm5
    pmaddwd xmm0, [grey_weights]
    pmaddwd xmm3, [grey_weights]
    phaddd  xmm0, xmm3
    paddd   xmm0, [rounding]
    psrld   xmm0, 15
    packssdw xmm0, xmm0
    packuswb xmm0, xmm0
    movd    [r12 + rcx], xmm0
    test    ecx, ecx
    jnz     .shift

    call    make_curves

    ; 2. Contrast: each pixel follows the four curves around it, nearer tiles more.
    movss   xmm2, [one]
    cvtsi2ss xmm0, dword [rbx + effect.tile_height]
    divss   xmm2, xmm0
    movdqa  xmm6, [to_colors]
    lea     r11, [rbx + effect.blended]
    xor     r8d, r8d                        ; the line
    mov     r9d, -1                         ; the gap the blended curves were made for
.line:
    mov     edx, r8d
    call    between
    movss   xmm7, [one]
    subss   xmm7, xmm0
    unpcklps xmm7, xmm0                     ; the upper tiles' share, the lower tiles' share
    cmp     edx, r9d
    je      .same_gap
    mov     r9d, edx
    call    blend
.same_gap:
    lea     r10, [rbx + effect_size]
    mov     ecx, [rbx + effect.width]
.pixel:
    movzx   eax, byte [r12]
    mov     edx, [r10 + 8]
    lea     rdx, [rdx + 4 * rax]
    pmovzxbd xmm0, [r11 + rdx]              ; four curves' answers for this brightness
    cvtdq2ps xmm0, xmm0
    movsd   xmm1, [r10]
    unpcklps xmm1, xmm1                     ; left, left, right, right
    mulps   xmm0, xmm1
    movhlps xmm1, xmm0
    addps   xmm0, xmm1                      ; the upper tiles' answer, the lower tiles' answer
    mulps   xmm0, xmm7
    movshdup xmm1, xmm0
    addss   xmm0, xmm1
    cvtps2dq xmm0, xmm0
    movd    xmm1, eax
    movdqa  xmm3, xmm0
    psubusb xmm3, xmm1                      ; brighter by this much
    psubusb xmm1, xmm0                      ; or darker by this
    pshufb  xmm3, xmm6
    pshufb  xmm1, xmm6
    movd    xmm0, [rdi]
    paddusb xmm0, xmm3
    psubusb xmm0, xmm1
    movd    [rdi], xmm0
    add     rdi, 4
    add     r10, 16
    inc     r12
    dec     ecx
    jnz     .pixel
    inc     r8d
    cmp     r8d, [rbx + effect.height]
    jb      .line
    RETURN
ENDFUNCTION

; make_curves: rbx = the effect, whose brightness plane is filled. Fills its curves: for each of the 8 x 8 tiles,
; 256 bytes, the new brightness of every old one. Leaves rbx, rsi, rdi and r12 alone.
make_curves:
    mov     eax, [rbx + effect.tile_width]
    imul    eax, [rbx + effect.tile_height]
    movss   xmm0, [whole]
    cvtsi2ss xmm1, eax
    divss   xmm0, xmm1                      ; pixels counted -> brightness
    movsd   xmm1, [rbx + effect.contrast]
    mulsd   xmm1, [ten]                     ; first, as 0.3 is no exact number and ten times it is: in another
    cvtsi2sd xmm2, eax                      ; order a limit of 108 becomes 107.99999999999999, and then 107
    mulsd   xmm1, xmm2
    mulsd   xmm1, [each_level]
    cvttsd2si r13d, xmm1                    ; no brightness may count for more pixels than this
    cmp     r13d, 1
    adc     r13d, 0                         ; at least 1
    lea     r14, [rbx + effect.counts]
    lea     r10, [rbx + effect.curves]
    mov     r15, [rbx + effect.grey]        ; the first pixel of a tile
    mov     r8d, 8
.tile_row:
    mov     r11, r15
    mov     r9d, 8
.tile:
    mov     ecx, 256
.clear:
    mov     dword [r14 + 4 * rcx - 4], 0
    dec     ecx
    jnz     .clear
    mov     rdx, r11
    mov     ebp, [rbx + effect.tile_height]
.row:
    mov     ecx, [rbx + effect.tile_width]
.count:
    movzx   eax, byte [rdx + rcx - 1]
    inc     dword [r14 + 4 * rax]
    dec     ecx
    jnz     .count
    mov     ecx, [rbx + effect.width]
    add     rdx, rcx
    dec     ebp
    jnz     .row

    xor     ebp, ebp                        ; the pixels above the limit
    mov     ecx, 256
.limit:
    mov     eax, [r14 + 4 * rcx - 4]
    sub     eax, r13d
    jle     .below
    add     ebp, eax
    mov     [r14 + 4 * rcx - 4], r13d
.below:
    dec     ecx
    jnz     .limit

    movzx   ecx, bpl                        ; are handed out again: a 256th to every brightness, and
    shr     ebp, 8                          ; the few that are left over at even distances
    test    ecx, ecx
    jz      .even
    mov     eax, 256
    xor     edx, edx
    div     ecx
    xor     edx, edx
.left_over:
    inc     dword [r14 + 4 * rdx]
    add     edx, eax
    dec     ecx
    jnz     .left_over
.even:

    xor     eax, eax                        ; the curve: how many pixels are this dark or darker
.curve:
    add     eax, ebp
    add     eax, [r14 + 4 * rcx]
    cvtsi2ss xmm1, eax
    mulss   xmm1, xmm0
    cvtss2si edx, xmm1
    mov     [r10], dl
    inc     r10
    inc     ecx
    cmp     ecx, 256
    jb      .curve

    mov     ecx, [rbx + effect.tile_width]
    add     r11, rcx
    dec     r9d
    jnz     .tile
    mov     ecx, [rbx + effect.width]
    imul    ecx, [rbx + effect.tile_height]
    add     r15, rcx
    dec     r8d
    jnz     .tile_row
    ret

; blend: edx = the gap between two rows of tiles, r11 = where to. For each of the nine gaps between columns, 256
; entries of four bytes: one brightness in the upper left, lower left, upper right and lower right curves.
; Changes rax, rcx, rdx, rsi, rbp and r13 to r15.
blend:
    lea     rbp, [nearest]
    lea     r15, [rbx + effect.curves]
    movzx   r13d, byte [rbp + rdx]
    movzx   r14d, byte [rbp + rdx + 1]
    shl     r13d, 11                        ; a row is eight curves of 256 bytes
    shl     r14d, 11
    add     r13, r15                        ; the tiles above
    add     r14, r15                        ; the tiles below
    mov     rsi, r11
    xor     ecx, ecx
.gap:
    movzx   edx, byte [rbp + rcx]
    movzx   r15d, byte [rbp + rcx + 1]
    shl     edx, 8                          ; left
    shl     r15d, 8                         ; right
.entry:
    mov     al, [r13 + rdx]
    mov     [rsi], al
    mov     al, [r14 + rdx]
    mov     [rsi + 1], al
    mov     al, [r13 + r15]
    mov     [rsi + 2], al
    mov     al, [r14 + r15]
    mov     [rsi + 3], al
    add     rsi, 4
    inc     r15d
    inc     dl
    jnz     .entry
    inc     ecx
    cmp     ecx, 9
    jb      .gap
    ret
