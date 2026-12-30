/**
 * One of the undead, worked out from scratch: its surface, its skeleton and how it moves. There is no model to load. The
 * surface is where a formula says that round shapes, melted together, end; a skeleton of thirteen bones moves it; and six
 * kinds of movement are written into a texture, from which the graphics chip takes the bones of every body in every picture.
 *
 * Lengths are meters. A body looks along +z, up is +y, and its left side is +x.
 */

/** The joints that the bones turn around, in the pose in which the surface is made. */
const JOINT = { hips: [0, .95, 0], chest: [0, 1.10, 0], head: [0, 1.51, 0], shoulder: [.185, 1.44, -.005], elbow: [.275, 1.175, -.01], wrist: [.345, .945, .015], hip: [.095, .92, 0], knee: [.115, .50, .012], ankle: [.125, .085, -.03] };
/** The bones by number: hips, chest, head, then each limb on the left and on the right. */
export const BONES = 13;
/** The kinds of movement, in the order in which they stand in the texture, and how many pictures each has. */
export const CLIPS = ["run", "stagger", "climb", "fly", "lie", "burn"], FRAMES = 32;

/** @param {number[]} p A place. @param {number} side 1 for the left, -1 for the right. @returns {number[]} The place on that side. */
const on = ([x, y, z], side) => [x * side, y, z];

/**
 * How far a place is from a rod with round ends, whose thickness changes from one end to the other.
 * @param {number[]} p The place. @param {number[]} a One end. @param {number[]} b The other end.
 * @param {number} ra The radius at one end. @param {number} rb The radius at the other.
 * @returns {number} The distance; it is negative inside.
 */
function rod(p, a, b, ra, rb) {
  const x = p[0] - a[0], y = p[1] - a[1], z = p[2] - a[2], u = b[0] - a[0], v = b[1] - a[1], w = b[2] - a[2];
  const t = Math.max(0, Math.min(1, (x * u + y * v + z * w) / (u * u + v * v + w * w)));
  return Math.hypot(x - u * t, y - v * t, z - w * t) - ra - (rb - ra) * t;
}

/**
 * How far a place is from an egg, nearly.
 * @param {number[]} p The place. @param {number[]} c The middle. @param {number[]} r The radius along each axis.
 * @returns {number} The distance; it is negative inside.
 */
function egg(p, c, r) {
  const x = (p[0] - c[0]) / r[0], y = (p[1] - c[1]) / r[1], z = (p[2] - c[2]) / r[2], k = Math.hypot(x, y, z);
  return k * (k - 1) / (Math.hypot(x / r[0], y / r[1], z / r[2]) + 1e-6);
}

/** @param {number} a A distance. @param {number} b Another. @param {number} k How softly the two shapes melt. @returns {number} The distance to both together. */
const melt = (a, b, k) => { const h = Math.max(k - Math.abs(a - b), 0) / k; return Math.min(a, b) - h * h * k * .25; };

/** @param {number} x A place. @param {number} y A place. @param {number} z A place. @returns {number} Folds and tatters: a smooth wave from -1 to 1. */
const folds = (x, y, z) => Math.sin(x * 41 + y * 17) * Math.sin(y * 29 - z * 37 + 1.7) * .6 + Math.sin(z * 61 + x * 23 + y * 51) * .4;

/**
 * The body as a formula: for a place, how far each bone's own part is.
 * @param {number[]} p The place.
 * @returns {number[]} The distance to the part of each bone, and at the end what is cut out of the head (eyes and mouth).
 */
function parts(p) {
  const f = folds(...p), d = new Array(BONES + 1);
  d[0] = melt(egg(p, [0, .955, 0], [.152, .115, .108]), rod(p, [0, .96, 0], [0, 1.18, -.004], .112, .116), .07) - .005 * f;
  // A chest that is mostly ribs, and shoulders that hang forward.
  const ribs = Math.abs(p[0]) > .03 && p[1] < 1.36 && p[1] > 1.1 ? .0045 * Math.sin(p[1] * 150) : 0;
  d[1] = melt(melt(egg(p, [0, 1.275, -.005], [.163, .215, .114]), rod(p, [-.148, 1.435, -.012], [.148, 1.435, -.012], .056, .056), .08), rod(p, [0, 1.42, -.01], [0, 1.53, .012], .052, .046), .05) - .004 * f + ribs;
  let head = melt(egg(p, [0, 1.655, -.004], [.077, .102, .095]), egg(p, [0, 1.583, .036], [.049, .052, .052]), .035);
  head = melt(head, egg(p, [0, 1.632, .098], [.013, .022, .018]), .02);
  for (const side of [-1, 1]) head = melt(head, egg(p, [.074 * side, 1.638, -.006], [.010, .028, .016]), .01);
  d[2] = head;
  for (const [i, side] of [[3, 1], [5, -1]]) {
    const s = on(JOINT.shoulder, side), e = on(JOINT.elbow, side), w = on(JOINT.wrist, side);
    d[i] = rod(p, s, e, .049, .036) - (p[1] > 1.27 + .02 * f ? .010 : 0) - .003 * f;
    let hand = melt(rod(p, e, w, .037, .024), egg(p, [w[0] + .012 * side, w[1] - .045, w[2] + .012], [.017, .046, .034]), .02);
    for (let k = 0; k < 4; k++) hand = melt(hand, rod(p, [w[0] + .014 * side, w[1] - .075, w[2] - .014 + k * .017], [w[0] + (.018 + .004 * k) * side, w[1] - .150 + Math.abs(k - 1.4) * .010, w[2] + .004 + k * .021], .0085, .006), .008);
    d[i + 1] = hand;
  }
  for (const [i, side] of [[7, 1], [10, -1]]) {
    const h = on(JOINT.hip, side), k = on(JOINT.knee, side), a = on(JOINT.ankle, side), torn = .19 + .05 * folds(p[0] * .6, .3, p[2] * .6);
    d[i] = rod(p, h, k, .082, .058) - .006 * f;
    d[i + 1] = rod(p, k, a, .052, .034) - (p[1] > torn ? .016 + .008 * f : 0);
    d[i + 2] = melt(rod(p, [a[0], .045, -.045], [a[0] + .012 * side, .034, .118], .040, .034), rod(p, a, [a[0], .05, -.03], .036, .038), .03);
  }
  d[BONES] = Math.min(egg(p, [.031, 1.663, .088], [.017, .012, .016]), egg(p, [-.031, 1.663, .088], [.017, .012, .016]), egg(p, [0, 1.590, .088], [.022, .011, .022]));
  return d;
}

/** Which bones melt into which: each is joined to the one that carries it. */
const CARRIED = [[1, 0, .07], [2, 1, .03], [3, 1, .05], [4, 3, .03], [5, 1, .05], [6, 5, .03], [7, 0, .05], [8, 7, .03], [9, 8, .02], [10, 0, .05], [11, 10, .03], [12, 11, .02]];

/**
 * How far a place is from the whole body.
 * @param {number[]} p The place.
 * @returns {number} The distance; it is negative inside.
 */
function whole(p) {
  const d = parts(p);
  let all = d[0];
  for (const [bone, , k] of CARRIED) all = melt(all, d[bone], k);
  return Math.max(all, -d[BONES]);
}

/**
 * Makes the surface of a part of the body: one corner in every small cube that the surface passes through, at the middle of
 * where it crosses the cube's edges, and a square between the four cubes around every edge that is crossed.
 * @param {number[]} low The smallest place of the part. @param {number[]} high The largest.
 * @param {number} size The side of a cube. Half of it makes four times as many triangles.
 * @param {number[]} data Gets five numbers of 32 bits for each corner: place, normal with shading, bones with weight and stuff.
 * @param {number[]} order Gets three corners for each triangle.
 */
function skin(low, high, size, data, order) {
  const n = low.map((l, i) => Math.ceil((high[i] - l) / size) + 1), values = new Float32Array(n[0] * n[1] * n[2]), corner = new Int32Array(values.length).fill(-1);
  /** @param {number} x A cube's column. @param {number} y Its row. @param {number} z Its layer. @returns {number} Its place in the lists. */
  const at = (x, y, z) => (z * n[1] + y) * n[0] + x;
  /** @param {number} x A column. @param {number} y A row. @param {number} z A layer. @returns {number[]} The place in meters. */
  const place = (x, y, z) => [low[0] + x * size, low[1] + y * size, low[2] + z * size];
  for (let z = 0; z < n[2]; z++) for (let y = 0; y < n[1]; y++) for (let x = 0; x < n[0]; x++) values[at(x, y, z)] = whole(place(x, y, z));
  const bytes = new DataView(new ArrayBuffer(20)), base = data.length / 5;
  let count = 0;
  for (let z = 0; z < n[2] - 1; z++) for (let y = 0; y < n[1] - 1; y++) for (let x = 0; x < n[0] - 1; x++) {
    let sum = [0, 0, 0], many = 0;
    for (let axis = 0; axis < 3; axis++) for (let k = 0; k < 4; k++) {
      const a = [x, y, z], u = (axis + 1) % 3, v = (axis + 2) % 3;
      a[u] += k & 1; a[v] += k >> 1;
      const b = [...a];
      b[axis]++;
      const va = values[at(...a)], vb = values[at(...b)];
      if (va < 0 === vb < 0) continue;
      const t = va / (va - vb);
      for (let i = 0; i < 3; i++) sum[i] += a[i] + (b[i] - a[i]) * t;
      many++;
    }
    if (!many) continue;
    const p = place(sum[0] / many, sum[1] / many, sum[2] / many), e = .004, d = parts(p);
    const normal = [0, 1, 2].map((i) => { const a = [...p], b = [...p]; a[i] += e; b[i] -= e; return whole(a) - whole(b); }), long = Math.hypot(...normal) || 1;
    for (let i = 0; i < 3; i++) normal[i] /= long;
    // Shade where other parts are near: how much farther than expected is the surface, seen from a little outside?
    let open = 1;
    for (const far of [.02, .05, .10]) open -= Math.max(0, far - whole(p.map((c, i) => c + normal[i] * far))) * 3.2;
    // The two nearest bones move the corner, the nearer one more: share is the part of the second one.
    const near = d.slice(0, BONES).map((far, bone) => [Math.max(.0015, far + .004), bone]).sort((a, b) => a[0] - b[0]);
    const [first, second] = near, share = first[0] ** 2 / (first[0] ** 2 + second[0] ** 2), bone = first[1];
    // What it is made of: 0 skin, 1 shirt, 2 trousers, 3 shoes, 4 hair, 5 the inside of eyes and mouth.
    const f = folds(...p), stuff = d[BONES] < .004 && bone === 2 ? 5 : bone === 2 ? (p[1] > 1.70 + .02 * f || p[1] > 1.63 && p[2] < -.02 ? 4 : 0) : bone === 1 ? (p[1] > 1.485 ? 0 : 1) : bone === 0 ? (p[1] > 1.0 + .03 * f ? 1 : 2) : bone === 3 || bone === 5 ? (p[1] > 1.27 + .02 * f ? 1 : 0) : bone === 4 || bone === 6 ? 0 : bone === 9 || bone === 12 ? 3 : bone === 8 || bone === 11 ? (p[1] > .20 + .05 * f ? 2 : 0) : 2;
    for (let i = 0; i < 3; i++) bytes.setFloat32(i * 4, p[i], true);
    for (let i = 0; i < 3; i++) bytes.setInt8(12 + i, Math.round(normal[i] * 127));
    bytes.setInt8(15, Math.round(Math.max(.12, Math.min(1, open)) * 127));
    bytes.setUint8(16, first[1]); bytes.setUint8(17, second[1]); bytes.setUint8(18, Math.round(share * 255)); bytes.setUint8(19, stuff);
    for (let i = 0; i < 5; i++) data.push(bytes.getUint32(i * 4, true));
    corner[at(x, y, z)] = base + count++;
  }
  for (let axis = 0; axis < 3; axis++) {
    const u = (axis + 1) % 3, v = (axis + 2) % 3;
    for (let z = 0; z < n[2] - 1; z++) for (let y = 0; y < n[1] - 1; y++) for (let x = 0; x < n[0] - 1; x++) {
      const a = [x, y, z], b = [x, y, z];
      b[axis]++;
      if (a[u] < 1 || a[v] < 1) continue;
      const inside = values[at(...a)] < 0;
      if (inside === values[at(...b)] < 0) continue;
      const q = [[1, 1], [0, 1], [0, 0], [1, 0]].map(([i, j]) => { const c = [...a]; c[u] -= i; c[v] -= j; return corner[at(...c)]; });
      if (q.some((c) => c < 0)) continue;
      if (inside) order.push(q[0], q[1], q[2], q[0], q[2], q[3]);
      else order.push(q[0], q[2], q[1], q[0], q[3], q[2]);
    }
  }
}

/**
 * The surface at two finenesses.
 * @returns {{near: {data: Uint32Array, order: Uint16Array}, far: {data: Uint32Array, order: Uint16Array}}} For each its corners
 *   (20 bytes each) and its triangles: some 13,000 for a body close by, some 700 for one farther away.
 */
export function makeBody() {
  const near = { data: [], order: [] }, far = { data: [], order: [] };
  skin([-.40, -.02, -.20], [.40, 1.53, .20], .0235, near.data, near.order);
  skin([-.11, 1.49, -.13], [.11, 1.78, .14], .0105, near.data, near.order);
  for (const side of [-1, 1]) skin(side < 0 ? [-.42, .77, -.05] : [.31, .77, -.05], side < 0 ? [-.31, .955, .11] : [.42, .955, .11], .0095, near.data, near.order);
  skin([-.48, -.06, -.26], [.48, 1.84, .26], .078, far.data, far.order);
  return Object.fromEntries(Object.entries({ near, far }).map(([name, { data, order }]) => [name, { data: Uint32Array.from(data), order: Uint16Array.from(order) }]));
}

/**
 * Puts one turn after another.
 * @param {number[]} a Nine numbers, row after row, and a place: the first turn's result is turned by this one.
 * @param {number[]} b The first turn, in the same form.
 * @returns {number[]} Both in one.
 */
function join(a, b) {
  const c = new Array(12);
  for (let r = 0; r < 3; r++) for (let k = 0; k < 4; k++) c[r * 4 + k] = a[r * 4] * b[k] + a[r * 4 + 1] * b[4 + k] + a[r * 4 + 2] * b[8 + k] + (k === 3 ? a[r * 4 + 3] : 0);
  return c;
}

/**
 * A turn around a joint.
 * @param {number[]} joint The joint. @param {number[]} turn Radians around x, y and z, in this order.
 * @param {number[]} [move] A way that everything goes as well.
 * @returns {number[]} The turn, in the form that {@link join} takes.
 */
function around([x, y, z], [a, b, c], [u, v, w] = [0, 0, 0]) {
  const [sa, ca, sb, cb, sc, cc] = [Math.sin(a), Math.cos(a), Math.sin(b), Math.cos(b), Math.sin(c), Math.cos(c)];
  const r = [cb * cc, sa * sb * cc - ca * sc, ca * sb * cc + sa * sc, cb * sc, sa * sb * sc + ca * cc, ca * sb * sc - sa * cc, -sb, sa * cb, ca * cb];
  return [r[0], r[1], r[2], x + u - r[0] * x - r[1] * y - r[2] * z, r[3], r[4], r[5], y + v - r[3] * x - r[4] * y - r[5] * z, r[6], r[7], r[8], z + w - r[6] * x - r[7] * y - r[8] * z];
}

/**
 * How a body holds itself at a moment.
 * @param {string} clip One of {@link CLIPS}.
 * @param {number} t The moment, from 0 to 1. After 1 it starts over. For those that lie there it is not time: each
 *   moment is another way to lie.
 * @returns {number[][]} Turns around the joints: hips, how the hips move, chest, head, then for left and right the upper arm,
 *   the forearm, the thigh, the shin and the foot.
 */
function pose(clip, t) {
  const w = t * Math.PI * 2, s = Math.sin(w), c = Math.cos(w), up = Math.max(0, c), down = Math.max(0, -c);
  switch (clip) {
    case "run": case "burn": {
      const wild = clip === "burn";
      return [[.34, .16 * s, .05 * s], [0, -.055 + .05 * Math.abs(c), 0], [.26, -.34 * s, .07 * c], [-.42, .16 * s, .22 + .10 * c],
        wild ? [-2.5 + .5 * s, 0, .5] : [-1.30 + .62 * s, .1, .22], wild ? [-.7 - .5 * c, 0, 0] : [-.62 - .42 * s, 0, .1], [-.42 - .98 * s, 0, .04], [.30 + 1.35 * up, 0, 0], [-.15 + .5 * down, 0, 0],
        wild ? [-2.3 - .6 * s, 0, -.6] : [-1.58 - .58 * s, -.1, -.16], wild ? [-.6 + .5 * c, 0, 0] : [-.42 + .34 * s, 0, -.1], [-.42 + .98 * s, 0, -.04], [.30 + 1.35 * down, 0, 0], [-.15 + .5 * up, 0, 0]];
    }
    case "stagger":
      return [[.10, .10 * s, .09 * s], [.03 * s, -.03 + .02 * Math.abs(c), 0], [.24, -.14 * s, -.10 * s], [.20, .20, .38 + .06 * c],
        [-.22 + .20 * s, 0, .10], [-.30, 0, 0], [-.14 - .40 * s, 0, .05], [.16 + .52 * up, 0, 0], [-.05, 0, 0],
        [-.85 - .10 * s, 0, -.12], [-.55 + .1 * c, 0, 0], [-.10 + .34 * s, 0, -.09], [.22 + .30 * down, 0, 0], [0, .3, 0]];
    case "climb":
      return [[.42, .12 * s, .10 * s], [.03 * s, -.10 + .05 * Math.abs(s), 0], [.10, -.18 * s, 0], [-.85, .2 * s, .1],
        [-2.45 - .62 * s, 0, .25], [-.55 + .45 * s, 0, 0], [-1.15 - .72 * s, 0, .22], [1.25 + .55 * s, 0, 0], [-.3, 0, 0],
        [-2.45 + .62 * s, 0, -.25], [-.55 - .45 * s, 0, 0], [-1.15 + .72 * s, 0, -.22], [1.25 - .55 * s, 0, 0], [-.3, 0, 0]];
    case "fly":
      return [[w, .5 * s, .7], [0, 0, 0], [-.25 + .2 * s, .3 * c, .2], [-.3, 0, .4 * s],
        [-.9 + .8 * s, 0, 1.45], [-.5 - .3 * c, 0, 0], [-.5 + .7 * c, 0, .35], [.8 + .5 * s, 0, 0], [.4, 0, 0],
        [-.6 - .9 * c, 0, -1.25], [-.6 + .4 * s, 0, 0], [-.3 - .8 * c, 0, -.35], [.7 - .5 * s, 0, 0], [.4, 0, 0]];
    default: {
      // Eight ways to lie, on the back and on the belly.
      const k = Math.floor(t * FRAMES) % 8, back = k & 1 ? -1 : 1, r = (i) => Math.sin(k * 12.9 + i * 78.2) * .5 + .5;
      return [[back * 1.50, 0, (r(1) - .5) * .5], [0, back > 0 ? -.80 : -.82, back * -.75], [back * -.05, (r(2) - .5) * .6, 0], [back * -.2, (r(3) - .5) * 1.6, 0],
        [-.3 - back * r(4) * .4, 0, .4 + r(5) * 1.9], [-r(6) * 1.4, 0, 0], [-r(7) * .9, 0, .1 + r(8) * .5], [r(9) * 1.5, 0, 0], [.5, 0, 0],
        [-.3 - back * r(10) * .4, 0, -.4 - r(11) * 1.9], [-r(12) * 1.4, 0, 0], [-r(13) * .9, 0, -.1 - r(14) * .5], [r(15) * 1.5, 0, 0], [.5, 0, 0]];
    }
  }
}

/**
 * Writes all movements down for the graphics chip.
 * @returns {{data: Float32Array, wide: number, high: number}} A texture: a row for each moment of each kind of movement, and
 *   in it three times four numbers for each bone, the rows of its turn.
 */
export function makeMoves() {
  const wide = BONES * 3, high = CLIPS.length * FRAMES, data = new Float32Array(wide * high * 4);
  for (const [i, clip] of CLIPS.entries()) for (let frame = 0; frame < FRAMES; frame++) {
    const [hips, move, chest, head, ...limbs] = pose(clip, frame / FRAMES), bones = new Array(BONES);
    bones[0] = around(JOINT.hips, hips, move);
    bones[1] = join(bones[0], around(JOINT.chest, chest));
    bones[2] = join(bones[1], around(JOINT.head, head));
    for (const [k, side] of [[0, 1], [1, -1]]) {
      const [arm, fore, thigh, shin, foot] = limbs.slice(k * 5, k * 5 + 5);
      bones[3 + k * 2] = join(bones[1], around(on(JOINT.shoulder, side), arm));
      bones[4 + k * 2] = join(bones[3 + k * 2], around(on(JOINT.elbow, side), fore));
      bones[7 + k * 3] = join(bones[0], around(on(JOINT.hip, side), thigh));
      bones[8 + k * 3] = join(bones[7 + k * 3], around(on(JOINT.knee, side), shin));
      bones[9 + k * 3] = join(bones[8 + k * 3], around(on(JOINT.ankle, side), foot));
    }
    for (let bone = 0; bone < BONES; bone++) data.set(bones[bone], ((i * FRAMES + frame) * wide + bone * 3) * 4);
  }
  return { data, wide, high };
}
