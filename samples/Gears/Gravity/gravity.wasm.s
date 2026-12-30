// =============================================================================
// gravity.wasm.s - stars that all pull on each other, computed one pair at a
// time, four at a time, and by many threads together.
//
//   pull on star i = sum over every star j of
//                    mass j * (place j - place i) / (distance^2 + 0.0025)^(3/2)
//
// The 0.0025 keeps two stars that meet from throwing each other out of the
// picture. It also makes a star's pull on itself 0, and not 0 / 0.
//
// Every thread runs an instance of this module, and all instances work in one
// memory, which the page creates. What is in memory belongs to all of them. The
// locals are each thread's own, and this module needs nothing else: it keeps
// nothing on the stack that wasm-ld sets aside in memory, which every instance
// would take for its own.
//
// No function here checks its arguments. A star count above 32,768 reads and
// writes the arrays behind, or traps at the end of the memory.
// =============================================================================

    BSS
    .p2align 6
stars:                  // Ten arrays of 32,768 floats, one after the other, 0x20000 bytes each:
    .skip 0x140000      //   +0x00000 x,       +0x20000 y,  +0x40000 z,  +0x60000 mass
ENDDATA stars           //   +0x80000 pull x,  +0xA0000 y,  +0xC0000 z
                        //   +0xE0000 speed x, +0x100000 y, +0x120000 z
job:                    // What the threads agree on. Each number that several of them write has
    .skip 192           // 64 bytes to itself: two in one cache line would slow each other down.
ENDDATA job             //   +0 which job this is; helpers sleep until it changes   +4 its stars
                        //   +64 the next star that nobody has taken
                        //   +128 the helpers that are still at work
light:                  // 1280 x 720 pixels, four floats each: red, green, blue, unused
    .skip 14745600
ENDDATA light
picture:                // The same pixels, four bytes each: red, green, blue, 255
    .skip 3686400
ENDDATA picture

    RODATA
    .p2align 4
colors:                 // What one star adds to a pixel, for even stars and for odd ones
    .float 0.10, 0.80, 0.62, 0.0
    .float 1.00, 0.46, 0.16, 0.0
ENDDATA colors

// ADDRESS_OF star, array: turns a star's number (a local) into the address of its float in an array.
.macro ADDRESS_OF star, array
    local.get \star
    i32.const 2
    i32.shl
    ADDRESS \array
    i32.add
    local.set \star
.endm

// ADD_PRODUCT type, sum, a, b: adds the product of two locals to a third, for one number (f32) or for
// four (f32x4). The relaxed build has one instruction for both steps of the four. It rounds once
// instead of twice on processors that can, so its last digits may differ from one computer to another.
.macro ADD_PRODUCT type, sum, a, b
.ifdef RELAXED
.ifc \type,f32x4
    local.get \a
    local.get \b
    local.get \sum
    f32x4.relaxed_madd
    local.set \sum
    .exitm
.endif
.endif
    local.get \sum
    local.get \a
    local.get \b
    \type\().mul
    \type\().add
    local.set \sum
.endm

// ADD_PULLS type, load, step: the inner loop, all stars j on star i. One text serves one star j at a
// time (f32, f32.load, 4 bytes) and four (f32x4, v128.load, 16), so both do the same arithmetic.
//   Locals: 2 the end of the stars, 3 star j's address, 4 5 6 the place of star i, 7 8 9 the sums,
//           10 11 12 the way from i to j, 13 its length squared, 14 mass / length^3, 15 the 0.0025.
.macro ADD_PULLS type, load, step
    loop
        local.get 3
        \load 0
        local.get 4
        \type\().sub
        local.set 10
        local.get 3
        \load 0x20000
        local.get 5
        \type\().sub
        local.set 11
        local.get 3
        \load 0x40000
        local.get 6
        \type\().sub
        local.set 12
        local.get 15
        local.set 13
        ADD_PRODUCT \type, 13, 10, 10
        ADD_PRODUCT \type, 13, 11, 11
        ADD_PRODUCT \type, 13, 12, 12
        local.get 3
        \load 0x60000           // the mass of one star, or of four
        local.get 13            // the length of the way, squared,
        local.get 13
        \type\().sqrt           // times the length itself
        \type\().mul
        \type\().div
        local.set 14
        ADD_PRODUCT \type, 7, 10, 14
        ADD_PRODUCT \type, 8, 11, 14
        ADD_PRODUCT \type, 9, 12, 14
        local.get 3
        i32.const \step
        i32.add
        local.tee 3
        local.get 2
        i32.lt_u
        br_if 0
    end_loop
.endm

// void pull_one(int32_t first, int32_t last, int32_t count): the pull of all stars on some of them, one
// pair at a time. This is first gear, there to compare the others with.
//   first, last: the stars to compute, first to last - 1; at least one.
//   count:       all the stars there are.
FUNCTION pull_one, (i32, i32, i32) -> ()
    .local i32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32, f32
    ADDRESS_OF 0, stars
    ADDRESS_OF 1, stars
    ADDRESS_OF 2, stars
    f32.const 0x1.47ae14p-9     // 0.0025, in the form that llvm-mc accepts for any fraction
    local.set 15
    loop
        local.get 0
        f32.load 0
        local.set 4
        local.get 0
        f32.load 0x20000
        local.set 5
        local.get 0
        f32.load 0x40000
        local.set 6
        f32.const 0.0
        local.tee 7
        local.tee 8
        local.set 9
        ADDRESS stars
        local.set 3
        ADD_PULLS f32, f32.load, 4
        local.get 0
        local.get 7
        f32.store 0x80000
        local.get 0
        local.get 8
        f32.store 0xA0000
        local.get 0
        local.get 9
        f32.store 0xC0000
        local.get 0
        i32.const 4
        i32.add
        local.tee 0
        local.get 1
        i32.lt_u
        br_if 0
    end_loop
ENDFUNCTION pull_one

// STORE_SUM lanes, array: adds the four lanes of a local and stores the sum in star i's place in an array.
.macro STORE_SUM lanes, array
    local.get 0
    local.get \lanes
    f32x4.extract_lane 0
    local.get \lanes
    f32x4.extract_lane 1
    f32.add
    local.get \lanes
    f32x4.extract_lane 2
    local.get \lanes
    f32x4.extract_lane 3
    f32.add
    f32.add
    f32.store \array
.endm

// void pull_four(int32_t first, int32_t last, int32_t count): the same with SIMD. One instruction works on
// four stars j, so three registers hold four copies of star i, and three hold four sums each.
//   first, last: the stars to compute, first to last - 1; at least one.
//   count:       all the stars there are; a multiple of 4, or up to three stars more are read.
FUNCTION pull_four, (i32, i32, i32) -> ()
    .local i32, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128
    ADDRESS_OF 0, stars
    ADDRESS_OF 1, stars
    ADDRESS_OF 2, stars
    f32.const 0x1.47ae14p-9
    f32x4.splat
    local.set 15
    loop
        local.get 0
        v128.load32_splat 0
        local.set 4
        local.get 0
        v128.load32_splat 0x20000
        local.set 5
        local.get 0
        v128.load32_splat 0x40000
        local.set 6
        v128.const 0, 0, 0, 0
        local.tee 7
        local.tee 8
        local.set 9
        ADDRESS stars
        local.set 3
        ADD_PULLS f32x4, v128.load, 16
        STORE_SUM 7, 0x80000
        STORE_SUM 8, 0xA0000
        STORE_SUM 9, 0xC0000
        local.get 0
        i32.const 4
        i32.add
        local.tee 0
        local.get 1
        i32.lt_u
        br_if 0
    end_loop
ENDFUNCTION pull_four

// Works on the current job until no star is left. Every thread of the job runs this at the same time.
//
// A thread takes 16 stars whenever it is free. Equal parts for all, cut in advance, would be simpler and
// slower: the cores of one processor differ in speed, other programs use some of them, and every picture
// would wait for the slowest.
LOCAL_FUNCTION share, () -> ()
    .local i32, i32
    ADDRESS job
    i32.load 4
    local.set 1                 // the job's stars
    loop
        ADDRESS job
        i32.const 16
        i32.atomic.rmw.add 64   // in one step, so no star is taken twice
        local.tee 0
        local.get 1
        i32.lt_u
        if
            local.get 0
            local.get 0
            i32.const 16
            i32.add
            local.get 1
            CALL pull_four
            br 1
        end_if
    end_loop
ENDFUNCTION share

// void help(void): the life of a helper thread. It sleeps until there is a job, works on it, and sleeps
// again. It never returns, so it belongs in a worker that has nothing else to do.
//
// Start every helper before the first job. One that comes later would work on a job that does not count it.
//
// To be woken does not mean that there is a new job. pull_all changes the job's number first and wakes the
// sleepers then. When its thread has to wait for a core in between, a helper that was still awake may have
// seen the number, done the job and gone to sleep before the call comes. If it took that call for a new
// job, it would count itself out twice, and pull_all would wait for ever.
FUNCTION help, () -> ()
    .local i32, i32             // the last job it has worked on, and the one that is there now; the first is number 1
    loop
        loop
            ADDRESS job
            local.get 0             // the number of the last job
            i64.const -1            // for as long as it takes
            memory.atomic.wait32 0  // sleeps unless the number has changed
            drop
            ADDRESS job
            i32.atomic.load 0
            local.tee 1
            local.get 0
            i32.eq
            br_if 0                 // the same number still: that call was late, so sleep on
        end_loop
        local.get 1
        local.set 0
        CALL share
        ADDRESS job
        i32.const 1
        i32.atomic.rmw.sub 128  // gives the count before this helper left it
        i32.const 1
        i32.eq
        if                      // the last one wakes the thread that waits in pull_all
            ADDRESS job
            i32.const 1
            memory.atomic.notify 128
            drop
        end_if
        br 0
    end_loop
ENDFUNCTION help

// void pull_all(int32_t count, int32_t helpers): the pull of all stars on all stars, by this thread and its
// helpers together. It returns when the last of them is done, so one job never meets the next.
//
// Call it in a worker. It sleeps, which a browser forbids to the thread that draws the page: there it traps
// with "Atomics.wait cannot be called in this context".
//   count:   all the stars; a multiple of 16.
//   helpers: how many threads are in help(). Fewer than there are, and the job ends too early; more, and
//            it never ends.
FUNCTION pull_all, (i32, i32) -> ()
    ADDRESS job
    local.get 0
    i32.store 4
    ADDRESS job
    i32.const 0
    i32.atomic.store 64
    ADDRESS job
    local.get 1
    i32.atomic.store 128
    ADDRESS job
    i32.const 1
    i32.atomic.rmw.add 0        // a new number is a new job; everything above has to be there by now
    drop
    ADDRESS job
    i32.const -1                // all of them
    memory.atomic.notify 0
    drop
    CALL share
    loop
        ADDRESS job
        i32.atomic.load 128
        local.tee 1
        if                      // somebody is still at work: sleep until that number changes, and look again
            ADDRESS job
            local.get 1
            i64.const -1
            memory.atomic.wait32 128
            drop
            br 1
        end_if
    end_loop
ENDFUNCTION pull_all

// MOVE place, pull, speed: one direction of four stars. The pull changes the speed, and the new speed
// changes the place. In this order the orbits keep their size for thousands of steps.
//   Locals: 0 the stars' address, 2 the length of a step, 3 the new speed.
.macro MOVE place, pull, speed
    local.get 0
    v128.load \speed
    local.set 3
    local.get 0
    v128.load \pull
    local.get 2
    f32x4.mul
    local.get 3
    f32x4.add
    local.set 3
    local.get 0
    local.get 3
    v128.store \speed
    local.get 0
    local.get 0
    v128.load \place
    local.get 3
    local.get 2
    f32x4.mul
    f32x4.add
    v128.store \place
.endm

// void move(int32_t count): one step in time, once the pulls are there.
//   count: all the stars; a multiple of 4.
FUNCTION move, (i32) -> ()
    .local i32, v128, v128
    local.get 0
    local.set 1
    ADDRESS_OF 1, stars         // the end
    ADDRESS stars
    local.set 0
    f32.const 0x1.47ae14p-7     // 0.01
    f32x4.splat
    local.set 2
    loop
        MOVE 0, 0x80000, 0xE0000
        MOVE 0x20000, 0xA0000, 0x100000
        MOVE 0x40000, 0xC0000, 0x120000
        local.get 0
        i32.const 16
        i32.add
        local.tee 0
        local.get 1
        i32.lt_u
        br_if 0
    end_loop
ENDFUNCTION move

// PROJECT x, y, z, middle: where star i is across the picture, or down it, in pixels.
.macro PROJECT x, y, z, middle
    local.get 9
    f32.load 0
    local.get \x
    f32.mul
    local.get 9
    f32.load 0x20000
    local.get \y
    f32.mul
    f32.add
    local.get 9
    f32.load 0x40000
    local.get \z
    f32.mul
    f32.add
    f32.const \middle
    f32.add
.endm

// ADD_LIGHT pixel, across, down: gives one of the four pixels around a star its share of the light.
//   pixel:  its place in bytes from the first of the four.
//   across: locals whose product is the share.
.macro ADD_LIGHT pixel, across, down
    local.get 10
    local.get 10
    v128.load \pixel
    local.get 17
    local.get \across
    local.get \down
    f32.mul
    f32x4.splat
    f32x4.mul
    f32x4.add
    v128.store \pixel
.endm

// PIXEL offset: one pixel of light as four whole numbers, 0 to 255, left on the stack. The light stays, a
// little weaker, for the next picture: that is what draws the trails.
.macro PIXEL offset
    local.get 9
    v128.load \offset
    local.set 17
    local.get 9
    local.get 17
    local.get 18                // what is left of the light
    f32x4.mul
    v128.store \offset
    local.get 17
    local.get 19                // the dark between the stars
    f32x4.add
    local.get 17
    local.get 20                // 1: light / (light + 1) is close to light when there is little, and
    f32x4.add                   // never reaches 1 however much there is
    f32x4.div
    local.get 21                // 255
    f32x4.mul
    i32x4.trunc_sat_f32x4_u
.endm

// void draw(int32_t count, float brightness, float right_x, float right_y, float right_z, float down_x,
// float down_y, float down_z): the picture of the stars as they are now.
//   count:      all the stars.
//   brightness: how much light a star gives; less for many stars, or their middle is one white spot.
//   right, down: where a step to the right and a step down in the picture point to in space, times the
//               pixels that one unit of space gets.
FUNCTION draw, (i32, f32, f32, f32, f32, f32, f32, f32) -> ()
    .local i32, i32, i32, f32, f32, f32, f32, f32, f32, v128, v128, v128, v128, v128
    // 8 the end, 9 a star's address and later a pixel's, 10 the address of the star's first pixel
    // 11 across, 12 down, 13 14 how far the star is from that pixel, 15 16 how near, 17 a light
    ADDRESS stars
    local.set 9
    local.get 0
    local.set 8
    ADDRESS_OF 8, stars
    loop
        block
            PROJECT 2, 3, 4, 640.0
            local.tee 11
            f32.floor
            local.tee 13
            i32.trunc_sat_f32_s
            local.tee 0
            i32.const 1279
            i32.ge_u                    // unsigned, so that a place left of the picture is a huge number
            br_if 0
            PROJECT 5, 6, 7, 360.0
            local.tee 12
            f32.floor
            local.tee 14
            i32.trunc_sat_f32_s
            local.tee 10
            i32.const 719
            i32.ge_u
            br_if 0
            local.get 10
            i32.const 1280
            i32.mul
            local.get 0
            i32.add
            i32.const 4
            i32.shl
            ADDRESS light
            i32.add
            local.set 10
            local.get 11
            local.get 13
            f32.sub
            local.set 13
            local.get 12
            local.get 14
            f32.sub
            local.set 14
            f32.const 1.0
            local.get 13
            f32.sub
            local.set 15
            f32.const 1.0
            local.get 14
            f32.sub
            local.set 16
            local.get 9
            i32.const 2
            i32.shl
            i32.const 16
            i32.and                     // 16 for an odd star, whose address ends in 4 or 12
            ADDRESS colors
            i32.add
            v128.load 0
            local.get 1
            f32x4.splat
            f32x4.mul
            local.set 17
            ADD_LIGHT 0, 15, 16
            ADD_LIGHT 16, 13, 16
            ADD_LIGHT 20480, 15, 14     // the row below: 1280 pixels of 16 bytes on
            ADD_LIGHT 20496, 13, 14
        end_block
        local.get 9
        i32.const 4
        i32.add
        local.tee 9
        local.get 8
        i32.lt_u
        br_if 0
    end_loop

    v128.const 0x1.70a3d8p-1, 0x1.70a3d8p-1, 0x1.70a3d8p-1, 0.0     // 0.72
    local.set 18
    v128.const 0x1.89374cp-7, 0x1.26e978p-5, 0x1.26e978p-5, 0.0     // 0.012, 0.036, 0.036
    local.set 19
    v128.const 1.0, 1.0, 1.0, 1.0
    local.set 20
    v128.const 255.0, 255.0, 255.0, 0.0
    local.set 21
    ADDRESS light
    local.set 9
    ADDRESS picture
    local.tee 10
    i32.const 3686400
    i32.add
    local.set 8
    loop                                // four pixels at a time, sixteen floats to sixteen bytes
        local.get 10
        PIXEL 0
        PIXEL 16
        i16x8.narrow_i32x4_u
        PIXEL 32
        PIXEL 48
        i16x8.narrow_i32x4_u
        i8x16.narrow_i16x8_u
        v128.const 0xFF000000, 0xFF000000, 0xFF000000, 0xFF000000
        v128.or
        v128.store 0
        local.get 9
        i32.const 64
        i32.add
        local.set 9
        local.get 10
        i32.const 16
        i32.add
        local.tee 10
        local.get 8
        i32.lt_u
        br_if 0
    end_loop
ENDFUNCTION draw

// float *stars_address(void): where the ten arrays begin. The page puts the stars there, and lets the
// graphics chip read the first four arrays and write the next three.
FUNCTION stars_address, () -> (i32)
    ADDRESS stars
ENDFUNCTION stars_address

// uint8_t *picture_address(void): where draw leaves its 1280 x 720 pixels.
FUNCTION picture_address, () -> (i32)
    ADDRESS picture
ENDFUNCTION picture_address
