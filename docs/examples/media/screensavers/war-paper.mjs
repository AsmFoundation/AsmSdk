/**
 * The paper of The Folding War, and everything that lies on it: the ground and the river, up to a million painted figures, the
 * strokes of the heroes' swords, arrows, smoke, clouds of gold leaf, and at the end the folding screen itself, which stands in
 * a dark room.
 *
 * Lengths are paper units, and y points down. The whole paper is 16384 wide and 8192 high.
 */
import { COVER, HEAD, smooth } from "./kit.mjs";
import { SLICES } from "./war-dragon.mjs";
import { Brush, LIVE, paintAtlas, paintHero, thing } from "./war-paint.mjs";

/** The size of the paper. */
export const WIDE = 16384, HIGH = 8192;
/** @param {number} x A place. @returns {number} Where the river's middle is there, as in the shaders. */
export const riverAt = (x) => 4096 - 1500 * Math.sin((x - 8192) * .000402766) + 130 * Math.sin(x * .0021 + 1) + 38 * Math.sin(x * .0089);
/** @param {number} x A place. @returns {number} How far the river's shore is from its middle there, as in the shaders. */
export const shoreAt = (x) => 84 + 24 * Math.sin(x * .0013) + 5 * Math.sin(x * .031) + 3 * Math.sin(x * .083);
/** The clouds are bars with round ends, 38 units apart and 15 from row to row, or four, sixteen or sixty-four times as large. */
const BAR = [38, 15], ACROSS = 48, DOWN = 64;
/** How many strokes, splashes and arrows there can be at once. */
export const STROKES = 96, SPLASHES = 512, ARROWS = 16384;
/** How many bridges the river has, and how long they are. */
export const BRIDGES = 9, SPAN = 214.5;

/** What all shaders know about the paper. Colors are mixed as a painter mixes them, and drawn as light. */
const PAPER = `
uniform vec4 view; uniform float now, dot_;   // the part of the paper that is shown (left, top, width, height), the time, and how many units a pixel is
vec3 light(vec3 c) { return pow(max(c, 0.), vec3(2.2)); }
vec4 spot(vec2 p) { return vec4((p - view.xy) / view.zw * vec2(2., -2.) + vec2(-1., 1.), 0., 1.); }
// How far a place is from the middle of the river; the river is an S across the whole paper. SHORE is half its width.
float river(vec2 p) {
  float a = (p.x - 8192.) * .000402766, y = 4096. - 1500. * sin(a) + 130. * sin(p.x * .0021 + 1.) + 38. * sin(p.x * .0089), s = -.60415 * cos(a) + .273 * cos(p.x * .0021 + 1.) + .338 * cos(p.x * .0089);
  return (p.y - y) / sqrt(1. + s * s);
}
float shore(vec2 p) { return 84. + 24. * sin(p.x * .0013) + 5. * sin(p.x * .031) + 3. * sin(p.x * .083); }
// Something that is there at any scale: fine marks for a view from near by, and larger ones the farther away one is. DUST gets as fine as one likes, SCALES stays what it is up close.
#define SCALES(name, size, mark) float name(vec2 p) { float l = log2(max(1., dot_ / .30)), k = floor(l), f = l - k, a = size * exp2(k); return mix(mark(p / a), mark(p / (a * 2.) + 31.7), f); }
#define DUST(name, size, mark) float name(vec2 p) { float l = log2(dot_ / .30), k = floor(l), f = l - k, a = size * exp2(k); return mix(mark(p / a), mark(p / (a * 2.) + 31.7), f); }
`;

/** The ground: gold dust on ochre and moss, hills with an inked edge, a river and a sea in azurite. */
const GROUND = `${HEAD}${PAPER}
in vec2 at; out vec4 color; uniform vec3 soil, moss, water, hill; uniform float snow;
// Flakes of gold leaf, cut square and sprinkled over the wet paper: each lies as it fell.
float speck(vec2 p) { vec2 c = floor(p); float h = hash(ivec2(c)); if (h < .95) return 0.; vec2 q = turned(h * 977.) * (p - c - .5); return step(max(abs(q.x), abs(q.y) * 1.25), .12 + .26 * fract(h * 331.)); }
DUST(dust, 2.1, speck)
// Tufts of grass, three strokes each.
float tuft(vec2 p) {
  vec2 cell = floor(p), q = p - (cell + .25 + .5 * vec2(hash(ivec2(cell)), hash(ivec2(cell) + 9))); float d = 1.;
  for (float i = -1.; i <= 1.; i++) { vec2 e = vec2(i * .14, -.27 + abs(i) * .05); float t = clamp(dot(q, e) / dot(e, e), 0., 1.); d = min(d, length(q - e * t) / (.029 * (1.2 - t))); }
  return (1. - smoothstep(.6, 1., d)) * step(.45, hash(ivec2(cell) + 3));
}
SCALES(grass, 19., tuft)
float mottled(vec2 p) { return fbm(p); }
DUST(fine_, 15., mottled)
SCALES(broad_, 130., mottled)
void main() {
  vec2 p = view.xy + vec2(at.x, 1. - at.y) * view.zw; float land = fbm(p / 1700. + 4.), broad = broad_(p) * .6 + land * .4, fine = fine_(p);
  vec3 c = mix(soil, moss, smoothstep(.40, .66, broad + .12 * (fine - .5))); c *= .88 + .24 * fine;
  c = mix(c, vec3(.96, .80, .44) * mix(vec3(1.), soil + .25, .3), dust(p) * .70);
  c = mix(c, moss * .45, grass(p) * smoothstep(.38, .55, broad) * .85);
  // Fields and paths, seen only from far away: long bands of another tone.
  c *= 1. + .10 * smoothstep(.55, .62, noise(p / vec2(900., 210.) + 7.)) - .08 * smoothstep(.55, .62, noise(p / vec2(620., 260.) + 40.));
  // The river and the sea: a pale shore, deep blue, and lines of white that the current draws.
  float d = river(p), edge = abs(d) - shore(p); vec2 e = (p - vec2(16700., 8500.)) / vec2(3500., 1700.); float coast = (length(e) - 1. + .10 * (fbm(p / 420.) - .5)) * 1500.; bool sea = coast < edge; edge = min(edge, coast);
  float line = max(1., dot_ * 1.1); c = mix(c, soil * 1.12, smoothstep(16. + 6. * line, 1., edge) * .8);
  float scale = max(1., dot_ / .8), along = p.x / scale, across = d / scale; vec3 blue = mix(mix(water, vec3(.62, .76, .74), .55), water, smoothstep(-1., -17. - 6. * line, edge)) * (.88 + .24 * fine);
  if (sea) { // waves as on a kimono: scales of circles
    vec2 q = p / (30. * scale); float m = 1.; for (float j = 0.; j < 3.; j++) { vec2 r = q + vec2(mod(floor(q.y * 2. + j), 2.) * .5, 0.), o = vec2(fract(r.x) - .5, (floor(q.y * 2. + j) + 1.) * .5 - q.y); float l = length(o); if (l < .5) { m = smoothstep(.03, .07, abs(fract(l * 6. - now * .05) - .5) * .16 + .02 * step(.47, l)); break; } } blue = mix(vec3(.80, .88, .86), blue, mix(m, 1., .45));
  } else { float lines = sin((across * .55 + 3.2 * sin(along * .035 - now * .8) + 1.4 * sin(along * .11 - now * 1.7)) * 1.05 + 1.2); blue = mix(blue, vec3(.80, .88, .86), smoothstep(.93, .995, lines) * .55); }
  c = mix(c, blue, smoothstep(line, -line, edge)); c = mix(c, vec3(.18, .16, .15), smoothstep(line * 1.6, line * .4, abs(edge)) * .55);
  // Hills frame the paper above and below: a dark crest that fades downwards, as the old painters washed it.
  for (int i = 0; i < 11; i++) {
    float h = hash(float(i) + .5), k = hash(float(i) * 3.7 + 1.); bool up = i < 7; vec2 o = up ? vec2(float(i) * 2600. - 200. + 900. * h, 760. - 330. * k) : vec2(float(i - 7) * 2100. - 500. + 700. * h, 8620. - 260. * k), size = up ? vec2(1500. + 900. * k, 640. + 420. * h) : vec2(1700., 640. + 260. * h);
    float x = (p.x - o.x) / size.x, crest = o.y - size.y * exp(-x * x * 3.2) * (1. + .22 * (fbm(vec2(p.x / 260., float(i) * 9.)) - .5) + .05 * (noise(vec2(p.x / 34., float(i))) - .5)) + size.y * .22, down = p.y - crest;
    if (down < -line * 2. || abs(x) > 1.6) continue;
    vec3 green = mix(hill, mix(soil, moss, .4), smoothstep(0., size.y * .62, down + 90. * (fine - .5))); green = mix(green, vec3(.93, .93, .91), snow * smoothstep(.30, .52, noise(p / 90.) + .4 - down / size.y * .8));
    float there = smoothstep(-line, line, down) * smoothstep(size.y * 1.1, size.y * .5, down); c = mix(c, green, there * (up || p.y > crest ? 1. : 0.)); c = mix(c, vec3(.10, .09, .07), smoothstep(line * 2.2, line * .5, abs(down)) * .75);
  }
  color = vec4(light(c), 1.);
}`;

/** What a figure needs from the painter's table: its place in the atlas, its feet, and the pigment of its clan. */
const FIGURE = `
uniform sampler2D table, palette; uniform float big; out vec2 at; flat out vec4 room, mean_; flat out vec4 clan; flat out int number; flat out float away;
// Where a corner of figure n is, seen from its feet. way is 1 or -1, turn_ in radians.
vec2 corner_(int n, float way, float turn_) {
  vec4 r = texelFetch(table, ivec2(n, 0), 0), f = texelFetch(table, ivec2(n, 1), 0); vec2 k = vec2(gl_VertexID & 1, gl_VertexID >> 1), p = k * r.zw / f.z - f.xy; p.x *= way; at = r.xy + k * r.zw; room = vec4(r.xy + .5, r.xy + r.zw - .5); mean_ = texelFetch(table, ivec2(n, 2), 0); number = n;
  // Farther away a figure is only a touch of the brush, and a soldier one of nearly pure pigment. No two are quite alike.
  away = smoothstep(11., 3.6, max(r.w, r.z * .7) / f.z * big / dot_) * .85; if (n < 80) mean_.rgb = mix(mean_.rgb, vec3(1., 0., 1.) * mean_.a, .66) * (.80 + .40 * hash(float(gl_InstanceID)));
  if (turn_ != 0.) p = turned(turn_) * (p + vec2(0., 6.)) - vec2(0., 6.);
  return p * big;
}`;

/**
 * The mean color of each figure in the atlas, one pixel for each, multiplied by how much of the paper it covers. Whoever is only a few
 * pixels large on the screen is painted with it, or a crowd would flicker.
 */
const MEAN = `${HEAD}
out vec4 color; uniform sampler2D atlas, table;
void main() {
  vec4 r = texelFetch(table, ivec2(gl_FragCoord.x, 0), 0), sum = vec4(0.);
  // 48 by 48 places, from that smaller copy of the atlas in which a pixel is about as large as a step.
  float fine = max(0., log2(max(r.z, r.w) / 48.));
  for (int y = 0; y < 48; y++) for (int x = 0; x < 48; x++) sum += textureLod(atlas, (r.xy + (vec2(x, y) + .5) / 48. * r.zw) / vec2(textureSize(atlas, 0)), fine);
  sum /= 2304.;
  // A touch of the brush is denser than the mean of a figure and the air around it.
  color = sum.a > 0. ? sum * min(1., sum.a * 2.1) / sum.a : vec4(0.);
}`;

/** Soldiers, trees and banners: the module's list, eight bytes for each. */
const CROWD = `${HEAD}${PAPER}${FIGURE}
layout(location = 0) in vec2 place; layout(location = 1) in uint look; uniform vec4 frame, bridges[${BRIDGES}]; out float dry;
void main() {
  int n = int(look & 127u); float high = float((look >> 14) & 127u), fade = float(look >> 27) / 31.;
  vec2 p = corner_(n, (look & 128u) != 0u ? -1. : 1., float((look >> 21) & 63u) * .098175), feet = frame.xy + place * frame.zw;
  clan = vec4(texelFetch(palette, ivec2((look >> 8) & 63u, 0), 0).rgb, fade); dry = 1.;
  // Whoever stands in the river stands deeper, and what is under water is not painted.
  if (n < 80 && high < 1.) {
    float deep = smoothstep(4., -26., abs(river(feet)) - shore(feet)) * (n > 63 ? 5. : 3.4);
    // Unless there is a bridge under the feet: that one is arched.
    if (deep > .1) for (int i = 0; i < ${BRIDGES}; i++) { float t = 1. - (feet.y - bridges[i].y) / bridges[i].z; if (t > 0. && t < 1. && abs(feet.x - bridges[i].x - 16.5 * (t - .5)) < 23.) { deep = 0.; p.y -= 24.7 * sin(t * 3.14159); } }
    if (deep > .1) { p.y += deep; dry = -p.y; }
  }
  gl_Position = fade > 0. ? spot(feet + p - vec2(0., high)) : vec4(2., 2., 2., 1.);
}`;
const CROWD_PAINT = `${HEAD}${PAPER}
in vec2 at; in float dry; flat in vec4 room, mean_; flat in vec4 clan; flat in int number; flat in float away; out vec4 color; uniform sampler2D atlas, alive; uniform vec3 wash, fire; uniform float live;
void main() {
  if (dry < 0.) discard;
  vec2 q = clamp(at, room.xy, room.zw); vec4 t; if (float(number) >= live) t = texture(alive, q / vec2(textureSize(alive, 0))); else t = texture(atlas, q / vec2(textureSize(atlas, 0)));
  t = mix(t, vec4(mean_.rgb * (number < 80 ? mix(1.16, .50, smoothstep(.40, .95, (at.y - room.y) / (room.w - room.y))) : 1.), mean_.a), away); if (t.a < .01) discard;   // light above, dark at the feet: that shows the ranks
  vec3 c = t.rgb / t.a; float mine = clamp(min(c.r, c.b) - c.g, 0., 1.); c = c - vec3(mine, 0., mine) + mine * clan.rgb;
  // Pigment is ground stone: it lies in grains, and the brush leaves some of the paper free.
  vec2 g = at * .085; c *= .93 + .16 * noise(g * 3.1) - .05 * noise(g * 11.); float a = t.a * clan.a;
  bool burns = any(equal(vec3(number), fire));
  color = vec4(light(c * (burns ? max(wash, vec3(1.12)) : wash)), 1.) * a;
}`;

/** Smoke, flames and whatever else is not in the module's list: eight numbers each. */
const LOOSE = `${HEAD}${PAPER}${FIGURE}
layout(location = 0) in vec4 place; layout(location = 1) in vec4 look; out float dry;   // x, y, size, figure; how much, turn, color, way
void main() { vec2 p = corner_(int(place.w), look.w, look.y); away = 0.; clan = vec4(texelFetch(palette, ivec2(int(look.z), 0), 0).rgb, look.x); dry = 1.; gl_Position = spot(place.xy + p * place.z); }`;

/** The light around a fire at night. It multiplies what is painted there, as light does: added on top, it would lie before the figures like fog. */
const GLEAM = `${HEAD}${PAPER}
layout(location = 0) in vec4 place; out vec2 q; flat out float self;   // where, how far it shines, a number of its own
void main() { q = vec2(gl_VertexID & 1, gl_VertexID >> 1) * 2. - 1.; self = place.w; gl_Position = spot(place.xy + q * vec2(1., .74) * max(place.z, dot_ * 5.)); }`;
const GLEAM_PAINT = `${HEAD}${PAPER}
in vec2 q; flat in float self; out vec4 color;
void main() { float r = dot(q, q), flicker = .78 + .22 * noise(vec2(now * 6. + self * 90., self * 40.)); if (r > 1.) discard; color = vec4(vec3(2.1, 1.12, .30) * exp(-r * 3.4) * (1. - r) * flicker, 0.); }`;

/** Strokes of the brush. A cut is a piece of a ring, a leap a straight line; both run dry towards their end. */
const STROKE = `${HEAD}${PAPER}
layout(location = 0) in vec4 place; layout(location = 1) in vec4 look; layout(location = 2) in vec4 ink;   // where, which way, how far it sweeps (an angle, or a length); radius (0 for a line), width, when it began, a number of its own; its color, and 1 when nothing of it is black
out vec2 q; flat out vec4 place_, look_, ink_;
void main() {
  vec2 corner = vec2(gl_VertexID & 1, gl_VertexID >> 1) * 2. - 1., p; place_ = place; look_ = look; ink_ = ink;
  if (look.x > 0.) { q = corner * (look.x + look.y * 1.6); p = place.xy + q * vec2(1., .74); }
  else { q = vec2((corner.x * .5 + .5) * (place.w + 16.) - 8., corner.y * look.y * 1.5); p = place.xy + turned(place.z) * q; }
  gl_Position = now - look.z > 1.4 || look.z <= 0. ? vec4(2., 2., 2., 1.) : spot(p);
}`;
const STROKE_PAINT = `${HEAD}${PAPER}
in vec2 q; flat in vec4 place_, look_, ink_; out vec4 color;
void main() {
  float age = now - look_.z, along, across; if (age < 0.) discard;
  if (look_.x > 0.) { float a = atan(q.y, q.x) - place_.z; a = mod(a + 3.14159, TURN) - 3.14159; along = a / place_.w + .5; across = (length(q) - look_.x * (1.04 - .12 * along)) / look_.y; }
  else { along = q.x / place_.w; across = q.y / look_.y; }
  if (along < 0. || along > min(1., age / .10)) discard;
  float broad = pow(sin(3.14159 * clamp(along * .98 + .008, 0., 1.)), .55) * (1.15 - .55 * along), d = across / broad;
  // Single hairs of the brush: they lose their ink one after the other.
  float hair = noise(vec2(d * 9. + look_.w * 50., along * 2.2 + look_.w * 9.)), rough = noise(vec2(along * 30., d * 4. + look_.w * 20.));
  float body = 1. - smoothstep(.72, 1., abs(d) + .34 * (rough - .4)), left = smoothstep(.0, .22, hair - .72 * along * along - .10 + .25 * (1. - along) - age * .30);
  float much = body * left * (1. - smoothstep(.45, 1.3, age));
  vec3 c = mix(vec3(.075, .045, .040), ink_.rgb, max(ink_.w, smoothstep(.10, .55, d) * .92)); color = vec4(light(c), 1.) * much;
}`;

/** Splashes of red ink on the paper. */
const SPLASH = `${HEAD}${PAPER}
layout(location = 0) in vec4 place; layout(location = 1) in vec4 look; out vec2 q; flat out vec2 self;          // where, how large, a number of its own; which way it was thrown, when
void main() { q = (vec2(gl_VertexID & 1, gl_VertexID >> 1) * 2. - 1.) * vec2(2.4, 1.); self = vec2(place.w, now - look.y); vec2 p = place.xy + (turned(look.x) * q) * vec2(1., .62) * place.z; gl_Position = look.y <= 0. || self.y > 14. ? vec4(2., 2., 2., 1.) : spot(p); }`;
const SPLASH_PAINT = `${HEAD}${PAPER}
in vec2 q; flat in vec2 self; out vec4 color;
void main() {
  // One large drop, and small ones that flew on.
  float r = length(q * vec2(.75, 1.15) + vec2(.9, 0.)), a = atan(q.y, q.x + .9), drop = 1. - smoothstep(.50, .56, r + .22 * noise(vec2(a * 2.6 + self.x * 40., self.x * 9.)));
  for (float i = 0.; i < 5.; i++) { float h = hash(self.x * 91. + i); vec2 o = vec2(-.2 + 2.3 * h, (hash(self.x * 17. + i * 3.) - .5) * 1.1); drop = max(drop, 1. - smoothstep(.0, .05, length((q - o) * vec2(.6, 1.)) - .05 - .16 * hash(self.x + i * 7.) * (1. - h * .6))); }
  float there = drop * .84 * smoothstep(14., 8., self.y); color = vec4(light(mix(vec3(.62, .10, .07), vec3(.45, .06, .05), smoothstep(.2, .5, r))), 1.) * there;
}`;

/** Arrows: short strokes that follow an arc. */
const ARROW = `${HEAD}${PAPER}
layout(location = 0) in vec4 way; layout(location = 1) in vec2 time; out float along;                          // from where to where; when it was shot and how long it flies
void main() {
  float t = (now - time.x) / time.y; vec2 v = way.zw - way.xy; float high = 14. + length(v) * .20;
  vec2 p = way.xy + v * t - vec2(0., 9. * (1. - t) + 4. * high * t * (1. - t)), dir = normalize(v + vec2(0., 9. - 4. * high * (1. - 2. * t))), corner = vec2(gl_VertexID & 1, gl_VertexID >> 1) - .5; along = corner.x;
  p += dir * corner.x * 9. + vec2(-dir.y, dir.x) * corner.y * max(.5, dot_ * 1.1); gl_Position = t < 0. || t > 1. || time.y == 0. ? vec4(2., 2., 2., 1.) : spot(p);
}`;
const ARROW_PAINT = `${HEAD}${PAPER}
in float along; out vec4 color; uniform vec3 wash; void main() { color = vec4(light((along < -.36 ? vec3(.90, .86, .76) : vec3(.16, .09, .06)) * wash), 1.); }`;

/**
 * The body of a dragon, a ribbon of slices from its tail to its head, so that the head lies on top when it crosses itself. The
 * same ribbon paints the shadow on the field and the whiskers.
 */
const DRAGON = `${HEAD}${PAPER}
uniform sampler2D slices; uniform float row, kind; out vec2 q; out float half_, roll; flat out int unused;   // kind: 0 the body, 1 its shadow, 2 a whisker
void main() {
  int many = textureSize(slices, 0).x, i = many - 1 - (gl_VertexID >> 1); vec4 a = texelFetch(slices, ivec2(i, int(row)), 0); vec2 way = texelFetch(slices, ivec2(max(0, i - 1), int(row)), 0).xy - texelFetch(slices, ivec2(min(many - 1, i + 1), int(row)), 0).xy; way /= max(1e-3, length(way)); unused = 0;
  // It keeps its back up, so the ridge is at the upper outline when it flies to a side, and in the middle when it flies up or down.
  roll = -1.25 * way.x; half_ = a.z; float room = kind > 1.5 ? 1.2 : 1.75, side = float(gl_VertexID & 1) * 2. - 1.; q = vec2(a.w, side * room);
  vec2 p = a.xy + vec2(-way.y, way.x) * side * room * a.z; if (kind > .5 && kind < 1.5) p += vec2(120., 330.); gl_Position = spot(p);
}`;
const DRAGON_PAINT = `${HEAD}${PAPER}
in vec2 q; in float half_, roll; flat in int unused; out vec4 color; uniform float kind; uniform vec3 hide, fins, wash;
// How far a place is from the middle of the scale that lies on top there. Each scale covers the roots of the next row towards the tail, so the row nearer to the head is asked first.
float scale_(vec2 p) { for (float i = 1.; i > -1.5; i--) { float line = floor(p.x) - i, x = p.x - line, d = length(vec2((x - .25) * .42, fract(p.y + .5 * mod(line, 2.)) - .5)); if (d < .56) return d; } return .5; }
void main() {
  float t = q.y, s = q.x, px = dot_ / half_;
  if (kind > 1.5) { float a = smoothstep(1. + px, 1. - px, abs(t)); color = vec4(light(mix(vec3(.12, .07, .04), vec3(.93, .72, .28), smoothstep(.75, .45, abs(t))) * wash), 1.) * a; return; }
  if (kind > .5) { color = vec4(0., 0., 0., .34 * smoothstep(1.7, .55, abs(t)) * smoothstep(0., 400., s)); return; }
  // The angle around the body, seen from its ridge. Scales cover the back and the sides, and plates the belly.
  float a = asin(clamp(t, -1., 1.)), b = a - roll, round_ = cos(a), out_ = abs(t) - 1.; vec3 c;
  // From far away the scales are painted larger, or they would become one flat color.
  float l = log2(max(1., dot_ / 1.9)), k = floor(l), size = exp2(k), fine = clamp(1.9 - dot_ * .16, .45, 1.); vec2 p = vec2(s / 24., b * half_ / 27.) / size; float d = mix(scale_(p), scale_(p * .5), smoothstep(.35, .65, l - k));
  float rim = smoothstep(.39, .47, d) * fine; c = hide * mix(.62, 1.22, smoothstep(.05, .45, d) * fine + .5 * (1. - fine)); c = mix(c, vec3(.92, .70, .25), rim * .88); c = mix(c, hide * .22, smoothstep(.50, .55, d) * fine);
  float belly = smoothstep(1.62, 1.72, abs(b)); vec3 plate = vec3(.93, .84, .62) * (.80 + .25 * fract(s / 38.)); plate = mix(plate, vec3(.42, .22, .10), smoothstep(.93, .97, fract(s / 38.)) * .8 * fine); c = mix(c, plate, belly); c = mix(c, vec3(.12, .06, .04), smoothstep(.05, .02, abs(abs(b) - 1.67)) * .8);
  c *= .52 + .56 * pow(max(0., round_), .55);                                                      // round, as ink washes make things round
  float there = smoothstep(px, -px, out_), ink = smoothstep(.09 + px * 1.6, .05, -out_) * there;
  // Fins stand on the ridge, flames of red with a golden edge that point to the tail.
  float ridge = sin(roll), up = (t - ridge) * sign(ridge), u = fract(s / 74.), tip = pow(1. - u, .8) * (1. - pow(1. - u, 9.)) * .74 * smoothstep(0., 300., s) * smoothstep(.30, .80, abs(ridge)); float fin = smoothstep(px, -px, up - tip) * step(-.02, up), edge = smoothstep(.13 + px, .05, tip - up) * fin;
  if (up > 0. && tip > .04) { vec3 flame = mix(fins, vec3(.96, .74, .28), smoothstep(.25, .95, up / tip)); c = mix(c, flame, fin); ink = max(ink * (1. - fin), edge); there = max(there, fin); }
  c = mix(c, vec3(.10, .055, .035), ink * .92);
  color = vec4(light(c * wash), 1.) * there;
}`;

/** Petals, leaves, snow or fireflies between the paper and the eye. They need no list: each follows from its number. */
const PETAL = `${HEAD}${PAPER}
uniform vec2 shape; uniform float kind, many; out vec2 q; flat out float self; out float glow;
void main() {
  float n = float(gl_InstanceID), a = hash(n * 1.31 + 1.), b = hash(n * 2.17 + 3.), c = hash(n * 3.71 + 5.), near = .5 + c * c * 1.8, t = now * (.030 + .03 * b) * (kind > 2.5 ? .25 : 1.) * near; self = hash(n + .5);
  vec2 o = vec2(fract(a + t * (kind > 1.5 ? .35 : 1.05) + .03 * sin(now * .7 + n)), fract(b + t * (kind > 2.5 ? -.3 : .9) + .02 * cos(now * .9 + n * 2.))) * 1.2 - .1;
  float turn_ = now * (1. + 2. * a) * (kind > 1.5 ? .3 : 1.) + n, flat_ = kind > 1.5 ? 1. : .35 + .65 * abs(cos(now * (1.3 + b) + n)); q = vec2(gl_VertexID & 1, gl_VertexID >> 1) * 2. - 1.;
  vec2 p = turned(turn_) * (q * vec2(1., flat_)) * near * .0125 * (kind > 1.5 ? .55 : 1.); p.x *= shape.y / shape.x; glow = .5 + .5 * sin(now * (1. + 2. * b) + n * 5.);
  gl_Position = n < many ? vec4((o + p) * vec2(2., -2.) + vec2(-1., 1.), 0., 1.) : vec4(2., 2., 2., 1.);
}`;
const PETAL_PAINT = `${HEAD}${PAPER}
in vec2 q; flat in float self; in float glow; out vec4 color; uniform float kind; uniform vec3 petal, wash;
void main() {
  float r = length(q), a = atan(q.y, q.x), d;
  if (kind > 2.5) { float g = exp(-r * r * 6.) * glow; color = vec4(light(vec3(.95, .98, .45)) * g * 1.6, 0.); return; }                                            // a firefly only gives light
  if (kind > 1.5) d = r - .62;                                                                     // snow
  else if (kind > .5) { float tip = 1. - abs(fract(a * 5. / TURN + .5) - .5) * 2.; d = min(r - (.24 + .74 * pow(tip, 1.25) * (.72 + .28 * cos(a))), max(abs(q.y) - .035, max(q.x, -q.x - .95))); }     // a leaf of maple, with its stem
  else d = length(q * vec2(1., 1.55)) - .72 + .30 * smoothstep(.25, .0, abs(q.y)) * step(0., q.x); // a petal of cherry, with its notch
  float there = smoothstep(.06, -.06, d); if (there <= 0.) discard;
  vec3 c = petal * (.82 + .36 * self) * mix(1., .72, smoothstep(.12, .0, abs(q.y)) * step(kind, 1.5) * .8); color = vec4(light(c * wash), 1.) * there * .96;
}`;

/** The clouds: bars of gold leaf with round ends that grow together, with a raised edge and a shadow on the field. */
const CLOUD = `${HEAD}${PAPER}
in vec2 at; out vec4 color; uniform sampler2D thick; uniform vec4 level; uniform vec2 lamp; uniform vec3 leaf, clay, wash; uniform float page;   // level: how many times as large, the first column and row in the table, how much of it is there
// How far a place is outside the clouds; negative inside. An unbroken distance keeps the edge equally wide everywhere.
// The gap tells how open the clouds are nearby: only there an edge is drawn, or a closed bank would look like planks.
float cloud(vec2 p, out float gap) {
  float best = 99., row = floor(p.y / ${BAR[1]}. + .5); gap = 0.;
  for (float j = -2.; j <= 2.; j++) {
    float y = row + j, shift = mod(y, 2.) * .5, column = floor(p.x / ${BAR[0]}. - shift + .5);
    for (float i = -2.; i <= 2.; i++) {
      vec2 o = vec2(column + i, y), off = p / vec2(${BAR[0]}., ${BAR[1]}.) - o - vec2(shift, 0.); float v = texelFetch(thick, clamp(ivec2(o - level.yz), ivec2(0), ivec2(${ACROSS - 1}, ${DOWN - 1})) + ivec2(0, int(page) * ${DOWN}), 0).r; gap = max(gap, (1. - v) * smoothstep(1.9, .6, length(off))); if (v < .02) continue;
      float h = hash(ivec2(o) + 5), k = fract(h * 7.); vec2 e = p - (o + vec2(shift, 0.)) * vec2(${BAR[0]}., ${BAR[1]}.) - vec2(16. * (h - .5) + 3. * sin(now * .12 + h * 40.), 3. * (k - .5));
      e.x = max(abs(e.x) - (15. + 17. * k) * v, 0.); best = min(best, length(e) - (11.5 + 3.5 * h) * v);
    }
  }
  return best;
}
void main() {
  vec2 paper = view.xy + vec2(at.x, 1. - at.y) * view.zw, p = paper / level.x; float px = dot_ / level.x, gap, unused, d = cloud(p, gap); if (d > 30.) discard;
  float below = cloud(p - vec2(4., 7.), unused), there = smoothstep(px, -px, d), relief = .13 + .87 * smoothstep(.05, .5, gap);
  // Leaves of gold, 34 units square, laid by hand: hardly two have the same tone or lie quite flat, and their seams are double.
  vec2 g = (p + 2. * vec2(noise(p * .03), noise(p * .03 + 7.))) / 34., cell = floor(g), f = g - cell; float tone = hash(ivec2(cell) + 2), tilt = hash(ivec2(cell) + 77), seam = min(min(f.x, 1. - f.x), min(f.y, 1. - f.y));
  float shine = exp(-pow((at.x - lamp.x) * 1.7 + (at.y - lamp.y) * .7 + (tilt - .5) * .55, 2.) * 9.);
  vec3 gold = leaf * (.72 + .24 * tone + .30 * fbm(p * .055)); gold += (leaf * .22 + vec3(.21, .20, .15)) * shine * (.45 + .75 * tone); gold *= 1. + .10 * smoothstep(.05, .02, seam) - .08 * fbm(p * .6);
  gold = mix(gold, clay, smoothstep(.69, .80, fbm(p / 11. + 30.)) * .5);                           // worn through to the red clay
  // Two raised lines follow the edge, as if squeezed from a tube before the leaf was laid, and catch the light from the upper left.
  vec2 up = normalize(vec2(dFdx(d), -dFdy(d)) + 1e-5); float side = dot(up, normalize(vec2(-.6, -.8)));
  for (float k = 0.; k < 2.; k++) { float e = (d + 2.6 + k * 4.6) / 1.5; gold += (leaf * .34 + .05) * side * -e * exp(-e * e) * 1.9 * (1. - .35 * k) * relief; gold *= 1. - .16 * relief * exp(-pow(abs(e) - 1.5, 2.) * 6.); }
  gold = mix(gold, clay * .5, smoothstep(max(1.2, px * 1.5), .4, abs(d + .2)) * .92);
  float shadow = smoothstep(5., -8., below) * .55; color = vec4(light(gold * mix(vec3(1.), wash, .35)) * there, max(there, shadow)) * level.w;
}`;

/** What time has done to the paper, and the folds: each panel stands at an angle, so it is lit a little differently. This multiplies what is there. */
const AGE = `${HEAD}${PAPER}
in vec2 at; out vec4 color; uniform float folds;
float fiber(vec2 p) { return fbm(p * vec2(.35, 1.)) * .6 + noise(p * vec2(.16, 3.4)) * .4; }
DUST(fibers, 1.6, fiber)
void main() {
  vec2 p = view.xy + vec2(at.x, 1. - at.y) * view.zw; float x = p.x / ${WIDE}. * 6., f = fract(x), side = mod(floor(x), 2.), lit = mix(1.05 - .16 * f * f, .92 + .13 * f, side), crease = smoothstep(.010, .001, min(f, 1. - f));
  float aged = .955 + .10 * fibers(p); color = vec4(vec3(aged) * mix(1., lit * (1. - .55 * crease), folds), 1.);
}`;

/** The floor of the room, polished boards, lit by the lamp. A panel's reflection lies on it. */
const WOOD = `
const vec3 DARK = vec3(.0032, .0028, .0034);
vec3 wood(vec3 p, vec3 lamp, float now) {
  vec3 to = lamp - p; float far = length(to), board = p.x * 5.5, seam = smoothstep(.02, .0, abs(fract(board) - .5) - .485), vein = fbm(vec2(p.x * 22. + floor(board) * 7., p.z * 1.6));
  vec3 c = mix(vec3(.040, .022, .013), vec3(.075, .040, .022), vein) * (1. - .7 * seam) * (max(0., to.y / far) / (.35 + far * far * .42) * 2.4 * (.94 + .06 * noise(vec2(now * 7., 1.)))) * vec3(1., .8, .54);
  return mix(DARK, c, smoothstep(6.5, 1.5, length(p.xz)));
}`;
/** The room: six panels of the screen on a dark floor, and one lamp. */
const PANEL = `${HEAD}
uniform mat4 lens; uniform vec4 stand[7]; uniform float mirror, panel; out vec2 at; out vec3 spot_; flat out vec3 side_; flat out float which;
void main() {
  // Each panel goes from one of seven edges to the next. It is a little higher than the painting: the rest is brocade and lacquer.
  int n = int(panel); vec2 k = vec2(gl_VertexID & 1, gl_VertexID >> 1); vec3 a = stand[n].xyz, b = stand[n + 1].xyz, way = b - a; float more = .030; which = float(n);
  float left = n == 0 ? more : 0., right = n == 5 ? more : 0.; at = vec2(mix(-left, 1. + right, k.x), mix(-more * .667, 1. + more * .667, k.y)); vec3 p = a + way * at.x; p.y = at.y; if (mirror > 0.) p.y = -p.y - .042;
  side_ = normalize(vec3(-way.z, 0., way.x)); spot_ = p; gl_Position = lens * vec4(p, 1.);
}`;
const PANEL_PAINT = `${HEAD}${WOOD}
in vec2 at; in vec3 spot_; flat in vec3 side_; flat in float which; out vec4 color; uniform sampler2D paper; uniform vec3 candle, eye; uniform float mirror, dusk, now;
void main() {
  vec2 q = vec2((which + clamp(at.x, 0., 1.)) / 6., clamp(at.y, 0., 1.)); vec3 c = mirror > 0. ? textureLod(paper, q, 2.5 + 3. * at.y).rgb : texture(paper, q).rgb;
  float out_ = max(max(-at.x, at.x - 1.) * .333 * step(.5, abs(which - 2.5) - 1.5), max(-at.y, at.y - 1.));
  if (out_ > 0.) { // a band of brocade, and a frame of black lacquer with nails of gold
    vec2 p = vec2((which + at.x) * 40., at.y * 120.); c = out_ < .011 ? mix(vec3(.035, .05, .11), vec3(.30, .20, .05), smoothstep(.55, .7, sin(p.x * 3.14159) * sin(p.y * 3.14159) + .35)) : vec3(.006, .005, .005) + vec3(.5, .33, .09) * step(length(fract(p * vec2(.5, .5)) - .5), .10) * step(out_, .018);
  }
  vec3 to = candle - spot_; float far = length(to); to /= far; vec3 look = normalize(eye - spot_), n = side_ * sign(dot(side_, look));
  if (dot(side_, look) < 0. && out_ <= 0.) { // the back: dark green paper with a pattern of leaves, printed in silver
    vec2 p = vec2(at.x * 4., at.y * 12.), cell = floor(p), f = fract(p) - .5; if (mod(cell.x + cell.y, 2.) > .5) f = vec2(-f.y, f.x); float leaf_ = abs(length(f * vec2(1., 1.9) + vec2(.12, 0.)) - .30); c = mix(vec3(.018, .050, .046), vec3(.11, .15, .13), smoothstep(.045, .02, leaf_));
  }
  float lit = max(0., dot(n, to) * .7 + .3) / (.42 + far * far * .34);
  // Gold throws the light back like a dull mirror: the brighter the paint, the more.
  float gloss = pow(max(0., dot(normalize(to + look), n)), 24.) * dot(c, vec3(.3, .5, .2)) * 1.6, flicker = .94 + .06 * noise(vec2(now * 7., 1.)), fold = min(at.x, 1. - at.x);
  c = mix(c, c * (vec3(1., .80, .54) * lit * 1.7 * flicker + vec3(.035, .045, .07)) + vec3(1., .75, .4) * gloss * lit, dusk); c *= mix(1., .55 + .45 * smoothstep(0., .10, fold), dusk);
  // What lies on the floor is the panel's light, and the boards under it.
  if (mirror > 0.) { vec3 p = eye + (spot_ - eye) * ((eye.y + .021) / (eye.y - spot_.y)); c = (c * .30 * smoothstep(.75, .0, at.y) + wood(p, candle, now)) * dusk; } color = vec4(c, 1.);
}`;
/** The room without the screen: the floor, and far behind a wall of sliding doors, paper on wooden bars, with the moon outside. */
const FLOOR = `${HEAD}${WOOD}
in vec2 at; out vec4 color; uniform vec3 candle, eye; uniform vec2 wide; uniform mat3 aim; uniform float dusk, now;
vec3 doors(vec2 p) {
  vec2 door = vec2(fract(p.x / .92), (p.y + .021) / 1.86), cell = fract(vec2(door.x * 4., door.y * 7.)); float bars = max(step(.5, abs(cell.x - .5) + .035), step(.5, abs(cell.y - .5) + .045)), frame = step(.5, abs(door.x - .5) + .03) + step(1., door.y) + step(door.y, .13);
  // The shadow of a branch in the wind, and the moon's light, which comes in at a slant.
  vec2 q = p + .02 * vec2(sin(now * .7 + p.y * 3.), 0.); float shade = smoothstep(.50, .60, fbm(q * vec2(2.6, 4.2) + 3.)) * .75, moon = exp(-pow((p.x - 1.5 - .35 * p.y) * .62, 2.)) * smoothstep(-.1, .7, door.y);
  return door.y > 1.07 ? DARK : DARK + vec3(.020, .030, .052) * moon * (1. - shade) * (1. - .86 * min(1., bars + frame));
}
void main() {
  vec3 d = normalize(aim * vec3((at * 2. - 1.) * wide, 1.)), c = DARK; float floor_ = d.y < 0. ? (-.021 - eye.y) / d.y : 1e5, wall = d.z < 0. ? (-2.6 - eye.z) / d.z : 1e5;
  if (wall < floor_) c = doors((eye + d * wall).xy);
  else if (floor_ < 1e4) { vec3 p = eye + d * floor_, r = vec3(d.x, -d.y, d.z), q = p + r * ((-2.6 - p.z) / r.z); c = wood(p, candle, now); if (r.z < 0.) c += (doors(q.xy) - DARK) * .35; }
  color = vec4(c * dusk, 1.);
}`;
/** The lamp, a box of paper on a frame of black lacquer, and its light in the air. */
const LAMP = `${HEAD}
in vec2 at; out vec4 color; uniform vec3 candle, eye; uniform vec2 wide; uniform mat3 aim; uniform float dusk, now;
// Where a ray meets the lamp: the color, and 1 when it does.
vec4 lamp(vec3 o, vec3 d, float flicker) {
  vec3 half_ = vec3(.078, .150, .078), a = (candle - half_ - o) / d, b = (candle + half_ - o) / d, near = min(a, b), far = max(a, b); float in_ = max(near.x, max(near.y, near.z)), out_ = min(far.x, min(far.y, far.z)); if (in_ > out_ || out_ < 0.) return vec4(0.);
  vec3 p = (o + d * in_ - candle) / half_; vec2 q = in_ == near.x ? p.zy : in_ == near.y ? p.xz : p.xy; float frame = max(step(.90, abs(q.x)), step(.945, abs(q.y))); if (in_ == near.y) frame = step(.72, length(q));
  float bright = exp(-dot(q - vec2(0., -.25), (q - vec2(0., -.25)) * vec2(1.5, .9))) * flicker; vec3 paper = mix(vec3(.95, .36, .09), vec3(1.6, 1.12, .60), bright) * (.35 + 1.25 * bright);
  return vec4(mix(paper, vec3(.012, .006, .005), frame), 1.);
}
void main() {
  vec3 d = normalize(aim * vec3((at * 2. - 1.) * wide, 1.)), to = candle - eye; float flicker = .90 + .10 * noise(vec2(now * 7., 1.)), off = length(cross(d, to));
  vec4 l = lamp(eye, d, flicker); vec3 air = vec3(1., .60, .25) * (exp(-off * 5.5) * .055 + exp(-off * 16.) * .10) * step(0., dot(d, to)) * flicker;
  // Four feet, and the lamp once more in the floor.
  if (l.a < .5 && d.y < 0.) { vec3 p = eye + d * ((-.021 - eye.y) / d.y), r = vec3(d.x, -d.y, d.z); vec4 m = lamp(p, r, flicker); air += m.rgb * m.a * .22; }
  color = vec4((l.rgb + air) * dusk, l.a * dusk);
}`;

/** Draws the paper. */
export class Paper {
  /** @param {import("./kit.mjs").Kit} kit What to draw with. */
  constructor(kit) {
    this.kit = kit;
    /** @param {string} vertex Source of the vertex shader. @param {string} paint Source of the fragment shader. @returns {object} The program. The method alone would lose its kit. */
    const make = (vertex, paint) => kit.program(vertex, paint);
    Object.assign(this, { ground: make(COVER, GROUND), mean: make(COVER, MEAN), crowd: make(CROWD, CROWD_PAINT), loose: make(LOOSE, CROWD_PAINT), gleam: make(GLEAM, GLEAM_PAINT), stroke: make(STROKE, STROKE_PAINT), splash: make(SPLASH, SPLASH_PAINT), arrow: make(ARROW, ARROW_PAINT), dragon: make(DRAGON, DRAGON_PAINT), petal: make(PETAL, PETAL_PAINT), cloud: make(COVER, CLOUD), age: make(COVER, AGE), panel: make(PANEL, PANEL_PAINT), floor: make(COVER, FLOOR), lamp: make(COVER, LAMP) });
  }

  /** Paints the figures and makes the buffers. Once, when the programs are ready. @param {Float32Array} colors 64 pigments, four numbers each. */
  prepare(colors) {
    const { kit } = this, { gl } = kit, scale = 14, room = [Math.ceil((LIVE[2] - LIVE[0]) * scale) + 2, Math.ceil((LIVE[3] - LIVE[1]) * scale) + 2], { canvas, table } = paintAtlas(15.5, gl.getParameter(gl.MAX_TEXTURE_SIZE), room), side = canvas.width;
    this.atlas = gl.createTexture();
    gl.bindTexture(gl.TEXTURE_2D, this.atlas);
    gl.texStorage2D(gl.TEXTURE_2D, Math.floor(Math.log2(side)) + 1, gl.RGBA8, side, side);
    gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, true);
    gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, gl.RGBA, gl.UNSIGNED_BYTE, canvas);
    gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
    gl.generateMipmap(gl.TEXTURE_2D);
    for (const [name, value] of [[gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR], [gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE], [gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE]]) gl.texParameteri(gl.TEXTURE_2D, name, value);
    const rows = new Float32Array(1536);
    rows.set(table);
    this.table = kit.texture(128, 3, [gl.RGBA32F, gl.RGBA, gl.FLOAT], { data: rows, nearest: true });
    this.means();
    this.palette = kit.texture(64, 1, [gl.RGBA32F, gl.RGBA, gl.FLOAT], { data: colors, nearest: true });
    this.thick = kit.texture(ACROSS, DOWN * 2, [gl.R8, gl.RED, gl.UNSIGNED_BYTE], { nearest: true });
    // The living heroes have a canvas of their own, one beside the other.
    this.live = { room, scale, canvas: new OffscreenCanvas(room[0] * 2, room[1]), texture: kit.texture(room[0] * 2, room[1], [gl.RGBA8, gl.RGBA, gl.UNSIGNED_BYTE], { mips: true }) };
    this.live.brush = new Brush(this.live.canvas.getContext("2d"));
    this.list = this.fields([[2, gl.UNSIGNED_SHORT, true], [1, gl.UNSIGNED_INT]]);
    this.marks = this.fields([[4], [4]]);
    this.gleams = this.fields([[4]]);
    this.parts = this.fields([[4], [4]]);
    this.slices = kit.texture(SLICES, 3, [gl.RGBA32F, gl.RGBA, gl.FLOAT], { nearest: true });
    this.strokes = this.fields([[4], [4], [4]], STROKES);
    this.splashes = this.fields([[4], [4]], SPLASHES);
    this.arrows = this.fields([[4], [2]], ARROWS);
  }

  /**
   * Adds a third row to the painter's table: the color that each figure has when it is seen from far away. The graphics chip works it
   * out ({@link MEAN}), because the atlas is there already. A 2D canvas would copy or shrink all of the atlas for every single figure.
   */
  means() {
    const { kit } = this, { gl } = kit, row = kit.target(128, 1), values = new Float32Array(512);
    gl.disable(gl.BLEND);
    kit.cover(this.mean, { atlas: this.atlas, table: this.table }, row);
    gl.readPixels(0, 0, 128, 1, gl.RGBA, gl.FLOAT, values);
    gl.bindTexture(gl.TEXTURE_2D, this.table);
    gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 2, 128, 1, gl.RGBA, gl.FLOAT, values);
    kit.drop(row);
  }

  /**
   * Makes a buffer for things that are drawn many times.
   * @param {Array[]} parts For each field how many numbers it has, and of which kind if they are no floats: its type, and whether 0 to its largest value means 0 to 1.
   * @param {number} [count] How many things, when their number does not change.
   * @returns {{id: WebGLBuffer, how: WebGLVertexArrayObject, size: number, room: number, data: ?Float32Array, next: number, fresh: boolean}} The buffer. For a fixed number of things
   *   there are also the numbers to fill in, which of them is next, and whether the graphics chip has yet to get them.
   */
  fields(parts, count) {
    const { gl } = this.kit, id = gl.createBuffer(), how = gl.createVertexArray(), bytes = (type) => type === gl.UNSIGNED_SHORT ? 2 : 4, size = parts.reduce((sum, [n, type]) => sum + n * bytes(type), 0);
    gl.bindVertexArray(how);
    gl.bindBuffer(gl.ARRAY_BUFFER, id);
    let at = 0;
    for (const [i, [n, type = gl.FLOAT, whole = false]] of parts.entries()) {
      gl.enableVertexAttribArray(i);
      if (type === gl.UNSIGNED_INT) gl.vertexAttribIPointer(i, n, type, size, at); else gl.vertexAttribPointer(i, n, type, whole, size, at);
      gl.vertexAttribDivisor(i, 1);
      at += n * bytes(type);
    }
    const data = count ? new Float32Array(count * size / 4) : null;
    if (data) gl.bufferData(gl.ARRAY_BUFFER, data.byteLength, gl.DYNAMIC_DRAW);
    return { id, how, size, room: data?.byteLength ?? 0, data, next: 0, fresh: false };
  }

  /** Makes the targets for a new size. @param {number} w The picture's width. @param {number} h Its height. */
  fit(w, h) {
    const { kit } = this, { gl } = kit;
    kit.drop(this.whole);
    // The screen in the room shows the whole paper, which is twice as wide as high.
    this.whole = kit.target(h * 2, h, { mips: true });
    gl.bindTexture(gl.TEXTURE_2D, this.whole.texture);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAX_LEVEL, 7);
  }

  /** @param {number} color Which of the 64 pigments. @param {number[]} rgb Its new value, 0 to 1. The colors change with the seasons. */
  tint(color, rgb) {
    const { gl } = this.kit;
    gl.bindTexture(gl.TEXTURE_2D, this.palette);
    gl.texSubImage2D(gl.TEXTURE_2D, 0, color, 0, 1, 1, gl.RGBA, gl.FLOAT, new Float32Array([...rgb, 1]));
  }

  /**
   * Paints the living heroes anew.
   * @param {{pose: object, cloth: object}[]} heroes One or two: how each stands, and what the wind does with their scarf, as `paintHero` in war-paint.mjs takes it.
   */
  heroes(heroes) {
    const { gl } = this.kit, { room, scale, canvas, texture, brush } = this.live, { g } = brush;
    g.setTransform(1, 0, 0, 1, 0, 0);
    g.clearRect(0, 0, canvas.width, canvas.height);
    for (const [i, { pose, cloth }] of heroes.entries()) {
      g.save();
      g.beginPath(); g.rect(i * room[0] + 1, 1, room[0] - 2, room[1] - 2); g.clip();
      g.setTransform(scale, 0, 0, scale, i * room[0] + 1 - LIVE[0] * scale, 1 - LIVE[1] * scale);
      paintHero(brush, pose, cloth);
      g.restore();
    }
    gl.bindTexture(gl.TEXTURE_2D, texture);
    gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, true);
    gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, gl.RGBA, gl.UNSIGNED_BYTE, canvas);
    gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
    gl.generateMipmap(gl.TEXTURE_2D);
  }

  /**
   * Draws all of one kind of mark.
   * @param {object} program Its shaders. @param {object} marks Its buffer. @param {object} values Its uniforms. @param {number} [count] How many; all without it.
   */
  many(program, marks, values, count = marks.room / marks.size) {
    const { kit } = this, { gl } = kit;
    kit.use(program, values);
    gl.bindVertexArray(marks.how);
    gl.drawArraysInstanced(gl.TRIANGLE_STRIP, 0, 4, count);
  }

  /** Sends a buffer's own numbers to the graphics chip. @param {object} marks From {@link fields}. */
  send(marks) {
    const { gl } = this.kit;
    gl.bindBuffer(gl.ARRAY_BUFFER, marks.id);
    gl.bufferSubData(gl.ARRAY_BUFFER, 0, marks.data);
  }

  /**
   * Sends as many numbers as there are. The buffer grows when it has to.
   * @param {object} marks From {@link fields}. @param {Uint8Array|Float32Array} data Where they are. @param {number} from The first one's place in it. @param {number} length How many.
   */
  pour(marks, data, from, length) {
    const { gl } = this.kit, bytes = length * data.BYTES_PER_ELEMENT;
    gl.bindBuffer(gl.ARRAY_BUFFER, marks.id);
    if (bytes > marks.room) gl.bufferData(gl.ARRAY_BUFFER, marks.room = Math.ceil(bytes * 1.3), gl.STREAM_DRAW);
    if (length) gl.bufferSubData(gl.ARRAY_BUFFER, 0, data, from, length);
  }

  /**
   * How thick the clouds are. When the view has grown or shrunk so far that others would fit it better, those come in from the edges while the old ones draw back, whatever the camera does meanwhile.
   * @param {number[]} view The part of the paper. @param {number} now The time. @param {(x: number, y: number, size: number, much: number) => number} thickness How thick they are at a place, 0 to 1, for bars that are `size` times as large as the smallest. `much` is less than 1 while they come or go: then they reach less far into the picture.
   * @returns {number[][]} For each size what the shader calls `level`.
   */
  clouds(view, now, thickness) {
    const { gl } = this.kit, bytes = this.bytes ??= new Uint8Array(ACROSS * DOWN * 2), fits = Math.log2(view[3] / 330) / 2, sky = this.sky ??= { k: Math.round(fits), old: null, since: 0 }, levels = [];
    if (sky.old !== null && (now - sky.since > .9 || now < sky.since)) sky.old = null;
    if (sky.old === null && Math.abs(fits - sky.k) > .6) { sky.old = Math.abs(fits - sky.k) > 1.6 ? null : sky.k; sky.k = Math.round(fits); sky.since = now; }
    const over = sky.old === null ? 1 : smooth(0, .9, now - sky.since);
    for (const [page, k] of [sky.k, sky.old].entries()) {
      if (k === null) continue;
      const size = 4 ** k, much = page ? 1 - over : over, left = Math.round((view[0] + view[2] / 2) / size / BAR[0]) - ACROSS / 2, top = Math.round((view[1] + view[3] / 2) / size / BAR[1]) - DOWN / 2;
      for (let j = 0; j < DOWN; j++) for (let i = 0; i < ACROSS; i++) bytes[(page * DOWN + j) * ACROSS + i] = much ? 255 * Math.max(0, Math.min(1, thickness((left + i + ((top + j) & 1) * .5) * BAR[0] * size, (top + j) * BAR[1] * size, size, much))) : 0;
      if (much) levels.push([page, [size, left, top, 1]]);
    }
    gl.bindTexture(gl.TEXTURE_2D, this.thick);
    gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, ACROSS, DOWN * 2, gl.RED, gl.UNSIGNED_BYTE, bytes);
    return levels;
  }

  /**
   * Paints a dragon: its shadow on the field, the two legs behind it, the body, the whiskers, and at last the head with the two other legs.
   * @param {import("./war-dragon.mjs").Dragon} dragon The dragon. @param {object} cast The uniforms of all figures. @param {{hide: number[], fins: number[]}} colors The colors of its scales and of its fins.
   */
  creature(dragon, cast, { hide, fins }) {
    const { kit, slices, parts } = this, { gl } = kit;
    gl.bindTexture(gl.TEXTURE_2D, slices);
    gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, SLICES, 3, gl.RGBA, gl.FLOAT, dragon.slices());
    /** Draws one ribbon. @param {number} row Which row of the table. @param {number} kind 0 the body, 1 its shadow, 2 a whisker. */
    const ribbon = (row, kind) => { kit.use(this.dragon, { ...cast, slices, row, kind, hide, fins }); gl.bindVertexArray(kit.empty); gl.drawArrays(gl.TRIANGLE_STRIP, 0, SLICES * 2); };
    /** Draws the figures before or behind the body. @param {boolean} near Which ones. */
    const figures = (near) => { const list = new Float32Array(dragon.parts(near)); this.pour(parts, list, 0, list.length); this.many(this.loose, parts, { ...cast, big: 1 }, list.length / 8); };
    ribbon(0, 1);
    figures(false);
    ribbon(0, 0);
    figures(true);
    ribbon(1, 2); ribbon(2, 2);
  }

  /**
   * Paints a part of the paper.
   * @param {object} picture What to paint. `view` is the part; `now` the time; `frame`, `bytes`, `place` and `count` the module's sorted list and
   *   what its coordinates mean; `marks` smoke and flames, eight numbers each; `season` the colors; `thickness` as in {@link clouds}; `lamp`
   *   where the gold shines, 0 to 1; `bridges` where the river can be crossed, four numbers each; `folds` how much of the screen's folds is to be seen; `petals` how many; `lights` the fires of a night, four numbers each, or null; `dragons` those who fly there, each with its colors as `hide` and `fins`; `into` the target.
   */
  paint({ view, now, frame, bytes, place, count, marks, season, thickness, lamp, bridges, folds, petals, lights, dragons, into }) {
    const { kit } = this, { gl } = kit, dot_ = view[3] / into.h, common = { view, now, dot_, wash: season.wash }, big = 1 + .75 * Math.min(1, Math.max(0, (dot_ - 1.2) / 6));
    const cast = { ...common, atlas: this.atlas, alive: this.live.texture, table: this.table, palette: this.palette, frame, bridges, live: thing("live0"), fire: [thing("flame0"), thing("flame1"), thing("fire")], big }, levels = this.clouds(view, now, thickness);
    this.pour(this.list, bytes, place, count * 8);
    this.pour(this.marks, new Float32Array(marks), 0, marks.length);
    gl.disable(gl.BLEND);
    kit.cover(this.ground, { ...common, ...season }, into);
    gl.enable(gl.BLEND);
    gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
    if (dot_ < 3) this.many(this.splash, this.splashes, common);
    if (count) this.many(this.crowd, this.list, cast, count);
    if (marks.length) this.many(this.loose, this.marks, { ...cast, big: 1 }, marks.length / 8);
    this.many(this.stroke, this.strokes, common);
    if (dot_ < 3) this.many(this.arrow, this.arrows, common);
    if (lights?.length) {
      this.pour(this.gleams, lights, 0, lights.length);
      gl.blendFunc(gl.DST_COLOR, gl.ONE);
      this.many(this.gleam, this.gleams, common, lights.length / 4);
      gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
    }
    for (const dragon of dragons) this.creature(dragon, cast, dragon);
    for (const [page, level] of levels) kit.cover(this.cloud, { ...common, ...season, thick: this.thick, page, level, lamp }, into);
    if (petals) { kit.use(this.petal, { ...common, ...season, shape: [into.w, into.h], many: petals }); gl.bindVertexArray(kit.empty); gl.drawArraysInstanced(gl.TRIANGLE_STRIP, 0, 4, Math.ceil(petals)); }
    gl.blendFunc(gl.DST_COLOR, gl.ZERO);
    kit.cover(this.age, { ...common, folds }, into);
    gl.disable(gl.BLEND);
  }

  /**
   * Draws the folding screen in its room. The whole paper has to be in `this.whole`.
   * @param {object} picture `fold` is how far the panels are folded, 0 flat to 1 closed, `eye` and `to` where one stands and looks, `lens` how
   *   far one sees upwards for each unit ahead, `dusk` how dark the room is (0: only the paper, as it is painted), `now` the time.
   */
  room({ fold, eye, to, lens, dusk, now }) {
    const { kit } = this, { gl } = kit, unit = (v) => { const l = Math.hypot(...v); return v.map((x) => x / l); }, cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
    const ahead = unit(to.map((v, i) => v - eye[i])), right = unit(cross(ahead, [0, 1, 0])), up = cross(right, ahead), wide = lens * kit.w / kit.h, near = .02, far = 30, a = (far + near) / (far - near), dot = (v) => v[0] * eye[0] + v[1] * eye[1] + v[2] * eye[2];
    const m = [right[0] / wide, up[0] / lens, ahead[0] * a, ahead[0], right[1] / wide, up[1] / lens, ahead[1] * a, ahead[1], right[2] / wide, up[2] / lens, ahead[2] * a, ahead[2], -dot(right) / wide, -dot(up) / lens, -dot(ahead) * a - 2 * far * near / (far - near), -dot(ahead)];
    // Seven edges, every other one farther back. Each panel is a third of a unit wide, and the paper one unit high.
    const angle = fold * Math.PI / 2 * .985, stand = new Float32Array(28), across = Math.cos(angle) / 3, back = Math.sin(angle) / 3;
    for (let i = 0; i < 7; i++) stand.set([(i - 3) * across, 0, i & 1 ? -back : 0, 0], i * 4);
    const values = { lens: m, stand, eye, candle: [-1.12, .15, .92], paper: this.whole.texture, dusk, now, aim: [...right, ...up, ...ahead], wide: [wide, lens] };
    gl.bindTexture(gl.TEXTURE_2D, this.whole.texture);
    gl.generateMipmap(gl.TEXTURE_2D);
    gl.disable(gl.BLEND);
    kit.cover(this.floor, values, kit.light);
    // The farthest panel first. Then the nearer ones hide what is behind them, and no depth is needed.
    /** @param {number} i A panel. @returns {number} How far its middle is from the eye, squared. */
    const off = (i) => ((stand[i * 4] + stand[i * 4 + 4]) / 2 - eye[0]) ** 2 + ((stand[i * 4 + 2] + stand[i * 4 + 6]) / 2 - eye[2]) ** 2, order = [0, 1, 2, 3, 4, 5].sort((i, j) => off(j) - off(i));
    gl.bindVertexArray(kit.empty);
    for (const mirror of dusk > 0 ? [1, 0] : [0]) for (const panel of order) { kit.use(this.panel, { ...values, mirror, panel }); gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4); }
    if (!dusk) return;
    gl.enable(gl.BLEND);
    gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
    kit.cover(this.lamp, values, kit.light);
    gl.disable(gl.BLEND);
  }
}
