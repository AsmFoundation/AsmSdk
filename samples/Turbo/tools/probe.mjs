// probe.mjs - compares two functions that should do the same, on random and on extreme pixels. check.mjs uses it to
// test Turbo's functions against FFmpeg's, and find.mjs to find FFmpeg's in the first place.

/** Bytes of memory that a Probe needs. */
const ROOM = 512 * 1024;

/**
 * What the arguments of a function are. Functions with the same answer here can be called with the same ones.
 * @param {string} name One of Turbo's functions.
 * @returns {string} The kind of arguments, one of the cases in "arguments" below.
 */
export function kind(name) {
  const kind = name.replace(/_?\d+x\d+(x\d+)?(_dct8?)?$/, "$2");
  return { satd: "sad", ssd: "sad", sa8d: "sad", satd_x3: "sad_x3", satd_x4: "sad_x4", sub_dct8: "sub_dct", mc_luma: "get_ref" }[kind] ?? kind;
}

/** Calls functions of one build of FFmpeg with made-up arguments, in a part of its memory that nobody else uses. */
export class Probe {
  /** @param {WebAssembly.Memory} memory The build's memory. It grows by half a megabyte. */
  constructor(memory) {
    this.memory = memory;
    this.start = memory.buffer.byteLength;
    memory.grow(ROOM / 65536);
    this.in = this.start + 1024;
    this.out = this.start + ROOM / 2;
    this.seed = 1;
    this.look();
  }

  /** Looks at the memory again. A function that makes it grow leaves the old views without their memory. */
  look() {
    if (this.bytes?.buffer === this.memory.buffer) return;
    this.bytes = new Uint8Array(this.memory.buffer);
    this.words = new Int16Array(this.memory.buffer);
    this.ints = new Int32Array(this.memory.buffer);
  }

  /**
   * The next number of a fixed sequence, so that a failure can be repeated.
   * @param {number} n How many different numbers there are.
   * @returns {number} 0 to n - 1.
   */
  pick(n) {
    this.seed = (Math.imul(this.seed, 1103515245) + 12345) >>> 0;
    return (this.seed >>> 8) % n;
  }

  /**
   * Fills the input with pixels.
   * @param {number} kind 0 noise, 1 only black and white, 2 a soft ramp with a little noise. 3 is for the first call of
   * a function that nobody knows: one dark pixel in four, the rest black. Whatever number such a function reads from
   * there, a length for example, is a small one, and it comes back soon.
   */
  fill(kind) {
    this.look();
    this.small = kind === 3;
    for (let i = this.start; i < this.out; i++) this.bytes[i] = kind === 0 ? this.pick(256) : kind === 1 ? this.pick(2) * 255 : kind === 2 ? (i >> 3) + this.pick(4) : i & 3 ? 0 : this.pick(4);
  }

  /**
   * Writes the shares of a scaling filter: numbers, some of them below zero, that add up to a fixed sum.
   * @param {number} to Where to, an address.
   * @param {number} n How many.
   * @param {number} whole Their sum.
   */
  shares(to, n, whole) {
    const parts = Array.from({ length: n }, () => this.pick(60) - 12), sum = () => parts.reduce((a, b) => a + b, 0);
    while (sum() < 14 * n) parts[this.pick(n)] += 9;
    let left = whole;
    parts.forEach((part, j) => {
      const share = j === n - 1 ? left : Math.round(whole * part / sum());
      this.words[(to >> 1) + j] = share;
      left -= share;
    });
  }

  /**
   * Makes up arguments, as the encoder and the scaler would choose them.
   * @param {string} name One of Turbo's functions. The kind of function decides what its arguments mean.
   * @returns {number[]} The arguments. Pointers lead to the input, and to the output for results.
   */
  arguments(name) {
    const { words, ints, bytes, in: IN, out: OUT } = this, pick = (n) => this.pick(n);
    const block = IN + 16 * pick(8), a = IN + 20000 + pick(64), b = IN + 60000 + pick(64), row = 64 + pick(200);
    switch (kind(name)) {
      case "sad": return [a, pick(2) ? 16 : row, b, 32 + pick(200)];
      case "sad_x3": return [block, a, b, a + 3000 + pick(5), row, OUT];
      case "sad_x4": return [block, a, b, a + 3000 + pick(5), b + 7000 + pick(3), row, OUT];
      case "hadamard_ac": return [a, pick(2) ? 16 : row];
      case "var2": return [block, a & ~15, OUT];
      case "sub_dct": return [OUT, block, a & ~15];
      case "avg": return [OUT + pick(16), 32 + pick(100), a, row, b, 32 + pick(100), pick(2) ? 32 : pick(193) - 64];
      case "get_ref": {
        const pictures = IN + 100000, weight = IN + 100032, own = name === "get_ref";
        for (let i = 0; i < 4; i++) ints[(pictures >> 2) + i] = IN + 30000 + 16000 * i + pick(7);
        [pick(8), pick(128), pick(256) - 128, pick(3) ? 0 : 1].forEach((v, i) => { ints[(weight >> 2) + 8 + i] = v; });
        ints[(OUT + 3072) >> 2] = 32;
        return [OUT, own ? OUT + 3072 : 48, pictures, 100 + pick(20), pick(64) - 32, pick(64) - 32, [16, 8, 4, 20, 12][pick(own ? 5 : 3)], [16, 8, 4, 17, 9, 5][pick(6)], weight];
      }
      case "mc_chroma": return [OUT, OUT + 16, 32, a, row, pick(64) - 32, pick(64) - 32, [8, 4, 2][pick(3)], [16, 8, 4, 2][pick(4)]];
      case "hpel_filter": return [OUT, OUT + 20000, OUT + 40000, IN + 40000, 320, 16 * (1 + pick(16)), 1 + pick(20), OUT + 60000];
      case "lowres": return [IN + 40000, OUT, OUT + 20000, OUT + 40000, OUT + 60000, 512, 256, 8 * (1 + pick(25)), 1 + pick(20)];
      case "quant": case "quant_4x4_dc": {
        const most = this.small ? 3 : [9000, 300, 12][pick(3)], factor = 1 + pick(13107);
        for (let i = 0; i < 64; i++) {
          words[(OUT >> 1) + i] = pick(2 * most + 1) - most;
          words[(IN >> 1) + i] = 1 + pick(26214);
          // A bias times its factor stays below 65,536 in the encoder, so that a 0 stays a 0.
          words[((IN + 256) >> 1) + i] = pick(Math.min(32767, Math.floor(65535 / words[(IN >> 1) + i])) + 1);
        }
        return kind(name) === "quant" ? [OUT, IN, IN + 256] : [OUT, factor, pick(Math.min(32767, Math.floor(65535 / factor)) + 1)];
      }
      case "scale_x": {
        const count = 1 + pick(20), width = 1 + pick(200), filter = IN + 100000, places = IN + 120000;
        for (let i = 0; i < width; i++) {
          this.shares(filter + 2 * i * count, count, 16384);
          ints[(places >> 2) + i] = i * 2 + pick(3);
        }
        return [0, OUT, width, IN + 20000, filter, places, count];
      }
      case "scale_y": {
        const count = 1 + pick(16), width = 1 + pick(200), filter = IN + 100000, rows = IN + 101000, dither = IN + 102000;
        this.shares(filter, count, 4096);
        for (let j = 0; j < count; j++) {
          ints[(rows >> 2) + j] = IN + 10000 + 512 * j;
          for (let i = 0; i < 256; i++) words[((IN + 10000) >> 1) + 256 * j + i] = pick(32768);
        }
        for (let i = 0; i < 8; i++) bytes[dither + i] = pick(128);
        return [filter, count, rows, OUT, width, dither, pick(8)];
      }
      default: throw new Error(`no arguments for ${name}`);
    }
  }

  /**
   * Calls both functions with the same arguments, on the same memory.
   * @param {string} name What they do: one of Turbo's functions. It decides the arguments.
   * @param {Function} expected The one that is right.
   * @param {Function} other The one in question.
   * @returns {string} What was different, or "" when nothing was: neither the result nor a byte of what was written.
   */
  difference(name, expected, other) {
    const size = /^(hpel|lowres)/.test(name) ? 80000 : 4096, { out } = this;
    this.look();
    this.bytes.fill(170, out, out + size);
    const args = this.arguments(name), before = this.bytes.slice(out, out + size);
    const want = expected(...args), wanted = this.bytes.slice(out, out + size);
    this.bytes.set(before, out);
    const got = other(...args);
    this.look();
    const now = this.bytes.slice(out, out + size);
    if (name === "hpel_filter") {
      // It may write a few pixels past the end of a row, as FFmpeg's assembly for PCs does: the encoder draws the
      // borders of a picture afterwards. And the last argument is only its notepad.
      for (const plane of [0, 20000, 40000]) for (let y = 0; y < 62; y++) now.set(wanted.subarray(plane + 320 * y + args[5], plane + 320 * (y + 1)), plane + 320 * y + args[5]);
      now.set(wanted.subarray(60000), 60000);
    }
    if (got !== want) return `${name}(${args}) gives ${got}, not ${want}`;
    const at = Buffer.compare(now, wanted) ? now.findIndex((v, i) => v !== wanted[i]) : -1;
    return at < 0 ? "" : `${name}(${args}) writes ${now[at]} at byte ${at}, not ${wanted[at]}`;
  }
}
