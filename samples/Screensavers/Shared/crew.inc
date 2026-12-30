// =============================================================================
// crew.inc - the threads of a screensaver.
//
// A picture is made of many short jobs: let every grain fall by one place, do
// that seven times more, let the fires burn. Each job is cut into parts, and
// whichever thread is free takes the next part. So a fast core does more of them
// than a slow one, and nobody waits long for the last.
//
// A module that writes CREW gets
//   help()              the life of a helper thread; it never returns
//   run(what, parts)    a job for all threads, back when its last part is done
//   crew_size(helpers)  tells how many threads are in help()
//   thread              a global with the number of the thread: 0 for the one that calls run, 1 and up for the helpers
// and has to bring part(what, which), which does one part of a job. Two parts of
// one job run at the same time, so they must not write to the same place.
//
// Gears (samples/Gears) explains the instructions behind this, one at a time.
// What is new here is the short watch before a thread sleeps: a picture has some
// twenty jobs, and to wake eight sleeping threads twenty times would cost more
// than a millisecond of the sixteen that a picture has.
// =============================================================================

// Every thread has an instance of the module for itself, and a global belongs to the instance. So this one is each
// thread's own, while memory belongs to all of them.
    .globaltype thread, i32
    .globl thread
    .hidden thread
thread:

// WATCH offset, value, spare: looks at a number of the crew until it is no longer `value`, some ten thousand times.
// Leaves 1 on the stack when the number has changed, and 0 when it is time to sleep. `spare` is a local.
.macro WATCH offset, value, spare
    i32.const 12000
    local.set \spare
    loop i32
        ADDRESS crew
        i32.atomic.load \offset
        local.get \value
        i32.ne
        if i32
            i32.const 1
        else
            local.get \spare
            i32.const 1
            i32.sub
            local.tee \spare
            br_if 1
            i32.const 0
        end_if
    end_loop
.endm

// CREW: the crew's data and functions. Once in a module.
.macro CREW
    BSS
    .p2align 6
crew:                   // Each number that several threads write has 64 bytes to itself.
    .skip 256
ENDDATA crew            //   +0 which job this is   +4 what it is   +8 its parts
                        //   +64 the next part that nobody has taken
                        //   +128 the helpers that are still at work
                        //   +192 how many helpers there are   +196 how many of them have a number

// Does parts of the current job until none is left. Every thread of the job is in here at the same time.
LOCAL_FUNCTION share, () -> ()
    .local i32, i32, i32        // the part, all parts, what the job is
    ADDRESS crew
    i32.load 8
    local.set 1
    ADDRESS crew
    i32.load 4
    local.set 2
    loop
        ADDRESS crew
        i32.const 1
        i32.atomic.rmw.add 64   // in one step, so no part is taken twice
        local.tee 0
        local.get 1
        i32.lt_u
        if
            local.get 2
            local.get 0
            CALL part
            br 1
        end_if
    end_loop
ENDFUNCTION share

// void help(void): the life of a helper thread. It watches for the next job, sleeps when none comes for a while, and
// works on it. It never returns, so it belongs in a worker that has nothing else to do.
//
// Start every helper before the first job. One that comes later would work on a job that does not count it.
//
// To be woken does not mean that there is a new job. `run` writes down the job's number first and wakes the sleepers
// then. When its thread has to wait for a core in between, a helper may have seen the number by itself, done the job and
// gone to sleep before the call comes. If it took that call for a new job, it would count itself out twice, and `run`
// would wait for ever.
FUNCTION help, () -> ()
    .local i32, i32, i32        // the last job it has worked on, how long it has watched, the job that is there now
    ADDRESS crew
    i32.const 1
    i32.atomic.rmw.add 196
    i32.const 1
    i32.add
    global.set thread
    loop
        loop
            WATCH 0, 0, 1
            i32.eqz
            if
                ADDRESS crew
                local.get 0
                i64.const -1    // for as long as it takes
                memory.atomic.wait32 0
                drop
            end_if
            ADDRESS crew
            i32.atomic.load 0
            local.tee 2
            local.get 0
            i32.eq
            br_if 0             // the same job still: that call was late
        end_loop
        local.get 2
        local.set 0
        CALL share
        ADDRESS crew
        i32.const 1
        i32.atomic.rmw.sub 128  // gives the count before this helper left it
        i32.const 1
        i32.eq
        if                      // the last one wakes the thread that waits in run
            ADDRESS crew
            i32.const 1
            memory.atomic.notify 128
            drop
        end_if
        br 0
    end_loop
ENDFUNCTION help

// void crew_size(int32_t helpers): how many threads are in help(). It has to be exact: with a number too small a job
// ends while somebody still works on it, and with one too large it never ends.
FUNCTION crew_size, (i32) -> ()
    ADDRESS crew
    local.get 0
    i32.store 192
ENDFUNCTION crew_size

// void run(int32_t what, int32_t parts): does all parts of a job, together with the helpers. It is back when the last
// part is done, so one job never meets the next.
//
// It may sleep, which a browser forbids to the thread that draws a page. Call it in a worker.
LOCAL_FUNCTION run, (i32, i32) -> ()
    .local i32
    ADDRESS crew
    local.get 0
    i32.store 4
    ADDRESS crew
    local.get 1
    i32.store 8
    ADDRESS crew
    i32.const 0
    i32.atomic.store 64
    ADDRESS crew
    ADDRESS crew
    i32.load 192
    i32.atomic.store 128
    ADDRESS crew
    i32.const 1
    i32.atomic.rmw.add 0        // a new number is a new job; everything above has to be there by now
    drop
    ADDRESS crew
    i32.const -1                // all of them
    memory.atomic.notify 0
    drop
    CALL share
    loop
        ADDRESS crew
        i32.atomic.load 128
        local.tee 0
        if                      // somebody is still at work
            WATCH 128, 0, 2
            i32.eqz
            if
                ADDRESS crew
                local.get 0
                i64.const -1
                memory.atomic.wait32 128
                drop
            end_if
            br 1
        end_if
    end_loop
ENDFUNCTION run
.endm
