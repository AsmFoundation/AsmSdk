// =============================================================================
// pixels.wasm.s - a world of up to 33 million cells, and every one is a grain.
//
// A cell is one byte. Its upper five bits say what it is, its lower three give
// it a shade of its own, which it takes along wherever it falls. The kinds are
// numbered by weight:
//
//    0 fire      1 steam    2 smoke                          rise through the air
//    3 air
//    4 snow      5 oil      6 water      7 acid     8 lava
//    9 ash      10 sand    11 dirt      12 rubble  13 gold  14 shards  15 chips
//   16 grass    17 leaf    18 wood      19 cloth   20 earth 21 rock    22 brick
//   23 crystal  24 ore     25 ice       26 lamp    27 bone  28 hot rock
//   29 ember    30 window  31 bedrock                        16 and up stay put
//
// So all of falling is one question, asked of two cells above each other: is the
// upper one the heavier one? Then they change places. Sand sinks in water, smoke
// rises, oil swims, and no rule says a word about sand, smoke or oil.
//
// The world is cut into blocks of 2 x 2 cells that know nothing of each other.
// That is what makes it fast: 16 blocks fit into two SIMD registers, and every
// thread has blocks of its own. After each step the blocks begin one cell
// further, across or down or both, so nothing stays in one block for long. This
// way of cutting is known as the Margolus neighborhood.
//
// Most of a world lies still. It is also cut into chunks of 64 x 32 cells, and a
// chunk in which nothing could move for some steps is left out until something
// moves beside it.
// =============================================================================

    .include "words.inc"
    .include "crew.inc"

// The jobs that the threads do together. The numbers stand in `part` as well.
//   0 fall     one step: every grain that can fall, slide, flow or rise does so by one place
//   1 react    fires burn, lava turns water to steam, acid eats
//   2 fly      grains that an explosion threw move through the air and land
//   3 weigh    counts how much of each 16 x 16 block is solid
//   4 crumble  turns solid ground that hangs in the air into rubble

    BSS
    .p2align 6
world:                  // What all threads have to know, written by begin and by step.
    .skip 128
ENDDATA world           //   +0 width   +4 height   +8 bytes from one row to the next   +12 where cell (0, 0) is
                        //   +16 chunks across   +20 chunks down   +24 bytes from one row of the maps to the next
                        //   +28 the map of awake chunks   +32 how many bytes further the next map is: the moves
                        //   +36 the third map, chunks to draw again; the fourth has those with chemistry in them
                        //   +40 which step this is
                        //   +44 the flying grains   +48 the list for the graphics chip   +52 how many it has
                        //   +56 the weights, one byte a block   +60 bytes from one row of them to the next
                        //   +64 the box for the next flying grain   +68 a random number   +72 which picture this is
                        //   +76 the row of blocks from which on everything falls apart   +80 is the floor open?

// What stands in the way, or does not. All chances are out of 127.
    RODATA
    .p2align 4
tables:
    //    fire stm smk air  snow oil wat acd  lava ash snd drt  rub gld shd chp
    .byte    0,  0,  0,127,   30,110,127,110,   45, 60,127,120, 127,127,120, 90     // +0  how fast a kind falls
    .byte  110, 70, 50,127,  127, 50, 40, 35,   10,  0,  0,  0,   0,  0,  0,  0     // +16 how fast it lets another one pass
    .byte    0,  0,  0,127,   16,127,127,127,   60, 50, 90, 34,  52, 80, 90, 40     // +32 how readily it slides down a slope
    .byte    0,  0,  0,  0,    0,110,127,120,   30,  0,  0,  0,   0,  0,  0,  0     // +48 how fast it flows sideways
    .byte   40, 90, 90,  0,    0,  0,  0,  0,    0,  0,  0,  0,   0,  0,  0,  0     // +64 how fast it spreads under a ceiling
ENDDATA tables

// What a cell means to its neighbors, a bit for each cause: 1 heat, 2 it boils water, 4 water, 8 acid, 16 it throws
// flames, 32 acid can eat it.
    .p2align 4
signs:
    //    fire stm smk air  snow oil wat acd  lava ash snd drt  rub gld shd chp
    .byte    1,  0,  0,  0,    0,  0,  4,  8,    3, 32, 32, 32,  32, 32,  0, 32
    //    gras lef wod clo  eart roc bri cry   ore ice lmp bon  hot emb win bed
    .byte   32, 32, 32, 32,   32, 32, 32,  0,   32, 32,  0, 32,   2, 17,  0,  0
ENDDATA signs

// What becomes of a cell. For each cause: the chance that something happens, out of 127, for all 32 kinds, and what the
// cell is then, as a kind times 8. The seventh cause is time, and its chances are 8 times smaller.
    .p2align 4
chemistry:
    // 1 heat: snow and ice melt, and what burns burns. Wood glows first.
    .byte    0,  0,  0,  0,   40, 90,  0,  0,    0,  0,  0,  0,   0,  0,  0, 60
    .byte   34, 26,  5, 40,    0,  0,  0,  0,    0, 12,  0,  0,   0,  0,  0,  0
    .byte    0,  0,  0,  0,   48,  0,  0,  0,    0,  0,  0,  0,   0,  0,  0,  0
    .byte    0,232,232,  0,    0,  0,  0,  0,    0, 48,  0,  0,   0,  0,  0,  0
    // 2 lava and hot rock: water boils
    .byte    0,  0,  0,  0,  100,  0, 60, 30,    0,  0,  0,  0,   0,  0,  0,  0
    .byte    0,  0, 40,  0,    0,  0,  0,  0,    0, 50,  0,  0,   0,  0,  0,  0
    .byte    0,  0,  0,  0,    8,  0,  8,  8,    0,  0,  0,  0,   0,  0,  0,  0
    .byte    0,  0,232,  0,    0,  0,  0,  0,    0, 48,  0,  0,   0,  0,  0,  0
    // 4 water: fires go out, lava becomes rock
    .byte  120,  0,  0,  0,    0,  0,  0,  0,   40,  0,  0,  0,   0,  0,  0,  0
    .byte    0,  0,  0,  0,    0,  0,  0,  0,    0,  0,  0,  0,  30, 50,  0,  0
    .byte    8,  0,  0,  0,    0,  0,  0,  0,  224,  0,  0,  0,   0,  0,  0,  0
    .byte    0,  0,  0,  0,    0,  0,  0,  0,    0,  0,  0,  0, 168, 72,  0,  0
    // 8 acid: eats most things
    .byte    0,  0,  0,  0,    0,  0,  0,  0,    0, 50, 24, 40,  16,  6,  0, 40
    .byte   60, 60, 30, 60,   26, 10,  8,  0,    6, 20,  0, 18,  10, 30,  0,  0
    .byte    0,  0,  0,  0,    0,  0,  0,  0,    0, 24, 24, 24,  24, 24,  0, 24
    .byte   24, 24, 24, 24,   24, 24, 24,  0,   24, 24,  0, 24,  24, 24,  0,  0
    // 16 glowing wood: flames come out of it
    .byte    0,  0,  0,  7,    0,  0,  0,  0,    0,  0,  0,  0,   0,  0,  0,  0
    .byte    0,  0,  0,  0,    0,  0,  0,  0,    0,  0,  0,  0,   0,  0,  0,  0
    .byte    0,  0,  0,  0,    0,  0,  0,  0,    0,  0,  0,  0,   0,  0,  0,  0
    .byte    0,  0,  0,  0,    0,  0,  0,  0,    0,  0,  0,  0,   0,  0,  0,  0
    // 32 something to eat: acid goes up in smoke over it
    .byte    0,  0,  0,  0,    0,  0,  0,  9,    0,  0,  0,  0,   0,  0,  0,  0
    .byte    0,  0,  0,  0,    0,  0,  0,  0,    0,  0,  0,  0,   0,  0,  0,  0
    .byte    0,  0,  0,  0,    0,  0,  0, 16,    0,  0,  0,  0,   0,  0,  0,  0
    .byte    0,  0,  0,  0,    0,  0,  0,  0,    0,  0,  0,  0,   0,  0,  0,  0
    // time: fire ends, smoke clears, steam becomes rain, embers fall to ash, hot rock cools. The cell's shade is added to
    // what it becomes, so 22 is smoke for the shades 0 and 1 and air for all others: every fourth flame leaves smoke.
    .byte  110,  7, 11,  0,    0,  0,  0,  1,    0,  0,  0,  0,   0,  0,  0,  0
    .byte    0,  0,  0,  0,    0,  0,  0,  0,    0,  0,  0,  0,   3,  7,  0,  0
    .byte   22, 48, 24,  0,    0,  0,  0, 24,    0,  0,  0,  0,   0,  0,  0,  0
    .byte    0,  0,  0,  0,    0,  0,  0,  0,    0,  0,  0,  0, 168, 72,  0,  0
ENDDATA chemistry

// What each kind becomes when it breaks, as a kind times 8. Bedrock never does, and what is loose stays what it is.
    .p2align 4
broken:
    .byte    0,  8, 16, 24,   32, 40, 48, 56,   64, 72, 80, 88,  96,104,112,120
    .byte  120,120,120,120,   88, 96, 96,112,  104, 32,  0, 96,  96, 72,112,248
ENDDATA broken

// Which causes a kind takes notice of, in the bits of `signs`. begin works it out from the chances.
    BSS
    .p2align 4
cares:
    .skip 32
ENDDATA cares

// ----------------------------------------------------------------------------------------------------- falling

// PAIR out, a: exchanges the two cells of every block.
.macro PAIR out, a
    local.get \a
    local.get \a
    i8x16.shuffle 1, 0, 3, 2, 5, 4, 7, 6, 9, 8, 11, 10, 13, 12, 15, 14
    local.set \out
.endm

// SEED dice, chunk, extra: random numbers that depend on the chunk, on the step and on nothing else. So a world goes
// the same way however many threads there are.
.macro SEED dice, chunk, extra
    ADDRESS world
    i32.load 40
    i32.const 0x9E3779B1
    i32.mul
    local.get \chunk
    i32.const 0x85EBCA6B
    i32.mul
    i32.xor
    i32.const \extra
    i32.add
    i32x4.splat
    v128.const 0x2545F491, 0x6C8E9CF5, 0x1B873593, 0x5BD1E995
    v128.xor
    v128.const 0x2C1B3C6D, 0x297A2D39, 0x85EBCA77, 0x27D4EB2F
    i32x4.mul
    v128.const 0x10000, 0x10000, 0x10000, 0x10000
    v128.or                             // never 0
    local.set \dice
.endm

// SPREAD sort, cells, kind: sideways, for one of the two rows. A liquid flows when it has something under it, and a gas when
// it is under something. The lowest bit of a cell's shade is the way it goes: 1 is to the right. It turns around where
// the way ends, at anything heavier for a liquid and at anything solid for a gas.
.macro SPREAD sort, cells, kind, kup, klow, by, kby, can, where, t, could, roll, one, side
    PAIR \by, \cells
    PAIR \kby, \kind
    local.get \can
    local.get \kup
    local.get \klow
    i8x16.gt_s
    v128.andnot                         // it would rather fall, or rise
    local.get \cells
    local.get \side
    v128.xor
    local.get \one
    v128.and
    local.get \one
    i8x16.eq                            // its way leads to the other cell of this block
    v128.and
    local.set \can
    local.get \kby
.ifc \sort,liquid
    local.get \kind
.else
    v128.const 0x0F0F0F0F, 0x0F0F0F0F, 0x0F0F0F0F, 0x0F0F0F0F
.endif
    i8x16.gt_s
    local.tee \where                    // the way ends here
    local.get \can
    v128.and
    local.tee \t
    local.get \could
    v128.or
    local.set \could
    local.get \t
    v128.const 0, 0, 0, 0
    i8x16.gt_s
    local.get \one
    v128.and
    local.get \cells
    v128.xor
    local.set \cells
.ifc \sort,liquid
    local.get \kind
    local.get \kby
    i8x16.gt_s
.else
    local.get \kby
    local.get \kind
    i8x16.gt_s
    local.get \where
    v128.andnot
.endif
    local.get \can
    v128.and
    local.tee \where                    // the way is free here
    local.get \could
    v128.or
    local.set \could
    local.get \where
    local.get \roll
    local.get \roll
    i8x16.shuffle 11, 12, 13, 14, 15, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10
    i8x16.gt_s
    local.set \where
    PAIR \t, \where
    LET \where, \where, v128.or, \t
    local.get \by
    local.get \cells
    local.get \where
    v128.bitselect
    local.set \cells
.endm

// FALL: the body of `fall`. up and low are the two rows of the blocks, kup and klow their kinds; by and kby are the cells
// beside or across. `where` says which lanes change places, and `could` which ones would if chance allowed it.
.macro FALL row=0, chunk=1, last=2, first=3, top=4, bottom=5, stride=6, lines=7, lanes=8, up=9, low=10, kup=11, klow=12, by=13, kby=14, can=15, where=16, t=17, could=18, dice=19, roll=20, falls=21, gives=22, slides=23, flows=24, drifts=25, one=26, side=27, before=28, edge=29
    ADDRESS world
    i32.load 8
    local.set \stride
    ADDRESS world
    i32.load 28
    local.get \row
    ADDRESS world
    i32.load 24
    i32.mul
    i32.add
    local.tee \chunk
    ADDRESS world
    i32.load 16
    i32.add
    local.set \last
    // The first cell of the first block. Down, the blocks begin one cell later in every other step. Across, they do so
    // for two steps out of four: only then does a drop that has moved to the right find room to the right again.
    ADDRESS world
    i32.load 12
    local.get \row
    i32.const 5
    i32.shl
    ADDRESS world
    i32.load 40
    i32.const 1
    i32.and
    i32.add
    local.get \stride
    i32.mul
    i32.add
    ADDRESS world
    i32.load 40
    i32.const 1
    i32.add
    i32.const 1
    i32.shr_u
    i32.const 1
    i32.and
    i32.add
    local.set \first
    ADDRESS tables
    local.set \lanes
    LOAD \falls, v128.load, \lanes, 0
    LOAD \gives, v128.load, \lanes, 16
    LOAD \slides, v128.load, \lanes, 32
    LOAD \flows, v128.load, \lanes, 48
    LOAD \drifts, v128.load, \lanes, 64
    NUMBER \one, v128, "0x01010101, 0x01010101, 0x01010101, 0x01010101"
    NUMBER \side, v128, "0x01000100, 0x01000100, 0x01000100, 0x01000100"
    loop                                        // every chunk of the row
        local.get \chunk
        i32.load8_u 0
        if
            SEED \dice, \chunk, 0
            NUMBER \could, v128, "0, 0, 0, 0"
            MOVE \top, \first
            NUMBER \lines, i32, 16
            loop                                // sixteen rows of blocks
                local.get \lines
                i32.const 1
                i32.eq
                if                              // the last row is counted by itself: it touches the chunk below
                    MOVE \before, \could
                    NUMBER \could, v128, "0, 0, 0, 0"
                end_if
                LET \bottom, \top, i32.add, \stride
                NUMBER \lanes, i32, 4
                loop                            // eight blocks
                    LOAD \up, v128.load, \top
                    LOAD \low, v128.load, \bottom
                    LETC \kup, \up, i8x16.shr_u, i32, 3
                    LETC \klow, \low, i8x16.shr_u, i32, 3
                    PAIR \kby, \kup
                    local.get \kup
                    local.get \klow
                    v128.xor
                    local.get \kup
                    local.get \kby
                    v128.xor
                    v128.or
                    v128.any_true
                    if                          // four cells of one kind have nothing to exchange
                        CHANCE \dice, \t
                        local.get \dice
                        v128.const 0x7F7F7F7F, 0x7F7F7F7F, 0x7F7F7F7F, 0x7F7F7F7F
                        v128.and
                        local.set \roll

                        // Straight down.
                        LOOK \can, \falls, \kup
                        LOOK \t, \gives, \klow
                        LET \can, \can, i8x16.min_u, \t
                        LET \where, \kup, i8x16.gt_s, \klow
                        LET \t, \where, v128.and, \can
                        LET \could, \could, v128.or, \t
                        LET \t, \can, i8x16.gt_s, \roll
                        LET \where, \where, v128.and, \t
                        SWAP \up, \low, \where, \t
                        SWAP \kup, \klow, \where, \t

                        // Down a slope, across the block. The way leads past the cell beside, which has to be lighter
                        // too. A gas goes the same way up, and squeezes past anything.
                        PAIR \by, \low
                        PAIR \kby, \klow
                        LOOK \can, \slides, \kup
                        LOOK \t, \gives, \kby
                        LET \can, \can, i8x16.min_u, \t
                        PAIR \t, \kup
                        LET \t, \kup, i8x16.gt_s, \t
                        v128.const 0x03030303, 0x03030303, 0x03030303, 0x03030303
                        local.get \kby
                        i8x16.gt_s
                        local.get \t
                        v128.or
                        local.get \kup
                        local.get \kby
                        i8x16.gt_s
                        v128.and
                        local.set \where
                        LET \t, \where, v128.and, \can
                        LET \could, \could, v128.or, \t
                        local.get \can
                        local.get \roll
                        local.get \roll
                        i8x16.shuffle 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 0, 1, 2, 3, 4
                        i8x16.gt_s
                        local.get \where
                        v128.and
                        local.set \where
                        SWAP \up, \by, \where, \t
                        SWAP \kup, \kby, \where, \t
                        PAIR \low, \by
                        PAIR \klow, \kby

                        // Sideways.
                        LOOK \can, \flows, \kup
                        local.get \can
                        v128.any_true
                        if
                            SPREAD liquid, \up, \kup, \kup, \klow, \by, \kby, \can, \where, \t, \could, \roll, \one, \side
                        end_if
                        LOOK \can, \drifts, \klow
                        local.get \can
                        v128.any_true
                        if
                            SPREAD gas, \low, \klow, \kup, \klow, \by, \kby, \can, \where, \t, \could, \roll, \one, \side
                        end_if
                        STORE v128.store, \top, 0, \up
                        STORE v128.store, \bottom, 0, \low
                    end_if
                    LETC \top, \top, i32.add, i32, 16
                    LETC \bottom, \bottom, i32.add, i32, 16
                    local.get \lanes
                    i32.const 1
                    i32.sub
                    local.tee \lanes
                    br_if 0
                end_loop
                local.get \lines
                i32.const 16
                i32.eq
                if                              // and so is the first, for the chunk above
                    MOVE \edge, \could
                end_if
                LET \top, \bottom, i32.add, \stride
                LETC \top, \top, i32.sub, i32, 64
                local.get \lines
                i32.const 1
                i32.sub
                local.tee \lines
                br_if 0
            end_loop
            // Bit 0: something is not at rest here. Bit 1: in the first row. Bit 2: in the last one.
            local.get \chunk
            ADDRESS world
            i32.load 32
            i32.add
            local.get \could
            local.get \before
            v128.or
            v128.any_true
            local.get \edge
            v128.any_true
            i32.const 1
            i32.shl
            i32.or
            local.get \could
            v128.any_true
            i32.const 2
            i32.shl
            i32.or
            i32.store8 0
        end_if
        LETC \first, \first, i32.add, i32, 64
        local.get \chunk
        i32.const 1
        i32.add
        local.tee \chunk
        local.get \last
        i32.lt_u
        br_if 0
    end_loop
.endm

// void fall(int32_t row): one step of falling for a row of chunks. Chunks that sleep are left out.
LOCAL_FUNCTION fall, (i32) -> ()
    .local i32, i32, i32, i32, i32, i32, i32, i32, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128
    FALL
ENDFUNCTION fall

// ---------------------------------------------------------------------------------------------- what is awake

// AROUND: sixteen entries of the map of moves with those to the left and right of them, on the stack.
.macro AROUND moved
    local.get \moved
    v128.load 0
    local.get \moved
    v128.load 1
    v128.or
    local.get \moved
    v128.load 2
    v128.or
.endm

// WAKE: the body of `wake`. A chunk is awake for six more steps when something could move in it or beside it. Six and
// not one, because the blocks take four steps to begin at every place. What moves in the middle of a chunk wakes no
// chunk above or below: one cloud of smoke would keep the whole sky awake.
.macro WAKE entry=0, last=1, row=2, width=3, apart=4, moved=5, m=6
    ADDRESS world
    i32.load 24
    local.set \width
    ADDRESS world
    i32.load 32
    local.set \apart
    ADDRESS world
    i32.load 20
    local.set \row
    ADDRESS world
    i32.load 28
    local.set \entry
    loop                                        // every row of the maps
        LET \last, \entry, i32.add, \width
        LETC \last, \last, i32.sub, i32, 32
        loop                                    // sixteen chunks
            local.get \entry
            local.get \apart
            i32.add
            i32.const 1
            i32.sub
            local.get \width
            i32.sub
            local.set \moved                    // the row above, one to the left
            AROUND \moved
            v128.const 0x04040404, 0x04040404, 0x04040404, 0x04040404
            v128.and
            LET \moved, \moved, i32.add, \width
            AROUND \moved
            v128.const 0x01010101, 0x01010101, 0x01010101, 0x01010101
            v128.and
            v128.or
            LET \moved, \moved, i32.add, \width
            AROUND \moved
            v128.const 0x02020202, 0x02020202, 0x02020202, 0x02020202
            v128.and
            v128.or
            local.set \m
            local.get \entry
            local.get \entry
            v128.load 0
            v128.const 0x01010101, 0x01010101, 0x01010101, 0x01010101
            i8x16.sub_sat_u
            local.get \m
            v128.const 0, 0, 0, 0
            i8x16.ne
            v128.const 0x06060606, 0x06060606, 0x06060606, 0x06060606
            v128.and
            i8x16.max_u
            v128.store 0
            // All that moved has to be drawn again. A block on the border belongs to the chunk to its left and above it, so
            // a chunk's own cells may have been moved by those two as well.
            local.get \entry
            local.get \apart
            i32.add
            local.get \apart
            i32.add
            local.get \entry
            local.get \apart
            i32.add
            local.get \apart
            i32.add
            v128.load 0
            local.get \moved
            local.get \width
            i32.sub
            local.tee \moved
            v128.load 0
            local.get \moved
            v128.load 1
            v128.or
            v128.const 0x01010101, 0x01010101, 0x01010101, 0x01010101
            v128.and
            v128.or
            local.get \moved
            local.get \width
            i32.sub
            local.tee \moved
            v128.load 0
            local.get \moved
            v128.load 1
            v128.or
            v128.const 0x04040404, 0x04040404, 0x04040404, 0x04040404
            v128.and
            v128.or
            v128.store 0
            local.get \entry
            i32.const 16
            i32.add
            local.tee \entry
            local.get \last
            i32.lt_u
            br_if 0
        end_loop
        LETC \entry, \last, i32.add, i32, 32
        local.get \row
        i32.const 1
        i32.sub
        local.tee \row
        br_if 0
    end_loop
    ADDRESS world
    i32.load 28
    local.get \apart
    i32.add
    i32.const 0
    ADDRESS world
    i32.load 20
    local.get \width
    i32.mul
    memory.fill 0
.endm

// void wake(void): decides from the last step's movements which chunks take part in the next one.
LOCAL_FUNCTION wake, () -> ()
    .local i32, i32, i32, i32, i32, i32, v128
    WAKE
ENDFUNCTION wake

// -------------------------------------------------------------------------------------------------- chemistry

// LOOK32 out, table, offset, second, kind, high: sixteen lookups at once in a table of 32 bytes, which are two tables of
// sixteen. high is kind - 16: an index that is out of range for one of the tables finds 0 there.
.macro LOOK32 out, table, offset, second, kind, high
    local.get \table
    v128.load \offset
    local.get \kind
    i8x16.swizzle
    local.get \table
    v128.load \second
    local.get \high
    i8x16.swizzle
    v128.or
    local.set \out
.endm

// SIGN out, low, high, t: what sixteen cells on the stack mean to their neighbors. low and high are the table's halves.
.macro SIGN out, low, high, t
    i32.const 3
    i8x16.shr_u
    local.set \t
    local.get \low
    local.get \t
    i8x16.swizzle
    local.get \high
    local.get \t
    v128.const 0x10101010, 0x10101010, 0x10101010, 0x10101010
    i8x16.sub
    i8x16.swizzle
    v128.or
    local.set \out
.endm

// RULE at, bits: one cause and what comes of it. `at` is its place in the chemistry, `bits` its bit in every lane.
.macro RULE at, bits, around, kind, high, roll, cell, table, where, t
    ADDRESS chemistry+\at
    local.set \table
    LOOK32 \where, \table, 0, 16, \kind, \high
    local.get \where
    local.get \roll
    i8x16.gt_s
    local.get \around
    v128.const \bits, \bits, \bits, \bits
    v128.and
    v128.const \bits, \bits, \bits, \bits
    i8x16.eq
    v128.and
    local.tee \where
    v128.any_true
    if
        LOOK32 \t, \table, 32, 48, \kind, \high
        BECOME \cell, \t, \where
    end_if
.endm

// BECOME cell, next, where: cells take a new kind and keep their shade, which is added to it.
.macro BECOME cell, next, where
    local.get \cell
    v128.const 0x07070707, 0x07070707, 0x07070707, 0x07070707
    v128.and
    local.get \next
    i8x16.add
    local.get \cell
    local.get \where
    v128.bitselect
    local.set \cell
.endm

// REACT: the body of `react`. It goes down a chunk in columns of sixteen cells, so that what is below one row is known
// already when it is the row's turn.
.macro REACT row=0, chunk=1, last=2, first=3, near=4, stride=5, lines=6, lanes=7, table=8, cell=9, was=10, above=11, here=12, below=13, around=14, kind=15, high=16, t=17, where=18, dice=19, roll=20, change=21, slow=22, sign1=23, sign2=24, tend=25
    ADDRESS world
    i32.load 8
    local.set \stride
    ADDRESS world
    i32.load 28
    local.get \row
    ADDRESS world
    i32.load 24
    i32.mul
    i32.add
    local.tee \chunk
    ADDRESS world
    i32.load 16
    i32.add
    local.set \last
    ADDRESS world
    i32.load 12
    local.get \row
    i32.const 5
    i32.shl
    local.get \stride
    i32.mul
    i32.add
    i32.const 1                                 // one to the left: an offset in an instruction cannot be negative
    i32.sub
    local.set \first
    ADDRESS signs
    local.set \table
    LOAD \sign1, v128.load, \table, 0
    LOAD \sign2, v128.load, \table, 16
    loop                                        // every chunk of the row
        // Embers glow in chunks where nothing moves. So there is a map of the chunks with something that burns, cools or
        // eats, and a chunk takes part when it or a neighbor is in it. The rows beside this one do not change now: they
        // have their turn in the next picture.
        local.get \chunk
        i32.load8_u 0
        local.get \chunk
        ADDRESS world
        i32.load 32
        i32.const 3
        i32.mul
        i32.add
        local.tee \table
        i32.load8_u 0
        i32.or
        local.get \table
        i32.load8_u 1
        i32.or
        local.get \table
        i32.const 1
        i32.sub
        i32.load8_u 0
        i32.or
        local.get \table
        ADDRESS world
        i32.load 24
        i32.add
        i32.load8_u 0
        i32.or
        local.get \table
        ADDRESS world
        i32.load 24
        i32.sub
        i32.load8_u 0
        i32.or
        if
            SEED \dice, \chunk, 0x51ED270B
            NUMBER \change, v128, "0, 0, 0, 0"
            NUMBER \tend, v128, "0, 0, 0, 0"
            NUMBER \lanes, i32, 0
            loop                                // four columns of sixteen cells
                LET \near, \first, i32.add, \lanes
                local.get \near
                local.get \stride
                i32.sub
                v128.load 1
                SIGN \above, \sign1, \sign2, \t
                local.get \near
                v128.load 1
                SIGN \here, \sign1, \sign2, \t
                NUMBER \lines, i32, 32
                loop
                    local.get \near
                    local.get \stride
                    i32.add
                    v128.load 1
                    SIGN \below, \sign1, \sign2, \t
                    local.get \near
                    v128.load 0
                    SIGN \around, \sign1, \sign2, \t
                    local.get \near
                    v128.load 2
                    SIGN \where, \sign1, \sign2, \t
                    local.get \around
                    local.get \where
                    v128.or
                    local.get \above
                    v128.or
                    local.get \below
                    v128.or
                    local.set \around
                    LOAD \cell, v128.load, \near, 1
                    LETC \kind, \cell, i8x16.shr_u, i32, 3
                    local.get \kind
                    v128.const 0x10101010, 0x10101010, 0x10101010, 0x10101010
                    i8x16.sub
                    local.set \high
                    ADDRESS chemistry
                    local.set \table
                    LOOK32 \slow, \table, 384, 400, \kind, \high
                    ADDRESS cares
                    local.set \table
                    LOOK32 \t, \table, 0, 16, \kind, \high
                    local.get \t
                    local.get \around
                    v128.and
                    local.get \slow
                    v128.or
                    local.tee \t
                    local.get \tend
                    v128.or
                    local.set \tend
                    local.get \t
                    v128.any_true
                    if                          // most cells have nothing to do with their neighbors
                        MOVE \was, \cell
                        CHANCE \dice, \t
                        local.get \dice
                        v128.const 0x7F7F7F7F, 0x7F7F7F7F, 0x7F7F7F7F, 0x7F7F7F7F
                        v128.and
                        local.set \roll
                        RULE 0, 0x01010101, \around, \kind, \high, \roll, \cell, \table, \where, \t
                        RULE 64, 0x02020202, \around, \kind, \high, \roll, \cell, \table, \where, \t
                        RULE 128, 0x04040404, \around, \kind, \high, \roll, \cell, \table, \where, \t
                        RULE 192, 0x08080808, \around, \kind, \high, \roll, \cell, \table, \where, \t
                        RULE 256, 0x10101010, \around, \kind, \high, \roll, \cell, \table, \where, \t
                        RULE 320, 0x20202020, \around, \kind, \high, \roll, \cell, \table, \where, \t
                        // Time. Its chances are 8 times smaller: three more bits have to be 0.
                        local.get \slow
                        local.get \roll
                        i8x16.gt_s
                        local.get \dice
                        local.get \dice
                        i8x16.shuffle 7, 8, 9, 10, 11, 12, 13, 14, 15, 0, 1, 2, 3, 4, 5, 6
                        v128.const 0x38383838, 0x38383838, 0x38383838, 0x38383838
                        v128.and
                        v128.const 0, 0, 0, 0
                        i8x16.eq
                        v128.and
                        local.set \where
                        ADDRESS chemistry
                        local.set \table
                        LOOK32 \t, \table, 416, 432, \kind, \high
                        BECOME \cell, \t, \where
                        STORE v128.store, \near, 1, \cell
                        local.get \cell
                        local.get \was
                        v128.xor
                        local.get \change
                        v128.or
                        local.set \change
                    end_if
                    MOVE \above, \here
                    MOVE \here, \below
                    LET \near, \near, i32.add, \stride
                    local.get \lines
                    i32.const 1
                    i32.sub
                    local.tee \lines
                    br_if 0
                end_loop
                local.get \lanes
                i32.const 16
                i32.add
                local.tee \lanes
                i32.const 64
                i32.lt_u
                br_if 0
            end_loop
            local.get \chunk
            ADDRESS world
            i32.load 32
            i32.const 3
            i32.mul
            i32.add
            local.get \tend
            v128.any_true
            i32.store8 0
            local.get \change
            v128.any_true
            if                                  // what has changed may fall now, and its neighbors, too
                local.get \chunk
                ADDRESS world
                i32.load 32
                i32.add
                i32.const 7
                i32.store8 0
            end_if
        end_if
        LETC \first, \first, i32.add, i32, 64
        local.get \chunk
        i32.const 1
        i32.add
        local.tee \chunk
        local.get \last
        i32.lt_u
        br_if 0
    end_loop
.endm

// void react(int32_t row): fire, water, acid and time, once for a row of chunks. A cell looks at its four neighbors and
// changes only itself, so the threads need not agree on anything. Each row has its turn in every other picture.
LOCAL_FUNCTION react, (i32) -> ()
    .local i32, i32, i32, i32, i32, i32, i32, i32, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128, v128
    local.get 0
    ADDRESS world
    i32.load 72
    i32.xor
    i32.const 1
    i32.and
    if
        return
    end_if
    REACT
ENDFUNCTION react

// ---------------------------------------------------------------------------------------------- what holds up

// void weigh(int32_t row): how many cells of each 16 x 16 block stay put, for one row of blocks. The highest bit of a
// cell says whether it does, and i8x16.bitmask collects sixteen of them.
LOCAL_FUNCTION weigh, (i32) -> ()
    .local i32, i32, i32, i32, i32, i32
    // 1 the block's first cell, 2 where its weight goes, 3 the end of the row, 4 a cell's address, 5 rows to go, 6 the sum
    ADDRESS world
    i32.load 12
    local.get 0
    i32.const 4
    i32.shl
    ADDRESS world
    i32.load 8
    i32.mul
    i32.add
    local.tee 1
    ADDRESS world
    i32.load 0
    i32.add
    local.set 3
    ADDRESS world
    i32.load 56
    local.get 0
    ADDRESS world
    i32.load 60
    i32.mul
    i32.add
    local.set 2
    loop
        local.get 1
        local.set 4
        i32.const 16
        local.set 5
        i32.const 0
        local.set 6
        loop
            local.get 4
            v128.load 0
            i8x16.bitmask
            i32.popcnt
            local.get 6
            i32.add
            local.set 6
            local.get 4
            ADDRESS world
            i32.load 8
            i32.add
            local.set 4
            local.get 5
            i32.const 1
            i32.sub
            local.tee 5
            br_if 0
        end_loop
        local.get 2
        local.get 6
        i32.const 127                           // 256 cells are 127, and one cell is not 0: seven bits are enough
        i32.mul
        i32.const 255
        i32.add
        i32.const 8
        i32.shr_u
        i32.store8 0
        local.get 2
        i32.const 1
        i32.add
        local.set 2
        local.get 1
        i32.const 16
        i32.add
        local.tee 1
        local.get 3
        i32.lt_u
        br_if 0
    end_loop
ENDFUNCTION weigh

// VISIT neighbor, block, end: puts a block on the list when it is solid enough to hold and has not been there yet. A
// weight's highest bit says that the block holds.
.macro VISIT neighbor, block, end
    local.get \block
    \neighbor
    i32.add
    i32.load8_u 0
    i32.const 16
    i32.sub
    i32.const 112
    i32.lt_u                                    // 16 to 127, so neither thin air nor a block that was here before
    if
        local.get \block
        \neighbor
        i32.add
        local.get \block
        \neighbor
        i32.add
        i32.load8_u 0
        i32.const 0x80
        i32.or
        i32.store8 0
        local.get \end
        local.get \block
        \neighbor
        i32.add
        i32.store 0
        local.get \end
        i32.const 4
        i32.add
        local.set \end
    end_if
.endm

// void support(void): finds the solid blocks that hold. The ground holds, and whatever touches something that holds does
// too. It goes from block to block like water through a maze. What it never reaches hangs in the air.
LOCAL_FUNCTION support, () -> ()
    .local i32, i32, i32, i32, i32
    // 0 the next block on the list, 1 the list's end, 2 a block, 3 bytes from one row of blocks to the next, 4 a count
    ADDRESS world
    i32.load 60
    local.set 3
    ADDRESS world                               // the list is behind the weights, which have a row to spare on each side
    i32.load 56
    ADDRESS world
    i32.load 4
    i32.const 4
    i32.shr_u
    i32.const 2
    i32.add
    local.get 3
    i32.mul
    i32.add
    i32.const -4
    i32.and
    local.tee 0
    local.set 1
    // It begins in the row under the world, which is bedrock and holds.
    ADDRESS world
    i32.load 56
    ADDRESS world
    i32.load 4
    i32.const 4
    i32.shr_u
    local.get 3
    i32.mul
    i32.add
    local.tee 2
    i32.const 127
    ADDRESS world
    i32.load 16
    i32.const 2
    i32.shl
    local.tee 4
    memory.fill 0
    loop
        VISIT "i32.const 0", 2, 1
        local.get 2
        i32.const 1
        i32.add
        local.set 2
        local.get 4
        i32.const 1
        i32.sub
        local.tee 4
        br_if 0
    end_loop
    block
        loop
            local.get 0
            local.get 1
            i32.ge_u
            br_if 1
            local.get 0
            i32.load 0
            local.set 2
            local.get 0
            i32.const 4
            i32.add
            local.set 0
            i32.const 0
            local.get 3
            i32.sub
            local.set 4
            VISIT "local.get 4", 2, 1           // above
            VISIT "i32.const -1", 2, 1
            VISIT "i32.const 1", 2, 1
            VISIT "local.get 3", 2, 1           // below
            br 0
        end_loop
    end_block
ENDFUNCTION support

// CRUMBLE: the body of `crumble`. `block` is the address of a block's weight, `cell` that of its cells.
.macro CRUMBLE row=0, block=1, last=2, cell=3, at=4, lines=5, wide=6, line=7, loose=8, dice=9, was=10, kind=11, high=12, t=13, table=14
    ADDRESS world
    i32.load 60
    local.set \wide
    ADDRESS world
    i32.load 56
    local.get \row
    local.get \wide
    i32.mul
    i32.add
    local.tee \block
    ADDRESS world
    i32.load 0
    i32.const 4
    i32.shr_u
    i32.add
    local.set \last
    ADDRESS world
    i32.load 12
    local.get \row
    i32.const 4
    i32.shl
    ADDRESS world
    i32.load 8
    i32.mul
    i32.add
    local.set \cell
    // From the row that the page has named on, everything falls apart. That is how a world ends.
    local.get \row
    ADDRESS world
    i32.load 76
    i32.ge_s
    local.set \loose
    ADDRESS broken
    local.set \table
    loop
        // A block falls apart when it has something solid, does not hold and is not beside one that does.
        local.get \block
        i32.load8_u 0
        i32.const 0
        i32.ne
        local.get \block
        i32.load8_u 0
        local.get \block
        i32.const 1
        i32.sub
        i32.load8_u 0
        i32.or
        local.get \block
        i32.load8_u 1
        i32.or
        local.get \block
        local.get \wide
        i32.add
        i32.load8_u 0
        i32.or
        local.get \block
        local.get \wide
        i32.sub
        i32.load8_u 0
        i32.or
        i32.const 0x80
        i32.and
        i32.eqz
        local.get \loose
        i32.or
        i32.and
        if
            SEED \dice, \block, 0x1E35A7BD
            MOVE \at, \cell
            NUMBER \lines, i32, 16
            loop
                LOAD \was, v128.load, \at
                LETC \kind, \was, i8x16.shr_u, i32, 3
                local.get \kind
                v128.const 0x10101010, 0x10101010, 0x10101010, 0x10101010
                i8x16.sub
                local.set \high
                LOOK32 \t, \table, 0, 16, \kind, \high
                CHANCE \dice, \kind
                local.get \at
                local.get \was
                v128.const 0x07070707, 0x07070707, 0x07070707, 0x07070707
                v128.and
                local.get \t
                v128.or
                local.get \was
                local.get \dice
                v128.const 0xD0D0D0D0, 0xD0D0D0D0, 0xD0D0D0D0, 0xD0D0D0D0
                i8x16.lt_s                      // a third of them at a time
                v128.bitselect
                v128.store 0
                local.get \at
                ADDRESS world
                i32.load 8
                i32.add
                local.set \at
                local.get \lines
                i32.const 1
                i32.sub
                local.tee \lines
                br_if 0
            end_loop
            // The chunk that this block belongs to is awake now. Four blocks make its width and two its height.
            ADDRESS world
            i32.load 28
            ADDRESS world
            i32.load 32
            i32.add
            local.get \row
            i32.const 1
            i32.shr_u
            ADDRESS world
            i32.load 24
            i32.mul
            i32.add
            local.get \block
            ADDRESS world
            i32.load 56
            i32.sub
            local.get \row
            local.get \wide
            i32.mul
            i32.sub
            i32.const 2
            i32.shr_u
            i32.add
            i32.const 7
            i32.store8 0
        end_if
        LETC \cell, \cell, i32.add, i32, 16
        local.get \block
        i32.const 1
        i32.add
        local.tee \block
        local.get \last
        i32.lt_u
        br_if 0
    end_loop
.endm

// void crumble(int32_t row): turns what hangs in the air into rubble, for one row of 16 x 16 blocks.
LOCAL_FUNCTION crumble, (i32) -> ()
    .local i32, i32, i32, i32, i32, i32, i32, i32, v128, v128, v128, v128, v128, i32
    CRUMBLE
ENDFUNCTION crumble

// --------------------------------------------------------------------------------------- what flies through the air

// Grains that an explosion throws are not in the world's cells but have a place and a speed of their own. They are kept
// in 256 boxes of up to 4096, and a box is a thread's part. In a box: +0 x, +0x4000 y, +0x8000 speed to the right,
// +0xC000 speed down, all of them floats and in cells; and a byte each, +0x10000 the grain itself and +0x11000 for how many
// more pictures it passes through everything. A box has 0x12000 bytes.
    BSS
    .p2align 6
filled:                 // how many grains each box has
    .skip 1024
ENDDATA filled

// ROLL seed: puts a random number from 0 to 1 on the stack. seed is an i32 that must not be 0.
.macro ROLL seed
    local.get \seed
    i32.const 13
    i32.shl
    local.get \seed
    i32.xor
    local.tee \seed
    i32.const 17
    i32.shr_u
    local.get \seed
    i32.xor
    local.tee \seed
    i32.const 5
    i32.shl
    local.get \seed
    i32.xor
    local.tee \seed
    i32.const 8
    i32.shr_u
    f32.convert_i32_u
    f32.const 0x1p-24
    f32.mul
.endm

// CELL_AT ix, iy: puts the address of a cell on the stack.
.macro CELL_AT ix, iy
    ADDRESS world
    i32.load 12
    local.get \iy
    ADDRESS world
    i32.load 8
    i32.mul
    i32.add
    local.get \ix
    i32.add
.endm

// STIR ix, iy: the chunk of a cell takes part in the next step.
.macro STIR ix, iy
    ADDRESS world
    i32.load 28
    ADDRESS world
    i32.load 32
    i32.add
    local.get \iy
    i32.const 5
    i32.shr_u
    ADDRESS world
    i32.load 24
    i32.mul
    i32.add
    local.get \ix
    i32.const 6
    i32.shr_u
    i32.add
    i32.const 7
    i32.store8 0
.endm

// FLY: the body of `fly`. from and to are the places in the box that a grain is read from and written to: those that
// have landed leave no gap.
.macro FLY which=0, box=1, count=2, from=3, to=4, list=5, room=6, tries=7, cell=8, ix=9, iy=10, at=11, seed=12, x=13, y=14, right=15, down=16, stepx=17, stepy=18, nx=19, ny=20, through=21
    ADDRESS filled
    local.get \which
    i32.const 2
    i32.shl
    i32.add
    i32.load 0
    local.tee \count
    if
        ADDRESS world
        i32.load 44
        local.get \which
        i32.const 0x12000
        i32.mul
        i32.add
        local.set \box
        // Room in the list for as many as there may be. A place that stays unused says so.
        ADDRESS world
        i32.load 48
        ADDRESS world
        local.get \count
        i32.atomic.rmw.add 52
        i32.const 3
        i32.shl
        i32.add
        local.tee \list
        local.get \count
        i32.const 3
        i32.shl
        i32.add
        local.set \room
        ADDRESS world
        i32.load 72
        local.get \which
        i32.const 0x9E3779B1
        i32.mul
        i32.add
        i32.const 0x2545F491
        i32.mul
        i32.const 1
        i32.or
        local.set \seed
        loop
            block                               // out of here: the grain is no longer in the air
                block                           // out of here: it lands
                    local.get \box
                    local.get \from
                    i32.const 2
                    i32.shl
                    i32.add
                    local.tee \at
                    f32.load 0
                    local.set \x
                    LOAD \y, f32.load, \at, 0x4000
                    LOAD \right, f32.load, \at, 0x8000
                    LOAD \down, f32.load, \at, 0xC000
                    local.get \box
                    local.get \from
                    i32.add
                    local.tee \at
                    i32.load8_u 0x10000
                    local.set \cell
                    LOAD \through, i32.load8_u, \at, 0x11000
                    // The air slows it, and the ground pulls.
                    LETC \right, \right, f32.mul, f32, 0x1.fd70a4p-1    // 0.995
                    local.get \down
                    f32.const 0x1.fd70a4p-1
                    f32.mul
                    f32.const 0x1.99999ap-3                             // 0.2 cells a picture, faster with every picture
                    f32.add
                    local.set \down
                    local.get \cell
                    i32.const 8
                    i32.lt_u
                    if                                                  // a spark goes out some time
                        ROLL \seed
                        f32.const 0x1.47ae14p-6                         // 0.02
                        f32.lt
                        br_if 2
                    end_if
                    // The way of this picture, in steps of about two cells, so that nothing flies through a wall.
                    local.get \right
                    f32.abs
                    local.get \down
                    f32.abs
                    f32.max
                    f32.const 0.5
                    f32.mul
                    f32.const 23.0
                    f32.min
                    i32.trunc_sat_f32_u
                    i32.const 1
                    i32.add
                    local.tee \tries
                    f32.convert_i32_u
                    local.set \nx
                    LET \stepx, \right, f32.div, \nx
                    LET \stepy, \down, f32.div, \nx
                    loop
                        local.get \x
                        local.get \stepx
                        f32.add
                        local.tee \nx
                        f32.floor
                        i32.trunc_sat_f32_s
                        local.tee \ix
                        ADDRESS world
                        i32.load 0
                        i32.ge_u
                        br_if 2                                         // left the world to a side
                        local.get \y
                        local.get \stepy
                        f32.add
                        local.tee \ny
                        f32.floor
                        i32.trunc_sat_f32_s
                        local.tee \iy
                        ADDRESS world
                        i32.load 4
                        i32.ge_s
                        br_if 2                                         // through the bottom
                        local.get \iy
                        i32.const 0
                        i32.ge_s
                        local.get \through
                        i32.eqz
                        i32.and
                        if                                              // above the world there is nothing to meet
                            CELL_AT \ix, \iy
                            i32.load8_u 0
                            i32.const 40
                            i32.ge_u
                            br_if 2                                     // anything but air, gas and snow
                        end_if
                        MOVE \x, \nx
                        MOVE \y, \ny
                        local.get \tries
                        i32.const 1
                        i32.sub
                        local.tee \tries
                        br_if 0
                    end_loop
                    // Still in the air: into the box again, and into the list.
                    local.get \box
                    local.get \to
                    i32.const 2
                    i32.shl
                    i32.add
                    local.set \at
                    STORE f32.store, \at, 0, \x
                    STORE f32.store, \at, 0x4000, \y
                    STORE f32.store, \at, 0x8000, \right
                    STORE f32.store, \at, 0xC000, \down
                    local.get \box
                    local.get \to
                    i32.add
                    local.tee \at
                    local.get \cell
                    i32.store8 0x10000
                    local.get \at
                    local.get \through
                    local.get \through
                    i32.const 0
                    i32.ne
                    i32.sub
                    i32.store8 0x11000
                    LETC \to, \to, i32.add, i32, 1
                    local.get \y
                    f32.const 0.0
                    f32.ge
                    if
                        local.get \list
                        local.get \x
                        f32.const 8.0
                        f32.mul
                        i32.trunc_sat_f32_u
                        i32.store16 0
                        local.get \list
                        local.get \y
                        f32.const 8.0
                        f32.mul
                        i32.trunc_sat_f32_u
                        i32.store16 2
                        local.get \list
                        local.get \right
                        f32.const 4.0
                        f32.mul
                        f32.const 127.0
                        f32.min
                        f32.const -127.0
                        f32.max
                        i32.trunc_sat_f32_s
                        i32.store8 4
                        local.get \list
                        local.get \down
                        f32.const 4.0
                        f32.mul
                        f32.const 127.0
                        f32.min
                        f32.const -127.0
                        f32.max
                        i32.trunc_sat_f32_s
                        i32.store8 5
                        local.get \list
                        local.get \cell
                        i32.store8 6
                        local.get \list
                        i32.const 1
                        i32.store8 7
                        LETC \list, \list, i32.add, i32, 8
                    end_if
                    br 1
                end_block
                // It lands in the last place that was free, or a little higher when others were faster.
                local.get \y
                f32.const 0.0
                f32.ge
                if
                    local.get \x
                    f32.floor
                    i32.trunc_sat_f32_s
                    local.set \ix
                    local.get \y
                    f32.floor
                    i32.trunc_sat_f32_s
                    local.set \iy
                    NUMBER \tries, i32, 6
                    block
                        loop
                            CELL_AT \ix, \iy
                            local.tee \at
                            i32.load8_u 0
                            i32.const 32
                            i32.lt_u
                            if
                                STORE i32.store8, \at, 0, \cell
                                STIR \ix, \iy
                                br 2
                            end_if
                            local.get \iy
                            i32.eqz
                            br_if 1
                            LETC \iy, \iy, i32.sub, i32, 1
                            local.get \tries
                            i32.const 1
                            i32.sub
                            local.tee \tries
                            br_if 0
                        end_loop
                    end_block
                end_if
            end_block
            local.get \from
            i32.const 1
            i32.add
            local.tee \from
            local.get \count
            i32.lt_u
            br_if 0
        end_loop
        ADDRESS filled
        local.get \which
        i32.const 2
        i32.shl
        i32.add
        local.get \to
        i32.store 0
        // The places in the list that were not needed: their last byte is 0, and the page draws nothing for them.
        local.get \list
        i32.const 0
        local.get \room
        local.get \list
        i32.sub
        memory.fill 0
    end_if
.endm

// void fly(int32_t which): moves the grains of one box for one picture, and lists them for the graphics chip: eight bytes
// each, the place in eighths of a cell, the speed in quarters, the grain and a 1.
LOCAL_FUNCTION fly, (i32) -> ()
    .local i32, i32, i32, i32, i32, i32, i32, i32, i32, i32, i32, i32, f32, f32, f32, f32, f32, f32, f32, f32, i32
    FLY
ENDFUNCTION fly

// int32_t hurl(float x, float y, float right, float down, int32_t cell, int32_t through): puts one grain into the air.
//   x, y:        where, in cells.
//   right, down: its speed, in cells a picture.
//   cell:        what it is.
//   through:     for how many pictures it passes through everything, up to 255. A blast needs that: a grain that starts
//                in the middle of rock would otherwise land where it was, and there would be no crater.
// Returns 1, or 0 when a million others are up already.
FUNCTION hurl, (f32, f32, f32, f32, i32, i32) -> (i32)
    .local i32, i32, i32, i32
    // 6 the box, 7 how many it has, 8 tries left, 9 the grain's place
    i32.const 256
    local.set 8
    loop
        ADDRESS world
        i32.load 64
        i32.const 255
        i32.and
        local.tee 6
        i32.const 2
        i32.shl
        ADDRESS filled
        i32.add
        i32.load 0
        local.tee 7
        i32.const 4096
        i32.lt_u
        if
            ADDRESS world
            i32.load 44
            local.get 6
            i32.const 0x12000
            i32.mul
            i32.add
            local.tee 9
            local.get 7
            i32.add
            local.get 4
            i32.store8 0x10000
            local.get 9
            local.get 7
            i32.add
            local.get 5
            i32.store8 0x11000
            local.get 9
            local.get 7
            i32.const 2
            i32.shl
            i32.add
            local.tee 9
            local.get 0
            f32.store 0
            local.get 9
            local.get 1
            f32.store 0x4000
            local.get 9
            local.get 2
            f32.store 0x8000
            local.get 9
            local.get 3
            f32.store 0xC000
            local.get 6
            i32.const 2
            i32.shl
            ADDRESS filled
            i32.add
            local.get 7
            i32.const 1
            i32.add
            i32.store 0
            i32.const 1
            return
        end_if
        ADDRESS world                           // full: the next box
        local.get 6
        i32.const 1
        i32.add
        i32.store 64
        local.get 8
        i32.const 1
        i32.sub
        local.tee 8
        br_if 0
    end_loop
    i32.const 0
ENDFUNCTION hurl

// BLAST: the body of `blast`.
.macro BLAST x=0, y=1, inner=2, outer=3, push=4, lift=5, through=6, ix=7, iy=8, end=9, bottom=10, at=11, cell=12, seed=13, sum=14, dx=15, dy=16, far=17, force=18
    ADDRESS world
    i32.load 68
    local.set \seed
    local.get \y
    local.get \outer
    f32.sub
    f32.const 0.0
    f32.max
    i32.trunc_sat_f32_s
    local.set \iy
    local.get \y
    local.get \outer
    f32.add
    ADDRESS world
    i32.load 4
    i32.const 1
    i32.sub
    f32.convert_i32_s
    f32.min
    i32.trunc_sat_f32_s
    local.set \bottom
    block
        loop                                    // every row of the ring
            local.get \iy
            local.get \bottom
            i32.gt_s
            br_if 1
            local.get \iy
            f32.convert_i32_s
            local.get \y
            f32.sub
            local.set \dy
            // The next box for every row, so that the threads share the grains evenly afterwards.
            ADDRESS world
            ADDRESS world
            i32.load 64
            i32.const 1
            i32.add
            i32.store 64
            local.get \x
            local.get \outer
            f32.sub
            f32.const 0.0
            f32.max
            i32.trunc_sat_f32_s
            local.set \ix
            local.get \x
            local.get \outer
            f32.add
            ADDRESS world
            i32.load 0
            i32.const 1
            i32.sub
            f32.convert_i32_s
            f32.min
            i32.trunc_sat_f32_s
            local.set \end
            block
                loop
                    local.get \ix
                    local.get \end
                    i32.gt_s
                    br_if 1
                    block
                        local.get \ix
                        f32.convert_i32_s
                        local.get \x
                        f32.sub
                        local.tee \dx
                        local.get \dx
                        f32.mul
                        local.get \dy
                        local.get \dy
                        f32.mul
                        f32.add
                        f32.sqrt
                        local.tee \far
                        local.get \outer
                        f32.ge
                        br_if 0
                        local.get \far
                        local.get \inner
                        f32.lt
                        br_if 0
                        CELL_AT \ix, \iy
                        local.tee \at
                        i32.load8_u 0
                        local.tee \cell
                        i32.const 0xF8          // air and bedrock have nothing to throw
                        i32.and
                        i32.const 24
                        i32.eq
                        br_if 0
                        local.get \cell
                        i32.const 0xF8
                        i32.ge_u
                        br_if 0
                        STIR \ix, \iy
                        ROLL \seed
                        f32.const 0x1.333334p-2 // 0.3: these burn at once
                        f32.lt
                        if
                            local.get \at
                            local.get \cell
                            i32.const 7
                            i32.and
                            i32.store8 0
                            br 1
                        end_if
                        local.get \at
                        i32.const 24
                        i32.store8 0
                        // The nearer to the middle, the faster; and no two alike.
                        ROLL \seed
                        f32.const 0x1.99999ap-1 // 0.8
                        f32.mul
                        f32.const 0x1.99999ap-2 // 0.4
                        f32.add
                        local.get \push
                        f32.mul
                        local.get \far
                        f32.const 1.0
                        f32.add
                        f32.div
                        f32.const 27.0              // faster than that, it would only be a line in the picture
                        ROLL \seed
                        f32.const 6.0
                        f32.mul
                        f32.sub
                        f32.min
                        local.set \force
                        local.get \ix
                        f32.convert_i32_s
                        f32.const 0.5
                        f32.add
                        local.get \iy
                        f32.convert_i32_s
                        f32.const 0.5
                        f32.add
                        local.get \dx
                        local.get \far
                        f32.const 1.0
                        f32.add
                        f32.div
                        local.get \force
                        f32.mul
                        ROLL \seed
                        f32.const 0.5
                        f32.sub
                        local.get \lift
                        f32.mul
                        f32.add
                        local.get \dy
                        local.get \far
                        f32.const 1.0
                        f32.add
                        f32.div
                        local.get \force
                        f32.mul
                        ROLL \seed
                        local.get \lift
                        f32.mul
                        f32.sub
                        ADDRESS broken
                        local.get \cell
                        i32.const 3
                        i32.shr_u
                        i32.add
                        i32.load8_u 0
                        local.get \cell
                        i32.const 7
                        i32.and
                        i32.or
                        local.get \through
                        CALL hurl
                        local.get \sum
                        i32.add
                        local.set \sum
                    end_block
                    LETC \ix, \ix, i32.add, i32, 1
                    br 0
                end_loop
            end_block
            LETC \iy, \iy, i32.add, i32, 1
            br 0
        end_loop
    end_block
    ADDRESS world
    local.get \seed
    i32.store 68
    local.get \sum
.endm

// int32_t blast(float x, float y, float inner, float outer, float push, float lift, int32_t through): an explosion throws
// everything in a ring into the air, and some of it burns. Call it with a growing ring, a picture after the other: a whole circle at
// once takes too long for one picture, and it looks as if nothing had pushed.
//   x, y:         the middle, in cells.
//   inner, outer: the ring, in cells.
//   push:         how hard: a grain at a distance d gets a speed of about push / d cells a picture, and never more than 27.
//   lift:         how much faster than that things go up, at most.
//   through:      for how many pictures the grains pass through what is in their way.
// Returns how many grains are in the air now that were not before.
FUNCTION blast, (f32, f32, f32, f32, f32, f32, i32) -> (i32)
    .local i32, i32, i32, i32, i32, i32, i32, i32, f32, f32, f32, f32
    BLAST
ENDFUNCTION blast

// ------------------------------------------------------------------------------------------------- the world

// Does one part of a job: see the list at the top.
LOCAL_FUNCTION part, (i32, i32) -> ()
    block
        block
            block
                block
                    block
                        local.get 0
                        br_table {0, 1, 2, 3, 4}
                    end_block
                    local.get 1
                    CALL fall
                    return
                end_block
                local.get 1
                CALL react
                return
            end_block
            local.get 1
            CALL fly
            return
        end_block
        local.get 1
        CALL weigh
        return
    end_block
    local.get 1
    CALL crumble
ENDFUNCTION part

    CREW

// SET field, value: writes a local into the world's numbers.
.macro SET field, value
    ADDRESS world
    local.get \value
    i32.store \field
.endm

// BEGIN: the body of `begin`. free is the next address that nobody has taken.
.macro BEGIN width=0, height=1, free=2, stride=3, row=4, wide=5, i=6, cause=7, maps=8
    ADDRESS world
    i32.const 0
    i32.const 128
    memory.fill 0
    ADDRESS filled
    i32.const 0
    i32.const 1024
    memory.fill 0
    SET 0, \width
    SET 4, \height
    // The cells, with a rim of bedrock: 64 bytes at the end of every row, one row above and two below.
    LETC \stride, \width, i32.add, i32, 64
    SET 8, \stride
    ADDRESS __heap_base
    i32.const 127
    i32.add
    i32.const -64
    i32.and
    local.tee \free
    local.get \stride
    i32.add
    i32.const 64
    i32.add
    local.set \row
    SET 12, \row
    local.get \free
    local.set \i
    local.get \free
    local.get \height
    i32.const 3
    i32.add
    local.get \stride
    i32.mul
    i32.add
    i32.const 64
    i32.add
    local.tee \maps
    local.set \free
    // Four maps with a byte for every chunk. Sixteen more on each side: the threads read sixteen at once.
    local.get \width
    i32.const 6
    i32.shr_u
    local.set \wide
    SET 16, \wide
    local.get \height
    i32.const 5
    i32.shr_u
    local.set \wide
    SET 20, \wide
    local.get \width
    i32.const 6
    i32.shr_u
    i32.const 47
    i32.add
    i32.const -16
    i32.and
    local.set \wide
    SET 24, \wide
    local.get \free
    local.get \wide
    i32.add
    i32.const 16
    i32.add
    local.set \row
    SET 28, \row
    local.get \wide
    ADDRESS world
    i32.load 20
    i32.const 2
    i32.add
    i32.mul
    local.set \row
    SET 32, \row
    local.get \free
    local.get \wide
    i32.add
    i32.const 16
    i32.add
    local.get \row
    i32.add
    local.get \row
    i32.add
    local.set \cause
    SET 36, \cause
    local.get \row
    i32.const 4
    i32.mul
    local.get \free
    i32.add
    i32.const 64
    i32.add
    local.set \free
    // The weights: a byte for every 16 x 16 block, a rim around them, and a list with room for all blocks behind them.
    local.get \width
    i32.const 4
    i32.shr_u
    i32.const 16
    i32.add
    local.set \wide
    SET 60, \wide
    local.get \free
    local.get \wide
    i32.add
    i32.const 8
    i32.add
    local.set \row
    SET 56, \row
    local.get \height
    i32.const 4
    i32.shr_u
    i32.const 3
    i32.add
    local.get \wide
    i32.mul
    i32.const 5
    i32.mul
    local.get \free
    i32.add
    i32.const 127
    i32.add
    i32.const -64
    i32.and
    local.set \free
    // The boxes of the flying grains, and the list of them.
    SET 44, \free
    LETC \free, \free, i32.add, i32, 0x1200000
    SET 48, \free
    LETC \free, \free, i32.add, i32, 0x800000
    // Is there as much memory? What it lacks, the module asks for itself.
    block
        local.get \free
        i32.const 65535
        i32.add
        i32.const 16
        i32.shr_u
        memory.size 0
        i32.sub
        local.tee \row
        i32.const 0
        i32.le_s
        br_if 0
        local.get \row
        memory.grow 0
        i32.const -1
        i32.ne
        br_if 0
        i32.const 0
        return
    end_block
    // All bedrock first, and then air inside.
    local.get \i
    i32.const 0xF8
    local.get \maps
    local.get \i
    i32.sub
    memory.fill 0
    local.get \maps
    i32.const 0
    ADDRESS world
    i32.load 44
    local.get \maps
    i32.sub
    memory.fill 0
    local.get \height
    i32.const 1
    i32.sub
    local.set \row
    loop
        ADDRESS world
        i32.load 12
        local.get \row
        local.get \stride
        i32.mul
        i32.add
        i32.const 24
        local.get \width
        memory.fill 0
        local.get \row
        i32.const 1
        i32.sub
        local.tee \row
        i32.const 0
        i32.ge_s
        br_if 0
    end_loop
    // Which causes each kind takes notice of.
    NUMBER \cause, i32, 0
    loop
        NUMBER \i, i32, 0
        loop
            ADDRESS chemistry
            local.get \cause
            i32.const 6
            i32.shl
            i32.add
            local.get \i
            i32.add
            i32.load8_u 0
            if
                ADDRESS cares
                local.get \i
                i32.add
                ADDRESS cares
                local.get \i
                i32.add
                i32.load8_u 0
                i32.const 1
                local.get \cause
                i32.shl
                i32.or
                i32.store8 0
            end_if
            local.get \i
            i32.const 1
            i32.add
            local.tee \i
            i32.const 32
            i32.lt_u
            br_if 0
        end_loop
        local.get \cause
        i32.const 1
        i32.add
        local.tee \cause
        i32.const 6
        i32.lt_u
        br_if 0
    end_loop
    ADDRESS world
    i32.const 0x7FFFFFFF                        // no part of the world falls apart by itself
    i32.store 76
    ADDRESS world
    i32.const 0x3C6EF35F
    i32.store 68
    ADDRESS world
.endm

// int32_t *begin(int32_t width, int32_t height): makes an empty world, full of air on a floor of bedrock. The page fills it.
//   width, height: in cells, multiples of 64 and of 32.
// Returns the address of the numbers that describe it (see `world`), or 0 when there is not enough memory. Views of the
// memory that were made before are too short afterwards: make them again.
FUNCTION begin, (i32, i32) -> (i32)
    .local i32, i32, i32, i32, i32, i32, i32
    BEGIN
ENDFUNCTION begin

// void rouse(void): wakes the whole world. Call it when the page has written many cells itself. For a few of them, a 7 in
// the map of moves does it: something has changed, also at the borders of its chunk.
FUNCTION rouse, () -> ()
    ADDRESS world
    i32.load 28
    ADDRESS world
    i32.load 32
    i32.add
    i32.const 7
    ADDRESS world
    i32.load 24
    ADDRESS world
    i32.load 20
    i32.mul
    i32.const 32
    i32.sub
    memory.fill 0
    CALL wake
ENDFUNCTION rouse

// void drain(void): empties the last row of the world, and wakes the chunks above it. The page opens the floor that way
// (world +80) when a world has to go.
LOCAL_FUNCTION drain, () -> ()
    ADDRESS world
    i32.load 12
    ADDRESS world
    i32.load 4
    i32.const 1
    i32.sub
    ADDRESS world
    i32.load 8
    i32.mul
    i32.add
    i32.const 24
    ADDRESS world
    i32.load 0
    memory.fill 0
    ADDRESS world
    i32.load 28
    ADDRESS world
    i32.load 32
    i32.add
    ADDRESS world
    i32.load 20
    i32.const 1
    i32.sub
    ADDRESS world
    i32.load 24
    i32.mul
    i32.add
    i32.const 7
    ADDRESS world
    i32.load 16
    memory.fill 0
ENDFUNCTION drain

// int32_t step(int32_t falls): what happens between two pictures. All threads work on it.
//   falls: how many steps the grains fall. Eight look right at 60 pictures a second.
// Returns how many entries the list of flying grains has.
//
// Between two calls the threads rest, and the page may read and change the world.
FUNCTION step, (i32) -> (i32)
    ADDRESS world
    ADDRESS world
    i32.load 72
    i32.const 1
    i32.add
    i32.store 72
    block
        loop
            local.get 0
            i32.eqz
            br_if 1
            CALL wake
            ADDRESS world
            ADDRESS world
            i32.load 40
            i32.const 1
            i32.add
            i32.store 40
            i32.const 0
            ADDRESS world
            i32.load 20
            CALL run
            ADDRESS world
            i32.load 80
            if                                  // the floor is open: what reaches the last row is gone
                CALL drain
            end_if
            local.get 0
            i32.const 1
            i32.sub
            local.set 0
            br 0
        end_loop
    end_block
    CALL wake
    i32.const 1
    ADDRESS world
    i32.load 20
    CALL run
    ADDRESS world
    i32.const 0
    i32.store 52
    i32.const 2
    i32.const 256
    CALL run
    ADDRESS world
    i32.load 72
    i32.const 7
    i32.and
    i32.eqz
    if                                          // every eighth picture: does everything still hold?
        i32.const 3
        ADDRESS world
        i32.load 4
        i32.const 4
        i32.shr_u
        CALL run
        CALL support
    end_if
    i32.const 4
    ADDRESS world
    i32.load 4
    i32.const 4
    i32.shr_u
    CALL run
    CALL wake
    ADDRESS world
    i32.load 52
ENDFUNCTION step
