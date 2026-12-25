// =============================================================================
// vec.wasm.s - the SQLite extension once more, for SQLite in a web page.
// ../Vec has the halves for x64 and ARM64, vec.asm and vec.s, with the same steps.
//
//     vec_distance(a, b)    the Euclidean distance between two vectors, each a blob
//                           of 32-bit floats; NULL when either is NULL; an SQL error
//                           when their lengths differ
//
// A web page has no libraries to load. SQLite's own build, sqlite3.wasm, is a module
// whose memory and table of functions the page can see, and that is enough: this
// module works in SQLite's memory, calls SQLite's functions by name, and the page
// puts `distance` into SQLite's table. SQLite then calls it as any function of its own.
//
// All of that memory belongs to SQLite, so this module may have no data. Its two
// texts are numbers in the code, and are written to memory when they are needed.
//
// The page of this example runs it (docs/examples/colors.md).
// =============================================================================

IMPORT_FUNCTION sqlite3, sqlite3_create_function, (i32, i32, i32, i32, i32, i32, i32, i32) -> (i32)
IMPORT_FUNCTION sqlite3, sqlite3_malloc, (i32) -> (i32)
IMPORT_FUNCTION sqlite3, sqlite3_free, (i32) -> ()
IMPORT_FUNCTION sqlite3, sqlite3_value_blob, (i32) -> (i32)
IMPORT_FUNCTION sqlite3, sqlite3_value_bytes, (i32) -> (i32)
IMPORT_FUNCTION sqlite3, sqlite3_result_double, (i32, f64) -> ()
IMPORT_FUNCTION sqlite3, sqlite3_result_null, (i32) -> ()
IMPORT_FUNCTION sqlite3, sqlite3_result_error, (i32, i32, i32) -> ()

// WRITE at, offset, eight: writes eight letters, the first in the lowest byte, behind the address in a local.
.macro WRITE at, offset, eight
    local.get \at
    i64.const \eight
    i64.store \offset
.endm

// -----------------------------------------------------------------------------
// sqlite3_vec_init(db, number) -> SQLite's result code: adds vec_distance to an open database.
// `number` is where the page has put `distance` in SQLite's table.
// -----------------------------------------------------------------------------
FUNCTION sqlite3_vec_init, (i32, i32) -> (i32)
    .local i32                          // 2 the name
    i32.const 16
    CALL sqlite3_malloc
    local.tee 2
    i32.eqz
    if i32
        i32.const 7                     // SQLITE_NOMEM
    else
        WRITE 2, 0, 0x747369645f636576  // "vec_dist"
        WRITE 2, 8, 0x65636e61          // "ance", and zeros
        local.get 0
        local.get 2
        i32.const 2                     // arguments
        i32.const 0x200801              // UTF-8; the same arguments give the same result; safe in views
        i32.const 0                     // no data for the function
        local.get 1
        i32.const 0                     // and no steps of an aggregate
        i32.const 0
        CALL sqlite3_create_function
        local.get 2                     // SQLite has copied the name
        CALL sqlite3_free
    end_if
ENDFUNCTION sqlite3_vec_init

// SQUARES sum, offset: adds the squared differences of four floats to a sum.
.macro SQUARES sum, offset
    local.get 3
    v128.load \offset:p2align=2
    local.get 4
    v128.load \offset:p2align=2
    f32x4.sub
    local.tee 11
    local.get 11
    f32x4.mul
    local.get \sum
    f32x4.add
    local.set \sum
.endm

// ADVANCE bytes: goes on by this many bytes in both vectors.
.macro ADVANCE bytes
    local.get 3
    i32.const \bytes
    i32.add
    local.set 3
    local.get 4
    i32.const \bytes
    i32.add
    local.set 4
    local.get 5
    i32.const \bytes
    i32.sub
    local.tee 5
.endm

// LANE lane: one of the four sums, added to the one in local 12.
.macro LANE lane
    local.get 7
    f32x4.extract_lane \lane
    local.get 12
    f32.add
    local.set 12
.endm

// -----------------------------------------------------------------------------
// distance(context, argc, argv): what SQLite calls for each row. argc is 2, because
// sqlite3_vec_init said so.
//
//   3 4 where the vectors are   5 the bytes that are left   6 the second length, or a text
//   7 to 10 four times four sums, so that no addition waits for the one before   11 four differences
//   12 the sum   13 one difference
// -----------------------------------------------------------------------------
FUNCTION distance, (i32, i32, i32) -> ()
    .local i32, i32, i32, i32, v128, v128, v128, v128, v128, f32, f32
    local.get 2                         // the blob first, its length after: the order SQLite asks
    i32.load 0                          // for, since either call may convert the value
    CALL sqlite3_value_blob
    local.set 3
    local.get 2
    i32.load 0
    CALL sqlite3_value_bytes
    local.set 5
    local.get 2
    i32.load 4
    CALL sqlite3_value_blob
    local.set 4
    local.get 2
    i32.load 4
    CALL sqlite3_value_bytes
    local.set 6

    local.get 3                         // NULL in, NULL out, as SQL's own functions do; an empty
    i32.eqz                             // blob has no address either
    local.get 4
    i32.eqz
    i32.or
    if
        local.get 0
        CALL sqlite3_result_null
        return
    end_if

    local.get 5
    local.get 6
    i32.ne
    if
        i32.const 48
        CALL sqlite3_malloc
        local.tee 6
        if                              // "vec_distance: the two vectors differ in length"
            WRITE 6, 0, 0x747369645f636576
            WRITE 6, 8, 0x6874203a65636e61
            WRITE 6, 16, 0x6576206f77742065
            WRITE 6, 24, 0x69642073726f7463
            WRITE 6, 32, 0x206e692072656666
            WRITE 6, 40, 0x6874676e656c
            local.get 0
            local.get 6
            i32.const -1                // up to the zero byte
            CALL sqlite3_result_error
            local.get 6
            CALL sqlite3_free
        end_if
        return
    end_if

    local.get 5
    i32.const -4                        // whole floats only
    i32.and
    local.tee 5
    i32.const 64
    i32.ge_u
    if
        loop                            // sixteen floats a step
            SQUARES 7, 0
            SQUARES 8, 16
            SQUARES 9, 32
            SQUARES 10, 48
            ADVANCE 64
            i32.const 64
            i32.ge_u
            br_if 0
        end_loop
        local.get 7
        local.get 8
        f32x4.add
        local.get 9
        local.get 10
        f32x4.add
        f32x4.add
        local.set 7
    end_if
    local.get 5
    i32.const 16
    i32.ge_u
    if
        loop                            // then four
            SQUARES 7, 0
            ADVANCE 16
            i32.const 16
            i32.ge_u
            br_if 0
        end_loop
    end_if
    LANE 0
    LANE 1
    LANE 2
    LANE 3
    local.get 5
    if
        loop                            // and the last ones alone. A color has three
            local.get 3
            f32.load 0
            local.get 4
            f32.load 0
            f32.sub
            local.tee 13
            local.get 13
            f32.mul
            local.get 12
            f32.add
            local.set 12
            ADVANCE 4
            br_if 0
        end_loop
    end_if
    local.get 0
    local.get 12
    f32.sqrt
    f64.promote_f32
    CALL sqlite3_result_double
ENDFUNCTION distance
