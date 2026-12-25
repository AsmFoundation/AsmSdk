// =============================================================================
// server.wasm.s - the part of ../server.linux.asm that is no system call: it reads
// a request and finds its answer. With the website inside, this module is a web
// server for whoever brings it the bytes.
//
// On the page about Postcard a service worker does (docs/examples/media/postcard).
// The browser asks for the card, the request goes to this module, and what it finds
// is what the browser shows. No request leaves the computer.
//
// The answers were compressed and got their HTTP heads while the project was built
// (pack.cs), so serving a page is finding it. For the same request the program for
// Linux sends the same bytes.
// =============================================================================
.include "site.inc"                 // routes, ROUTE_COUNT, and the website

    BSS
    .p2align 3
request:                            // where the request goes: 4,096 bytes at most, and room behind it, because
    .skip 4112                      // names are compared eight bytes at a time
ENDDATA request
reply:                              // the last answer: where it begins, the bytes of it to send, and 1 when the
    .skip 12                        // connection ends with it
ENDDATA reply

// request_address, reply_address: where the caller puts a request, and where the answer is described.
FUNCTION request_address, () -> (i32)
    ADDRESS request
ENDFUNCTION request_address

FUNCTION reply_address, () -> (i32)
    ADDRESS reply
ENDFUNCTION reply_address

// LAST: the connection ends after this request.
.macro LAST
    ADDRESS reply
    i32.const 1
    i32.store 8
.endm

// STARTS eight: whether the header at local 1 begins with eight letters, small or capital. (0x20 is the difference.)
.macro STARTS eight
    local.get 1
    i64.load 0:p2align=0
    i64.const 0x2020202020202020
    i64.or
    i64.const \eight
    i64.eq
.endm

// -----------------------------------------------------------------------------
// read_request(length) -> the length of the request at the start of the buffer, up to and with the empty line, or 0
// when that has not arrived. Notes when the connection must end after it: the visitor asks for that, speaks
// HTTP/1.0, or announces a body, which would be taken for the next request.
//   1 a line   2 the end of what arrived   3 behind the line
// -----------------------------------------------------------------------------
LOCAL_FUNCTION read_request, (i32) -> (i32)
    .local i32, i32, i32
    ADDRESS request
    local.tee 1
    local.set 3
    ADDRESS request
    local.get 0
    i32.add
    local.set 2
    loop
        loop                        // to the line feed
            local.get 3
            local.get 2
            i32.ge_u
            if
                i32.const 0         // the rest has not arrived
                return
            end_if
            local.get 3
            i32.load8_u 0
            local.get 3
            i32.const 1
            i32.add
            local.set 3
            i32.const 10
            i32.ne
            br_if 0
        end_loop
        local.get 3
        local.get 1
        i32.sub
        i32.const 2
        i32.le_u
        if                          // the empty line
            local.get 3
            ADDRESS request
            i32.sub
            return
        end_if
        local.get 1
        ADDRESS request
        i32.eq
        if                          // the first line ends in the version
            local.get 3
            i32.const 5
            i32.sub
            i32.load 0:p2align=0
            i32.const 0xd302e31     // "1.0", and the carriage return
            i32.eq
            if
                LAST
            end_if
        else
            STARTS 0x2d746e65746e6f63       // Content-Length, Content-Type
            STARTS 0x726566736e617274       // Transfer-Encoding
            i32.or
            STARTS 0x697463656e6e6f63       // Connection: close
            local.get 1
            i32.load 12:p2align=0
            i32.const 0x20202020
            i32.or
            i32.const 0x736f6c63
            i32.eq
            i32.and
            i32.or
            if
                LAST
            end_if
        end_if
        local.get 3
        local.set 1
        br 0
    end_loop
    i32.const 0
ENDFUNCTION read_request

// same(a, b, length) -> 1 when the bytes at both places are equal.
LOCAL_FUNCTION same, (i32, i32, i32) -> (i32)
    loop
        local.get 2
        i32.eqz
        if
            i32.const 1
            return
        end_if
        local.get 0
        i32.load8_u 0
        local.get 1
        i32.load8_u 0
        i32.ne
        if
            i32.const 0
            return
        end_if
        local.get 0
        i32.const 1
        i32.add
        local.set 0
        local.get 1
        i32.const 1
        i32.add
        local.set 1
        local.get 2
        i32.const -1
        i32.add
        local.set 2
        br 0
    end_loop
    i32.const 0
ENDFUNCTION same

// -----------------------------------------------------------------------------
// answer(length) -> the length of the request it answered, or 0 when the rest has not arrived. The request is at
// request_address. The answer, all of it or the head for HEAD, is described at reply_address.
//   1 1 for HEAD   2 the path   3 a route   4 the routes that are left   5 the letter behind the path
//   6 what comes back
// -----------------------------------------------------------------------------
FUNCTION answer, (i32) -> (i32)
    .local i32, i32, i32, i32, i32, i32
    ADDRESS reply
    i32.const 0
    i32.store 8
    local.get 0
    CALL read_request
    local.tee 6
    i32.eqz
    if
        i32.const 0
        return
    end_if
    ADDRESS routes
    local.set 3
    ROUTE_COUNT
    local.set 4
    ADDRESS request
    i32.const 4
    i32.add
    local.set 2
    block
        block
            ADDRESS request
            i32.load 0
            i32.const 0x20544547        // "GET "
            i32.eq
            br_if 0
            i32.const 1
            local.set 1
            local.get 2
            i32.const 1
            i32.add
            local.set 2                 // the path starts one byte later
            ADDRESS request
            i32.load 0
            i32.const 0x44414548        // "HEAD"
            i32.eq
            ADDRESS request
            i32.load8_u 4
            i32.const 32
            i32.eq
            i32.and
            br_if 0

            i32.const 0                 // POST and the rest: 405, and no more on this connection, because a
            local.set 1                 // body may follow
            LAST
            local.get 3
            ROUTE_COUNT
            i32.const 1
            i32.add
            i32.const 20
            i32.mul
            i32.add
            local.set 3
            br 1
        end_block
        loop
            local.get 3
            i32.load 0
            local.get 2
            local.get 3
            i32.load 4
            CALL same
            if
                local.get 2
                local.get 3
                i32.load 4
                i32.add
                i32.load8_u 0
                local.tee 5
                i32.const 32            // the whole path, not only its beginning
                i32.eq
                local.get 5
                i32.const 63            // and what follows a question mark is not ours to read
                i32.eq
                i32.or
                br_if 2
            end_if
            local.get 3
            i32.const 20
            i32.add
            local.set 3
            local.get 4
            i32.const -1
            i32.add
            local.tee 4
            br_if 0                     // behind the last one stands the answer for a path that is not there
        end_loop
    end_block
    ADDRESS reply
    local.get 3
    i32.load 8
    i32.store 0
    ADDRESS reply
    local.get 1
    if i32
        local.get 3
        i32.load 16
    else
        local.get 3
        i32.load 12
    end_if
    i32.store 4
    local.get 6
ENDFUNCTION answer
