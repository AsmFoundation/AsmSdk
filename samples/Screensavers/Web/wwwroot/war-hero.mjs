/**
 * The heroes of The Folding War: how one stands, runs, leaps and cuts, and what the wind does with the scarf. What a cut does
 * to others is the war's business (war.mjs), and every act gets it as `war`.
 *
 * An act is a generator. Each `yield` waits for the next picture and gives back the seconds since the last one, so a fight can
 * be written down as it is told: lift the sword, cut, rest, step back.
 *
 * Lengths are paper units, and y points down.
 */
import { smooth } from "./kit.mjs";
import { HERO_POSES, between, nape } from "./war-paint.mjs";

const [GUARD, RUN, GATHER, LIFT, CUT, DONE, LEAP, STAND] = HERO_POSES;
/** The four moments of two running steps. In the second half the legs have changed. */
const STEPS = [RUN, GATHER, { ...RUN, feet: [...RUN.feet].reverse() }, { ...GATHER, feet: [...GATHER.feet].reverse() }];

/** A strip of cloth: points on a thread, tied at its first one. */
class Cloth {
  /** @param {number} many How many points. @param {number} step How far they are apart. */
  constructor(many, step) {
    this.step = step;
    this.now = Array.from({ length: many }, () => [0, 0]);
    this.last = this.now.map((p) => [...p]);
    this.rest = 0;
    this.loose = false;                                 // false: it has to be laid out first
  }

  /**
   * Lets the wind blow for a moment. Small steps of equal length keep it calm at any number of pictures a second.
   * @param {number} x Where it is tied. @param {number} y Where it is tied. @param {number} wind Which way it blows, -1 or 1. @param {number} time Seconds, for the gusts. @param {number} dt Seconds since the last picture.
   */
  blow(x, y, wind, time, dt) {
    const { now, last, step } = this, [sx, sy] = now[0];
    if (!this.loose || Math.hypot(x - sx, y - sy) > 400) { for (const [i, p] of now.entries()) { p[0] = x + wind * i * step; p[1] = y + i * .3; last[i] = [...p]; } this.loose = true; }
    this.rest = Math.min(.05, this.rest + dt);
    const h = 1 / 120, many = Math.floor(this.rest / h);
    for (let k = 1; k <= many; k++) {
      this.rest -= h;
      const t = time + k * h, gust = 300 + 110 * Math.sin(t * 1.3) + 60 * Math.sin(t * 3.1 + 1);
      now[0][0] = sx + (x - sx) * k / many; now[0][1] = sy + (y - sy) * k / many;
      for (let i = 1; i < now.length; i++) {
        // It goes on as it went, a little slower; the wind pulls, the weight too, and a wave runs along the cloth.
        const p = now[i], q = last[i], vx = (p[0] - q[0]) * .965, vy = (p[1] - q[1]) * .965, wave = Math.sin(t * 8.5 - i * .95) * 330 * (i / now.length + .25);
        q[0] = p[0]; q[1] = p[1];
        p[0] += vx + wind * gust * h * h; p[1] += vy + (26 + wave) * h * h;
      }
      for (let round = 0; round < 5; round++) for (let i = 1; i < now.length; i++) {
        const a = now[i - 1], b = now[i], dx = b[0] - a[0], dy = b[1] - a[1], l = Math.hypot(dx, dy) || 1, off = (l - step) / l, held = i === 1 ? 1 : .5;
        b[0] -= dx * off * held; b[1] -= dy * off * held;
        if (i > 1) { a[0] += dx * off * (1 - held); a[1] += dy * off * (1 - held); }
      }
    }
  }
}

/** Somebody who can beat a regiment alone. */
export class Hero {
  /**
   * @param {number} side 0 or 1. @param {number} color Which pigment the armor has. @param {() => number} roll Chance.
   */
  constructor(side, color, roll) {
    Object.assign(this, { side, color, roll, x: 0, y: 0, high: 0, way: side ? -1 : 1, pose: GUARD, figure: 0, act: null, alone: 30, reach: 4, breath: 0, sway: 0, down: 0, scarf: new Cloth(12, 2.25), tail: new Cloth(9, 2.15) });
  }

  /** @param {Generator} act What to do from now on. Whatever the hero was doing ends where it is. */
  does(act) {
    this.act = act;
    if (act.next().done) this.act = null;
  }

  /**
   * One picture further: the act goes on, and the cloth moves.
   * @param {number} dt Seconds since the last picture. @param {number} now The time. @param {boolean} near Whether anybody can see the cloth.
   */
  step(dt, now, near) {
    const from = this.x;
    if (this.act?.next(dt).done) this.act = null;
    this.breath = Math.sin(now * 2.1 + this.color);
    this.sway += (Math.max(-1, Math.min(1, -(this.x - from) * this.way / (dt || 1) / 160 + .25 * Math.sin(now * 2.7))) - this.sway) * Math.min(1, dt * 9);
    if (!near) { this.scarf.loose = this.tail.loose = false; return; }
    const [nx, ny] = nape(this.pose), x = this.x + nx * this.way, y = this.y - this.high + ny;
    this.scarf.blow(x, y, -this.way, now, dt);
    this.tail.blow(x, y + .4, -this.way, now + 1.7, dt);
  }

  /** @returns {{pose: object, cloth: object}} What the painter needs. The painter lets everybody look to the right. */
  portrait() {
    /** @param {Cloth} cloth One of the two. @returns {number[][]} Its points as the painter sees them. */
    const seen = (cloth) => cloth.now.map(([x, y]) => [(x - this.x) * this.way, y - this.y + this.high]);
    return { pose: this.pose, cloth: { scarf: seen(this.scarf), tail: seen(this.tail), sway: this.sway, breath: this.breath } };
  }

  // ------------------------------------------------------------------------------------------------ acts

  /** Goes over to another pose. @param {object} pose One of HERO_POSES. @param {number} seconds How long that takes. @returns {Generator} The act. */
  *into(pose, seconds) {
    const from = this.pose;
    this.figure = Math.max(0, HERO_POSES.indexOf(pose));
    for (let t = 0; t < seconds;) { t += yield; this.pose = between(from, pose, smooth(0, 1, t / seconds)); }
  }

  /** Does nothing but breathe. @param {number} seconds How long. @returns {Generator} The act. */
  *rest(seconds) { for (let t = 0; t < seconds;) t += yield; }

  /**
   * Runs somewhere.
   * @param {number} x Where to. @param {number} y Where to. @param {number} [speed] Units a second. @returns {Generator} The act.
   */
  *run(x, y, speed = 120) {
    let gone = 0;
    for (;;) {
      const dt = yield, dx = x - this.x, dy = y - this.y, far = Math.hypot(dx, dy), step = speed * dt;
      if (Math.abs(dx) > 2) this.way = Math.sign(dx);
      if (far <= step) { this.x = x; this.y = y; this.high = 0; return; }
      this.x += dx / far * step; this.y += dy / far * step;
      gone += step;
      const k = gone / 15 % 4, i = Math.floor(k);
      this.pose = between(STEPS[i], STEPS[(i + 1) % 4], k - i);
      this.figure = i & 1 ? 2 : 1;
      this.high = Math.abs(Math.sin(k * Math.PI / 2)) * 1.6;
    }
  }

  /** Cuts in a wide bow: whoever stands before the hero flies. @param {object} war Whom it hits. @param {number} [way] To which side. @returns {Generator} The act. */
  *sweep(war, way = this.way) {
    this.way = way;
    yield* this.into(LIFT, .24);
    war.sweep(this);
    yield* this.into(CUT, .06);
    yield* this.into(DONE, .10);
    yield* this.rest(.32);
    yield* this.into(GUARD, .28);
  }

  /**
   * Leaps through a whole regiment in a moment. Those on the way fall only after the hero has landed.
   * @param {object} war Whom it hits. @param {number} x Where to. @param {number} y Where to. @returns {Generator} The act.
   */
  *dash(war, x, y) {
    this.way = x < this.x ? -1 : 1;
    yield* this.into(LIFT, .26);
    const from = [this.x, this.y], long = Math.hypot(x - from[0], y - from[1]), time = .08 + long / 2600;
    war.line(this, x, y);
    this.figure = 6;
    for (let t = 0; t < time;) {
      t += yield;
      const k = Math.min(1, t / time);
      this.x = from[0] + (x - from[0]) * k; this.y = from[1] + (y - from[1]) * k;
      this.high = 13 * Math.sin(k * Math.PI);
      this.pose = between(LIFT, LEAP, Math.min(1, k * 2.5));
    }
    this.high = 0;
    yield* this.into(DONE, .07);
    for (let slide = 150; slide > 6;) { const dt = yield; this.x += this.way * slide * dt; slide *= Math.exp(-dt * 9); }
    war.fell(this, from, [x, y]);
    yield* this.rest(.55);
    yield* this.into(GUARD, .32);
  }

  /** Turns once around with the sword. @param {object} war Whom it hits. @returns {Generator} The act. */
  *whirl(war) {
    yield* this.into(LIFT, .20);
    war.whirl(this);
    this.figure = 4;
    for (let t = 0, turn = 0; t < .36;) {
      t += yield;
      this.pose = between(CUT, DONE, .4);
      this.high = 9 * Math.sin(Math.min(1, t / .36) * Math.PI);
      if (Math.floor(t / .09) !== turn) { turn++; this.way = -this.way; }
    }
    this.high = 0;
    yield* this.into(DONE, .08);
    yield* this.rest(.35);
    yield* this.into(GUARD, .3);
  }

  /** Cuts the air itself: a bow of ink flies on through whole regiments. @param {object} war Whom it hits. @param {number} x Towards which place. @param {number} y Towards which place. @returns {Generator} The act. */
  *wave(war, x, y) {
    this.way = x < this.x ? -1 : 1;
    yield* this.into(LIFT, .5);
    yield* this.rest(.22);
    war.wave(this, x, y);
    yield* this.into(CUT, .05);
    yield* this.into(DONE, .10);
    yield* this.rest(.7);
    yield* this.into(GUARD, .35);
  }

  /** What a hero does all day when nobody tells a story about them. It never ends. @param {object} war Who knows where the enemies are. @returns {Generator} The act. */
  *live(war) {
    const { roll } = this;
    for (;;) {
      const at = war.prey(this);
      if (!at) { yield* this.rest(1); continue; }
      const [x, y] = at, far = Math.hypot(x - this.x, y - this.y), chance = roll();
      if (far > 420) yield* this.run(this.x + (x - this.x) * .8, this.y + (y - this.y) * .8, 210);
      else if (chance < .42) yield* this.dash(war, x + (x - this.x) / (far || 1) * 60, y + (y - this.y) / (far || 1) * 40);
      else if (chance < .62) { if (far > 60) yield* this.run(x, y, 150); yield* this.sweep(war); if (roll() < .6) yield* this.sweep(war, -this.way); }
      else if (chance < .82) { if (far > 40) yield* this.run(x, y, 150); yield* this.whirl(war); }
      else yield* this.wave(war, x, y);
      yield* this.rest(roll() * .6);
    }
  }

  /** Lowers the sword and looks into the distance. @param {number} seconds How long. @returns {Generator} The act. */
  *stand(seconds) {
    yield* this.into(STAND, .6);
    yield* this.rest(seconds);
    yield* this.into(GUARD, .4);
  }

  /** Is thrown far away, and needs a while to come back. @param {number} way To which side. @returns {Generator} The act. */
  *flies(way) {
    this.figure = 6;
    for (let t = 0; t < 1.1;) { const dt = yield; t += dt; this.x += way * 330 * dt; this.high = 260 * (t / 1.1) * (1 - t / 1.1); this.pose = between(LEAP, LIFT, t / 1.1); }
    this.high = 0;
    yield* this.into(DONE, .2);
    yield* this.rest(3);
  }
}
