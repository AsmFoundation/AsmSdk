/**
 * Makes a new world for "Every pixel is real": a mountain that spits fire, a lake, a castle on a cliff, and caves below
 * with water, lava, oil, acid, gold and crystals. Thirty million cells of noise would take this script many seconds, so
 * the graphics chip works them out, a strip with every picture, and hands them back. What has an outline (trees, towers,
 * crystals) is drawn into the result here.
 *
 * Lengths are cells, and y points down.
 */
import { COVER, HEAD, dice, smooth } from "./kit.mjs";

/** What a cell can be. The numbers are the module's (pixels.wasm.s says what each does); a cell is the number times 8 plus its shade. */
export const KIND = {
  fire: 0, steam: 1, smoke: 2, air: 3, snow: 4, oil: 5, water: 6, acid: 7, lava: 8, ash: 9, sand: 10, dirt: 11, rubble: 12, gold: 13, shard: 14, chips: 15,
  grass: 16, leaf: 17, wood: 18, cloth: 19, earth: 20, rock: 21, brick: 22, crystal: 23, ore: 24, ice: 25, lamp: 26, bone: 27, hot: 28, ember: 29, window: 30, bedrock: 31,
};

/** What both shaders of this file know about the land. Lengths are in heights of the world here, so that a small world has the same mountains. */
const LAND = `${HEAD}
uniform sampler2D ground; uniform vec2 world; uniform float seed; uniform vec4 places, lake;
// How far below the ground a place is; above it the number is negative. The heights are worked out in advance, a column each.
float depth(vec2 p) { return p.y - texelFetch(ground, ivec2(clamp(p.x, 0., world.x - 1.), 0), 0).r; }
// Above 0 inside a cave. Chambers are where noise is high, and tunnels where it crosses its middle.
float cave(vec2 u, float deep) {
  vec2 q = u + (vec2(noise(u * 9. + seed), noise(u * 9. + seed + 40.)) - .5) * .05;
  float chamber = fbm(q * vec2(2.9, 4.6) + seed) - .575 + .05 * smoothstep(.1, .5, deep);
  float tunnel = .016 - abs(fbm(q * vec2(3.4, 5.6) + seed + 17.) - .5) - .05 * smoothstep(.44, .60, noise(u * 3.7 + seed + 90.));
  float c = max(chamber, tunnel * 1.6);
  // Every so often a pillar of rock goes down through everything, or the land above would hang in the air.
  float pillar = abs(fract(u.x / .29 + seed + .16 * noise(vec2(u.y * 5., seed))) - .5) * .29;
  c -= .09 * smoothstep(.030, .012, pillar);
  // The chamber of fire under the mountain, the pipe that leads up to its mouth, and the hall of crystals.
  float wild = (noise(u * 14. + seed) - .5) * .5 + (noise(u * 41. + seed) - .5) * .16;
  c = max(c, (1. + wild - length((u - vec2(places.x, .87)) / vec2(.25, .075))) * .2);
  c = max(c, (1. + wild - length((u - vec2(places.y, .70)) / vec2(.24, .105))) * .2);
  c = max(c, .0085 + .004 * wild - abs(u.x - places.x + (noise(vec2(u.y * 9., seed)) - .5) * .05 * smoothstep(.2, .5, u.y)));
  return c * smoothstep(.008, .045, deep + .037 * step(abs(u.x - places.x), .02));
}
`;

/** The cells, one a pixel. */
const CELLS = `${LAND}
out vec4 color; uniform float strip;
float cell(vec2 p) {
  vec2 u = p / world.y; float deep = depth(p) / world.y, cells = depth(p);
  float grain = hash(ivec2(p)), kind = 3.;
  float cold = .235 + (noise(vec2(u.x * 11., seed)) - .5) * .06, hot = smoothstep(.16, .05, abs(u.x - places.x));
  if (deep < 0.) {
    if (u.y > lake.y && abs(u.x - lake.x) < lake.z) kind = 6.;                                         // the lake
    else if (cells > -16. - 14. * noise(p / 60.) && u.y < cold && hot < .5) kind = 4.;                  // snow on the heights
  } else {
    float hollow = cave(u, deep);
    if (hollow > 0.) {
      // A cave has a level up to which it is full, and what fills it depends on the region.
      vec2 room = u / vec2(.31, .155); float roomy = floor(room.y + .3 * noise(vec2(u.x * 2., seed))), sort = hash(ivec3(ivec2(floor(room.x), roomy), int(seed * 7.)));
      float level = (roomy + .60 + .25 * hash(ivec2(int(floor(room.x)), int(roomy) + 91))) * .155;
      bool fire = length((u - vec2(places.x, .87)) / vec2(.27, .10)) < 1.1, pipe = abs(u.x - places.x) < .03 && u.y < .85, hall = length((u - vec2(places.y, .70)) / vec2(.28, .13)) < 1.1;
      if (fire) kind = u.y > .853 ? 8. : 3.;
      else if (pipe) kind = u.y > .30 ? 8. : 3.;
      else if (hall) kind = u.y > .765 ? 6. : 3.;
      else if (u.y > level && deep > .06) kind = sort < .42 ? 6. : sort < .60 ? 8. : sort < .74 ? 5. : sort < .84 ? 7. : 3.;
    } else {
      float layer = .016 + .030 * noise(vec2(u.x * 6., seed + 3.)), patchy = fbm(u * vec2(5., 7.) + seed + 60.), vein = abs(fbm(u * vec2(7., 9.) + seed + 80.) - .5);
      kind = 21.;
      if (cells < 5. + 5. * grain && u.y > cold && hot < .1) kind = 16.;
      else if (deep < layer * (1. - hot)) kind = 20.;
      else if (vein < .0042 && noise(u * 6. + seed) > .5) kind = 24.;
      else if (patchy > .665) kind = noise(u * 5. + seed + 9.) > .5 ? 10. : 11.;
      else if (patchy < .285) kind = 20.;
      if (hollow > -.004 && abs(u.x - places.x) < .3 && u.y > .8) kind = 28.;                           // the walls of the fire glow
    }
  }
  return kind * 8. + floor(hash(ivec2(p) + 7919) * 8.);
}
void main() { color = vec4(cell(gl_FragCoord.xy + vec2(0., strip)) / 255.); }`;

/** The back of the caves, which stays when everything in front of it is gone. Alpha is 0 where there is only sky. */
const WALL = `${LAND}
out vec4 color;
void main() {
  vec2 p = floor(gl_FragCoord.xy) * 4. + 2., u = p / world.y; float deep = depth(p);
  // Layers that bend, stones in them of two sizes, and fine cracks between the stones.
  float bend = 9. * fbm(u * 4. + seed), layers = noise(vec2(u.x * 3., u.y * 40. + bend)), thin = noise(vec2(u.x * 9., u.y * 190. + bend * 4.6)), stone = fbm(u * 70. + seed);
  float joint = smoothstep(.0, .06, abs(fract(u.y * 40. + bend) - .5));
  vec3 rock = mix(vec3(.30, .28, .36), vec3(.46, .37, .33), layers) * (.45 + .55 * thin) * (.5 + stone) * (.72 + .28 * joint);
  vec3 earth = vec3(.36, .25, .17) * (.5 + stone);
  color = vec4(mix(earth, rock, smoothstep(.01, .05, deep / world.y + .02 * stone)), smoothstep(-1., 5., deep));
}`;

/** Draws shapes of cells into a world that is not shown yet. */
export class Brush {
  /**
   * @param {Uint8Array} cells The world, row after row.
   * @param {number} w Its width.
   * @param {number} h Its height.
   * @param {() => number} roll Chance, from 0 to 1.
   */
  constructor(cells, w, h, roll) { Object.assign(this, { cells, w, h, roll }); }

  /**
   * Sets one cell. Places outside the world are ignored.
   * @param {number} x The place.
   * @param {number} y The place.
   * @param {number} kind What to put there.
   * @param {number} [shade] 0 to 7; without it, chance decides.
   */
  dot(x, y, kind, shade = this.roll() * 8 | 0) {
    x |= 0; y |= 0;
    if (x >= 0 && y >= 0 && x < this.w && y < this.h) this.cells[y * this.w + x] = kind << 3 | shade;
  }

  /**
   * What a cell is.
   * @param {number} x The place.
   * @param {number} y The place.
   * @returns {number} Its kind; bedrock outside the world.
   */
  at(x, y) { x |= 0; y |= 0; return x >= 0 && y >= 0 && x < this.w && y < this.h ? this.cells[y * this.w + x] >> 3 : KIND.bedrock; }

  /**
   * Fills a rectangle.
   * @param {number} x Its left side.
   * @param {number} y Its top.
   * @param {number} w Its width.
   * @param {number} h Its height.
   * @param {number} kind What to fill it with.
   * @param {(x: number, y: number) => number} [shade] The shade of a cell from its place inside; without it, chance decides.
   */
  box(x, y, w, h, kind, shade) {
    for (let j = 0; j < h; j++) for (let i = 0; i < w; i++) this.dot(x + i, y + j, kind, shade?.(i, j));
  }

  /**
   * Draws a line with round ends.
   * @param {number} x0 Its beginning.
   * @param {number} y0 Its beginning.
   * @param {number} x1 Its end.
   * @param {number} y1 Its end.
   * @param {number} wide0 Its width at the beginning.
   * @param {number} wide1 Its width at the end.
   * @param {number} kind What to draw it with.
   */
  line(x0, y0, x1, y1, wide0, wide1, kind) {
    const steps = Math.max(1, Math.ceil(Math.hypot(x1 - x0, y1 - y0)));
    for (let k = 0; k <= steps; k++) {
      const t = k / steps, r = (wide0 + (wide1 - wide0) * t) / 2, x = x0 + (x1 - x0) * t, y = y0 + (y1 - y0) * t;
      for (let j = Math.ceil(-r); j <= r; j++) for (let i = Math.ceil(-r); i <= r; i++) if (i * i + j * j <= r * r + .3) this.dot(x + i, y + j, kind);
    }
  }

  /**
   * Fills a disc with a ragged rim, and only where there is air.
   * @param {number} x Its middle.
   * @param {number} y Its middle.
   * @param {number} r Its radius.
   * @param {number} kind What to fill it with.
   * @param {number} [ragged] How much of the radius the rim varies.
   */
  blob(x, y, r, kind, ragged = .3) {
    const waves = Array.from({ length: 5 }, () => this.roll() * 6.28);
    for (let j = -r; j <= r; j++) for (let i = -r; i <= r; i++) {
      const a = Math.atan2(j, i), edge = r * (1 - ragged * (.5 + .5 * Math.sin(a * 3 + waves[0]) * Math.sin(a * 7 + waves[1]) * .8 + .2 * Math.sin(a * 13 + waves[2])));
      if (i * i + j * j < edge * edge && this.at(x + i, y + j) === KIND.air) this.dot(x + i, y + j, kind);
    }
  }

  /**
   * Fills a shape between corners.
   * @param {number[][]} corners Its corners in order.
   * @param {number} kind What to fill it with.
   * @param {(x: number, y: number) => number} [shade] As in {@link box}, from a cell's place in the world.
   */
  shape(corners, kind, shade) {
    const top = Math.max(0, Math.floor(Math.min(...corners.map(([, y]) => y)))), bottom = Math.min(this.h - 1, Math.ceil(Math.max(...corners.map(([, y]) => y))));
    for (let y = top; y <= bottom; y++) {
      const cuts = [];
      for (let i = 0; i < corners.length; i++) {
        const [ax, ay] = corners[i], [bx, by] = corners[(i + 1) % corners.length];
        if (ay <= y !== by <= y) cuts.push(ax + (y - ay) / (by - ay) * (bx - ax));
      }
      cuts.sort((a, b) => a - b);
      for (let i = 0; i + 1 < cuts.length; i += 2) for (let x = Math.ceil(cuts[i]); x <= cuts[i + 1]; x++) this.dot(x, y, kind, shade?.(x, y));
    }
  }

  /**
   * Looks down from a place for the first cell that is no air.
   * @param {number} x The column.
   * @param {number} y Where to begin.
   * @returns {number} Its row, or the world's height.
   */
  below(x, y) { while (y < this.h && this.at(x, y) === KIND.air) y++; return y; }

  /**
   * A pine: a trunk and boughs that get shorter towards the top, with snow on them where it is cold.
   * @param {number} x Its foot.
   * @param {number} y Its foot.
   * @param {number} tall Its height.
   * @param {boolean} cold Whether snow lies on it.
   */
  pine(x, y, tall, cold) {
    const lean = (this.roll() - .5) * .06;
    this.line(x, y + 8, x + lean * tall, y - tall * .96, tall * .05, 2, KIND.wood);
    for (let k = 0; k < 9; k++) {
      const t = .16 + k / 9 * .84, middle = x + lean * tall * t, wide = tall * .23 * (1 - t) + 5, at = y - tall * t;
      for (let i = -wide; i <= wide; i++) {
        const drop = Math.abs(i) * .52, thick = (1 - Math.abs(i) / wide) * tall * .09 + 2 + this.roll() * 5;
        for (let j = 0; j < thick; j++) if (this.at(middle + i, at + drop + j) === KIND.air) this.dot(middle + i, at + drop + j, cold && j < 3 ? KIND.snow : KIND.leaf, Math.min(7, Math.max(0, 6 - j / thick * 6 + this.roll() * 2 | 0)));
      }
    }
  }

  /**
   * A broad tree whose branches fork, with a cloud of leaves around each end.
   * @param {number} x Its foot.
   * @param {number} y Its foot.
   * @param {number} tall Its height.
   */
  oak(x, y, tall) {
    /**
     * One branch and all that grows from it.
     * @param {number} x Where it begins.
     * @param {number} y Where it begins.
     * @param {number} angle Its direction; 0 is up.
     * @param {number} long Its length.
     * @param {number} thick Its width.
     * @param {number} forks How often it still forks.
     */
    const grow = (x, y, angle, long, thick, forks) => {
      const ex = x + Math.sin(angle) * long, ey = y - Math.cos(angle) * long;
      if (forks) for (const side of [-1, 1]) grow(ex, ey, angle + side * (.35 + this.roll() * .4), long * (.62 + this.roll() * .2), thick * .62, forks - 1);
      else this.blob(ex, ey, tall * (.10 + this.roll() * .05) | 0, KIND.leaf, .45);
      this.line(x, y, ex, ey, thick, thick * .62, KIND.wood);
    };
    grow(x, y + 6, (this.roll() - .5) * .2, tall * .34, tall * .085, 4);
  }

  /**
   * A crystal: a tapering column with facets, bright on one side.
   * @param {number} x Its foot.
   * @param {number} y Its foot.
   * @param {number} angle Its direction; 0 is up.
   * @param {number} long Its length.
   * @param {number} thick Its width.
   */
  crystal(x, y, angle, long, thick) {
    const sx = Math.sin(angle), sy = -Math.cos(angle), at = (l, w) => [x + sx * l + sy * w, y + sy * l - sx * w];
    this.shape([at(-thick, -thick * .5), at(long * .8, -thick * .42), at(long, 0), at(long * .8, thick * .42), at(-thick, thick * .5)], KIND.crystal, (px, py) => {
      const across = ((px - x) * sy - (py - y) * sx) / thick + .5;
      const along = ((px - x) * sx + (py - y) * sy) / long;
      return Math.max(0, Math.min(7, (across < .16 ? 6 : across < .5 ? 3.2 : across < .58 ? 5.4 : 1) + (along - .6) * 3.4 + this.roll() | 0));
    });
  }

  /**
   * A tower with battlements or a roof, lit windows and a banner.
   * @param {number} x Its middle.
   * @param {number} y The ground.
   * @param {number} wide Its width.
   * @param {number} tall Its height.
   * @param {boolean} roof Whether it has a pointed roof.
   */
  tower(x, y, wide, tall, roof) {
    const left = x - wide / 2 | 0, top = y - tall | 0;
    /** @param {number} i Column. @param {number} j Row. @returns {number} The shade of a stone, with joints between the stones. */
    const stones = (i, j) => { const row = j / 9 | 0, col = (i + (row & 1) * 9) / 18 | 0; return j % 9 === 0 || (i + (row & 1) * 9) % 18 === 0 ? 0 : 2 + (col * 7 + row * 13) % 5 + (this.roll() > .8 ? 1 : 0); };
    this.box(left, top, wide, tall + 40, KIND.brick, stones);
    this.box(left - 7, top, wide + 14, 16, KIND.brick, stones);
    if (roof) this.shape([[left - 14, top], [x, top - wide * 1.5], [left + wide + 14, top]], KIND.cloth, (px, py) => (py - top) % 11 < 2 ? 1 : 3 + (this.roll() * 2 | 0));
    else for (let i = -7; i < wide + 7; i += 22) this.box(left + i, top - 15, 12, 15, KIND.brick, stones);
    for (let j = 46; j < tall - 40; j += 74) for (let i = wide / 2 - (wide > 100 ? 34 : 0); i < wide; i += 68) if (this.roll() < .72) { this.box(left + i - 6, top + j, 12, 22, KIND.window); this.box(left + i - 3, top + j - 4, 6, 4, KIND.window); }
    if (roof) { this.line(x, top - wide * 1.5, x, top - wide * 1.5 - 60, 3, 2, KIND.wood); for (let i = 0; i < 46; i++) this.box(x + i, top - wide * 1.5 - 58 + Math.sin(i / 8) * 4, 1, 22 - i * .3, KIND.cloth); }
  }

  /**
   * A house with a lit window, a door and a chimney.
   * @param {number} x Its middle.
   * @param {number} y The ground.
   * @param {number} wide Its width.
   */
  house(x, y, wide) {
    const tall = wide * .62 | 0, left = x - wide / 2 | 0;
    this.box(left, y - tall, wide, tall + 26, KIND.wood, (i, j) => i % 13 === 0 || j % 40 === 0 ? 0 : 3 + (this.roll() * 3 | 0));
    this.shape([[left - 12, y - tall + 4], [x, y - tall - wide * .5], [left + wide + 12, y - tall + 4]], KIND.cloth, (px, py) => (py + (px / 9 | 0) * 3) % 8 < 2 ? 0 : 2 + (this.roll() * 2 | 0));
    this.box(x + wide * .22, y - tall - wide * .5, 12, wide * .3, KIND.brick);
    for (const at of [.16, .62]) this.box(left + wide * at, y - tall * .68, wide * .2, tall * .32, KIND.window);
  }

  /**
   * A lantern that hangs from the ceiling.
   * @param {number} x Its column.
   * @param {number} y A place in the air under a ceiling.
   * @returns {boolean} Whether there was a ceiling near enough.
   */
  lantern(x, y) {
    let up = y;
    while (up > 0 && y - up < 260 && this.at(x, up) === KIND.air) up--;
    if (y - up >= 260 || up <= 0) return false;
    const long = 26 + this.roll() * 60 | 0;
    if (this.below(x, up + 1) - up < long + 60) return false;
    this.box(x, up, 2, long, KIND.wood);
    this.box(x - 6, up + long, 14, 3, KIND.wood);
    this.box(x - 5, up + long + 3, 12, 13, KIND.lamp);
    this.box(x - 6, up + long + 16, 14, 2, KIND.wood);
    return true;
  }
}

/** Works out new worlds. */
export class Worlds {
  /**
   * Holds up what would fall. The module lets everything fall that has no connection with the ground, in blocks of 16 x 16
   * cells. This looks for such pieces beforehand and grows columns of rock under the large ones. Small ones may fall: it
   * is good to see at the beginning that things do.
   * @param {Brush} brush The new world.
   */
  prop(brush) {
    const { cells, w, h, roll } = brush, across = w >> 4, down = h >> 4, solid = new Uint8Array(across * down);
    for (let y = 0; y < down; y++) for (let x = 0; x < across; x++) {
      let sum = 0;
      for (let j = 2; j < 16; j += 4) for (let i = 1, at = (y * 16 + j) * w + x * 16; i < 16; i += 2) sum += cells[at + i] >> 7;
      solid[y * across + x] = sum > 6 ? 1 : 0;                                                      // a fifth of the block, on a sample
    }
    const list = new Int32Array(across * down);
    /**
     * Marks everything that is connected with some blocks.
     * @param {number[]} from The blocks to begin at.
     * @param {number} mark What to write into them; 1 is a solid block that nobody has visited.
     * @returns {number} How many there are; they stand at the beginning of the list.
     */
    const visit = (from, mark) => {
      let end = 0;
      for (const at of from) if (solid[at] === 1) { solid[at] = mark; list[end++] = at; }
      for (let next = 0; next < end; next++) {
        const at = list[next], x = at % across;
        for (const to of [at - across, at + across, x ? at - 1 : -1, x < across - 1 ? at + 1 : -1]) if (to >= 0 && to < solid.length && solid[to] === 1) { solid[to] = mark; list[end++] = to; }
      }
      return end;
    };
    visit(Array.from({ length: across }, (_, x) => (down - 1) * across + x), 2);
    for (let at = solid.length - 1; at >= 0; at--) {
      if (solid[at] !== 1) continue;
      const many = visit([at], 3);
      if (many < 60) continue;
      // The lowest blocks of the piece come first in the list's rows: one column for every fifty blocks of its width.
      const lowest = new Map();
      for (let i = 0; i < many; i++) { const x = list[i] % across, y = list[i] / across | 0; if (!(lowest.get(x) > y)) lowest.set(x, y); }
      const columns = [...lowest.keys()], want = 1 + columns.length / 20 | 0;
      for (let k = 0; k < want; k++) {
        const x = columns[(k + .2 + roll() * .6) / want * columns.length | 0], from = lowest.get(x) * 16;
        let y = from + 16;
        while (y < h && (cells[y * w + x * 16 + 8] < 128 || y - from < 24)) y++;
        const long = y - from, thick = 32 + roll() * 30;
        for (let j = -14; j < long + 14; j++) {
          const t = Math.abs(j / long * 2 - 1), wide = thick * (.7 + 1.5 * t * t * t) + 7 * Math.sin(j * .05 + k * 9) + 4 * roll();
          for (let i = -wide / 2; i < wide / 2; i++) brush.dot(x * 16 + 8 + i, from + j, KIND.rock);
        }
      }
    }
  }

  /** @param {import("./kit.mjs").Kit} kit What to draw with. */
  constructor(kit) {
    this.kit = kit;
    this.cells = kit.program(COVER, CELLS);
    this.walls = kit.program(COVER, WALL);
  }

  /**
   * Makes a world in many small pieces. Between two pieces a picture can be shown.
   * @param {number} w Its width, a multiple of 64.
   * @param {number} h Its height, a multiple of 32.
   * @param {number} seed The same number gives the same world.
   * @yields {number} How much is done, from 0 to 1.
   * @returns {Generator<number, {cells: Uint8Array, wall: object, ground: Float32Array, places: object}>} The cells, row after
   *   row; the back wall as a target of a quarter of the size; the height of the ground in every column; and where things are.
   */
  *make(w, h, seed) {
    const { kit } = this, { gl } = kit, roll = dice(seed), a = w / h, flip = roll() < .5;
    /** @param {number} t A place from the left, 0 to 1. @returns {number} The same place in heights of the world, mirrored in half of the worlds. */
    const place = (t) => (flip ? 1 - t : t) * a;
    const mountain = place(.27 + roll() * .05), lake = place(.555 + roll() * .03), cliff = place(.80), hall = place(.60 + roll() * .06);
    const ground = new Float32Array(w), waves = Array.from({ length: 40 }, () => roll() * 1000), step = Array.from({ length: 4096 }, roll);
    /**
     * Smooth noise along the ground.
     * @param {number} x The place. @param {number} row Which of many curves. @returns {number} From -1 to 1.
     */
    const curve = (x, row) => { const u = x + waves[row], i = Math.floor(u), f = u - i, s = f * f * (3 - 2 * f), n = (k) => step[(k * 57 + row * 131) & 4095]; return (n(i) * (1 - s) + n(i + 1) * s) * 2 - 1; };
    for (let x = 0; x < w; x++) {
      const u = x / h, m = Math.abs(u - mountain), side = (u - cliff) * (flip ? -1 : 1);
      let y = .415 + .030 * curve(u * 2.2, 0) + .016 * curve(u * 6, 1);
      y += .062 * Math.exp(-(((u - lake) / .15) ** 2));                                             // the lake's basin
      y -= .135 * smooth(-.035, .02, side + .012 * curve(u * 21, 2)) * (1 - .25 * smooth(.2, .42, side));      // the cliff
      y -= .300 * Math.exp(-m * 5.4) * (1 + .14 * curve(u * 13, 3));                                // the mountain
      y += .060 * smooth(.034, .0, m);                                                              // and its mouth
      y += .007 * curve(u * 34, 4) + .003 * curve(u * 90, 5) + .0014 * curve(u * 240, 6);
      ground[x] = Math.max(.05, y) * h;
    }
    const level = Math.min(...[-.13, .13].map((d) => ground[Math.min(w - 1, Math.max(0, (lake + d) * h | 0))])) / h + .006;
    const heights = kit.texture(w, 1, [gl.R32F, gl.RED, gl.FLOAT], { data: ground, nearest: true });
    const land = { ground: heights, world: [w, h], seed: roll() * 100 + 10, places: [mountain, hall, 0, 0], lake: [lake, level, .15, 0] };
    const wall = kit.target(w / 4, h / 4, { format: [gl.RGBA8, gl.RGBA, gl.UNSIGNED_BYTE] });
    gl.disable(gl.BLEND);
    kit.cover(this.walls, land, wall);
    yield .02;

    // One byte a pixel. Nearly every chip hands such a strip back as it is, and all of them do it with four bytes a pixel.
    const cells = new Uint8Array(w * h), rows = 32, strip = kit.target(w, rows, { format: [gl.R8, gl.RED, gl.UNSIGNED_BYTE], nearest: true });
    const plain = gl.getParameter(gl.IMPLEMENTATION_COLOR_READ_FORMAT) === gl.RED && gl.getParameter(gl.IMPLEMENTATION_COLOR_READ_TYPE) === gl.UNSIGNED_BYTE, wide = plain ? null : new Uint8Array(w * rows * 4);
    gl.pixelStorei(gl.PACK_ALIGNMENT, 1);
    for (let y = 0; y < h; y += rows) {
      gl.disable(gl.BLEND);
      kit.cover(this.cells, { ...land, strip: y }, strip);
      const many = Math.min(rows, h - y);
      if (plain) gl.readPixels(0, 0, w, many, gl.RED, gl.UNSIGNED_BYTE, cells, y * w);
      else {
        gl.readPixels(0, 0, w, many, gl.RGBA, gl.UNSIGNED_BYTE, wide);
        for (let i = 0; i < w * many; i++) cells[y * w + i] = wide[i * 4];
      }
      yield .02 + .83 * y / h;
    }
    kit.drop(strip);
    gl.deleteTexture(heights);

    const brush = new Brush(cells, w, h, roll), much = w / 7680;
    /** @param {number} x A column. @returns {number} The first row of the ground there. */
    const top = (x) => ground[Math.min(w - 1, Math.max(0, x | 0))] | 0;
    // The castle on the cliff.
    const seat = cliff * h + (flip ? -1 : 1) * .17 * h, size = Math.min(1.25, h / 3200);
    const base = Math.max(...[-.12, 0, .12].map((d) => top(seat + d * h))) + 6;
    for (const [at, wide, tall, roof] of [[-430, 92, 300, true], [430, 92, 330, true], [-250, 330, 190, false], [250, 330, 210, false], [-150, 120, 430, false], [170, 104, 500, true], [0, 170, 640, true]]) brush.tower(seat + at * size | 0, base, wide * size | 0, tall * size | 0, roof);
    yield .88;
    // Houses at the lake, and trees wherever there is grass. The mountain's foot has pines, the valley has broad trees.
    for (let k = 0; k < 9 * much; k++) {
      const x = lake * h + (roll() < .5 ? -1 : 1) * (.16 + roll() * .13) * h | 0;
      if (Math.abs(top(x - 40) - top(x + 40)) < 26 && brush.at(x, top(x) + 2) >= KIND.grass) brush.house(x, Math.max(top(x - 34), top(x + 34)), 70 + roll() * 46 | 0);
    }
    for (let k = 0; k < 240 * much; k++) {
      const x = roll() * w | 0, y = top(x), near = Math.abs(x / h - mountain), kind = brush.at(x, y + 1);
      if (kind !== KIND.grass && kind !== KIND.snow && kind !== KIND.earth || near < .10 || Math.abs(x - seat) < 560 * size || brush.at(x, y - 30) !== KIND.air) continue;
      if (near < .42 || y < h * .33 || roll() < .3) brush.pine(x, y, 120 + roll() * 190, y < h * .27);
      else brush.oak(x, y, 130 + roll() * 150);
    }
    yield .92;
    // Crystals grow out of the floor and the ceiling of their hall, in bunches.
    for (let k = 0; k < 74 * Math.sqrt(much); k++) {
      const x = (hall + (roll() - .5) * .46) * h | 0, down = roll() < .62, middle = .70 * h | 0;
      if (brush.at(x, middle) !== KIND.air) continue;
      let y = middle;
      while (y > 0 && y < h && (brush.at(x, y) === KIND.air || brush.at(x, y) === KIND.water)) y += down ? 1 : -1;
      if (brush.at(x, y) < KIND.earth || brush.at(x, y) === KIND.crystal) continue;            // it needs rock to grow on
      const large = (.4 + roll() * roll() * 1.5) * h / 4320;
      for (let j = 0; j < 5; j++) brush.crystal(x + (roll() - .5) * 60 * large, y + (down ? 8 : -8), (roll() - .5) * 1.3 + (down ? 0 : Math.PI), (90 + roll() * 210) * large, (16 + roll() * 26) * large);
    }
    // Old halls: rows of columns in caves, broken here and there.
    for (let k = 0; k < 16 * much; k++) {
      const x = roll() * w | 0, y = top(x) + (.08 + roll() * .4) * h | 0;
      if (brush.at(x, y) !== KIND.air) continue;
      for (let j = 0; j < 6; j++) {
        const at = x + j * 74, floor = brush.below(at, y);
        if (floor - y > 300 || floor >= h || brush.at(at, floor) < KIND.grass) continue;
        const tall = 90 + roll() * 110;
        brush.box(at - 9, floor - tall, 18, tall + 10, KIND.brick, (i) => i % 6 === 0 ? 1 : 5);
        brush.box(at - 14, floor - tall - 7, 28, 7, KIND.brick);
        brush.box(at - 14, floor - 6, 28, 10, KIND.brick);
      }
    }
    // Lanterns: somebody lives down here.
    const lanterns = [];
    for (let k = 0; k < 2600 * much && lanterns.length < 84 * much; k++) {
      const x = roll() * w | 0, y = top(x) + (.03 + roll() * .55) * h | 0;
      if (y < h - 40 && brush.at(x, y) === KIND.air && brush.lantern(x, y)) lanterns.push([x, y]);
    }
    yield .97;
    // A creature that died here long ago: a spine, ribs and a skull, in the rock.
    const lie = place(.42 + roll() * .1) * h, bed = (.60 + roll() * .05) * h, long = 760 * h / 4320, bone = h / 4320;
    for (let t = 0; t < 1; t += 1 / long) {
      const x = lie + (t - .5) * long * 1.5, y = bed + Math.sin(t * 5) * 70 * bone, thick = 16 * bone * (1 - .7 * Math.abs(t - .35));
      brush.blob(x, y, 0, KIND.bone);
      for (let j = -thick / 2; j < thick / 2; j++) brush.dot(x, y + j, KIND.bone);
      if (t > .18 && t < .72 && Math.floor(t * 34) !== Math.floor((t - 1 / long) * 34)) brush.line(x, y, x - 34 * bone, y + (190 - 300 * Math.abs(t - .42)) * bone, 11 * bone, 4 * bone, KIND.bone);
    }
    brush.shape([[-70, -40], [30, -62], [96, -24], [92, 16], [20, 46], [-150, 40], [-170, 6]].map(([x, y]) => [lie - long * .75 + x * bone, bed + y * bone]), KIND.bone);
    brush.box(lie - long * .75 + 10 * bone, bed - 28 * bone, 26 * bone, 20 * bone, KIND.air);
    yield .98;
    this.prop(brush);
    yield 1;
    return { cells, wall, ground, places: { mountain: mountain * h, mouth: top(mountain * h), lake: lake * h, level: level * h, castle: seat, base, hall: hall * h, lanterns } };
  }
}
