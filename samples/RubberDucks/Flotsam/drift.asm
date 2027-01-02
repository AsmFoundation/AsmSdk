; One hour on the world's ocean, for eight toys at a time.
;
; The sea is a table with a place every half degree: 330 rows from the Antarctic to the North Pole, and in each of them 720 places around
; the world, and the first once more, so that the last has a neighbour in the east. Each place has four numbers: how far the current
; carries a toy in an hour, eastwards and northwards, and how far the wind would. Every six hours C# brings a new table, and a second one
; with the change until the next: in between, sea and wind change evenly. Distances are counted in places: 0.02 is a hundredth of a degree.
%define WORLD   720                     ; places around the world
%define ROW     (WORLD + 1) * 16        ; bytes from a place to the next one north of it
%define COAST   WORLD * 5               ; the coast is drawn five times as fine as the sea: 3600 cells in a row, one byte each

STRUCT sea, const float* table, const float* change, const float* stretch, const uint8_t* coast, float part, float push, int32_t hour
STRUCT raft, float x[8], float y[8], float share[8], uint32_t dice[8], int32_t ashore[8]

%define column  rsp                     ; eight numbers each: how far a toy is east of its south-western place,
%define row     rsp + 32                ;   how far north of it,
%define place   rsp + 64                ;   and where that place lies in the table, in bytes

section .rodata align=32
places: times 8 dd WORLD + 1
wide:   times 8 dd COAST
low:    times 8 dd 0xFF                 ; a gather reads four bytes, and only the first is the cell's
five:   times 8 dd 5.0
pole:   times 8 dd 329.0                ; the last row
beyond: times 8 dd 658.0
half:   times 8 dd 360.0
world:  times 8 dd 720.0
once:   times 8 dd 0.0013888889         ; one 720th

section .text

; The sea around toy %1: the four places it floats between, mixed by how near they are. xmm%2 = current east, current north, wind
; east, wind north. Two places lie side by side in memory, so one load brings both, with all their numbers.
%macro AROUND 2
    mov     eax, [place + %1 * 4]       ; the one in the south-west
    vmovups ymm4, [r13 + rax]           ; how the southern two change
    vmovups ymm5, [r13 + rax + ROW]     ; and the northern two
    vfmadd213ps ymm4, ymm15, [r12 + rax]        ; all four at this hour
    vfmadd213ps ymm5, ymm15, [r12 + rax + ROW]
    vsubps  ymm5, ymm5, ymm4
    vbroadcastss ymm3, [row + %1 * 4]
    vfmadd213ps ymm5, ymm3, ymm4        ; between south and north
    vextractf128 xmm%2, ymm5, 1
    vsubps  xmm%2, xmm%2, xmm5
    vbroadcastss xmm3, [column + %1 * 4]
    vfmadd213ps xmm%2, xmm3, xmm5       ; between west and east
%endmacro

; Lets every toy on the rafts drift for an hour. A toy that comes to land stays there, and ashore keeps the hour (counted from 1;
; 0 is afloat), until C# sets it to 0 again. Toys must be north of the table's second row: C# draws land there, and the Antarctic is not far.
PROTO void hour(const sea* now, raft* rafts, int64_t count)
FUNCTION hour, 3, rbx, rbp, r12, r13, r14, r15, xmm6, xmm7, xmm8, xmm9, xmm10, xmm11, xmm12, xmm13, xmm14, xmm15
    mov     rbp, ARG3
    mov     rbx, ARG2
    mov     r10, ARG1
    mov     r12, [r10 + sea.table]
    mov     r13, [r10 + sea.change]
    mov     r14, [r10 + sea.stretch]
    mov     r15, [r10 + sea.coast]
    vbroadcastss ymm15, [r10 + sea.part]    ; how much of the six hours is over
    vbroadcastss ymm14, [r10 + sea.push]
    vpbroadcastd ymm13, [r10 + sea.hour]
    sub     rsp, 104
    test    rbp, rbp
    jz      .done

    align 32
.raft:
    vmovups ymm0, [rbx + raft.x]
    vmovups ymm1, [rbx + raft.y]

    ; Between which places does each toy float?
    vcvttps2dq ymm6, ymm0
    vcvttps2dq ymm7, ymm1
    vcvtdq2ps ymm2, ymm6
    vcvtdq2ps ymm3, ymm7
    vsubps  ymm2, ymm0, ymm2
    vsubps  ymm3, ymm1, ymm3
    vmovups [column], ymm2
    vmovups [row], ymm3
    vpmulld ymm4, ymm7, [rel places]    ; 721 places in a row,
    vpaddd  ymm4, ymm4, ymm6
    vpslld  ymm4, ymm4, 4               ;   sixteen bytes in a place
    vmovdqu [place], ymm4

    ; The sea around each of them.
    AROUND  0, 8
    AROUND  1, 9
    AROUND  2, 10
    AROUND  3, 11
    AROUND  4, 6
    vinsertf128 ymm8, ymm8, xmm6, 1
    AROUND  5, 6
    vinsertf128 ymm9, ymm9, xmm6, 1
    AROUND  6, 6
    vinsertf128 ymm10, ymm10, xmm6, 1
    AROUND  7, 6
    vinsertf128 ymm11, ymm11, xmm6, 1

    ; Turn them round: from four numbers of each toy to each number of eight toys.
    vunpcklps ymm2, ymm8, ymm9
    vunpckhps ymm3, ymm8, ymm9
    vunpcklps ymm4, ymm10, ymm11
    vunpckhps ymm5, ymm10, ymm11
    vunpcklpd ymm8, ymm2, ymm4          ; the current, eastwards
    vunpckhpd ymm9, ymm2, ymm4          ;   and northwards
    vunpcklpd ymm10, ymm3, ymm5         ; the wind, eastwards
    vunpckhpd ymm11, ymm3, ymm5         ;   and northwards

    ; Every toy goes with the current and its share of the wind.
    vmovups ymm2, [rbx + raft.share]
    vfmadd231ps ymm8, ymm2, ymm10       ; eastwards
    vfmadd231ps ymm9, ymm2, ymm11       ; northwards

    ; Eddies that no table knows push it about. Each throw is made from the one before.
    vmovdqu ymm2, [rbx + raft.dice]
    vpslld  ymm3, ymm2, 13
    vpxor   ymm2, ymm2, ymm3
    vpsrld  ymm3, ymm2, 17
    vpxor   ymm2, ymm2, ymm3
    vpslld  ymm3, ymm2, 5
    vpxor   ymm2, ymm2, ymm3
    vmovdqu [rbx + raft.dice], ymm2
    vpsrad  ymm3, ymm2, 16              ; its upper half is the push northwards,
    vpslld  ymm2, ymm2, 16
    vpsrad  ymm2, ymm2, 16              ;   its lower half the one eastwards
    vcvtdq2ps ymm2, ymm2
    vcvtdq2ps ymm3, ymm3
    vmulps  ymm2, ymm2, ymm14
    vpcmpeqd ymm5, ymm5, ymm5
    vgatherdps ymm4, [r14 + ymm7 * 4], ymm5 ; a kilometre is more degrees of longitude the further north it is
    vfmadd231ps ymm8, ymm2, ymm4
    vfmadd231ps ymm9, ymm3, ymm14

    vaddps  ymm0, ymm0, ymm8
    vaddps  ymm1, ymm1, ymm9

    ; Who crosses the North Pole goes on southwards, on the other side.
    vcmpgtps ymm2, ymm1, [rel pole]
    vmovaps ymm3, [rel beyond]
    vsubps  ymm3, ymm3, ymm1            ; as far from the pole as before,
    vblendvps ymm1, ymm1, ymm3, ymm2
    vandps  ymm2, ymm2, [rel half]
    vaddps  ymm0, ymm0, ymm2            ;   and half a world further east

    ; The earth is round: 720 places on is the same place again.
    vmulps  ymm2, ymm0, [rel once]
    vroundps ymm2, ymm2, 1              ; whole times around, rounded down
    vfnmadd231ps ymm0, ymm2, [rel world]

    ; Is there land?
    vmulps  ymm2, ymm0, [rel five]
    vmulps  ymm3, ymm1, [rel five]
    vcvttps2dq ymm2, ymm2
    vcvttps2dq ymm3, ymm3
    vpmulld ymm3, ymm3, [rel wide]
    vpaddd  ymm3, ymm3, ymm2
    vpcmpeqd ymm5, ymm5, ymm5
    vpgatherdd ymm4, [r15 + ymm3], ymm5
    vpand   ymm4, ymm4, [rel low]
    vpxor   ymm7, ymm7, ymm7
    vpcmpeqd ymm4, ymm4, ymm7           ; no,
    vmovdqu ymm12, [rbx + raft.ashore]
    vpcmpgtd ymm6, ymm12, ymm7
    vpor    ymm4, ymm4, ymm6            ;   or the toy has been ashore for some time:
    vpandn  ymm4, ymm4, ymm13           ; everybody else comes ashore in this hour
    vpor    ymm12, ymm12, ymm4
    vmovdqu [rbx + raft.ashore], ymm12

    ; Who is ashore lies where it last swam, right in front of the beach. So it can go on from there when the sea fetches it.
    vpcmpgtd ymm6, ymm12, ymm7
    vblendvps ymm0, ymm0, [rbx + raft.x], ymm6
    vblendvps ymm1, ymm1, [rbx + raft.y], ymm6
    vmovups [rbx + raft.x], ymm0
    vmovups [rbx + raft.y], ymm1

    add     rbx, raft_size
    dec     rbp
    jnz     .raft
.done:
    add     rsp, 104
    vzeroupper
    RETURN
ENDFUNCTION
