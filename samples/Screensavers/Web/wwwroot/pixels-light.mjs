/**
 * Draws the world of "Every pixel is real". Nothing in it is lit by hand: what glows (lava, fire, lanterns, crystals, the
 * moon) sends light through the caves, whatever is in the way casts a shadow, and smoke holds some of it back.
 *
 * The way to get there is called radiance cascades. Close to a place, light is asked for at many points in few directions,
 * and far away at few points in many directions. Each of the six cascades asks four times as many directions at a
 * quarter of the points, so each costs the same, and all of them together cost a graphics chip about a millisecond.
 *
 * Lengths are cells, and y points down, in the world and in the light's textures. Only the screen has y up.
 */
import { COVER, HEAD } from "./kit.mjs";
import { KIND } from "./pixels-world.mjs";

/** For each kind: its darkest and lightest shade, the light that a cell gives off, and how much light it holds back. */
const LOOKS = {
  fire: ["#ff8a1e", "#ffe9a0", [.50, .205, .045], .05], steam: ["#a9b7c4", "#e6eef5", [0, 0, 0], .006], smoke: ["#2b272f", "#57515c", [0, 0, 0], .016],
  air: ["#000000", "#000000", [0, 0, 0], .00015], snow: ["#c3d2e8", "#ffffff", [0, 0, 0], .03], oil: ["#170f1b", "#3b2a46", [0, 0, 0], .05],
  water: ["#1c5794", "#2f78b8", [0, 0, 0], .007], acid: ["#4fb51f", "#c4ff62", [.014, .055, .004], .02], lava: ["#c02a04", "#ff9a2e", [.62, .155, .016], .16],
  ash: ["#47424a", "#78717a", [0, 0, 0], .04], sand: ["#b48448", "#f0d093", [0, 0, 0], .045], dirt: ["#5a3b27", "#96694a", [0, 0, 0], .045],
  rubble: ["#57525f", "#938b99", [0, 0, 0], .045], gold: ["#c4861a", "#ffe58a", [0, 0, 0], .045], shard: ["#3fb8f0", "#effdff", [.030, .085, .110], .03],
  chips: ["#66411f", "#ab7741", [0, 0, 0], .03], grass: ["#34741f", "#95d450", [0, 0, 0], .03], leaf: ["#1d4d27", "#79b641", [0, 0, 0], .018],
  wood: ["#432917", "#8f6038", [0, 0, 0], .04], cloth: ["#6e1420", "#dc4840", [0, 0, 0], .04], earth: ["#452d1f", "#7a5238", [0, 0, 0], .045],
  rock: ["#433f4c", "#807988", [0, 0, 0], .045], brick: ["#5f5751", "#b7ac9e", [0, 0, 0], .05], crystal: ["#0a3f86", "#c4f4ff", [.0085, .030, .046], .016],
  ore: ["#a26d14", "#ffe992", [0, 0, 0], .045], ice: ["#86bde2", "#e4f6ff", [0, 0, 0], .012], lamp: ["#ffcb6b", "#fff6d2", [1.0, .52, .16], .08],
  bone: ["#b1a58b", "#f3ebd6", [0, 0, 0], .045], hot: ["#5a2014", "#ff7c33", [.075, .016, .002], .045], ember: ["#9c2a05", "#ffa345", [.24, .075, .010], .04],
  window: ["#ffb040", "#ffe7a8", [.23, .125, .04], .04], bedrock: ["#17151a", "#2b2831", [0, 0, 0], .09],
};

/** What stands at the beginning of every shader that reads cells. While a new world arrives, its grains rain down column by column. */
const CELLS = `${HEAD}
uniform usampler2D cells; uniform vec2 world; uniform vec2 pour;
uint cellAt(ivec2 c) {
  bool empty = false;
  if (pour.y > 0.) {
    float late = 520. * noise(vec2(float(c.x) * .0023, 3.)) + 210. * hash(ivec2(c.x, 9)), fallen = pour.x - late, y = float(c.y);
    if (fallen < 1.35 * (world.y - y) + y) {                // this place is still empty: is a grain on its way through it?
      float from = world.y - (fallen - y) / 1.35;
      empty = from <= y || from >= world.y || hash(ivec2(c.x, int(from))) > .30;
      c.y = clamp(int(from), 0, int(world.y) - 1);
    }
  }
  return empty ? 24u : texelFetch(cells, c, 0).r;
}
`;

/** The light that comes in from outside: a dim sky and a moon or a low sun, averaged over the directions that a ray stands for. */
const SKY = `
uniform vec3 zenith, horizon, sun; uniform vec2 sunward;       // sunward: the direction as an angle, and half of the disc's width
vec3 skylight(float angle, float width) {
  float up = clamp(-sin(angle), 0., 1.), away = abs(mod(angle - sunward.x + 3.14159265, TURN) - 3.14159265);
  float seen = max(0., min(away + width * .5, sunward.y) - max(away - width * .5, -sunward.y)) / width;
  return mix(horizon, zenith, up) * smoothstep(-.12, .1, -sin(angle)) + sun * seen;
}`;

/** How much light each place gives off and holds back, for the light's own coarser pixels. */
const SCENE = `${CELLS}
out vec4 color; uniform sampler2D glows; uniform vec3 region; uniform int fine; uniform float seconds;
void main() {
  vec2 p = region.xy + floor(gl_FragCoord.xy) * region.z; vec4 sum = vec4(0.);
  for (int y = 0; y < fine; y++) for (int x = 0; x < fine; x++) {
    ivec2 c = ivec2(floor(p + (vec2(x, y) + .5) * region.z / float(fine)));
    uint b = c.y < 0 ? 24u : c.x < 0 || c.x >= int(world.x) || c.y >= int(world.y) ? 248u : cellAt(c);
    sum += texelFetch(glows, ivec2(b, 0), 0);
  }
  sum *= region.z / float(fine * fine);
  // Lava moves slowly in itself: its light does, too.
  sum.rgb *= .72 + .56 * noise(p * .021 + vec2(seconds * .5, seconds * .23));
  color = sum;
}`;

/** One cascade: walks along each ray through its part of the way, and adds what the next cascade has found farther out. */
const CASCADE = `${HEAD}
out vec4 color; uniform sampler2D scene, farther, wall; uniform vec2 size, world; uniform vec3 region; uniform int level, last;
${SKY}
void main() {
  int across = 2 << level; vec2 tile = size / float(across); ivec2 box = ivec2(gl_FragCoord.xy / tile);
  float rays = float(4 << (2 * level)), ray = float(box.x + box.y * across) + .5, angle = ray / rays * TURN;
  vec2 way = vec2(cos(angle), sin(angle)), from = mod(gl_FragCoord.xy, tile) * float(2 << level);
  float near = (float(1 << (2 * level)) - 1.) / 3. * 2., far = near + 2. * float(1 << (2 * level));
  int steps = level == 0 ? 2 : level == 1 ? 4 : level == 2 ? 9 : 14;
  float pace = (far - near) / float(steps), blur = max(0., log2(pace) - .6), open = 1.; vec3 light = vec3(0.); bool out_ = false; vec2 p;
  for (int i = 0; i < steps; i++) {
    p = from + way * (near + (float(i) + .5) * pace);
    if (p.x < 0. || p.y < 0. || p.x >= size.x || p.y >= size.y) { out_ = true; break; }
    vec4 here = textureLod(scene, p / size, blur);
    float held = 1. - exp(-here.a * pace);
    light += open * here.rgb * (here.a > 1e-4 ? held / here.a : pace);
    open *= 1. - held;
    if (open < .003) break;
  }
  if (out_ || level == last) {
    // Out of the picture: under the ground it is dark there, and above it there is the sky.
    float ground = texture(wall, (region.xy + clamp(p, vec2(0.), size) * region.z) / world).a;
    light += open * (1. - ground) * skylight(angle, TURN / rays);
    open = 0.;
  } else if (open > .003) {
    vec2 small = tile * .5, spot = clamp(from / float(4 << level), vec2(.5), small - .5); int more = across * 2, first = (box.x + box.y * across) * 4; vec4 sum = vec4(0.);
    for (int i = 0; i < 4; i++) { int k = first + i; sum += texture(farther, (vec2(k % more, k / more) * small + spot) / size); }
    light += open * sum.rgb * .25; open *= sum.a * .25;
  }
  color = vec4(light, open);
}`;

/** All light at a place: the average over the directions of the first cascade. */
const GATHER = `${HEAD}
in vec2 at; out vec4 color; uniform sampler2D from;
void main() {
  ivec2 half_ = textureSize(from, 0) / 2, p = ivec2(gl_FragCoord.xy); vec3 c = vec3(0.);
  for (int i = 0; i < 4; i++) c += texelFetch(from, p + half_ * ivec2(i & 1, i >> 1), 0).rgb;
  color = vec4(c * .25, 1.);
}`;

/** The picture: every cell in its own color, lit, before the back wall of its cave or the sky. */
const PAINT = `${CELLS}
out vec4 color; uniform sampler2D colors, glows, wall, light, scene; uniform vec3 view, region; uniform vec2 screen, lit, moon; uniform float seconds, night; uniform vec4 shocks[4];
${SKY}
vec3 heaven(vec2 p, vec2 spot) {
  float high = clamp(p.y / (world.y * .46), 0., 1.); vec3 c = mix(zenith, horizon, high * high) * .55;
  // Stars, each a pixel of the screen or two, and a band of many faint ones.
  vec2 s = p / world.y * 620.; ivec2 i = ivec2(floor(s)); float h = hash(i); vec2 f = (fract(s) - .5 - (vec2(hash(i + 71), hash(i + 13)) - .5) * .6) * max(1., world.y / 620. / view.z * .22);
  float band = exp(-pow((p.x / world.y - .5 - p.y / world.y * 1.6) * 3., 2.)) * fbm(p / world.y * 9.);
  c += vec3(.75, .85, 1.) * smoothstep(.985 - band * .05, 1., h) * exp(-dot(f, f) * 34.) * (.6 + .4 * sin(seconds * (1. + 3. * h) + h * 90.)) * (1. - high) * night * 1.6 + vec3(.05, .06, .11) * band * night * (1. - high);
  // The moon, with its dark plains; or the sun.
  vec2 m = (p - moon) / (world.y * .034); float r = length(m);
  if (r < 1.) c = sun / max(sun.r, max(sun.g, sun.b)) * (.95 - .62 * smoothstep(.34, .72, fbm(m * 2.1 + 5.)) * night) * smoothstep(1., .96, r) * mix(4., 1., night);
  c += sun * .0032 * exp(-r * .55);
  // Clouds, brighter towards the moon.
  float cloud = smoothstep(.50, .80, fbm(vec2(p.x / world.y * 2.6 + seconds * .004, p.y / world.y * 7.)));
  return mix(c, mix(horizon * .8, sun * .05, exp(-r * .16)) + horizon * .25, cloud * .75 * smoothstep(0., .25, high + .1));
}
void main() {
  vec2 p = view.xy + vec2(gl_FragCoord.x, screen.y - gl_FragCoord.y) * view.z;
  p.x = clamp(p.x, .5, world.x - .5); p.y = min(p.y, world.y - .5);                                // the ground shakes, and the world does not end there
  // The front of an explosion bends the light like a lens.
  for (int i = 0; i < 4; i++) { vec2 d = p - shocks[i].xy; float far = length(d); p -= d / max(far, 1.) * shocks[i].w * exp(-pow((far - shocks[i].z) / (18. + shocks[i].z * .08), 2.)); }
  vec2 spot = (p - region.xy) / (region.z * lit), e = 2.5 / lit;
  vec3 l = texture(light, spot).rgb, tone = vec3(.3, .55, .15);
  vec2 slope = vec2(dot(texture(light, spot + vec2(e.x, 0.)).rgb - texture(light, spot - vec2(e.x, 0.)).rgb, tone), dot(texture(light, spot + vec2(0., e.y)).rgb - texture(light, spot - vec2(0., e.y)).rgb, tone));
  float steep = length(slope); vec2 toward = steep > 1e-5 ? slope / steep : vec2(0., -1.);
  // Around a cell there is matter or not: the back wall is darker where something stands before it.
  float near = textureLod(scene, spot, 2.).a / region.z, deep = textureLod(scene, spot, 4.).a / region.z;
  vec4 back = texture(wall, p / world); vec3 behind; bool sky = back.a < .5;
  behind = sky ? heaven(p, spot) : back.rgb * back.rgb * (l * .62 + vec3(.010, .013, .022)) * (1. - .75 * clamp(near / .03, 0., 1.)) * (1. - .35 * clamp(deep / .03, 0., 1.));
  behind += l * (sky ? .010 : .009);                                                               // dust in the air shows the light on its way
  // The rock has layers. They belong to the place, so only what stands still shows them.
  float layer = noise(vec2(p.x * .0032, p.y * .030 + 7. * noise(p * .0041))) * .7 + noise(p * vec2(.021, .055)) * .5;
  int many = clamp(int(ceil(view.z - .01)), 1, 4); vec3 sum = vec3(0.); float reach = max(2., view.z * 1.2);
  for (int y = 0; y < many; y++) for (int x = 0; x < many; x++) {
    vec2 q = p + (vec2(x, y) + .5 - .5 * float(many)) * view.z / float(many); ivec2 c = ivec2(floor(q));
    if (c.x < 0 || c.y < 0 || c.x >= int(world.x) || c.y >= int(world.y)) { sum += c.y < 0 ? behind : vec3(0.); continue; }
    uint b = cellAt(c), kind = b >> 3;
    if (kind == 3u) { sum += behind; continue; }
    vec3 own = texelFetch(colors, ivec2(b, 0), 0).rgb, glow = texelFetch(glows, ivec2(b, 0), 0).rgb;
    if (kind > 15u && kind != 23u) own *= .55 + .85 * layer;
    // The rim of things, on the side that the light comes from.
    ivec2 beside = clamp(c + ivec2(round(toward * reach)), ivec2(0), ivec2(world) - 1); float edge = (cellAt(beside) >> 3) <= 3u ? 1. : 0.;
    vec3 got = l * (.80 + 1.5 * edge * smoothstep(.0, .012, steep / (dot(l, tone) + .02))) + vec3(.019, .023, .038);
    vec3 shown = own * got;
    if (kind < 3u) shown = mix(behind, shown * 1.3 + glow * 5., kind == 0u ? 1. : .42);                // gas lets the wall show through
    else if (kind == 6u || kind == 7u) {                                                              // and so does water, a little
      float top = (cellAt(ivec2(c.x, max(0, c.y - 2))) >> 3) == 3u ? 1. : 0., play = noise(q * vec2(.05, .11) + vec2(seconds * 1.3, -seconds * .7));
      shown = mix(behind * vec3(.35, .62, .85), shown * 1.4 + own * l * play * play * 1.2, .66) + (l * .55 + zenith * .5) * top + glow * 7.;
    } else if (kind == 23u || kind == 14u) {                                                          // crystals differ from cave to cave
      vec3 hue = .55 + .45 * cos(TURN * (noise(q * .0011) * 1.6 + vec3(.55, .33, .10)));
      float bright = float(b & 7u) / 7.;
      shown = own * hue * 1.5 * got + own * hue * (kind == 23u ? .30 + 1.1 * bright * bright : 1.2) * (.75 + .25 * sin(seconds * .8 + float(c.x) * .01));
    } else if (kind == 13u || kind == 24u) shown *= 1. + 6. * step(.93, hash(ivec3(c, int(seconds * 3.))));  // gold glitters
    else if (kind == 8u) { float crust = abs(noise(q * .030 + vec2(seconds * .30, seconds * .12)) + .5 * noise(q * .09 - seconds * .2) - .75); shown = own * (.35 + 3.4 * exp(-crust * 11.)) * 1.5; }
    else if (kind == 28u) shown += glow * (4. + 9. * noise(q * .06 - seconds * .1));
    else shown += glow * 4.5;
    sum += shown;
  }
  color = vec4(sum / float(many * many), 1.);
}`;

/** Grains in the air: a small square each, drawn out along its way as a camera would see it. */
const GRAIN = `#version 300 es
precision highp float; precision highp int; precision highp sampler2D;
layout(location = 0) in uvec2 place; layout(location = 1) in vec2 speed; layout(location = 2) in uvec2 what;
uniform vec4 frame; uniform float flip, least, stretch, only; uniform sampler2D colors, glows; out vec3 own, glow; out vec2 spot;
void main() {
  vec2 p = vec2(place) / 8., v = speed * 32. * stretch, corner = vec2(gl_VertexID & 1, gl_VertexID >> 1) - .5;
  own = texelFetch(colors, ivec2(what.x, 0), 0).rgb; glow = texelFetch(glows, ivec2(what.x, 0), 0).rgb;
  bool shown = what.y != 0u && (only < .5 || glow.r + glow.g + glow.b > 0.);
  float wide = max(1., least), long_ = length(v); vec2 along = long_ > .01 ? v / long_ : vec2(1., 0.);
  p += along * corner.x * (wide + long_) + vec2(-along.y, along.x) * corner.y * wide;
  spot = p; vec2 q = (p - frame.xy) * frame.zw * 2. - 1.;
  gl_Position = shown ? vec4(q.x, q.y * flip, 0., 1.) : vec4(2., 2., 2., 1.);
}`;

/** A grain in the picture is lit like all others. */
const GRAIN_PAINT = `${HEAD}
in vec3 own, glow; in vec2 spot; out vec4 color; uniform sampler2D light; uniform vec3 region; uniform vec2 lit;
void main() { color = vec4(own * (texture(light, (spot - region.xy) / (region.z * lit)).rgb * 1.1 + .02) + glow * 6., 1.); }`;

/** A grain in the light's scene only gives light. */
const GRAIN_LIGHT = `${HEAD}
in vec3 own, glow; in vec2 spot; out vec4 color; uniform float share;
void main() { color = vec4(glow * share, 0.); }`;

/** Soft round lights that are no cells: spells, flashes. */
const ORB = `#version 300 es
precision highp float;
layout(location = 0) in vec4 disc; layout(location = 1) in vec4 tint;
uniform vec4 frame; uniform float flip, seen; out vec2 at; out vec4 hue;
void main() {
  at = vec2(gl_VertexID & 1, gl_VertexID >> 1) * 2. - 1.; hue = vec4(tint.rgb * mix(1., disc.w, seen), tint.a);
  vec2 q = (disc.xy + at * disc.z - frame.xy) * frame.zw * 2. - 1.; gl_Position = vec4(q.x, q.y * flip, 0., 1.);
}`;
const ORB_PAINT = `${HEAD}
in vec2 at; in vec4 hue; out vec4 color; uniform float share;
void main() { float r = length(at); color = vec4(hue.rgb * (hue.a > 0. ? pow(max(0., 1. - r), 2.2) : smoothstep(1., .8, r)) * share, 0.); }`;

/** Figures: a piece of a sheet of pixel art each, on the same grid as the cells. */
const FIGURE = `#version 300 es
precision highp float;
layout(location = 0) in vec4 box; layout(location = 1) in vec4 piece; layout(location = 2) in vec4 robe;
uniform vec4 frame; out vec2 at, spot; flat out vec4 from; flat out vec4 dye;
void main() {
  at = vec2(gl_VertexID & 1, gl_VertexID >> 1); from = piece; dye = robe;
  spot = box.xy + at * box.zw; if (robe.w < 0.) at.x = 1. - at.x;
  vec2 q = (spot - frame.xy) * frame.zw * 2. - 1.; gl_Position = vec4(q.x, -q.y, 0., 1.);
}`;
const FIGURE_PAINT = `${HEAD}
in vec2 at, spot; flat in vec4 from, dye; out vec4 color; uniform sampler2D sheet, light; uniform vec3 region; uniform vec2 lit;
void main() {
  vec2 q = min(floor(at * from.zw), from.zw - 1.);
  vec4 c = texelFetch(sheet, ivec2(from.xy + q), 0); if (c.a < .5) discard;
  vec3 own = c.a < .8 ? c.r * abs(dye.rgb) * 1.6 : c.rgb * c.rgb;                                     // the robe has its own color
  // The light of the own staff is so near that it would leave nothing of the colors: more than so much does not count.
  vec3 l = texture(light, (spot - region.xy) / (region.z * lit)).rgb; l *= min(1., .75 / max(.001, max(l.r, max(l.g, l.b))));
  color = vec4(own * (l * 1.2 + .06) + (c.a > .97 ? abs(dye.rgb) * 3. : vec3(0.)), 1.);
}`;

/** Draws one world: its cells, its light and what flies in it. */
export class Lights {
  /** @param {import("./kit.mjs").Kit} kit What to draw with. */
  constructor(kit) {
    const { gl } = this.kit = kit;
    this.scene = kit.program(COVER, SCENE);
    this.cascade = kit.program(COVER, CASCADE);
    this.gather = kit.program(COVER, GATHER);
    this.paint = kit.program(COVER, PAINT);
    this.grain = kit.program(GRAIN, GRAIN_PAINT);
    this.spark = kit.program(GRAIN, GRAIN_LIGHT);
    this.orb = kit.program(ORB, ORB_PAINT);
    this.figure = kit.program(FIGURE, FIGURE_PAINT);
    const colors = new Float32Array(256 * 4), glows = new Float32Array(256 * 4);
    /** @param {string} hex A color as #rrggbb. @returns {number[]} The same as amounts of light. */
    const light = (hex) => [1, 3, 5].map((i) => (parseInt(hex.slice(i, i + 2), 16) / 255) ** 2.2);
    for (const [name, [dark, bright, glow, held]] of Object.entries(LOOKS)) for (let shade = 0; shade < 8; shade++) {
      const at = (KIND[name] * 8 + shade) * 4, t = shade / 7, a = light(dark), b = light(bright);
      for (let i = 0; i < 3; i++) { colors[at + i] = a[i] + (b[i] - a[i]) * t; glows[at + i] = glow[i] * (.8 + .4 * t); }
      glows[at + 3] = held;
    }
    this.colors = kit.texture(256, 1, [gl.RGBA16F, gl.RGBA, gl.FLOAT], { data: colors, nearest: true });
    this.glows = kit.texture(256, 1, [gl.RGBA16F, gl.RGBA, gl.FLOAT], { data: glows, nearest: true });
    [this.grains, this.grainAt] = this.stream([[0, 2, gl.UNSIGNED_SHORT, 0, true], [1, 2, gl.BYTE, 4, false], [2, 2, gl.UNSIGNED_BYTE, 6, true]], 8);
    [this.orbs, this.orbAt] = this.stream([[0, 4, gl.FLOAT, 0], [1, 4, gl.FLOAT, 16]], 32);
    [this.figures, this.figureAt] = this.stream([[0, 4, gl.FLOAT, 0], [1, 4, gl.FLOAT, 16], [2, 4, gl.FLOAT, 32]], 48);
    this.room = 0;
  }

  /**
   * Makes a buffer with one entry for every thing to draw.
   * @param {Array[]} fields Each with its number, its parts, their type, its place in an entry, and whether it stays a whole number.
   * @param {number} size The bytes of an entry.
   * @returns {[WebGLBuffer, WebGLVertexArrayObject]} The buffer, and how to read it.
   */
  stream(fields, size) {
    const { gl } = this.kit, buffer = gl.createBuffer(), how = gl.createVertexArray();
    gl.bindVertexArray(how);
    gl.bindBuffer(gl.ARRAY_BUFFER, buffer);
    for (const [at, parts, type, from, whole] of fields) {
      gl.enableVertexAttribArray(at);
      if (whole) gl.vertexAttribIPointer(at, parts, type, size, from);
      else gl.vertexAttribPointer(at, parts, type, type === gl.BYTE, size, from);
      gl.vertexAttribDivisor(at, 1);
    }
    gl.bindVertexArray(null);
    return [buffer, how];
  }

  /**
   * Makes the textures for a world of another size.
   * @param {number} w The world's width.
   * @param {number} h The world's height.
   * @param {number} fine The width of the light's own picture, a multiple of 64. Twice as much costs four times the time.
   */
  fit(w, h, fine) {
    const { kit } = this, { gl } = kit;
    if (this.cells) gl.deleteTexture(this.cells);
    for (const target of [this.map, ...(this.rays ?? []), this.lit]) kit.drop(target);
    this.cells = kit.texture(w, h, [gl.R8UI, gl.RED_INTEGER, gl.UNSIGNED_BYTE], { nearest: true });
    const lw = fine, lh = Math.round(fine * h / w / 64) * 64;
    [this.w, this.h, this.lw, this.lh] = [w, h, lw, lh];
    this.map = kit.target(lw, lh, { mips: true });
    this.rays = [kit.target(lw, lh), kit.target(lw, lh)];
    this.lit = kit.target(lw / 2, lh / 2);
  }

  /**
   * Copies a piece of the world to the graphics chip.
   * @param {Uint8Array} bytes Where the cells are.
   * @param {number} from The place of the piece's first cell in it.
   * @param {number} stride Bytes from one row to the next.
   * @param {number} x The piece's place in the world.
   * @param {number} y The piece's place in the world.
   * @param {number} w Its width.
   * @param {number} h Its height.
   */
  put(bytes, from, stride, x, y, w, h) {
    const { gl } = this.kit;
    gl.bindTexture(gl.TEXTURE_2D, this.cells);
    gl.pixelStorei(gl.UNPACK_ROW_LENGTH, stride);
    gl.texSubImage2D(gl.TEXTURE_2D, 0, x, y, w, h, gl.RED_INTEGER, gl.UNSIGNED_BYTE, bytes, from);
    gl.pixelStorei(gl.UNPACK_ROW_LENGTH, 0);
  }

  /**
   * Copies the list of flying grains.
   * @param {Uint8Array} bytes Where the list is.
   * @param {number} from Its place there.
   * @param {number} count How many entries it has.
   */
  fly(bytes, from, count) {
    const { gl } = this.kit;
    this.flying = count;
    if (!count) return;
    gl.bindBuffer(gl.ARRAY_BUFFER, this.grains);
    if (count > this.room) gl.bufferData(gl.ARRAY_BUFFER, (this.room = Math.max(count * 1.5 | 0, 65536)) * 8, gl.STREAM_DRAW);
    gl.bufferSubData(gl.ARRAY_BUFFER, 0, bytes, from, count * 8);
  }

  /**
   * Draws what is in one of the three buffers.
   * @param {object} program With which program.
   * @param {object} values Its uniforms.
   * @param {WebGLVertexArrayObject} how The way to read the buffer.
   * @param {number} count How many entries.
   */
  strew(program, values, how, count) {
    const { gl } = this.kit;
    if (!count) return;
    this.kit.use(program, values);
    gl.bindVertexArray(how);
    gl.drawArraysInstanced(gl.TRIANGLE_STRIP, 0, 4, count);
  }

  /**
   * Draws one picture into `kit.light`.
   * @param {object} picture What to draw: `x`, `y` (the picture's middle) and `wide` (cells across it), `seconds`, `pour`, `sky`,
   *   `wall`, `moon`, `shocks`, and as arrays of numbers `orbs` (8 each: place, radius, how much of it is seen; color, softness) and
   *   `figures` (12 each: box, piece of the sheet, color and the way it looks).
   */
  draw({ x, y, wide, seconds, pour, sky, wall, moon, shocks, orbs, figures, sheet }) {
    const { kit } = this, { gl } = kit, { lw, lh } = this, scale = wide / kit.w, tall = kit.h * scale;
    // The light's picture is a little larger than the screen, because a lamp just outside lights what is inside.
    const margin = wide > this.w * .98 ? 1.004 : 1.3, per = Math.max(wide * margin / lw, tall * margin / lh), region = [x - per * lw / 2, y - per * lh / 2, per];
    const world = [this.w, this.h], size = [lw, lh], cells = { cells: this.cells, world, pour }, frame = [region[0], region[1], 1 / (per * lw), 1 / (per * lh)];
    const many = orbs.length / 8;
    if (many) {
      gl.bindBuffer(gl.ARRAY_BUFFER, this.orbs);
      gl.bufferData(gl.ARRAY_BUFFER, new Float32Array(orbs), gl.STREAM_DRAW);
    }

    gl.disable(gl.BLEND);
    kit.cover(this.scene, { ...cells, glows: this.glows, region, fine: Math.min(8, Math.max(1, Math.ceil(per - .01))), seconds }, this.map);
    gl.enable(gl.BLEND);
    gl.blendFunc(gl.ONE, gl.ONE);
    const common = { colors: this.colors, glows: this.glows, frame, flip: 1 };
    this.strew(this.spark, { ...common, least: per, stretch: .7, only: 1, share: Math.min(1, 1 / per) }, this.grainAt, this.flying);
    this.strew(this.orb, { frame, flip: 1, seen: 0, share: per * .02 }, this.orbAt, many);
    gl.disable(gl.BLEND);
    gl.bindTexture(gl.TEXTURE_2D, this.map.texture);
    gl.generateMipmap(gl.TEXTURE_2D);
    for (let level = 5; level >= 0; level--) {
      kit.cover(this.cascade, { scene: this.map.texture, farther: this.rays[0].texture, wall, size, world, region, level, last: 5, ...sky }, this.rays[1]);
      this.rays.reverse();
    }
    kit.cover(this.gather, { from: this.rays[0].texture }, this.lit);

    const view = [x - wide / 2, y - tall / 2, scale], lit = { light: this.lit.texture, region, lit: size };
    kit.cover(this.paint, { ...cells, ...lit, ...sky, colors: this.colors, glows: this.glows, wall, scene: this.map.texture, view, screen: [kit.w, kit.h], moon, seconds, shocks }, kit.light);
    const seen = { frame: [view[0], view[1], 1 / wide, 1 / tall], flip: -1 };
    this.strew(this.grain, { ...common, ...lit, ...seen, least: scale, stretch: .45, only: 0 }, this.grainAt, this.flying);
    if (figures.length) {
      gl.bindBuffer(gl.ARRAY_BUFFER, this.figures);
      gl.bufferData(gl.ARRAY_BUFFER, new Float32Array(figures), gl.STREAM_DRAW);
      this.strew(this.figure, { ...lit, ...seen, sheet }, this.figureAt, figures.length / 12);
    }
    gl.enable(gl.BLEND);
    this.strew(this.orb, { ...seen, seen: 1, share: 1 }, this.orbAt, many);
    gl.disable(gl.BLEND);
  }
}
