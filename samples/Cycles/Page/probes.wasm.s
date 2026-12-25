// =============================================================================
// probes.wasm.s - what an instruction costs, for a web page: the functions that
// ../Probes has for the processor's own instructions, for WebAssembly's.
//
// The functions are not here: generate.cs writes them into loops.inc from
// instructions.txt during the build, two for each line. "chained.f32x4.mul" lets
// every multiplication wait for the one before, "alone.f32x4.mul" none. Both take
// how often to go around, and give back a number that nobody needs.
//
// A page cannot ask for a time stamp counter. It takes the time in milliseconds and
// compares it with "chained.i32.add", whose additions take one cycle each.
// (docs/examples/media/cycles, for docs/examples/cycles.md)
// =============================================================================

// Data and not read-only data, and loaded when a function starts: so a compiler has to take them for numbers that
// may be anything. Multiplying by a 5 that it knew would become an addition.
    DATA
    .p2align 4
k_v128:
    .float 0x1.000002p+0
    .float 0x1.000002p+0
    .float 0x1.000002p+0
    .float 0x1.000002p+0
ENDDATA k_v128
start_v128:                 // ten times four floats between 1 and 2
    .float 0x1.1p+0, 0x1.2p+0, 0x1.3p+0, 0x1.4p+0, 0x1.5p+0, 0x1.6p+0, 0x1.7p+0, 0x1.8p+0
    .float 0x1.9p+0, 0x1.ap+0, 0x1.bp+0, 0x1.cp+0, 0x1.dp+0, 0x1.ep+0, 0x1.fp+0, 0x1.08p+0
    .float 0x1.18p+0, 0x1.28p+0, 0x1.38p+0, 0x1.48p+0, 0x1.58p+0, 0x1.68p+0, 0x1.78p+0, 0x1.88p+0
    .float 0x1.98p+0, 0x1.a8p+0, 0x1.b8p+0, 0x1.c8p+0, 0x1.d8p+0, 0x1.e8p+0, 0x1.f8p+0, 0x1.04p+0
    .float 0x1.14p+0, 0x1.24p+0, 0x1.34p+0, 0x1.44p+0, 0x1.54p+0, 0x1.64p+0, 0x1.74p+0, 0x1.84p+0
ENDDATA start_v128
k_f64:
    .double 0x1.0000001p+0
ENDDATA k_f64
start_f64:
    .double 0x1.1p+0, 0x1.2p+0, 0x1.3p+0, 0x1.4p+0, 0x1.5p+0, 0x1.6p+0, 0x1.7p+0, 0x1.8p+0, 0x1.9p+0, 0x1.ap+0
ENDDATA start_f64
k_i64:
    .int64 5
ENDDATA k_i64
start_i64:
    .quad 3000000019, 3000000037, 3000000047, 3000000061, 3000000073, 3000000083, 3000000091, 3000000107
ENDDATA start_i64
k_i32:
    .int32 5
ENDDATA k_i32
start_i32:
    .int 1000000007, 1000000009, 1000000021, 1000000033, 1000000087, 1000000093, 1000000097, 1000000103
ENDDATA start_i32

.include "loops.inc"
