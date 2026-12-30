/**
 * The screensaver "Every pixel is real": a world in which every grain of sand, drop of water and flame is a cell that
 * falls, flows, burns or dissolves by itself. The module (pixels.wasm.s) moves the grains. This script says what happens:
 * wizards who fight each other through solid rock, meteors, a mountain that spits fire, rain; and after a few minutes the
 * ground opens, everything pours out, and another world rains down.
 *
 * Lengths are cells, speeds are cells a picture, and y points down.
 */
import { dice, ease, smooth } from "./kit.mjs";
import { KIND, Worlds } from "./pixels-world.mjs";
import { Lights } from "./pixels-light.mjs";

/** A wizard's size in cells, and how many pictures of one there are: the robe moves in the wind. */
const WIDE = 36, TALL = 48, POSES = 8;

/**
 * Paints the wizards, one pixel for each cell. A pixel's last number says what it is: 178 is the robe, whose color comes
 * from {@link ROBES} and whose first number is only its brightness; 255 shines by itself; 230 is any other color.
 * @returns {Uint8Array} All poses beside each other, four bytes a pixel.
 */
function paintWizards() {
  const sheet = new Uint8Array(WIDE * POSES * TALL * 4), size = WIDE * POSES;
  for (let pose = 0; pose < POSES; pose++) {
    /** @param {number} y A row. @returns {number} How far the wind has moved the robe there. */
    const sway = (y) => Math.sin(pose / POSES * 6.283 + y * .21) * Math.max(0, y - 22) / 24 * 2.6;
    /** @param {number} x Column. @param {number} y Row. @returns {?number[]} Red, green, blue and what it is; null is air. */
    const at = (x, y) => {
      const u = x + .5, v = y + .5, light = Math.max(0, 1 - Math.hypot(u - 29, v - 8) / 34);          // it comes from the staff
      /** @param {number} much Brightness. @returns {number[]} The robe's color in one of six steps, as in painted pixel art. */
      const robe = (much) => [Math.max(38, Math.min(250, Math.round((much * .55 + light * .75) * 6) / 6 * 235)), 0, 0, 178];
      if (Math.hypot(u - 29.5, v - 5) < 3.1) return [255, 255, 255, 255];
      if (Math.abs(Math.hypot(u - 29.5, v - 5.5) - 4) < .8 && v > 5) return [150, 104, 62, 230];
      if (Math.hypot(u - 27.6, v - 25) < 2) return [240, 196, 164, 230];
      if (Math.abs(u - 29.5) < 1.05 && v > 8) return u < 29.5 ? [98, 64, 40, 230] : [150, 104, 62, 230];
      const top = (15 - v) / 14, hat = 15 - top * top * 6.5, brim = 12 - Math.abs(u - 15.5);
      if (v > 13.4 && v < 16 && brim > 0 && v < 15.8 - (12 - brim) * .10) return robe(v < 14.4 ? .95 : .35);
      if (v > 11.6 && v <= 13.6 && Math.abs(u - hat) < (v - 1) / 14 * 7.2 + .4) return [244, 196, 92, 230];
      if (v >= 1 && v <= 13.6 && Math.abs(u - hat) < (v - 1) / 14 * 7.2 + .4) return robe(.45 + (u - hat) / 14 + (Math.sin(v * 1.1 + u * .5) > .6 ? -.2 : .1));
      if (v > 15 && v < 21 && u > 11.5 && u < 20.5 + (Math.abs(v - 18.5) < 1 ? 1.6 : 0)) {
        if (Math.abs(v - 16.5) < .6 && u > 15.5) return [236, 238, 244, 230];                         // a brow over an eye
        if (Math.abs(v - 17.5) < .6 && Math.abs(u - 18.5) < .6) return [24, 18, 30, 230];
        if (v < 19 || u > 18.4 && v < 20) return u < 13 ? [206, 150, 120, 230] : [242, 198, 166, 230];
      }
      const down = (v - 18.5) / 15, beard = 16.8 + Math.sin(v * .4 + pose / POSES * 6.283) * .7 * down;
      if (v > 18.5 && v < 34 && Math.abs(u - beard) < 4.4 * (1 - down * down) + .3) { const b = 205 + 45 * light - (Math.floor(u + v * .5) % 3 ? 0 : 38); return [b, b, Math.min(255, b + 8), 230]; }
      const arm = 25 + (u - 18) * -.05;
      if (u > 17 && u < 26.6 && Math.abs(v - arm) < 2.2 + (u - 17) * .16) return robe(v < arm ? .85 : .4);
      const side = u - 15 - sway(v), wide = 5.6 + (v - 22) * .30;
      if (v > 21.5 && v < 46 && side > -wide - 1.2 && side < wide) {
        if (v > 43.8) return [230, 178, 78, 230];
        if (Math.abs(v - 32.5) < 1) return Math.abs(side - 1) < 1.6 ? [255, 232, 150, 230] : [196, 142, 58, 230];
        return robe(.42 + side / wide * .28 + (Math.sin(side * 1.15 + v * .10) > .45 ? .22 : -.10));
      }
      return null;
    };
    for (let y = 0; y < TALL; y++) for (let x = 0; x < WIDE; x++) {
      const own = at(x, y), place = (y * size + pose * WIDE + x) * 4;
      // A dark line around the whole figure keeps it readable before any background.
      if (own) sheet.set(own, place);
      else if (x && y && x < WIDE - 1 && y < TALL - 1 && (at(x - 1, y) || at(x + 1, y) || at(x, y - 1) || at(x, y + 1)) && Math.hypot(x - 29, y - 5) > 5) sheet.set([14, 10, 20, 230], place);
    }
  }
  return sheet;
}
/** The colors of the robes, and of what comes out of the staffs. */
const ROBES = [[.52, .24, .95], [.95, .20, .16], [.10, .62, .85], [.98, .66, .12], [.25, .78, .28], [.92, .30, .66], [.80, .84, .92], [.10, .30, .95]];
/** The skies: one for each world, in turn. `sun` is the disc's light, and `night` says whether stars are out. */
const SKIES = [
  { zenith: [.007, .014, .044], horizon: [.030, .055, .120], sun: [6.5, 8.6, 13], night: 1 },
  { zenith: [.060, .070, .170], horizon: [.72, .25, .10], sun: [40, 17, 5.5], night: .35 },
  { zenith: [.030, .050, .075], horizon: [.10, .16, .15], sun: [8.0, 11, 9.5], night: .9 },
];

/** The saver. The stage calls {@link fit} for a new size and {@link frame} for every picture. */
export class Saver {
  /** The module's name, and the most memory that its project allows, in pages of 64 KiB. */
  static module = "pixels";
  static memory = 2048;
  /** How light becomes a picture. */
  static look = { bloom: .09, exposure: .92, follow: .22, vignette: .32, grain: .014, film: 1 };

  /**
   * @param {import("./kit.mjs").Kit} kit What to draw with.
   * @param {{exports: object, memory: WebAssembly.Memory, threads: number}} crew The module.
   * @param {number} seed The same number plays the same worlds.
   */
  constructor(kit, crew, seed) {
    Object.assign(this, { kit, crew, seed, roll: dice(seed), worlds: new Worlds(kit), lights: new Lights(kit) });
    const { gl } = kit;
    this.sheet = kit.texture(WIDE * POSES, TALL, [gl.RGBA8, gl.RGBA, gl.UNSIGNED_BYTE], { data: paintWizards(), nearest: true });
    this.lighter = this.eased = 0;
    this.turn = 0;
    this.view = { x: 0, y: 0, wide: 1 };
  }

  /**
   * How large a world this computer can carry: the module works on a small one for a moment, with every cell awake.
   * @returns {number} The width of the largest world that would still take less than 45 ms if all of it moved. That
   *   never lasts long, and most of the time a tenth of a world is awake.
   */
  measure() {
    const { exports, memory } = this.crew, at = exports.begin(1920, 1088) >> 2, info = new Int32Array(memory.buffer), bytes = new Uint8Array(memory.buffer), roll = dice(5);
    const row = Uint8Array.from({ length: 1920 }, () => roll() < .5 ? KIND.air * 8 : [KIND.sand, KIND.water, KIND.oil][roll() * 3 | 0] * 8);
    for (let y = 0; y < 1088; y++) { row.copyWithin(7, 0, 1913); bytes.set(row, info[at + 3] + y * info[at + 2]); }
    let best = 1e9;
    for (let i = 0; i < 12; i++) { exports.rouse(); const began = performance.now(); exports.step(8); best = Math.min(best, performance.now() - began); }
    return [7680, 5760, 3840, 2560].find((w) => best * (w / 1920) ** 2 < 45) ?? 1920;
  }

  /**
   * Begins anew when the screen has another size. The world takes the shape of the screen, so that all of it fits into one picture.
   * When only the picture is drawn smaller on the same screen, the world goes on.
   * @throws {Error} When there is not enough memory.
   */
  fit() {
    const { kit } = this, [w, h] = kit.wanted;
    if (this.shape?.[0] === w && this.shape[1] === h) return;
    this.shape = [w, h];
    this.most ??= this.measure();
    for (this.lighter = this.eased; ; this.lighter++) {
      const W = Math.min(this.most, Math.max(1280, Math.round(w * 4 / 2 ** this.lighter / 64) * 64)), H = Math.min(4352, Math.max(320, Math.round(W * h / w / 32) * 32));
      [this.W, this.H] = [W, H];
      const at = this.crew.exports.begin(W, H);
      if (!at) throw new Error("There is not enough memory for the world");
      this.bytes = new Uint8Array(this.crew.memory.buffer);
      this.info = new Int32Array(this.crew.memory.buffer, at, 32);
      this.lights.fit(W, H, w >= 1600 && !this.lighter ? 2048 : 1024);
      if (this.lighter >= 2 || this.weigh() < 26) break;
    }
    this.old = this.world?.wall;
    this.world = null;
    this.maker = this.worlds.make(this.W, this.H, this.roll() * 2 ** 32 >>> 0);
    this.phase = "making";
    this.clock = 0;
  }

  /**
   * Finds out how long the graphics chip needs for a world of the present size: it paints one that is half sky and half rock.
   * @returns {number} Milliseconds for a picture, as {@link Kit.weigh} tells them.
   */
  weigh() {
    const { W, H, kit, lights, sheet } = this, { gl } = kit, cells = new Uint8Array(W * H).fill(KIND.air << 3, 0, W * H >> 1).fill(KIND.rock << 3, W * H >> 1);
    lights.put(cells, 0, W, 0, 0, W, H);
    lights.flying = 0;
    const wall = kit.texture(1, 1, [gl.RGBA8, gl.RGBA, gl.UNSIGNED_BYTE]), { zenith, horizon, sun, night } = SKIES[0], shocks = new Float32Array(16);
    const time = kit.weigh(() => {
      lights.draw({ x: W / 2, y: H / 2, wide: W * .99, seconds: 0, pour: [0, 0], wall, moon: [W / 2, 0], shocks, orbs: [], figures: [], sheet, sky: { zenith, horizon, sun, sunward: [-1, .034], night } });
      kit.finish(0, .001);
    }, () => { });
    gl.deleteTexture(wall);
    return time;
  }

  /**
   * Takes less upon itself, because the computer has too much to do: the next world is smaller. This one ends soon, in its
   * usual way, and not with a break.
   */
  ease() {
    if (this.lighter >= 2 || this.phase !== "living" || this.lessened) return;
    this.eased = this.lighter + 1;
    this.lessened = true;
    this.plan = [[this.clock + 1, "end"]];
  }

  /** @returns {{cells: number, awake: number, flying: number}} What the page tells about it. */
  told() { return { cells: this.W * this.H, awake: this.awake ?? 0, flying: this.lights.flying ?? 0, phase: this.phase, clock: this.clock, wide: this.view.wide }; }

  // ------------------------------------------------------------------------------------------------ the world's cells

  /** @param {number} x A place. @param {number} y A place. @returns {number} What is there; bedrock outside the world. */
  at(x, y) { x |= 0; y |= 0; return x < 0 || x >= this.W || y >= this.H ? KIND.bedrock : y < 0 ? KIND.air : this.bytes[this.info[3] + y * this.info[2] + x] >> 3; }

  /**
   * Sets one cell and wakes what is around it.
   * @param {number} x The place. @param {number} y The place. Outside the world nothing happens.
   * @param {number} kind What to put there.
   */
  put(x, y, kind) {
    x |= 0; y |= 0;
    if (x < 0 || y < 0 || x >= this.W || y >= this.H) return;
    this.bytes[this.info[3] + y * this.info[2] + x] = kind << 3 | (Math.random() * 8 | 0);
    this.bytes[this.info[7] + this.info[8] + (y >> 5) * this.info[6] + (x >> 6)] = 7;
  }

  /** Puts a finished world into the module's memory and onto the graphics chip, and lets it rain down. */
  arrive() {
    const { cells, wall, ground, places } = this.next, { W, H } = this, [, , stride, base] = this.info;
    if (this.old) this.kit.drop(this.old);
    if (this.world) this.kit.drop(this.world.wall);
    this.old = null;
    this.next = null;
    for (let y = 0; y < H; y++) this.bytes.set(cells.subarray(y * W, y * W + W), base + y * stride);
    this.lights.put(cells, 0, W, 0, 0, W, H);
    this.world = { wall, ground, places };
    this.info[19] = 0x7FFFFFFF;                         // nothing falls apart by itself,
    this.info[20] = 0;                                  // and the floor is closed
    this.sky = SKIES[this.turn++ % SKIES.length];
    const side = this.roll() < .5 ? -1 : 1, high = this.sky.night > .5 ? .95 + this.roll() * .25 : .30;
    this.sunAngle = -Math.PI / 2 + side * (Math.PI / 2 - high);
    this.moon = [W / 2 + side * W * (this.sky.night > .5 ? .27 : .40), H * (this.sky.night > .5 ? .115 : .27)];
    this.phase = "arriving";
    this.clock = 0;
    this.blasts = [];
    this.bolts = [];
    this.flashes = [];
    this.meteors = [];
    this.shake = 0;
    this.lava = 0;
    this.wet = 0;
    this.lights.flying = 0;
    this.shot = null;
    this.look(W / 2, H / 2, W);
    const many = Math.round(5 + 30 * W * H / 33e6);
    this.wizards = Array.from({ length: many }, (_, i) => this.appear({ robe: ROBES[i % ROBES.length] }));
    // What happens, and when, in seconds after the world has settled.
    this.plan = [[3, "grain"], [30, "erupt"], [53, "meteor"], [70, "hunt"], [92, "rain"], [107, "meteor"], [113, "meteor"], [129, "hunt"], [147, "erupt"], [168, "storm"], [193, "end"]];
  }

  // ------------------------------------------------------------------------------------------------ what happens

  /**
   * Sets a wizard down in the air somewhere, with all strength.
   * @param {object} wizard The wizard; a new one needs a `robe`.
   * @returns {object} The same.
   */
  appear(wizard) {
    const { W, H, roll } = this;
    for (let tries = 0; tries < 400; tries++) {
      const x = 60 + roll() * (W - 120), top = this.world.ground[x | 0], y = roll() < .45 ? top - 40 - roll() * 260 : top + roll() * (H - top - 80);
      if (this.at(x, y) !== KIND.air || this.at(x, y - 24) !== KIND.air || this.at(x, y + 24) !== KIND.air) continue;
      return Object.assign(wizard, { x, y, vx: 0, vy: 0, hp: 5, wait: .5 + roll() * 2, face: 1, spell: roll() * 4 | 0, gone: 0, foe: null, glow: 1 });
    }
    return Object.assign(wizard, { x: W / 2, y: 40, vx: 0, vy: 0, hp: 5, wait: 2, face: 1, spell: 0, gone: 0, foe: null, glow: 1 });
  }

  /**
   * Starts an explosion. It grows by a ring with every picture.
   * @param {number} x Its middle. @param {number} y Its middle.
   * @param {number} size Its radius in the end.
   * @param {number[]} hue The color of its flash.
   * @param {number} [force] How hard it throws; 1 is what suits its size.
   */
  explode(x, y, size, hue, force = 1) {
    this.blasts.push({ x, y, r: 0, size, step: Math.max(5, size / 9), push: size * 17 * force, lift: 3 + Math.sqrt(size) * 1.15 * force, through: 3 + size / 16 | 0 });
    this.flashes.push({ x, y, size: size * 5.5, hue, left: 1, fall: 2.6 - Math.min(1.5, size / 190), ring: 0, power: Math.min(17, 2 + size * .075) });
    const { x: cx, wide } = this.view;
    this.shake = Math.min(26, this.shake + size * .09 * smooth(wide * 1.3, wide * .3, Math.abs(x - cx)));
    for (const wizard of this.wizards) {
      const dx = wizard.x - x, dy = wizard.y - y, far = Math.hypot(dx, dy) + 1;
      if (far > size * 2.2 || wizard.gone > 0) continue;
      wizard.vx += dx / far * size * .10;
      wizard.vy += dy / far * size * .10 - 2;
      if (far < size * .9) this.hurt(wizard, size > 140 ? 9 : 2);
    }
  }

  /**
   * Takes strength from a wizard. One who has none left bursts into grains and comes back somewhere else.
   * @param {object} wizard The wizard. @param {number} much How much; five is all.
   */
  hurt(wizard, much) {
    if ((wizard.hp -= much) > 0 || wizard.gone > 0) return;
    wizard.gone = 3 + this.roll() * 3;
    const { exports } = this.crew;
    for (let k = 0; k < 800; k++) {
      const a = this.roll() * 6.28, v = 2 + this.roll() * 11;
      exports.hurl(wizard.x + (this.roll() - .5) * 20, wizard.y + (this.roll() - .5) * 40, Math.cos(a) * v, Math.sin(a) * v - 4, (k % 3 ? KIND.shard : k % 2 ? KIND.gold : KIND.fire) << 3 | (this.roll() * 8 | 0), 0);
    }
    this.flashes.push({ x: wizard.x, y: wizard.y, size: 190, hue: wizard.robe, left: 1, fall: 1.4, ring: 0, power: 14 });
  }

  /**
   * Casts a wizard's spell towards a place.
   * @param {object} wizard Who. @param {number} x Where to. @param {number} y Where to.
   */
  cast(wizard, x, y) {
    const { roll } = this, sx = wizard.x + 12 * wizard.face, sy = wizard.y - 19, dx = x - sx, dy = y - sy, far = Math.hypot(dx, dy) + 1;
    wizard.glow = 3.5;
    if (wizard.spell === 2) {                           // lightning is there at once, and splits on its way
      const path = [[sx, sy]];
      let px = sx, py = sy, a = Math.atan2(dy, dx), long = Math.min(far * 1.15, 1500);
      while (long > 0) {
        a = Math.atan2(y - py, x - px) + (roll() - .5) * 1.1;
        px += Math.cos(a) * 26; py += Math.sin(a) * 26; long -= 26;
        path.push([px, py]);
        if (this.at(px, py) >= KIND.ash) break;
      }
      this.bolts.push({ kind: 2, path, left: 1, hue: [.55, .75, 1] });
      this.explode(px, py, 34 + roll() * 16, [.55, .75, 1], .8);
      return;
    }
    const v = wizard.spell === 0 ? 17 : 13;
    this.bolts.push({ kind: wizard.spell, x: sx, y: sy, vx: dx / far * v, vy: dy / far * v - (wizard.spell === 0 ? 0 : 1.5), left: 3, by: wizard, hue: [[1, .45, .12], [.35, 1, .15], 0, [.25, .6, 1]][wizard.spell] });
  }

  /** Moves the wizards: they hunt each other, and what is in their way is blown up. @param {number} dt Seconds since the last picture. */
  fight(dt) {
    const { roll, wizards, W } = this, pace = dt * 60;
    for (const one of wizards) {
      one.glow = ease(one.glow, 1, 5, dt);
      if (one.gone > 0) {
        if ((one.gone -= dt) <= 0) { this.appear(one); this.flashes.push({ x: one.x, y: one.y, size: 170, hue: one.robe, left: 1, fall: 1.6, ring: 0, power: 10 }); }
        continue;
      }
      if (!one.foe || one.foe.gone > 0 || roll() < dt * .06) {
        // The nearest of a few that chance names: so the fights are spread over the world and do not end in one crowd.
        one.foe = null;
        for (let k = 0; k < 7; k++) { const other = wizards[roll() * wizards.length | 0]; if (other !== one && !(other.gone > 0) && (!one.foe || Math.hypot(other.x - one.x, other.y - one.y) < Math.hypot(one.foe.x - one.x, one.foe.y - one.y))) one.foe = other; }
      }
      const foe = one.foe;
      if (!foe) continue;
      const dx = foe.x - one.x, dy = foe.y - one.y, far = Math.hypot(dx, dy) + 1, near = far < 260 ? -.6 : 1;
      one.face = dx < 0 ? -1 : 1;
      one.vx = ease(one.vx, dx / far * 3.4 * near + Math.sin(this.now * 1.3 + one.robe[0] * 40) * 1.2, 2.2, dt);
      one.vy = ease(one.vy, dy / far * 3.0 * near + Math.cos(this.now * 1.7 + one.robe[1] * 40) * 1.4, 2.2, dt);
      let blocked = 0;
      const nx = one.x + one.vx * pace, ny = one.y + one.vy * pace, sx = Math.sign(one.vx) * 11, sy = Math.sign(one.vy) * 23;
      if ([-20, -7, 7, 20].some((j) => this.at(nx + sx, one.y + j) >= KIND.ash)) { one.vx *= -.3; blocked = 1; } else one.x = Math.min(W - 20, Math.max(20, nx));
      if ([-9, 0, 9].some((i) => this.at(one.x + i, ny + sy) >= KIND.ash)) { one.vy *= -.3; blocked ||= 2; } else one.y = Math.max(20, ny);
      if (this.at(one.x, one.y) >= KIND.ash) one.y -= 1.5 * pace;                        // buried: up and out
      if (this.at(one.x, one.y) === KIND.lava || this.at(one.x, one.y + 10) === KIND.acid) this.hurt(one, dt * 3);
      if ((one.wait -= dt) > 0) continue;
      one.wait = .5 + roll() * 1.5;
      if (roll() < .25) one.spell = [0, 0, 0, 1, 2, 2, 3][roll() * 7 | 0];
      if (blocked) this.cast({ ...one, spell: 0, face: one.face }, one.x + dx / far * 80, one.y + dy / far * 80);      // through the wall
      else if (far < 1300) this.cast(one, foe.x + (roll() - .5) * 40, foe.y + (roll() - .5) * 40);
    }

    const { exports } = this.crew;
    for (const bolt of this.bolts) {
      bolt.left -= dt * (bolt.kind === 2 ? 3.2 : 1);
      if (bolt.kind === 2) continue;
      for (let step = 0; step < 3 && bolt.left > 0; step++) {
        bolt.x += bolt.vx * pace / 3; bolt.y += bolt.vy * pace / 3;
        const here = this.at(bolt.x, bolt.y), hit = here >= KIND.ash || here === KIND.lava || this.wizards.some((other) => other !== bolt.by && !(other.gone > 0) && Math.abs(other.x - bolt.x) < 16 && Math.abs(other.y - bolt.y) < 25);
        if (!hit) continue;
        bolt.left = 0;
        if (bolt.kind === 0) this.explode(bolt.x, bolt.y, 42 + this.roll() * 44, bolt.hue);
        else {
          this.explode(bolt.x, bolt.y, 26, bolt.hue, .7);
          const what = bolt.kind === 1 ? KIND.acid : KIND.water;
          for (let k = 0; k < 900; k++) { const a = this.roll() * 6.28, v = this.roll() * 10; exports.hurl(bolt.x - bolt.vx, bolt.y - bolt.vy, Math.cos(a) * v - bolt.vx * .3, Math.sin(a) * v - 5, what << 3 | (this.roll() * 8 | 0), 0); }
        }
      }
      if (bolt.kind !== 0) bolt.vy += .12 * pace;
      const what = [KIND.fire, KIND.acid, 0, KIND.water][bolt.kind];
      for (let k = 0; k < 7; k++) exports.hurl(bolt.x, bolt.y, bolt.vx * .35 + (this.roll() - .5) * 3, bolt.vy * .35 + (this.roll() - .5) * 3, what << 3 | (this.roll() * 8 | 0), 0);
    }
    this.bolts = this.bolts.filter((bolt) => bolt.left > 0);
  }

  /** Lets the mountain, the sky and the meteors do what they do at the moment. @param {number} dt Seconds since the last picture. */
  rage(dt) {
    const { exports } = this.crew, { roll, W, H } = this, { mountain, mouth } = this.world.places, k = H / 4320, pace = dt * 60;
    if (this.lava > 0) {
      this.lava -= dt;
      const power = Math.min(1, this.lava / 3) * (.75 + .25 * Math.sin(this.now * 3.1));
      for (let i = 0; i < 620 * k * pace * power; i++) {
        const v = (13 + roll() * 24) * Math.sqrt(k), a = (roll() + roll() - 1) * .42;
        exports.hurl(mountain + (roll() - .5) * 120 * k, mouth - 6 - roll() * 30, Math.sin(a) * v, -Math.cos(a) * v, (roll() < .84 ? KIND.lava : KIND.rubble) << 3 | (roll() * 8 | 0), 0);
      }
      for (let i = 0; i < 260 * k * pace * power; i++) this.put(mountain + (roll() - .5) * 200 * k, mouth - 20 - roll() * 60, KIND.smoke);
      this.flashes.push({ x: mountain, y: mouth - 40, size: 700 * k, hue: [1, .34, .07], left: .16, fall: 1, ring: -1, power: 9 * power });
      this.shake = Math.max(this.shake, 2.2 * power);
    }

    if (this.wet > 0) {
      this.wet -= dt;
      for (let i = 0; i < W / 26 * pace * Math.min(1, this.wet / 2); i++) this.put(roll() * W, roll() * 9, KIND.water);
    }

    for (const meteor of this.meteors) {
      if ((meteor.wait -= dt) > 0) continue;
      for (let i = 0; i < 4 && !meteor.done; i++) {
        meteor.x += meteor.vx * pace / 4; meteor.y += meteor.vy * pace / 4;
        if (meteor.x < 0 || meteor.x >= W || meteor.y >= H) meteor.done = true;
        else if (this.at(meteor.x, meteor.y) >= KIND.ash || this.at(meteor.x, meteor.y) === KIND.water && meteor.y > 0) {
          meteor.done = true;
          this.explode(meteor.x, meteor.y, meteor.size, [1, .58, .24], 1.05);
        }
      }
      for (let i = 0; i < 90 * pace; i++) {
        const a = roll() * 6.28, r = roll() * meteor.size * .16;
        exports.hurl(meteor.x + Math.cos(a) * r, meteor.y + Math.sin(a) * r, meteor.vx * (.1 + roll() * .4) + (roll() - .5) * 3, meteor.vy * (.1 + roll() * .4) + (roll() - .5) * 3, (roll() < .55 ? KIND.fire : roll() < .5 ? KIND.lava : KIND.smoke) << 3 | (roll() * 8 | 0), 0);
      }
    }
    this.meteors = this.meteors.filter((meteor) => !meteor.done);

    for (const blast of this.blasts) {
      const next = Math.min(blast.size, blast.r + blast.step * pace);
      exports.blast(blast.x, blast.y, blast.r, next, blast.push, blast.lift, blast.through);
      blast.r = next;
      if (next < blast.size) continue;
      // The rim: some of the rock glows, and some has come loose.
      for (let i = 0; i < blast.size * 9; i++) {
        const a = roll() * 6.28, r = blast.size + roll() * roll() * blast.size * .22, x = blast.x + Math.cos(a) * r, y = blast.y + Math.sin(a) * r, what = this.at(x, y);
        if (what === KIND.rock || what === KIND.brick || what === KIND.earth) this.put(x, y, blast.size > 60 ? KIND.hot : KIND.rubble);
        else if (what === KIND.wood || what === KIND.leaf) this.put(x, y, KIND.ember);
      }
      if (blast.size > 90) for (let i = 0; i < blast.size * 8; i++) this.put(blast.x + (roll() - .5) * blast.size * 1.2, blast.y + (roll() - .5) * blast.size * 1.2, roll() < .3 ? KIND.fire : KIND.smoke);
    }
    this.blasts = this.blasts.filter((blast) => blast.r < blast.size);
    for (const flash of this.flashes) { flash.left -= flash.fall * dt; if (flash.ring >= 0) flash.ring += flash.size * .85 * dt * 2.2; }
    this.flashes = this.flashes.filter((flash) => flash.left > 0);
  }

  /**
   * Looks for the best place to see single grains: many of them on their way, with air between them, in the light of
   * something that glows. Without the light the camera would look at nothing: most of what falls, falls in dark caves.
   * @returns {number[]} The place, or the middle of the world when no such place turned up.
   */
  running() {
    const { info, bytes, W, H, roll } = this, [, , stride, cells, across, down, wide, awake] = info;
    // Two kinds of light, each with its own best place: 1 is warm, 2 is cool. Falling lava alone would win every time.
    const glows = new Uint8Array(32), best = [0, [W / 2, H / 2], [W / 2, H / 2]], most = [0, 0, 0], light = [0, 0, 0];
    for (const kind of [KIND.lava, KIND.fire, KIND.lamp, KIND.ember]) glows[kind] = 1;
    for (const kind of [KIND.crystal, KIND.shard, KIND.acid]) glows[kind] = 2;
    for (let k = 0; k < 1500; k++) {
      const cx = 1 + roll() * (across - 3) | 0, cy = 2 + roll() * (down - 5) | 0;
      if (!bytes[awake + cy * wide + cx]) continue;
      let open = 0, runs = 0;
      light.fill(0);
      // 150 cells across and 84 down, as the camera will see it, one of every thirty.
      for (let y = cy * 32 - 26; y < cy * 32 + 58; y += 6) for (let x = cx * 64 - 43; x < cx * 64 + 107; x += 5) {
        const at = cells + y * stride + x, kind = bytes[at] >> 3;
        light[glows[kind]]++;
        // In a mass that falls, every other row is empty. Only where the rows above and below are empty as well is the air open.
        if (kind === KIND.air) open += bytes[at - stride] >> 3 === KIND.air && bytes[at + stride] >> 3 === KIND.air;
        else if (kind > KIND.air && kind < KIND.grass && (bytes[at - 1] >> 3 === KIND.air || bytes[at + 1] >> 3 === KIND.air)) runs++;
      }
      for (let of = 1; of < 3; of++) {
        const good = Math.min(80, runs) * Math.min(1, light[of] / 45) * Math.min(1, open / 150);
        if (good > most[of]) { most[of] = good; best[of] = [cx * 64 + 32, cy * 32 + 16]; }
      }
    }
    const wish = roll() < .5 ? 1 : 2;
    return best[most[wish] * 2 > most[3 - wish] ? wish : 3 - wish];
  }

  /** @param {string} what What the plan has for this moment. */
  begin(what) {
    const { W, H, roll } = this, { places, ground } = this.world, k = H / 4320;
    if (what === "grain") {                             // from a few grains out to all of them
      const [x, y] = this.running();
      this.show({ x, y, wide: 150, seconds: 9.5 });
      this.queue = [{ x: W / 2, y: H / 2, wide: W, seconds: 16, slow: 8 }];
    }
    if (what === "erupt") { this.lava = 19; this.show({ x: places.mountain, y: places.mouth + .06 * H, wide: W * .42, seconds: 12 }); this.queue = [{ wide: W, x: W / 2, y: H / 2, seconds: 9 }]; }
    if (what === "meteor" || what === "storm") {
      const many = what === "storm" ? 9 : 1;
      for (let i = 0; i < many; i++) {
        const size = (what === "storm" ? 120 + roll() * 170 : 330) * k + 20, x = W * (.12 + roll() * .76), side = roll() < .5 ? -1 : 1, v = 25 * Math.sqrt(k), slope = .35 + roll() * .4, y = -120 - roll() * 200, down = ground[x | 0] - y;
        this.meteors.push({ x: x - side * slope * down, y, vx: side * v * Math.sin(Math.atan(slope)), vy: v * Math.cos(Math.atan(slope)), size, wait: (what === "storm" ? i * 1.5 + roll() : 2.2), done: false });
        if (!i) this.show(what === "storm" ? { x: W / 2, y: H / 2, wide: W, seconds: 20 } : { x, y: ground[x | 0], wide: W * .5, seconds: 11 });
      }
    }
    if (what === "rain") { this.wet = 14; this.show({ x: places.lake, y: places.level, wide: W * .33, seconds: 13 }); }
    if (what === "hunt") { this.shot = null; this.queue = []; }
    if (what === "end") {
      this.phase = "ending";
      this.clock = 0;
      this.info[20] = 1;                                // the floor opens
      this.maker = this.worlds.make(W, H, this.roll() * 2 ** 32 >>> 0);
      this.show({ x: W / 2, y: H / 2, wide: W, seconds: 60 });
    }
  }

  // ------------------------------------------------------------------------------------------------ the camera

  /**
   * Whether there is something to see around a place: ground, walls, trees. A fight high up in the air is only two dots in the dark.
   * @param {number} x The place. @param {number} y The place.
   * @returns {boolean} True when a third of the places around it are solid.
   */
  busy(x, y) {
    let sum = 0;
    for (let k = 0; k < 24; k++) { const a = k * 2.4, r = 40 + k * 9; if (this.at(x + Math.cos(a) * r * 1.6, y + Math.sin(a) * r) >= KIND.ash) sum++; }
    return sum > 7;
  }

  /** Puts the camera somewhere at once. @param {number} x The middle. @param {number} y The middle. @param {number} wide Cells across the picture. */
  look(x, y, wide) { this.view = { x, y, wide }; this.flight = null; }

  /**
   * Sends the camera on its way to a shot.
   * @param {object} shot Where to: `x` and `y`, or `whom` to follow; `wide`, and for how many `seconds` to stay.
   */
  show(shot) {
    this.shot = { ...shot, left: shot.seconds };
    this.flight = { from: { ...this.view }, t: 0 };
  }

  /** Chooses the next shot when one is over, and moves the camera. @param {number} dt Seconds since the last picture. */
  film(dt) {
    const { W, H, roll, kit } = this;
    if (!this.shot || (this.shot.left -= dt) <= 0) {
      const next = this.queue?.shift(), alive = this.wizards.filter((one) => !(one.gone > 0) && one.foe && Math.hypot(one.foe.x - one.x, one.foe.y - one.y) < 600 && this.busy(one.x, one.y));
      if (next) this.show(next);
      else if (this.shot?.whom && roll() < .55 || !alive.length) this.show({ x: W / 2, y: H / 2, wide: W, seconds: 7 + roll() * 3 });
      else if (roll() < .3) { const { places } = this.world, [x, y] = roll() < .5 ? [places.hall, .72 * H] : [places.castle, places.base - .04 * H]; this.show({ x, y, wide: W * (.16 + roll() * .12), seconds: 8 }); }
      else this.show({ whom: alive[roll() * alive.length | 0], wide: 400 + roll() * 200, seconds: 9 + roll() * 4 });
    }
    const { shot, view } = this;
    let { x, y } = shot;
    if (shot.whom) {
      const foe = shot.whom.foe, near = foe && Math.hypot(foe.x - shot.whom.x, foe.y - shot.whom.y) < shot.wide ? .3 : 0;
      this.aim ??= { x: shot.whom.x, y: shot.whom.y };
      if (shot.whom.gone > 0) shot.left = Math.min(shot.left, 1.6);
      else { this.aim.x = ease(this.aim.x, shot.whom.x * (1 - near) + (foe?.x ?? 0) * near, 3, dt); this.aim.y = ease(this.aim.y, shot.whom.y * (1 - near) + (foe?.y ?? 0) * near, 3, dt); }
      ({ x, y } = this.aim);
    } else this.aim = null;
    let wide = shot.wide * (1 - .10 * (1 - shot.left / shot.seconds) * (shot.wide < W));
    if (this.flight) {
      // A flight: the farther the way, the higher the camera goes in between.
      const { from } = this.flight, far = Math.hypot(x - from.x, y - from.y), lift = Math.max(0, Math.log(far * 1.3 / Math.max(from.wide, wide)));
      this.flight.t += dt / (shot.slow ?? 3.4 + Math.min(1.6, Math.abs(Math.log(from.wide / wide)) * .5));
      const t = Math.min(1, this.flight.t), s = t * t * t * (t * (6 * t - 15) + 10);
      // The place moves with the zoom: far out it hardly matters where the middle is, and close it matters most.
      const mix = Math.abs(from.wide - wide) > 1 ? (from.wide ** (1 - s) * wide ** s - from.wide) / (wide - from.wide) : s, m = lift > 0 ? s : mix;
      x = from.x + (x - from.x) * m; y = from.y + (y - from.y) * m;
      wide = Math.exp(Math.log(from.wide) * (1 - s) + Math.log(wide) * s + lift * 4 * s * (1 - s));
      if (t >= 1) this.flight = null;
    }
    view.wide = Math.min(W * .99, wide);                 // a little less than the world, so that its edge stays out when the ground shakes
    const tall = view.wide * kit.h / kit.w;
    view.x = Math.min(W - view.wide / 2, Math.max(view.wide / 2, x));
    view.y = Math.min(H - tall / 2, Math.max(tall / 2, y));
  }

  // ------------------------------------------------------------------------------------------------ a picture

  /** Sends the chunks that have changed to the graphics chip, neighbors together. */
  send() {
    const { bytes, info, lights } = this, [, , stride, cells, across, down, wide] = info, map = info[9];
    for (let row = 0; row < down; row++) {
      const from = map + row * wide;
      for (let x = 0; x < across; x++) {
        if (!bytes[from + x]) continue;
        let end = x + 1;
        for (let k = end; k < across && k < end + 3; k++) if (bytes[from + k]) end = k + 1;
        lights.put(bytes, cells + row * 32 * stride + x * 64, stride, x * 64, row * 32, (end - x) * 64, 32);
        x = end;
      }
    }
    bytes.fill(0, map, map + down * wide);
  }

  /**
   * One picture.
   * @param {number} now Seconds since the saver began.
   * @param {number} dt Seconds since the last picture.
   */
  frame(now, dt) {
    const { kit, W, H, info, bytes } = this, { exports } = this.crew;
    this.now = now;
    this.clock += dt;
    if (this.maker) {
      const until = performance.now() + (this.phase === "making" ? 40 : 4);
      while (this.maker && performance.now() < until) { const { value, done } = this.maker.next(); if (done) { this.next = value; this.maker = null; } }
    }
    if (this.phase === "making") {
      if (this.next) this.arrive();
      else { kit.into(null); kit.gl.clearColor(0, 0, 0, 1); kit.gl.clear(kit.gl.COLOR_BUFFER_BIT); return; }
    }
    let pour = [0, 0], falls = 8;
    if (this.phase === "arriving") {
      const all = 1.35 * H + 740, time = 6.5;
      pour = [all * this.clock / time, 1];
      falls = 0;
      if (this.clock >= time) { pour = [0, 0]; falls = 8; this.phase = "living"; this.clock = 0; exports.rouse(); }
    } else if (this.phase === "living") {
      while (this.plan.length && this.plan[0][0] <= this.clock) this.begin(this.plan.shift()[1]);
      this.fight(dt);
    } else {
      // From the ground up, everything turns to grains and pours out through the floor.
      info[19] = Math.max(0, H / 16 * (1 - this.clock / 9)) | 0;
      falls = 9;
      for (const one of this.wizards) if (!(one.gone > 0) && one.y > info[19] * 16 - 60) this.hurt(one, 9);
      if (this.clock > 17 && this.next) { if (!this.lessened) return this.arrive(); this.lessened = false; this.next = this.shape = null; return this.fit(); }
    }
    if (falls) {
      this.rage(dt);
      const flying = exports.step(falls);
      this.send();
      this.lights.fly(bytes, info[12], flying);
      let awake = 0;
      for (let row = 0; row < info[5]; row++) for (let x = 0, at = info[7] + row * info[6]; x < info[4]; x++) awake += bytes[at + x] > 0;
      this.awake = awake * 2048;
    }
    this.film(dt);
    this.draw(now, dt, pour);
  }

  /**
   * Gathers what is no cell, and draws the picture.
   * @param {number} now Seconds since the saver began. @param {number} dt Seconds since the last picture. @param {number[]} pour How far a new world has fallen.
   */
  draw(now, dt, pour) {
    const orbs = [], figures = [], shocks = new Float32Array(16), { view, kit } = this;
    /** @param {number} x Place. @param {number} y Place. @param {number} r Radius. @param {number[]} hue Color. @param {number} much Brightness. @param {number} [soft] 0 for a hard disc. */
    const orb = (x, y, r, hue, much, soft = 1) => orbs.push(x, y, r, 1, hue[0] * much, hue[1] * much, hue[2] * much, soft);
    /** The same for light that shines on the world and is not seen itself. @param {number} x Place. @param {number} y Place. @param {number} r Radius. @param {number[]} hue Color. @param {number} much Brightness. */
    const light = (x, y, r, hue, much) => orbs.push(x, y, r, .06, hue[0] * much, hue[1] * much, hue[2] * much, 1);
    if (this.phase !== "arriving") for (const one of this.wizards) {
      if (one.gone > 0) continue;
      figures.push(one.x - WIDE / 2, one.y - TALL / 2, WIDE, TALL, WIDE * (Math.floor(now * 9 + one.robe[0] * 50) % POSES), 0, WIDE, TALL, ...one.robe, one.face);
      orb(one.x + 11.5 * one.face, one.y - 19, 21, one.robe, .5 * one.glow);
      light(one.x + 11.5 * one.face, one.y - 19, 44 + 14 * one.glow, one.robe, 1.7 * one.glow);
      orb(one.x + 11.5 * one.face, one.y - 19, 5, [1, 1, 1], 1.2 * one.glow);
    }
    for (const bolt of this.bolts) {
      if (bolt.kind === 2) {
        const much = bolt.left ** 2 * 7;
        for (let i = 1; i < bolt.path.length; i++) for (let k = 0; k < 6; k++) { const [ax, ay] = bolt.path[i - 1], [bx, by] = bolt.path[i], x = ax + (bx - ax) * k / 6, y = ay + (by - ay) * k / 6; orb(x, y, 4, [.8, .9, 1], much * .8); if (k % 3 === 0) { orb(x, y, 15, bolt.hue, much * .16); light(x, y, 90, bolt.hue, much * .5); } }
      } else { orb(bolt.x, bolt.y, 34, bolt.hue, 1.5); orb(bolt.x, bolt.y, 9, [1, .95, .85], 5); light(bolt.x, bolt.y, 100, bolt.hue, 3.4); }
    }
    for (const meteor of this.meteors) if (!(meteor.wait > 0)) { orb(meteor.x, meteor.y, meteor.size * 2.6, [1, .5, .18], 5); orb(meteor.x, meteor.y, meteor.size * .34, [1, .9, .7], 14); }
    let ring = 0;
    for (const flash of this.flashes) {
      // Its light reaches far, and what one sees of it is a small bright heart.
      light(flash.x, flash.y, flash.size, flash.hue, flash.power * flash.left ** 2);
      orb(flash.x, flash.y, flash.size * (.16 + .2 * (1 - flash.left)), flash.hue, flash.power * .16 * flash.left ** 3);
      if (flash.ring > 0 && flash.size > 300 && ring < 4) shocks.set([flash.x, flash.y, flash.ring * 1.6, flash.left ** 1.5 * Math.min(60, flash.size * .035)], ring++ * 4);
    }
    this.shake = ease(this.shake, 0, 3, dt);
    const rattle = this.shake * Math.min(.5, view.wide / 2600), x = view.x + Math.sin(now * 61) * rattle, y = view.y + Math.sin(now * 53 + 1) * rattle;
    const width = this.sky.night > .5 ? .034 : .03;
    this.lights.draw({ x, y, wide: view.wide, seconds: now, pour, wall: this.world.wall.texture, moon: this.moon, shocks, orbs, figures, sheet: this.sheet, sky: { zenith: this.sky.zenith, horizon: this.sky.horizon, sun: this.sky.sun, sunward: [this.sunAngle, width], night: this.sky.night } });
    kit.look.fade = this.phase === "arriving" ? smooth(0, 1.2, this.clock) : 1;
    kit.finish(now, dt);
  }

  // ------------------------------------------------------------------------------------------------ for tests and pictures

  /**
   * Goes on for some time at once, without drawing.
   * @param {number} seconds How long.
   * @returns {object} What {@link told} tells then.
   */
  skip(seconds) {
    const { film, draw } = this;
    for (let t = 0; t < seconds; t += 1 / 60) { this.draw = () => { }; this.frame(this.now + 1 / 60, 1 / 60); this.draw = draw; }
    this.film = film;
    return this.told();
  }

  /** Does one thing of the plan now. @param {string} what Its name. @returns {object} What {@link told} tells. */
  now_(what) { this.begin(what); return this.told(); }

  /** Holds the camera at a place. @param {number} x From the left, 0 to 1. @param {number} y From the top, 0 to 1. @param {number} wide Cells across. @returns {object} What {@link told} tells. */
  hold(x, y, wide) { this.show({ x: x * this.W, y: y * this.H, wide, seconds: 1e6 }); this.flight = null; return this.told(); }
}
