// =============================================================================
// bars.wasm.s - the cloud function of ../Bars for a web page: a link goes in, a
// chart comes out.
//
//   ?Tea=12&Coffee=30.5     gives an SVG picture with two bars
//
// The event is JSON, as AWS sends it, and so is the reply. Only one part of the
// event is read: "rawQueryString", the text after the "?". For the same event,
// bars.linux.asm answers with the same bytes.
//
// The page starts it from nothing for every letter that the reader types
// (docs/examples/sprint.md).
// =============================================================================

// TEXT name, "...": some text, with a zero byte at its end.
.macro TEXT name, text
\name:
    .asciz "\text"
ENDDATA \name
.endm

    RODATA
TEXT query,    "\"rawQueryString\":"
TEXT opening,  "{\"statusCode\":200,\"headers\":{\"content-type\":\"image/svg+xml\"},\"body\":\"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 720 "
TEXT style,    "' font-family='sans-serif' font-size='15' fill='#5b6668'>"
TEXT name_at,  "<text x='250' text-anchor='end' y='"
TEXT bar_at,   "</text><rect x='262' height='24' rx='3' fill='#"
TEXT mint,     "3eea8c"
TEXT teal,     "06706d"
TEXT and_y,    "' y='"
TEXT width,    "' width='"
TEXT value_at, "'/><text x='"
TEXT end_tag,  "'>"
TEXT row_end,  "</text>"
TEXT closing,  "</svg>\"}"
TEXT less,     "&lt;"
TEXT and,      "&amp;"

    BSS
    .p2align 2
at:                     // the next character of the query
    .skip 4
ENDDATA at
bars:                   // up to 16 of them: where the name begins, where the value begins and ends, and
    .skip 256           // the value in thousandths
ENDDATA bars
event:                  // where the page puts the event: up to 64 KB
    .skip 65536
ENDDATA event
reply:
    .skip 262144
ENDDATA reply

// event_address, reply_address: where the page writes the event, and where the answer is.
FUNCTION event_address, () -> (i32)
    ADDRESS event
ENDFUNCTION event_address

FUNCTION reply_address, () -> (i32)
    ADDRESS reply
ENDFUNCTION reply_address

// put(to, text) -> where it ends: copies a text up to its zero byte.
LOCAL_FUNCTION put, (i32, i32) -> (i32)
    .local i32              // 2 a letter
    loop i32
        local.get 1
        i32.load8_u 0
        local.tee 2
        if i32
            local.get 0
            local.get 2
            i32.store8 0
            local.get 0
            i32.const 1
            i32.add
            local.set 0
            local.get 1
            i32.const 1
            i32.add
            local.set 1
            br 1
        else
            local.get 0
        end_if
    end_loop
ENDFUNCTION put

// decimal(to, number) -> where it ends: writes a number of 0 or more. The first digits come from a call
// of its own, so they are written first.
LOCAL_FUNCTION decimal, (i32, i32) -> (i32)
    local.get 1
    i32.const 10
    i32.ge_u
    if
        local.get 0
        local.get 1
        i32.const 10
        i32.div_u
        CALL decimal
        local.set 0
    end_if
    local.get 0
    local.get 1
    i32.const 10
    i32.rem_u
    i32.const 48
    i32.add
    i32.store8 0
    local.get 0
    i32.const 1
    i32.add
ENDFUNCTION decimal

// STEP count: takes the byte at `at`, which moves on by `count`.
.macro STEP count
    ADDRESS at
    ADDRESS at
    i32.load 0
    i32.const \count
    i32.add
    i32.store 0
.endm

// HEX offset: one hex digit at `at`, as its value. A letter's lowest four bits are 9 below its value.
.macro HEX offset
    ADDRESS at
    i32.load 0
    i32.load8_u \offset
    local.tee 0
    i32.const 15
    i32.and
    local.get 0
    i32.const 6
    i32.shr_u
    i32.const 9
    i32.mul
    i32.add
.endm

// hex_pair: "4a" at `at` becomes 0x4a.
LOCAL_FUNCTION hex_pair, () -> (i32)
    .local i32
    HEX 0
    i32.const 4
    i32.shl
    HEX 1
    i32.or
    STEP 2
ENDFUNCTION hex_pair

// next: the query's next character, 256 higher when it was written as %41, so that a coded "&" is not
// mistaken for one that separates. 0 at the end. The text is inside JSON: "&" may be \u0026.
LOCAL_FUNCTION next, () -> (i32)
    .local i32              // 0 the character
    ADDRESS at
    i32.load 0
    i32.load8_u 0
    local.tee 0
    i32.const 34            // the quote ends the text, however often it is asked for
    i32.eq
    if
        i32.const 0
        return
    end_if
    STEP 1
    local.get 0
    i32.const 92            // a backslash
    i32.eq
    if
        ADDRESS at
        i32.load 0
        i32.load8_u 0
        local.set 0
        STEP 1
        local.get 0
        i32.const 117       // u, and four digits, of which the first two are zeros
        i32.eq
        if
            STEP 2
            CALL hex_pair
            local.set 0
        end_if
    end_if
    local.get 0
    i32.const 43            // + is a space
    i32.eq
    if
        i32.const 288
        return
    end_if
    local.get 0
    i32.const 37            // %
    i32.eq
    if
        CALL hex_pair
        i32.const 256
        i32.or
        return
    end_if
    local.get 0
ENDFUNCTION next

// letter(to, character) -> where it ends: one character of a name, safe for XML that is inside JSON.
LOCAL_FUNCTION letter, (i32, i32) -> (i32)
    local.get 1
    i32.const 255
    i32.and
    local.tee 1
    i32.const 60            // <
    i32.eq
    if
        local.get 0
        ADDRESS less
        CALL put
        return
    end_if
    local.get 1
    i32.const 38            // &
    i32.eq
    if
        local.get 0
        ADDRESS and
        CALL put
        return
    end_if
    local.get 1
    i32.const 34
    i32.eq
    local.get 1
    i32.const 92
    i32.eq
    i32.or
    if                      // JSON's own two signs
        local.get 0
        i32.const 92
        i32.store8 0
        local.get 0
        i32.const 1
        i32.add
        local.set 0
    end_if
    local.get 1
    i32.const 32
    i32.lt_u
    if                      // a line break or the like
        i32.const 32
        local.set 1
    end_if
    local.get 0
    local.get 1
    i32.store8 0
    local.get 0
    i32.const 1
    i32.add
ENDFUNCTION letter

// starts_query(place) -> 1 when "rawQueryString": stands there, else 0.
LOCAL_FUNCTION starts_query, (i32) -> (i32)
    .local i32, i32         // 1 a letter's place in the text, 2 the letter
    loop i32
        local.get 1
        i32.load8_u query
        local.tee 2
        i32.eqz
        if i32
            i32.const 1
        else
            local.get 0
            local.get 1
            i32.add
            i32.load8_u 0
            local.get 2
            i32.eq
            if i32
                local.get 1
                i32.const 1
                i32.add
                local.set 1
                br 2
            else
                i32.const 0
            end_if
        end_if
    end_loop
ENDFUNCTION starts_query

// PUT name: writes one of the texts to the reply. The reply's end is local 1.
.macro PUT name
    local.get 1
    ADDRESS \name
    CALL put
    local.set 1
.endm

// BAR offset: loads one of a bar's four numbers. The bar is local 4.
.macro BAR offset
    local.get 4
    i32.load \offset
.endm

// -----------------------------------------------------------------------------
// chart(length) -> the length of the reply. The event is at event_address, `length` bytes.
//
// 0 the event's end   1 the reply's end   2 how many bars   3 the largest value   4 a bar
// 5 a character   6 a value in thousandths   7 its digits after the point, -1 before that
// 8 the top of a bar   9 its width   10 the letter of a value
// -----------------------------------------------------------------------------
FUNCTION chart, (i32) -> (i32)
    .local i32, i32, i32, i32, i32, i32, i32, i32, i32, i32
    ADDRESS event
    local.get 0
    i32.add
    local.set 0
    ADDRESS bars
    local.set 4

    // ---- first the names and the values ----
    block
        ADDRESS event                   // "rawQueryString":
        local.set 5
        loop
            local.get 5
            local.get 0
            i32.ge_u
            br_if 1                     // no query at all: an empty chart
            local.get 5
            CALL starts_query
            i32.eqz
            if
                local.get 5
                i32.const 1
                i32.add
                local.set 5
                br 1
            end_if
        end_loop
        local.get 5
        i32.const 17                    // past the name
        i32.add
        local.set 5
        loop                            // and past the quote behind it: there may be a space before
            local.get 5
            i32.load8_u 0
            local.get 5
            i32.const 1
            i32.add
            local.set 5
            i32.const 34
            i32.ne
            br_if 0
        end_loop
        ADDRESS at
        local.get 5
        i32.store 0

        loop                            // a bar
            local.get 2
            i32.const 16
            i32.eq
            br_if 1
            local.get 4
            ADDRESS at
            i32.load 0
            i32.store 0
            loop                        // its name
                CALL next
                local.tee 5
                i32.eqz
                br_if 2
                local.get 5
                i32.const 38            // & without a value: leave it out
                i32.eq
                br_if 1
                local.get 5
                i32.const 61            // =
                i32.ne
                br_if 0
            end_loop
            local.get 4
            ADDRESS at
            i32.load 0
            i32.store 4
            i32.const 0
            local.set 6
            i32.const -1
            local.set 7
            loop                        // its value
                local.get 4
                ADDRESS at
                i32.load 0
                i32.store 8
                CALL next
                local.tee 5
                i32.const 46            // .
                i32.eq
                if
                    local.get 7
                    i32.const 1
                    i32.add
                    local.set 7
                    br 1
                end_if
                local.get 5
                i32.const 48
                i32.sub
                i32.const 10
                i32.lt_u
                if
                    local.get 7
                    i32.const 3
                    i32.lt_s
                    if                  // finer than a thousandth: shown, not counted
                        local.get 6
                        i32.const 10
                        i32.mul
                        local.get 5
                        i32.const 48
                        i32.sub
                        i32.add
                        local.set 6
                        local.get 7
                        i32.const 0
                        i32.ge_s
                        if
                            local.get 7
                            i32.const 1
                            i32.add
                            local.set 7
                        end_if
                    end_if
                    br 1
                end_if
            end_loop
            local.get 7                 // as many zeros as it takes to reach thousandths
            i32.const 0
            i32.lt_s
            if
                i32.const 0
                local.set 7
            end_if
            loop
                local.get 7
                i32.const 3
                i32.lt_s
                if
                    local.get 6
                    i32.const 10
                    i32.mul
                    local.set 6
                    local.get 7
                    i32.const 1
                    i32.add
                    local.set 7
                    br 1
                end_if
            end_loop
            local.get 4
            local.get 6
            i32.store 12
            local.get 6
            local.get 3
            i32.gt_u
            if
                local.get 6
                local.set 3
            end_if
            local.get 4
            i32.const 16
            i32.add
            local.set 4
            local.get 2
            i32.const 1
            i32.add
            local.set 2
            loop                        // to the next "&", past whatever was no number
                local.get 5
                i32.eqz
                br_if 2
                local.get 5
                i32.const 38
                i32.eq
                br_if 1
                CALL next
                local.set 5
                br 0
            end_loop
        end_loop
    end_block

    // ---- then the picture ----
    ADDRESS reply
    local.set 1
    PUT opening
    local.get 1
    local.get 2
    i32.const 34                        // pixels from one bar to the next
    i32.mul
    i32.const 10
    i32.add
    CALL decimal
    local.set 1
    PUT style
    ADDRESS bars
    local.set 4
    i32.const 9
    local.set 8
    block
        loop
            local.get 2
            i32.eqz
            br_if 1
            local.get 2
            i32.const -1
            i32.add
            local.set 2
            PUT name_at
            local.get 1
            local.get 8
            i32.const 17                // the text sits 17 below the top of the bar
            i32.add
            CALL decimal
            local.set 1
            PUT end_tag
            ADDRESS at
            BAR 0
            i32.store 0
            loop
                CALL next
                local.tee 5
                i32.const 61
                i32.ne
                if
                    local.get 1
                    local.get 5
                    CALL letter
                    local.set 1
                    br 1
                end_if
            end_loop
            PUT bar_at
            local.get 8
            i32.const 9
            i32.eq
            if
                PUT mint                // the first bar
            else
                PUT teal                // and the others
            end_if
            PUT and_y
            local.get 1
            local.get 8
            CALL decimal
            local.set 1
            PUT width
            i32.const 1                 // 358 pixels for the longest. All values may be zero
            local.set 9
            local.get 3
            if
                BAR 12
                i64.extend_i32_u
                i64.const 358
                i64.mul
                local.get 3
                i64.extend_i32_u
                i64.div_u
                i32.wrap_i64
                i32.const 1
                i32.add
                local.set 9
            end_if
            local.get 1
            local.get 9
            CALL decimal
            local.set 1
            PUT value_at
            local.get 1
            local.get 9
            i32.const 270
            i32.add
            CALL decimal
            local.set 1
            PUT and_y
            local.get 1
            local.get 8
            i32.const 17
            i32.add
            CALL decimal
            local.set 1
            PUT end_tag
            BAR 4                       // the value, as it was written
            local.set 10
            block
                loop
                    local.get 10
                    BAR 8
                    i32.ge_u
                    br_if 1
                    local.get 1
                    local.get 10
                    i32.load8_u 0
                    i32.store8 0
                    local.get 1
                    i32.const 1
                    i32.add
                    local.set 1
                    local.get 10
                    i32.const 1
                    i32.add
                    local.set 10
                    br 0
                end_loop
            end_block
            PUT row_end
            local.get 4
            i32.const 16
            i32.add
            local.set 4
            local.get 8
            i32.const 34
            i32.add
            local.set 8
            br 0
        end_loop
    end_block
    PUT closing
    local.get 1
    ADDRESS reply
    i32.sub
ENDFUNCTION chart
