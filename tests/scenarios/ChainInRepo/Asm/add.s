// add_ints(a, b) = a + b: the ARM64 code (GNU syntax for llvm-mc), through asmsdk-gnu.inc.
PROTO int32_t add_ints(int32_t a, int32_t b)
FUNCTION add_ints
    add     w0, w0, w1
    ret
ENDFUNCTION add_ints
