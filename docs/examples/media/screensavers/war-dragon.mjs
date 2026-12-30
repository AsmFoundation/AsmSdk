/**
 * The two dragons of The Folding War. Each one belongs to an army and is longer than fifty regiments are wide. They come out of
 * the gold clouds over the siege, and in the end they chase each other around the whole battle.
 *
 * Only the head flies. It leaves a trail, and the body lies on that trail: so every bend that the head makes runs through the
 * whole animal down to its tail. war-paper.mjs paints the bodies from a table of points, and heads and legs as figures.
 *
 * Lengths are paper units, and y points down.
 */
import { smooth } from "./kit.mjs";
import { HIGH, WIDE } from "./war-paper.mjs";
import { thing } from "./war-paint.mjs";

/** How long a dragon is, how thick at its middle, and in how many slices the painter cuts it. */
const LONG = 6500, THICK = 84;
export const SLICES = 256;
/** How far apart the points of the trail are, and how many of them there are: a little more than a body needs. */
const STEP = 16, TRAIL = Math.ceil(LONG / STEP) + 40;
/** How fast a dragon flies, in units a second. */
const SPEED = 330;
/** Where the legs are, as parts of the length, and whether each is on the side that one sees. */
const LEGS = [[.150, false], [.172, true], [.520, false], [.545, true]];

/** One dragon. */
export class Dragon {
  /** @param {number} side Whose dragon it is, 0 or 1. @param {number} color The pigment of its scales. */
  constructor(side, color) {
    Object.assign(this, { side, color, awake: false, x: 0, y: 0, way: 0, time: side * 2.1, path: [], trail: new Float32Array(TRAIL * 2), first: 0, over: 0, table: new Float32Array(SLICES * 3 * 4) });
  }

  /**
   * Lets it come. It is not there before, and whoever calls this has to choose a beginning that nobody sees.
   * @param {number[][]} path Where it comes from and over which places it flies. After the last one it circles the battle.
   */
  wake(path) {
    const [[x, y], [a, b]] = path;
    this.path = path.slice(1);
    this.x = x; this.y = y;
    this.way = Math.atan2(b - y, a - x);
    // Behind it the trail is straight, so the body comes after the head from the very first moment.
    for (let i = 0; i < TRAIL; i++) { this.trail[i * 2] = x - Math.cos(this.way) * i * STEP; this.trail[i * 2 + 1] = y - Math.sin(this.way) * i * STEP; }
    this.first = this.over = 0;
    this.awake = true;
  }

  /**
   * One picture further.
   * @param {number} dt Seconds since the last picture. @param {?Dragon} other The other one: they stay on opposite sides of the battle.
   */
  step(dt, other) {
    if (!this.awake) return;
    this.time += dt;
    let goal = this.path[0], fast = SPEED;
    if (goal && Math.hypot(goal[0] - this.x, goal[1] - this.y) < 420) { this.path.shift(); goal = this.path[0]; }
    if (!goal) {
      // Around the battle: always towards the place an eighth of a round ahead, with the clock.
      const u = (this.x - WIDE / 2) / 6900, v = (this.y - HIGH / 2) / 3050, a = Math.atan2(v, u), ahead = a + .55;
      goal = [WIDE / 2 + 6900 * Math.cos(ahead), HIGH / 2 + 3050 * Math.sin(ahead)];
      if (other?.awake && !other.path.length) { let gap = Math.atan2((other.y - HIGH / 2) / 3050, (other.x - WIDE / 2) / 6900) - a; gap -= Math.floor(gap / 6.28319) * 6.28319; fast *= 1 + .5 * Math.max(-.8, Math.min(.8, gap - Math.PI)); }
    }
    let turn = Math.atan2(goal[1] - this.y, goal[0] - this.x) - this.way;
    turn -= Math.round(turn / 6.28319) * 6.28319;
    this.way += Math.max(-.62, Math.min(.62, turn * 1.6)) * dt;
    // The head swings from side to side, as snakes swim.
    const way = this.heading = this.way + .62 * Math.sin(this.time * 1.25);
    this.x += Math.cos(way) * fast * dt; this.y += Math.sin(way) * fast * dt * .9;
    // A point where the head was after exactly one more step, which is a little behind where it is now. Any other place would make the body tremble.
    for (this.over += fast * dt; this.over > STEP;) { this.over -= STEP; this.first = (this.first + TRAIL - 1) % TRAIL; this.trail[this.first * 2] = this.x - Math.cos(way) * this.over; this.trail[this.first * 2 + 1] = this.y - Math.sin(way) * this.over * .9; }
  }

  /** @param {number} far How far behind the head, in units. @returns {number[]} Where the body is there. */
  at(far) {
    const k = Math.max(0, (far - this.over) / STEP), i = Math.min(TRAIL - 2, Math.floor(k)), f = Math.min(1, k - i), a = (this.first + i) % TRAIL * 2, b = (this.first + i + 1) % TRAIL * 2;
    // The first piece reaches from the head to the last point that it has left.
    if (far < this.over) { const g = far / this.over, c = this.first * 2; return [this.x + (this.trail[c] - this.x) * g, this.y + (this.trail[c + 1] - this.y) * g]; }
    return [this.trail[a] + (this.trail[b] - this.trail[a]) * f, this.trail[a + 1] + (this.trail[b + 1] - this.trail[a + 1]) * f];
  }

  /** @param {number} k A part of the length, 0 to 1. @returns {number} Half the body's thickness there. */
  thick(k) { return THICK * (.62 + .38 * smooth(0, .13, k)) * Math.max(0, 1 - k ** 2.1) ** .85 + 5; }

  /**
   * Fills the table for the painter: three rows of slices, the body and two long whiskers. Each slice has x, y, half its thickness and how far it is from the head.
   * @returns {Float32Array} The table.
   */
  slices() {
    const { table, heading, time } = this, c = Math.cos(heading), s = Math.sin(heading), flip = c < 0 ? -1 : 1;
    for (let i = 0; i < SLICES; i++) { const k = i / (SLICES - 1), [x, y] = this.at(k * LONG); table.set([x, y, this.thick(k), k * LONG], i * 4); }
    // The whiskers begin at the nose, 185 units before the neck, and stream back beside the body.
    for (const [row, up] of [[1, -1], [2, 1]]) for (let i = 0; i < SLICES; i++) {
      const k = i / (SLICES - 1), back = 178 - k * 1050, wave = Math.sin(time * 2.6 - k * 9 + row) * 74 * k, off = up * (9 + 150 * Math.sin(k * 2.4) ** 1.5) + wave, [bx, by] = back > 0 ? [this.x + c * back, this.y + s * back] : this.at(-back);
      table.set([bx - s * off * flip, by + c * off * flip, 3.7 * (1 - k) + .7, k * 1050], (row * SLICES + i) * 4);
    }
    return table;
  }

  /**
   * The parts that are figures, as {@link Paper.paint} takes them: eight numbers each.
   * @param {boolean} near true for what lies over the body, the head and two legs; false for the two legs behind it.
   * @returns {number[]} The numbers.
   */
  parts(near) {
    const list = [], { color, time } = this;
    /** Adds one. @param {string} name Which figure. @param {number} x Where. @param {number} y Where. @param {number} way Radians: where the dragon goes there. @param {number} size How large. @param {number} swing Radians: how far the figure is turned besides. */
    const add = (name, x, y, way, size, swing) => { const left = Math.cos(way) < 0; let turn = left ? way - Math.PI : way; turn -= Math.round(turn / 6.28319) * 6.28319; list.push(x, y, size, thing(name), 1, turn + (left ? -swing : swing), color, left ? -1 : 1); };
    for (const [k, seen] of LEGS) if (seen === near) {
      const far = k * LONG, [x, y] = this.at(far), [a, b] = this.at(far - 40), way = Math.atan2(b - y, a - x), low = this.thick(k) * .45, under = Math.cos(way) < 0 ? -1 : 1;
      add("claw", x - Math.sin(way) * low * under, y + Math.cos(way) * low * under, way, near ? 1.05 : .92, .30 * Math.sin(time * 1.6 + k * 20) + .15);
    }
    if (near) add("dragon", this.x, this.y, this.heading, 1, .05 * Math.sin(time * 1.9));
    return list;
  }
}
