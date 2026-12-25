; sort16.asm - sorts sixteen numbers with no branch and no loop, four numbers in every instruction.
;
; Four registers hold the sixteen numbers. ORDER compares two registers lane by lane, so one ORDER puts four
; pairs in order at once. What is left is the hard part of every SIMD routine: the shuffles that bring the
; right numbers side by side before the next ORDER. One wrong register loses some numbers and doubles others.

; ORDER a, b: the smaller number of each of the four pairs goes to a, the larger to b. Uses xmm7.
%macro ORDER 2
    movdqa  xmm7, %1
    pminsd  %1, %2
    pmaxsd  %2, xmm7
%endmacro

; WEAVE a, b, high, size: a and b shuffled together like two halves of a deck of cards. a gets the first half
; of the result and high the second; b is free afterwards. size: dq for single numbers, qdq for pairs.
%macro WEAVE 4
    movdqa  %3, %1
    punpckl%4 %1, %2
    punpckh%4 %3, %2
%endmacro

; FINISH a, b, spare: four numbers in a and four in b that each rise and then fall. Afterwards each four rise.
%macro FINISH 3
    WEAVE   %1, %2, %3, qdq             ; numbers two places apart meet
    ORDER   %1, %3
    WEAVE   %1, %3, %2, dq              ; and then neighbours
    WEAVE   %1, %2, %3, qdq
    ORDER   %1, %3
    WEAVE   %1, %3, %2, dq              ; back to their places: a, then b
%endmacro

; void sort16(int32_t* numbers)
; numbers: sixteen of them, in any order; they are in rising order afterwards. Needs SSE4.1.
PROTO void sort16(int32_t* numbers)
FUNCTION sort16, 1, xmm6, xmm7
    movdqu  xmm0, [ARG1]
    movdqu  xmm1, [ARG1 + 16]
    movdqu  xmm2, [ARG1 + 32]
    movdqu  xmm3, [ARG1 + 48]

    ORDER   xmm0, xmm2                  ; four columns in order
    ORDER   xmm1, xmm3
    ORDER   xmm0, xmm1
    ORDER   xmm2, xmm3
    ORDER   xmm1, xmm2

    WEAVE   xmm0, xmm1, xmm4, dq        ; columns become rows
    WEAVE   xmm2, xmm3, xmm5, dq
    WEAVE   xmm0, xmm2, xmm1, qdq
    WEAVE   xmm4, xmm5, xmm3, qdq

    pshufd  xmm1, xmm1, 0x1B            ; four rows become two runs of eight
    ORDER   xmm0, xmm1                  ; (turned round, the second row lets the pair rise and then fall)
    FINISH  xmm0, xmm1, xmm2
    pshufd  xmm3, xmm3, 0x1B
    ORDER   xmm4, xmm3
    FINISH  xmm4, xmm3, xmm2

    pshufd  xmm4, xmm4, 0x1B            ; two runs of eight become sixteen in order
    pshufd  xmm3, xmm3, 0x1B
    ORDER   xmm0, xmm3
    ORDER   xmm1, xmm4
    ORDER   xmm0, xmm1
    FINISH  xmm0, xmm1, xmm2
    ORDER   xmm3, xmm4
    FINISH  xmm3, xmm4, xmm2

    movdqu  [ARG1], xmm0
    movdqu  [ARG1 + 16], xmm1
    movdqu  [ARG1 + 32], xmm3
    movdqu  [ARG1 + 48], xmm4
    RETURN
ENDFUNCTION
