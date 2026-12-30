// =============================================================================
// war.wasm.s - up to 1,048,576 painted soldiers in 4,096 regiments.
//
// The page moves the regiments: where each one stands, which way it looks, how
// fast it goes. The soldiers are this module's work. Each has a place in its
// regiment and walks to it, makes room for others, fights when an enemy is in
// reach, falls, is thrown through the air when a hero cuts, and after a while
// somebody else takes the empty place.
//
// No soldier knows another one. They meet in a grid of 2048 x 1024 cells, each
// 8 paper units wide. A cell counts two numbers, the soldiers of both sides, and
// from the nine counts around it a soldier learns everything: where it is
// crowded, whether enemies are near, and in which direction.
//
// The picture is painted from back to front, so the soldiers have to be sorted by
// their height on the paper, a million of them for every picture. That is a
// counting sort: all threads count how many soldiers stand on each of 1024 rows,
// one adds the counts up, and then all know at once where to put theirs.
//
// Lengths are paper units: the screen is 16384 wide and 8192 high, y points
// down, and a soldier is 14 high.
// =============================================================================

    .include "words.inc"
    .include "crew.inc"

// The jobs that the threads do together. The numbers stand in `part` as well.
//   0 count   every soldier adds itself to its cell
//   1 press   each cell: how many of each side are near, and in which direction there are more
//   2 march   everybody moves, and is listed when the picture shows them
//   3 sort    the lists of all become one, from the top of the paper to its bottom

    BSS
    .p2align 6
field:                  // What all threads have to know. begin and the page write it.
    .skip 128
ENDDATA field           //   +0 how many soldiers   +4 the soldiers   +8 the cells, 8 bytes each   +12 the counters, 2 bytes
                        //   +16 the dangers, a byte a cell   +20 the regiments, 64 bytes each   +24 the formations
                        //   +28 the lists of the regiments   +32 the rows, 4096 bytes for each part of `march`
                        //   +36 the sorted list   +40 which step   +44 how many are in the sorted list   +48 the cuts
                        //   +52 the heroes   +56 how many heroes
                        //   +64 the left edge of what is listed, +68 its top, +72 and +76 how many of 65536 steps a unit is
                        //   +80 the length of a step in seconds

// A soldier has five numbers, in five arrays of 0x400000 bytes: +0 x, +0x400000 y, +0x800000 speed along x, +0xC00000 speed
// along y, and +0x1000000 what they do, a whole number:
//   bits 0 to 11    chance that they were given: where exactly they stand, their rhythm
//   bits 12 to 15   0 marches, 1 fights, 2 lies there, 3 flies, 4 shoots, 8 something that does not move by itself
//   bits 16 to 27   how many steps that lasts. For 8: bits 16 to 22 are its figure, 23 turns it around, 24 to 29 are its color
//
// A regiment is 256 of them, one after the other. It has 64 bytes:
//   +0 x   +4 y   +8 and +12 which way it looks, as cosine and sine   +16 the room between two files and +20 between two ranks
//   +24 how fast it goes   +28 which side, 0 or 1   +32 its formation   +36 its first figure   +40 its color, 0 to 63
//   +44 1: shoots now, 2: flees   +52 how many of it are listed   +56 how many stand   +60 how many fight
//
// A formation has two tables of 256 floats: how far to the side each one stands and, 1024 bytes later, how far ahead.
//
// A cut is what a hero does: 16 bytes with x, y, the force, and the hero's side. The page writes its number into the cells
// under it, and whoever stands there and is of the other side is thrown away from x, y.
//
// A hero is no soldier of any regiment, but the enemies have to see one. 16 bytes: x, y, over how many cells around it is
// seen, and what that adds to their counters: 1 for a hero of side 0, 256 for one of side 1.
//
// An entry of the lists has 8 bytes: x and y, two bytes each, and what is to be painted there:
//   bits 0 to 6 the figure   7 turned around   8 to 13 the color   14 to 20 how high it flies   21 to 26 how far it is turned
//   27 to 31 how much of it is there

// WHERE out, x, y: the numbers of the cells in which four soldiers are.
.macro WHERE out, x, y
    local.get \y
    i32x4.trunc_sat_f32x4_s
    i32.const 3
    i32x4.shr_u
    v128.const 1023, 1023, 1023, 1023
    v128.and
    i32.const 11
    i32x4.shl
    local.get \x
    i32x4.trunc_sat_f32x4_s
    i32.const 3
    i32x4.shr_u
    v128.const 2047, 2047, 2047, 2047
    v128.and
    v128.or
    local.set \out
.endm

// COUNT: the body of `count`.
.macro COUNT part=0, body=1, end=2, regiment=3, last=4, x=5, y=6, one=7
    ADDRESS field
    i32.load 4
    local.get \part
    i32.const 12
    i32.shl
    i32.add
    local.set \body
    ADDRESS field
    i32.load 20
    local.get \part
    i32.const 8
    i32.shl
    i32.add
    local.tee \regiment
    i32.const 256
    i32.add
    local.set \last
    loop                                        // four regiments
        i32.const 256                           // one side counts in the upper byte, the other one in the lower
        i32.const 1
        local.get \regiment
        i32.load 28
        i32.select
        i32x4.splat
        local.set \one
        local.get \body
        i32.const 1024
        i32.add
        local.set \end
        loop
            LOAD \x, v128.load, \body, 0
            LOAD \y, v128.load, \body, 0x400000
            WHERE \x, \x, \y
            local.get \body                     // who lies there or flies takes no room, and neither does a tree
            v128.load 0x1000000
            v128.const 0xA000, 0xA000, 0xA000, 0xA000
            v128.and
            v128.const 0, 0, 0, 0
            i32x4.eq
            local.get \one
            v128.and
            local.set \y
            .irp lane, 0, 1, 2, 3
            ADDRESS field
            i32.load 12
            local.get \x
            i32x4.extract_lane \lane
            i32.const 1
            i32.shl
            i32.add
            local.get \y
            i32x4.extract_lane \lane
            i32.atomic.rmw16.add_u 0
            drop
            .endr
            local.get \body
            i32.const 16
            i32.add
            local.tee \body
            local.get \end
            i32.lt_u
            br_if 0
        end_loop
        local.get \regiment
        i32.const 64
        i32.add
        local.tee \regiment
        local.get \last
        i32.lt_u
        br_if 0
    end_loop
.endm

// void count(int32_t part): four regiments add themselves to their cells. Two threads may do that to one cell at the same
// time, so the addition is one step that nobody can interrupt.
LOCAL_FUNCTION count, (i32) -> ()
    .local i32, i32, i32, i32, v128, v128, v128
    COUNT
ENDFUNCTION count

// NEAR here, gx, gy, n, t, do, number: for eight cells and one of the sides, how many stand on them and on their neighbors
// (16 for one soldier in each cell), and how that rises to the right and downwards. `do` and `number` take the side's byte
// out of a counter.
.macro NEAR here, gx, gy, n, t, corner, do:vararg
    // The left column counts for less to the right, and the right one for more.
    local.get \here
    v128.load 0
    \do
    local.tee \corner                           // above left
    local.get \here
    v128.load 4096
    \do
    i32.const 1
    i16x8.shl
    i16x8.add
    local.set \gx
    local.get \here
    v128.load 8192
    \do
    local.tee \t                                // below left
    local.get \gx
    i16x8.add
    local.set \gx                               // the left column
    LET \gy, \t, i16x8.sub, \corner             // below left less above left
    local.get \here
    v128.load 4
    \do
    local.set \corner                           // above right
    LET \gy, \gy, i16x8.sub, \corner
    local.get \here
    v128.load 8196
    \do
    local.set \t                                // below right
    LET \gy, \gy, i16x8.add, \t
    local.get \here
    v128.load 4100
    \do
    i32.const 1
    i16x8.shl
    local.get \corner
    i16x8.add
    local.get \t
    i16x8.add
    local.set \t                                // the right column
    LET \n, \gx, i16x8.add, \t
    LET \gx, \t, i16x8.sub, \gx
    local.get \here
    v128.load 2
    \do
    i32.const 1
    i16x8.shl
    local.set \t                                // above, twice
    LET \gy, \gy, i16x8.sub, \t
    LET \n, \n, i16x8.add, \t
    local.get \here
    v128.load 8194
    \do
    i32.const 1
    i16x8.shl
    local.set \t                                // below, twice
    LET \gy, \gy, i16x8.add, \t
    LET \n, \n, i16x8.add, \t
    local.get \here
    v128.load 4098
    \do
    i32.const 2
    i16x8.shl
    local.get \n
    i16x8.add
    local.set \n
.endm

// PRESS: the body of `press`. here points at a counter, one row above and one to the left of the eight cells in work.
.macro PRESS row=0, here=1, out=2, end=3, danger=4, gx0=5, gy0=6, n0=7, gx1=8, gy1=9, n1=10, t=11, u=12
    ADDRESS field
    i32.load 12
    local.get \row
    i32.const 12
    i32.shl
    i32.add
    i32.const 4098
    i32.sub
    local.tee \here
    i32.const 4096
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
    i32.const 11
    i32.shl
    i32.add
    local.set \danger
    loop
        NEAR \here, \gx0, \gy0, \n0, \t, \u, LOWER
        NEAR \here, \gx1, \gy1, \n1, \t, \u, UPPER
        LET \gx0, \gx0, i8x16.narrow_i16x8_s, \gx1
        LET \gy0, \gy0, i8x16.narrow_i16x8_s, \gy1
        LET \n0, \n0, i8x16.narrow_i16x8_u, \n1
        LOAD \t, v128.load64_zero, \danger, 0
        // Every cell gets eight bytes: how the first side rises along x and y, how the second one does, how many there are of
        // both, the danger, and nothing.
        local.get \gx0
        local.get \gy0
        i8x16.shuffle 0, 16, 8, 24, 1, 17, 9, 25, 2, 18, 10, 26, 3, 19, 11, 27
        local.set \gx1
        local.get \n0
        local.get \t
        i8x16.shuffle 0, 8, 16, 24, 1, 9, 17, 25, 2, 10, 18, 26, 3, 11, 19, 27
        local.set \gy1
        local.get \gx0
        local.get \gy0
        i8x16.shuffle 4, 20, 12, 28, 5, 21, 13, 29, 6, 22, 14, 30, 7, 23, 15, 31
        local.set \n1
        local.get \n0
        local.get \t
        i8x16.shuffle 4, 12, 20, 28, 5, 13, 21, 29, 6, 14, 22, 30, 7, 15, 23, 31
        local.set \u
        local.get \out
        local.get \gx1
        local.get \gy1
        i8x16.shuffle 0, 1, 2, 3, 16, 17, 18, 19, 4, 5, 6, 7, 20, 21, 22, 23
        v128.store 0
        local.get \out
        local.get \gx1
        local.get \gy1
        i8x16.shuffle 8, 9, 10, 11, 24, 25, 26, 27, 12, 13, 14, 15, 28, 29, 30, 31
        v128.store 16
        local.get \out
        local.get \n1
        local.get \u
        i8x16.shuffle 0, 1, 2, 3, 16, 17, 18, 19, 4, 5, 6, 7, 20, 21, 22, 23
        v128.store 32
        local.get \out
        local.get \n1
        local.get \u
        i8x16.shuffle 8, 9, 10, 11, 24, 25, 26, 27, 12, 13, 14, 15, 28, 29, 30, 31
        v128.store 48
        LETC \out, \out, i32.add, i32, 64
        LETC \danger, \danger, i32.add, i32, 8
        local.get \here
        i32.const 16
        i32.add
        local.tee \here
        local.get \end
        i32.lt_u
        br_if 0
    end_loop
.endm

// LOWER and UPPER: the soldiers of one side in eight counters.
.macro LOWER
    v128.const 0xFF00FF, 0xFF00FF, 0xFF00FF, 0xFF00FF
    v128.and
.endm
.macro UPPER
    i32.const 8
    i16x8.shr_u
.endm

// void press(int32_t row): one row of the grid, 2048 cells.
LOCAL_FUNCTION press, (i32) -> ()
    .local i32, i32, i32, i32, v128, v128, v128, v128, v128, v128, v128, v128
    PRESS
ENDFUNCTION press

// STAYS body, what, seed, mode, from, spread: what a soldier does now, for a random number of steps. Their chance stays.
.macro STAYS body, what, seed, mode, from, spread
    local.get \body
    local.get \what
    i32.const 0xFFF
    i32.and
    i32.const \mode
    i32.or
    RANDOM \seed
    f32.const \spread
    f32.mul
    f32.const \from
    f32.add
    i32.trunc_sat_f32_u
    i32.const 16
    i32.shl
    i32.or
    i32.store 0x1000000
.endm

// FATE: the body of `fate`.
.macro FATE body=0, danger=1, regiment=2, what=3, seed=4, cut=5, dx=6, dy=7, far=8
    LOAD \what, i32.load, \body, 0x1000000
    ADDRESS field
    i32.load 40
    i32.const 0x9E3779B1
    i32.mul
    local.get \body
    i32.const 0x85EBCA6B
    i32.mul
    i32.xor
    i32.const 1
    i32.or
    local.set \seed
    local.get \what
    i32.const 0xF000
    i32.and
    i32.const 0x3000
    i32.eq
    if                                          // the flight is over
        STAYS \body, \what, \seed, 0x2000, 260.0, 300.0
        return
    end_if
    local.get \what
    i32.const 0xF000
    i32.and
    i32.const 0x2000
    i32.eq
    if                                          // somebody else comes from behind and takes the empty place
        local.get \body
        local.get \regiment
        f32.load 0
        local.get \regiment
        f32.load 8
        RANDOM \seed
        f32.const 30.0
        f32.mul
        f32.const 60.0
        f32.add
        f32.mul
        f32.sub
        RANDOM \seed
        f32.const 40.0
        f32.mul
        f32.add
        f32.const 20.0
        f32.sub
        f32.const 16.0
        f32.max
        f32.const 16368.0
        f32.min
        f32.store 0
        local.get \body
        local.get \regiment
        f32.load 4
        local.get \regiment
        f32.load 12
        RANDOM \seed
        f32.const 24.0
        f32.mul
        f32.const 48.0
        f32.add
        f32.mul
        f32.sub
        RANDOM \seed
        f32.const 40.0
        f32.mul
        f32.add
        f32.const 20.0
        f32.sub
        f32.const 16.0
        f32.max
        f32.const 8176.0
        f32.min
        f32.store 0x400000
        local.get \body
        f32.const 0.0
        f32.store 0x800000
        local.get \body
        f32.const 0.0
        f32.store 0xC00000
        local.get \body
        local.get \what
        i32.const 0xFFF
        i32.and
        i32.const 0x3E0000                      // for 62 steps it fades in
        i32.or
        i32.store 0x1000000
        return
    end_if
    local.get \danger
    if
        ADDRESS field
        i32.load 48
        local.get \danger
        i32.const 4
        i32.shl
        i32.add
        local.tee \cut
        i32.load 12
        local.get \regiment
        i32.load 28
        i32.ne
        if                                      // a cut of the other side: away from its middle
            local.get \body
            f32.load 0
            local.get \cut
            f32.load 0
            f32.sub
            local.set \dx
            local.get \body
            f32.load 0x400000
            local.get \cut
            f32.load 4
            f32.sub
            local.set \dy
            local.get \dx
            local.get \dx
            f32.mul
            local.get \dy
            local.get \dy
            f32.mul
            f32.add
            f32.sqrt
            f32.const 1.0
            f32.add
            local.set \far
            local.get \cut                      // nobody flies like the next one
            f32.load 8
            RANDOM \seed
            f32.const 0.5
            f32.add
            f32.mul
            local.get \far
            f32.div
            local.set \far
            local.get \body
            LET \dx, \dx, f32.mul, \far
            local.get \dx
            f32.store 0x800000
            local.get \body
            local.get \dy
            local.get \far
            f32.mul
            f32.const 0x1.666666p-1             // 0.7: one looks down on the field at a slant
            f32.mul
            f32.store 0xC00000
            local.get \body
            local.get \what
            i32.const 0xFFF
            i32.and
            i32.const 0x283000                  // for 40 steps
            i32.or
            i32.store 0x1000000
            return
        end_if
    end_if
    local.get \what
    i32.const 0xF000
    i32.and
    i32.const 0x4000
    i32.eq
    if                                          // the shot is out
        local.get \body
        local.get \what
        i32.const 0xFFF
        i32.and
        i32.store 0x1000000
        return
    end_if
    local.get \danger
    i32.eqz
    if                                          // somebody was faster
        STAYS \body, \what, \seed, 0x2000, 300.0, 300.0
    end_if
.endm

// void fate(int32_t body, int32_t danger, int32_t regiment): the rare things, for one soldier at a time: hit, thrown, back on the
// ground, gone.
//   body:     the address of their x.
//   danger:   the number of the cut that their cell is under, or 0.
//   regiment: the address of their regiment.
LOCAL_FUNCTION fate, (i32, i32, i32) -> ()
    .local i32, i32, i32, f32, f32, f32
    FATE
ENDFUNCTION fate

// RARE lane, bit, bytes: hands one soldier of four to `fate`.
.macro RARE lane, bit, bytes, bits, body, danger, regiment
    local.get \bits
    i32.const \bit
    i32.and
    if
        local.get \body
        i32.const \bytes
        i32.add
        local.get \danger
        i32x4.extract_lane \lane
        local.get \regiment
        CALL fate
    end_if
.endm

// WALK: the first half of `march`: what moves four soldiers.
.macro WALK what, a, free, lies, flies, shoots, form, rw, rd, b, rx, rc, rs, x, wx, ry, y, wy, c, rv, cells, d, down, foes, danger, flee, fight, fx, sx, fy, sy, vx, dt, vy, order
    local.get \what
    v128.const 0xF000, 0xF000, 0xF000, 0xF000
    v128.and
    local.tee \a
    v128.const 0x2000, 0x2000, 0x2000, 0x2000
    i32x4.lt_u
    local.set \free                             // marches or fights
    local.get \a
    v128.const 0x2000, 0x2000, 0x2000, 0x2000
    i32x4.eq
    local.set \lies
    local.get \a
    v128.const 0x3000, 0x3000, 0x3000, 0x3000
    i32x4.eq
    local.set \flies
    local.get \a
    v128.const 0x4000, 0x4000, 0x4000, 0x4000
    i32x4.eq
    local.set \shoots
    // The place in the regiment, turned the way the regiment looks. Nobody stands exactly where they should.
    local.get \form
    v128.load 0
    local.get \rw
    f32x4.mul
    local.set \a                                // to the side
    local.get \form
    v128.load 1024
    local.get \rd
    f32x4.mul
    local.set \b                                // ahead
    local.get \rx
    local.get \rc
    local.get \b
    f32x4.mul
    f32x4.add
    local.get \rs
    local.get \a
    f32x4.mul
    f32x4.sub
    local.get \what
    v128.const 63, 63, 63, 63
    v128.and
    f32x4.convert_i32x4_s
    v128.const 32.0, 32.0, 32.0, 32.0
    f32x4.sub
    v128.const 0.0625, 0.0625, 0.0625, 0.0625
    f32x4.mul
    f32x4.add
    local.get \x
    f32x4.sub
    local.set \wx                               // the way to it
    local.get \rs
    local.get \b
    f32x4.mul
    local.get \rc
    local.get \a
    f32x4.mul
    f32x4.add
    v128.const 0x1.99999ap-1, 0x1.99999ap-1, 0x1.99999ap-1, 0x1.99999ap-1
    f32x4.mul
    local.get \ry
    f32x4.add
    local.get \what
    i32.const 6
    i32x4.shr_u
    v128.const 63, 63, 63, 63
    v128.and
    f32x4.convert_i32x4_s
    v128.const 32.0, 32.0, 32.0, 32.0
    f32x4.sub
    v128.const 0.0625, 0.0625, 0.0625, 0.0625
    f32x4.mul
    f32x4.add
    local.get \y
    f32x4.sub
    local.set \wy
    // Who is far from their place runs up to twice as fast, and whoever is near slows down.
    local.get \wx
    local.get \wx
    f32x4.mul
    local.get \wy
    local.get \wy
    f32x4.mul
    f32x4.add
    f32x4.sqrt
    v128.const 0x1p-6, 0x1p-6, 0x1p-6, 0x1p-6
    f32x4.max
    local.set \c
    local.get \c
    v128.const 0x1.99999ap-7, 0x1.99999ap-7, 0x1.99999ap-7, 0x1.99999ap-7       // 1 / 80
    f32x4.mul
    v128.const 1.0, 1.0, 1.0, 1.0
    f32x4.min
    v128.const 1.0, 1.0, 1.0, 1.0
    f32x4.add
    local.get \rv
    f32x4.mul
    local.get \c
    f32x4.div
    v128.const 3.0, 3.0, 3.0, 3.0
    f32x4.min
    local.set \c
    LET \wx, \wx, f32x4.mul, \c
    LET \wy, \wy, f32x4.mul, \c

    // What the cell says. a gets how both sides rise along x and y, a byte each; b how many there are, and the danger.
    WHERE \c, \x, \y
    v128.const 0, 0, 0, 0
    local.tee \a
    local.set \b
    CELL \a, 0, 0, \cells, \c
    CELL \a, 1, 1, \cells, \c
    CELL \b, 0, 2, \cells, \c
    CELL \b, 1, 3, \cells, \c
    local.get \a
    local.get \b
    i8x16.shuffle 4, 5, 6, 7, 12, 13, 14, 15, 20, 21, 22, 23, 28, 29, 30, 31
    local.set \d
    local.get \a
    local.get \b
    i8x16.shuffle 0, 1, 2, 3, 8, 9, 10, 11, 16, 17, 18, 19, 24, 25, 26, 27
    local.set \a
    local.get \d
    local.get \down
    i32x4.shr_u
    v128.const 255, 255, 255, 255
    v128.and
    local.set \foes
    local.get \d
    i32.const 16
    i32x4.shr_u
    v128.const 255, 255, 255, 255
    v128.and
    local.set \danger
    // An enemy in reach: then the place in the regiment can wait.
    local.get \foes
    v128.const 1, 1, 1, 1
    i32x4.gt_s
    local.get \free
    v128.and
    local.get \flee
    v128.andnot
    local.set \fight
    BYTE \fx, \a, \sx
    BYTE \fy, \a, \sy
    local.get \fx                               // the push: away from where there are more, of whichever side
    local.get \a
    i32.const 32
    local.get \sx
    i32.sub
    i32x4.shl
    i32.const 24
    i32x4.shr_s
    f32x4.convert_i32x4_s
    f32x4.add
    local.set \b
    local.get \fy
    local.get \a
    i32.const 16
    local.get \sy
    i32.sub
    i32x4.shl
    i32.const 24
    i32x4.shr_s
    f32x4.convert_i32x4_s
    f32x4.add
    local.set \c
    // In a fight one goes for the enemy, slowly. Whoever shoots stands still.
    FIGHTS \wx, \fx, \fight
    FIGHTS \wy, \fy, \fight
    LET \wx, \wx, v128.andnot, \shoots
    LET \wy, \wy, v128.andnot, \shoots
    LET \d, \free, v128.or, \shoots             // those who move by themselves
    FOLLOWS \vx, \wx, \b, \dt, \d
    FOLLOWS \vy, \wy, \c, \dt, \d
    LET \vx, \vx, v128.andnot, \lies
    LET \vy, \vy, v128.andnot, \lies
    local.get \vx
    local.get \dt
    f32x4.mul
    local.get \x
    f32x4.add
    v128.const 8.0, 8.0, 8.0, 8.0
    f32x4.max
    v128.const 16376.0, 16376.0, 16376.0, 16376.0
    f32x4.min
    local.set \x
    local.get \vy
    local.get \dt
    f32x4.mul
    local.get \y
    f32x4.add
    v128.const 8.0, 8.0, 8.0, 8.0
    f32x4.max
    v128.const 8184.0, 8184.0, 8184.0, 8184.0
    f32x4.min
    local.set \y
    // The regiment has the order to shoot: whoever has nothing worse to do takes aim, each a little earlier or later.
    local.get \what
    v128.const 63, 63, 63, 63
    v128.and
    v128.const 24, 24, 24, 24
    i32x4.add
    i32.const 16
    i32x4.shl
    local.get \what
    v128.const 0xFFF, 0xFFF, 0xFFF, 0xFFF
    v128.and
    v128.or
    v128.const 0x4000, 0x4000, 0x4000, 0x4000
    v128.or
    local.get \what
    local.get \order
    local.get \free
    v128.and
    local.get \fight
    v128.andnot
    v128.bitselect
    local.set \what
    // What lasts for some steps gets shorter by one. A tree has other things in these bits.
    local.get \what
    local.get \what
    v128.const 0xFFF0000, 0xFFF0000, 0xFFF0000, 0xFFF0000
    v128.and
    v128.const 0, 0, 0, 0
    i32x4.ne
    local.get \d
    local.get \lies
    v128.or
    local.get \flies
    v128.or
    v128.and
    v128.const 0x10000, 0x10000, 0x10000, 0x10000
    v128.and
    i32x4.sub
    local.set \what
.endm

// CELL out, half, lane: loads the eight bytes of a cell. c has the numbers of the cells.
.macro CELL out, half, lane, cells, c
    local.get \cells
    local.get \c
    i32x4.extract_lane \lane
    i32.const 3
    i32.shl
    i32.add
    local.get \out
    v128.load64_lane 0, \half
    local.set \out
.endm

// BYTE out, from, shift: a signed byte of each lane as a float; shift brings it to the top of the lane.
.macro BYTE out, from, shift
    local.get \from
    local.get \shift
    i32x4.shl
    i32.const 24
    i32x4.shr_s
    f32x4.convert_i32x4_s
    local.set \out
.endm

// FIGHTS want, to: in a fight the way is the one to the enemy, up to 9 units a second.
.macro FIGHTS want, to, fight
    local.get \to
    v128.const -6.0, -6.0, -6.0, -6.0
    f32x4.max
    v128.const 6.0, 6.0, 6.0, 6.0
    f32x4.min
    v128.const 1.5, 1.5, 1.5, 1.5
    f32x4.mul
    local.get \want
    local.get \fight
    v128.bitselect
    local.set \want
.endm

// FOLLOWS v, want, push: the speed of those who move by themselves (d) goes towards what they want, and the others push.
.macro FOLLOWS v, want, push, dt, d
    local.get \want
    local.get \v
    f32x4.sub
    v128.const 5.0, 5.0, 5.0, 5.0
    f32x4.mul
    local.get \push
    v128.const 1.5, 1.5, 1.5, 1.5
    f32x4.mul
    f32x4.sub
    local.get \dt
    f32x4.mul
    local.get \d
    v128.and
    local.get \v
    f32x4.add
    local.set \v
.endm

// EVENTS: what happens to few: the end of what lasts, a cut, and in a fight now and then somebody is faster.
.macro EVENTS what, lies, flies, shoots, danger, d, x, steps, c, foes, fight, bits, body, regiment
    local.get \what
    v128.const 0xFFF0000, 0xFFF0000, 0xFFF0000, 0xFFF0000
    v128.and
    v128.const 0, 0, 0, 0
    i32x4.eq
    local.get \lies
    local.get \flies
    v128.or
    local.get \shoots
    v128.or
    v128.and
    local.get \danger
    v128.const 0, 0, 0, 0
    i32x4.ne
    local.get \d
    v128.and
    v128.or
    // A random number for each: 16 bits of its place, the step and two multiplications.
    local.get \x
    local.get \steps
    v128.xor
    v128.const 0x9E3779B1, 0x9E3779B1, 0x9E3779B1, 0x9E3779B1
    i32x4.mul
    local.tee \c
    local.get \c
    i32.const 15
    i32x4.shr_u
    v128.xor
    v128.const 0x85EBCA6B, 0x85EBCA6B, 0x85EBCA6B, 0x85EBCA6B
    i32x4.mul
    i32.const 16
    i32x4.shr_u
    local.get \foes
    v128.const 5, 5, 5, 5
    i32x4.mul
    i32x4.lt_s
    local.get \fight
    v128.and
    v128.or
    i32x4.bitmask
    local.tee \bits
    if
        RARE 0, 1, 0, \bits, \body, \danger, \regiment
        RARE 1, 2, 4, \bits, \body, \danger, \regiment
        RARE 2, 4, 8, \bits, \body, \danger, \regiment
        RARE 3, 8, 12, \bits, \body, \danger, \regiment
    end_if
.endm

// LISTS: the second half of `march`: writes down those of the four that are in the picture, with the figure that shows what
// they do.
.macro LISTS x, a, y, b, bits, vx, vy, what, e, steps, fight, shoots, lies, flies, figure, fx, rc, color, c, free, d, out, rows, spare
    local.get \x
    ADDRESS field
    v128.load32_splat 64
    f32x4.sub
    ADDRESS field
    v128.load32_splat 72
    f32x4.mul
    local.tee \a
    local.get \y
    ADDRESS field
    v128.load32_splat 68
    f32x4.sub
    ADDRESS field
    v128.load32_splat 76
    f32x4.mul
    local.tee \b
    f32x4.min
    v128.const 0.0, 0.0, 0.0, 0.0
    f32x4.ge
    local.get \a
    local.get \b
    f32x4.max
    v128.const 65535.0, 65535.0, 65535.0, 65535.0
    f32x4.le
    v128.and
    i32x4.bitmask
    local.tee \bits
    if
        local.get \b                            // the place: x in the lower half, y in the upper one
        i32x4.trunc_sat_f32x4_u
        i32.const 16
        i32x4.shl
        local.get \a
        i32x4.trunc_sat_f32x4_u
        v128.or
        local.set \a
        // Marching: six figures, one after the other with the way that they make. Its sign goes with the direction, or they
        // would walk backwards to the left. Who hardly moves stands: that is figure 6.
        local.get \x
        local.get \vx
        v128.const 0x80000000, 0x80000000, 0x80000000, 0x80000000
        v128.and
        v128.xor
        local.get \y
        local.get \vy
        v128.const 0x80000000, 0x80000000, 0x80000000, 0x80000000
        v128.and
        v128.xor
        f32x4.add
        v128.const 0x1.3b13b2p-4, 0x1.3b13b2p-4, 0x1.3b13b2p-4, 0x1.3b13b2p-4   // 13 units for both steps
        f32x4.mul
        local.get \what
        v128.const 0xFFF, 0xFFF, 0xFFF, 0xFFF
        v128.and
        f32x4.convert_i32x4_s
        v128.const 0x1.99999ap-3, 0x1.99999ap-3, 0x1.99999ap-3, 0x1.99999ap-3
        f32x4.mul
        f32x4.add
        local.tee \b
        local.get \b
        f32x4.floor
        f32x4.sub
        v128.const 6.0, 6.0, 6.0, 6.0
        f32x4.mul
        i32x4.trunc_sat_f32x4_s
        v128.const 5, 5, 5, 5
        i32x4.min_s
        v128.const 6, 6, 6, 6
        local.get \vx
        local.get \vx
        f32x4.mul
        local.get \vy
        local.get \vy
        f32x4.mul
        f32x4.add
        v128.const 16.0, 16.0, 16.0, 16.0
        f32x4.gt
        local.tee \e                            // who is on the way
        v128.bitselect
        local.set \b
        // Fighting: figures 7 to 10 in a rhythm with pauses, everybody in their own.
        v128.const 0x09080707, 0x07070A0A, 0, 0
        local.get \steps
        local.get \what
        v128.const 0xFFF, 0xFFF, 0xFFF, 0xFFF
        v128.and
        i32x4.add
        i32.const 3
        i32x4.shr_u
        v128.const 7, 7, 7, 7
        v128.and
        v128.const 0xFFFFFF00, 0xFFFFFF00, 0xFFFFFF00, 0xFFFFFF00
        v128.or
        i8x16.swizzle
        local.get \b
        local.get \fight
        v128.bitselect
        local.set \b
        // Shooting: 11 aims, and 12 has let go. 13 lies there, 14 flies.
        v128.const 11, 11, 11, 11
        v128.const 12, 12, 12, 12
        local.get \what
        v128.const 0x9FFFF, 0x9FFFF, 0x9FFFF, 0x9FFFF
        i32x4.gt_u
        v128.bitselect
        local.get \b
        local.get \shoots
        v128.bitselect
        local.set \b
        v128.const 13, 13, 13, 13
        local.get \b
        local.get \lies
        v128.bitselect
        local.set \b
        v128.const 14, 14, 14, 14
        local.get \b
        local.get \flies
        v128.bitselect
        local.get \figure
        i32x4.add
        local.set \b
        // Which way: to the enemy, along the way, or as the regiment looks. Whoever flies looks back.
        local.get \fx
        local.get \vx
        local.get \rc
        local.get \e
        v128.bitselect
        local.get \fight
        v128.bitselect
        local.get \flies
        v128.const 0x80000000, 0x80000000, 0x80000000, 0x80000000
        v128.and
        v128.xor
        i32.const 31
        i32x4.shr_u
        i32.const 7
        i32x4.shl
        local.get \b
        v128.or
        local.get \color
        v128.or
        local.set \b
        // In flight: t is the part of it that is left, and the height goes up and down with 4 t (1 - t). It turns as well.
        local.get \what
        i32.const 16
        i32x4.shr_u
        f32x4.convert_i32x4_s
        v128.const 0x1.99999ap-6, 0x1.99999ap-6, 0x1.99999ap-6, 0x1.99999ap-6   // 1 / 40
        f32x4.mul
        local.tee \c
        v128.const 1.0, 1.0, 1.0, 1.0
        local.get \c
        f32x4.sub
        f32x4.mul
        local.get \what
        v128.const 63, 63, 63, 63
        v128.and
        f32x4.convert_i32x4_s
        v128.const 3.0, 3.0, 3.0, 3.0
        f32x4.mul
        v128.const 60.0, 60.0, 60.0, 60.0
        f32x4.add
        f32x4.mul
        i32x4.trunc_sat_f32x4_u
        v128.const 127, 127, 127, 127
        i32x4.min_u
        i32.const 14
        i32x4.shl
        local.get \c
        local.get \what
        i32.const 6
        i32x4.shr_u
        v128.const 63, 63, 63, 63
        v128.and
        v128.const 32, 32, 32, 32
        i32x4.sub
        f32x4.convert_i32x4_s
        v128.const 5.0, 5.0, 5.0, 5.0
        f32x4.mul
        f32x4.mul
        i32x4.trunc_sat_f32x4_s
        v128.const 63, 63, 63, 63
        v128.and
        i32.const 21
        i32x4.shl
        v128.or
        local.get \flies
        v128.and
        local.get \b
        v128.or
        local.set \b
        // How much of it is there: the fallen fade out at the end, and whoever comes to take a place fades in.
        local.get \what
        i32.const 16
        i32x4.shr_u
        v128.const 0xFFF, 0xFFF, 0xFFF, 0xFFF
        v128.and
        local.tee \c
        i32.const 1
        i32x4.shr_u
        v128.const 31, 31, 31, 31
        i32x4.min_u
        local.set \e
        v128.const 31, 31, 31, 31
        local.get \e
        i32x4.sub
        v128.const 31, 31, 31, 31
        local.get \free
        v128.bitselect
        local.set \d
        local.get \e
        local.get \d
        local.get \lies
        v128.bitselect
        i32.const 27
        i32x4.shl
        local.get \b
        v128.or
        local.set \b
        // What does not move by itself: its figure, its direction and its color are its own.
        local.get \what
        v128.const 0xF000, 0xF000, 0xF000, 0xF000
        v128.and
        v128.const 0x8000, 0x8000, 0x8000, 0x8000
        i32x4.eq
        local.tee \c
        v128.any_true
        if
            local.get \what
            i32.const 24
            i32x4.shr_u
            v128.const 63, 63, 63, 63
            v128.and
            i32.const 8
            i32x4.shl
            local.tee \d
            local.get \color
            local.get \d
            v128.const 0, 0, 0, 0
            i32x4.ne
            v128.bitselect
            local.get \what
            i32.const 16
            i32x4.shr_u
            v128.const 0xFF, 0xFF, 0xFF, 0xFF
            v128.and
            v128.or
            v128.const 0xF8000000, 0xF8000000, 0xF8000000, 0xF8000000
            v128.or
            local.get \b
            local.get \c
            v128.bitselect
            local.set \b
        end_if
        local.get \a
        local.get \b
        i8x16.shuffle 0, 1, 2, 3, 16, 17, 18, 19, 4, 5, 6, 7, 20, 21, 22, 23
        local.set \c
        local.get \a
        local.get \b
        i8x16.shuffle 8, 9, 10, 11, 24, 25, 26, 27, 12, 13, 14, 15, 28, 29, 30, 31
        local.set \d
        WRITE 1, \c, 0, \bits, \out, \rows, \spare
        WRITE 2, \c, 1, \bits, \out, \rows, \spare
        WRITE 4, \d, 0, \bits, \out, \rows, \spare
        WRITE 8, \d, 1, \bits, \out, \rows, \spare
    end_if
.endm

// WRITE bit, entries, half: one entry into the regiment's list, and one more on its row.
.macro WRITE bit, entries, half, bits, out, rows, spare
    local.get \bits
    i32.const \bit
    i32.and
    if
        local.get \out
        local.get \entries
        v128.store64_lane 0, \half
        local.get \rows
        local.get \out
        i32.load16_u 2
        i32.const 6
        i32.shr_u
        i32.const 2
        i32.shl
        i32.add
        local.tee \spare
        local.get \spare
        i32.load 0
        i32.const 1
        i32.add
        i32.store 0
        LETC \out, \out, i32.add, i32, 8
    end_if
.endm

// COMMON out, offset: four copies of a number of the regiment.
.macro COMMON out, offset, regiment
    local.get \regiment
    v128.load32_splat \offset
    local.set \out
.endm

// MARCH: the body of `march`.
.macro MARCH part=0, regiment=1, last=2, body=3, end=4, form=5, out=6, rows=7, cells=8, sx=9, sy=10, down=11, bits=12, stand=13, busy=14, spare=15, x=16, y=17, vx=18, vy=19, what=20, free=21, lies=22, flies=23, shoots=24, fight=25, wx=26, wy=27, foes=28, danger=29, fx=30, fy=31, a=32, b=33, c=34, d=35, e=36, rx=37, ry=38, rc=39, rs=40, rw=41, rd=42, rv=43, dt=44, flee=45, order=46, color=47, figure=48, steps=49
    ADDRESS field
    i32.load 32
    local.get \part
    i32.const 12
    i32.shl
    i32.add
    local.tee \rows
    i32.const 0
    i32.const 4096
    memory.fill 0
    ADDRESS field
    i32.load 4
    local.get \part
    i32.const 15
    i32.shl
    i32.add
    local.set \body
    ADDRESS field
    i32.load 20
    local.get \part
    i32.const 11
    i32.shl
    i32.add
    local.tee \regiment
    i32.const 2048
    i32.add
    local.set \last
    ADDRESS field
    i32.load 8
    local.set \cells
    ADDRESS field
    v128.load32_splat 40
    local.set \steps
    ADDRESS field
    v128.load32_splat 80
    local.set \dt
    loop                                        // 32 regiments
        COMMON \rx, 0, \regiment
        COMMON \ry, 4, \regiment
        COMMON \rc, 8, \regiment
        COMMON \rs, 12, \regiment
        COMMON \rw, 16, \regiment
        COMMON \rd, 20, \regiment
        COMMON \rv, 24, \regiment
        COMMON \figure, 36, \regiment
        local.get \regiment
        v128.load32_splat 40
        i32.const 8
        i32x4.shl
        local.set \color
        local.get \regiment
        v128.load32_splat 44
        local.tee \a
        v128.const 1, 1, 1, 1
        v128.and
        i32x4.neg
        local.set \order
        local.get \a
        v128.const 2, 2, 2, 2
        v128.and
        v128.const 2, 2, 2, 2
        i32x4.eq
        local.set \flee
        // Where the numbers of the enemy stand in a cell depends on the own side: sx and sy bring the bytes with their
        // direction to the top of a lane, and down brings their number to its bottom.
        local.get \regiment
        i32.load 28
        if
            NUMBER \sx, i32, 24
            NUMBER \sy, i32, 16
            NUMBER \down, i32, 0
        else
            NUMBER \sx, i32, 8
            NUMBER \sy, i32, 0
            NUMBER \down, i32, 8
        end_if
        ADDRESS field
        i32.load 24
        local.get \regiment
        i32.load 32
        i32.const 11
        i32.shl
        i32.add
        local.set \form
        // The list of a regiment has room for all 256, so its place is known without asking anybody.
        ADDRESS field
        i32.load 28
        local.get \regiment
        ADDRESS field
        i32.load 20
        i32.sub
        i32.const 5
        i32.shl
        i32.add
        local.set \out
        NUMBER \stand, i32, 0
        NUMBER \busy, i32, 0
        local.get \body
        i32.const 1024
        i32.add
        local.set \end
        loop
            LOAD \x, v128.load, \body, 0
            LOAD \y, v128.load, \body, 0x400000
            LOAD \vx, v128.load, \body, 0x800000
            LOAD \vy, v128.load, \body, 0xC00000
            LOAD \what, v128.load, \body, 0x1000000
            WALK \what, \a, \free, \lies, \flies, \shoots, \form, \rw, \rd, \b, \rx, \rc, \rs, \x, \wx, \ry, \y, \wy, \c, \rv, \cells, \d, \down, \foes, \danger, \flee, \fight, \fx, \sx, \fy, \sy, \vx, \dt, \vy, \order
            STORE v128.store, \body, 0, \x
            STORE v128.store, \body, 0x400000, \y
            STORE v128.store, \body, 0x800000, \vx
            STORE v128.store, \body, 0xC00000, \vy
            STORE v128.store, \body, 0x1000000, \what
            local.get \stand
            local.get \d
            i32x4.bitmask
            i32.popcnt
            i32.add
            local.set \stand
            local.get \busy
            local.get \fight
            i32x4.bitmask
            i32.popcnt
            i32.add
            local.set \busy
            EVENTS \what, \lies, \flies, \shoots, \danger, \d, \x, \steps, \c, \foes, \fight, \bits, \body, \regiment
            LISTS \x, \a, \y, \b, \bits, \vx, \vy, \what, \e, \steps, \fight, \shoots, \lies, \flies, \figure, \fx, \rc, \color, \c, \free, \d, \out, \rows, \spare
            LETC \form, \form, i32.add, i32, 16
            local.get \body
            i32.const 16
            i32.add
            local.tee \body
            local.get \end
            i32.lt_u
            br_if 0
        end_loop
        STORE i32.store, \regiment, 56, \stand
        STORE i32.store, \regiment, 60, \busy
        local.get \regiment                     // how many entries: from the list's start to where it ends
        local.get \out
        ADDRESS field
        i32.load 28
        i32.sub
        local.get \regiment
        ADDRESS field
        i32.load 20
        i32.sub
        i32.const 5
        i32.shl
        i32.sub
        i32.const 3
        i32.shr_u
        i32.store 52
        local.get \regiment
        i32.const 64
        i32.add
        local.tee \regiment
        local.get \last
        i32.lt_u
        br_if 0
    end_loop
.endm

// void march(int32_t part): moves 32 regiments by one step, lists those of their soldiers that are in the picture, and
// counts on which rows of the picture they stand.
LOCAL_FUNCTION march, (i32) -> ()
    .local i32, i32, i32, i32, i32, i32, i32, i32, i32, i32, i32, i32, i32, i32, i32, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128
    MARCH
ENDFUNCTION march

// SORT: the body of `sort`.
.macro SORT part=0, rows=1, regiment=2, last=3, from=4, end=5, row=6, slot=7, out=8, entry=9
    ADDRESS field
    i32.load 32
    local.get \part
    i32.const 12
    i32.shl
    i32.add
    local.set \rows
    ADDRESS field
    i32.load 36
    local.set \out
    ADDRESS field
    i32.load 20
    local.get \part
    i32.const 11
    i32.shl
    i32.add
    local.tee \regiment
    i32.const 2048
    i32.add
    local.set \last
    loop
        ADDRESS field
        i32.load 28
        local.get \regiment
        ADDRESS field
        i32.load 20
        i32.sub
        i32.const 5
        i32.shl
        i32.add
        local.tee \from
        local.get \regiment
        i32.load 52
        i32.const 3
        i32.shl
        i32.add
        local.set \end
        block
            loop
                local.get \from
                local.get \end
                i32.ge_u
                br_if 1
                local.get \from
                i64.load 0
                local.set \entry
                local.get \rows
                local.get \from
                i32.load16_u 2
                i32.const 6
                i32.shr_u
                i32.const 2
                i32.shl
                i32.add
                local.tee \row
                i32.load 0
                local.set \slot
                local.get \row
                local.get \slot
                i32.const 1
                i32.add
                i32.store 0
                local.get \out
                local.get \slot
                i32.const 3
                i32.shl
                i32.add
                local.get \entry
                i64.store 0
                LETC \from, \from, i32.add, i32, 8
                br 0
            end_loop
        end_block
        local.get \regiment
        i32.const 64
        i32.add
        local.tee \regiment
        local.get \last
        i32.lt_u
        br_if 0
    end_loop
.endm

// void sort(int32_t part): puts the entries of 32 regiments where they belong in the sorted list. The part's table says for
// each row where its next entry goes, and no other part writes there.
LOCAL_FUNCTION sort, (i32) -> ()
    .local i32, i32, i32, i32, i32, i32, i32, i32, i64
    SORT
ENDFUNCTION sort

// Does one part of a job: see the list at the top.
LOCAL_FUNCTION part, (i32, i32) -> ()
    block
        block
            block
                block
                    local.get 0
                    br_table {0, 1, 2, 3}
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
        return
    end_block
    local.get 1
    CALL sort
ENDFUNCTION part

    CREW

// void tally(int32_t parts): turns the counts of `march` into places. Row after row and in it part after part, each count is
// replaced by the sum of all counts before it. So the entries of one row stay in the order of the soldiers, whichever thread
// was faster, and nobody flickers.
LOCAL_FUNCTION tally, (i32) -> ()
    .local i32, i32, i32, i32, i32, i32
    // 1 the sum, 2 the row in bytes, 3 the address, 4 the part, 5 a count, 6 the tables
    ADDRESS field
    i32.load 32
    local.set 6
    loop
        LET 3, 6, i32.add, 2
        NUMBER 4, i32, 0
        loop
            LOAD 5, i32.load, 3, 0
            STORE i32.store, 3, 0, 1
            LET 1, 1, i32.add, 5
            LETC 3, 3, i32.add, i32, 4096
            local.get 4
            i32.const 1
            i32.add
            local.tee 4
            local.get 0
            i32.lt_u
            br_if 0
        end_loop
        local.get 2
        i32.const 4
        i32.add
        local.tee 2
        i32.const 4096
        i32.lt_u
        br_if 0
    end_loop
    ADDRESS field
    local.get 1
    i32.store 44
ENDFUNCTION tally

// void feared(void): the heroes count too, on all cells around them. So whoever is near sees an enemy there, turns to them and
// fights, although no soldier stands on these cells.
LOCAL_FUNCTION feared, () -> ()
    .local i32, i32, i32, i32, i32, i32, i32, i32
    // 0 the hero, 1 where the list ends, 2 how far one is seen, 3 the row and 4 the last one, 5 the column and 6 the last one,
    // 7 the counter
    ADDRESS field
    i32.load 52
    local.tee 0
    ADDRESS field
    i32.load 56
    i32.const 4
    i32.shl
    i32.add
    local.set 1
    block
        loop
            local.get 0
            local.get 1
            i32.ge_u
            br_if 1
            LOAD 2, i32.load, 0, 8
            local.get 0
            f32.load 4
            i32.trunc_sat_f32_s
            i32.const 3
            i32.shr_s
            local.get 2
            i32.sub
            local.tee 3
            local.get 2
            i32.const 1
            i32.shl
            i32.add
            local.set 4
            loop
                local.get 0
                f32.load 0
                i32.trunc_sat_f32_s
                i32.const 3
                i32.shr_s
                local.get 2
                i32.sub
                local.tee 5
                local.get 2
                i32.const 1
                i32.shl
                i32.add
                local.set 6
                loop
                    ADDRESS field
                    i32.load 12
                    local.get 3
                    i32.const 1023              // at the paper's edge it goes on at the other side, but never beside the grid
                    i32.and
                    i32.const 12
                    i32.shl
                    i32.add
                    local.get 5
                    i32.const 2047
                    i32.and
                    i32.const 1
                    i32.shl
                    i32.add
                    local.tee 7
                    local.get 7
                    i32.load16_u 0
                    local.get 0
                    i32.load 12
                    i32.add
                    i32.store16 0
                    local.get 5
                    i32.const 1
                    i32.add
                    local.tee 5
                    local.get 6
                    i32.le_s
                    br_if 0
                end_loop
                local.get 3
                i32.const 1
                i32.add
                local.tee 3
                local.get 4
                i32.le_s
                br_if 0
            end_loop
            LETC 0, 0, i32.add, i32, 16
            br 0
        end_loop
    end_block
ENDFUNCTION feared

// ROOM offset, bytes: notes the address in local 1 in the field, and goes on by that many bytes.
.macro ROOM offset, bytes
    ADDRESS field
    local.get 1
    i32.store \offset
    LETC 1, 1, i32.add, i32, \bytes
.endm

// int32_t *begin(int32_t count): makes room for an army and its field. The page puts the regiments and the soldiers there.
//   count: how many, a multiple of 8192, up to 1,048,576.
// Returns the address of the numbers that describe it (see `field`), or 0 when there is not enough memory. Views of the
// memory that were made before are too short afterwards: make them again.
FUNCTION begin, (i32) -> (i32)
    .local i32, i32
    ADDRESS field
    i32.const 0
    i32.const 128
    memory.fill 0
    ADDRESS field
    local.get 0
    i32.store 0
    ADDRESS __heap_base
    i32.const 8256                              // room before the counters, whose neighbors are read too
    i32.add
    i32.const -64
    i32.and
    local.set 1
    ROOM 12, 0x402000                           // the counters, and as much room behind them
    ROOM 16, 0x200000                           // the dangers
    ROOM 20, 0x40000                            // the regiments
    ROOM 24, 0x4000                             // eight formations
    ROOM 48, 0x1000                             // 256 cuts
    ROOM 52, 0x1000                             // 256 heroes
    ROOM 32, 0x80000                            // rows for 128 parts
    ROOM 8, 0x1000000                           // the cells
    ROOM 28, 0x800000                           // the regiments' lists
    ROOM 36, 0x800000                           // the sorted list
    ROOM 4, 0x1400000                           // the soldiers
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
    ADDRESS field                               // from the counters to the cells, nothing may be left of another army
    i32.load 12
    i32.const 8192
    i32.sub
    i32.const 0
    ADDRESS field
    i32.load 8
    ADDRESS field
    i32.load 12
    i32.sub
    i32.const 8192
    i32.add
    memory.fill 0
    ADDRESS field
ENDFUNCTION begin

// void step(void): what happens between two pictures. All threads work on it, and then the sorted list is ready. The page
// writes the regiments, the cuts and their cells, what is to be seen, and the length of the step before.
FUNCTION step, () -> ()
    .local i32
    ADDRESS field
    ADDRESS field
    i32.load 40
    i32.const 1
    i32.add
    i32.store 40
    ADDRESS field
    i32.load 12
    i32.const 0
    i32.const 0x400000
    memory.fill 0
    ADDRESS field
    i32.load 0
    i32.const 13
    i32.shr_u
    local.set 0                                 // parts of 32 regiments
    i32.const 0
    local.get 0
    i32.const 3
    i32.shl
    CALL run
    CALL feared
    i32.const 1
    i32.const 1024
    CALL run
    i32.const 2
    local.get 0
    CALL run
    local.get 0
    CALL tally
    i32.const 3
    local.get 0
    CALL run
ENDFUNCTION step
