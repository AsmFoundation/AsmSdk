/**
 * The screensaver "The Horde": one of the undead staggers out of the fog, then the camera rises, and there are a million.
 * They run against a wall, climb over each other until the pile is as high as the wall, and pour into the city behind it.
 * The module (horde.wasm.s) moves them. This script is the night: it aims the searchlights and the guns, lets shells fall,
 * flies the camera, and ends each night with a bomb. The next one has another weather.
 *
 * Lengths are meters. x runs along the wall and starts over after 1024 meters, z leads away from the wall over the plain,
 * and y is up. The wall stands from z = 96 to z = 104, and the city lies below 96.
 */
import { dice, ease, smooth } from "./kit.mjs";
import { HIGH, LAMPS, Night, SPOTS } from "./horde-light.mjs";

/** The wall's outer face, and where along it the piles grow: in the middle between two towers. */
const WALL = 104, RAMPS = [192, 448, 704, 960];
/** How many seconds the first shot takes: nobody but one is to be seen. */
const ALONE = 13;
/**
 * The nights, in turn. `above` and `below` light everything a little, `burning` is the city, `moon` comes from behind the
 * horde, `haze` is the fog's own color and `murk` how much of the light it takes on each meter.
 */
const NIGHTS = [
  { above: [.013, .019, .033], below: [.005, .0045, .0045], burning: [1.55, .52, .115], moon: [.165, .215, .305], haze: [.0050, .0068, .0100], murk: .0030, storm: 0 },
  { above: [.017, .013, .017], below: [.007, .0045, .004], burning: [2.10, .60, .105], moon: [.270, .150, .095], haze: [.0110, .0070, .0065], murk: .0036, storm: 0 },
  { above: [.011, .018, .026], below: [.0045, .005, .0055], burning: [1.05, .42, .115], moon: [.120, .170, .232], haze: [.0048, .0070, .0092], murk: .0048, storm: 1 },
];

/** @param {number[]} a A direction. @param {number[]} b Another. @returns {number[]} The direction square to both. */
const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
/** @param {number[]} a A direction. @returns {number[]} The same with length 1. */
const unit = (a) => { const l = Math.hypot(...a) || 1; return a.map((v) => v / l); };
/** @param {number} x A way along the wall. @returns {number} The shorter way around, from -512 to 512. */
const wrap = (x) => x - Math.round(x / 1024) * 1024;
/** @param {number} a From. @param {number} b To. @param {number} t How far, 0 to 1. @returns {number} The number in between. */
const mix = (a, b, t) => a + (b - a) * t;

/** The saver. The stage calls {@link fit} for a new size and {@link frame} for every picture. */
export class Saver {
  /** The module's name, and the most memory that its project allows, in pages of 64 KiB. */
  static module = "horde";
  static memory = 1536;
  /** How light becomes a picture. */
  static look = { bloom: .16, exposure: 1.75, follow: .25, vignette: .45, grain: .032, film: 1, tint: [1.0, 1, 1.0] };

  /**
   * @param {import("./kit.mjs").Kit} kit What to draw with.
   * @param {{exports: object, memory: WebAssembly.Memory, threads: number}} crew The module.
   * @param {number} seed The same number plays the same nights, as far as the pace of the computer allows.
   */
  constructor(kit, crew, seed) {
    Object.assign(this, { kit, crew, roll: dice(seed), night: new Night(kit), turn: 0, lighter: 0, picture: 0, now: 0 });
    this.count = this.measure();
    this.begin();
  }

  /**
   * How many bodies this computer can carry: the module moves them for a moment, and if that takes too long, half as many.
   * @returns {number} A million, or the largest half, quarter or eighth of it whose step takes less than 13 ms.
   */
  measure() {
    for (let count = 1 << 20; count > 1 << 17; count >>= 1) {
      this.open(count);
      this.people();
      let best = 1e9;
      for (let i = 0; i < 12 && (i < 2 || best < 40); i++) { const began = performance.now(); this.crew.exports.step(); best = Math.min(best, performance.now() - began); }
      if (best < 13) return count;
    }
    return 1 << 17;
  }

  /**
   * Makes room in the module, and views of everything in it.
   * @param {number} count How many bodies.
   * @throws {Error} When there is not enough memory.
   */
  open(count) {
    const at = this.crew.exports.begin(count), { buffer } = this.crew.memory;                       // after begin: it may have grown
    if (!at) throw new Error("There is not enough memory for the horde");
    const info = this.info = new Int32Array(buffer, at, 128);
    this.real = new Float32Array(buffer, at, 128);
    this.bytes = new Uint8Array(buffer);
    this.bodies = Object.fromEntries(["x", "z", "y", "vx", "vz", "vy", "stride"].map((name, i) => [name, new Float32Array(buffer, info[1] + i * 0x400000, count)]));
    this.bodies.what = new Uint32Array(buffer, info[1] + 0x1C00000, count);
    this.ground = new Float32Array(buffer, info[4], 1 << 20);
    this.danger = new Uint8Array(buffer, info[5], 1 << 20);
    this.drift = new Float32Array(buffer, info[7], 1024);
    this.grid = new Float32Array(buffer, info[2], 4 << 20);
    this.real.set([1 / 60, 1, WALL, HIGH - 2.6, 2], 36);
    this.real[42] = HIGH;
    this.real[43] = 500 ** 2;                                                                       // beyond that, the ground shows a crowd (GROUND_PAINT)
    this.view([512, 60, 400], [0, 0, -1], [0, 1, 0], [1, 0, 0], .9, .5);
    for (let z = 96; z < WALL; z++) this.ground.fill(HIGH, z * 1024, z * 1024 + 1024);
  }

  /** Puts everybody on the plain, each with looks and a stride of their own, and nobody near the one of the first shot. */
  people() {
    const { x, z, y, vx, vz, vy, stride, what } = this.bodies, { roll } = this, [sx, sz] = this.star = [RAMPS[1 + this.turn % 2] + 30, 330];
    for (let i = 0; i < x.length; i++) {
      x[i] = roll() * 1024; z[i] = 122 + roll() * 874; y[i] = vx[i] = vy[i] = 0; vz[i] = -1; stride[i] = roll() * 40; what[i] = roll() * 65536;
      if (Math.abs(x[i] - sx) < 26 && z[i] > sz - 60 && z[i] < sz + 5 + Math.abs(x[i] - sx) * .5) z[i] += 95;
    }
    x[0] = sx; z[0] = sz; what[0] = 6535; stride[0] = 0; this.far = 0;
    // They gather where the ramps are to grow: each quarter of the wall has a drift towards its middle.
    for (let i = 0; i < 1024; i++) { const d = wrap(i - RAMPS.reduce((a, b) => Math.abs(wrap(i - a)) < Math.abs(wrap(i - b)) ? a : b)); this.drift[i] = -Math.sign(d) * 3.2 * Math.min(1, Math.abs(d) / 30) * (Math.abs(d) > 118 ? (128 - Math.abs(d)) / 10 : 1); }
  }

  /** Starts a night. */
  begin() {
    this.open(this.count);
    this.people();
    this.air = NIGHTS[this.turn % NIGHTS.length];
    this.base = RAMPS[1 + this.turn % 2];
    this.turn++;
    Object.assign(this, { clock: 0, puffs: [], blasts: [], shells: [], lights: [], burning: [], carpet: null, bomb: null, salvo: 0, bolt: 0, shake: 0, lift: 0, over: 0, rush: .30, speed: .30, lit: false, shooting: false, shot: -1 });
    this.guns = RAMPS.flatMap((x) => [-49, -22, 22, 49].map((d) => ({ x: (x + d + 1024) % 1024, aim: 0, to: 0, far: 60, on: 0, wait: this.roll() * 2 })));
    // Six searchlights on the towers around the place where the film plays. They wander over the plain, each for itself.
    this.beams = Array.from({ length: SPOTS }, (_, i) => ({ x: (this.base + (i - 2.5) * 128 + 1024) % 1024, at: [0, 160], to: [0, 160], on: 0, start: 14.5 + i * .9, wait: 0 }));
    this.night.scars.fill(0);
    this.map();
    // What happens, and when, in seconds.
    this.plan = [[29.5, "run"], [45, "guns"], [57, "shells"], [79, "fire"], [88, "shells"], [113, "fire"], [121, "shells"], [this.film().slice(0, 10).reduce((sum, [seconds]) => sum + seconds, 0), "refill"], [146, "bomb"], [this.film().slice(0, -1).reduce((sum, [seconds]) => sum + seconds, 0), "rise"]];
  }

  /** Builds what does not move: the wall with its towers and lamps, the city, and what lies about on the plain. */
  map() {
    const list = [], { roll } = this;
    /** @param {number} x Middle. @param {number} y Middle. @param {number} z Middle. @param {number} a Half its length. @param {number} b Half its height. @param {number} c Half its depth. @param {number} kind What it is made of. @param {number} [lamp] How bright. */
    const block = (x, y, z, a, b, c, kind, lamp = 0) => list.push(x, y, z, a, b, c, kind, lamp);
    for (let x = 0; x < 1024; x += 16) {
      block(x + 8, HIGH / 2 - .6, 99.6, 8, HIGH / 2 - .6, 3.6, 0);
      block(x + 8, HIGH - .7, 100, 8, .5, 4.4, 0);
      block(x, HIGH / 2 - 1, 103.1, .9, HIGH / 2 - 1, .75, 0);                                      // ribs
      block(x, HIGH / 2 - 1, 95.6, .8, HIGH / 2 - 1, .6, 0);
      block(x + 8, 3.4, 95.7, 8, .14, .14, 1); block(x + 8, 3.9, 95.7, 8, .09, .09, 1);             // and pipes on the inside
      block(x + 8, HIGH + .45, 96.4, 8, .06, .06, 1); block(x + 8, HIGH + .95, 96.4, 8, .05, .05, 1);
      block(x, HIGH + .35, 96.4, .06, .65, .06, 1);
      if (x % 32 === 0) { block(x + 8, HIGH - 2.6, 104.9, .55, .10, .22, 3, .55); block(x + 8, HIGH - 2.35, 104.4, .62, .13, .55, 1); }
    }
    for (let i = 0; i < 8; i++) {                                                                   // towers, each with a searchlight on top
      const x = i * 128;
      block(x, HIGH / 2 + 5, 100, 6, HIGH / 2 + 5, 5.4, 0); block(x, HIGH + 11, 100, 7.4, 1.1, 6.6, 0); block(x, HIGH + 14, 98, 3.4, 2.4, 3, 1);
      block(x - 6.6, HIGH + 12.8, 106, .12, .12, .12, 4, 2); block(x + 6.6, HIGH + 12.8, 106, .12, .12, .12, 4, 2);
      block(x, HIGH + 24, 98, .12, 8, .12, 1); block(x, HIGH + 32.2, 98, .16, .16, .16, 4, 2);
    }
    for (const gun of this.guns) { block(gun.x, HIGH + .7, 102.6, 1.5, .9, .25, 1); block(gun.x, HIGH + 1.0, 103.4, .12, .12, 1.0, 1); }
    this.fires = [];
    for (let k = 0; k < 560; k++) {                                                                 // the city, with a square behind each ramp
      const x = roll() * 1024, z = 66 - roll() ** .8 * 430, ramp = Math.min(...RAMPS.map((r) => Math.abs(wrap(x - r))));
      if (ramp < 62 && z > 2) continue;
      const tall = (8 + roll() ** 3 * 66) * (1 + smooth(60, -200, z) * 1.2), a = 6 + roll() * 9, c = 6 + roll() * 9, broken = roll();
      block(x, tall / 2, z, a, tall / 2, c, 2);
      // A quarter of the houses has lost a corner of its upper floors: what is left stands beside it.
      if (broken < .5) { const up = tall * (.10 + roll() * .30), s = roll() < .5 ? 1 : -1; block(x + s * a * .5, tall + up / 2, z, a * .5, up / 2, c * (.4 + roll() * .6), 2); if (broken < .2) block(x - s * a * .2, tall + up * .2, z + c * .3, a * .28, up * .22, c * .3, 2); }
      if (roll() < .12) block(x, tall + 5, z, .12, 5, .12, 1);
      if (roll() < .16) this.fires.push({ x, y: tall - 2, z, size: 6 + roll() * 9, seed: roll() * 100 });
    }
    for (let k = 0; k < 14; k++) this.fires.push({ x: roll() * 1024, y: 0, z: 84 - roll() * 60, size: 1.5 + roll() * 2.5, seed: roll() * 100 });
    // The squares behind the ramps: cars, barriers that nobody stands behind any more, and what fell from the houses.
    for (const ramp of RAMPS) {
      for (let k = 0; k < 13; k++) { const x = ramp + (roll() - .5) * 112, z = 12 + roll() * 68, turned = roll() < .5; block(x, .72, z, turned ? .92 : 2.1, .42, turned ? 2.1 : .92, 1); block(x, 1.36, z, turned ? .78 : 1.05, .28, turned ? 1.05 : .78, 1); if (roll() < .3) this.fires.push({ x, y: .8, z, size: 1.1 + roll() * 1.2, seed: roll() * 100 }); }
      for (let k = 0; k < 9; k++) { const x = ramp + (roll() - .5) * 104, z = 40 + (k % 3) * 14 + roll() * 3; for (let i = 0; i < 4; i++) if (roll() < .8) { block(x + i * 2.3, .25, z, 1.05, .25, .32, 0); block(x + i * 2.3, .75, z, 1.05, .28, .13, 0); } }
      for (let k = 0; k < 70; k++) { const s = .1 + roll() ** 3 * .9; block(ramp + (roll() - .5) * 124, s * .5, 4 + roll() * 88, s * (.6 + roll()), s * .55, s * (.6 + roll()), 0); }
      for (const side of [-1, 1]) for (const z of [22, 58]) { const x = ramp + side * 41; block(x, 3.6, z, .09, 3.6, .09, 1); block(x - side * .9, 7.1, z, .95, .06, .06, 1); block(x - side * 1.7, 7.0, z, .30, .06, .12, 3, roll() < .5 ? .3 : 0); }
    }
    for (let k = 0; k < 170; k++) {                                                                 // wrecks and tank traps
      const x = roll() * 1024, z = 126 + roll() ** 1.5 * 760;
      if (Math.abs(x - this.star[0]) < 20 && Math.abs(z - this.star[1]) < 40) continue;
      if (roll() < .5) { block(x, .75, z, 2.1, .55, .95, 1); block(x - .2, 1.5, z, 1.1, .35, .8, 1); }
      else { block(x, .8, z, 1.3, .13, .13, 1); block(x, .8, z, .13, 1.2, .13, 1); block(x, .8, z, .13, .13, 1.3, 1); }
    }
    this.blocks = list;
  }

  /** Takes a new size. @param {number} w The picture's width in pixels. @param {number} h Its height. */
  fit(w, h) {
    const first = !this.ready;
    if (first) { this.night.prepare(); this.ready = true; this.night.build(this.blocks); }
    // Several samples in a pixel smooth the edges. In a very large picture nobody misses them.
    this.night.fit(w, h, this.lighter > 0 || w * h > 5e6 ? 0 : 4);
    if (first) this.weigh();
  }

  /**
   * Finds out what the graphics chip can draw: it paints the view from the middle of the crowd, with the wall and the burning city
   * behind it. If the picture has to be small for that, there is less in it: edges that nobody smooths, then fewer bodies in full,
   * and at last a smaller horde.
   */
  weigh() {
    const { kit } = this, turn = this.turn - 1;
    /** Makes this night begin. A night draws the city anew, so the graphics chip has to get it again. */
    const again = () => { this.turn = turn; this.begin(); this.night.build(this.blocks); };
    for (;;) {
      Object.assign(this, { clock: 60, plan: [], fixed: [[this.base + 36, 4, 420], [this.base, 3, 100], 60] });
      const time = kit.weigh(() => this.frame(0, .001), (w, h) => this.fit(w, h));
      if (time < 26 && (this.lighter > 2 || kit.w > kit.wanted[0] * .75)) break;
      if (this.lighter < 3) { if (time > 40) this.lighter = 2; this.ease(); }                       // far too slow: no steps in between
      else if (this.count > 1 << 17) { this.count >>= 1; again(); }
      else break;
    }
    this.fixed = null;
    again();
  }

  /** Takes less upon itself, because the computer has too much to do: rougher edges and fewer bodies in full first, and from the next night on a smaller horde. */
  ease() {
    if (this.lighter < 3) { this.lighter++; this.fit(this.kit.w, this.kit.h); }
    else if (this.count > 1 << 16) this.count >>= 1;
  }

  /** @returns {{bodies: number, seen: number, over: number, clock: number}} What the page tells about it: `over` is how many are behind the wall. */
  told() { return { bodies: this.info[0], seen: this.seen ?? 0, over: this.over, clock: this.clock }; }

  // ------------------------------------------------------------------------------------------------ what happens

  /** @param {number} x A place along the wall. @param {number} z A place away from it. @returns {number} How high the ground and the pile are there. */
  height(x, z) { return this.grid[(Math.min(1023, Math.max(0, z | 0)) * 1024 + (x & 1023)) * 4]; }

  /**
   * Lets something explode: bodies fly, the ground burns, fire and smoke rise.
   * @param {number} x Where. @param {number} z Where.
   * @param {number} size The radius in which everybody is thrown.
   * @param {number} push How fast those near the middle fly away, in meters a second.
   */
  explode(x, z, size, push) {
    const { roll } = this, y = this.height(x, z);
    if (this.blasts.length < 7) this.blasts.push({ x, z, size, push, lift: push * .85 });            // the eighth belongs to the bomb
    this.lights.push({ x, y: y + 3 + size * .3, z, size: size * 8, hue: [1, .50, .17], power: 5 + size * .30, left: 1, fall: 2.6 - Math.min(1.6, size * .02) });
    this.night.scorch(x, z, size * .55, 1);
    const near = Math.max(0, 1 - Math.hypot(wrap(x - this.eye[0]), z - this.eye[2], y - this.eye[1]) / (size * 14));
    this.shake = Math.max(this.shake, near * Math.min(1.6, size * .07));
    for (let k = 0; k < 10; k++) { const a = roll() * 6.28, v = roll() * size * .5; this.puff(x + Math.cos(a) * size * .1, y + 1 + roll() * size * .15, z + Math.sin(a) * size * .1, Math.cos(a) * v, 3 + roll() * size * .9, Math.sin(a) * v, size * (.18 + roll() * .18), size * .9, [2.3, .95, .26], 1, .45 + roll() * .55, 1); }
    // Mud and smoke: a dark fountain that stands for some seconds.
    for (let k = 0; k < 12; k++) { const a = roll() * 6.28, v = roll() * size * .30; this.puff(x + Math.cos(a) * size * .2, y + 1 + roll() * 2, z + Math.sin(a) * size * .2, Math.cos(a) * v, 2 + roll() * size * .55, Math.sin(a) * v, size * .2, size * (.25 + roll() * .25), [.075, .064, .056], .9, 2.8 + roll() * 3, 0); }
    for (let k = 0; k < 16 + size; k++) { const a = roll() * 6.28, v = 6 + roll() * push * 1.3; this.puff(x, y + 1, z, Math.cos(a) * v, 5 + roll() * push * 1.3, Math.sin(a) * v, .04 + roll() * .05, 0, [7, 2.5, .5], 1, .7 + roll() * 1.3, 2, 9.8); }
  }

  /**
   * Lets a little cloud, flame or spark fly.
   * @param {number} x Place. @param {number} y Place. @param {number} z Place. @param {number} vx Speed. @param {number} vy Speed. @param {number} vz Speed.
   * @param {number} size Its radius. @param {number} grow How much it grows in a second. @param {number[]} hue Its color. @param {number} thick How dense it is.
   * @param {number} life How many seconds it lasts. @param {number} kind 0 smoke, 1 fire, 2 a streak along its way. @param {number} [heavy] How fast it falls.
   */
  puff(x, y, z, vx, vy, vz, size, grow, hue, thick, life, kind, heavy = 0) {
    if (this.puffs.length < 5000) this.puffs.push({ x, y, z, vx, vy, vz, size, grow, hue, thick, life, left: life, kind, heavy, spin: this.roll() * 6.28, seed: this.roll() });
  }

  /** @param {string} what What the plan has for this moment. */
  happen(what) {
    const { roll, base } = this;
    if (what === "run") this.rush = 2.3;
    if (what === "guns") this.shooting = true;
    if (what === "shells") this.salvo = 10;
    if (what === "refill") this.refill();
    if (what === "rise") this.rise();
    if (what === "fire") this.carpet = { x: base - 130 + roll() * 40, z: 175 + roll() * 50, left: 24, wait: 0 };
    if (what === "bomb") {
      const x = base + 40, z = 440;
      this.bomb = { x, z, r: 0, age: 0 };
      this.shooting = false;
      this.salvo = 0;
      this.shake = 2.4;
      // The fire that rushes out at its foot. The cloud above is drawn by the graphics chip alone (CLOUD in horde-light.mjs).
      for (let k = 0; k < 60; k++) { const a = roll() * 6.28, r = Math.sqrt(roll()) * 46; this.puff(x + Math.cos(a) * r, 4 + roll() * 20, z + Math.sin(a) * r, Math.cos(a) * r * .9, 8 + roll() * 26, Math.sin(a) * r * .9, 12 + roll() * 12, 7, [2.4, .95, .23], 1, .9 + roll() * 2.6, 1); }
    }
  }

  /**
   * Fills the plain again. After two minutes most of the million are at the wall. This happens at a cut, so that nobody sees
   * it: the piles at the other ramps, which are not in the picture, and a part of this one go back to where they came from.
   */
  refill() {
    const { x, z, y, vy, what } = this.bodies, { roll, base } = this;
    for (let i = 0; i < x.length; i++) if (z[i] > WALL && z[i] < 260 && (Math.abs(wrap(x[i] - base)) > 75 || roll() < .25)) { x[i] = roll() * 1024; z[i] = 150 + roll() * 850; y[i] = vy[i] = 0; what[i] &= 0xFFFF; }
  }

  /** Puts some of the fallen before the camera of the last shot. They get up, one after the other: a night ends as it began. */
  rise() {
    const { x, z, y, vx, vy, vz, what } = this.bodies, { roll, base } = this;
    for (let i = 1; i < 110; i++) {
      const far = 4 + roll() ** 1.6 * 70;
      x[i] = (base + 80 + (roll() - .58) * (far + 2) * 1.3 + 1024) % 1024; z[i] = 168 + far; y[i] = vx[i] = vy[i] = vz[i] = 0;
      what[i] = what[i] % 43690 | 0x20000 | Math.floor(60 * (1 + roll() * 12)) << 20;                // lies there for one to thirteen seconds
    }
  }

  /** Guns, shells, fire and the bomb. @param {number} dt Seconds since the last picture. */
  fight(dt) {
    const { roll, danger } = this;
    this.painted = [];
    /** Marks cells for the module: whoever stands there is in danger. @param {number} x Place. @param {number} z Place. @param {number} r Radius. @param {number} what Which danger. */
    const paint = (x, z, r, what) => {
      for (let j = Math.max(WALL, Math.floor(z - r)); j <= Math.min(1023, z + r); j++) for (let i = Math.floor(x - r); i <= x + r; i++) if ((i + .5 - x) ** 2 + (j + .5 - z) ** 2 < r * r) { const at = j * 1024 + (i & 1023); if (!danger[at]) this.painted.push(at); danger[at] = what; }
    };
    if (this.shooting) for (const gun of this.guns) {
      if ((gun.wait -= dt) < 0) { gun.wait = 1.2 + roll() * 2.4; gun.on = roll() < .8 ? 1 : 0; gun.to = (roll() - .5) * 1.1; gun.far = 26 + roll() * 95; }
      gun.aim = ease(gun.aim, gun.to, 1.6, dt);
      if (!gun.on) continue;
      const far = gun.far, x = gun.x + Math.sin(gun.aim) * far + (roll() - .5) * 5, z = 104 + Math.cos(gun.aim) * far + (roll() - .5) * 8, y = this.height(x, z);
      paint(x, z, 1.7, 1);
      const d = unit([wrap(x - gun.x), y + .8 - HIGH - 1, z - 104.4]), v = 320;
      if (this.picture % 2 === 0) this.puff(gun.x + d[0] * 2, HIGH + 1, 104.4 + d[2] * 2, d[0] * v, d[1] * v, d[2] * v, .035, 0, [10, 5.4, 1.6], 1, Math.min(.5, far / v), 2);
      if (roll() < .5) { this.puff(gun.x, HIGH + 1, 105 + roll() * .6, 0, 0, 0, .35 + roll() * .5, 0, [5, 3.2, 1.1], 1, .04, 1); if (Math.abs(wrap(gun.x - this.eye[0])) < 90) this.lights.push({ x: gun.x, y: HIGH + 1.4, z: 106, size: 16, hue: [1, .66, .30], power: 2.2, left: 1, fall: 30 }); }
      if (roll() < .25) this.puff(x, y + .4, z, (roll() - .5) * 2, 2 + roll() * 3, (roll() - .5) * 2, .3, 1.4, [.09, .06, .05], .55, .6, 0);
    }
    if (this.salvo > 0) {
      this.salvo -= dt;
      if (roll() < dt * 4.2) this.shells.push({ x: (this.base + (roll() - .5) * 620 + 1024) % 1024, z: 138 + roll() ** 1.4 * 330, y: 130, size: 7 + roll() * 9 });
    }
    if (this.carpet) {
      const c = this.carpet;
      if ((c.wait -= dt) < 0) {
        c.wait = .11;
        c.x += 11; c.left--;
        this.explode((c.x + 1024) % 1024, c.z + (roll() - .5) * 10, 9 + roll() * 3, 17);
        this.burning.push({ x: (c.x + 1024) % 1024, z: c.z, left: 12 });
        if (!c.left) this.carpet = null;
      }
    }
    for (const spot of this.burning) {
      const strong = Math.min(1, spot.left / 3);
      spot.left -= dt;
      paint(spot.x, spot.z, 6.5, 2);
      if (roll() < .6 * strong) this.puff(spot.x + (roll() - .5) * 11, .5, spot.z + (roll() - .5) * 11, 0, 4 + roll() * 6, 0, 1.6 + roll() * 2.6, 1.6, [2.2, .84, .20], 1, .5 + roll() * .8, 1);
      if (roll() < .10) this.puff(spot.x + (roll() - .5) * 10, 5, spot.z, .6, 5 + roll() * 3, .4, 2.4, 2.4, [.04, .035, .033], .7, 6, 0);
    }
    this.burning = this.burning.filter((spot) => spot.left > 0);
    for (const shell of this.shells) {
      shell.y -= 150 * dt;
      this.puff(shell.x - 6, shell.y, shell.z - 3, 40, -150, 20, .06, 0, [4, 2, .8], 1, .05, 2);
      if (shell.y < this.height(shell.x, shell.z)) { shell.done = true; this.explode(shell.x, shell.z, shell.size, 11 + shell.size * .75); }
    }
    this.shells = this.shells.filter((shell) => !shell.done);
    for (const [i, blast] of this.blasts.entries()) { this.real.set([blast.x, blast.z, blast.push, blast.lift], 96 + i * 4); paint(blast.x, blast.z, blast.size, 3 + i); }
    this.blasts = [];
    if (this.bomb) {
      // The ring of the bomb: with every picture a little farther out, everybody in it is thrown.
      const { bomb } = this, from = bomb.r, to = bomb.r += 95 * dt, near = Math.hypot(wrap(this.eye[0] - bomb.x), this.eye[2] - bomb.z);
      bomb.age += dt;
      if (from < near && to >= near) this.shake = 3 * Math.exp(-this.eye[1] / 90);                    // now it is here
      if (to < 720) {
        this.real.set([(bomb.x + 1024) % 1024, bomb.z, 30 + 900 / (8 + from * .1), 15 + 700 / (14 + from * .3)], 96 + 28);
        for (let j = Math.max(WALL, Math.floor(bomb.z - to)); j <= Math.min(1023, bomb.z + to); j++) {
          const h = Math.sqrt(Math.max(0, to * to - (j - bomb.z) ** 2)), l = Math.sqrt(Math.max(0, from * from - (j - bomb.z) ** 2));
          for (let i = Math.floor(l); i <= Math.min(511, h); i++) for (const s of [-1, 1]) { const at = j * 1024 + ((Math.floor(bomb.x) + s * i) & 1023); if (!danger[at]) this.painted.push(at); danger[at] = 10; }
        }
        for (let k = 0; k < 24; k++) { const a = roll() * 6.28, b = to - roll() * 8; this.puff(bomb.x + Math.cos(a) * b, 2 + roll() * 9, bomb.z + Math.sin(a) * b, Math.cos(a) * 62, 9 + roll() * 12, Math.sin(a) * 62, 5 + roll() * 6, 11, [.115, .092, .076], .62, 1.3 + roll() * 1.6, 0); }
      }
    }
    if (this.air.storm && roll() < dt * .22) { this.bolt = 1; this.where = [(roll() - .5) * 3, -roll() * 3]; }
    this.bolt = Math.max(0, this.bolt - dt * (2.2 + 3 * roll()));
    for (const puff of this.puffs) { puff.left -= dt; puff.vy -= puff.heavy * dt; puff.x += puff.vx * dt; puff.y += puff.vy * dt; puff.z += puff.vz * dt; puff.size += puff.grow * dt; if (puff.kind < 2) { puff.vx *= 1 - 1.4 * dt; puff.vz *= 1 - 1.4 * dt; puff.vy *= 1 - .5 * dt; } }
    this.puffs = this.puffs.filter((puff) => puff.left > 0 && puff.y > -1);
    for (const light of this.lights) light.left -= light.fall * dt;
    this.lights = this.lights.filter((light) => light.left > 0);
  }

  /**
   * Moves the searchlights. Each looks for a new place on the plain every few seconds. In the first shot the first of them
   * finds the one who staggers there, and passes on.
   * @param {number} dt Seconds since the last picture.
   */
  search(dt) {
    const { roll } = this, [sx, sz] = this.star;
    for (const [i, beam] of this.beams.entries()) {
      const found = i === 0 && this.clock < ALONE + 1, wanted = found ? this.clock > 5.2 && this.clock < 10.4 : this.clock > beam.start;
      beam.on = ease(beam.on, wanted && !this.bomb ? 1 : 0, found ? 5 : 8, dt);
      beam.much = found ? .30 : 1;
      if (found) { beam.x = (this.base + 64 + 1024) % 1024; beam.at = [sx - beam.x + mix(-46, 46, smooth(4.8, 10.8, this.clock)), sz + 3]; beam.to = [...beam.at]; continue; }
      if ((beam.wait -= dt) < 0) { beam.wait = 2.5 + roll() * 4; beam.to = [(roll() - .5) * 190, 128 + roll() ** 1.5 * (this.rush < 1 ? 420 : 260)]; }
      for (const k of [0, 1]) beam.at[k] = ease(beam.at[k], beam.to[k], .6, dt);
    }
  }

  // ------------------------------------------------------------------------------------------------ the camera

  /**
   * Tells the module and the drawing where the camera is.
   * @param {number[]} eye Its place. @param {number[]} ahead Where it looks. @param {number[]} up What is up for it. @param {number[]} right What is right.
   * @param {number} wide How far it sees to the side, for each meter ahead. @param {number} high The same upwards.
   */
  view(eye, ahead, up, right, wide, high) {
    // A body in full has 728 triangles, and in the middle of the crowd 47,000 stand within 58 meters. So that distance shrinks until
    // there are no more than some 8,000 of them. Those behind are pictures of a body, which look the same from there.
    // A small graphics chip gets fewer.
    const many = this.info[64], most = [8000, 8000, 3000, 1000][this.lighter];
    this.reach = Math.min(this.lighter > 1 ? 30 : 58, Math.max(this.lighter > 2 ? 9 : 16, (this.reach ?? 40) * Math.min(1.03, Math.max(.6, Math.sqrt(most / Math.max(1, many))))));
    this.real.set([...eye, 0, ...right, 0, ...up, 0, ...ahead, 0, wide, high, (this.lighter > 1 ? 6 : 11) ** 2, this.reach ** 2], 16);
  }

  /**
   * The film: which place the camera is at, and what it looks at, for each moment of the night. Each shot tells how long it
   * takes, and gets the time in it from 0 to 1.
   * @returns {Array} Pairs of seconds and a function that gives the place, the place looked at and the lens (degrees upwards).
   */
  film() {
    const { base } = this, [x, z] = this.star;
    return [
      // One of them, face to face; then up and up, until there are a million.
      [ALONE, (t) => { const s = smooth(0, 1, t); return [[x - .75 + 1.0 * s, 1.36 + .22 * s, z - 2.5 - 1.7 * s], [x + .04, 1.50 - .06 * s, z], 33]; }],
      [19, (t) => { const s = smooth(0, 1, t), h = 1.58 * (150 / 1.58) ** s; return [[x + .25 - 34 * s * s, h, z - 4.2 - 118 * s ** 1.5], [x + 40 * s, 1.44 + 6 * s, z + 6 * s + 250 * s ** 2], 33 + 19 * s]; }],
      // Over their heads to the wall.
      [12, (t) => [[base + 78 - 70 * t, 6.5 + 4 * Math.sin(t * 3.1), mix(430, 178, t)], [base + 8 - 20 * t, 15 + 4 * t, 100], 52]],
      [10, (t) => [[base + 36 - 14 * t, 2.6 + 1.0 * t, 146 - 8 * t], [base - 8, 13 + 5 * t, 104], 60]],
      // Along the wall from above, with the guns on its edge.
      [10, (t) => [[base + 58 - 16 * t, HIGH + 9 - 2 * t, 123 - 4 * t], [base - 24, 6, 109], 50]],
      [12, (t) => [[base - 118 + 44 * t, 24 - 5 * t, 176 - 14 * t], [base + 4, 11 + 3 * t, 108], 38]],
      // Far away and high: the whole plain.
      [14, (t) => [[base - 170 + 90 * t, 96 + 34 * t, 44 + 14 * t], [base + 30 + 30 * t, 0, 300], 50]],
      [13, (t) => [[base + 30 - 25 * t, 8 + 24 * t, 150 - 30 * t], [base, 15 + 16 * t, 102], 56]],
      // Over the wall, and down with them into the city.
      [13, (t) => [[base + 36 - 22 * t, HIGH + 9 - 13 * t, 72 - 10 * t], [base - 2, HIGH + 1 - 7 * t, 101], 56]],
      [12, (t) => [[base - 30 + 12 * t, 2.6 + 1.6 * t, 52 - 8 * t], [base + 6, 15 - 4 * t, 98], 60]],
      [15, (t) => { const s = smooth(0, 1, t); return [[base - 130 + 70 * s, mix(48, 176, s), mix(66, 6, s)], [base + 10, 4, mix(120, 330, s)], 52]; }],
      // The bomb from far away, then from the wall, where its wave arrives, and then what stands over the plain.
      [4.7, (t) => [[base - 60 + 8 * t, 176 + 4 * t, 6], [base + 14, 24 + 14 * t, 330 + 10 * t], 54]],
      [3.4, (t) => [[base - 26 + 3 * t, HIGH + 5.2, 97.5], [base + 34, 44 + 26 * t, 440], 62]],
      [10, (t) => [[base - 190 + 40 * t, 38 + 26 * t, 130 - 16 * t], [base + 26, 78 + 26 * t, 440], 58]],
      [17, (t) => [[base + 84 - 3 * t, 1.15 + .35 * t, 166 - 2 * t], [base + 62, 46 + 10 * t, 300], 66]],
    ];
  }

  /**
   * Moves the camera.
   * @param {number} dt Seconds since the last picture.
   * @returns {boolean} Whether the film is over.
   */
  shoot(dt) {
    if (this.clock < ALONE) this.star = [this.bodies.x[0], this.bodies.z[0]];                       // the camera goes with the one
    const film = this.film();
    let at = this.clock, shot;
    for (shot of film) { if (at < shot[0]) break; at -= shot[0]; }
    const number = film.indexOf(shot), t = Math.min(1, at / shot[0]);
    let [eye, to, lens] = this.fixed ?? shot[1](t);
    if (this.shot !== number) { if (number > 1) this.kit.cut(); this.shot = number; this.lift = 0; }
    this.shake = ease(this.shake, 0, 2.4, dt);
    // Somebody holds this camera, and explosions shake whoever does.
    const n = this.now, rattle = this.shake * .5, hand = Math.min(.05, eye[1] * .012);
    eye = [eye[0] + Math.sin(n * 47) * rattle * .4 + Math.sin(n * 1.1) * hand, Math.max(eye[1] + Math.sin(n * 53) * rattle * .4 + Math.sin(n * 1.7) * hand, .4), eye[2] + Math.sin(n * 41) * rattle * .3];
    // Never inside a pile: the camera is lifted over it.
    const over = this.clock > 33 ? this.height(Math.floor(eye[0] + 1024) & 1023, eye[2]) + 1.9 - eye[1] : 0;
    this.lift = at < dt * 2 ? Math.max(0, over) : ease(this.lift, Math.max(0, over), 3, dt);
    eye[1] += this.lift;
    const ahead = unit([to[0] - eye[0], to[1] - eye[1], to[2] - eye[2]]), right = unit(cross(ahead, [0, 1, 0])), up = cross(right, ahead), high = Math.tan(lens * Math.PI / 360), wide = high * this.kit.w / this.kit.h;
    Object.assign(this, { eye, ahead, up, right, high, wide });
    this.view([(eye[0] % 1024 + 1024) % 1024, eye[1], eye[2]], ahead, up, right, wide, high);
    return shot === film.at(-1) && t >= 1;
  }

  // ------------------------------------------------------------------------------------------------ a picture

  /**
   * One picture.
   * @param {number} now Seconds since the saver began.
   * @param {number} dt Seconds since the last picture.
   */
  frame(now, dt) {
    this.now = now;
    this.clock += dt;
    this.picture++;
    while (this.plan.length && this.plan[0][0] <= this.clock) this.happen(this.plan.shift()[1]);
    const over = this.shoot(dt);
    this.fight(dt);
    this.search(dt);
    this.speed = ease(this.speed, this.bomb ? .32 : this.rush, .5, dt);
    this.real[36] = Math.min(dt, 1 / 30);
    this.real[37] = this.speed;
    this.crew.exports.step();
    for (const at of this.painted) this.danger[at] = 0;
    this.over = this.info[12];
    this.draw(now, dt);
    if (over) { this.kit.cut(); this.begin(); this.night.build(this.blocks); }
  }

  /**
   * The lights of this picture, those first that matter most to the camera.
   * @param {number} now Seconds since the saver began.
   * @returns {{spots: Float32Array, lamps: Float32Array}} Both as {@link Night.draw} takes them.
   */
  lamps(now) {
    const { eye } = this, x0 = (eye[0] % 1024 + 1024) % 1024, spots = new Float32Array(SPOTS * 12), lamps = new Float32Array(LAMPS * 8), flicker = Math.sin(now * 31) * Math.sin(now * 17);
    const beams = this.beams.map((beam) => {
      const from = [wrap(beam.x - x0), HIGH + 14 - eye[1], 103 - eye[2]], to = [from[0] + beam.at[0], -eye[1], beam.at[1] - eye[2]];
      return { from, way: unit(to.map((v, i) => v - from[i])), power: 4.0 * beam.on * beam.much, near: beam.on ? Math.hypot(to[0], to[2]) : 1e6 };
    }).sort((a, b) => a.near - b.near);
    for (const [i, { from, way, power }] of beams.entries()) spots.set([...from, Math.cos(.078), ...way, 180, power, power * .95, power * .84, 0], i * 12);
    const lights = this.lights.map((light) => ({ ...light, d: Math.hypot(wrap(light.x - x0), light.z - eye[2]) })).sort((a, b) => a.d - b.d).slice(0, LAMPS - 2);
    for (const spot of this.burning.filter((_, i) => i % 7 === 3).slice(0, LAMPS - lights.length)) lights.push({ x: spot.x, y: 4, z: spot.z, size: 52, hue: [1, .38, .08], power: (2.6 + flicker) * Math.min(1, spot.left / 3), left: 1 });
    // The bomb takes the last place: a second sun for a moment, and then an ever darker red.
    if (this.bomb) { const { x, z, age } = this.bomb; lights[Math.min(lights.length, LAMPS - 1)] = { x, y: 46 + age * 13, z, size: 1000, hue: [1, .42 + .4 * Math.exp(-age * 2), .10 + .6 * Math.exp(-age * 2)], power: 15 * Math.exp(-age * 1.1) + 2.2 * Math.exp(-age * .22), left: 1, glow: .10 }; }
    for (const [i, light] of lights.entries()) { const much = light.power * Math.min(1, light.left) ** 2; lamps.set([wrap(light.x - x0), light.y - eye[1], light.z - eye[2], light.size, ...light.hue.map((v) => v * much), light.glow ?? 1], i * 8); }
    return { spots, lamps };
  }

  /**
   * The smoke and fire of this picture, from far to near: what flies about, what burns in the city for as long as the
   * night lasts, the lamps of the searchlights, and ashes in the air around the camera.
   * @param {number} now Seconds since the saver began.
   * @returns {{soft: number[], sharp: number[]}} Twelve numbers for each, as {@link Night.draw} takes them: smoke and fire, and what is small and thin.
   */
  smoke(now) {
    const { eye, ahead } = this, x0 = (eye[0] % 1024 + 1024) % 1024, all = [];
    /** Adds one, unless it is behind the camera. @param {number} x Place. @param {number} y Place. @param {number} z Place. @param {number} size Its radius. @param {number[]} hue Its color. @param {number} thick How dense it is. @param {number[]} more Its angle and a number of its own, or its way. @param {number} kind What it is. */
    const add = (x, y, z, size, hue, thick, more, kind) => {
      const rx = wrap(x - x0), ry = y - eye[1], rz = z - eye[2], d = rx * ahead[0] + ry * ahead[1] + rz * ahead[2];
      if (d > -size) all.push([d, rx, ry, rz, size, ...hue, thick, ...more, kind]);
    };
    for (const p of this.puffs) add(p.x, p.y, p.z, p.size, p.hue, p.thick * (p.kind ? 1 : Math.min(1, (p.life - p.left) * 4)) * Math.min(1, p.left / p.life * 1.6), p.kind === 2 ? [p.vx * .028, p.vy * .028, p.vz * .028] : [p.spin + now * .15, p.seed, 0], p.kind);
    for (const { x, y, z, size, seed } of this.fires) {
      if (Math.abs(wrap(x - x0)) > 520) continue;
      for (let k = 0; k < 7; k++) { const t = (now * (.50 + .06 * k) + seed + k / 7) % 1; add(x + Math.sin(seed * 9 + k * 2.3) * size * .5 * (1 - t) + t * size * .3, y + t * size * 2.3, z, size * (.85 - .5 * t), [2.0, .74, .16], Math.sin(t * 3.14) ** .7, [seed + k, (seed * .13 + k * .37) % 1, 0], 1); }
      for (let k = 0; k < 7; k++) { const t = (now * .045 + seed * .31 + k / 7) % 1, up = t * (60 + size * 14); add(x + up * .32 + Math.sin(seed + k * 1.7 + t * 5) * size * .6, y + size + up, z + up * .10, size * (1 + 5.5 * t), [.050, .043, .040], .78 * Math.min(1, t * 6) * (1 - t), [seed + k + t, seed * .17 + k * .29 % 1, 0], 0); }
    }
    for (const beam of this.beams) if (beam.on > .02) {
      const from = [wrap(beam.x - x0), HIGH + 14 - eye[1], 103 - eye[2]], way = unit([beam.at[0], -HIGH - 14, beam.at[1] - 103]), to = unit(from), into = Math.max(0, -(way[0] * to[0] + way[1] * to[1] + way[2] * to[2])), power = beam.on * (3 + 60 * into ** 24);
      add(beam.x, HIGH + 14, 105.4, .45 + .8 * into ** 24, [power, power * .95, power * .84], 1, [0, .5, 0], 1);
    }
    // Rain, or ashes: glowing near the city, and grey out on the plain. There are always as many around the camera.
    if (this.air.storm) for (let k = 0; k < 900; k++) {
      /** A drop's own chance, the same in every picture. @param {number} i Which one. @returns {number} From 0 to 1. */
      const r = (i) => { const v = Math.sin(k * 12.9898 + i * 78.233) * 43758.5453; return v - Math.floor(v); }, box = [26, 16, 26], bright = 1 + 6 * this.bolt;
      const p = [r(1) * box[0] + now * 2.6, r(2) * box[1] - now * (13 + 3 * r(4)), r(3) * box[2] + now * 1.1].map((v, i) => { const q = (v - eye[i]) % box[i]; return eye[i] + (q + box[i]) % box[i] - box[i] / 2; });
      if (p[1] > .1) add(...p, .003, [.055 * bright, .062 * bright, .074 * bright], 1, [.09, -.52, .04], 2);
    }
    else for (let k = 0; k < 220; k++) {
      /** An ash's own chance, the same in every picture. @param {number} i Which one. @returns {number} From 0 to 1. */
      const r = (i) => { const v = Math.sin(k * 12.9898 + i * 78.233) * 43758.5453; return v - Math.floor(v); }, box = [46, 24, 46];
      const p = [r(1) * box[0] + now * (1.1 + r(4)), r(2) * box[1] - now * (.35 + .5 * r(5)) + Math.sin(now * .9 + k) * .4, r(3) * box[2] + now * .5 + Math.sin(now * .7 + k * 2) * .5].map((v, i) => { const q = (v - eye[i]) % box[i]; return eye[i] + (q + box[i]) % box[i] - box[i] / 2; });
      if (p[1] < .1) continue;
      const hot = (r(6) < .35 ? 1 : .0) * (1 - smooth(150, 300, p[2])) + (this.bomb && r(6) < .2 ? .7 : 0), glow = .5 + .5 * Math.sin(now * (3 + 5 * r(7)) + k);
      add(...p, .006 + .010 * r(8), hot ? [5 * hot * glow, 1.5 * hot * glow, .25 * hot * glow] : [.05, .053, .058], 1, [0, 0, 0], -1);
    }
    all.sort((a, b) => b[0] - a[0]);
    /** @param {(kind: number) => boolean} fits Which kinds. @returns {number[]} The numbers of all of these, the farthest first. */
    const some = (fits) => all.filter((one) => fits(one[12])).flatMap((one) => one.slice(1));
    return { soft: some((kind) => kind === 0 || kind === 1), sharp: some((kind) => kind !== 0 && kind !== 1) };
  }

  /** Gathers what is to be seen, and draws the picture. @param {number} now Seconds since the saver began. @param {number} dt Seconds since the last picture. */
  draw(now, dt) {
    const { eye, right, up, ahead, wide, high, info, kit, air, clock } = this, near = .12, far = 2600, x0 = (eye[0] % 1024 + 1024) % 1024;
    // The camera's matrix, column after column. Depth runs from -1 to 1, as WebGL wants it.
    const a = (far + near) / (far - near), lens = [right[0] / wide, up[0] / high, ahead[0] * a, ahead[0], right[1] / wide, up[1] / high, ahead[1] * a, ahead[1], right[2] / wide, up[2] / high, ahead[2] * a, ahead[2], 0, 0, -2 * far * near / (far - near), 0];
    const lists = [0, 1, 2].map((i) => [info[8 + i], Math.min(info[48 + i * 16], [65536, 262144, 1048576][i])]);
    this.seen = lists.reduce((sum, [, count]) => sum + count, 0);
    // In the first shot the fog hides everybody but one. After the bomb the air is full of ashes.
    const alone = 1 - smooth(ALONE + 1, ALONE + 15, clock), after = this.bomb ? smooth(1, 9, this.bomb.age) : 0, flash = this.bomb ? Math.exp(-this.bomb.age * 3.2) : 0, bright = this.bolt * 1.2;
    /** A light of the air with this moment's lightning in it. @param {number[]} color The light. @param {number} much How strong it is now. @param {number[]} add What a bolt adds. @returns {number[]} The sum. */
    const light = (color, much, add) => color.map((v, i) => v * much + bright * add[i]);
    this.night.draw({
      bytes: this.bytes, lists, crowd: info[41], eye: [x0, eye[1], eye[2]], lens, aim: [...right, ...up, ...ahead], wide: [wide, high], planes: [near, far],
      air: { above: light(air.above, 1, [.10, .12, .17]), below: air.below, burning: light(air.burning, 1 - .45 * after - .72 * alone, [0, 0, 0]), moon: light(air.moon, (1 - .6 * after) * mix(.45, 1, smooth(-.6, .5, ahead[2])), [.3, .34, .4]), haze: light(air.haze, 1 + .8 * alone + 1.2 * after, [.035, .042, .055]), murk: mix(air.murk, .040, alone) + .0045 * after },
      dust: .012 * smooth(.4, 1.6, this.speed) + .02 * after, ...this.lamps(now), puffs: this.smoke(now), bomb: this.bomb && [wrap(this.bomb.x - x0), -eye[1], this.bomb.z - eye[2], this.bomb.age], rain: air.storm, calm: this.rush < 1 || this.bomb ? .92 : .16, way: this.far += this.speed * 4.2 * dt, seconds: now, bolt: this.bolt, where: this.where ?? [0, 0],
    });
    this.night.cool(this.picture);
    // White for a moment, and black between two nights.
    kit.look.exposure = Saver.look.exposure * (1 + 14 * flash);
    const end = this.film().reduce((sum, [seconds]) => sum + seconds, 0);
    kit.look.fade = smooth(0, 3, clock) * (1 - smooth(end - 3, end - .2, clock));
    kit.finish(now, dt);
  }

  // ------------------------------------------------------------------------------------------------ for tests and pictures

  /**
   * Goes to a moment of the night at once: the same steps as always, without drawing them.
   * @param {number} second Which second of the night.
   * @returns {object} What {@link told} tells then.
   */
  skip(second) {
    this.draw = () => { };
    while (this.clock < second) this.frame(this.now + 1 / 60, 1 / 60);
    delete this.draw;
    this.kit.cut();
    return this.told();
  }

  /** Begins another night at once. @param {number} which 0 the moon, 1 the red one, 2 the storm. @returns {object} What {@link told} tells. */
  turnTo(which) {
    this.turn = which;
    this.begin();
    this.night.build(this.blocks);
    return this.told();
  }

  /** Holds the camera at a place. @param {?number[]} eye Its place; null lets the film go on. @param {number[]} to What it looks at. @param {number} lens Degrees upwards. @returns {object} What {@link told} tells. */
  hold(eye, to, lens) { this.fixed = eye && [eye, to, lens]; return this.told(); }
}
