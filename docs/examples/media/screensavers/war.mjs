/**
 * The screensaver "The Folding War": a Japanese folding screen on which a million painted soldiers fight. It begins with one
 * hero among enemies. The camera follows them along the front, rises over a charge of riders and a siege, and goes back until the
 * whole battle is one sign, yin and yang. Then it leaves the painting: a screen of six panels stands in a dark room, folds shut,
 * and opens again in another season.
 *
 * The module (war.wasm.s) moves the soldiers, war-field.mjs commands the regiments, war-hero.mjs knows how heroes move, and
 * war-paper.mjs paints. This script tells the story. It is a generator, like the acts of the heroes: each `yield` is one picture.
 *
 * Lengths are paper units: the paper is 16384 wide and 8192 high, y points down, and a soldier is 14 high.
 */
import { dice, ease, smooth } from "./kit.mjs";
import { Dragon } from "./war-dragon.mjs";
import { Field, MIDDLE, NOTHING } from "./war-field.mjs";
import { Hero } from "./war-hero.mjs";
import { HERO_POSES, thing } from "./war-paint.mjs";
import { ARROWS, HIGH, Paper, SPLASHES, STROKES, WIDE } from "./war-paper.mjs";

/** The pigments of five clans on each side, cool ones and warm ones. */
const CLANS = [[[.95, .92, .85], [.14, .29, .56], [.07, .43, .45], [.31, .47, .23], [.46, .63, .72]], [[.74, .15, .09], [.50, .07, .20], [.20, .12, .15], [.87, .41, .10], [.62, .25, .08]]];
/**
 * The seasons, in turn. `soil`, `moss`, `water` and `hill` color the ground, `leaf` is the metal of the clouds and `clay` what
 * is under it, `wash` lies over everything, `kind` is what the air is full of (0 petals, 1 leaves, 2 snow, 3 fireflies) and
 * `leaves` are the colors of the trees.
 */
const SEASONS = [
  { soil: [.75, .60, .33], moss: [.47, .47, .24], water: [.09, .24, .37], hill: [.21, .32, .22], snow: 0, leaf: [.80, .58, .19], clay: [.46, .13, .07], wash: [1, .98, .94], petal: [.80, .24, .08], kind: 1, many: 46, dark: 0, leaves: [[.76, .20, .07], [.86, .42, .08], [.60, .12, .08], [.90, .62, .16]] },
  { soil: [.80, .80, .77], moss: [.67, .70, .69], water: [.09, .17, .27], hill: [.25, .32, .34], snow: 1, leaf: [.80, .63, .29], clay: [.42, .14, .10], wash: [.94, .97, 1.02], petal: [.97, .98, 1], kind: 2, many: 300, dark: 0, leaves: [[.80, .34, .40], [.90, .62, .66], [.72, .22, .30], [.93, .86, .84]] },
  { soil: [.70, .65, .40], moss: [.45, .57, .27], water: [.13, .35, .46], hill: [.22, .43, .27], snow: 0, leaf: [.84, .64, .24], clay: [.46, .15, .08], wash: [1, 1, .98], petal: [.97, .74, .79], kind: 0, many: 90, dark: 0, leaves: [[.96, .72, .78], [.93, .58, .68], [.98, .86, .88], [.90, .64, .74]] },
  { soil: [.33, .36, .46], moss: [.20, .28, .33], water: [.09, .14, .30], hill: [.12, .18, .28], snow: 0, leaf: [.66, .70, .76], clay: [.13, .13, .22], wash: [.56, .63, .88], petal: [1, 1, .6], kind: 3, many: 130, dark: 1, leaves: [[.16, .30, .34], [.22, .36, .30], [.13, .24, .32], [.30, .36, .44]] },
];
/** After how many seconds the two armies form the sign: when the camera sees all of it. LATER comes on top when a story begins with the room, as all but the first do. */
const SIGN = 134, LATER = 20.5;
/** The poses that the duel needs by name. */
const [GUARD, , , LIFT, CUT, DONE] = HERO_POSES;

/** @param {number} a From. @param {number} b To. @param {number} t How far, 0 to 1. @returns {number} The number in between. */
const mix = (a, b, t) => a + (b - a) * t;
/** @param {number} i A whole number. @param {number} j Another. @returns {number} A chance from 0 to 1 that always belongs to these two. */
const chance = (i, j) => { let h = Math.imul(i, 0x1B873593) ^ Math.imul(j, 0x2745937F); h = Math.imul(h ^ h >>> 15, 0x2C1B3C6D); return ((h ^ h >>> 13) >>> 0) / 4294967296; };
/** @param {number} x A place. @param {number} y A place. @returns {number} Soft noise from 0 to 1, one hill for each unit. */
const noise = (x, y) => { const i = Math.floor(x), j = Math.floor(y), u = smooth(0, 1, x - i), v = smooth(0, 1, y - j); return mix(mix(chance(i, j), chance(i + 1, j), u), mix(chance(i, j + 1), chance(i + 1, j + 1), u), v); };

/** The saver. The stage calls {@link fit} for a new size and {@link frame} for every picture. */
export class Saver {
  /** The module's name, and the most memory that its project allows, in pages of 64 KiB. */
  static module = "war";
  static memory = 1024;
  /** How light becomes a picture: the pigments stay as they are painted. */
  static look = { bloom: .07, exposure: 1, follow: 0, vignette: .20, grain: .022, film: 0 };

  /**
   * @param {import("./kit.mjs").Kit} kit What to draw with.
   * @param {{exports: object, memory: WebAssembly.Memory, threads: number}} crew The module.
   * @param {number} seed The same number tells the same story, as far as the pace of the computer allows.
   */
  constructor(kit, crew, seed) {
    Object.assign(this, { kit, crew, roll: dice(seed), paper: new Paper(kit), turn: Math.floor(dice(seed + 1)() * 4), now: 0, clock: 1, look: [MIDDLE[0], MIDDLE[1], Math.log(64)], room: null, fixed: null, marks: [] });
    this.field = this.measure();
    this.ready = false;
  }

  /**
   * How many soldiers this computer can carry: the module moves them for a moment, and if that takes too long, half as many.
   * @returns {Field} A million of them, or the largest half, quarter or eighth of it whose step takes less than 13 ms.
   */
  measure() {
    for (let count = 1 << 20; ; count >>= 1) {
      const field = new Field(this.crew, count);
      field.arrange(SEASONS[this.turn], this.roll, SIGN);
      let best = 1e9;
      for (let i = 0; i < 12 && (i < 2 || best < 40); i++) { const began = performance.now(); field.step([0, 0, WIDE, HIGH], 1 / 60); best = Math.min(best, performance.now() - began); }
      if (best < 13 || count <= 1 << 17) return field;
    }
  }

  /** @param {number} w The picture's width. @param {number} h Its height. */
  fit(w, h) {
    this.paper.fit(w, h);
    if (this.ready) return;
    this.ready = true;
    this.paper.prepare(new Float32Array(256));
    this.weigh();
  }

  /**
   * Finds out what the graphics chip can draw: it paints the whole paper, which is the most that it ever has to do. If that takes
   * too long in a small picture as well, the army is halved.
   */
  weigh() {
    this.fixed = [...MIDDLE, HIGH];
    this.begin();
    // 36 milliseconds are a lot. But only this view has everybody in it, and with too few soldiers nobody would see the sign that they form.
    while (this.kit.weigh(() => this.frame(0, .001), (w, h) => this.paper.fit(w, h)) > 36 && this.field.count > 1 << 17) {
      this.field = new Field(this.crew, this.field.count / 2);
      this.field.arrange(SEASONS[this.turn], this.roll, SIGN);
      this.begin();
    }
    this.fixed = null;
    this.begin();
  }

  /** The computer has too much to do: from the next season on there are half as many soldiers. */
  ease() { this.fewer = true; }

  /** @returns {object} The numbers for the line under the title, and for tests. */
  told() { return { ...this.field.tell(), clock: this.clock, seen: this.field.info[11], high: Math.exp(this.look[2]) }; }

  // ------------------------------------------------------------------------------------------------ the story

  /** Starts the story of a season: colors, heroes, and nothing left of the last battle. The armies are already there. */
  begin() {
    const { paper, roll, field } = this, season = this.season = SEASONS[this.turn];
    for (let side = 0; side < 2; side++) for (let clan = 0; clan < 5; clan++) {
      const color = CLANS[side][clan];
      paper.tint(side * 8 + clan, color);
      paper.tint(side * 8 + clan + 16, color.map((v) => v * .82 + .13));                                // the same clan in the sun
    }
    for (let i = 0; i < 4; i++) paper.tint(32 + i, season.leaves[i]);
    for (const [i, color] of [[.92, .89, .82], [.62, .10, .08], [.13, .26, .47], [.16, .13, .15], [.12, .42, .42], [.80, .40, .10], [.36, .48, .26], [.44, .09, .24]].entries()) paper.tint(40 + i, color);
    // A white dragon and a black one: the sign has two halves.
    this.dragons = [[[.92, .90, .82], [.12, .42, .56]], [[.10, .095, .125], [.80, .18, .07]]].map(([hide, fins], side) => { paper.tint(48 + side, hide); return Object.assign(new Dragon(side, 48 + side), { hide, fins }); });
    for (const marks of [paper.strokes, paper.splashes, paper.arrows]) { marks.data.fill(0); marks.next = 0; marks.fresh = true; }
    Object.assign(this, { clock: 1, picture: 0, arena: null, puffs: [], waves: [], flames: [], volley: 1, story: this.tell() });
    // Six pairs of heroes. The first one of them is whom the story follows, and may be of either side.
    const first = roll() < .5 ? 0 : 1;
    this.heroes = Array.from({ length: 12 }, (_, i) => new Hero(i & 1 ? 1 - first : first, 40 + [0, 1, 2, 3, 4, 5, 6, 7, 2, 1, 0, 3][i] ^ (first && i < 2 ? 1 : 0), roll));
    [this.star, this.rival] = this.heroes;
    for (const hero of this.heroes) {
      const own = hero === this.star, r = field.prey(MIDDLE[0] + (own ? 0 : (roll() - .5) * 9000), MIDDLE[1] + (own ? 0 : (roll() - .5) * 4400), hero.side, roll, 5000, own ? null : this.star), a = Math.max(0, r) * 16;
      hero.x = field.units[a]; hero.y = field.units[a + 1];
      if (hero !== this.star) hero.does(hero.live(this));
    }
    this.star.way = 1;
    if (!this.room) this.look = [this.star.x, this.star.y - 15, Math.log(62)];
    this.story.next();
  }

  /** The first minute of the one whom the story follows. @param {Hero} hero Who. @returns {Generator} The act. */
  *alone(hero) {
    yield* hero.rest(3.4);
    yield* hero.sweep(this, 1);
    yield* hero.rest(1.1);
    yield* hero.sweep(this, -1);
    yield* hero.rest(.7);
    yield* hero.whirl(this);
    yield* hero.rest(1.0);
    yield* hero.live(this);
  }

  /**
   * Two heroes fight, and the camera is with them.
   * @param {Hero} a Who will win. @param {Hero} b Who will not. @returns {Generator} The act of the first one; the second one is moved along.
   */
  *duel(a, b) {
    const { roll } = this, x = a.x + 60, y = a.y, way = 1;
    /** Both do the same at the same time. @param {Generator} one The first one's act. @param {Generator} two The second one's act. @returns {Generator} Done when both are. */
    const both = function* (one, two) { let p = one.next(), q = two.next(); while (!p.done || !q.done) { const dt = yield; if (!p.done) p = one.next(dt); if (!q.done) q = two.next(dt); } };
    b.act = null;
    b.x = x + 420; b.y = y - 4;
    this.arena = { x, y };                                                                              // nobody dares to come near these two
    yield* both(a.run(x - 34, y, 110), b.run(x + 34, y, 170));
    a.way = way; b.way = -way;
    yield* both(a.into(a.pose, .3), b.into(b.pose, .3));
    yield* both(a.stand(.7), b.stand(.7));
    for (let round = 0; round < 5; round++) {
      const quick = round > 2 ? .6 : 1;
      yield* both(a.into(LIFT, .20 * quick), b.into(LIFT, .20 * quick));
      yield* both(this.rush(a, x - 12, y, .07, CUT), this.rush(b, x + 12, y, .07, CUT));
      this.sweep(a, false); this.sweep(b, false); this.sparks(x, y - 15);
      const back = 26 + roll() * 16;
      yield* both(this.rush(a, x - back, y, .22, DONE), this.rush(b, x + back, y, .22, DONE));
      yield* both(a.into(GUARD, .2 * quick), b.into(GUARD, .2 * quick));
      yield* a.rest((.15 + roll() * .4) * quick);
    }
    yield* both(a.into(LIFT, .5), b.into(LIFT, .5));
    yield* a.rest(.5);
    this.line(a, x + 70, y); this.line(b, x - 70, y);
    yield* both(this.rush(a, x + 70, y, .10, DONE), this.rush(b, x - 70, y, .10, DONE));
    this.sparks(x, y - 15);
    yield* a.rest(1.1);
    for (let k = 0; k < 9; k++) this.splash(b.x + (roll() - .5) * 26, b.y - roll() * 8, 6 + roll() * 9, roll() * 6.28);
    b.does(this.leaves(b, -way));
    yield* a.stand(1.4);
    this.arena = null;
    yield* a.live(this);
  }

  /** Moves a hero somewhere in a moment. @param {Hero} hero Who. @param {number} x Where to. @param {number} y Where to. @param {number} seconds How long it takes. @param {object} pose How they arrive. @returns {Generator} The act. */
  *rush(hero, x, y, seconds, pose) {
    const from = [hero.x, hero.y], step = hero.into(pose, seconds);
    let act = step.next(), t = 0;
    while (!act.done) { const dt = yield; t += dt; const k = smooth(-1, 1, Math.min(1, t / seconds)) * 2 - 1; hero.x = mix(from[0], x, Math.max(0, k)); hero.y = mix(from[1], y, Math.max(0, k)); act = step.next(dt); }
    hero.x = x; hero.y = y;
  }

  /** Who has lost flies far into the own army and comes back later. @param {Hero} hero Who. @param {number} way To which side. @returns {Generator} The act. */
  *leaves(hero, way) { yield* hero.flies(way); yield* hero.live(this); }

  /**
   * Shows something for some time.
   * @param {number} seconds How long.
   * @param {(k: number, t: number) => number[]} aim What the camera looks at: x, y and how many units high the view is. It gets how much of the time is over, 0 to 1, and the seconds.
   * @param {number} [near] How closely the camera follows: after 1 / near seconds two thirds of the way are done. 0 cuts.
   * @returns {Generator} The part of the story.
   */
  *shot(seconds, aim, near = 3) {
    for (let t = 0; t < seconds;) {
      const dt = yield, [x, y, high] = aim(Math.min(1, (t += dt) / seconds), t), { look } = this;
      if (!near) { look[0] = x; look[1] = y; look[2] = Math.log(high); continue; }
      look[0] = ease(look[0], x, near, dt); look[1] = ease(look[1], y, near, dt); look[2] = ease(look[2], Math.log(high), near * .6, dt);
    }
  }

  /**
   * Goes to another place of the paper. For a long way the camera rises first, so that one sees where it goes.
   * @param {number} seconds How long it takes. @param {() => number[]} to Where to: x, y and the height of the view there. @param {number} [rise] How high it rises: 1 shows both places at once.
   * @returns {Generator} The part of the story.
   */
  *fly(seconds, to, rise = .55) {
    const [x, y, low] = this.look;
    yield* this.shot(seconds, (k) => {
      const [tx, ty, high] = to(), up = Math.max(0, Math.log(Math.max(1, Math.hypot(tx - x, (ty - y) * 1.6) * rise)) - Math.max(low, Math.log(high))), s = smooth(.12, .88, k);
      return [mix(x, tx, s), mix(y, ty, s), Math.exp(mix(low, Math.log(high), smooth(0, 1, k)) + up * Math.sin(Math.PI * k) ** 1.5)];
    }, 0);
  }

  /** The story of one season. @returns {Generator} One `yield` for each picture. */
  *tell() {
    const { field, star } = this;
    // One hero among enemies. Until now this one has waited for us.
    star.does(this.alone(star));
    /** @returns {number[]} Where the one is whom the story follows. It changes with every picture, and so does the person. */
    const hero = () => [this.star.x, this.star.y - 15];
    yield* this.shot(12.5, (k) => [...hero(), 62 * 1.5 ** smooth(.45, 1, k)], 5);
    yield* this.shot(17, (k) => [...hero(), mix(93, 270, smooth(0, .4, k))], 3.2);
    this.star.does(this.duel(this.star, this.rival));
    yield* this.shot(15.5, (k) => { const near = Math.abs(this.rival.x - this.star.x) < 200 ? .5 : 0; return [mix(this.star.x, this.rival.x, near), this.star.y - 17, mix(210, 112, smooth(0, .3, k))]; }, 3.4);
    // The riders gather while nobody sees them.
    const charge = this.stage(), ride = () => [charge.x + charge.dx * 40, charge.y + charge.dy * 40, 430];
    yield* this.fly(5.5, ride);
    charge.speed = 150;
    yield* this.shot(15, (k) => [charge.x + charge.dx * mix(40, -60, k), charge.y + charge.dy * mix(40, -60, k), mix(430, 860, smooth(0, .9, k))], 2.4);
    // The siege, and from there back and back.
    const [cx, cy] = field.castles.toSorted((a, b) => Math.hypot(a[0] - charge.x, a[1] - charge.y) - Math.hypot(b[0] - charge.x, b[1] - charge.y))[0];
    this.burn(cx, cy);
    yield* this.fly(6.5, () => [cx - 120, cy + 150, 520], .4);
    // The first dragon comes over the castle, and the second one when there is room for both.
    const from_ = cx < MIDDLE[0] ? 1 : -1, [guard, foe] = cx < MIDDLE[0] ? this.dragons : [...this.dragons].reverse();
    yield* this.shot(9, (k) => [cx - 120 + 90 * k, cy + mix(150, 90, k), mix(520, 600, smooth(0, 1, k))], 1.6);
    guard.wake([[cx - from_ * 1500, cy - 1500], [cx - from_ * 420, cy - 330], [cx + from_ * 760, cy + 190], [cx + from_ * 1500, cy + 1500]]);
    yield* this.shot(5, (k) => [cx - 30, cy + mix(90, 0, k), mix(600, 720, k)], 1.2);
    yield* this.shot(7.5, (k) => [guard.x + Math.cos(guard.way) * 130, guard.y + Math.sin(guard.way) * 110, mix(720, 560, smooth(0, .5, k))], 1.9);
    foe.wake([[2 * MIDDLE[0] - cx + from_ * 5200, MIDDLE[1] - 2600], [2 * MIDDLE[0] - cx, 2 * MIDDLE[1] - cy - 500], [2 * MIDDLE[0] - cx - from_ * 900, 2 * MIDDLE[1] - cy + 700]]);
    const from = [...this.look], most = this.most(), low = Math.exp(from[2]);
    yield* this.shot(36, (k) => { const high = low * (most / low) ** smooth(-.06, 1, k), s = (high - low) / (most - low); return [mix(from[0], MIDDLE[0], s), mix(from[1], MIDDLE[1], s), high]; }, 0);
    yield* this.shot(9, () => [...MIDDLE, most], 0);
    // Out of the painting.
    yield* this.house(most);
    // And in again, to somebody else.
    const start = this.most();
    yield* this.shot(9.5, (k) => { const high = start * (62 / start) ** smooth(0, 1.04, k), s = (start - high) / (start - 62), [x, y] = hero(); return [mix(MIDDLE[0], x, s), mix(MIDDLE[1], y, s), high]; }, 0);
  }

  /** @returns {number} How high the view can be at most, so that it does not leave the paper. */
  most() { return Math.min(HIGH, WIDE * this.kit.h / this.kit.w); }

  /**
   * The screen in its room: it folds shut, and when it opens, it is another season and another battle.
   * @param {number} most How high the view of the paper was before. @returns {Generator} The part of the story.
   */
  *house(most) {
    const lens = .36, near = most / HIGH / (2 * lens), room = this.room = { fold: 0, dusk: 0, lens, eye: [0, .5, near], to: [0, .5, 0] };
    /** @param {number} seconds How long. @param {(k: number) => void} change Sets the room for a moment from 0 to 1. @returns {Generator} The part of the story. */
    const during = function* (seconds, change) { for (let t = 0; t < seconds;) { t += yield; change(Math.min(1, t / seconds)); } };
    /** Where one stands: how far away, and how far around it to the left. @param {number} far Its distance. @param {number} around Radians. @param {number} high How high the eyes are. */
    const stand = (far, around, high) => { room.eye = [-Math.sin(around) * far, high, Math.cos(around) * far]; };
    yield* during(6, (k) => { const s = smooth(0, 1, k); room.dusk = smooth(0, .8, k); room.fold = .30 * smooth(.15, 1, k); stand(mix(near, 2.75, s), .16 * s, mix(.5, .66, s)); room.to = [0, mix(.5, .46, s), -.05 * s]; });
    yield* during(4, (k) => { stand(2.75, mix(.16, .34, smooth(0, 1, k)), .66); });
    yield* during(3.2, (k) => { room.fold = mix(.30, 1, smooth(0, 1, k)); stand(mix(2.75, 2.45, k), .34, .66); });
    // Shut: nobody sees what happens to a million soldiers now.
    this.turn = (this.turn + 1) % SEASONS.length;
    if (this.fewer && this.field.count > 1 << 16) { this.fewer = false; this.field = new Field(this.crew, this.field.count / 2); }
    this.field.arrange(SEASONS[this.turn], this.roll, SIGN + LATER);
    const story = this.story;
    this.begin();
    this.story = story;
    yield* during(.7, () => { });
    yield* during(3.4, (k) => { room.fold = mix(1, .30, smooth(0, 1, k)); stand(mix(2.45, 2.75, k), mix(.34, .22, k), .66); });
    yield* during(2.2, (k) => { stand(2.75, mix(.22, .12, smooth(0, 1, k)), .66); });
    const after = this.most() / HIGH / (2 * lens);
    yield* during(4.6, (k) => { const s = smooth(0, 1, k); room.dusk = 1 - smooth(.35, 1, k); room.fold = .30 * (1 - smooth(0, .85, k)); stand(mix(2.75, after, s), .12 * (1 - s), mix(.66, .5, s)); room.to = [0, mix(.46, .5, s), -.05 * (1 - s)]; });
    this.room = null;
  }

  /** Chooses where the riders charge: at the front, near the one whom the story follows, from their own army towards the enemy. @returns {object} The charge, from {@link Field.gather}. */
  stage() {
    const { field, star } = this, { units, orders, foe, away } = field;
    let best = 1e12, who = 0;
    for (let r = 0; r < field.n; r++) {
      const x = units[r * 16], y = units[r * 16 + 1], off = Math.hypot(x - star.x, y - star.y);
      if (foe[r] < 0 || away[r] > 330 || x < 2600 || x > 13800 || y < 1500 || y > 6700 || off < 1300) continue;
      const score = off + Math.abs(y - MIDDLE[1]) * .5 + this.roll() * 500;
      if (score < best) { best = score; who = r; }
    }
    const f = Math.max(0, foe[who]), side = orders[who * 16 + 7], x = units[who * 16], y = units[who * 16 + 1], dx = units[f * 16] - x, dy = (units[f * 16 + 1] - y) * .45, l = Math.hypot(dx, dy) || 1;
    return field.gather(side, [x - dx / l * 560, y - dy / l * 560], [x + dx / l * 1690, y + dy / l * 1690], 25);
  }

  /** Sets a castle on fire, a little here and there. @param {number} x Its middle. @param {number} y Its middle. */
  burn(x, y) {
    const { roll } = this;
    this.flames = [];
    for (const [a, b, size] of [[-350, 10, 2.6], [-392, -70, 1.7], [420, -20, 2.2], [36, -196, 1.9], [-60, -268, 1.6], [-505, 150, 2.4], [516, 152, 1.9]]) for (let k = 0; k < 5; k++) this.flames.push({ x: x + a + (roll() - .5) * 60, y: y + b + (roll() - .5) * 26, size: size * (.6 + roll() * .7), beat: roll() * 10 });
  }

  // ------------------------------------------------------------------------------------------------ what heroes do

  /** @param {Hero} hero Who looks for an enemy. @returns {?number[]} Where a regiment stands that is worth going to, or null. */
  prey(hero) {
    const r = this.field.prey(hero.x, hero.y, hero.side, this.roll, hero === this.star ? 460 : 1500, hero === this.star ? null : this.star);
    if (r < 0) return hero === this.star ? this.far(hero) : null;
    return [this.field.units[r * 16], this.field.units[r * 16 + 1]];
  }

  /** @param {Hero} hero Who has nobody near. @returns {?number[]} The next enemy, however far away. */
  far(hero) { const r = this.field.prey(hero.x, hero.y, hero.side, this.roll, 6000); return r < 0 ? null : [this.field.units[r * 16], this.field.units[r * 16 + 1]]; }

  /**
   * Puts something into one of the paper's round lists, where the oldest entry makes room for the newest.
   * @param {object} marks The list: strokes, splashes or arrows. @param {...number} values Its numbers.
   */
  mark(marks, ...values) {
    const wide = marks.size / 4, at = marks.next % (marks.data.length / wide);
    marks.data.set(values, at * wide);
    marks.next = at + 1;
    marks.fresh = true;
  }

  /** A stroke of the brush. @param {number[]} place Where, and how it runs, see STROKE in war-paper.mjs. @param {number} radius Of its bow; 0 for a straight one. @param {number} width How thick. @param {number[]} color Its pigment. @param {boolean} [pure] Whether there is no black ink in it. */
  stroke(place, radius, width, color, pure = false) { this.mark(this.paper.strokes, ...place, radius, width, this.clock, this.roll(), ...color, pure ? 1 : 0); }

  /** A splash of red ink. @param {number} x Where. @param {number} y Where. @param {number} size How large. @param {number} way Radians: which way it went. */
  splash(x, y, size, way) { this.mark(this.paper.splashes, x, y, size, this.roll(), way, this.clock, 0, 0); }

  /** @param {Hero} hero Whose stroke. @returns {number[]} The color at its edge. */
  ink(hero) { return hero.side ? [.86, .24, .12] : [.30, .52, .72]; }

  /** A cut in a bow. @param {Hero} hero Whose. @param {boolean} [hits] false when it only looks like that, because somebody else has caught it. */
  sweep(hero, hits = true) {
    const { field, roll } = this, { x, y, way } = hero;
    this.stroke([x + way * 3, y - 14, way > 0 ? -.55 : Math.PI + .55, way * 3.5], 33, 8.5, this.ink(hero));
    if (!hits) return;
    const cut = field.cut(x - way * 16, y, 165, hero.side);
    for (let b = -42; b <= 42; b += 7) for (let a = -14; a <= 74; a += 7) if ((a / 74) ** 2 + (b / 44) ** 2 < 1) field.hit(x + way * a, y + b, cut);
    for (let k = 0; k < 10; k++) { const a = (roll() - .5) * 2.4, r = 34 + roll() * 34; this.splash(x + way * Math.cos(a) * r, y + Math.sin(a) * r * .7, 3 + roll() * 6, way > 0 ? a : Math.PI - a); }
  }

  /** The stroke of a leap. @param {Hero} hero Whose. @param {number} x Where to. @param {number} y Where to. */
  line(hero, x, y) { const dx = x - hero.x, dy = y - hero.y; this.stroke([hero.x, hero.y - 14, Math.atan2(dy, dx), Math.hypot(dx, dy) + 20], 0, 7.5, this.ink(hero)); }

  /** Those between two places fall, all at once. @param {Hero} hero Whose work it is. @param {number[]} from Where the leap began. @param {number[]} to Where it ended. */
  fell(hero, from, to) {
    const { field, roll } = this, dx = to[0] - from[0], dy = to[1] - from[1], long = Math.hypot(dx, dy) || 1, ux = dx / long, uy = dy / long;
    for (let at = 0; at < long; at += 38) {
      const cut = field.cut(from[0] + ux * (at - 6), from[1] + uy * (at - 6), 150, hero.side);
      for (let a = 0; a < 38; a += 7) for (let b = -31; b <= 31; b += 7) field.hit(from[0] + ux * (at + a) - uy * b, from[1] + uy * (at + a) + ux * b, cut);
      for (let k = 0; k < 3; k++) this.splash(from[0] + ux * (at + roll() * 38) + (roll() - .5) * 40, from[1] + uy * (at + roll() * 38) + (roll() - .5) * 34, 3 + roll() * 7, Math.atan2(uy, ux) + (roll() - .5) * 2);
    }
  }

  /** A cut all around. @param {Hero} hero Whose. */
  whirl(hero) {
    const { field, roll } = this, { x, y } = hero, cut = field.cut(x, y, 190, hero.side);
    this.stroke([x, y - 12, roll() * 6.28, 6.1], 47, 10.5, this.ink(hero));
    for (let b = -72; b <= 72; b += 7) for (let a = -92; a <= 92; a += 7) if ((a / 92) ** 2 + (b / 72) ** 2 < 1) field.hit(x + a, y + b, cut);
    for (let k = 0; k < 16; k++) { const a = roll() * 6.28, r = 40 + roll() * 46; this.splash(x + Math.cos(a) * r, y + Math.sin(a) * r * .72, 3 + roll() * 7, a); }
  }

  /** A bow of ink that flies on. @param {Hero} hero Whose. @param {number} x Towards which place. @param {number} y Towards which place. */
  wave(hero, x, y) { const l = Math.hypot(x - hero.x, y - hero.y) || 1; this.waves.push({ x: hero.x, y: hero.y, dx: (x - hero.x) / l, dy: (y - hero.y) / l, left: 760, side: hero.side, ink: this.ink(hero), beat: 0 }); }

  /** Sparks where two blades meet. @param {number} x Where. @param {number} y Where. */
  sparks(x, y) { for (let k = 0; k < 9; k++) { const a = this.roll() * 6.28, r = 3 + this.roll() * 3; this.stroke([x + Math.cos(a) * r, y + Math.sin(a) * r, a, 8 + this.roll() * 16], 0, 1.1, k & 1 ? [1, .82, .34] : [1, .97, .84], true); } }

  // ------------------------------------------------------------------------------------------------ what else happens

  /**
   * A regiment shoots: arrows that fall on the enemy, or the smoke of guns.
   * @param {number} r Its number. @param {number} f The regiment that it shoots at.
   */
  shoot(r, f) {
    const { field, clock, roll, paper } = this, { x, y, what, orders, units } = field, guns = orders[r * 16 + 9] === 48, way = units[r * 16 + 2] < 0 ? -1 : 1;
    orders[r * 16 + 11] = 1;                                                                            // for one step: then everybody has seen the sign
    for (let i = r * 256 + 1; i < r * 256 + 248; i++) {
      if (what[i] & 0xF000) continue;
      const wait = ((what[i] & 63) + 16) / 60;
      if (guns) { if (this.puffs.length < 1400) this.puffs.push({ x: x[i] + way * 17, y: y[i] - 9, vx: way * (16 + roll() * 14), vy: -2 - roll() * 5, size: .16, grow: .30 + roll() * .22, figure: "puff0", born: clock + wait, life: 1.5 + roll() * 1.6, way }); }
      else { const to = f * 256 + 1 + Math.floor(roll() * 247), tx = x[to] + (roll() - .5) * 26, ty = y[to] + (roll() - .5) * 22; this.mark(paper.arrows, x[i], y[i], tx, ty, clock + wait, .45 + Math.hypot(tx - x[i], ty - y[i]) / 520); }
    }
  }

  /**
   * Everything that is neither a soldier nor a hero: waves of ink, volleys, smoke, fire, and what the charge does to those before it.
   * @param {number} dt Seconds since the last picture.
   */
  happen(dt) {
    const { field, roll, clock, look } = this, [lx, ly] = look, high = Math.exp(look[2]);
    for (const wave of this.waves) {
      const step = Math.min(wave.left, 900 * dt), cut = field.cut(wave.x - wave.dx * 40, wave.y - wave.dy * 40, 230, wave.side);
      for (let a = 0; a < step + 14; a += 7) for (let b = -52; b <= 52; b += 7) field.hit(wave.x + wave.dx * (a - Math.abs(b) * .3) - wave.dy * b, wave.y + wave.dy * (a - Math.abs(b) * .3) + wave.dx * b * .8, cut);
      wave.x += wave.dx * step; wave.y += wave.dy * step; wave.left -= step;
      if ((wave.beat -= dt) < 0) { wave.beat = .045; this.stroke([wave.x - wave.dx * 44, wave.y - 10 - wave.dy * 44, Math.atan2(wave.dy, wave.dx), 2.1], 56, 12, wave.ink); if (roll() < .8) this.splash(wave.x + (roll() - .5) * 70, wave.y + (roll() - .5) * 60, 5 + roll() * 8, Math.atan2(wave.dy, wave.dx)); }
    }
    this.waves = this.waves.filter((wave) => wave.left > 1);
    // Bows and guns, where one can see them. At the siege nobody saves powder.
    if ((this.volley -= dt) < 0 && high < 2600) {
      this.volley = this.flames.length ? .12 : .45;
      for (let tries = 0; tries < 60; tries++) {
        const r = Math.floor(roll() * field.n), a = r * 16, kind = field.orders[a + 9], f = field.foe[r];
        if ((kind !== 32 && kind !== 48) || f < 0 || field.away[r] > 760 || field.mode[r] === 2 || Math.abs(field.units[a] - lx) > high * 1.1 + 160 || Math.abs(field.units[a + 1] - ly) > high * .7 + 200) continue;
        this.shoot(r, f);
        break;
      }
    }
    // The first row of the riders throws everybody aside.
    const { charge } = field;
    if (charge?.speed) for (let k = -2; k <= 2; k++) {
      const x = charge.x - charge.dy * k * 168 - charge.dx * Math.abs(k) * 165, y = charge.y + charge.dx * k * 136 - charge.dy * Math.abs(k) * 165, cut = field.cut(x - charge.dx * 60, y - charge.dy * 60, 150, charge.side);
      for (let b = -84; b <= 84; b += 7) for (let a = -10; a < 14; a += 7) field.hit(x + charge.dx * a - charge.dy * b, y + charge.dy * a + charge.dx * b * .8, cut);
      if (roll() < dt * 26 && this.puffs.length < 1400) this.puffs.push({ x: x - charge.dx * (60 + roll() * 700) - charge.dy * (roll() - .5) * 160, y: y - charge.dy * (60 + roll() * 700) + charge.dx * (roll() - .5) * 130, vx: -charge.dx * 12, vy: -9, size: .7, grow: .9, figure: "puff0", born: clock, life: 1.7 + roll(), way: 1, thin: .5 });
    }
    // Under a dragon's head the air itself throws people about, of whichever side.
    for (const dragon of this.dragons) if (dragon.awake && high < 2600 && Math.abs(dragon.x - lx) < high * 1.4) { const cut = field.cut(dragon.x - Math.cos(dragon.heading) * 60, dragon.y - Math.sin(dragon.heading) * 60, 210, 2); for (let b = -90; b <= 90; b += 7) for (let a = -10; a <= 10; a += 7) if (roll() < .35) field.hit(dragon.x + a - Math.sin(dragon.heading) * b, dragon.y + 60 + a + Math.cos(dragon.heading) * b * .8, cut); }
    // Fire, and its smoke.
    for (const flame of this.flames) if (roll() < dt * 1.3 && this.puffs.length < 1400) this.puffs.push({ x: flame.x, y: flame.y - flame.size * 20, vx: 13 + roll() * 9, vy: -26 - roll() * 16, size: flame.size * .6, grow: .75 + roll() * .4, figure: "puff1", born: clock, life: 6 + roll() * 4, way: roll() < .5 ? 1 : -1, thin: .8 });
    for (const puff of this.puffs) if (clock > puff.born) { puff.x += puff.vx * dt; puff.y += puff.vy * dt; puff.vx *= 1 - .6 * dt; puff.size += puff.grow * dt; }
    this.puffs = this.puffs.filter((puff) => clock < puff.born + puff.life);
  }

  /** Writes down everything that is painted over the soldiers: heroes in the air, flames and smoke. */
  collect() {
    const { marks, clock } = this;
    marks.length = 0;
    for (const { x, y, high, way, color, shown } of this.heroes) if (high > 3) marks.push(x, y - high, 1, shown, 1, 0, color, way);
    // At night somebody holds a torch beside every banner.
    if (this.season.dark) {
      const [lx, ly] = this.look, high = Math.exp(this.look[2]), { field } = this;
      if (high < 1500) for (let r = 0; r < field.n; r++) { const x = field.x[r * 256] + 5, y = field.y[r * 256] - 14, t = clock * 8 + r * 1.7; if (Math.abs(x - lx) < high && Math.abs(y - ly) < high * .6 + 20) marks.push(x, y, .30, thing(Math.floor(t) & 1 ? "flame0" : "flame1"), 1, 0, 1, Math.floor(t * .5) & 1 ? 1 : -1); }
    }
    for (const { x, y, size, beat } of this.flames) { const t = clock * 7 + beat; marks.push(x, y, size * (.86 + .14 * Math.sin(t * 1.7)), thing(Math.floor(t) & 1 ? "flame0" : "flame1"), 1, .06 * Math.sin(t), 1, Math.floor(t * .5) & 1 ? 1 : -1); }
    for (const { x, y, size, figure, born, life, way, thin = .92 } of this.puffs) { const t = (clock - born) / life; if (t > 0) marks.push(x, y, size, thing(figure), thin * Math.min(1, t * 8) * (1 - smooth(.45, 1, t)), 0, 1, way); }
  }

  /** Lets the heroes act, keeps the soldiers away from them, and paints the two that can be seen best. @param {number} dt Seconds since the last picture. */
  act(dt) {
    const { field, heroes, look, clock } = this, high = Math.exp(look[2]), far = (hero) => Math.hypot(hero.x - look[0], (hero.y - look[1]) * 1.6), close = high < 700 && !this.room ? heroes.filter((hero) => far(hero) < high * 1.5 + 60).sort((a, b) => far(a) - far(b)).slice(0, 2) : [];
    for (const hero of heroes) {
      hero.step(dt, clock, close.includes(hero));
      hero.x = Math.min(WIDE - 60, Math.max(60, hero.x)); hero.y = Math.min(HIGH - 40, Math.max(80, hero.y));
      field.shove(hero.x, hero.y, hero.alone, dt);
      hero.reach = hero.alone / 8 + 1 | 0;
    }
    if (this.arena) field.shove(this.arena.x, this.arena.y, 78, dt, 172);
    if (close.length) this.paper.heroes(close.map((hero) => hero.portrait()));
    for (const [i, hero] of heroes.entries()) {
      // Who stands on the ground is sorted with the soldiers. Who flies is painted over them.
      const at = (i >> 3) * 256 + 248 + (i & 7), live = close.indexOf(hero);
      hero.shown = live < 0 ? thing("hero0") + hero.figure : thing("live0") + live;
      field.x[at] = hero.x; field.y[at] = hero.y;
      field.what[at] = 0x8000 | (hero.high > 3 ? NOTHING : hero.shown) << 16 | (hero.way < 0 ? 1 << 23 : 0) | hero.color << 24;
    }
    field.show(heroes);
  }

  // ------------------------------------------------------------------------------------------------ pictures

  /** @returns {number[]} What is to be seen: left, top, width and height of a part of the paper. */
  view() {
    const [x, y, log] = this.fixed ? [...this.fixed.slice(0, 2), Math.log(this.fixed[2])] : this.look, high = Math.min(Math.exp(log), this.most()), wide = high * this.kit.w / this.kit.h;
    return [Math.min(WIDE - wide, Math.max(0, x - wide / 2)), Math.min(HIGH - high, Math.max(0, y - high / 2)), wide, high];
  }

  /**
   * One picture.
   * @param {number} now Seconds since the start. @param {number} dt Seconds since the last picture.
   */
  frame(now, dt) {
    this.now = now;
    this.clock += dt;
    this.picture++;
    const { field } = this;
    if (this.story.next(dt).done) { const { clock } = this; this.story = this.tell(); this.story.next(); this.clock = clock; }
    this.field.lead(dt, this.roll);
    this.act(dt);
    for (const [i, dragon] of this.dragons.entries()) dragon.step(dt, this.dragons[1 - i]);
    this.happen(dt);
    this.collect();
    const view = this.room ? [0, 0, WIDE, HIGH] : this.view();
    // Who stands beside the picture may reach into it: banners from the side, castles from below, and bridges from above.
    const part = [view[0] - 130, view[1] - 250, view[2] + 260, view[3] + 620];
    this.field.step(part, dt);
    if (field === this.field) this.draw(view, part, dt);
  }

  /** Paints what is to be seen. @param {number[]} view Which part of the paper. @param {number[]} part The part whose soldiers are listed. @param {number} dt Seconds since the last picture. */
  draw(view, part, dt) {
    const { paper, kit, field, season, clock } = this, [left, top, wide, high] = view, { info } = field, shy = .07 * (1 - smooth(70, 320, high));
    for (const marks of [paper.strokes, paper.splashes, paper.arrows]) if (marks.fresh) { paper.send(marks); marks.fresh = false; }
    /** How thick the clouds are: none where the camera looks, more towards the edges, and in long banks as noise has it. @param {number} x A place. @param {number} y A place. @param {number} size How large the clouds are there. @param {number} much Less than 1 while they come or go. @returns {number} 0 to 1. */
    const thickness = (x, y, size, much) => {
      const across = Math.abs(x - left - wide / 2) / wide * 2, down = Math.abs(y - top - high / 2) / high * 2, edge = Math.max(across * .95, down), v = noise(x / (270 * size) + clock * .004, y / (62 * size)) * .7 + noise(x / (100 * size) + 40, y / (25 * size) + 9) * .3;
      return smooth(.50, .55, v * .92 + (edge - 1) * .80 - shy - (1 - much) * .7);
    };
    paper.paint({ view, now: clock, frame: part, bytes: field.bytes, place: info[9], count: info[11], marks: this.marks, season, thickness, lamp: [.5 + .55 * Math.sin(clock * .13), .62], bridges: field.bridges, folds: smooth(2600, 7000, high), petals: this.room ? 0 : season.many * (1 - smooth(420, 1300, high)), lights: season.dark ? this.lights() : null, dragons: this.dragons.filter(({ awake }) => awake), into: this.room ? paper.whole : kit.light });
    if (this.room) paper.room({ ...this.room, now: clock });
    kit.finish(this.now, dt);
  }

  /** @returns {Float32Array} The lights of a night: the fires that stand on the field, the burning castle, and a torch with every banner. Four numbers each: x, y, how far it shines, and one of its own. */
  lights() {
    const { field, flames } = this, all = this.torches ??= new Float32Array(8192 * 4);
    let k = 0;
    /** Adds one light. @param {number} x Where. @param {number} y Where. @param {number} size How far it shines. */
    const add = (x, y, size) => { if (k < 8192) all.set([x, y, size, k++ % 97 / 97], (k - 1) * 4); };
    for (const [x, y] of field.fires) add(x, y - 24, 150);
    for (const { x, y, size } of flames) add(x, y - size * 12, size * 95);
    for (let r = 0; r < field.n; r++) add(field.x[r * 256] + 5, field.y[r * 256] - 16, 96);
    return all.subarray(0, k * 4);
  }

  // ------------------------------------------------------------------------------------------------ for tests and the photographer

  /**
   * Goes on in the story without showing it.
   * @param {number} second Up to which second of the season. @returns {object} What {@link told} tells then.
   */
  skip(second) {
    this.draw = () => { };
    this.paper.heroes = () => { };
    while (this.clock < second) this.frame(this.now + 1 / 40, 1 / 40);
    delete this.draw;
    delete this.paper.heroes;
    return this.told();
  }

  /** Begins another season at once. @param {number} which Its number, 0 to 3. @returns {object} What {@link told} tells then. */
  turnTo(which) {
    this.turn = which;
    this.room = null;
    this.field.arrange(SEASONS[which], this.roll, SIGN);
    this.begin();
    return this.told();
  }

  /** Shows the screen in its room at once. @param {?object} room Where one stands and how far the screen is folded, as {@link Paper.room} takes it; null goes back to the painting. @returns {object} What {@link told} tells. */
  enter(room) { this.room = room; return this.told(); }

  /** Holds the camera at one place, or lets it go again. @param {?number} x Where it looks; null lets it go. @param {number} [y] Where it looks. @param {number} [high] How high the view is. @returns {object} What {@link told} tells. */
  hold(x, y, high) { this.fixed = x === null ? null : [x, y, high]; return this.told(); }
}
