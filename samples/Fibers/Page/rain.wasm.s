// =============================================================================
// rain.wasm.s - the digital rain of samples/consumers/Rain for a web page. Each drop
// is written the way one thinks of it, here too: pick a column, fall, wait, start again.
//
// WebAssembly cannot move its stack to another place, as fibers.asm does on x64.
// The browser can: SLEEP calls a function of fibers.js that answers with a
// promise, and until it is kept the browser sets the whole call stack aside, in
// the middle of the loop. The random numbers and the order of the turns are those
// of rain.asm, so after 300 ticks both show the same picture.
// =============================================================================

IMPORT_FUNCTION fibers, spawn, (i32, i32) -> ()
IMPORT_FUNCTION fibers, sleep, (i32) -> ()

// SPAWN routine, argument: starts a fiber. The routine runs with the argument as its parameter.
.macro SPAWN routine, argument
    i32.const \routine      // of a function, this is its number in the module's table
    i32.const \argument
    CALL spawn
.endm

// SLEEP: takes a number of ticks from the stack and lets the others run for that long. Locals keep
// their values, and so do the callers', however deep the call is.
.macro SLEEP
    CALL sleep
.endm

    RODATA
glyphs:                     // 50 digits of machine code, x64's
    .ascii "8D0437C331C04885F67E0F4C63B8909090CC0F05EBFE488D3D"
ENDDATA glyphs

    BSS
    .p2align 4
letters:                    // what stands in each place: 34 lines of 120
    .skip 4080
ENDDATA letters
light:                      // and how bright it is, 0 to 9
    .skip 4080
ENDDATA light
seed:
    .skip 4
ENDDATA seed

// random: 0 to n - 1. xorshift32: the same numbers everywhere.
LOCAL_FUNCTION random, (i32) -> (i32)
    .local i32              // 1 the number
    ADDRESS seed
    i32.load 0
    local.tee 1
    local.get 1
    i32.const 13
    i32.shl
    i32.xor
    local.tee 1
    local.get 1
    i32.const 17
    i32.shr_u
    i32.xor
    local.tee 1
    local.get 1
    i32.const 5
    i32.shl
    i32.xor
    local.set 1
    ADDRESS seed
    local.get 1
    i32.store 0
    local.get 1
    local.get 0
    i32.rem_u
ENDFUNCTION random

// pause: sleeps for 1 to `most` ticks, inside a call: the caller's place waits too.
LOCAL_FUNCTION pause, (i32) -> ()
    local.get 0
    CALL random
    i32.const 1
    i32.add
    SLEEP
ENDFUNCTION pause

// write_letter: a random letter at this row and column, as bright as they get.
LOCAL_FUNCTION write_letter, (i32, i32) -> ()
    .local i32              // 2 the letter
    i32.const 50
    CALL random
    i32.load8_u glyphs
    local.set 2
    local.get 0
    i32.const 120
    i32.mul
    local.get 1
    i32.add
    local.tee 1
    local.get 2
    i32.store8 letters
    local.get 1
    i32.const 9
    i32.store8 light
ENDFUNCTION write_letter

// drop: one raindrop's whole life. Nothing here knows that 159 others are running.
FUNCTION drop, (i32) -> ()
    .local i32, i32, i32    // 1 its column, 2 its pace in ticks a row, 3 its row
    i32.const 60            // not all at once
    CALL pause
    loop
        i32.const 120
        CALL random
        local.set 1
        i32.const 3
        CALL random
        i32.const 1
        i32.add
        local.set 2
        i32.const 0
        local.set 3
        loop
            local.get 3
            local.get 1
            CALL write_letter
            local.get 2
            SLEEP
            local.get 3
            i32.const 1
            i32.add
            local.tee 3
            i32.const 34
            i32.lt_u
            br_if 0
        end_loop
        i32.const 40
        CALL pause
        br 0
    end_loop
ENDFUNCTION drop

// fade: a fiber too. Every other tick, everything gets a little darker, sixteen places at a time.
FUNCTION fade, (i32) -> ()
    .local i32              // 1 the place
    loop
        i32.const 0
        local.set 1
        loop
            local.get 1
            local.get 1
            v128.load light
            i32.const 1
            i8x16.splat
            i8x16.sub_sat_u // 0 stays 0
            v128.store light
            local.get 1
            i32.const 16
            i32.add
            local.tee 1
            i32.const 4080
            i32.lt_u
            br_if 0
        end_loop
        i32.const 2
        SLEEP
        br 0
    end_loop
ENDFUNCTION fade

// guest: a drop that the reader's pointer starts: at the place in its argument, 120 * row + column. It
// falls once, to the last line, and ends.
FUNCTION guest, (i32) -> ()
    .local i32, i32         // 1 its column, 2 its row
    local.get 0
    i32.const 120
    i32.rem_u
    local.set 1
    local.get 0
    i32.const 120
    i32.div_u
    local.set 2
    loop
        local.get 2
        local.get 1
        CALL write_letter
        i32.const 1
        SLEEP
        local.get 2
        i32.const 1
        i32.add
        local.tee 2
        i32.const 34
        i32.lt_u
        br_if 0
    end_loop
ENDFUNCTION guest

// rain_begin: gives every drop and the darkness a fiber of its own.
FUNCTION rain_begin, () -> ()
    .local i32
    ADDRESS seed
    i32.const 0x2545f491    // any number but 0
    i32.store 0
    i32.const 160
    local.set 0
    loop
        SPAWN drop, 0
        local.get 0
        i32.const -1
        i32.add
        local.tee 0
        br_if 0
    end_loop
    SPAWN fade, 0
ENDFUNCTION rain_begin

// rain_guest: starts one at 120 * row + column.
FUNCTION rain_guest, (i32) -> ()
    i32.const guest
    local.get 0
    CALL spawn
ENDFUNCTION rain_guest

// rain_letters, rain_light: where the page finds the 4,080 letters, and how bright each one is.
FUNCTION rain_letters, () -> (i32)
    ADDRESS letters
ENDFUNCTION rain_letters

FUNCTION rain_light, () -> (i32)
    ADDRESS light
ENDFUNCTION rain_light
