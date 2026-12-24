; =============================================================================
; scene.asm - the picture. Save this file while the program runs, and the picture changes.
;
; Five balls drift across a field. Each one is felt everywhere, more the nearer it is, and the sum
; of what a pixel feels decides its color. The lines between the two rulers below decide how; the
; page of this example (docs, Examples, Live) has a few to try.
;
; The balls and the clock belong to the program that calls this code, so a new version goes on where the
; old one was.
; =============================================================================

section .rodata
align 16                                    ; SSE reads a constant only from a 16-byte boundary
%macro FOUR 2                               ; FOUR name, value: the value for four pixels
%1: times 4 dd %2
%endmacro
    FOUR one,      1.0
    FOUR reach,    0.0062                   ; how far a ball is felt
    FOUR rings,    2.0                      ; for the variants on the example's page
    FOUR sharp,    9.0
    FOUR shell,    0.9
    FOUR thin,     0.0035
    FOUR night_r,  4.0                      ; the color where nothing is felt
    FOUR night_g,  20.0
    FOUR night_b,  22.0
    FOUR mint_r,   58.0                     ; and what is added where much is
    FOUR mint_g,   214.0
    FOUR mint_b,   130.0
    FOUR white,    190.0
    FOUR top,      255.0
ramp:       dd 0.0, 1.0, 2.0, 3.0

section .text

; -----------------------------------------------------------------------------
; void scene_frame(uint32_t* pixels, int32_t width, int32_t height, const float* state)
;
; Draws one frame, 0x00RRGGBB a pixel, row by row; the width is a multiple of four.
; state: the time in seconds, the frame's height over its width, then five balls as x, y. The frame
; is 1 wide in these units, so a ball is round whatever the size.
; -----------------------------------------------------------------------------
FUNCTION scene_frame, 4, rbx, rsi, rdi, xmm6, xmm7, xmm8, xmm9, xmm10
    mov     rdi, ARG1
    mov     rbx, ARG4
    movsxd  r10, ARG2d
    movsxd  r11, ARG3d
    cvtsi2ss xmm7, r10d                     ; xmm6: the size of a pixel, 1 / width
    movss   xmm6, [one]
    divss   xmm6, xmm7
    shufps  xmm6, xmm6, 0
    xor     r8d, r8d                        ; the row
.row:
    cvtsi2ss xmm8, r8d                      ; xmm8: y
    shufps  xmm8, xmm8, 0
    mulps   xmm8, xmm6
    xor     r9d, r9d                        ; the column
.four:                                      ; four pixels at a time
    cvtsi2ss xmm9, r9d                      ; xmm9: x of each
    shufps  xmm9, xmm9, 0
    addps   xmm9, [ramp]
    mulps   xmm9, xmm6
    xorps   xmm10, xmm10                    ; xmm10: what each feels, the sum of reach / distance^2
%assign i 0
%rep 5
    movss   xmm0, [rbx + 8 + i * 8]
    shufps  xmm0, xmm0, 0
    subps   xmm0, xmm9
    mulps   xmm0, xmm0
    movss   xmm1, [rbx + 12 + i * 8]
    shufps  xmm1, xmm1, 0
    subps   xmm1, xmm8
    mulps   xmm1, xmm1
    addps   xmm0, xmm1
    movaps  xmm2, [reach]
    divps   xmm2, xmm0
    addps   xmm10, xmm2
%assign i i + 1
%endrep
    movaps  xmm0, xmm10

    ; ---- what it looks like: xmm0 in and out; xmm1 to xmm5 are free ----
    mulps   xmm0, xmm0                      ; soft balls that melt together
    ; --------------------------------------------------------------------

    movaps  xmm1, xmm0                      ; into 0 to 1: v / (1 + v)
    addps   xmm1, [one]
    divps   xmm0, xmm1
    movaps  xmm1, xmm0                      ; and its sixth power, the white heart
    mulps   xmm1, xmm1
    mulps   xmm1, xmm0
    mulps   xmm1, xmm1
    mulps   xmm1, [white]
%macro CHANNEL 3                            ; night + v * mint + white, as a whole number up to 255
    movaps  %1, xmm0
    mulps   %1, [%2]
    addps   %1, [%3]
    addps   %1, xmm1
    minps   %1, [top]                       ; a pixel on a ball's center is not a number: 255 then
    cvtps2dq %1, %1
%endmacro
    CHANNEL xmm2, mint_r, night_r
    CHANNEL xmm3, mint_g, night_g
    CHANNEL xmm4, mint_b, night_b
    pslld   xmm2, 16
    pslld   xmm3, 8
    por     xmm2, xmm3
    por     xmm2, xmm4
    movdqu  [rdi], xmm2
    add     rdi, 16
    add     r9d, 4
    cmp     r9d, r10d
    jb      .four
    inc     r8d
    cmp     r8d, r11d
    jb      .row
    RETURN
ENDFUNCTION
