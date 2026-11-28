; add_ints(a, b) = a + b, wrapping like C#'s unchecked addition: the x64 code (NASM), through
; asmsdk.inc's calling-convention macros. The PROTO line gives the package its C# and F# bindings.
PROTO int32_t add_ints(int32_t a, int32_t b)
FUNCTION add_ints, 2
    lea     eax, [ARG1 + ARG2]
    RETURN
ENDFUNCTION
