// sqlite.js - SQLite in a web page, with as little around it as a database in memory needs.
//
// sqlite3.wasm is SQLite's own build, unchanged (npm: @sqlite.org/sqlite-wasm). It expects an operating system, and
// gets one that has a clock and nothing else: every other question is answered with "not available". That is enough,
// because a database called ":memory:" opens no file.

const ROW = 100, DONE = 101;                                  // two of SQLite's result codes: a row is there, or no more
const COPY = -1;                                             // SQLITE_TRANSIENT: SQLite makes a copy of what it is given

/** An open database, and SQLite's C interface for whoever needs more of it. */
export class Database {
  /** SQLite's exports: its functions, and its table of function pointers. */
  sqlite;
  /** The memory that SQLite works in. */
  memory;
  /** The address of the open database: what C calls sqlite3*. */
  address;

  /**
   * Loads SQLite and opens an empty database in memory.
   * @param {URL} address Where sqlite3.wasm is.
   * @returns {Promise<Database>} The database.
   * @throws {Error} When SQLite does not load or start.
   */
  static async open(address) {
    const self = new Database();
    self.memory = new WebAssembly.Memory({ initial: 256, maximum: 32768 });
    /** The memory as it is now: when it grows, an older view is empty. */
    const view = () => new DataView(self.memory.buffer);
    const known = {
      memory: self.memory,
      emscripten_date_now: () => Date.now(),
      emscripten_get_now: () => performance.now(),
      emscripten_get_heap_max: () => 2 ** 31,
      emscripten_resize_heap: (bytes) => { try { self.memory.grow(Math.ceil((bytes - self.memory.buffer.byteLength) / 65536)); return 1; } catch { return 0; } },
      clock_time_get: (clock, precision, to) => { view().setBigUint64(to, BigInt(Date.now()) * 1000000n, true); return 0; },
      environ_sizes_get: (count, size) => { view().setUint32(count, 0, true); view().setUint32(size, 0, true); return 0; },
      environ_get: () => 0,
    };
    const module = await WebAssembly.compileStreaming(fetch(address)), imports = {};
    for (const { module: from, name } of WebAssembly.Module.imports(module)) (imports[from] ??= {})[name] = known[name] ?? (() => -52);     // ENOSYS
    self.sqlite = (await WebAssembly.instantiate(module, imports)).exports;
    self.sqlite.__wasm_call_ctors();
    const slot = self.sqlite.sqlite3_malloc(8), name = self.text(":memory:");
    const code = self.sqlite.sqlite3_open(name, slot);
    self.address = view().getUint32(slot, true);
    if (code) throw new Error(`SQLite did not start: ${code}`);
    return self;
  }

  /**
   * Copies bytes into SQLite's memory, for it to keep or to be given back with sqlite3_free.
   * @param {Uint8Array} bytes What to copy.
   * @returns {number} Where they are.
   */
  bytes(bytes) {
    const at = this.sqlite.sqlite3_malloc(bytes.length || 1);
    new Uint8Array(this.memory.buffer, at, bytes.length).set(bytes);
    return at;
  }

  /**
   * Copies a text into SQLite's memory, with the zero byte that C expects at its end.
   * @param {string} text The text.
   * @returns {number} Where it is.
   */
  text(text) { return this.bytes(new TextEncoder().encode(`${text}\0`)); }

  /**
   * Ends with SQLite's own message when a call did not work.
   * @param {number} code What the call returned.
   * @throws {Error} When that is not 0.
   */
  check(code) {
    if (code) throw new Error(this.read(this.sqlite.sqlite3_errmsg(this.address)));
  }

  /**
   * Reads a text that SQLite points to.
   * @param {number} at Where it begins; it ends at the first zero byte.
   * @returns {string} The text.
   */
  read(at) {
    const memory = new Uint8Array(this.memory.buffer);
    return new TextDecoder().decode(memory.subarray(at, memory.indexOf(0, at)));
  }

  /**
   * Prepares a statement that can run many times.
   * @param {string} sql One statement; ?1, ?2 and so on are its values.
   * @returns {(...values: (string | Float32Array)[]) => string[][]} Runs it with these values, and gives back the rows.
   * A list of numbers is stored as a blob of 32-bit floats.
   * @throws {Error} With SQLite's message, now or when it runs.
   */
  prepare(sql) {
    const slot = this.sqlite.sqlite3_malloc(4), text = this.text(sql);
    this.check(this.sqlite.sqlite3_prepare_v2(this.address, text, -1, slot, 0));
    const statement = new DataView(this.memory.buffer).getUint32(slot, true);
    return (...values) => {
      values.forEach((value, i) => {
        const bytes = typeof value === "string" ? new TextEncoder().encode(value) : new Uint8Array(value.buffer, value.byteOffset, value.byteLength), at = this.bytes(bytes);
        const bind = typeof value === "string" ? this.sqlite.sqlite3_bind_text : this.sqlite.sqlite3_bind_blob;
        this.check(bind(statement, i + 1, at, bytes.length, COPY));
        this.sqlite.sqlite3_free(at);
      });
      const rows = [], width = this.sqlite.sqlite3_column_count(statement);
      let code;
      while ((code = this.sqlite.sqlite3_step(statement)) === ROW) rows.push(Array.from({ length: width }, (_, i) => this.read(this.sqlite.sqlite3_column_text(statement, i))));
      this.sqlite.sqlite3_reset(statement);
      if (code !== DONE) this.check(code);
      return rows;
    };
  }
}

/**
 * Adds vec_distance to a database: the assembly of samples/Colors/Page/vec.wasm.s.
 * @param {Database} database The database.
 * @param {URL} address Where vec.wasm is.
 * @returns {Promise<void>} Done when SQL can use it.
 * @throws {Error} When the module does not load, or SQLite refuses the function.
 */
export async function addDistance(database, address) {
  const { sqlite, memory } = database;
  const { instance: { exports } } = await WebAssembly.instantiateStreaming(fetch(address), { env: { memory }, sqlite3: sqlite });
  // SQLite calls a function through its number in the table. This one gets the next free number.
  const table = sqlite.__indirect_function_table, number = table.grow(1);
  table.set(number, exports.distance);
  database.check(exports.sqlite3_vec_init(database.address, number));
}
