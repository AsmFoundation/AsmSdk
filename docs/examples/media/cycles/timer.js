// timer.js - the worker that measures for the page about Cycles, as samples/Cycles/App/Program.cs does: every time is
// held against a loop of additions right before and right after it. Each of these waits for the one before, which
// takes one cycle, so that loop is a clock that rises and falls with the core's own.
//
// From the page: anything, to measure (again).
// To the page:   { names } once; { name, kind, cycles } whenever one of an instruction's two numbers is known better;
//                { done } with the milliseconds; { error } when it cannot run.

/** How often everything is measured, and the milliseconds after which three times are enough. */
const PASSES = 7, PATIENCE = 8000;
const loaded = WebAssembly.instantiateStreaming(fetch(new URL("probes.wasm", import.meta.url)));

/**
 * How many copies of its instruction a function has: what generate.cs writes.
 * @param {"chained" | "alone"} kind Whether each waits for the one before.
 * @param {string} name The instruction.
 * @returns {number} The copies in one round.
 */
const copies = (kind, name) => (kind === "chained" ? 32 : 6 * (/^i(32|64)\./.test(name) ? 8 : 10));

/**
 * Finds the steps of this browser's clock, which are coarse on purpose.
 * @returns {number} Milliseconds, 1 at most.
 */
function grain() {
  let least = 1;
  for (let i = 0; i < 5; i++) {
    const from = performance.now();
    let now;
    do now = performance.now(); while (now === from);
    least = Math.min(least, now - from);
  }
  return least;
}

/**
 * The middle one of some numbers: an interruption makes a time longer, and an average would show it.
 * @param {number[]} numbers The numbers, which end up sorted.
 * @returns {number} The middle one.
 */
const median = (numbers) => numbers.sort((a, b) => a - b)[numbers.length >> 1];

onmessage = async () => {
  try {
    const { instance: { exports } } = await loaded;
    const names = Object.keys(exports).filter((name) => name.startsWith("chained.")).map((name) => name.slice(8));
    postMessage({ names });
    const begun = performance.now(), step = grain(), long = Math.max(1.5, Math.min(20, 25 * step));

    // A browser compiles a function quickly first, and well once it has run for a while.
    for (const name of names) {
      for (const kind of ["chained", "alone"]) {
        const end = performance.now() + 4;
        do exports[`${kind}.${name}`](1000); while (performance.now() < end);
      }
    }
    await new Promise((resolve) => setTimeout(resolve, 120));

    /**
     * Runs a function and takes its time. It begins at the moment when the browser's clock makes a step. When it ends, the
     * clock is half a step behind on average. In Firefox and Safari a step is a millisecond, so this matters.
     * @param {(rounds: number) => number} run The function.
     * @param {number} rounds How often it goes around.
     * @returns {number} Milliseconds.
     */
    const time = (run, rounds) => {
      const before = performance.now();
      let from;
      do from = performance.now(); while (from === before);
      run(rounds);
      return performance.now() - from + step / 2;
    };
    /**
     * Finds how many rounds take about that long.
     * @param {(rounds: number) => number} run The function.
     * @returns {number} The rounds.
     */
    const enough = (run) => {
      for (let rounds = 500; ; rounds *= 2) {
        const ms = time(run, rounds);
        if (ms > long / 2) return Math.ceil(rounds * long / ms);
      }
    };
    const clock = exports["chained.i32.add"], ticks = enough(clock);

    // Pass after pass over the whole table: after the first one every line has its numbers, and the others make them
    // more exact. What disturbs the computer for a moment then spoils one time of an instruction and not all of them.
    const jobs = names.flatMap((name) => ["chained", "alone"].map((kind) => {
      const run = exports[`${kind}.${name}`];
      return { name, kind, run, rounds: enough(run), good: [] };
    }));
    let before = time(clock, ticks);
    for (let pass = 0; pass < PASSES && (pass < 3 || performance.now() - begun < PATIENCE); pass++) {
      for (const { name, kind, run, rounds, good } of jobs) {
        for (let tries = 1; ; tries++) {
          const ms = time(run, rounds), after = time(clock, ticks), steady = Math.abs(after - before) < Math.max(0.05 * before, 2 * step);
          const cycles = (ms / rounds / copies(kind, name)) / ((before + after) / 2 / ticks / 32);
          before = after;
          // When the clock's two readings agree, the core's speed held and nobody interrupted.
          if (!steady && tries < 4) continue;
          good.push(cycles);
          break;
        }
        postMessage({ name, kind, cycles: median(good) });
      }
    }
    postMessage({ done: performance.now() - begun });
  } catch (error) {
    postMessage({ error: String(error) });
  }
};
