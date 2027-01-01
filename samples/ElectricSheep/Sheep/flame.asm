; A point, a die and a few crooked mirrors: the jumps of a fractal flame, eight points at a time.
;
; A dream is a table: a row for everything a mirror does, and in each row eight numbers, one for every face of the die.
; C# fills it in. The last three rows are the camera.
%define dream   rbx
%define film    rbp
%define TILT_XX dream + 0 * 32          ; the tilt: how much of the old x goes into the new x,
%define TILT_XY dream + 1 * 32          ;   how much of the old y,
%define SHIFT_X dream + 2 * 32          ;   and how far the mirror is shifted
%define TILT_YX dream + 3 * 32          ; the same for the new y
%define TILT_YY dream + 4 * 32
%define SHIFT_Y dream + 5 * 32
%define FLAT    dream + 6 * 32          ; how much of a flat mirror it is,
%define BALL    dream + 7 * 32          ;   how much of a silver ball,
%define SHOE    dream + 8 * 32          ;   and how much of a horseshoe
%define KEEP    dream + 9 * 32          ; how much of its colour a point keeps
%define TONE    dream + 10 * 32         ; the colour it is given
%define ZOOM    dream + 11 * 32         ; the camera: pixels for one step,
%define LEFT    dream + 12 * 32         ;   and the middle of the picture
%define TOP     dream + 13 * 32

section .rodata align=32
one:    times 8 dd 1.0
tiny:   times 8 dd 1.0e-9               ; keeps a point that lands in the very middle from dividing by zero

section .text

; Throws eight dice, again and again. points holds eight x, eight y, eight colours and eight dice; it is read at the start and
; written back at the end, so the next call goes on where this one stopped. film has a cell for every pixel, the visits in its
; high half and their colours in its low one, and one cell more: the bin, for the points that land outside the picture.
PROTO void jump(const float* dream, float* points, uint64_t* film, int32_t width, int32_t height, int64_t throws)
FUNCTION jump, 6, rbx, rbp, r12, r13, xmm6, xmm7, xmm8, xmm9, xmm10, xmm11, xmm12, xmm13, xmm14, xmm15
    mov     rbx, ARG1
    mov     r12, ARG2
    mov     rbp, ARG3
    mov     r13, ARG6
    vmovd   xmm12, ARG4d
    vmovd   xmm14, ARG5d
    vpbroadcastd ymm12, xmm12           ; the width, eight times
    vpbroadcastd ymm14, xmm14
    vpmulld ymm15, ymm12, ymm14         ; the bin comes after the last cell
    vpcmpeqd ymm4, ymm4, ymm4           ; -1
    vpaddd  ymm13, ymm12, ymm4          ; the last column
    vpaddd  ymm14, ymm14, ymm4          ; the last row
    mov     rcx, 1 << 32                ; one visit
    vmovups ymm0, [r12]                 ; x
    vmovups ymm1, [r12 + 32]            ; y
    vmovups ymm2, [r12 + 64]            ; the colour
    vmovdqu ymm3, [r12 + 96]            ; the dice
    sub     rsp, 72

    align 32
.throw:
    ; Throw eight dice. Each number is made from the one before.
    vpslld  ymm4, ymm3, 13
    vpxor   ymm3, ymm3, ymm4
    vpsrld  ymm4, ymm3, 17
    vpxor   ymm3, ymm3, ymm4
    vpslld  ymm4, ymm3, 5
    vpxor   ymm3, ymm3, ymm4

    ; Every point goes to the mirror on its own die: tilt, shift.
    vpermps ymm4, ymm3, [TILT_XX]
    vpermps ymm5, ymm3, [TILT_XY]
    vpermps ymm6, ymm3, [SHIFT_X]
    vfmadd213ps ymm4, ymm0, ymm6
    vfmadd231ps ymm4, ymm5, ymm1    ; a = xx * x + xy * y + shift
    vpermps ymm5, ymm3, [TILT_YX]
    vpermps ymm6, ymm3, [TILT_YY]
    vpermps ymm7, ymm3, [SHIFT_Y]
    vfmadd213ps ymm5, ymm0, ymm7
    vfmadd231ps ymm5, ymm6, ymm1    ; b, the same for y

    ; How far is that from the middle of the mirror?
    vmulps  ymm6, ymm4, ymm4
    vmulps  ymm7, ymm5, ymm5
    vaddps  ymm8, ymm6, ymm7
    vaddps  ymm8, ymm8, [rel tiny]  ; r * r
    vsqrtps ymm9, ymm8              ; r
    vmovaps ymm10, [rel one]
    vdivps  ymm8, ymm10, ymm8       ; 1 / (r * r)

    ; The mirror: some of it flat, some a ball, some a horseshoe.
    vpermps ymm10, ymm3, [FLAT]
    vpermps ymm11, ymm3, [BALL]
    vfmadd231ps ymm10, ymm11, ymm8  ; flat + ball / (r * r)
    vpermps ymm11, ymm3, [SHOE]
    vmulps  ymm11, ymm11, ymm9
    vmulps  ymm11, ymm11, ymm8      ; shoe / r
    vsubps  ymm6, ymm6, ymm7        ; a * a - b * b
    vmulps  ymm7, ymm4, ymm5
    vaddps  ymm7, ymm7, ymm7        ; 2 * a * b
    vmulps  ymm0, ymm10, ymm4
    vfmadd231ps ymm0, ymm11, ymm6   ; the new x
    vmulps  ymm1, ymm10, ymm5
    vfmadd231ps ymm1, ymm11, ymm7   ; the new y

    ; It takes on some of the mirror's colour.
    vpermps ymm4, ymm3, [KEEP]
    vpermps ymm5, ymm3, [TONE]
    vfmadd213ps ymm2, ymm4, ymm5

    ; Where is that on the film? A point outside the picture goes into the bin.
    vmovups ymm4, [ZOOM]
    vmovaps ymm5, ymm4
    vfmadd213ps ymm4, ymm0, [LEFT]
    vfmadd213ps ymm5, ymm1, [TOP]
    vcvtps2dq ymm4, ymm4                ; column
    vcvtps2dq ymm5, ymm5                ; row
    vpminud ymm6, ymm4, ymm13
    vpminud ymm7, ymm5, ymm14
    vpcmpeqd ymm6, ymm6, ymm4
    vpcmpeqd ymm7, ymm7, ymm5
    vpand   ymm6, ymm6, ymm7            ; inside?
    vpmulld ymm5, ymm5, ymm12
    vpaddd  ymm5, ymm5, ymm4            ; row * width + column
    vblendvps ymm5, ymm15, ymm5, ymm6
    vcvtps2dq ymm4, ymm2
    vmovdqu [rsp], ymm5
    vmovdqu [rsp + 32], ymm4

    ; Leave a grain of light at each of the eight places.
%assign i 0
%rep 8
    mov     eax, [rsp + i * 4]      ; the cell of the film
    mov     edx, [rsp + 32 + i * 4] ; the point's colour
    add     rdx, rcx                ; and one visit
    add     [film + rax * 8], rdx
%assign i i + 1
%endrep

    dec     r13
    jnz     .throw

    add     rsp, 72
    vmovups [r12], ymm0
    vmovups [r12 + 32], ymm1
    vmovups [r12 + 64], ymm2
    vmovdqu [r12 + 96], ymm3
    vzeroupper
    RETURN
ENDFUNCTION
