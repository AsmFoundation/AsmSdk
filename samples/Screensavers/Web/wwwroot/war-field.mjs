/**
 * The armies of The Folding War, as a general sees them: 4,096 regiments, where each one belongs, whom it attacks, when it
 * flees, and everything on the field that does not move by itself, from castles to maple trees. The module (war.wasm.s) does
 * the same for every single soldier.
 *
 * The two armies form the sign of yin and yang. Each half turns around its eye like a whirl in water, so the front between
 * them, an S across the whole field, is always in motion. In each eye stands a castle that the other side holds.
 *
 * Lengths are paper units, and y points down.
 */
import { KINDS, thing } from "./war-paint.mjs";
import { BRIDGES, HIGH, SPAN, WIDE, riverAt, shoreAt } from "./war-paper.mjs";

/** The sign: where its middle is, the half axes of its ellipse, and how large an eye is, when the whole has the radius 1. */
export const MIDDLE = [WIDE / 2, HIGH / 2], REACH = [7800, 3900], EYE = .122;
/** How fast each half turns around its eye, in radians a second. At this pace soldiers just keep up with their regiments. */
const SPIN = .0118;
/** What a regiment does: it keeps its place in the army, attacks, flees, or rides in the great charge. */
const FOLLOWS = 0, ATTACKS = 1, FLEES = 2, CHARGES = 3;
/** A figure that nobody has painted, for places that stay empty. */
export const NOTHING = 127;
/** How large the squares are in which regiments look for each other. */
const NEAR = 256;

/** @param {number} p A place in the sign, from -1 to 1. @param {number} q The same downwards. @returns {number} Which side it belongs to: 0 the cool colors, 1 the warm ones. */
const sideAt = (p, q) => {
  const upper = Math.hypot(p, q + .5), lower = Math.hypot(p, q - .5);
  if (upper < EYE) return 1;
  if (lower < EYE) return 0;
  return upper < .5 ? 0 : lower < .5 ? 1 : p < 0 ? 0 : 1;
};

/** The armies and their field. */
export class Field {
  /**
   * @param {{exports: object, memory: WebAssembly.Memory}} crew The module.
   * @param {number} count How many figures there are in all: a multiple of 8192, at most 1,048,576.
   * @throws {Error} When the browser does not give the module its memory.
   */
  constructor({ exports, memory }, count) {
    const at = exports.begin(count);
    if (!at) throw new Error("The browser gives no memory for the armies");
    const { buffer } = memory, n = count / 256, info = new Int32Array(buffer, at, 32), body = (k) => new Float32Array(buffer, info[1] + k * 0x400000, count);
    Object.assign(this, {
      exports, count, n, info, real: new Float32Array(buffer, at, 32), bytes: new Uint8Array(buffer), x: body(0), y: body(1), vx: body(2), vy: body(3), what: new Uint32Array(buffer, info[1] + 0x1000000, count),
      units: new Float32Array(buffer, info[5], n * 16), orders: new Int32Array(buffer, info[5], n * 16), forms: new Float32Array(buffer, info[6], 4096), danger: new Uint8Array(buffer, info[4], 1 << 21),
      cuts: new Float32Array(buffer, info[12], 1024), cutSides: new Int32Array(buffer, info[12], 1024), seen: new Float32Array(buffer, info[13], 1024), seenMore: new Int32Array(buffer, info[13], 1024),
      home: new Float32Array(n * 2), face: new Float32Array(n), pace: new Float32Array(n), foe: new Int32Array(n), away: new Float32Array(n), mode: new Uint8Array(n), left: new Float32Array(n), squares: new Int32Array(2048), next: new Int32Array(n),
      marked: [], used: 0, round: 0, charge: null, props: 0,
    });
    this.shapes();
  }

  /** Eight ways for 247 soldiers to stand, in files and ranks: a block, a line, a wedge, a crane's wings, fish scales, a ring, a column and a crowd. */
  shapes() {
    const { forms } = this, wide = (i) => i % 32 - 15.5;
    /** @param {number} f Which of the eight. @param {(i: number) => number[]} place Where the i-th soldier stands: how far to the side, and how far ahead. */
    const set = (f, place) => { for (let i = 0; i < 256; i++) { const [aside, ahead] = place(i); forms[f * 512 + i] = aside; forms[f * 512 + 256 + i] = ahead; } };
    set(0, (i) => [i % 16 - 7.5, 7.5 - (i >> 4)]);
    set(1, (i) => [wide(i), 3.5 - (i >> 5)]);
    set(2, (i) => { const row = Math.floor(Math.sqrt(i)); return [(i - row * row - row) * .8, 7.5 - row]; });
    set(3, (i) => [wide(i), Math.abs(wide(i)) * .5 - 1 - (i >> 5)]);
    set(4, (i) => { const [a, b] = [[0, 5.5], [-5.6, 0], [5.6, 0], [0, -5.5], [11.2, -5.5]][Math.min(4, Math.floor(i / 50))]; return [a + (i % 50) % 7 - 5.8, b + 3 - Math.floor((i % 50) / 7)]; });
    set(5, (i) => { let r = 9, k = i; while (k >= Math.floor(r * 6.283)) { k -= Math.floor(r * 6.283); r -= 1; } const a = k / Math.floor(r * 6.283) * 6.283; return [Math.cos(a) * r, Math.sin(a) * r]; });
    set(6, (i) => [i % 8 - 3.5, 15.5 - (i >> 3)]);
    set(7, (i) => { const r = Math.sqrt((i + .5) / 256) * 9.6, a = i * 2.39996; return [Math.cos(a) * r, Math.sin(a) * r]; });
  }

  /**
   * Lets all homes drift with the two whirls. The way back is exact enough: that is how the sign becomes perfect at the right moment.
   * @param {number} seconds How long; negative goes back in time.
   */
  drift(seconds) {
    const { home, n } = this;
    for (let i = 0; i < n * 2; i += 2) {
      let p = home[i], q = home[i + 1], u = 0, v = 0;
      // Half a step to find out how fast it goes there, and with that the whole step.
      for (let half = 0; half < 2; half++) {
        const x = half ? home[i] + u * seconds * .5 : p, y = half ? home[i + 1] + v * seconds * .5 : q, up = y + .5, down = y - .5, a = (x * x + up * up) / .3025, b = (x * x + down * down) / .3025, wa = SPIN * Math.exp(-a * a), wb = SPIN * Math.exp(-b * b);
        u = -up * wa - down * wb;
        v = x * (wa + wb);
      }
      home[i] = p + u * seconds;
      home[i + 1] = q + v * seconds;
    }
  }

  /** @param {number} p A place in the sign. @param {number} q The same downwards. @returns {number[]} Where that is on the paper. */
  spot(p, q) { const c = Math.cos(this.slant), s = Math.sin(this.slant); return [MIDDLE[0] + REACH[0] * (p * c - q * s), MIDDLE[1] + REACH[1] * (p * s + q * c)]; }

  /**
   * Sets both armies up anew. All of the million are somewhere else afterwards, so nobody may be looking.
   * @param {object} season Which trees and colors, from war.mjs.
   * @param {() => number} roll Chance.
   * @param {number} ahead In how many seconds the sign shall be perfect.
   */
  arrange(season, roll, ahead) {
    const { n, home, units, orders, face, forms, x, y, what } = this;
    this.slant = (roll() < .5 ? 1 : -1) * (Math.PI / 2 + (roll() - .5) * .7);
    const c = Math.cos(this.slant), s = Math.sin(this.slant), spots = [];
    // As many places as there are regiments, in rows like bricks. If they are too few, everybody stands a little closer.
    for (let wide = Math.sqrt(Math.PI * REACH[0] * REACH[1] / n) * 1.03; spots.length < n; wide *= .995) {
      spots.length = 0;
      for (let j = 0, v = -REACH[1]; v < REACH[1]; v += wide * .92, j++) for (let u = -REACH[0] + (j & 1) * wide * .55; u < REACH[0]; u += wide / .92) {
        const a = (u + (roll() - .5) * wide * .2) / REACH[0], b = (v + (roll() - .5) * wide * .2) / REACH[1];
        if (a * a + b * b < 1) spots.push([a * c + b * s, b * c - a * s]);
      }
    }
    for (let i = spots.length - 1; i > 0; i--) { const j = Math.floor(roll() * (i + 1)); [spots[i], spots[j]] = [spots[j], spots[i]]; }
    // Clans have lands of their own: each regiment wears the color of the nearest of some capitals.
    const capitals = Array.from({ length: 44 }, (_, i) => { const r = Math.sqrt(roll()), a = roll() * 6.283; return [Math.cos(a) * r, Math.sin(a) * r, i % 5]; });
    for (let r = 0; r < n; r++) {
      const [p, q] = spots[r], side = sideAt(p, q), a = r * 16, chance = roll();
      let clan = 0, best = 9;
      for (const [u, v, which] of capitals) { const d = (u - p) ** 2 + (v - q) ** 2 + roll() * .004; if (d < best) { best = d; clan = which; } }
      const kind = chance < .34 ? 0 : chance < .60 ? 1 : chance < .74 ? 2 : chance < .86 ? 3 : 4, shape = roll();
      home[r * 2] = p; home[r * 2 + 1] = q;
      units[a + 4] = kind === 4 ? 11.5 : 7.6; units[a + 5] = kind === 4 ? 14 : 9.6;
      orders[a + 7] = side;
      orders[a + 8] = [shape < .5 ? 0 : shape < .72 ? 1 : shape < .84 ? 4 : shape < .94 ? 3 : 5, shape < .4 ? 0 : shape < .75 ? 7 : 2, shape < .7 ? 1 : 3, shape < .8 ? 1 : 0, shape < .6 ? 2 : 6][kind];
      orders[a + 9] = kind * 16;
      orders[a + 10] = side * 8 + clan + (roll() < .4 ? 16 : 0);
      orders[a + 11] = 0;
    }
    this.mode.fill(FOLLOWS);
    this.foe.fill(-1);
    this.away.fill(1e9);
    this.charge = null;
    for (let k = 0; k < ahead; k++) this.drift(-1);
    // Everybody takes their place at once, a little beside it. A generator of chance in place: this happens a million times.
    let seed = Math.floor(roll() * 0x7fffffff) | 1;
    for (let r = 0; r < n; r++) {
      const a = r * 16, [ux, uy] = this.spot(home[r * 2], home[r * 2 + 1]), side = orders[a + 7], way = Math.atan2(MIDDLE[1] - uy, MIDDLE[0] - ux) + (roll() - .5) * .6, co = Math.cos(way), si = Math.sin(way), shape = orders[a + 8] * 512;
      face[r] = way;
      this.left[r] = roll() * 8;
      units[a] = ux; units[a + 1] = uy; units[a + 2] = co; units[a + 3] = si; units[a + 6] = 24;
      const crest = thing("banner0") + (orders[a + 10] & 7) % 4;
      for (let i = 0, at = r * 256; i < 248; i++, at++) {
        seed = Math.imul(seed, 1664525) + 1013904223 | 0;
        const aside = forms[shape + i] * units[a + 4], along = forms[shape + 256 + i] * units[a + 5];
        x[at] = Math.min(16370, Math.max(14, ux + co * along - si * aside + ((seed >>> 8 & 255) - 128) * .03));
        y[at] = Math.min(8180, Math.max(14, uy + (si * along + co * aside) * .8 + ((seed >>> 16 & 255) - 128) * .03));
        what[at] = i ? seed >>> 20 : 0x8000 | crest << 16;
      }
    }
    this.vx.fill(0);
    this.vy.fill(0);
    this.build(season, roll);
    this.map();
    for (let r = 0; r < n; r++) { orders[r * 16 + 14] = 247; this.think(r, units[r * 16], units[r * 16 + 1], 0, roll); }
  }

  // ------------------------------------------------------------------------------------------------ what stands on the field

  /**
   * Puts something on the field. It takes one of the last eight places of a regiment, and when they are all taken, nothing happens.
   * @param {number} x Where its feet are. @param {number} y Where they are. @param {string} name One of THINGS in war-paint.mjs.
   * @param {number} [color] 1 to 63: which pigment stands for the clan's. @param {boolean} [turned] Whether it looks to the left.
   * @returns {number} Its place among all figures, or -1.
   */
  put(x, y, name, color = 1, turned = false) {
    if (this.props >= this.n * 8) return -1;
    const k = this.props++, at = (k >> 3) * 256 + 248 + (k & 7);
    this.x[at] = Math.min(16370, Math.max(14, x));
    this.y[at] = Math.min(8180, Math.max(14, y));
    this.vx[at] = this.vy[at] = 0;
    this.what[at] = 0x8000 | thing(name) << 16 | (turned ? 1 << 23 : 0) | color << 24;
    return at;
  }

  /**
   * A castle with its walls, towers and houses. Those walls run left and right; the slanting ones between them go up in steps.
   * @param {number} x Its middle. @param {number} y Its middle. @param {number} wide How far the walls reach to the side. @param {number} color The pigment of those who hold it.
   * @param {() => number} roll Chance. @param {string} tree What grows inside.
   */
  fortress(x, y, wide, color, roll, tree) {
    // The gate is 118 wide, and every stretch of the wall 96. A little of each lies under the next one.
    const each = 95.6, many = Math.round((wide * .56 - 50) / each), straight = 50 + many * each, steps = Math.round((wide - straight) / 64), high = steps * 42;
    /** One stretch of the wall. @param {number} a How far to the side. @param {number} b How far down. */
    const wall = (a, b) => { this.put(x + a, y + b, "wall", color); };
    for (const down of [-1, 1]) {
      for (let k = 0; k < many; k++) for (const side of [-1, 1]) wall(side * (50 + each * (k + .5)), down * high);
      if (down < 0) { wall(-26, -high); wall(26, -high); }
      for (let k = 0; k < steps; k++) for (const side of [-1, 1]) wall(side * (straight + 32 + k * 64), down * (high - 21 - k * 42));
      for (const side of [-1, 1]) this.put(x + side * straight, y + down * high + 3, "tower", color);
    }
    this.put(x, y + high + 2, "gate", color);
    for (const side of [-1, 1]) this.put(x + side * wide, y + 6, "tower", color);
    this.put(x, y - 30, "castle", color);
    this.put(x - wide * .40, y + 50, "keep", color); this.put(x + wide * .42, y + 24, "keep", color);
    for (let i = 0; i < 26; i++) { const a = roll() * 6.283, r = .35 + .45 * roll(); this.put(x + Math.cos(a) * wide * r, y + Math.sin(a) * high * r * 1.1 + 20, roll() < .5 ? "house1" : tree + (roll() < .5 ? 0 : 1), 32 + Math.floor(roll() * 4), roll() < .5); }
    // Ladders at the walls, with somebody on each.
    for (let a = -straight + 70; a < straight; a += 84 + roll() * 60) if (Math.abs(a) > 90) this.put(x + a, y + high + 9, "ladder", color < 8 ? 9 : 2, roll() < .5);
    for (let i = 0; i < 9; i++) { const a = (i + .5) / 9 * Math.PI; this.fires.push([x + Math.cos(a) * wide * .7, y + Math.sin(a) * high * .7]); }
  }

  /**
   * Builds everything that stands on the field: castles, villages, camps, bridges and woods.
   * @param {object} season Which trees there are. @param {() => number} roll Chance.
   */
  build(season, roll) {
    const { n, x, y, what } = this, pick = (list) => list[Math.floor(roll() * list.length)], leaf = () => 32 + Math.floor(roll() * 4), pine = season.snow ? "snowpine" : "pine";
    this.props = 0;
    this.fires = [];
    this.bridges = new Float32Array(BRIDGES * 4);
    this.castles = [[0, -.5, 9], [0, .5, 1]].map(([p, q, color]) => [...this.spot(p, q), color]);
    // The first places belong to the heroes.
    for (let i = 0; i < 32; i++) { const at = (i >> 3) * 256 + 248 + (i & 7); x[at] = y[at] = 20; what[at] = 0x8000 | NOTHING << 16; }
    this.props = 32;
    for (const [cx, cy, color] of this.castles) this.fortress(cx, cy, 880, color, roll, pine);
    /** @param {number} a A place. @param {number} b A place. @returns {number} How far out of the sign it is: 1 on its edge. */
    const outside = (a, b) => Math.hypot((a - MIDDLE[0]) / REACH[0], (b - MIDDLE[1]) / REACH[1]);
    /** @param {number} a A place. @param {number} b A place. @returns {boolean} Whether one can build there: not in the river and not in the sea. */
    const dry = (a, b) => Math.abs(b - riverAt(a)) > shoreAt(a) * 1.25 + 20 && Math.hypot((a - 16700) / 3500, (b - 8500) / 1700) > 1.06;
    /** @param {number} a A place. @param {number} b A place. @returns {boolean} Whether it is outside of the castles' walls. */
    const free = (a, b) => this.castles.every(([cx, cy]) => Math.hypot((a - cx) / 1080, (b - cy) / 470) > 1);
    // Bridges where the river is nearly level, boats on it and on the sea.
    for (let k = 0; k < BRIDGES; k++) {
      let a = 900 + k * 1820 + (roll() - .5) * 500;
      while (shoreAt(a) > 92 || !free(a, riverAt(a))) a += 25;                                          // where the river is narrow enough
      const b = riverAt(a) - SPAN / 2;
      this.put(a, b, "bridge");
      this.bridges.set([a, b, SPAN, 0], k * 4);
    }
    for (let k = 0; k < 16; k++) { const a = 14200 + roll() * 2100, b = 7560 + roll() * 560; if (Math.hypot((a - 16700) / 3500, (b - 8500) / 1700) < .9) this.put(a, b, "boat", pick([1, 2, 9, 11]), roll() < .5); }
    // Camps behind both armies.
    for (let k = 0; k < 40; k++) {
      const a = k / 40 * 6.283 + roll() * .1, r = 1.02 + roll() * .09, cx = MIDDLE[0] + Math.cos(a) * REACH[0] * r, cy = MIDDLE[1] + Math.sin(a) * REACH[1] * r;
      if (cx < 200 || cx > 16180 || cy < 260 || cy > 7980 || !dry(cx, cy)) continue;
      const [u, v] = [(cx - MIDDLE[0]) / REACH[0], (cy - MIDDLE[1]) / REACH[1]], c = Math.cos(this.slant), s = Math.sin(this.slant), color = (u * c + v * s < 0 ? 0 : 8) + Math.floor(roll() * 5) || 5;
      for (let i = -2; i <= 2; i++) this.put(cx + i * 57, cy - 40 + Math.abs(i) * 6, "curtain", color);
      for (let i = 0; i < 5; i++) this.put(cx + (roll() - .5) * 220, cy + roll() * 60 - 10, "tent", color);
      this.put(cx + 20, cy - 12, "drum"); this.fires.push([cx - 70, cy + 44], [cx + 76, cy + 38]);
    }
    // Villages, most of them out of the way.
    for (let k = 0; k < 46; k++) {
      const cx = 300 + roll() * 15800, cy = 700 + roll() * 7200, far = outside(cx, cy);
      if ((far < .97 && roll() < .78) || !dry(cx, cy) || !free(cx, cy)) continue;
      for (let i = 0, many = 5 + roll() * 9; i < many; i++) { const a = cx + (roll() - .5) * 420, b = cy + (roll() - .5) * 240; if (dry(a, b)) this.put(a, b, roll() < .7 ? "house0" : "house1", 1, roll() < .5); }
      if (roll() < .5) this.put(cx + 240, cy + 40, "torii");
    }
    for (const [a, b] of this.fires) this.put(a, b, "fire");
    for (let k = 0; k < 420; k++) { const a = roll() * 16384, side = roll() < .5 ? -1 : 1, b = riverAt(a) + side * (shoreAt(a) + roll() * 26 - 8); this.put(a, b, "rock", 1, roll() < .5); }
    // Woods: where a slow wave of chance is high, and nearly everywhere outside of the sign.
    const wave = Array.from({ length: 6 }, () => [roll() * .0016 + .0004, roll() * .0030 + .0008, roll() * 6.283]);
    for (let tries = 0; tries < 60000 && this.props < n * 8; tries++) {
      const a = 40 + roll() * 16300, b = 150 + roll() * 8010, far = outside(a, b), thick = wave.reduce((sum, [u, v, w]) => sum + Math.sin(a * u + b * v + w), 0) / 3;
      if (far > .985 ? roll() > .30 + thick : thick < 1.02 || roll() > (thick - 1) * 2.2) continue;
      if (!dry(a, b) || !free(a, b)) continue;
      const kind = Math.sin(a * .0011 + 2) + Math.sin(b * .0023) + (roll() - .5) * 1.4;
      if (kind > .5) this.put(a, b, pine + (roll() < .5 ? 0 : 1), 1, roll() < .5); else if (kind > -.9) this.put(a, b, "tree" + (roll() < .5 ? 0 : 1), leaf(), roll() < .5); else this.put(a, b, season.snow ? pine + "0" : "bamboo", 1, roll() < .5);
    }
    for (let k = this.props; k < n * 8; k++) { const at = (k >> 3) * 256 + 248 + (k & 7); x[at] = y[at] = 20; what[at] = 0x8000 | NOTHING << 16; }
  }

  // ------------------------------------------------------------------------------------------------ orders

  /** Notes in which square each regiment stands, so that nobody has to ask all the others. */
  map() {
    const { squares, next, units, n } = this;
    squares.fill(-1);
    for (let r = 0; r < n; r++) { const at = Math.min(31, Math.max(0, units[r * 16 + 1] / NEAR | 0)) * 64 + Math.min(63, Math.max(0, units[r * 16] / NEAR | 0)); next[r] = squares[at]; squares[at] = r; }
  }

  /**
   * Calls something for every regiment around a place.
   * @param {number} x Where. @param {number} y Where. @param {number} reach How far around, in squares. @param {(r: number) => void} work Gets the regiment's number.
   */
  around(x, y, reach, work) {
    const i = x / NEAR | 0, j = y / NEAR | 0;
    for (let b = Math.max(0, j - reach); b <= Math.min(31, j + reach); b++) for (let a = Math.max(0, i - reach); a <= Math.min(63, i + reach); a++) for (let r = this.squares[b * 64 + a]; r >= 0; r = this.next[r]) work(r);
  }

  /**
   * One regiment looks around and decides what to do next.
   * @param {number} r Its number. @param {number} hx Where it belongs. @param {number} hy Where it belongs. @param {number} dt Seconds since it last thought.
   * @param {() => number} roll Chance.
   */
  think(r, hx, hy, dt, roll) {
    const { units, orders, mode, left, foe, away } = this, a = r * 16, x = units[a], y = units[a + 1], side = orders[a + 7], standing = orders[a + 14];
    let who = -1, best = 1e12;
    this.around(x, y, 1, (o) => { if (orders[o * 16 + 7] === side || mode[o] === CHARGES) return; const d = (units[o * 16] - x) ** 2 + ((units[o * 16 + 1] - y) * 1.25) ** 2; if (d < best) { best = d; who = o; } });
    foe[r] = who;
    away[r] = Math.sqrt(best);
    left[r] -= dt;
    if (mode[r] === FOLLOWS) { if (who >= 0 && away[r] < 330 && left[r] < 0 && standing > 150) { mode[r] = ATTACKS; left[r] = 10 + roll() * 26; } }
    else if (mode[r] === ATTACKS) {
      if (standing < 96) { mode[r] = FLEES; left[r] = 5 + roll() * 4; }
      else if (who < 0 || left[r] < 0 || Math.hypot(x - hx, y - hy) > 300) { mode[r] = FOLLOWS; left[r] = 1 + roll() * 7; }
    } else if (mode[r] === FLEES && left[r] < 0) { mode[r] = FOLLOWS; left[r] = 3 + roll() * 6; }
  }

  /**
   * Moves all regiments by a little.
   * @param {number} dt Seconds. @param {() => number} roll Chance.
   */
  lead(dt, roll) {
    const { n, units, orders, home, mode, foe, away, face, pace, x, y, what, charge } = this, c = Math.cos(this.slant), s = Math.sin(this.slant);
    this.drift(dt);
    if (this.round++ % 6 === 0) this.map();
    for (let r = 0; r < n; r++) {
      const a = r * 16, p = home[r * 2], q = home[r * 2 + 1], hx = MIDDLE[0] + REACH[0] * (p * c - q * s), hy = MIDDLE[1] + REACH[1] * (p * s + q * c), rider = orders[a + 9] === 64;
      if (mode[r] === CHARGES) continue;
      if ((r + this.round) % 16 === 0) this.think(r, hx, hy, dt * 16, roll);
      let gx = hx, gy = hy, fast = rider ? 70 : 32, ux = units[a], uy = units[a + 1];
      const f = foe[r], fx = f < 0 ? 0 : units[f * 16], fy = f < 0 ? 0 : units[f * 16 + 1];
      if (f >= 0 && mode[r] !== FOLLOWS) {
        const l = Math.hypot(ux - fx, uy - fy) || 1;
        if (mode[r] === ATTACKS) { gx = fx + (ux - fx) / l * 66; gy = fy + (uy - fy) / l * 52; fast = rider ? 120 : 48; }
        else { gx = hx + (ux - fx) / l * 150; gy = hy + (uy - fy) / l * 110; fast = rider ? 110 : 52; }
      }
      if (charge) {
        // Own regiments open a lane for the riders.
        const ahead = (ux - charge.x) * charge.dx + (uy - charge.y) * charge.dy, across = (uy - charge.y) * charge.dx - (ux - charge.x) * charge.dy;
        if (orders[a + 7] === charge.side && ahead > -500 && ahead < charge.long - charge.gone + 200 && Math.abs(across) < charge.wide) { const out = Math.sign(across) * (charge.wide - Math.abs(across) + 40); gx = ux - charge.dy * out; gy = uy + charge.dx * out; fast = 80; }
      }
      const dx = gx - ux, dy = gy - uy, d = Math.hypot(dx, dy), v = pace[r] += (Math.min(fast, d * 1.1) - pace[r]) * Math.min(1, dt * 2.5);
      if (d > .01) { const step = Math.min(1, v * dt / d); ux += dx * step; uy += dy * step; }
      units[a] = ux; units[a + 1] = uy;
      units[a + 6] = 15 + v * 1.05;
      orders[a + 11] = mode[r] === FLEES ? 2 : 0;
      // Those who see the enemy look at them, the others along their way.
      const want = away[r] < 640 && f >= 0 && mode[r] !== FLEES ? Math.atan2((fy - uy) * 1.25, fx - ux) : v > 5 ? Math.atan2(dy * 1.25, dx) : face[r];
      let turn = want - face[r];
      turn -= Math.round(turn / 6.28319) * 6.28319;
      if (Math.abs(turn) > .02) {
        face[r] += Math.max(-1.1 * dt, Math.min(1.1 * dt, turn));
        units[a + 2] = Math.cos(face[r]); units[a + 3] = Math.sin(face[r]);
      }
      const banner = r * 256, co = units[a + 2];
      x[banner] = ux + co * 14; y[banner] = uy + units[a + 3] * 11 + 3;
      if (co < -.15) what[banner] |= 1 << 23; else if (co > .15) what[banner] &= ~(1 << 23);
    }
    if (charge) this.ride(charge, dt);
  }

  // ------------------------------------------------------------------------------------------------ the great charge

  /**
   * Gathers riders for a charge, on a place that nobody sees at the moment: they are there at once.
   * @param {number} side Whose riders. @param {number[]} from Where the first of them starts. @param {number[]} to Where they go. @param {number} many How many regiments, if there are so many.
   * @returns {object} The charge. `x` and `y` are its head, `gone` says how far it has come. It starts to move when `speed` is more than 0.
   */
  gather(side, from, to, many) {
    const { units, orders, mode, forms, x, y, what, face } = this, long = Math.hypot(to[0] - from[0], to[1] - from[1]), dx = (to[0] - from[0]) / long, dy = (to[1] - from[1]) / long, all = [];
    for (let r = 0; r < this.n; r++) if (orders[r * 16 + 9] === 64 && orders[r * 16 + 7] === side) all.push(r);
    all.sort((a, b) => Math.hypot(units[a * 16] - from[0], units[a * 16 + 1] - from[1]) - Math.hypot(units[b * 16] - from[0], units[b * 16 + 1] - from[1]));
    const list = all.slice(0, many).map((r, i) => { const row = Math.floor(Math.sqrt(i)); return { r, aside: (i - row * row - row) * 176, back: row * 178 + 60 + Math.abs(i - row * row - row) * 46 }; });
    for (const [i, { r }] of list.entries()) {
      mode[r] = CHARGES;
      orders[r * 16 + 8] = i ? 0 : 2;                                                                   // the first regiment is the point of the wedge
      orders[r * 16 + 11] = 2;                                                                          // nobody stops for a fight
      units[r * 16 + 4] = 11.4; units[r * 16 + 5] = 12.6;
      face[r] = Math.atan2(dy * 1.25, dx);
    }
    this.charge = { side, x: from[0], y: from[1], dx, dy, long, gone: 0, speed: 0, wide: 168 * Math.ceil(Math.sqrt(many)) + 60, list };
    this.ride(this.charge, 0);
    for (const { r } of list) for (let i = 1; i < 248; i++) {
      const a = r * 16, shape = orders[a + 8] * 512, aside = forms[shape + i] * units[a + 4], ahead = forms[shape + 256 + i] * units[a + 5], at = r * 256 + i;
      x[at] = Math.min(16370, Math.max(14, units[a] + units[a + 2] * ahead - units[a + 3] * aside)); y[at] = Math.min(8180, Math.max(14, units[a + 1] + (units[a + 3] * ahead + units[a + 2] * aside) * .8));
      what[at] &= 0xFFF;
    }
    return this.charge;
  }

  /** Moves the charge on. At its end the riders go home. @param {object} charge From {@link gather}. @param {number} dt Seconds. */
  ride(charge, dt) {
    const { units, face, x, y, what } = this;
    charge.gone += charge.speed * dt;
    charge.x += charge.dx * charge.speed * dt;
    charge.y += charge.dy * charge.speed * dt;
    for (const { r, aside, back } of charge.list) {
      const a = r * 16, ux = units[a] = charge.x - charge.dx * back - charge.dy * aside, uy = units[a + 1] = charge.y - charge.dy * back + charge.dx * aside * .8;
      units[a + 2] = Math.cos(face[r]); units[a + 3] = Math.sin(face[r]);
      units[a + 6] = charge.speed + 24;
      x[r * 256] = ux + units[a + 2] * 30; y[r * 256] = uy + units[a + 3] * 24 + 3;
      if (units[a + 2] < 0) what[r * 256] |= 1 << 23; else what[r * 256] &= ~(1 << 23);
    }
    if (charge.gone > charge.long) { for (const { r } of charge.list) { this.mode[r] = FOLLOWS; this.left[r] = 20; this.orders[r * 16 + 8] = 2; } this.charge = null; }
  }

  // ------------------------------------------------------------------------------------------------ what heroes do to it

  /**
   * Announces a cut for the next step.
   * @param {number} x From where everybody is thrown away. @param {number} y From where. @param {number} force How fast they fly, in units a second. @param {number} side Whose cut: the others are thrown.
   * @returns {number} The cut's number for {@link hit}, or 0 when there are too many at once.
   */
  cut(x, y, force, side) {
    if (this.used >= 255) return 0;
    const k = ++this.used;
    this.cuts.set([x, y, force], k * 4);
    this.cutSides[k * 4 + 3] = side;
    return k;
  }

  /** Lets a cut hit whoever stands at a place in the next step. @param {number} x Where. @param {number} y Where. @param {number} cut From {@link cut}. */
  hit(x, y, cut) {
    if (!cut || x < 0 || y < 0 || x >= WIDE || y >= HIGH) return;
    const at = (y >> 3) * 2048 + (x >> 3);
    this.danger[at] = cut;
    this.marked.push(at);
  }

  /**
   * Keeps a ring around somebody free. Only soldiers who march or fight are moved.
   * @param {number} x Whose ring. @param {number} y Whose ring. @param {number} size Its radius. @param {number} dt Seconds since the last picture. @param {number} [clear] How far to both sides no banner stands.
   */
  shove(x, y, size, dt, clear = 84) {
    const { units } = this, soft = Math.min(1, dt * 9);
    this.around(x, y, 1, (r) => {
      if (Math.abs(units[r * 16] - x) > 260 || Math.abs(units[r * 16 + 1] - y) > 220) return;
      // A banner is as high as four men: before the hero it would hide everything, so its bearer steps aside.
      const b = r * 256, bx = this.x[b] - x, by = this.y[b] - y;
      if (Math.abs(bx) < clear && by > -16 - (clear - 84) && by < 96) this.x[b] = x + (bx < -7 ? -1 : 1) * (clear + Math.abs(bx) * .06);
      for (let i = r * 256 + 1; i < r * 256 + 248; i++) {
        const dx = this.x[i] - x, dy = (this.y[i] - y) * 1.35, d = dx * dx + dy * dy;
        if (d > size * size || (this.what[i] & 0x3000)) continue;
        const l = Math.sqrt(d) || 1, out = (size - l) / l * soft;
        this.x[i] += dx * out; this.y[i] += dy * out / 1.35;
      }
    });
  }

  /** Tells the module which heroes the enemies see. @param {object[]} heroes With `x`, `y`, `side` and `reach`, the cells around them on which they count. */
  show(heroes) {
    for (const [i, { x, y, side, reach }] of heroes.entries()) { this.seen[i * 4] = Math.min(16370, Math.max(14, x)); this.seen[i * 4 + 1] = Math.min(8180, Math.max(14, y)); this.seenMore[i * 4 + 2] = reach; this.seenMore[i * 4 + 3] = side ? 256 : 1; }
    this.info[14] = heroes.length;
  }

  /**
   * An enemy regiment that is worth a hero's while: near, and near to the front.
   * @param {number} x Where the hero is. @param {number} y Where the hero is. @param {number} side The hero's side. @param {() => number} roll Chance. @param {number} [reach] How far one goes for it.
   * @param {?{x: number, y: number}} [but] Somebody who wants to be alone: nothing near to them counts.
   * @returns {number} Its number, or -1 when there is none.
   */
  prey(x, y, side, roll, reach = 700, but = null) {
    let who = -1, best = 1e12;
    for (let r = 0; r < this.n; r++) {
      if (this.orders[r * 16 + 7] === side || this.mode[r] === CHARGES) continue;
      const d = Math.hypot(this.units[r * 16] - x, this.units[r * 16 + 1] - y);
      if (d > reach || (but && Math.hypot(this.units[r * 16] - but.x, this.units[r * 16 + 1] - but.y) < 900)) continue;
      const score = d + Math.min(1200, this.away[r]) * .9 + roll() * 260;
      if (score < best) { best = score; who = r; }
    }
    return who;
  }

  /**
   * Moves every soldier by one step and lists those who are in a part of the paper.
   * @param {number[]} part Left, top, width and height of that part. @param {number} dt Seconds.
   */
  step([left, top, wide, high], dt) {
    this.real.set([left, top, 65535 / wide, 65535 / high, Math.min(dt, 1 / 24)], 16);
    this.exports.step();
    for (const at of this.marked) this.danger[at] = 0;
    this.marked.length = this.used = 0;
  }

  /** @returns {{soldiers: number, fighting: number, fallen: number}} How many there are, how many of them are in reach of an enemy, and how many lie there at the moment. */
  tell() {
    let standing = 0, fighting = 0;
    for (let r = 0; r < this.n; r++) { standing += this.orders[r * 16 + 14]; fighting += this.orders[r * 16 + 15]; }
    return { soldiers: this.n * 247, fighting, fallen: this.n * 247 - standing };
  }
}
