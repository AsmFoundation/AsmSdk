; =============================================================================
; orbit.asm - follows points through a Clifford attractor and counts where they land.
;
;     x' = sin(a y) + c cos(a x)            y' = sin(b x) + d cos(b y)
;
; Four numbers, a to d, decide the shape. A point that follows the two formulas for ever visits some
; places often and others hardly at all, and the count per pixel is the picture.
;
; Each lane of a ymm register holds a point of its own, so every instruction moves eight points.
; The code needs AVX2 and FMA: silk.cs checks before it calls.
; =============================================================================

section .rodata
align 32
%macro EIGHT 2                              ; EIGHT name, value: the value for eight points
%1: times 8 dd %2
%endmacro
    EIGHT inv_2pi,  0.15915494309189535     ; 1 / 2 pi
    EIGHT half,     0.5
    EIGHT quarter,  0.25
    EIGHT s1,       6.283185307             ; sin(2 pi t) = t (s1 + s3 t^2 + s5 t^4 + ...), good to
    EIGHT s3,      -41.341702240            ; seven digits for t from -1/4 to 1/4
    EIGHT s5,       81.605249276
    EIGHT s7,      -76.705859753
    EIGHT s9,       42.058693945
    EIGHT sign,    -0.0                     ; the sign bit alone
    EIGHT nudge,    0x1p-18                 ; far below a pixel
    EIGHT middle,   1.5
    EIGHT one_bits, 0x3f800000              ; 1.0 as bits: a random fraction completes it to 1 to 2
seeds:  dd 0x9e3779b9, 0x3c6ef372, 0xdaa66d2b, 0x78dde6e4, 0x1715609d, 0xb54cda56, 0x5384540f, 0xf1bbcdc8

section .text

; TURN register, source: the angle `source`, in radians, as t from -1/2 to 1/2 of a turn.
%macro TURN 2
    vmulps  %1, %2, [inv_2pi]
    vroundps ymm15, %1, 0                   ; to the nearest whole turn, which is taken away
    vsubps  %1, %1, ymm15
%endmacro

; SINE register: sin(2 pi t) for t from -1/2 to 1/2. sin(-t) = -sin(t) and sin(1/2 - t) = sin(t) fold t
; into the quarter turn where the polynomial holds. Changes ymm12, ymm14, ymm15; needs ymm13 = sign.
%macro SINE 1
    vandps  ymm14, %1, [sign]
    vandnps %1, ymm13, %1                   ; |t|
    vmovaps ymm15, [half]
    vsubps  ymm15, ymm15, %1
    vminps  %1, %1, ymm15
    vmulps  ymm15, %1, %1
    vmovaps ymm12, [s9]
    vfmadd213ps ymm12, ymm15, [s7]
    vfmadd213ps ymm12, ymm15, [s5]
    vfmadd213ps ymm12, ymm15, [s3]
    vfmadd213ps ymm12, ymm15, [s1]
    vmulps  %1, %1, ymm12
    vxorps  %1, %1, ymm14                   ; and the sign again
%endmacro

; COSINE register: sin(2 pi (t + 1/4)), brought back between -1/2 and 1/2 first.
%macro COSINE 1
    vaddps  %1, %1, [quarter]
    vroundps ymm15, %1, 0
    vsubps  %1, %1, ymm15
    SINE    %1
%endmacro

; -----------------------------------------------------------------------------
; orbit_run: moves eight points `steps` times and counts each landing.
;
; density   width * height counters, row by row; the landings are added to them
; shape     a, b, c, d, then the picture: pixels per unit, and the pixel of the origin, across and down
; points    eight x, then eight y; read, and written back at the end, so a walk can go on later
; steps     1 or more
; A landing outside the picture is not counted.
; -----------------------------------------------------------------------------
PROTO void orbit_run(uint32_t* density, const float* shape, float* points, uint64_t steps, int32_t width, int32_t height)
FUNCTION orbit_run, 6, rbx, rsi, rdi, r12, r13, r14, xmm6, xmm7, xmm8, xmm9, xmm10, xmm11, xmm12, xmm13, xmm14, xmm15
    mov     r12, ARG3
    mov     r13, ARG4
    movsxd  r14, ARG5d                      ; the width, for a row's offset
    mov     ebx, ARG6d
    mov     rax, ARG1                       ; through rax and rcx, because rdi and rsi are arguments
    mov     rcx, ARG2                       ; on Linux and macOS
    mov     rdi, rax
    mov     rsi, r12
    mov     r11, rsp                        ; room for three registers, on a 32-byte boundary
    sub     rsp, 128
    and     rsp, -32
    mov     [rsp + 96], r11

    vbroadcastss ymm2, [rcx]                ; a
    vbroadcastss ymm3, [rcx + 4]            ; b
    vbroadcastss ymm4, [rcx + 8]            ; c
    vbroadcastss ymm5, [rcx + 12]           ; d
    vbroadcastss ymm6, [rcx + 16]           ; pixels per unit
    vbroadcastss ymm7, [rcx + 20]           ; the origin, across
    vbroadcastss ymm8, [rcx + 24]           ; and down
    vmovaps ymm13, [sign]
    vmovups ymm0, [rsi]                     ; x
    vmovups ymm1, [rsi + 32]                ; y
    vpxor   ymm14, ymm0, [seeds]            ; the random numbers start from the points, so two walks
    vmovdqa [rsp + 64], ymm14               ; that start apart stay apart
.step:
    vmulps  ymm9, ymm1, ymm2                ; sin(a y)
    TURN    ymm9, ymm9
    SINE    ymm9
    vmulps  ymm10, ymm0, ymm2               ; cos(a x)
    TURN    ymm10, ymm10
    COSINE  ymm10
    vfmadd213ps ymm10, ymm4, ymm9           ; ymm10: the new x
    vmulps  ymm11, ymm0, ymm3               ; sin(b x)
    TURN    ymm11, ymm11
    SINE    ymm11
    vmulps  ymm9, ymm1, ymm3                ; cos(b y)
    TURN    ymm9, ymm9
    COSINE  ymm9
    vfmadd213ps ymm9, ymm5, ymm11           ; ymm9: the new y

    ; With 32-bit floats a walk soon meets a place it has been to before, repeats itself from there
    ; and draws one thin line for ever. A random nudge keeps it wandering over the whole shape.
    vmovdqa ymm14, [rsp + 64]               ; xorshift32, eight at once
    vpslld  ymm15, ymm14, 13
    vpxor   ymm14, ymm14, ymm15
    vpsrld  ymm15, ymm14, 17
    vpxor   ymm14, ymm14, ymm15
    vpslld  ymm15, ymm14, 5
    vpxor   ymm14, ymm14, ymm15
    vmovdqa [rsp + 64], ymm14
    vpsrld  ymm15, ymm14, 9                 ; 23 random bits, as a number from 1 to 2
    vpor    ymm15, ymm15, [one_bits]
    vsubps  ymm15, ymm15, [middle]
    vmovaps ymm0, ymm10
    vfmadd231ps ymm0, ymm15, [nudge]
    vmovaps ymm1, ymm9

    vmovaps ymm14, ymm7                     ; to pixels
    vfmadd231ps ymm14, ymm0, ymm6
    vmovaps ymm15, ymm8
    vfmadd231ps ymm15, ymm1, ymm6
    vcvttps2dq ymm14, ymm14
    vcvttps2dq ymm15, ymm15
    vmovdqa [rsp], ymm14
    vmovdqa [rsp + 32], ymm15
%assign i 0
%rep 8                                      ; counting is one point at a time: two may hit one pixel
    mov     eax, [rsp + i * 4]
    mov     ecx, [rsp + 32 + i * 4]
    cmp     eax, r14d                       ; compared as unsigned, a negative number is large
    jae     .outside_ %+ i
    cmp     ecx, ebx
    jae     .outside_ %+ i
    imul    ecx, r14d
    add     eax, ecx
    inc     dword [rdi + rax * 4]
.outside_ %+ i:
%assign i i + 1
%endrep
    dec     r13
    jnz     .step
    vmovups [rsi], ymm0
    vmovups [rsi + 32], ymm1
    vzeroupper
    mov     rsp, [rsp + 96]
    RETURN
ENDFUNCTION
