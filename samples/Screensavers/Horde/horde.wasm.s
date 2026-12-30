// =============================================================================
// horde.wasm.s - up to 1,048,576 bodies that run, push, climb and fly.
//
// No body knows another one. They meet in a grid of 1024 x 1024 cells of one
// square meter: first every body counts itself into its cell, then the grid works
// out for each cell how high the pile is and which way it pushes, and then every
// body looks at the cell it stands in and at the next one on its way. That is
// why a million of them cost only fifty times as much as twenty thousand.
//
// A pile is not a thing here. Where more than three bodies share a square
// meter, the next ones stand on top, 27 centimeters higher each. A body can
// climb 1.35 meters at once. The rest follows: they run against the wall, those
// behind climb onto those in front, a ramp grows, and one day it is as high as
// the wall.
//
// Lengths are meters, and times are seconds. x runs along the wall and starts
// over after 1024 meters, z leads away from it, and y is up.
// =============================================================================

    .include "words.inc"
    .include "crew.inc"

// The jobs that the threads do together. The numbers stand in `part` as well.
//   0 count   every body adds itself to its cell
//   1 press   each cell: how high is the pile, and which way does it push
//   2 march   every body moves, and is listed when the camera sees it

    BSS
    .p2align 6
field:                  // What all threads have to know. begin and the page write it.
    .skip 512
ENDDATA field           //   +0 how many bodies   +4 the bodies   +8 the grid, 16 bytes a cell   +12 the counters, 2 bytes
                        //   +16 the ground's height, a float a cell   +20 the dangers, a byte a cell   +24 which step
                        //   +28 a drift along the wall for each meter of it, floats   +32 the three lists, one address each
                        //   +44 the threads' own lists   +48 how many are in the city, behind the wall
                        //   +64 the camera, x y z   +80 its right   +96 its up   +112 its way ahead
                        //   +128 how wide and +132 how high it sees, for each meter ahead   +136 and +140 the distances,
                        //        squared, up to which a body is drawn in full and in part
                        //   +144 the length of a step   +148 how fast they are   +152 the wall's outer face   +156 how high one
                        //        has to stand to reach its edge   +160 how hard they push each other: with 2, piles
                        //        get steep, and with 9 they flow apart
                        //   +164 the map of piles for the graphics chip, 2 bytes a cell: 16ths of the bodies in it,
                        //        and 6ths of a meter   +168 the wall's height   +172 how far away, squared, one is
                        //        still listed
                        //   +192 +256 +320 how many entries each list has, 64 bytes apart
                        //   +384 the blasts: eight with x, z, push and lift

// A body has eight numbers, in eight arrays of 0x400000 bytes: +0 x, +0x400000 z, +0x800000 y, +0xC00000 speed along x,
// +0x1000000 along z, +0x1400000 along y, +0x1800000 where it is in its stride, and +0x1C00000 what it is, a whole number:
//   bits 0 to 15    chance that it was given: its looks, its speed, how high it stands in a pile
//   bits 16 to 19   0 runs, 1 flies, 2 lies there, 4 burns and runs
//   bits 20 to 31   how many steps that lasts

// PLACE out, x, z: the numbers of the cells in which four bodies are, from their places.
.macro PLACE out, x, z
    local.get \z
    i32x4.trunc_sat_f32x4_s
    v128.const 0, 0, 0, 0
    i32x4.max_s
    v128.const 1023, 1023, 1023, 1023
    i32x4.min_s
    i32.const 10
    i32x4.shl
    local.get \x
    f32x4.floor
    i32x4.trunc_sat_f32x4_s
    v128.const 1023, 1023, 1023, 1023
    v128.and
    v128.or
    local.set \out
.endm

// void count(int32_t part): 1024 bodies add themselves to their cells. Two threads may do that to one cell at the same
// time, so the addition is one step that nobody can interrupt. Bodies in the air do not count.
LOCAL_FUNCTION count, (i32) -> ()
    .local i32, i32, v128, v128
    // 1 the body's address, 2 its end, 3 the cells of four, 4 which of them count
    ADDRESS field
    i32.load 4
    local.get 0
    i32.const 12
    i32.shl
    i32.add
    local.tee 1
    i32.const 4096
    i32.add
    local.set 2
    loop
        local.get 1
        v128.load 0
        local.set 3
        local.get 1
        v128.load 0x400000
        local.set 4
        PLACE 3, 3, 4
        local.get 1
        v128.load 0x1C00000
        v128.const 0xF0000, 0xF0000, 0xF0000, 0xF0000
        v128.and
        v128.const 0x10000, 0x10000, 0x10000, 0x10000
        i32x4.ne
        v128.const 1, 1, 1, 1
        v128.and
        local.set 4
        .irp lane, 0, 1, 2, 3
        ADDRESS field
        i32.load 12
        local.get 3
        i32x4.extract_lane \lane
        i32.const 1
        i32.shl
        i32.add
        local.get 4
        i32x4.extract_lane \lane
        i32.atomic.rmw16.add_u 0
        drop
        .endr
        local.get 1
        i32.const 16
        i32.add
        local.tee 1
        local.get 2
        i32.lt_u
        br_if 0
    end_loop
ENDFUNCTION count

// PRESS: the body of `press`. here points at a counter, one row above and one to the left of the four cells in work.
// The nine counters around a cell give its fullness, smoothed, and how it rises to each side.
.macro PRESS row=0, here=1, out=2, end=3, ground=4, danger=5, drift=6, map=7, left=8, mid=9, right=10, over=11, under=12, full=13, gx=14, gz=15, high=16, a=17, b=18, c=19, d=20, near=21, t=22, u=23
    ADDRESS field
    i32.load 12
    local.get \row
    i32.const 11
    i32.shl
    i32.add
    i32.const 2050
    i32.sub
    local.tee \here
    i32.const 2048
    i32.add
    local.set \end
    ADDRESS field
    i32.load 8
    local.get \row
    i32.const 14
    i32.shl
    i32.add
    local.set \out
    ADDRESS field
    i32.load 16
    local.get \row
    i32.const 12
    i32.shl
    i32.add
    local.set \ground
    ADDRESS field
    i32.load 20
    local.get \row
    i32.const 10
    i32.shl
    i32.add
    local.set \danger
    ADDRESS field
    i32.load 28
    local.set \drift
    ADDRESS field
    i32.load 164
    local.get \row
    i32.const 11
    i32.shl
    i32.add
    local.set \map
    // The drift along the wall is strong at its foot and gone after 110 meters.
    f32.const 1.0
    local.get \row
    f32.convert_i32_s
    ADDRESS field
    f32.load 152
    f32.sub
    f32.const 0x1.29e412p-7                     // 1 / 110
    f32.mul
    f32.sub
    f32.const 0.0
    f32.max
    f32.const 1.0
    f32.min
    f32x4.splat
    local.set \near
    loop
        local.get \here
        i32x4.load16x4_u 2048
        i32.const 1
        i32x4.shl
        local.get \here
        i32x4.load16x4_u 0
        local.tee \over
        i32x4.add
        local.get \here
        i32x4.load16x4_u 4096
        local.tee \under
        i32x4.add
        local.set \left
        local.get \here
        i32x4.load16x4_u 2
        local.tee \t
        local.get \here
        i32x4.load16x4_u 4098
        local.tee \u
        i32x4.add
        local.get \here
        i32x4.load16x4_u 2050
        i32.const 1
        i32x4.shl
        i32x4.add
        local.set \mid
        local.get \over
        local.get \t
        i32.const 1
        i32x4.shl
        i32x4.add
        local.set \over
        local.get \under
        local.get \u
        i32.const 1
        i32x4.shl
        i32x4.add
        local.set \under
        local.get \here
        i32x4.load16x4_u 4
        local.set \t
        local.get \here
        i32x4.load16x4_u 4100
        local.set \u
        local.get \here
        i32x4.load16x4_u 2052
        i32.const 1
        i32x4.shl
        local.get \t
        i32x4.add
        local.get \u
        i32x4.add
        local.set \right
        LET \over, \over, i32x4.add, \t
        LET \under, \under, i32x4.add, \u
        // Bodies in a square meter, the neighbors counted by a half and a quarter.
        local.get \left
        local.get \right
        i32x4.add
        local.get \mid
        i32.const 1
        i32x4.shl
        i32x4.add
        f32x4.convert_i32x4_s
        v128.const 0.0625, 0.0625, 0.0625, 0.0625
        f32x4.mul
        local.set \full
        // Nobody likes to be pushed, and few mind each other: the push begins at two in a square meter.
        local.get \full
        v128.const 2.0, 2.0, 2.0, 2.0
        f32x4.sub
        v128.const 0.5, 0.5, 0.5, 0.5
        f32x4.mul
        v128.const 0.0, 0.0, 0.0, 0.0
        f32x4.max
        v128.const 1.5, 1.5, 1.5, 1.5
        f32x4.min
        v128.const 0.125, 0.125, 0.125, 0.125
        f32x4.mul
        local.set \t
        local.get \left
        local.get \right
        i32x4.sub
        f32x4.convert_i32x4_s
        local.get \t
        f32x4.mul
        local.get \drift
        v128.load 0
        local.get \near
        f32x4.mul
        f32x4.add
        local.set \gx
        local.get \over
        local.get \under
        i32x4.sub
        f32x4.convert_i32x4_s
        local.get \t
        f32x4.mul
        local.set \gz
        // The ground, and on it the pile: whoever is one too many stands higher.
        local.get \full
        v128.const 0x1.99999ap+1, 0x1.99999ap+1, 0x1.99999ap+1, 0x1.99999ap+1       // 3.2
        f32x4.sub
        v128.const 0.0, 0.0, 0.0, 0.0
        f32x4.max
        v128.const 0x1.147ae2p-2, 0x1.147ae2p-2, 0x1.147ae2p-2, 0x1.147ae2p-2       // 0.27
        f32x4.mul
        local.get \ground
        v128.load 0
        f32x4.add
        local.set \high
        // The same for the graphics chip, which wants to know what is dark and what casts a shadow.
        local.get \map
        local.get \full
        v128.const 16.0, 16.0, 16.0, 16.0
        f32x4.mul
        i32x4.trunc_sat_f32x4_u
        v128.const 255, 255, 255, 255
        i32x4.min_s
        local.get \high
        v128.const 6.0, 6.0, 6.0, 6.0
        f32x4.mul
        i32x4.trunc_sat_f32x4_u
        v128.const 255, 255, 255, 255
        i32x4.min_s
        i32.const 8
        i32x4.shl
        v128.or
        local.tee \t
        local.get \t
        i16x8.narrow_i32x4_u
        v128.store64_lane 0, 0
        LETC \map, \map, i32.add, i32, 8
        // In one number: 256 times the fullness, the danger in four bits above it, and in the last twelve bits 8 times the
        // number of bodies on the emptiest side of the cell, which tells how deep one can look into the pile from there.
        local.get \full
        v128.const 256.0, 256.0, 256.0, 256.0
        f32x4.mul
        i32x4.trunc_sat_f32x4_s
        local.get \danger
        v128.load32_zero 0
        i16x8.extend_low_i8x16_u
        i32x4.extend_low_i16x8_u
        i32.const 16
        i32x4.shl
        v128.or
        local.get \left
        local.get \right
        i32x4.min_u
        local.get \over
        i32x4.min_u
        local.get \under
        i32x4.min_u
        i32.const 1
        i32x4.shl                               // each side has been counted four times
        v128.const 4095, 4095, 4095, 4095
        i32x4.min_u
        i32.const 20
        i32x4.shl
        v128.or
        local.set \t
        FLIP \high, \gx, \gz, \t, \a, \b, \c, \d
        STORE v128.store, \out, 0, \high
        STORE v128.store, \out, 16, \gx
        STORE v128.store, \out, 32, \gz
        STORE v128.store, \out, 48, \t
        LETC \out, \out, i32.add, i32, 64
        LETC \ground, \ground, i32.add, i32, 16
        LETC \drift, \drift, i32.add, i32, 16
        LETC \danger, \danger, i32.add, i32, 4
        local.get \here
        i32.const 8
        i32.add
        local.tee \here
        local.get \end
        i32.lt_u
        br_if 0
    end_loop
.endm

// void press(int32_t row): one row of the grid, 1024 cells. Each gets four numbers of four bytes: the height of the pile's
// top, the push along x and along z, and the fullness with the danger and the emptiest side.
LOCAL_FUNCTION press, (i32) -> ()
    .local i32, i32, i32, i32, i32, i32, i32, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128
    PRESS
ENDFUNCTION press

// LASTS from, spread: what a body does now, for a random number of steps. The kind of it is on the stack as a number for
// bits 16 to 19, and the body's chance stays.
.macro LASTS body, what, seed, from, spread
    local.get \what
    i32.const 0xFFFF
    i32.and
    i32.or
    RANDOM \seed
    f32.const \spread
    f32.mul
    f32.const \from
    f32.add
    i32.trunc_sat_f32_u
    i32.const 20
    i32.shl
    i32.or
    local.set \what
    STORE i32.store, \body, 0x1C00000, \what
.endm

// FATE: the body of `fate`.
.macro FATE body=0, danger=1, what=2, seed=3, blast=4, dx=5, dz=6, far=7, force=8
    LOAD \what, i32.load, \body, 0x1C00000
    ADDRESS field
    i32.load 24
    i32.const 0x9E3779B1
    i32.mul
    local.get \body
    i32.const 0x85EBCA6B
    i32.mul
    i32.xor
    i32.const 1
    i32.or
    local.set \seed
    local.get \danger
    i32.const 3
    i32.ge_u
    if                                          // a blast: away from its middle, and up
        local.get \danger
        i32.const 3
        i32.sub
        i32.const 7
        i32.and
        i32.const 4
        i32.shl
        ADDRESS field+384
        i32.add
        local.set \blast
        local.get \body
        f32.load 0
        local.get \blast
        f32.load 0
        f32.sub
        local.tee \dx
        local.get \dx
        f32.const 0x1p-10
        f32.mul
        f32.nearest
        f32.const 1024.0
        f32.mul
        f32.sub                                 // the shorter way around
        local.set \dx
        local.get \body
        f32.load 0x400000
        local.get \blast
        f32.load 4
        f32.sub
        local.set \dz
        local.get \dx
        local.get \dx
        f32.mul
        local.get \dz
        local.get \dz
        f32.mul
        f32.add
        f32.sqrt
        f32.const 0.5
        f32.add
        local.set \far
        // The force gets less with the distance, and nobody flies like the next one.
        f32.const 1.0
        local.get \far
        f32.const 0x1.99999ap-4
        f32.mul
        f32.const 1.0
        f32.add
        f32.div
        RANDOM \seed
        f32.const 0.5
        f32.add
        f32.mul
        local.set \force
        local.get \body
        local.get \dx
        local.get \far
        f32.div
        local.get \blast
        f32.load 8
        f32.mul
        local.get \force
        f32.mul
        f32.store 0xC00000
        local.get \body
        local.get \dz
        local.get \far
        f32.div
        local.get \blast
        f32.load 8
        f32.mul
        local.get \force
        f32.mul
        f32.store 0x1000000
        local.get \body
        local.get \blast
        f32.load 12
        local.get \force
        f32.mul
        f32.store 0x1400000
        local.get \body
        local.get \what
        i32.const 0xFFFF
        i32.and
        i32.const 0x10000
        i32.or
        i32.store 0x1C00000
        return
    end_if
    block                                       // out of here: back to the far end of the plain
        local.get \body
        f32.load 0x400000
        f32.const 6.0
        f32.lt
        br_if 0                                 // it has run through the whole city
        local.get \what
        i32.const 0x20000
        i32.and
        if                                      // it lies there
            local.get \what
            i32.const 0xFFFFF
            i32.gt_u
            if
                return                          // and not long enough yet
            end_if
            local.get \what
            i32.const 0xFFFF
            i32.and
            i32.const 43690
            i32.ge_u
            br_if 1
            local.get \body                     // two of three get up where they are
            local.get \what
            i32.const 0xFFFF
            i32.and
            i32.store 0x1C00000
            return
        end_if
        local.get \what
        i32.const 0x40000
        i32.and
        if                                      // it burns
            local.get \what
            i32.const 0xFFFFF
            i32.le_u
            if
                i32.const 0x20000
                LASTS \body, \what, \seed, 700.0, 900.0
            end_if
            return
        end_if
        local.get \danger
        i32.const 1
        i32.eq
        if                                      // bullets: one in twelve is hit in a step
            RANDOM \seed
            f32.const 0x1.555556p-4
            f32.lt
            if
                i32.const 0x20000
                LASTS \body, \what, \seed, 500.0, 900.0
            end_if
            return
        end_if
        local.get \danger
        if                                      // fire: it goes on running, and burns
            i32.const 0x40000
            LASTS \body, \what, \seed, 160.0, 200.0
        end_if
        return
    end_block
    local.get \body
    RANDOM \seed
    f32.const 1023.0
    f32.mul
    f32.store 0
    local.get \body
    RANDOM \seed
    f32.const 26.0
    f32.mul
    f32.const 992.0
    f32.add
    f32.store 0x400000
    local.get \body
    f32.const 0.0
    f32.store 0x800000
    local.get \body
    f32.const 0.0
    f32.store 0x1400000
    local.get \body                             // with new looks
    RANDOM \seed
    f32.const 65535.0
    f32.mul
    i32.trunc_sat_f32_u
    i32.store 0x1C00000
.endm

// void fate(int32_t body, int32_t danger): the rare things, for one body at a time. It is hit, it burns, it is thrown, it
// gets up again, or it has run through the whole city and comes back from the far end of the plain.
//   body:   the address of its x.
//   danger: what its cell says: 0 nothing, 1 bullets, 2 fire, 3 to 10 one of the eight blasts.
LOCAL_FUNCTION fate, (i32, i32) -> ()
    .local i32, i32, i32, f32, f32, f32, f32
    FATE
ENDFUNCTION fate

// SWEEP: the first half of `march`: what moves the bodies. Four are in work at the same time.
//   x z y vx vz vy stride what   the bodies' own numbers
//   high px pz full              what their cells say
//   run fly lie                  masks: who runs, flies or lies there
.macro SWEEP body, x, z, y, vx, vz, vy, stride, what, high, px, pz, full, run, fly, lie, rank, goal, wx, wz, speed, dt, a, b, c, d, index
    PLACE \index, \x, \z
    .irp lane, 0, 1, 2, 3
    ADDRESS field
    i32.load 8
    local.get \index
    i32x4.extract_lane \lane
    i32.const 4
    i32.shl
    i32.add
    v128.load 0
    .endr
    local.set \full
    local.set \pz
    local.set \px
    local.set \high
    FLIP \high, \px, \pz, \full, \a, \b, \c, \d
    local.get \what
    v128.const 0xF0000, 0xF0000, 0xF0000, 0xF0000
    v128.and
    local.tee \a
    v128.const 0x10000, 0x10000, 0x10000, 0x10000
    i32x4.eq
    local.set \fly
    local.get \a
    v128.const 0x20000, 0x20000, 0x20000, 0x20000
    i32x4.eq
    local.set \lie
    local.get \fly
    local.get \lie
    v128.or
    v128.not
    local.set \run
    // What chance gave it, from 0 to 1.
    local.get \what
    v128.const 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF
    v128.and
    f32x4.convert_i32x4_s
    v128.const 0x1p-16, 0x1p-16, 0x1p-16, 0x1p-16
    f32x4.mul
    local.set \rank
    local.get \full
    v128.const 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF
    v128.and
    f32x4.convert_i32x4_s
    v128.const 0x1p-8, 0x1p-8, 0x1p-8, 0x1p-8
    f32x4.mul
    v128.const 0x1.99999ap+1, 0x1.99999ap+1, 0x1.99999ap+1, 0x1.99999ap+1
    f32x4.sub
    v128.const 0.0, 0.0, 0.0, 0.0
    f32x4.max
    v128.const 0x1.147ae2p-2, 0x1.147ae2p-2, 0x1.147ae2p-2, 0x1.147ae2p-2
    f32x4.mul
    // Its place in a pile, from 0 at the bottom to 1 on top. Everybody works their way up, for half a minute, and then the
    // others swallow them, and they begin again. So the wall is not only for a few: whoever is on top beside it goes over.
    v128.const 1.0, 1.0, 1.0, 1.0
    local.get \rank
    ADDRESS field
    i32.load 24
    f32.convert_i32_u
    f32.const 0x1.0624dep-11                    // 1 / 2000 of the way in a step
    f32.mul
    f32x4.splat
    f32x4.add
    local.tee \d
    local.get \d
    f32x4.floor
    f32x4.sub
    f32x4.sub
    f32x4.mul
    local.set \goal
    local.get \high
    local.get \goal
    f32x4.sub
    local.set \goal                             // the height at which it stands
    // Whoever is at the wall and reaches its edge with the hands climbs up to it, whatever the pile does.
    local.get \goal
    ADDRESS field
    v128.load32_splat 168
    f32x4.max
    local.get \goal
    local.get \y
    ADDRESS field
    v128.load32_splat 156
    f32x4.gt
    local.get \z
    ADDRESS field
    v128.load32_splat 152
    v128.const 1.5, 1.5, 1.5, 1.5
    f32x4.add
    f32x4.lt
    v128.and
    local.get \z
    ADDRESS field
    v128.load32_splat 152
    f32x4.ge
    v128.and
    v128.bitselect
    local.set \goal

    // Where it wants to go: to the wall, a little to one side or the other, each at its own speed.
    ADDRESS field
    v128.load32_splat 148
    local.get \rank
    v128.const 0x1.4p+1, 0x1.4p+1, 0x1.4p+1, 0x1.4p+1       // 2.5
    f32x4.mul
    v128.const 0x1.8p+1, 0x1.8p+1, 0x1.8p+1, 0x1.8p+1       // 3.0
    f32x4.add
    f32x4.mul
    local.set \speed
    local.get \stride                           // a slow wave: 4 t (1 - |t|) looks enough like a sine
    v128.const 0x1.99999ap-4, 0x1.99999ap-4, 0x1.99999ap-4, 0x1.99999ap-4
    f32x4.mul
    local.get \rank
    v128.const 37.0, 37.0, 37.0, 37.0
    f32x4.mul
    f32x4.add
    local.tee \a
    local.get \a
    f32x4.nearest
    f32x4.sub
    v128.const 2.0, 2.0, 2.0, 2.0
    f32x4.mul
    local.tee \a
    v128.const 1.0, 1.0, 1.0, 1.0
    local.get \a
    f32x4.abs
    f32x4.sub
    f32x4.mul
    v128.const 0x1.99999ap+0, 0x1.99999ap+0, 0x1.99999ap+0, 0x1.99999ap+0
    f32x4.mul
    local.get \speed
    f32x4.mul
    local.set \wx
    local.get \speed
    f32x4.neg
    local.set \wz
    // The next cell on the way: how much higher is it?
    local.get \x
    local.get \wx
    v128.const 0x1.99999ap-3, 0x1.99999ap-3, 0x1.99999ap-3, 0x1.99999ap-3
    f32x4.mul
    f32x4.add
    local.set \a
    local.get \z
    v128.const 0x1.ccccccp-1, 0x1.ccccccp-1, 0x1.ccccccp-1, 0x1.ccccccp-1
    f32x4.sub
    local.set \b
    PLACE \index, \a, \b
    v128.const 0, 0, 0, 0
    local.set \a
    .irp lane, 0, 1, 2, 3
    ADDRESS field
    i32.load 8
    local.get \index
    i32x4.extract_lane \lane
    i32.const 4
    i32.shl
    i32.add
    local.get \a
    v128.load32_lane 0, \lane
    local.set \a
    .endr
    local.get \a
    local.get \y
    f32x4.sub
    v128.const 0.0, 0.0, 0.0, 0.0
    f32x4.max
    local.set \a
    // Uphill it gets slower. More than 1.35 meters are too much: then it tries beside.
    v128.const 1.0, 1.0, 1.0, 1.0
    local.get \a
    v128.const 1.5, 1.5, 1.5, 1.5
    f32x4.mul
    v128.const 1.0, 1.0, 1.0, 1.0
    f32x4.add
    f32x4.div
    local.set \b
    local.get \a
    v128.const 0x1.59999ap+0, 0x1.59999ap+0, 0x1.59999ap+0, 0x1.59999ap+0
    f32x4.gt
    local.set \c
    local.get \wx
    v128.const 0x1.8p+0, 0x1.8p+0, 0x1.8p+0, 0x1.8p+0
    f32x4.mul
    local.get \wx
    local.get \b
    f32x4.mul
    local.get \c
    v128.bitselect
    local.set \wx
    v128.const 0.25, 0.25, 0.25, 0.25
    local.get \wz
    local.get \b
    f32x4.mul
    local.get \c
    v128.bitselect
    local.set \wz
    // Its speed follows its will, and the others push.
    local.get \wx
    local.get \vx
    f32x4.sub
    v128.const 3.0, 3.0, 3.0, 3.0
    f32x4.mul
    local.get \px
    ADDRESS field
    v128.load32_splat 160
    f32x4.mul
    f32x4.add
    local.get \dt
    f32x4.mul
    local.get \run
    v128.and
    local.get \vx
    f32x4.add
    local.set \vx
    local.get \wz
    local.get \vz
    f32x4.sub
    v128.const 3.0, 3.0, 3.0, 3.0
    f32x4.mul
    local.get \pz
    ADDRESS field
    v128.load32_splat 160
    f32x4.mul
    f32x4.add
    local.get \dt
    f32x4.mul
    local.get \run
    v128.and
    local.get \vz
    f32x4.add
    local.set \vz
    // Who lies there stays there.
    LET \vx, \vx, v128.andnot, \lie
    LET \vz, \vz, v128.andnot, \lie
    local.get \x
    local.get \vx
    local.get \dt
    f32x4.mul
    f32x4.add
    local.tee \x
    local.get \x
    v128.const 0x1p-10, 0x1p-10, 0x1p-10, 0x1p-10
    f32x4.mul
    f32x4.floor
    v128.const 1024.0, 1024.0, 1024.0, 1024.0
    f32x4.mul
    f32x4.sub                                   // along the wall the world starts over
    local.set \x
    // Who is before the wall and not as high as it stays before it, also when others push or a blast throws.
    ADDRESS field
    v128.load32_splat 152
    v128.const 1.0, 1.0, 1.0, 1.0
    local.get \z
    ADDRESS field
    v128.load32_splat 152
    f32x4.ge
    local.get \y
    v128.const 0.25, 0.25, 0.25, 0.25
    f32x4.add
    ADDRESS field
    v128.load32_splat 168
    f32x4.lt
    v128.and
    v128.bitselect
    local.get \z
    local.get \vz
    local.get \dt
    f32x4.mul
    f32x4.add
    f32x4.max
    v128.const 1022.0, 1022.0, 1022.0, 1022.0
    f32x4.min
    local.set \z
    // Up and down: below its height a body climbs, 2.6 meters a second at most; above it, it falls.
    local.get \vy
    local.get \dt
    v128.const 0x1.39999ap+3, 0x1.39999ap+3, 0x1.39999ap+3, 0x1.39999ap+3    // 9.8
    f32x4.mul
    f32x4.sub
    local.set \vy
    local.get \y
    local.get \vy
    local.get \dt
    f32x4.mul
    f32x4.add
    local.set \a                                // where it would fall to
    local.get \a
    local.get \goal
    f32x4.lt
    local.set \b                                // that is into the ground
    local.get \y
    local.get \dt
    v128.const 0x1.4cccccp+1, 0x1.4cccccp+1, 0x1.4cccccp+1, 0x1.4cccccp+1
    f32x4.mul
    f32x4.add
    local.get \goal
    f32x4.min
    local.get \y
    local.get \goal
    f32x4.min
    f32x4.max
    local.get \a
    local.get \b
    v128.bitselect
    local.set \y
    LET \vy, \vy, v128.andnot, \b
    // A flight ends on the ground: it stays there for a while.
    local.get \fly
    local.get \b
    v128.and
    local.tee \c
    v128.any_true
    if
        local.get \what
        v128.const 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF
        v128.and
        local.tee \d
        i32.const 20
        i32x4.shl
        v128.const 0x7FF00000, 0x7FF00000, 0x7FF00000, 0x7FF00000
        v128.and
        v128.const 0x04020000, 0x04020000, 0x04020000, 0x04020000
        v128.or
        local.get \d
        v128.or
        local.get \what
        local.get \c
        v128.bitselect
        local.set \what
    end_if
    // What lasts for some steps gets shorter by one.
    local.get \what
    local.get \what
    v128.const 0xFFFFF, 0xFFFFF, 0xFFFFF, 0xFFFFF
    i32x4.gt_u
    v128.const 0x100000, 0x100000, 0x100000, 0x100000
    v128.and
    i32x4.sub
    local.set \what
    // The stride goes with the way that it makes, and tumbles in flight.
    local.get \vx
    local.get \vx
    f32x4.mul
    local.get \vz
    local.get \vz
    f32x4.mul
    f32x4.add
    f32x4.sqrt
    local.tee \speed
    v128.const 0x1.99999ap-2, 0x1.99999ap-2, 0x1.99999ap-2, 0x1.99999ap-2       // 0.4 strides a meter
    f32x4.mul
    v128.const 0x1.333334p-2, 0x1.333334p-2, 0x1.333334p-2, 0x1.333334p-2   // and 0.3 a second on the spot
    f32x4.add
    local.get \dt
    f32x4.mul
    local.get \lie
    v128.andnot
    local.get \stride
    f32x4.add
    local.set \stride
.endm

// ENLIST: the second half of `march`: four bodies before the camera. Each that it sees goes into one of the thread's three
// lists: near ones are drawn in full, those farther away in part, and the rest as pictures. An entry has 20 bytes: its
// place as seen from the camera, then the direction (two bytes), the stride and what it does, and then its looks.
.macro ENLIST x, z, y, vx, vz, stride, what, high, goal, speed, a, b, c, d, e, f, seen, bits, lod, near, mid, far
    // Which lanes: ahead of the camera, and inside what it sees on each side.
    local.get \x
    ADDRESS field
    v128.load32_splat 64
    f32x4.sub
    local.tee \a
    local.get \a
    v128.const 0x1p-10, 0x1p-10, 0x1p-10, 0x1p-10
    f32x4.mul
    f32x4.nearest
    v128.const 1024.0, 1024.0, 1024.0, 1024.0
    f32x4.mul
    f32x4.sub
    local.set \a
    local.get \y
    ADDRESS field
    v128.load32_splat 68
    f32x4.sub
    local.set \b
    local.get \z
    ADDRESS field
    v128.load32_splat 72
    f32x4.sub
    local.set \c
    ALONG \d, 112, \a, \b, \c
    ALONG \e, 80, \a, \b, \c
    ALONG \f, 96, \a, \b, \c
    local.get \e
    f32x4.abs
    local.get \d
    ADDRESS field
    v128.load32_splat 128
    f32x4.mul
    v128.const 2.0, 2.0, 2.0, 2.0
    f32x4.add
    f32x4.lt
    local.get \f
    f32x4.abs
    local.get \d
    ADDRESS field
    v128.load32_splat 132
    f32x4.mul
    v128.const 0x1.4p+1, 0x1.4p+1, 0x1.4p+1, 0x1.4p+1
    f32x4.add
    f32x4.lt
    v128.and
    local.get \d
    v128.const -1.0, -1.0, -1.0, -1.0
    f32x4.gt
    v128.and
    // Deep inside a pile nobody can see it: more than 1.75 meters below the pile's lowest side.
    local.get \high
    local.get \y
    f32x4.sub
    v128.const 1.75, 1.75, 1.75, 1.75
    f32x4.lt
    v128.and
    // Neither can it be seen behind the wall. How high does the line from the camera to its head pass over the wall's middle?
    // t is the wall's place on that line: between 0 and 1 the wall stands between the two.
    ADDRESS field
    v128.load32_splat 152
    v128.const 4.0, 4.0, 4.0, 4.0
    f32x4.sub
    ADDRESS field
    v128.load32_splat 72
    f32x4.sub
    local.get \c
    f32x4.div
    local.set \seen                            // t
    local.get \b
    v128.const 0x1.e66666p+0, 0x1.e66666p+0, 0x1.e66666p+0, 0x1.e66666p+0       // 1.9: the head, and a hand above it
    f32x4.add
    local.get \seen
    f32x4.mul
    ADDRESS field
    v128.load32_splat 68
    f32x4.add
    ADDRESS field
    v128.load32_splat 168
    f32x4.gt
    local.get \seen
    v128.const 0.0, 0.0, 0.0, 0.0
    f32x4.le
    v128.or
    local.get \seen
    v128.const 1.0, 1.0, 1.0, 1.0
    f32x4.ge
    v128.or
    v128.and
    local.tee \seen
    i32x4.bitmask
    local.tee \bits
    if
        local.get \d
        local.get \d
        f32x4.mul
        local.get \e
        local.get \e
        f32x4.mul
        f32x4.add
        local.get \f
        local.get \f
        f32x4.mul
        f32x4.add
        local.tee \d                            // the distance, squared
        ADDRESS field
        v128.load32_splat 172
        f32x4.lt
        i32x4.bitmask
        local.get \bits
        i32.and
        local.set \bits
        // The way it looks is the way it goes. Who stands looks at the wall.
        local.get \speed
        v128.const 0x1.99999ap-2, 0x1.99999ap-2, 0x1.99999ap-2, 0x1.99999ap-2
        f32x4.add
        local.set \e
        local.get \vx
        local.get \e
        f32x4.div
        v128.const 127.0, 127.0, 127.0, 127.0
        f32x4.mul
        i32x4.trunc_sat_f32x4_s
        v128.const 0xFF, 0xFF, 0xFF, 0xFF
        v128.and
        local.get \vz
        v128.const 0x1.99999ap-2, 0x1.99999ap-2, 0x1.99999ap-2, 0x1.99999ap-2
        f32x4.sub
        local.get \e
        f32x4.div
        v128.const 127.0, 127.0, 127.0, 127.0
        f32x4.mul
        i32x4.trunc_sat_f32x4_s
        v128.const 0xFF, 0xFF, 0xFF, 0xFF
        v128.and
        i32.const 8
        i32x4.shl
        v128.or
        local.get \stride
        local.get \stride
        f32x4.floor
        f32x4.sub
        v128.const 255.0, 255.0, 255.0, 255.0
        f32x4.mul
        i32x4.trunc_sat_f32x4_s
        i32.const 16
        i32x4.shl
        v128.or
        local.get \what
        v128.const 0xF0000, 0xF0000, 0xF0000, 0xF0000
        v128.and
        i32.const 8
        i32x4.shl
        v128.or
        // Who is on the way up in a pile uses the hands, and so does who hardly gets on in it: that is 8.
        local.get \goal
        local.get \y
        f32x4.sub
        v128.const 0.25, 0.25, 0.25, 0.25
        f32x4.gt
        local.get \speed
        v128.const 1.75, 1.75, 1.75, 1.75
        f32x4.lt
        local.get \y
        v128.const 1.25, 1.25, 1.25, 1.25
        f32x4.gt
        v128.and
        v128.or
        local.get \what
        v128.const 0xB0000, 0xB0000, 0xB0000, 0xB0000
        v128.and
        v128.const 0, 0, 0, 0
        i32x4.eq
        v128.and
        v128.const 0x8000000, 0x8000000, 0x8000000, 0x8000000
        v128.and
        v128.or
        local.set \f
        // 2 near, 1 farther, 0 far away.
        local.get \d
        ADDRESS field
        v128.load32_splat 136
        f32x4.lt
        local.get \d
        ADDRESS field
        v128.load32_splat 140
        f32x4.lt
        i32x4.add
        i32x4.neg
        local.set \lod
        FLIP \a, \b, \c, \f, \d, \e, \seen, \high
        PUT 0, 1, \a, \what, \bits, \lod, \near, \mid, \far
        PUT 1, 2, \b, \what, \bits, \lod, \near, \mid, \far
        PUT 2, 4, \c, \what, \bits, \lod, \near, \mid, \far
        PUT 3, 8, \f, \what, \bits, \lod, \near, \mid, \far
    end_if
.endm

// ALONG out, axis, a, b, c: how far four places lie along one of the camera's directions.
.macro ALONG out, axis, a, b, c
    local.get \a
    ADDRESS field+\axis
    v128.load32_splat 0
    f32x4.mul
    local.get \b
    ADDRESS field+\axis
    v128.load32_splat 4
    f32x4.mul
    f32x4.add
    local.get \c
    ADDRESS field+\axis
    v128.load32_splat 8
    f32x4.mul
    f32x4.add
    local.set \out
.endm

// PUT lane, bit, entry: writes one body into the list that its distance asks for.
.macro PUT lane, bit, entry, what, bits, lod, near, mid, far
    local.get \bits
    i32.const \bit
    i32.and
    if
        local.get \lod
        i32x4.extract_lane \lane
        i32.eqz
        if
            WRITE \far, \entry, \what, \lane
        else
            local.get \lod
            i32x4.extract_lane \lane
            i32.const 1
            i32.eq
            if
                WRITE \mid, \entry, \what, \lane
            else
                WRITE \near, \entry, \what, \lane
            end_if
        end_if
    end_if
.endm

// WRITE to, entry, what, lane: one entry, and the place for the next.
.macro WRITE to, entry, what, lane
    STORE v128.store, \to, 0, \entry
    local.get \to
    local.get \what
    i32x4.extract_lane \lane
    i32.store 16
    LETC \to, \to, i32.add, i32, 20
.endm

// HAND counter, list, from, start, room: hands one of the thread's lists over: its entries go behind those of the other threads.
// Those for which a list has no room are left out.
.macro HAND counter, list, from, start, room, many, place
    local.get \from
    local.get \start
    i32.sub
    i32.const 20
    i32.div_u
    local.tee \many
    if
        ADDRESS field
        local.get \many
        i32.atomic.rmw.add \counter
        local.tee \place
        local.get \many
        i32.add
        i32.const \room
        i32.le_u
        if
            ADDRESS field
            i32.load \list
            local.get \place
            i32.const 20
            i32.mul
            i32.add
            local.get \start
            local.get \many
            i32.const 20
            i32.mul
            memory.copy 0, 0
        end_if
    end_if
.endm

// RARE lane, bit, bytes: hands one body of four to `fate`.
.macro RARE lane, bit, bytes, bits, body, full
    local.get \bits
    i32.const \bit
    i32.and
    if
        local.get \body
        i32.const \bytes
        i32.add
        local.get \full
        i32x4.extract_lane \lane
        CALL fate
    end_if
.endm

// MARCH: the body of `march`.
.macro MARCH part=0, body=1, end=2, bits=3, near=4, mid=5, far=6, own=7, many=8, place=9, city=10, x=11, z=12, y=13, vx=14, vz=15, vy=16, stride=17, what=18, high=19, px=20, pz=21, full=22, run=23, fly=24, lie=25, rank=26, goal=27, wx=28, wz=29, speed=30, dt=31, a=32, b=33, c=34, d=35, index=36, e=37, f=38, seen=39, lod=40
    ADDRESS field
    i32.load 4
    local.get \part
    i32.const 12
    i32.shl
    i32.add
    local.tee \body
    i32.const 4096
    i32.add
    local.set \end
    // Three lists of up to 1024 entries, for this thread alone.
    ADDRESS field
    i32.load 44
    global.get thread
    i32.const 0x10000
    i32.mul
    i32.add
    local.tee \own
    local.tee \near
    i32.const 0x5000
    i32.add
    local.tee \mid
    i32.const 0x5000
    i32.add
    local.set \far
    ADDRESS field
    v128.load32_splat 144
    local.set \dt
    loop
        LOAD \x, v128.load, \body, 0
        LOAD \z, v128.load, \body, 0x400000
        LOAD \y, v128.load, \body, 0x800000
        LOAD \vx, v128.load, \body, 0xC00000
        LOAD \vz, v128.load, \body, 0x1000000
        LOAD \vy, v128.load, \body, 0x1400000
        LOAD \stride, v128.load, \body, 0x1800000
        LOAD \what, v128.load, \body, 0x1C00000
        SWEEP \body, \x, \z, \y, \vx, \vz, \vy, \stride, \what, \high, \px, \pz, \full, \run, \fly, \lie, \rank, \goal, \wx, \wz, \speed, \dt, \a, \b, \c, \d, \index
        STORE v128.store, \body, 0, \x
        STORE v128.store, \body, 0x400000, \z
        STORE v128.store, \body, 0x800000, \y
        STORE v128.store, \body, 0xC00000, \vx
        STORE v128.store, \body, 0x1000000, \vz
        STORE v128.store, \body, 0x1400000, \vy
        STORE v128.store, \body, 0x1800000, \stride
        STORE v128.store, \body, 0x1C00000, \what
        // How high the pile is on its lowest side: whoever stands lower than that is hidden by the others (see ENLIST).
        local.get \high
        local.get \full
        v128.const 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF
        v128.and
        f32x4.convert_i32x4_s
        v128.const 0x1p-8, 0x1p-8, 0x1p-8, 0x1p-8
        f32x4.mul
        local.get \full
        i32.const 20
        i32x4.shr_u
        f32x4.convert_i32x4_s
        v128.const 0.125, 0.125, 0.125, 0.125
        f32x4.mul
        f32x4.sub
        v128.const 0.0, 0.0, 0.0, 0.0
        f32x4.max
        v128.const 0x1.147ae2p-2, 0x1.147ae2p-2, 0x1.147ae2p-2, 0x1.147ae2p-2
        f32x4.mul
        f32x4.sub
        local.set \high
        // Something rare: danger for one that is on the ground, the end of lying there or of burning, the end of the city.
        local.get \full
        i32.const 16
        i32x4.shr_u
        v128.const 15, 15, 15, 15
        v128.and
        local.tee \full
        v128.const 0, 0, 0, 0
        i32x4.ne
        local.get \fly
        v128.andnot
        local.get \z
        v128.const 6.0, 6.0, 6.0, 6.0
        f32x4.lt
        v128.or
        local.get \what
        v128.const 0xFFF00000, 0xFFF00000, 0xFFF00000, 0xFFF00000
        v128.and
        v128.const 0, 0, 0, 0
        i32x4.eq
        local.get \what
        v128.const 0xE0000, 0xE0000, 0xE0000, 0xE0000
        v128.and
        v128.const 0, 0, 0, 0
        i32x4.ne
        v128.and
        v128.or
        i32x4.bitmask
        local.tee \bits
        if
            RARE 0, 1, 0, \bits, \body, \full
            RARE 1, 2, 4, \bits, \body, \full
            RARE 2, 4, 8, \bits, \body, \full
            RARE 3, 8, 12, \bits, \body, \full
        end_if
        local.get \city                             // who is behind the wall: a comparison gives -1 for yes
        local.get \z
        ADDRESS field
        v128.load32_splat 152
        v128.const 8.0, 8.0, 8.0, 8.0               // the wall is eight meters thick
        f32x4.sub
        f32x4.lt
        i32x4.bitmask
        i32.popcnt
        i32.add
        local.set \city
        ENLIST \x, \z, \y, \vx, \vz, \stride, \what, \high, \goal, \speed, \a, \b, \c, \d, \e, \f, \seen, \bits, \lod, \near, \mid, \far
        local.get \body
        i32.const 16
        i32.add
        local.tee \body
        local.get \end
        i32.lt_u
        br_if 0
    end_loop
    ADDRESS field
    local.get \city
    i32.atomic.rmw.add 48
    drop
    HAND 192, 32, \near, \own, 65536, \many, \place
    LETC \own, \own, i32.add, i32, 0x5000
    HAND 256, 36, \mid, \own, 262144, \many, \place
    LETC \own, \own, i32.add, i32, 0x5000
    HAND 320, 40, \far, \own, 1048576, \many, \place
.endm

// void march(int32_t part): moves 1024 bodies by one step, and lists those that the camera sees.
LOCAL_FUNCTION march, (i32) -> ()
    .local i32, i32, i32, i32, i32, i32, i32, i32, i32, i32, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128
    MARCH
ENDFUNCTION march

// Does one part of a job: see the list at the top.
LOCAL_FUNCTION part, (i32, i32) -> ()
    block
        block
            block
                local.get 0
                br_table {0, 1, 2}
            end_block
            local.get 1
            CALL count
            return
        end_block
        local.get 1
        CALL press
        return
    end_block
    local.get 1
    CALL march
ENDFUNCTION part

    CREW

// SET field, value: writes a local into the numbers that all threads know.
.macro SET at, value
    ADDRESS field
    local.get \value
    i32.store \at
.endm

// int32_t *begin(int32_t count): makes room for the bodies and their world. The page puts the bodies there, and the ground.
//   count: how many, a multiple of 1024, up to 1,048,576.
// Returns the address of the numbers that describe it (see `field`), or 0 when there is not enough memory. Views of the
// memory that were made before are too short afterwards: make them again.
FUNCTION begin, (i32) -> (i32)
    .local i32, i32
    ADDRESS field
    i32.const 0
    i32.const 512
    memory.fill 0
    SET 0, 0
    ADDRESS __heap_base
    i32.const 4160                              // room before the counters, whose neighbors are read too
    i32.add
    i32.const -64
    i32.and
    local.set 1
    SET 12, 1
    LETC 1, 1, i32.add, i32, 0x201000           // the counters, and as much room behind them
    SET 20, 1
    LETC 1, 1, i32.add, i32, 0x100000           // the dangers
    SET 28, 1
    LETC 1, 1, i32.add, i32, 0x1000             // the drift
    SET 164, 1
    LETC 1, 1, i32.add, i32, 0x200000           // the map of piles
    SET 16, 1
    LETC 1, 1, i32.add, i32, 0x400000           // the ground
    SET 8, 1
    LETC 1, 1, i32.add, i32, 0x1000000          // the grid
    SET 44, 1
    LETC 1, 1, i32.add, i32, 0x200000           // 32 threads with 64 KiB each
    SET 32, 1
    LETC 1, 1, i32.add, i32, 0x140000           // the lists: 65,536 near ones,
    SET 36, 1
    LETC 1, 1, i32.add, i32, 0x500000           // 262,144 farther ones,
    SET 40, 1
    LETC 1, 1, i32.add, i32, 0x1400000          // and room for everybody
    SET 4, 1
    LETC 1, 1, i32.add, i32, 0x2000000          // the bodies
    block
        local.get 1
        i32.const 65535
        i32.add
        i32.const 16
        i32.shr_u
        memory.size 0
        i32.sub
        local.tee 2
        i32.const 0
        i32.le_s
        br_if 0
        local.get 2
        memory.grow 0
        i32.const -1
        i32.ne
        br_if 0
        i32.const 0
        return
    end_block
    ADDRESS field
    i32.load 12
    i32.const 4096
    i32.sub
    i32.const 0
    ADDRESS field
    i32.load 8
    ADDRESS field
    i32.load 12
    i32.sub
    i32.const 4096
    i32.add
    memory.fill 0
    ADDRESS field
ENDFUNCTION begin

// void step(void): what happens between two pictures. All threads work on it, and then the three lists are ready. The page
// writes the camera, the length of the step and the dangers before.
FUNCTION step, () -> ()
    .local i32
    ADDRESS field
    ADDRESS field
    i32.load 24
    i32.const 1
    i32.add
    i32.store 24
    ADDRESS field
    i32.load 12
    i32.const 0
    i32.const 0x200000
    memory.fill 0
    ADDRESS field
    i32.const 0
    i32.store 192
    ADDRESS field
    i32.const 0
    i32.store 256
    ADDRESS field
    i32.const 0
    i32.store 320
    ADDRESS field
    i32.const 0
    i32.store 48
    ADDRESS field
    i32.load 0
    i32.const 10
    i32.shr_u
    local.set 0
    i32.const 0
    local.get 0
    CALL run
    i32.const 1
    i32.const 1024
    CALL run
    i32.const 2
    local.get 0
    CALL run
ENDFUNCTION step
