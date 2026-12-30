/**
 * The painter of The Folding War. Nothing of it is a picture from a file: soldiers, horses, trees and castles are drawn once
 * at the start, with pigments and ink as on a Japanese folding screen, into one large picture from which the graphics chip
 * takes them. The hero is drawn anew for every picture, so that the scarf and the skirts can move in the wind.
 *
 * Lengths are paper units: a soldier is 14 high, y points down, and a figure stands with its feet at 0, 0 and looks to the
 * right. Pure magenta stands for a color that comes later: the clan's, or that of the leaves.
 */
import { dice } from "./kit.mjs";

/** Pigments as a painter would name them. */
const INK = "#1d120d", CLAN = "#ff00ff", SHADE = "#a000a0", DEEP = "#5c005c", SKIN = "#dfb286", LACQUER = "#17130f", STEEL = "#d9e2e6", BONE = "#efe5cf", GOLD = "#d9a634", WOOD = "#5b3417", INDIGO = "#2f3145", RED = "#b3261a", STRAW = "#b08a48";

/** The kinds of soldiers, in the order of their numbers. Each has sixteen figures: see {@link POSES}. */
export const KINDS = ["spear", "sword", "bow", "gun", "rider"];
/** What the sixteen figures show: six steps, standing, four moments of a fight, taking aim, the shot, lying, flying, kneeling. */
export const POSES = ["walk0", "walk1", "walk2", "walk3", "walk4", "walk5", "stand", "fight0", "fight1", "fight2", "fight3", "aim", "shot", "lies", "flies", "kneels"];
/** The figures after those of the soldiers, by name. Trees come in two shapes, and pines also with snow. The two last ones are the living heroes. */
export const THINGS = ["banner0", "banner1", "banner2", "banner3", "pine0", "pine1", "snowpine0", "snowpine1", "tree0", "tree1", "bamboo", "rock", "house0", "house1", "castle", "keep", "tower", "wall", "gate", "ladder", "fire", "curtain", "torii", "bridge", "drum", "tent", "puff0", "puff1", "flame0", "flame1", "boat",
  "dragon", "claw", "hero0", "hero1", "hero2", "hero3", "hero4", "hero5", "hero6", "hero7", "live0", "live1"];
/**
 * How finely each thing is painted compared with a soldier, and how much larger it stands on the paper than it was drawn. The
 * lengths in this file are those of the drawing.
 */
const LOOKS = {
  hero: [.55, 1], banner: [.75, 1.15], pine: [.75, 1.9], snowpine: [.75, 1.9], tree: [.75, 1.7], bamboo: [.7, 1.6], rock: [.7, 1.7], house: [.6, 2.1], castle: [.55, 3.4], keep: [.55, 2.8], tower: [.5, 2.3], wall: [.7, 2.4], gate: [.7, 2.4],
  ladder: [.8, 1.5], fire: [.8, 1.2], curtain: [.7, 1.4], torii: [.7, 2.2], bridge: [.7, 2.75], drum: [.8, 1.5], tent: [.7, 1.7], puff: [.9, 1], flame: [.9, 1], boat: [.7, 2.2], dragon: [.62, 3.05], claw: [.55, 3.2],
};

/** @param {string} name One of {@link THINGS}. @returns {number} Its number among all figures. */
export const thing = (name) => KINDS.length * 16 + THINGS.indexOf(name);

/**
 * The joint of two rods: where a knee or an elbow is.
 * @param {number[]} a Where the first rod begins. @param {number[]} b Where the second one ends; if it is too far away, the rods point to it.
 * @param {number} l1 The first rod's length. @param {number} l2 The second one's. @param {number} side 1 or -1: which way it bends.
 * @returns {number[]} The joint.
 */
const joint = (a, b, l1, l2, side) => {
  const dx = b[0] - a[0], dy = b[1] - a[1], away = Math.hypot(dx, dy) || 1, d = Math.min(away, (l1 + l2) * .999), x = (l1 * l1 - l2 * l2 + d * d) / (2 * d), h = Math.sqrt(Math.max(0, l1 * l1 - x * x)) * side;
  return [a[0] + (dx * x - dy * h) / away, a[1] + (dy * x + dx * h) / away];
};

/** A brush: a drawing surface with the strokes that all figures are made of. */
export class Brush {
  /** @param {OffscreenCanvasRenderingContext2D} g Where to paint. The origin and the scale are set by whoever makes the brush. */
  constructor(g) {
    this.g = g;
    g.lineJoin = g.lineCap = "round";
  }

  /**
   * Fills a shape and draws its outline.
   * @param {string|Path2D} path The shape, as SVG writes paths. @param {?string} fill The pigment; null for an outline alone.
   * @param {number} [line] The outline's width; 0 for none. @param {string} [ink] The outline's color.
   */
  shape(path, fill, line = .3, ink = INK) {
    const { g } = this, p = typeof path === "string" ? new Path2D(path) : path;
    if (fill) { g.fillStyle = fill; g.fill(p); }
    if (line) { g.strokeStyle = ink; g.lineWidth = line; g.stroke(p); }
  }

  /**
   * A stroke with ink on both sides, as sleeves, legs and poles are painted.
   * @param {number[][]} points Its way. @param {string} color Its pigment. @param {number} width Its width without the ink. @param {number} [line] The ink's width.
   */
  limb(points, color, width, line = .26) {
    const path = new Path2D("M" + points.map((p) => p.join(" ")).join("L"));
    this.shape(path, null, width + 2 * line);
    this.shape(path, null, width, color);
  }

  /** Paints only inside a shape. @param {string} path The shape, as SVG writes paths. @param {() => void} paint Paints it. */
  inside(path, paint) {
    this.g.save();
    this.g.clip(new Path2D(path));
    paint();
    this.g.restore();
  }

  /** @param {number} x Middle. @param {number} y Middle. @param {number} r Radius. @param {?string} fill The pigment. @param {number} [line] The outline's width. @param {string} [ink] Its color. */
  dot(x, y, r, fill, line = .26, ink = INK) { this.shape(`M${x - r} ${y}a${r} ${r} 0 1 0 ${2 * r} 0a${r} ${r} 0 1 0 ${-2 * r} 0`, fill, line, ink); }

  /**
   * A line as a brush draws it: thin where it begins and ends, and thick between.
   * @param {number[][]} points Its way, at least two points. It runs smoothly through them. @param {number} width Where it is thickest.
   * @param {string} [color] The pigment. @param {number} [tail] How thin the end is: 0 for a point, 1 for as thick as the middle.
   */
  ink(points, width, color = INK, tail = 0) {
    const way = [], n = points.length, at = (i) => points[Math.max(0, Math.min(n - 1, i))];
    for (let i = 0; i < n - 1; i++) for (let k = 0; k < 6; k++) {
      const t = k / 6, [a, b, c, d] = [at(i - 1), at(i), at(i + 1), at(i + 2)];
      way.push([0, 1].map((j) => .5 * (2 * b[j] + (c[j] - a[j]) * t + (2 * a[j] - 5 * b[j] + 4 * c[j] - d[j]) * t * t + (3 * b[j] - a[j] - 3 * c[j] + d[j]) * t * t * t)));
    }
    way.push(points[n - 1]);
    const left = [], right = [];
    for (const [i, [x, y]] of way.entries()) {
      const t = i / (way.length - 1), [px, py] = way[Math.max(0, i - 1)], [qx, qy] = way[Math.min(way.length - 1, i + 1)], l = Math.hypot(qx - px, qy - py) || 1;
      const w = width * .5 * (t < .5 ? .25 + .75 * Math.sin(t * Math.PI) ** .7 : tail + (1 - tail) * Math.sin(t * Math.PI) ** .7), nx = -(qy - py) / l * w, ny = (qx - px) / l * w;
      left.push([x + nx, y + ny]); right.unshift([x - nx, y - ny]);
    }
    this.shape("M" + [...left, ...right].map((p) => p.map((v) => v.toFixed(3)).join(" ")).join("L") + "Z", color, 0);
  }

  /**
   * Paints something in a place of its own.
   * @param {number} x The new origin. @param {number} y The new origin. @param {number} turn Radians, clockwise. @param {() => void} paint Paints it. @param {number} [scale] How much larger.
   */
  at(x, y, turn, paint, scale = 1) {
    this.g.save();
    this.g.translate(x, y);
    this.g.rotate(turn);
    if (scale !== 1) this.g.scale(scale, scale);
    paint();
    this.g.restore();
  }

  // ------------------------------------------------------------------------------------------------ soldiers

  /** Two legs. @param {number[][]} feet Where the rear and the front foot stand. @param {number} [hip] How high the hips are. */
  legs(feet, hip = -5.3) {
    for (const [i, [x, y]] of feet.entries()) {
      const from = [i ? .8 : -.7, hip], knee = joint(from, [x, y - .7], 2.7, 2.6, -1);
      this.limb([from, knee], i ? INDIGO : "#23243a", 1.75);
      this.limb([knee, [x, y - .7]], i ? "#6b6a72" : "#4d4c56", 1.15);                              // shin guards
      this.shape(`M${x - .7} ${y - .2}Q${x + .2} ${y - 1.1} ${x + 1.7} ${y - .2}Z`, STRAW, .2);
    }
  }

  /** The small flag on the back. @param {number} [wave] How the wind moves it, -1 to 1. */
  flag(wave = 0) {
    this.limb([[-1.9, -7], [-2.5, -22.6]], "#4a2c18", .22, .14);
    this.shape(`M-2.5 -22.4Q-4.6 ${-22.9 + wave * .5} -6.9 ${-22 + wave * .4}Q${-6.4 + wave * .5} -17.6 ${-6.7 + wave * .3} ${-13.2 + wave * .3}Q-4.4 ${-13.9 - wave * .4} -2.2 -13.7Z`, CLAN, .3);
    this.shape(`M-6.8 ${-20.4 + wave * .4}Q-4.6 ${-21.2 + wave * .4} -2.4 -20.7`, null, .7, BONE);
    this.dot(-4.5 + wave * .2, -17.2, 1.15, BONE, 0);
    this.shape(`M-3.9 -22.2Q-3.4 -18 -3.8 -13.8M-5.6 ${-22 + wave * .4}Q-5.2 -18 -5.5 -13.4`, null, .12, DEEP);
  }

  /**
   * The upper body that all foot soldiers share.
   * @param {"hat"|"cap"|"helm"} head What they wear. @param {number} lean How far they lean forward, in radians. @param {() => void} [before] Paints what is behind the body, in the body's own place.
   */
  torso(head, lean, before) {
    this.at(0, -5.2, lean, () => {
      this.g.translate(0, 5.2);
      before?.();
      // Skirt plates in the clan's color, each hanging on its laces.
      for (let i = 0; i < 4; i++) { const x = -2.9 + i * 1.5; this.shape(`M${x + .35} -6.5L${x + 1.6} -6.6L${x + 1.9 + i * .12} -3.5L${x + .1 - (i ? 0 : .3)} -3.4Z`, i & 1 ? CLAN : SHADE, .22); this.shape(`M${x + .2} -4.9L${x + 1.75} -5M${x + .15} -4.1L${x + 1.8} -4.2`, null, .12, DEEP); }
      this.shape("M-2.3 -10.5Q0 -11.2 2.1 -10.6Q3 -8.4 2.5 -6.1L-2.5 -5.9Q-2.9 -8.4 -2.3 -10.5Z", SHADE, .3);
      this.shape("M-.2 -10.8Q1.4 -10.9 2 -10.5Q2.8 -8.4 2.3 -6.2L.3 -6.1Q.9 -8.6 -.2 -10.8Z", CLAN, 0);
      this.shape("M-2.5 -9.2Q0 -8.7 2.55 -9.1M-2.65 -7.9Q0 -7.4 2.7 -7.8", null, .16, DEEP);
      this.shape("M-2.6 -6.6Q0 -6 2.6 -6.7", null, .75, BONE);                                       // the sash
      // Neck, face and what is on the head.
      this.shape("M-.8 -11.4L1 -11.4L1 -10.4L-.8 -10.4Z", SKIN, .2);
      this.shape("M-1.2 -13.4Q-1.5 -11.2 .2 -10.7Q1.5 -10.7 1.8 -11.8L2.25 -12.2L1.85 -12.7L1.75 -14L-1 -14Z", SKIN, .24);
      this.shape("M.8 -12.75L1.6 -12.85", null, .26); this.shape("M1 -11.35L1.6 -11.4", null, .16);
      if (head === "hat") { this.shape("M-3.7 -12.8Q-1.2 -15.6 .4 -16.9Q2.2 -15.4 4.3 -12.9Q.4 -14 -3.7 -12.8Z", LACQUER, .24); this.shape("M-1.8 -14.2Q.2 -15.8 .5 -16.4", null, .2, "#5d5247"); this.dot(1.2, -14.4, .5, GOLD, 0); }
      else if (head === "cap") { this.shape("M-1.9 -13.2Q-1.6 -16.2 .6 -16.2Q2.4 -15.8 2.3 -13.1Q.4 -13.9 -1.9 -13.2Z", LACQUER, .24); this.shape("M-1.8 -13.4Q.4 -14.1 2.2 -13.4", null, .62, BONE); this.shape("M-1.8 -13.3L-3.4 -12.2M-1.8 -13.5L-3.5 -13.2", null, .3, BONE); }
      else { this.shape("M-2.4 -11.4Q-3 -15.8 .3 -16.3Q3 -15.9 2.5 -13.2L1.5 -13.8Q-.4 -14.2 -1 -11.2Z", LACQUER, .24); this.shape("M-2.4 -12.4L-1.1 -12.6M-2.2 -11.8L-1 -11.9", null, .22, CLAN); this.shape("M.2 -15.9Q1.4 -18.6 3.4 -18.4Q2 -17.6 1.7 -15.6Z", GOLD, .16); }
    });
  }

  /** The guard over the near shoulder. @param {number} x Its middle. @param {number} y Its top. @param {number} [turn] Radians. */
  guard(x, y, turn = 0) { this.at(x, y, turn, () => { this.shape("M-1.5 0Q0 -.7 1.4 0L1.2 3.1L-1.4 3.1Z", CLAN, .24); this.shape("M-1.45 1.05L1.35 1.05M-1.42 2.1L1.28 2.1", null, .16, DEEP); }); }

  /** An arm with its hand. @param {number[]} from The shoulder. @param {number[]} to The hand. @param {number} [side] Which way the elbow points. @param {string} [color] The sleeve's pigment. */
  arm(from, to, side = 1, color = SHADE) {
    const elbow = joint(from, to, 2.6, 2.6, side);
    this.limb([from, elbow, to], color, 1.15);
    this.dot(...to, .62, SKIN, .2);
  }

  /**
   * One foot soldier.
   * @param {string} kind One of {@link KINDS}, but no rider. @param {string} pose One of {@link POSES}.
   */
  soldier(kind, pose) {
    const step = pose.startsWith("walk") ? Number(pose[4]) / 6 * Math.PI * 2 : null, blow = pose.startsWith("fight") ? Number(pose[5]) : null, head = kind === "spear" || kind === "gun" ? "hat" : kind === "bow" ? "cap" : "helm";
    if (pose === "lies") return this.fallen(kind);
    if (pose === "flies") return this.thrown(kind);
    const bob = step === null ? 0 : -Math.abs(Math.sin(step)) * .45, wave = step === null ? .3 : Math.sin(step);
    if (pose === "kneels") this.legs([[-3.2, 0], [2.2, 0]], -3.4);
    else if (step !== null) this.legs([[-3 * Math.cos(step), -Math.max(0, Math.sin(step)) * 1.7], [3 * Math.cos(step) + .3, -Math.max(0, -Math.sin(step)) * 1.7]], -5.3 + bob);
    else if (blow !== null) this.legs([[-3.6 + blow * .2, 0], [[2.2, 3.4, 4.2, 3][blow], blow === 1 ? -.8 : 0]], -5);
    else this.legs(pose === "stand" ? [[-1.3, 0], [1.4, 0]] : [[-2.8, 0], [2.6, 0]]);
    this.at(0, bob + (pose === "kneels" ? 1.9 : 0), 0, () => {
      const lean = blow !== null ? [-.10, .16, .26, .08][blow] : step !== null ? .10 : 0, flag = () => { if (kind !== "sword") this.flag(wave); };
      if (kind === "spear") {
        if (blow === null) { this.torso(head, lean, flag); this.arm([-.8, -9.6], [3.2, -8.6], -1); this.spear([3.6, 0], [4.1, -27]); this.arm([.3, -9.6], [3.9, -6.6], 1); }
        else {
          const [back, up] = [[-6.5, 1.0], [-2.5, .2], [1.5, -.2], [-4, .6]][blow];
          this.torso(head, lean, flag); this.arm([-.6, -9.4], [back + 4.6, -7.6 - up], 1); this.spear([back - 3, -6.6 - up], [back + 21, -10.2 - up * .4]); this.arm([.6, -9.4], [back + 8.2, -8.4 - up], 1);
        }
        this.guard(-.2, -10.9 + lean * 2, lean);
      } else if (kind === "sword") {
        const grip = blow === null ? [2.6, -7.4] : [[-.4, -14.2], [3.8, -12.2], [5, -6.4], [3, -7.4]][blow], way = blow === null ? -1.05 : [-2.5, -.9, .5, .1][blow];
        this.shape("M-1 -6.6L-7.6 -3.6", null, .95); this.shape("M-1 -6.6L-7.6 -3.6", null, .55, "#6b1f12");   // the sheath
        if (blow !== null) this.arm([-.8, -9.6], [grip[0] - .5, grip[1] + .5], 1);
        if (blow === 0) this.blade(grip, way, 10.5);
        this.torso(head, lean);
        if (blow !== 0) this.blade(grip, way, 10.5);
        this.arm([.3, -9.6], grip, 1);
        this.guard(-.3, -10.9 + lean * 2, lean);
      } else if (kind === "bow") {
        const shooting = pose === "aim" || pose === "shot" || blow !== null, drawn = pose === "aim";
        this.torso(head, lean, () => { flag(); this.shape("M-3.6 -11.6L-1.6 -6.4L-2.8 -5.9L-4.8 -11.1Z", "#6b1f12", .24); for (let i = 0; i < 4; i++) this.shape(`M${-4.6 + i * .4} -11.2l-.7 -2.2`, null, .3, BONE); });
        if (shooting) this.at(.6, -9.8, -.42, () => {
          this.arm([-.3, .6], [5.6, 0], 1);
          this.shape(`M5.4 -9.6Q${drawn ? 8.4 : 7.6} -5 5.9 0Q${drawn ? 7.6 : 7.2} 3.6 5.2 6.8`, null, .85); this.shape(`M5.4 -9.6Q${drawn ? 8.4 : 7.6} -5 5.9 0Q${drawn ? 7.6 : 7.2} 3.6 5.2 6.8`, null, .5, "#7a2a18");
          this.shape(drawn ? "M5.4 -9.6L-1.8 0L5.2 6.8" : "M5.4 -9.6L4.7 0L5.2 6.8", null, .12, BONE);
          if (drawn) { this.shape("M-1.8 0L8.6 0", null, .26); this.shape("M8.4 -.5L10 0L8.4 .5Z", STEEL, .14); }
          this.arm([-1.3, .6], [drawn ? -1.6 : -4, drawn ? 0 : -.6], -1);
        });
        else { this.shape("M4.4 -1.4Q8.2 -8 5 -12Q6 -17 3.4 -20.6", null, .85); this.shape("M4.4 -1.4Q8.2 -8 5 -12Q6 -17 3.4 -20.6", null, .5, "#7a2a18"); this.shape("M4.4 -1.4L3.4 -20.6", null, .12, BONE); this.arm([.3, -9.6], [5.6, -8.4], 1); }
        this.guard(-.4, -10.9, lean);
      } else {
        const aims = pose === "aim" || pose === "shot" || blow !== null;
        this.torso(head, lean, flag);
        if (aims) {
          this.arm([-.6, -9.6], [6.2, -10.2], 1);
          this.shape("M-1.2 -9.4L1.8 -10.7L14.2 -11.2L14.2 -10.5L3 -9.7L-.6 -8.2Z", "#54301a", .24); this.shape("M3 -10.9L14.6 -11.35", null, .5, "#3b3d42");
          this.arm([.4, -9.5], [2.4, -9.6], 1);
          if (pose === "shot") { this.shape("M14.8 -11.1L20.5 -13.2L18 -11.2L22.4 -10.6L18.2 -10.2L20 -8.4Z", "#ffd769", 0); this.shape("M14.8 -11.1L18.6 -12.1L17 -10.9L19 -10.6L17 -10.3Z", "#fff7dc", 0); }
        } else { this.shape("M-3.6 -13.8L5.4 -7L4.6 -6L-4.2 -13Z", "#54301a", .24); this.shape("M-6.6 -16.2L1.6 -9.9", null, .5, "#3b3d42"); this.arm([.3, -9.6], [3.6, -7.4], 1); }
        this.guard(-.4, -10.9, lean);
      }
    });
  }

  /** @param {number[]} from Its lower end. @param {number[]} to Where the blade ends. */
  spear(from, to) {
    const a = Math.atan2(to[1] - from[1], to[0] - from[0]), long = Math.hypot(to[1] - from[1], to[0] - from[0]);
    this.at(...from, a, () => { this.limb([[0, 0], [long - 3.4, 0]], "#6e2016", .34, .12); this.shape(`M${long - 3.6} -.45L${long} 0L${long - 3.6} .45L${long - 4} 0Z`, STEEL, .14); this.shape(`M${long - 4.6} -.3L${long - 4.6} .3`, null, .5, GOLD); });
  }

  /** @param {number[]} grip Where the hands are. @param {number} way Radians: which way the blade points. @param {number} long How long it is. */
  blade(grip, way, long) {
    this.at(...grip, way, () => {
      this.shape(`M0 -.42Q${long * .55} -1.3 ${long} -.35Q${long * .6} -.1 0 .42Z`, STEEL, .2);
      this.shape(`M.6 .12Q${long * .55} -.55 ${long * .94} -.42`, null, .14, "#8fa0a8");
      this.shape("M-2.6 .1L.1 0", null, .85); this.shape("M-2.6 .1L.1 0", null, .5, "#7a1f16"); this.shape("M.1 -.8L.1 .8", null, .4, GOLD);
    });
  }

  /** Somebody who lies there. @param {string} kind What they were. */
  fallen(kind) {
    if (kind === "rider") return this.at(0, 0, 0, () => { this.shape("M-11 -1Q-10 -5.4 -4 -5.4Q3 -6 6.6 -4L11.8 -3.6Q13.6 -2 12.4 -.4L7 -.6Q2 .6 -8 .4Z", "#4a2b1a", .3); this.shape("M6.6 -4L10.4 -5L11.4 -3.7L7.4 -2.4Z", LACQUER, .16); for (const x of [-7, -3, 2, 5]) this.limb([[x, -.8], [x + 2.4, 1]], "#3b2417", .95, .2); this.shape("M-3.4 -5.6L2.6 -5.8L2.4 -3L-3 -2.8Z", RED, .2); });
    if (kind !== "sword") this.shape("M-7.6 .6L10.4 -2.6", null, .5, WOOD);
    this.limb([[2.4, -1], [5, -.2], [7.6, .5]], INDIGO, 1.5); this.limb([[2.4, -1.9], [5.4, -2.4], [7.8, -1.2]], INDIGO, 1.5);
    this.shape("M-3.2 -3Q0 -3.8 2.8 -3L3.2 .2Q0 .8 -3.2 .4Z", SHADE, .28); this.shape("M-3 -2.6Q0 -3.5 2.7 -2.8L2.9 -1.4Q0 -1.9 -3 -1.2Z", CLAN, 0); this.shape("M-1.2 -3.4L-1 .5M1 -3.3L1.2 .4", null, .14, DEEP);
    this.limb([[-2, -.4], [-3.6, 1.2], [-6, 1.4]], SHADE, 1.1);
    this.dot(-4.7, -1.2, 1.65, SKIN, .24); this.shape("M-9.4 .9Q-8.2 -2.9 -6.2 -3Q-6.2 -.6 -5.6 1.2Z", LACQUER, .22);
  }

  /** Somebody in the air, arms and legs everywhere. @param {string} kind What they are. */
  thrown(kind) {
    if (kind === "rider") return this.at(0, -1, 0, () => { this.horse(1.2); });
    this.limb([[-.6, -4.6], [-3.6, -3], [-3.2, -.2]], "#23243a", 1.6); this.limb([[.8, -4.8], [4, -4.6], [6.6, -2.8]], INDIGO, 1.6);
    this.arm([-1.4, -9.8], [-6, -11.4], 1); this.torso(kind === "bow" ? "cap" : "none", -.35); this.arm([1.4, -9.6], [6.2, -12.4], -1); this.guard(-.2, -10.9, -.3);
    this.at(5.4, -17.4, .8, () => this.shape("M-3.6 0Q-1 -3 .4 -4Q2.2 -2.6 4.2 0Q.4 -1.2 -3.6 0Z", LACQUER, .24));
  }

  // ------------------------------------------------------------------------------------------------ riders

  /**
   * A horse at a gallop.
   * @param {number} t Radians: where it is in its leap. @param {boolean} [rears] Whether it stands on its hind legs.
   */
  horse(t, rears = false) {
    const legs = [[-5.2, 0], [-4.2, .5], [4.6, Math.PI * .95], [5.4, Math.PI * 1.25]], up = rears ? 0 : -1.1 * Math.max(0, Math.sin(t + 2.2));
    this.at(-4, -5, rears ? -.55 : up * .02, () => {
      this.g.translate(4, 5 + up);
      const s = Math.sin(t);
      this.shape(`M-7 -10.4Q-10.6 -11 ${-12.6} ${-7.4 + s * .8}Q${-13.6} ${-4.6 + s} -12.2 -2.6Q-11 -6 -7.4 -7Z`, LACQUER, .24);   // tail
      for (const [i, [x, late]] of legs.entries()) {
        const a = rears && i > 1 ? -1 - .3 * i : Math.sin(t + late), foot = rears ? (i > 1 ? [x + 3.4, -5 - (i - 2) * 1.6] : [x - .8 + i * 1.2, -.4]) : [x + a * 4.6, -.5 - Math.max(0, Math.cos(t + late)) * 2.8], knee = joint([x, -7], foot, 3.7, 3.7, i > 1 ? -1 : 1);
        this.limb([[x, -7.4], knee], i & 1 ? "#5a3520" : "#40251a", 1.9); this.limb([knee, foot], i & 1 ? "#4a2b1a" : "#352015", 1.05); this.shape(`M${foot[0] - .6} ${foot[1]}l1.7 0l-.2 .7l-1.5 0Z`, LACQUER, .16);
      }
      this.shape("M-7.8 -8.4Q-8 -11.8 -3 -11.6Q2 -12 5.4 -12.2Q8 -13.4 9.8 -16.8L11.4 -18.4L11.8 -17L15.8 -13.8Q16 -12.4 14.6 -12L11.6 -12.9Q10 -9 7.4 -7.2Q3 -5 -2 -5.4Q-7.2 -5 -7.8 -8.4Z", "#5a3520", .3);
      this.shape("M-6.8 -9.8Q-4 -11 2 -10.8Q6 -11 8.6 -13.4", null, .5, "#7d5231");
      this.shape("M5.2 -12.4Q7.4 -14.4 9.2 -17.6L10.8 -18.2L10.4 -16.2Q8.8 -12.8 6.4 -11.4Z", LACQUER, .16);   // mane
      this.dot(12.6, -14.8, .28, INK, 0); this.shape("M10.6 -14.8L14.4 -12.6M11 -16.4L12.6 -12.6M11 -14L4 -12.4", null, .3, RED);
      this.shape("M-4.2 -12Q0 -12.8 4.4 -12.2L4.2 -8.4Q0 -7.8 -4 -8.2Z", RED, .24); this.shape("M-4 -9.2Q0 -8.8 4.2 -9.4", null, .5, GOLD);
      this.shape("M-7.4 -7.8L-4 -8.6M4.2 -9L8 -9.4", null, .5, RED); for (const x of [-6.6, -5.2, 5.6, 7]) this.shape(`M${x} ${x > 0 ? -9 : -8}l0 1.5`, null, .45, RED);
    });
  }

  /** A rider on a horse. @param {string} pose One of {@link POSES}. */
  rider(pose) {
    if (pose === "lies") return this.fallen("rider");
    if (pose === "flies") return this.thrown("rider");
    const step = pose.startsWith("walk") ? Number(pose[4]) / 6 * Math.PI * 2 : 0, blow = pose.startsWith("fight") ? Number(pose[5]) : null, rears = blow === 1, up = rears ? -2.6 : pose.startsWith("walk") ? -1.1 * Math.max(0, Math.sin(step + 2.2)) : 0;
    this.horse(pose === "stand" ? 1.35 : blow === null ? step : 1 + blow * .8, rears);
    this.at(rears ? -2.2 : 0, up, rears ? -.3 : .05, () => {
      // The arrow catcher: a cloth over a cage, blown up by the ride.
      this.shape(`M-1.6 -13.4Q-3.4 -12.4 -7.6 -13Q-11.4 -15 ${-11 + Math.sin(step) * .5} -19Q-9.4 -24 -4.4 -23.6Q-1.4 -22.4 -1.2 -18Z`, CLAN, .32); this.shape("M-2.4 -21.8Q-6 -17 -4.4 -12.9M-5.6 -23.4Q-9.4 -18 -7.6 -13.2M-1.6 -17.6Q-6 -20.4 -10.4 -20.6", null, .18, DEEP); this.dot(-6.6, -18.4, 1.5, BONE, 0);
      this.limb([[.4, -11.6], [2.8, -9], [2, -5.8]], INDIGO, 1.7); this.shape("M1.2 -5.4L3.6 -5.6", null, .8, LACQUER);
      this.at(.2, -6.2, .08, () => this.torso("helm", 0));
      const grip = blow === null ? [4.4, -15.6] : [[-.4, -17.4], [3.4, -18], [6.2, -14.6], [3.6, -15]][blow], way = blow === null ? -1.1 : [-.5, -.25, .12, -.2][blow];
      this.at(...grip, way, () => { this.limb([[-8.5, 0], [11, 0]], "#6e2016", .4, .13); this.shape("M10.8 -.6L15.6 0L10.8 .6L10.2 0Z", STEEL, .16); this.shape("M10 -.5L10 .5", null, .55, GOLD); });
      this.arm([.5, -15.8], grip, 1); this.guard(-.1, -17.2, .05);
    });
  }

  // ------------------------------------------------------------------------------------------------ things

  /** The clan's tall banner. @param {number} crest Which of the four crests it carries. */
  banner(crest) {
    this.limb([[0, 0], [0, -60]], "#3a2114", .7, .2); this.limb([[-.6, -57.8], [11.8, -57.4]], "#3a2114", .35, .16);
    this.shape("M.7 -57.2L11.2 -57Q10.6 -47 11.1 -38Q11.5 -30 10.8 -21.8Q7.4 -20.2 5.8 -21.8Q3 -23.2 .7 -21.4Z", CLAN, .4);
    this.shape("M.8 -28.4Q5.6 -29.6 11 -28.2L10.9 -24.6Q5.8 -26 .8 -24.8Z", SHADE, 0); this.shape("M3.2 -56.8Q2.8 -40 3.4 -22.4M8.4 -56.8Q8.9 -40 8.2 -21.4", null, .16, DEEP);
    const p = 5.9;
    if (crest === 0) for (const [x, y] of [[p, -50.6], [p - 2.3, -46.6], [p + 2.3, -46.6]]) this.dot(x, y, 2, BONE, .22);
    else if (crest === 1) for (const y of [-51, -46.6, -42.2]) this.shape(`M1.6 ${y}Q6 ${y - .7} 10.4 ${y}`, null, 1.9, BONE);
    else if (crest === 2) { this.dot(p, -47, 3.9, BONE, .24); this.dot(p, -47, 2.4, CLAN, .2); for (let i = 0; i < 6; i++) this.dot(p + Math.cos(i * 1.047) * 3.1, -47 + Math.sin(i * 1.047) * 3.1, .55, CLAN, 0); }
    else { this.shape(`M${p} -52.4L${p + 4} -45L${p - 4} -45Z`, BONE, .24); this.shape(`M${p} -40.4L${p + 4} -47.6L${p - 4} -47.6Z`, BONE, .24); }
    this.dot(0, -60.4, 1.1, GOLD, .22);
  }

  /**
   * A pine of flat clouds of needles, as the painters of these screens drew it.
   * @param {number[][]} trunk The trunk's way. @param {number[][]} pads Each cloud's middle, half its width and its height. @param {boolean} snow Whether snow lies on it.
   */
  pine(trunk, pads, snow) {
    this.ink(trunk, 3.4, INK, .5); this.ink(trunk, 2.5, "#6a3e22", .5);
    for (const [x, y, w, h] of pads) {
      this.shape(`M${x - w} ${y}Q${x - w * 1.02} ${y - h * 1.2} ${x - w * .42} ${y - h * 1.15}Q${x - w * .1} ${y - h * 2} ${x + w * .36} ${y - h * 1.2}Q${x + w} ${y - h * 1.3} ${x + w} ${y}Q${x + w * .5} ${y + h * .55} ${x} ${y + h * .2}Q${x - w * .5} ${y + h * .55} ${x - w} ${y}Z`, "#25432a", .34);
      this.shape(`M${x - w * .84} ${y - h * .5}Q${x - w * .4} ${y - h * 1.2} ${x - w * .1} ${y - h * .72}Q${x + w * .2} ${y - h * 1.6} ${x + w * .8} ${y - h * .55}`, null, .55, "#5d8048");
      for (let i = -5; i <= 5; i++) this.shape(`M${x + i * w * .16} ${y + h * .12}l${i * .1} ${-h * (.45 + .2 * (i & 1))}`, null, .16, "#10200f");
      if (snow) this.shape(`M${x - w * .95} ${y - h * .5}Q${x - w * .9} ${y - h * 1.35} ${x - w * .42} ${y - h * 1.35}Q${x - w * .1} ${y - h * 2.2} ${x + w * .36} ${y - h * 1.4}Q${x + w * .92} ${y - h * 1.5} ${x + w * .95} ${y - h * .5}Q${x + w * .5} ${y - h * 1.05} ${x + w * .1} ${y - h * .85}Q${x - w * .4} ${y - h * .6} ${x - w * .95} ${y - h * .5}Z`, "#f3f1ea", .22);
    }
  }

  /** A tree with leaves or blossoms in the season's color. @param {number} seed Which shape. */
  tree(seed) {
    const roll = dice(seed), tips = [];
    for (const [a, b, c, w] of [[[0, 0], [1.2, -8], [-1.4, -14], 3], [[.4, -6], [4.4, -10], [8, -16], 1.7], [[-.4, -9], [-5, -13], [-8.4, -17], 1.6], [[-.8, -12], [1.6, -18], [2.4, -23], 1.5]]) { this.ink([a, b, c], w + .7, INK, .25); this.ink([a, b, c], w, "#4c2c1c", .25); tips.push(c, b); }
    for (const [pass, color, many] of [[0, DEEP, 130], [1, SHADE, 200], [2, CLAN, 230], [3, "#ffd0ff", 26]]) for (let i = 0; i < many; i++) {
      const [x, y] = tips[Math.floor(roll() * tips.length)], a = roll() * 6.283, r = Math.sqrt(roll()), size = .55 + roll() * .55;
      this.g.fillStyle = color; this.g.beginPath(); this.g.ellipse(x + Math.cos(a) * r * 6.4 + pass * .25, y - 1.6 + Math.sin(a) * r * 4.2 - pass * .35, size * 1.25, size * .8, a, 0, 7); this.g.fill();
    }
  }

  /** A thicket of bamboo. */
  bamboo() {
    const roll = dice(3);
    for (let i = 0; i < 9; i++) {
      const x = -9 + i * 2.3, top = -26 - roll() * 9, lean = (roll() - .4) * 5;
      this.ink([[x, 0], [x + lean * .35, top * .55], [x + lean, top]], 1.1, INK, .4); this.ink([[x, 0], [x + lean * .35, top * .55], [x + lean, top]], .75, i & 1 ? "#6f8a45" : "#516d38", .4);
      for (let k = 0; k < 16; k++) { const t = .35 + roll() * .65, lx = x + lean * t * t, ly = top * t, a = roll() < .5 ? .5 : 2.6; this.ink([[lx, ly], [lx + Math.cos(a) * 2, ly + 1.1], [lx + Math.cos(a) * 3.8, ly + 2.8]], .65, k % 3 ? "#3f5c30" : "#7d9a52"); }
    }
  }

  /** Rocks at the shore. */
  rock() {
    this.shape("M-11 1Q-10 -5 -6 -7L-2 -10.6L2 -8L6 -8.8Q10 -5 11 1Z", "#6f6d66", .4); this.shape("M-6 -7L-3.6 -2L-4.6 1M-2 -10.6L0 -4L-.6 1M6 -8.8L4.4 -3L6 1", null, .3); this.shape("M-5.4 -6.8L-2.2 -9.8L-.6 -5.6L-3.4 -2.8Z", "#97938a", 0); this.shape("M2.4 -7.8L5.6 -8.2L4.2 -3.4L1.6 -4.4Z", "#8b877d", 0);
    this.shape("M-9.6 -2Q-8 -4.6 -5.6 -4.4", null, .7, "#5c7040");
  }

  /** A farm house. @param {boolean} long Whether it is a long one with a tiled roof; otherwise it is thatched. */
  house(long) {
    const w = long ? 17 : 11;
    this.shape(`M${-w} 0L${-w} -8L${w} -8L${w} 0Z`, "#d9c8a4", .36); this.shape(`M${-w} -2.4L${w} -2.4L${w} 0L${-w} 0Z`, "#4a3020", .2);
    for (let many = Math.floor((w - 2) / 5.4), x = -many * 5.4 - 1.7; x < many * 5.4; x += 5.4) { this.shape(`M${x} -7L${x + 3.4} -7L${x + 3.4} -2.6L${x} -2.6Z`, "#f0e7d2", .24); this.shape(`M${x + 1.15} -7L${x + 1.15} -2.6M${x + 2.3} -7L${x + 2.3} -2.6M${x} -4.8L${x + 3.4} -4.8`, null, .16); }
    const e = w + 4, h = long ? 8 : 12;
    const roof = `M${-e} -7Q${-w * .9} -9 ${-w * .6} ${-8 - h}L${w * .6} ${-8 - h}Q${w * .9} -9 ${e} -7Q0 -5.8 ${-e} -7Z`;
    this.shape(roof, long ? "#454d54" : "#8a6a3c", 0);
    this.inside(roof, () => { for (let u = -e; u <= e; u += long ? 1.9 : 1.1) this.shape(`M${u} -6L${u * .56} ${-8 - h}`, null, long ? .22 : .16, long ? "#272d32" : "#5d4524"); });
    this.shape(roof, null, .4);
    this.shape(`M${-w * .64} ${-8.2 - h}L${w * .64} ${-8.2 - h}`, null, long ? 1.3 : 2, long ? "#272d32" : "#5d4524");
  }

  /**
   * A roof of dark tiles with a golden edge.
   * @param {number} e Half its width below. @param {number} h Half its width above. @param {number} top Where the wall under it ends. @param {number} pitch How high it is.
   */
  roof(e, h, top, pitch) {
    const path = `M${-e} ${top + .4}Q${-e * .74} ${top - 1.2} ${-h} ${top - pitch}L${h} ${top - pitch}Q${e * .74} ${top - 1.2} ${e} ${top + .4}Q0 ${top + 2.6} ${-e} ${top + .4}Z`;
    this.shape(path, "#4b555d", 0);
    this.inside(path, () => { for (let u = -e; u <= e; u += 1.5) this.shape(`M${u} ${top + 2}L${u * h / e * 1.06} ${top - pitch}`, null, .2, "#262c31"); });
    this.shape(path, null, .46);
    this.shape(`M${-e} ${top + .5}Q0 ${top + 2.8} ${e} ${top + .5}`, null, .8, GOLD);
  }

  /** A row of stones without mortar. @param {() => number} roll Chance. @param {number} from Where it begins. @param {number} to Where it ends. @param {number} y Its lower edge. @param {number} [large] How large the stones are. */
  stones(roll, from, to, y, large = 1) { for (let u = from; u < to; u += (3 + roll() * 1.7) * large) this.shape(`M${u} ${y}l${(3 + roll()) * large} ${-.3 + roll() * .6}l-.2 ${-2.3 * large}l${-3.1 * large} .1Z`, ["#9a9482", "#7a7568", "#a39c86", "#6b665a"][roll() * 4 | 0], .2); }

  /** A stretch of a castle's wall, 40 units long. The next one fits to it without a seam. */
  wall() {
    const roll = dice(4);
    this.shape("M-21 1L-21 -9L21 -9L21 1Z", "#8d8778", 0);
    for (let v = 0; v < 4; v++) this.stones(roll, -22 + (v & 1) * 1.7, 20, 1 - v * 2.4);
    this.shape("M-21 -9L21 -9L21 -16L-21 -16Z", "#ece4d0", 0); this.shape("M-21 -9.6L21 -9.6", null, 1.5, "#2a2321"); this.shape("M-21 -15.4L21 -15.4", null, .9, "#b9ae93");
    // Holes for bows and guns: a triangle, a square, a circle.
    for (const [i, x] of [-16, -8, 0, 8, 16].entries()) this.shape(i % 3 === 0 ? `M${x} -14l1.3 2.4h-2.6Z` : i % 3 === 1 ? `M${x - .9} -13.8h1.8v2.2h-1.8Z` : `M${x - 1.1} -12.7a1.1 1.1 0 1 0 2.2 0a1.1 1.1 0 1 0 -2.2 0`, "#2a2321", .14);
    this.shape("M-21 -14.8L21 -14.8L21 -18.8L-21 -18.8Z", "#4b555d", 0); for (let u = -20.25; u < 21; u += 1.5) this.shape(`M${u} -14.8L${u} -18.8`, null, .22, "#262c31");
    this.shape("M-21 -14.7L21 -14.7", null, .6, GOLD); this.shape("M-21 -18.9L21 -18.9", null, 1.1, "#262c31"); this.shape("M-21 1L21 1", null, .5);
  }

  /** The gate of a castle: a door with iron on it between two walls of stone, and a hall above. */
  gate() {
    const roll = dice(8);
    const base = "M-21 1L-20 -14L20 -14L21 1Z";
    this.shape(base, "#8d8778", 0);
    this.inside(base, () => { for (let v = 0; v < 7; v++) for (const side of [-22, 9]) this.stones(roll, side + (v & 1), side + 13, 1 - v * 2.3); });
    this.shape(base, null, .4);
    this.shape("M-9.4 1L-9.4 -13L9.4 -13L9.4 1Z", "#3a2114", .4);
    for (let x = -8; x < 9; x += 2.1) this.shape(`M${x} .8L${x} -12`, null, .2, "#1d120d"); for (const y of [-3, -7, -11]) { this.shape(`M-9.2 ${y}L9.2 ${y}`, null, .9, "#23201f"); for (let x = -8; x < 9; x += 2.1) this.dot(x, y, .38, "#a9adb0", 0); }
    this.shape("M0 .9L0 -12.8", null, .5); this.limb([[-11, -13.4], [11, -13.4]], "#5b3417", 1.7, .3);
    this.shape("M-19 -14L-19 -21L19 -21L19 -14Z", "#ece4d0", .4); this.shape("M-19 -14.9L19 -14.9", null, 1.6, "#2a2321");
    for (let x = -15; x <= 15; x += 5) { this.shape(`M${x - 1.4} -19.8h2.8v3h-2.8Z`, "#2a2321", .16); this.shape(`M${x - .5} -19.8v3M${x + .5} -19.8v3`, null, .18, "#8d8778"); }
    this.roof(24.6, 15.6, -21, 7); this.shape("M-17 -28.4L17 -28.4", null, 1.4, "#262c31");
    for (const side of [-1, 1]) this.shape(`M${side * 16} -28.4Q${side * 18.4} -29.6 ${side * 17.2} -33Q${side * 16} -31.4 ${side * 14.8} -31Q${side * 15.4} -29.4 ${side * 16} -28.4Z`, GOLD, .24);
  }

  /** A ladder at a wall, and two who climb it. */
  ladder() {
    this.limb([[-7, 0], [4, -28]], "#6a4526", .7, .18); this.limb([[-3.6, .4], [7.2, -27.4]], "#6a4526", .7, .18);
    for (let i = 1; i < 12; i++) this.shape(`M${-7 + i * .9} ${-i * 2.3}L${-3.7 + i * .9} ${.3 - i * 2.3}`, null, .5, "#4a2f19");
    this.at(-2.6, -5, -.12, () => this.soldier("sword", "walk2"), .8); this.at(2.8, -17, -.12, () => this.soldier("sword", "fight0"), .8);
  }

  /** A basket of iron with a fire in it, as it burns in a camp at night. */
  fire() {
    for (const x of [-4.4, 0, 4.4]) this.limb([[x, x ? 0 : .7], [x * -.18, -10]], "#2a2321", .5, .14);
    this.at(0, -10.6, 0, () => this.flame(1), .55); this.shape("M-3.6 -13Q0 -11.6 3.6 -13L2.4 -8.6Q0 -7.8 -2.4 -8.6Z", null, .55, "#2a2321"); this.shape("M-3 -10.9Q0 -9.8 3 -10.9M-1.2 -12.4L-.8 -8.3M1.2 -12.4L.8 -8.3", null, .4, "#2a2321");
  }

  /** A castle of several storeys. @param {number} storeys How many. */
  castle(storeys) {
    const roll = dice(9), base = "M-33 3Q-27 -7 -25 -19L25 -19Q27 -7 33 3Z";
    this.shape(base, "#8d8778", 0);
    this.inside(base, () => { for (let v = 0; v < 8; v++) this.stones(roll, -34 + (v & 1) * 2, 33, 3 - v * 2.95, 1.22); });
    this.shape(base, null, .5);
    let y = -19, half = 21.5;
    for (let s = 0; s < storeys; s++) {
      const high = 10.6 - s * .5, roof = 6 - s * .5, top = y - high, e = half + roof, pitch = 6.6;
      this.shape(`M${-half} ${y}L${half} ${y}L${half - .8} ${top}L${1 - half} ${top}Z`, "#ece4d0", .4); this.shape(`M${-half} ${y - 1.5}L${half} ${y - 1.5}`, null, 2.4, "#2a2321");
      for (let many = Math.floor((half - 3) / 1.85), u = -many * 1.85; u <= many * 1.85 + .1; u += 3.7) { this.shape(`M${u - 1} ${y - high * .78}h2v3.6h-2Z`, "#2a2321", .16); this.shape(`M${u - .3} ${y - high * .78}v3.6M${u + .4} ${y - high * .78}v3.6`, null, .16, "#8d8778"); }
      this.roof(e, half * .72, top, pitch);
      if (s % 2 === 0) { this.shape(`M-6.5 ${top + .4}L0 ${top - 7.4}L6.5 ${top + .4}Q0 ${top + 1.6} -6.5 ${top + .4}Z`, "#ece4d0", .4); this.shape(`M-8 ${top + 1.1}Q-3 ${top - 2.6} 0 ${top - 8.4}Q3 ${top - 2.6} 8 ${top + 1.1}`, null, 1.5, "#39424a"); this.dot(0, top - 2.4, 1, GOLD, .2); }
      y = top - pitch + .8; half *= .74;
    }
    this.shape(`M${-half * 1.2} ${y - .8}L${half * 1.2} ${y - .8}`, null, 1.8, "#262c31");
    for (const side of [-1, 1]) this.shape(`M${side * half} ${y - 1}Q${side * (half + 3.4)} ${y - 2.8} ${side * (half + 1.8)} ${y - 8}Q${side * half} ${y - 5.4} ${side * (half - 1.6)} ${y - 4.8}Q${side * (half - .8)} ${y - 2.4} ${side * half} ${y - 1}Z`, GOLD, .28);
  }

  /** The general's curtain around a camp. */
  curtain() {
    for (let i = -20; i < 20; i += 4) this.shape(`M${i} -11.4Q${i + 2} -10.4 ${i + 4} -11.4L${i + 4} -1.2Q${i + 2} -.2 ${i} -1.2Z`, (i & 7) === 0 ? BONE : CLAN, .26);
    for (const i of [-20, -7, 7, 20]) this.limb([[i, .4], [i, -13.4]], "#3a2114", .5, .16);
    for (const x of [-10, 2, 14]) { this.dot(x, -6.2, 2.4, BONE, .22); this.dot(x, -6.2, 1.2, CLAN, 0); }
  }

  /** A gate of a shrine. */
  torii() {
    for (const x of [-9, 9]) { this.limb([[x * 1.08, -1], [x, -19]], "#c2391f", 1.7, .3); this.shape(`M${x * 1.08 - 1.4} .2h2.8v-1.6h-2.8Z`, "#2a2321", .2); }
    this.limb([[-11, -15], [11, -15]], "#c2391f", 1.2, .28); this.shape("M-14.6 -21.6Q0 -18.8 14.6 -21.6L13.8 -18.6Q0 -16.8 -13.8 -18.6Z", "#c2391f", .34); this.shape("M-15.2 -22.6Q0 -19.6 15.2 -22.6L14.6 -21.2Q0 -18.4 -14.6 -21.2Z", "#2a2321", .2); this.limb([[0, -15], [0, -18]], "#c2391f", 1, .24);
  }

  /** A bridge that leads up the paper to the other shore. It is painted from its far end downwards: whoever walks on it stands before that end, and is painted after it. */
  bridge() {
    /** How far a plank has moved up because the bridge is arched. @param {number} t How far across, 0 to 1. @returns {number[]} Where its middle is. */
    const at = (t) => [6 * (t - .5), 78 * (1 - t) - 9 * Math.sin(t * Math.PI)];
    for (const t of [.16, .38, .62, .84]) { const [x, y] = at(t); for (const side of [-8, 8]) this.limb([[x + side, y], [x + side, y + 8]], "#7c2817", 1.2, .2); }
    for (let i = 0; i <= 40; i++) { const [x, y] = at(i / 40); this.shape(`M${x - 9} ${y - 1.1}h18v2.1h-18Z`, i & 1 ? "#8f5a36" : "#a46b42", .16); }
    for (const side of [-9.4, 9.4]) {
      for (let i = 0; i <= 10; i++) { const [x, y] = at(i / 10); this.limb([[x + side, y + .6], [x + side, y - 5]], "#c2391f", 1, .2); }
      for (const up of [-2.6, -5]) this.limb(Array.from({ length: 21 }, (_, i) => { const [x, y] = at(i / 20); return [x + side, y + up]; }), "#c2391f", up < -4 ? 1.3 : .7, .22);
      for (const t of [0, .5, 1]) { const [x, y] = at(t); this.dot(x + side, y - 6.4, 1.2, GOLD, .2); }
    }
  }

  /** The great drum on its stand. */
  drum() { this.limb([[-5, 0], [4, -9]], WOOD, 1); this.limb([[5, 0], [-4, -9]], WOOD, 1); this.dot(0, -9, 6.2, "#7a2015", .4); this.dot(0, -9, 5, BONE, .3); for (let i = 0; i < 3; i++) this.at(0, -9, i * 2.094, () => this.shape("M0 0Q3.4 -.6 3 -3.4Q1.2 -4.2 0 -2.2Q-.6 -1 0 0Z", INK, 0)); }

  /** A round tent. */
  tent() { this.shape("M-13 0L-11 -9L11 -9L13 0Q0 2 -13 0Z", BONE, .36); this.shape("M-15 -8L0 -19L15 -8Q0 -6 -15 -8Z", CLAN, .36); for (const x of [-9, -3, 3, 9]) this.shape(`M${x * .2} -18L${x * 1.3} -7.4`, null, .2, DEEP); this.dot(0, -19.6, 1.2, GOLD, .22); this.shape("M-3 .8L-1.6 -7.6L1.6 -7.6L3 .8Z", "#3a2114", .24); }

  /** A cloud of smoke, with the ink of a painted wave. @param {number} seed Which shape. @param {boolean} dark Whether it comes from a fire; the smoke of guns is white. */
  puff(seed, dark) {
    const roll = dice(seed), [edge, inside, ink] = dark ? ["#2c2523", "#5d534e", "#3a312e"] : ["#8d857a", "#efe9dc", "#a59c8f"], balls = Array.from({ length: 9 }, (_, i) => [(i - 4) * 2.1 + roll() * 1.4, -4.6 - roll() * 4 + Math.abs(i - 4) * .8, 2.4 + roll() * 2.4]);
    for (const [x, y, r] of balls) this.dot(x, y, r + .3, edge, 0);
    for (const [x, y, r] of balls) this.dot(x, y, r, inside, 0);
    for (const [x, y, r] of balls) this.shape(`M${x - r * .55} ${y + r * .1}A${r * .55} ${r * .55} 0 1 1 ${x + r * .3} ${y + r * .42}`, null, .24, ink);
  }

  /** A flame as the old scrolls paint hell. @param {number} seed Which shape. */
  flame(seed) {
    this.g.save();
    if (!seed) this.g.scale(-1.08, .9);
    this.shape("M-6 0Q-9 -7 -4 -11Q-5 -15 -2 -19Q0 -15 2 -14Q3 -20 6 -24Q6 -16 7 -12Q10 -7 6 0Q0 2 -6 0Z", "#d8411c", .34, "#7a1a0c"); this.shape("M-4 0Q-6 -5 -2 -8Q-2 -11 -1 -13Q1 -10 2 -9Q3 -13 4 -16Q4 -10 5 -7Q6 -3 4 0Z", "#f08a2a", 0); this.shape("M-2 0Q-3 -3 0 -6Q3 -4 2 0Z", "#ffe08a", 0);
    this.g.restore();
  }

  /** A dragon's head and mane. Its neck ends at 0, 0, and the body, which war-paper.mjs paints, goes on from there. */
  dragon() {
    const roll = dice(21), lock = (x, y, a, long, w, color) => { const c = Math.cos(a), s = Math.sin(a), way = [[x, y], [x + c * long * .5 - s * long * .12, y + s * long * .5 + c * long * .12], [x + c * long, y + s * long]]; this.ink(way, w + 1, INK, .05); this.ink(way, w, color, .02); };
    // Locks of the mane, the longest at the back, all blown backwards.
    for (let i = 0; i < 17; i++) { const t = i / 16 * 2 - 1; lock(-4 + 8 * Math.abs(t), t * 21, Math.PI + t * -.55 + (roll() - .5) * .3, 34 + roll() * 16 - 8 * Math.abs(t), 5.4, i % 3 ? "#e9dcb8" : "#c98f2e"); }
    // Horns, branched like a stag's.
    for (const [x, y, k] of [[10, -21, .92], [4, -23, 1]]) for (const [way, w] of [[[[x, y], [x - 12 * k, y - 15 * k], [x - 31 * k, y - 21 * k], [x - 46 * k, y - 17 * k]], 4.6], [[[x - 13 * k, y - 15 * k], [x - 17 * k, y - 25 * k], [x - 27 * k, y - 32 * k]], 3]]) { this.ink(way, w + 1.1, INK, .15); this.ink(way, w, "#d9a634", .1); }
    // The lower jaw, the dark of the mouth, the tongue, and the upper half with its nose.
    this.shape("M-8 17Q8 23 26 22Q42 24 50 17Q55 12 51 8Q46 12 38 9Q26 6 18 1L-8 2Z", "#e9d9b0", 1); this.shape("M-8 9Q10 14 26 15Q40 17 48 12", null, .6, "#a58f5c");
    this.shape("M14 -4L52 -7Q50 6 40 10Q26 8 16 3Z", "#4b0f0c", .5); this.ink([[18, 3], [30, 5], [41, 1], [50, 3]], 3.4, "#c2301b", .1);
    for (const [x, y, h] of [[26, 7, -4], [32, 8.6, -4.4], [38, 9.4, -4.4], [44, 9.6, -5]]) this.shape(`M${x - 1.7} ${y}L${x} ${y + h}L${x + 1.7} ${y}Z`, BONE, .4);
    this.shape("M-14 -21Q-2 -27 9 -26Q17 -29 25 -21Q33 -17 41 -18Q46 -25 54 -23Q62 -20 60 -12Q59 -6 53 -6Q44 -6 36 -4Q26 -3 19 1Q8 5 -8 6L-14 6Z", CLAN, 1.1);
    this.shape("M-13 0Q4 2 16 -4Q28 -9 42 -8Q52 -8 57 -10Q58 -6 53 -6Q44 -6 36 -4Q26 -3 19 1Q8 5 -8 6L-14 6Z", SHADE, 0); this.shape("M27 -19Q35 -15 43 -16M31 -14Q38 -12 45 -13", null, .7, DEEP); this.shape("M52 -17Q57 -19 57.5 -14.5Q54 -13 52 -17Z", INK, 0);
    for (const [x, y, h] of [[24, -2, 5], [31, -4, 5], [38, -5, 5], [46, -6, 9]]) this.shape(`M${x - 1.8} ${y}L${x + .6} ${y + h}L${x + 1.8} ${y - .4}Z`, BONE, .4);
    // Scales on the cheek, a brow like a flame, and an eye that never closes.
    for (let i = 0; i < 4; i++) for (let j = 0; j < 4; j++) this.shape(`M${-11 + i * 6.4 + (j & 1) * 3.2} ${-14 + j * 4.6}q-3.4 2.3 0 4.6`, null, .6, GOLD);
    this.inside("M12 -13.4Q20 -20 31.5 -14.6Q26 -9.4 17.4 -10.2Z", () => { this.shape("M0 -30H50V0H0Z", "#f6dc7a", 0); this.dot(23.6, -14, 3.7, "#d9611a", .5); this.shape("M23.8 -18.4Q25.2 -14 23.8 -9.6Q22.4 -14 23.8 -18.4Z", INK, 0); });
    this.shape("M12 -13.4Q20 -20 31.5 -14.6Q26 -9.4 17.4 -10.2Z", null, 1);
    for (const way of [[[34, -15.4], [25, -20.6], [14, -21], [1, -31]], [[24, -19.6], [14, -18.4], [4, -25]]]) { this.ink(way, 6.6, INK, .1); this.ink(way, 5, "#c2301b", .05); this.ink(way.map(([x, y]) => [x - .4, y - .8]), 1.6, "#ef8a3a", .05); }
    for (const [x, y, a] of [[6, 20, 2.2], [14, 22, 2.0], [22, 22, 1.85], [31, 22, 1.7]]) lock(x, y, a, 15, 3.6, "#e9dcb8");
    // More of the mane in front, over the back of the cheek and the jaw.
    for (let i = 0; i < 11; i++) { const t = i / 10 * 2 - 1; lock(-6 + 5 * t * t - 3 * (i & 1), t * 20 - 1, Math.PI - t * .5 + (roll() - .5) * .3, 25 + roll() * 12, 5, i % 3 === 1 ? "#c98f2e" : "#f0e5c6"); }
    this.shape("M1 -9Q-7 -21 -20 -23Q-15 -12 -3 -5Z", SHADE, .8); this.shape("M-1 -10Q-7 -17 -14 -19", null, .6, DEEP);
  }

  /** One leg of a dragon with its claws. It hangs from 0, 0. */
  claw() {
    for (const [x, y, a, long] of [[-3, 9, 2.7, 22], [0, 15, 2.5, 20], [8, 22, 2.8, 16]]) { const way = [[x, y], [x + Math.cos(a) * long * .55, y + Math.sin(a) * long * .2], [x + Math.cos(a) * long, y - Math.sin(a) * long * .3]]; this.ink(way, 5.4, INK, .05); this.ink(way, 4.2, "#c98f2e", .02); }
    this.shape("M8 21Q2 32 -1 41L6 44Q10 33 16 27Z", CLAN, 1); this.shape("M-12 -4Q-13 -12 -2 -12Q12 -12 12 -2Q11 6 13 13Q17 20 15 26Q10 30 4 25Q-9 11 -12 -4Z", CLAN, 0); this.shape("M-12 -3Q-9 11 4 25Q10 30 15 26Q17 20 13 13Q11 6 12 -1", null, 1);
    for (let j = 0; j < 5; j++) for (let i = 0; i < 3; i++) this.shape(`M${-8.4 + i * 5.6 + j * 1.9} ${-6 + j * 6}q2.6 3.2 5.4 0`, null, .7, GOLD);
    for (const [x, y] of [[17, 49], [10, 56], [0, 57], [-13, 48]]) { const way = [[2, 42], [(x + 2) / 2 + (x > 0 ? 3 : -3), (y + 42) / 2 - 1], [x, y]]; this.ink(way, 5.6, INK, .2); this.ink(way, 4.4, CLAN, .2); this.ink([[x - (x - 2) * .16, y - 3], [x + (x > 0 ? 2.4 : -2.4), y + 2], [x + (x > 0 ? 1.6 : -1.6), y + 7]], 3, INK, .02); this.ink([[x - (x - 2) * .16, y - 3], [x + (x > 0 ? 2.2 : -2.2), y + 1.8], [x + (x > 0 ? 1.6 : -1.6), y + 6]], 1.9, BONE, .02); }
  }

  /** A boat with a sail. */
  boat() { this.shape("M-15 -3Q0 1 15 -5L12 1Q0 4 -12 1Z", "#5b3417", .36); this.limb([[0, -2], [0, -30]], "#3a2114", .7, .2); this.shape("M-9 -28Q0 -26 9 -28Q11 -17 9 -6Q0 -4 -9 -6Q-7 -17 -9 -28Z", BONE, .36); for (const x of [-4.4, 0, 4.4]) this.shape(`M${x} -27Q${x + .8} -16 ${x} -5.4`, null, .18, "#a08c64"); this.dot(0, -18, 3, CLAN, 0); }
}

/** How each figure lies around its feet: left, top, right and bottom. */
const ROOM = {
  spear: { walk: [-8, -28, 6, 1], stand: [-8, -28, 6, 1], fight: [-13, -25, 24, 1], aim: [-8, -28, 6, 1], shot: [-8, -28, 6, 1], lies: [-10, -5, 12, 2], flies: [-8, -23, 11, 1], kneels: [-8, -27, 6, 1] },
  sword: { walk: [-9, -20, 10, 1], stand: [-9, -20, 10, 1], fight: [-13, -21, 16, 1], aim: [-9, -20, 10, 1], shot: [-9, -20, 10, 1], lies: [-10, -5, 9, 2], flies: [-8, -23, 11, 1], kneels: [-9, -18, 10, 1] },
  bow: { walk: [-8, -24, 9, 1], stand: [-8, -24, 9, 1], fight: [-8, -24, 11, 1], aim: [-8, -24, 11, 1], shot: [-8, -24, 11, 1], lies: [-10, -5, 12, 2], flies: [-8, -23, 11, 1], kneels: [-8, -22, 9, 1] },
  gun: { walk: [-8, -24, 7, 1], stand: [-8, -24, 7, 1], fight: [-8, -24, 16, 1], aim: [-8, -24, 16, 1], shot: [-8, -24, 23, 1], lies: [-10, -5, 12, 2], flies: [-8, -23, 11, 1], kneels: [-8, -22, 9, 1] },
  rider: { walk: [-15, -31, 18, 1], stand: [-15, -31, 18, 1], fight: [-21, -37, 23, 2], aim: [-15, -31, 18, 1], shot: [-15, -31, 18, 1], lies: [-14, -8, 15, 3], flies: [-16, -22, 18, 2], kneels: [-15, -31, 18, 1] },
  banner: [-2, -62, 13, 1], pine: [-17, -40, 17, 2], snowpine: [-17, -41, 17, 2], tree: [-17, -31, 17, 2], bamboo: [-15, -38, 17, 2], rock: [-12, -12, 12, 2], house0: [-16, -23, 16, 1], house1: [-22, -19, 22, 1], castle: [-34, -107, 34, 4], keep: [-34, -79, 34, 4], tower: [-34, -62, 34, 4], wall: [-20, -20, 20, 1.6], gate: [-26, -34, 26, 2], ladder: [-10, -34, 11, 1], fire: [-7, -25, 7, 2], curtain: [-21, -14, 21, 1], torii: [-16, -24, 16, 1], bridge: [-15, -16, 15, 88], drum: [-8, -16, 8, 1], tent: [-16, -22, 16, 2], puff: [-15, -15, 15, 4], flame: [-11, -25, 11, 2], boat: [-16, -31, 16, 4], dragon: [-58, -60, 64, 42], claw: [-28, -13, 24, 67], hero: [-28, -42, 34, 3], live: [-38, -46, 38, 7],
};
/** How much room a living hero has around their feet: left, top, right and bottom. There is a picture of its own for the two of them. */
export const LIVE = ROOM.live;

/** What each of the things looks like. @param {Brush} brush Paints it. @param {string} name One of {@link THINGS}. */
function paintThing(brush, name) {
  const which = Number(name.at(-1));
  if (name.startsWith("banner")) brush.banner(which);
  else if (name.includes("pine")) { const snow = name.startsWith("snow"); if (which) brush.pine([[0, 0], [4.2, -8], [.4, -14], [-1.8, -20], [2, -27]], [[9, -12.6, 7.6, 3.2], [-8.4, -17.6, 8, 3.4], [5.4, -22, 8.4, 3.4], [.4, -29.6, 7.4, 3.6]], snow); else brush.pine([[0, 0], [-3.8, -9], [1.2, -16], [4, -23], [-1.4, -32]], [[-8.6, -16.8, 7.4, 3.3], [8.6, -21.4, 7.8, 3.5], [-5.2, -26, 8.2, 3.5], [1.6, -34, 7, 3.6]], snow); }
  else if (name.startsWith("tree")) brush.tree(5 + which * 6);
  else if (name === "house0" || name === "house1") brush.house(which === 1);
  else if (name === "castle") brush.castle(5);
  else if (name === "keep") brush.castle(3);
  else if (name === "tower") brush.castle(2);
  else if (name.startsWith("puff")) brush.puff(11 + which, which === 1);
  else if (name.startsWith("flame")) brush.flame(which);
  else if (name.startsWith("hero")) paintHero(brush, HERO_POSES[which], null);
  else brush[name]?.();
}

/**
 * Paints all figures but the living heroes.
 * @param {number} scale How many pixels a soldier gets for each paper unit: 15 is enough for one who is as high as a fifth of the screen.
 * @param {number} most The largest side that a texture may have.
 * @param {number[]} live How large the picture of one living hero is, in pixels.
 * @returns {{canvas: OffscreenCanvas, table: Float32Array, scale: number}} The picture; for each of 128 figures its place in it in
 *   pixels (left, top, width, height) and, 512 numbers later, its feet in paper units from its top left corner and its pixels
 *   for each paper unit; and the scale, which is smaller than wanted when there was not enough room.
 */
export function paintAtlas(scale, most, live) {
  const wide = Math.min(4096, most), list = [], table = new Float32Array(1024);
  /** Whether the module ever asks for a figure: only archers and gunners take aim, and nobody kneels. @param {string} kind One of KINDS. @param {string} pose One of POSES. @returns {boolean} false: then nobody paints it. */
  const used = (kind, pose) => pose !== "kneels" && (kind === "bow" || kind === "gun" || (pose !== "aim" && pose !== "shot"));
  for (const [k, kind] of KINDS.entries()) for (const [p, pose] of POSES.entries()) if (used(kind, pose)) list.push({ number: k * 16 + p, room: ROOM[kind][pose.replace(/\d/, "")], look: [1, 1], paint: (brush) => kind === "rider" ? brush.rider(pose) : brush.soldier(kind, pose) });
  for (const name of THINGS) {
    const plain = name.replace(/\d/, ""), room = ROOM[name] ?? ROOM[plain];
    if (plain !== "live") { list.push({ number: thing(name), room, look: LOOKS[plain], paint: (brush) => paintThing(brush, name) }); continue; }
    table.set([Number(name.at(-1)) * live[0] + 1, 1, live[0] - 2, live[1] - 2], thing(name) * 4);
    table.set([-room[0], -room[1], (live[0] - 2) / (room[2] - room[0]), 0], 512 + thing(name) * 4);
  }
  // The highest first, one after the other in rows. If that does not fit, everything is painted a little smaller.
  const sort = () => list.sort((a, b) => (b.room[3] - b.room[1]) * b.look[0] - (a.room[3] - a.room[1]) * a.look[0]);
  sort();
  for (;; scale *= .96) {
    let x = 0, y = 0, row = 0;
    for (const item of list) {
      const fine = scale * item.look[0], w = Math.ceil((item.room[2] - item.room[0]) * fine) + 4, h = Math.ceil((item.room[3] - item.room[1]) * fine) + 4;
      if (x + w > wide) { x = 0; y += row; row = 0; }
      item.at = [x + 2, y + 2, w - 4, h - 4];
      x += w; row = Math.max(row, h);
    }
    if (y + row <= wide) break;
  }
  const canvas = new OffscreenCanvas(wide, wide), g = canvas.getContext("2d");
  for (const { number, room, look: [fine, large], at, paint } of list) {
    table.set(at, number * 4);
    table.set([-room[0] * large, -room[1] * large, scale * fine / large, 0], 512 + number * 4);
    g.save();
    g.beginPath(); g.rect(...at); g.clip();
    g.translate(at[0] - room[0] * scale * fine, at[1] - room[1] * scale * fine); g.scale(scale * fine, scale * fine);
    paint(new Brush(g));
    g.restore();
  }
  return { canvas, table, scale };
}

// ================================================================================================== the hero

/** How the hero stands: where the hips are, how the back leans, both feet, both hands, and the sword's angle. */
export const HERO_POSES = [
  { hip: [-.4, -11.0], lean: .10, feet: [[-6.6, 0], [4.8, 0]], hand: [6.6, -14.2], blade: -.62, face: .05 },            // on guard
  { hip: [.4, -11.0], lean: .34, feet: [[-8.4, -4.2], [6.6, 0]], hand: [-4.6, -12.6], blade: 2.90, face: -.1 },         // runs
  { hip: [.4, -11.8], lean: .34, feet: [[3.4, -4.0], [-2.0, 0]], hand: [-4.8, -13.4], blade: 2.80, face: -.1 },         // runs, legs together
  { hip: [-1, -10.8], lean: -.18, feet: [[-7.0, 0], [4.6, 0]], hand: [-3.6, -22.4], blade: -2.35, face: 0 },            // lifts the sword
  { hip: [1, -9.8], lean: .30, feet: [[-8.6, 0], [7.4, 0]], hand: [9.6, -16.4], blade: -.35, face: .1 },                // cuts
  { hip: [1.6, -8.6], lean: .52, feet: [[-9.8, 0], [7.8, 0]], hand: [8.0, -8.2], blade: .30, face: .15 },               // the cut is done
  { hip: [2, -13.0], lean: .62, feet: [[-9.8, -8.2], [5.2, -6.0]], hand: [10.8, -17.8], blade: -.18, face: 0 },         // leaps
  { hip: [-.4, -11.6], lean: .02, feet: [[-3.2, 0], [3.2, 0]], hand: [4.6, -12.2], blade: .48, face: -.05 },            // stands, the sword lowered
];

/** @param {object} a A pose from {@link HERO_POSES}. @param {object} b Another. @param {number} t How far from one to the other, 0 to 1. @returns {object} The pose in between. */
export function between(a, b, t) {
  /** @param {number|Array} p A number or a list of them. @param {number|Array} q The same in the other pose. @returns {number|Array} The one in between. */
  const mix = (p, q) => Array.isArray(p) ? p.map((v, i) => mix(v, q[i])) : p + (q - p) * t;
  let turn = b.blade - a.blade;
  turn -= Math.round(turn / 6.28319) * 6.28319;
  return { ...Object.fromEntries(["hip", "lean", "feet", "hand", "face"].map((name) => [name, mix(a[name], b[name])])), blade: a.blade + turn * t };
}

/** @param {object} pose From {@link HERO_POSES} or {@link between}. @returns {number[]} Where the scarf is tied, seen from the feet of somebody who looks to the right. */
export const nape = ({ hip, lean }) => [hip[0] + Math.sin(lean) * 8.6 - 1, hip[1] - Math.cos(lean) * 8.6 + .4];

/**
 * Paints a hero: a swordsman in full armor, twice as high as a soldier. The painters of these screens did not care for the rules of
 * seeing: who matters is large.
 * @param {Brush} brush Paints it.
 * @param {object} pose From {@link HERO_POSES} or {@link between}.
 * @param {?{scarf: number[][], tail: number[][], sway: number, breath: number}} cloth Where the wind has the scarf and its second end, how the skirts swing (-1 to 1) and
 *   the breath (-1 to 1). null for a hero who is painted once: then they stream behind.
 */
export function paintHero(brush, pose, cloth) {
  const { hip, lean, feet, hand, blade } = pose, sway = cloth?.sway ?? -.4, breath = (cloth?.breath ?? 0) * .12;
  const up = [Math.sin(lean), -Math.cos(lean)], neck = [hip[0] + up[0] * (8.6 + breath), hip[1] + up[1] * (8.6 + breath)], shoulder = (k) => [neck[0] - up[0] * 1.5 - up[1] * -k, neck[1] - up[1] * 1.5 + up[0] * k];
  const grip = hand, second = [hand[0] - Math.cos(blade) * 2.6, hand[1] - Math.sin(blade) * 2.6], far = shoulder(1.4), near = shoulder(-1.5);
  // The scarf streams behind everything else.
  const scarf = cloth?.scarf ?? [[0, 0], [-4, -1.2], [-8, .4], [-12, -1], [-16.5, 1]].map(([x, y]) => [neck[0] - 1 + x, neck[1] + .4 + y]), tail = cloth?.tail ?? [[0, .6], [-3.4, 1.4], [-6.8, 3.4], [-10, 3.4], [-13, 5.4]].map(([x, y]) => [neck[0] - 1 + x, neck[1] + .6 + y]);
  for (const way of [tail, scarf]) { brush.ink(way, 3.6, INK, .06); brush.ink(way, 3.05, "#a8231a", .02); brush.ink(way.map(([x, y]) => [x, y - .5]), 1.1, "#d8432c", .1); brush.ink(way.map(([x, y]) => [x + .2, y + .55]), .3, "#6d120d", .1); }
  // The far arm, and the sheath at the hip.
  const elbow = joint(far, second, 4.1, 4.2, 1);
  brush.limb([far, elbow], DEEP, 2.5); brush.limb([elbow, second], "#3f3a3c", 1.8);
  brush.at(hip[0] - 1, hip[1] + .6, lean * .6, () => { brush.shape("M2.4 -.8Q-6 1.4 -14.6 6.4L-15.2 5.2Q-6.6 .2 2 -2.2Z", "#3b1210", .28); brush.shape("M-12.6 4.6L-13.2 3.6M-3 .8L-3.4 -.6", null, .55, GOLD); });
  // Legs in wide trousers, tied under the knee, with shin guards of iron.
  for (const [i, foot] of feet.entries()) {
    const from = [hip[0] + (i ? 1.1 : -1.1), hip[1] + .4], knee = joint(from, [foot[0], foot[1] - 1.1], 5.95, 5.55, -1), dark = i ? 0 : 1, [kx, ky] = knee;
    const dx = kx - from[0], dy = ky - from[1], l = Math.hypot(dx, dy) || 1, nx = -dy / l, ny = dx / l;
    brush.shape(`M${from[0] + nx * 1.7} ${from[1] + ny * 1.7}Q${from[0] + dx * .55 + nx * 3.3 - sway * .5} ${from[1] + dy * .55 + ny * 3.3} ${kx + nx * 1.7} ${ky + ny * 1.7 + .7}L${kx - nx * 1.6} ${ky - ny * 1.6 + .7}Q${from[0] + dx * .5 - nx * 3.1 - sway * .5} ${from[1] + dy * .5 - ny * 3.1} ${from[0] - nx * 1.7} ${from[1] - ny * 1.7}Z`, dark ? "#1e2133" : "#2c314c", .3);
    for (const k of [-.9, .1, 1]) brush.ink([[from[0] + nx * k, from[1] + ny * k + .6], [from[0] + dx * .5 + nx * k * 1.8, from[1] + dy * .5 + ny * k * 1.8], [kx + nx * k, ky + ny * k + .4]], .28, "#10121f");
    brush.limb([[kx, ky + .5], [foot[0], foot[1] - 1.3]], dark ? "#57565c" : "#7f7e84", 2.0, .28);
    brush.shape(`M${kx - .8} ${ky + .8}L${foot[0] - .7} ${foot[1] - 1.8}M${kx + .1} ${ky + .8}L${foot[0] + .2} ${foot[1] - 1.8}`, null, .22, "#33323a"); brush.shape(`M${kx - 1.4} ${ky + .9}L${kx + 1.4} ${ky + .7}`, null, .7, RED);
    brush.shape(`M${foot[0] - 1.5} ${foot[1]}Q${foot[0] - 1.4} ${foot[1] - 1.9} ${foot[0] + .4} ${foot[1] - 1.7}Q${foot[0] + 2.6} ${foot[1] - 1.2} ${foot[0] + 3.1} ${foot[1]}Z`, "#efe5cf", .26); brush.shape(`M${foot[0] - 1.5} ${foot[1] + .1}L${foot[0] + 3.2} ${foot[1] + .1}M${foot[0] + 1.2} ${foot[1] - 1.4}L${foot[0] + .4} ${foot[1]}`, null, .45, STRAW);
  }
  brush.at(...hip, lean, () => {
    // Five plates hang around the hips and swing.
    for (let i = 0; i < 5; i++) brush.at(-2.9 + i * 1.45, .2, -(i - 2) * .11 - sway * (.10 + .03 * i), () => { for (let r = 0; r < 4; r++) { const w = .86 + r * .07; brush.shape(`M${-w} ${r * 1.15}h${2 * w}v1.25h${-2 * w}Z`, r & 1 ? SHADE : CLAN, .2); brush.shape(`M${-w * .6} ${r * 1.15 + .2}v.8M0 ${r * 1.15 + .2}v.8M${w * .6} ${r * 1.15 + .2}v.8`, null, .16, BONE); } });
    // The cuirass, laced in rows.
    brush.shape("M-3.3 .6Q-3.9 -4 -3 -7.6Q0 -8.8 2.9 -7.8Q4.3 -4 3.4 .5Q0 1.5 -3.3 .6Z", SHADE, .34); brush.shape("M.2 -8.3Q1.8 -8.4 2.8 -7.7Q4.1 -4 3.2 .5Q2 .9 .8 1Q2 -4 .2 -8.3Z", CLAN, 0);
    for (let r = 0; r < 5; r++) { const y = -6.5 + r * 1.35; brush.ink([[-3.5, y], [0, y + .7], [3.7, y - .1]], .26, DEEP, .8); for (let k = -3; k <= 3; k++) brush.shape(`M${k * 1.02 + .1} ${y + .55 - k * k * .05}v.62`, null, .22, BONE); }
    brush.shape("M-3.5 .1Q0 1.1 3.6 0L3.6 1.5Q0 2.5 -3.5 1.5Z", "#e7d9b4", .28); brush.shape("M1.8 .8L4 3.8M1.6 1L2.6 4.4", null, .75, "#e7d9b4"); brush.shape("M-1.4 -8.3Q0 -7 1.5 -8.3", null, .7, GOLD);
  });
  // The head: a helmet with horns of gold, a mask, and one eye that sees everything.
  brush.at(neck[0], neck[1], lean * .5 + (pose.face ?? 0), () => {
    brush.shape("M-1.2 .6L1.4 .6L1.5 -1.6L-1.3 -1.6Z", "#2a2321", .22); brush.ink([[-2.2, .5], [.2, 1.2], [2.4, .4]], 1.9, INK, .8); brush.ink([[-2.1, .4], [.2, 1.1], [2.3, .3]], 1.45, "#a8231a", .8);
    brush.shape("M-1.6 -4.4Q-1.8 -1.6 .4 -.4Q2 -.2 2.7 -1.5L3.2 -2.6L2.8 -3.2L2.8 -4.8Z", SKIN, .24);
    brush.shape("M-1.5 -2.6Q0 -2.4 2.9 -2.9L3.3 -2.3L2.7 -1.4Q2 -.1 .3 -.3Q-1.4 -1.2 -1.5 -2.6Z", "#6d1712", .24); brush.shape("M1 -1.4Q2 -1.2 2.8 -1.6M.4 -2L2.9 -2.3", null, .2, "#2a0807");
    for (const way of [[[.5, -2.15], [1.3, -1.75], [1.9, -.9]], [[1.7, -2.25], [2.8, -1.95], [3.6, -1.1]]]) { brush.ink(way, .66, "#2a0807", .1); brush.ink(way, .40, BONE, .1); }
    brush.shape("M1.1 -3.75L2.7 -3.95L2.5 -3.4L1.3 -3.3Z", "#f6f0e0", .14); brush.dot(2.1, -3.62, .22, INK, 0); brush.ink([[.8, -4.2], [1.8, -4.5], [3, -4.1]], .5);
    // Neck guard in the clan's color, in four rows.
    for (let r = 3; r >= 0; r--) brush.shape(`M${-1.3 - r * .16} ${-4 + r * 1.02}Q${-3.6 - r * .5} ${-3.6 + r * 1.1} ${-4.2 - r * .62} ${-2.2 + r * 1.2}L${-3.6 - r * .5} ${-1.5 + r * 1.15}Q${-2.6 - r * .3} ${-2.6 + r * 1.1} ${-1 - r * .1} ${-2.8 + r * 1.02}Z`, r & 1 ? SHADE : CLAN, .22);
    brush.shape("M-3.3 -3.9Q-4 -8.6 0 -9.2Q3.7 -9 3.8 -5Q1 -5.8 -3.3 -3.9Z", LACQUER, .28); for (const [a, b] of [[-2.2, -2.7], [-.9, -1], [.5, .7], [1.8, 2.4]]) brush.ink([[a, -8.6 + Math.abs(a) * .2], [(a + b) / 2 * 1.2, -6.8], [b, -5.2]], .24, "#6b5b46", .6);
    brush.ink([[-3.4, -3.7], [0, -5.3], [4.6, -4.9]], .95, INK, .5); brush.ink([[-3.2, -3.8], [0, -5.3], [4.4, -4.9]], .42, GOLD, .6); brush.dot(0, -9.3, .6, GOLD, .2);
    brush.shape("M2.2 -5.6Q-.6 -9.6 .2 -15.4Q2 -10.6 3.6 -8.4Q5.4 -10.4 8.2 -14.4Q7.4 -8.4 3.6 -5.4Z", GOLD, .3); brush.shape("M2.6 -6.4Q.8 -9.6 .7 -12.6M3.7 -6.6Q6 -8.8 7.2 -11.8", null, .24, "#f7dd8c"); brush.dot(3.1, -6.1, .95, "#c2301b", .24);
  });
  // The sword, longer than its owner, and the near arm that swings it.
  brush.at(...grip, blade, () => {
    brush.shape("M.5 -.75Q11.4 -2.8 22.4 -1.1Q12 -.5 .5 .65Z", STEEL, .26); brush.shape("M.8 .1Q11.4 -1.5 21 -1.2Q12 -.7 .8 .55Z", "#f6fafb", 0); brush.ink([[1, -.1], [6, -.85], [11, -1.15], [16, -1.3], [21, -1.15]], .22, "#7f929b", .6);
    brush.shape("M-4.6 .2L.3 0", null, 1.5); brush.shape("M-4.6 .2L.3 0", null, 1.0, "#d8cba8"); for (let x = -4.4; x < 0; x += .9) brush.shape(`M${x} -.42L${x + .45} .12L${x} .62`, null, .3, "#20222c"); brush.shape("M.4 -1.5Q.9 0 .4 1.4", null, .8, GOLD);
    brush.dot(-4.8, .2, .55, GOLD, .2); brush.dot(-2.6, .15, 1.05, "#2f292b", .24);
  });
  const bend = joint(near, grip, 4.3, 4.4, 1);
  brush.limb([near, bend], SHADE, 2.9, .28); brush.limb([bend, grip], "#4a4547", 2.0, .28); brush.shape(`M${bend[0]} ${bend[1]}L${grip[0]} ${grip[1]}`, null, .9, "#8a8587"); brush.dot(...grip, 1.15, "#3b3335", .24); brush.dot(...bend, .7, GOLD, .22);
  brush.at(near[0], near[1] - .5, Math.atan2(bend[1] - near[1], bend[0] - near[0]) - Math.PI / 2, () => { for (let r = 0; r < 5; r++) { const w = 2.15 + r * .06; brush.shape(`M${-w} ${r * 1.08 - .5}Q0 ${r * 1.08 - 1} ${w} ${r * 1.08 - .5}L${w} ${r * 1.08 + .75}Q0 ${r * 1.08 + .3} ${-w} ${r * 1.08 + .75}Z`, r & 1 ? SHADE : CLAN, .22); for (let k = -2; k <= 2; k++) brush.shape(`M${k * .82} ${r * 1.08 - .35}v.6`, null, .2, BONE); } brush.ink([[-2.3, -.6], [0, -1.2], [2.3, -.6]], .8, GOLD, .7); });
}
