// fibers.js - what is behind SPAWN and SLEEP in a browser: WebAssembly functions that wait in the middle of a loop.
//
// A function that JavaScript wraps as "suspending" may answer with a promise. The browser then sets the whole call
// stack of the WebAssembly function aside and goes on with it when the promise is kept. (JavaScript Promise
// Integration: Chrome and Edge 137, Firefox 153, Safari 27.)

/** Whether this browser can set a WebAssembly function aside. */
export const supported = typeof WebAssembly.Suspending === "function";

/**
 * A scheduler for the fibers of one module. Fibers take turns in the order in which they were started, tick after
 * tick, and only one runs at a time: the same rules as in samples/Fibers/fibers.asm.
 */
export class Fibers {
  /** The living ones, in the order of their turns. */
  #ring = [];
  #now = 0;
  #running;

  /**
   * What the module imports as "fibers". `sleep` finds out by itself who calls, because only one can.
   */
  imports = {
    spawn: (routine, argument) => { this.#ring.push({ wake: 0, resume: () => this.#start(routine, argument) }); },
    sleep: new WebAssembly.Suspending((ticks) => new Promise((resume) => {
      const fiber = this.#running;
      fiber.wake = this.#now + ticks;
      fiber.resume = resume;
      fiber.rests(false);
    })),
  };

  /** The module's table, which turns the number in SPAWN into a function. To be set before the first tick. */
  table;

  /** How many are alive. */
  get count() { return this.#ring.length; }

  /**
   * Lets everyone run whose time has come, one after another. A fiber that starts others does so in this same tick.
   * @returns {Promise<void>} Done when all of them wait again.
   * @throws {Error} What a fiber died of, a trap for example.
   */
  async tick() {
    for (let turn = 0; turn < this.#ring.length;) {
      const fiber = this.#running = this.#ring[turn];
      if (fiber.wake > this.#now) { turn++; continue; }
      const over = await new Promise((rests, dies) => {
        fiber.rests = rests;
        fiber.dies = dies;
        fiber.resume();
      });
      // The last living one takes the place of one that is over, and its turn.
      if (!over) turn++;
      else {
        const last = this.#ring.pop();
        if (last !== fiber) this.#ring[turn] = last;
      }
    }
    this.#now++;
  }

  /**
   * Calls a routine for the first time.
   * @param {number} routine Its number in the table.
   * @param {number} argument What it gets.
   */
  #start(routine, argument) {
    const fiber = this.#running;
    WebAssembly.promising(this.table.get(routine))(argument).then(() => fiber.rests(true), (error) => fiber.dies(error));
  }
}
