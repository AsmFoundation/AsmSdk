/**
 * Draws The Horde: a million bodies on a plain, a wall, a burning city behind it, searchlights in the smoke.
 *
 * A body is drawn in one of three ways, and the module says for each picture which: close by as a surface of 13,000
 * triangles, farther away as one of 700, and far away as a small picture that always faces the camera. Those small
 * pictures are taken of the same body at the start, from sixteen sides, with its slopes instead of its colors. So light falls
 * on them as it does on the others, and nobody sees where one way ends and the next begins.
 *
 * Lengths are meters. Everything is drawn as seen from the camera: far from the start of the world, numbers of 32 bits
 * would be too coarse for the place of a finger.
 */
import { COVER, HEAD, dice } from "./kit.mjs";
import { BONES, CLIPS, FRAMES, makeBody, makeMoves } from "./horde-body.mjs";

/** How many searchlights and how many other lights there may be. */
export const SPOTS = 6, LAMPS = 12;
/** The small pictures: how large one is in pixels and in meters, how many sides and moments of a movement there are. */
const CELL = [56, 68], BOX = [1.9, 2.3], SIDES = 8, MOMENTS = 8;

/** How high the wall is, in meters. The shaders know it, because it keeps the light of the burning city from the plain before it. */
export const HIGH = 20;

/** What all shaders of this saver know about the world, and how light falls on a place in it. */
const WORLD = `
uniform vec3 eye, below, above, burning, moon, haze; uniform vec4 spots[${SPOTS * 3}]; uniform vec4 lamps[${LAMPS * 2}]; uniform sampler2D crowd; uniform float murk, seconds;
const vec3 FIRE = vec3(-.146, .238, -.960), MOON = vec3(.330, .620, .712); const float HIGH = ${HIGH}.;
// What the ground knows about shadows: from the fire, under the feet, and from the first two searchlights. Others leave it.
vec4 shadow = vec4(0.);
// How full a square meter is (bodies, times 16 / 255) and how high the pile on it is (meters, times 6 / 255), from a place
// seen from the camera.
vec2 pile(vec2 p) { return textureLod(crowd, (p + eye.xz) / 1024., 0.).rg; }
// Whether something stands between a place and a light: a few looks at the height of the piles on the way there.
float free(vec3 p, vec3 way, float far) {
  float open = 1.;
  for (int i = 1; i < 6; i++) { vec3 q = p + way * far * float(i * i) / 36.; open = min(open, clamp(1.6 - (pile(q.xz).g * 42.5 - (q.y + eye.y)) * .9, 0., 1.)); }
  return open;
}
// The light on a place p with the slope n. open: how much of the sky it sees; shine: how wet it is; tall: 0 at somebody's
// feet, 1 at the head, because in a crowd the low light of the fire reaches only heads and shoulders.
vec3 lit(vec3 p, vec3 n, float open, float shine, float tall) {
  vec3 to = normalize(-p), q = p + eye, c = mix(below, above, n.y * .5 + .5) * open * (1. - .75 * shadow.g);
  float among = clamp(pile(p.xz).r * 9., 0., 1.), low = mix(1., smoothstep(.15, 1.05, tall), among);
  float back = pow(1. - abs(dot(n, to)), 3.);                                                      // edges catch the light from behind
  c += moon * (max(0., dot(n, MOON)) + back * max(0., -dot(to, MOON)) * 1.3) * open * mix(1., low, .7);
  // The burning city lights whoever sees it over the wall; farther out on the plain it gets weaker.
  float above_ = q.z < 100. ? .05 + .34 * noise(vec2(q.x * .050, q.y * .045 + seconds * .25) + 3.) : smoothstep(HIGH - 5., HIGH + 8., q.y + (q.z - 100.) * .25), away = max(0., q.z - 100.) / 95.;
  c += burning * (max(0., dot(n, FIRE)) + back * max(0., -dot(to, FIRE)) * .7) * low * above_ * open / (1. + away * away) * (.75 + .5 * noise(vec2(seconds * 2.3, q.x * .004))) * (1. - shadow.r);
  // The lamps on the wall, one every 32 meters.
  if (q.z > 103. && q.z < 150. && q.y < HIGH) {
    vec3 d = vec3(floor(q.x / 32.) * 32. + 8. - q.x, HIGH - 2.6 - q.y, 105.4 - q.z); d.x += d.x < -16. ? 32. : 0.; float far = dot(d, d); d /= sqrt(far);
    c += vec3(1., .66, .34) * 150. / (far + 6.) * d.y * d.y * (max(0., dot(n, d)) + shine * pow(max(0., dot(reflect(-d, n), to)), 20.)) * mix(open, 1., .5) * low;
  }
  for (int i = 0; i < ${SPOTS}; i++) {
    vec4 from = spots[i * 3], way = spots[i * 3 + 1]; vec3 color = spots[i * 3 + 2].rgb, d = p - from.xyz; float far = length(d); d /= far;
    float cone = smoothstep(from.w, from.w + (1. - from.w) * .45, dot(d, way.xyz));
    if (cone <= 0.) continue;
    float bright = cone / (1. + far * far / (way.w * way.w)) * mix(.35, 1., open) * mix(1., low, .6) * free(p, -d, min(far, 26.)) * (i < 2 ? 1. - shadow[i + 2] : 1.);
    c += color * bright * (max(0., -dot(n, d)) + .06 + shine * pow(max(0., dot(reflect(d, n), to)), 26.) * 2.4);
  }
  for (int i = 0; i < ${LAMPS}; i++) {
    vec4 from = lamps[i * 2]; if (from.w <= 0.) continue;
    vec3 d = from.xyz - p; float far = length(d); if (far > from.w) continue;
    float bright = pow(1. - far / from.w, 2.) * mix(open, 1., .3); d /= far;
    c += lamps[i * 2 + 1].rgb * bright * (max(0., dot(n, d) * .9 + .1) + shine * pow(max(0., dot(reflect(-d, n), to)), 18.) * 1.4);
  }
  return c;
}
// The sky without its clouds, for water and for everything else that only needs to know roughly how bright it is there.
vec3 heaven(vec3 d) { float up = max(0., d.y), city = max(0., -d.z / max(1e-3, length(d.xz))); return above * .5 + burning * pow(city, 3.) * exp(-up * 5.) * .42 + moon * .12 * exp(-up * 3.) * (1. - city); }`;

/** What a body wears and how its skin looks. All of it follows from the one number that chance gave it. */
const LOOKS = `
float chance(uint soul, int which) { return hash(ivec2(int(soul & 0xFFFFu), which)); }
vec3 bare(int stuff, uint soul) {
  float a = chance(soul, 3), b = chance(soul, 5), c = chance(soul, 8);
  if (stuff == 0) return mix(mix(vec3(.27, .29, .23), vec3(.31, .25, .20), a), vec3(.115, .080, .062), step(.72, b) * .9);                                                                      // skin, pale, grey or dark
  if (stuff == 1) return a < .26 ? mix(vec3(.30, .29, .26), vec3(.17, .165, .16), c) : a < .40 ? vec3(.15, .032, .028) + .03 * c : a < .60 ? vec3(.045, .065, .105) + .04 * c : a < .76 ? vec3(.075, .088, .050) + .02 * c : a < .92 ? vec3(.062, .052, .046) : vec3(.25, .17, .055);
  if (stuff == 2) return b < .5 ? mix(vec3(.035, .050, .085), vec3(.075, .090, .115), c) : b < .8 ? vec3(.065, .050, .036) : vec3(.028);
  if (stuff == 3) return vec3(.026, .022, .020);
  return c < .6 ? vec3(.022, .018, .015) : c < .85 ? vec3(.07, .045, .026) : vec3(.15, .145, .14);
}
// Everything takes on the color of the mud that they have come through, one more and the other less.
vec3 cloth(int stuff, uint soul) { vec3 c = bare(stuff, soul); float grey = dot(c, vec3(.3, .55, .15)); return mix(c, grey * vec3(1.10, .97, .80), .45 + .35 * chance(soul, 31)) * (stuff == 0 ? .95 : .80); }`;

/** Which moment of which movement a body is in. */
const ACT = `
uniform float calm;
void act(uvec2 did, uint soul, out float clip, out float moment) {
  float rank = float(soul & 0xFFFFu) / 65536.; uint what = did.y;
  clip = what == 1u ? 3. : what == 2u ? 4. : what == 4u ? 5. : what == 8u ? 2. : rank < calm ? 1. : 0.;
  moment = clip == 4. ? floor(rank * 797.) : float(did.x) / 256. * ${FRAMES}.;
}`;

/** The two surfaces: each corner goes with its two bones. */
const BODY = `${HEAD}${ACT}
layout(location = 0) in vec3 corner; layout(location = 1) in vec4 slope; layout(location = 2) in uvec4 bone;
layout(location = 3) in vec3 place; layout(location = 4) in vec2 way; layout(location = 5) in uvec2 did; layout(location = 6) in uint soul;
uniform mat4 lens; uniform sampler2D moves; uniform float smooth_; out vec3 at, normal, spot; out float open, tall; flat out int part; flat out uint who;
mat4x3 turn(int bone_, int row) { vec4 a = texelFetch(moves, ivec2(bone_ * 3, row), 0), b = texelFetch(moves, ivec2(bone_ * 3 + 1, row), 0), c = texelFetch(moves, ivec2(bone_ * 3 + 2, row), 0); return transpose(mat3x4(a, b, c)); }
void main() {
  float clip, moment; act(did, soul, clip, moment);
  int row = int(clip) * ${FRAMES}, now = int(moment) % ${FRAMES}; float share = float(bone.z) / 255.;
  mat4x3 m = turn(int(bone.x), row + now) * (1. - share) + turn(int(bone.y), row + now) * share;
  if (smooth_ > 0. && clip != 4.) { int next = row + (now + 1) % ${FRAMES}; float f = fract(moment); m = m * (1. - f) + (turn(int(bone.x), next) * (1. - share) + turn(int(bone.y), next) * share) * f; }
  // The last steps of lying there: whoever gets up again (see fate in horde.wasm.s) goes from this pose to the next one.
  uint left = soul >> 20;
  if (did.y == 2u && left < 50u && (soul & 0xFFFFu) < 43690u) {
    float f = smoothstep(50., 0., float(left)); int next = (float(soul & 0xFFFFu) / 65536. < calm ? ${FRAMES} : 0) + int(did.x) * ${FRAMES} / 256;
    m = m * (1. - f) + (turn(int(bone.x), next) * (1. - share) + turn(int(bone.y), next) * share) * f;
  }
  float high = .93 + .15 * hash(ivec2(int(soul & 0xFFFFu), 1)), wide = .94 + .16 * hash(ivec2(int(soul & 0xFFFFu), 2));
  vec3 p = m * vec4(corner, 1.) * vec3(wide, high, wide), n = mat3(m) * slope.xyz;
  vec2 d = length(way) > .05 ? normalize(way) : vec2(0., -1.); mat3 face = mat3(vec3(d.y, 0., -d.x), vec3(0., 1., 0.), vec3(d.x, 0., d.y));
  at = place + face * p; normal = face * n; spot = corner; part = int(bone.x); who = soul;
  tall = p.y / 1.7; open = max(.05, slope.w) * mix(.35, 1., smoothstep(-.1, 1.2, p.y));
  gl_Position = lens * vec4(at, 1.);
}`;

/** The color of a body close by. Where the clothes end is worked out for each pixel, so that they are frayed there. */
const BODY_PAINT = `${HEAD}${WORLD}${LOOKS}
in vec3 at, normal, spot; in float open, tall; flat in int part; flat in uint who; out vec4 color;
void main() {
  uint seed = who & 0xFFFFu; vec3 n = normalize(normal), q = spot + float(seed) * vec3(.0137, .0071, .0093); float x = abs(spot.x), y = spot.y;
  float dirt = fbm(q.xy * 9. + q.z * 5.), sore = fbm(q.yz * 13. + q.x * 9. + 4.), fine = noise(q.xy * 190. + q.z * 170.), frayed = (fbm(q.xz * 37. + y * 9.) - .5) * .09 + (noise(q.xz * 260.) - .5) * .02;
  // 0 skin, 1 shirt, 2 trousers, 3 shoes, 4 hair. Sleeves, hems and trouser legs have other lengths for everybody.
  float sleeve = chance(who, 21) < .62 ? 1.29 : 1.0, hem = .93 + .09 * chance(who, 22), leg = chance(who, 23) < .8 ? .17 : .46, edge = 1.; int thing = 0;
  if (part == 2) { float hair = chance(who, 24) < .16 ? 9. : max(y - 1.700, min(y - 1.610, -.010 - spot.z)) + frayed * .35; if (hair > 0. && hair < 5.) thing = 4; }
  else if (part == 1) { edge = 1.487 - .05 * smoothstep(.09, .0, x) * step(0., spot.z) + frayed * .4 - y; thing = edge > 0. ? 1 : 0; }
  else if (part == 0) { edge = y - hem + frayed; thing = edge > 0. ? 1 : 2; }
  else if (part < 7) { edge = y - sleeve + frayed; thing = edge > 0. ? 1 : 0; }
  else if (part == 9 || part == 12) thing = chance(who, 25) < .85 ? 3 : 0;
  else { edge = y - leg + frayed; thing = edge > 0. ? 2 : 0; }
  if (thing == 1) { edge = min(edge, .605 - sore); if (edge < 0.) thing = 0; }                      // the shirt is torn there
  vec3 own = cloth(thing, who); float shine = thing == 0 ? .30 : .06;
  if (thing == 0) {
    float vein = 1. - abs(2. * noise(q.xy * 24. + q.z * 19.) - 1.);
    own = mix(own, vec3(.15, .10, .125), smoothstep(.42, .72, fbm(q.zy * 6. + 3.)) * .75); own = mix(own, vec3(.055, .065, .085), pow(vein, 14.) * .55);
  } else own *= .72 + .28 * smoothstep(0., .02, edge);                                             // a seam, and the shadow under it
  own *= .40 + .95 * dirt + .30 * (fine - .5);
  // The face: hollow eyes with a glint in them, and a mouth that hangs open.
  float front = part == 2 ? smoothstep(.02, .06, spot.z) : 0., ring = length(vec2(x - .031, (y - 1.663) * 1.2)), mouth = length(vec2(spot.x / .024, (y - 1.588) / .015));
  own *= 1. - .88 * front * smoothstep(.030, .013, ring) - .10 * front * smoothstep(.045, .030, ring);
  own = mix(own, vec3(.012, .003, .003), front * smoothstep(1.15, .85, mouth));
  own = mix(own, vec3(.24, .20, .13) * (.6 + .4 * step(.2, fract(spot.x * 165.))), front * smoothstep(1., .8, mouth) * (smoothstep(.0045, .003, abs(y - 1.5975)) + smoothstep(.004, .0025, abs(y - 1.578))));
  // Blood, long dry: from the mouth down, on the hands, and wherever this one was hurt.
  float fed = chance(who, 26), chin = smoothstep(.075, .02, length(vec2(spot.x, max(0., abs(y - 1.545) - .05)))) * step(0., spot.z) * smoothstep(.25, .6, fed), hands = (part == 4 || part == 6) ? smoothstep(1.02, .82, y) * fed : 0., bib = part == 1 ? smoothstep(.13, .0, x) * smoothstep(1.18, 1.44, y) * step(0., spot.z) * step(.6, fed) : 0.;
  float blood = clamp(chin * 1.1 + hands + bib + smoothstep(.61, .68, sore) * .8, 0., 1.) * smoothstep(.30, .55, fbm(q.xz * 19. + y * vec2(7., 15.)) + .12);
  own = mix(own, vec3(.052, .0055, .0045), blood * .93); shine = mix(shine, .9, blood * .7);
  n = normalize(n + (vec3(fbm(q.xy * 34.), fbm(q.yz * 34.), fbm(q.zx * 34.)) - .5) * (thing == 0 ? .35 : .75));
  vec3 c = own * lit(at, n, open, shine, tall);
  c += vec3(.62, .74, .50) * front * smoothstep(.0068, .0030, ring) * (.06 + .5 * max(0., dot(normalize(normal), normalize(-at)))) * .30;
  if (((who >> 16) & 15u) == 4u) { float f = fbm(vec2(spot.x * 7. + float(seed), y * 5. - seconds * 5.) + spot.z * 6.); c = c * .3 + vec3(6., 1.7, .22) * smoothstep(.40, .78, f) * (.4 + .6 * y); }
  color = vec4(c, 1.);
}`;

/** The small pictures are taken with this: which way each point slopes, how open it is, and what it is made of. */
const SHOT = `${HEAD}
layout(location = 0) in vec3 corner; layout(location = 1) in vec4 slope; layout(location = 2) in uvec4 bone; uniform sampler2D moves; uniform vec4 pose, cell; out vec4 n; flat out int stuff;
mat4x3 turn(int bone_, int row) { vec4 a = texelFetch(moves, ivec2(bone_ * 3, row), 0), b = texelFetch(moves, ivec2(bone_ * 3 + 1, row), 0), c = texelFetch(moves, ivec2(bone_ * 3 + 2, row), 0); return transpose(mat3x4(a, b, c)); }
void main() {
  float share = float(bone.z) / 255.; mat4x3 m = turn(int(bone.x), int(pose.x)) * (1. - share) + turn(int(bone.y), int(pose.x)) * share;
  vec3 p = m * vec4(corner, 1.) - vec3(0., 1.05, 0.), k = mat3(m) * slope.xyz; p.xz = turned(pose.y) * p.xz; k.xz = turned(pose.y) * k.xz;
  p.yz = turned(-pose.z) * p.yz; k.yz = turned(-pose.z) * k.yz;
  n = vec4(k, slope.w * mix(.35, 1., smoothstep(-1.15, .15, p.y))); stuff = int(bone.w);
  vec2 q = p.xy / vec2(${BOX.map((x) => (x / 2).toFixed(3)).join(", ")}); q = clamp(q, -.98, .98);
  gl_Position = vec4(cell.xy + q * cell.zw, -p.z * .3, 1.);
}`;
const SHOT_PAINT = `${HEAD}
in vec4 n; flat in int stuff; layout(location = 0) out vec4 slope; layout(location = 1) out vec4 made;
void main() {
  slope = vec4(normalize(n.xyz) * .5 + .5, clamp(n.w, 0., 1.));
  made = vec4(stuff == 0 || stuff == 5 ? 1. : 0., stuff == 1 ? 1. : 0., stuff == 2 ? 1. : 0., 1.);
}`;

/** Which of the small pictures shows a body from a side: the shader of the far bodies and that of the shadows ask for it. */
const PICTURE = `
vec2 picture(vec2 d, vec2 side, vec2 to, float clip, float moment, float steep, vec2 corner) {
  // The pictures were taken while the body turned, and the camera stood still.
  float angle = atan(dot(d, side), dot(d, to)), seen = floor(fract(angle / TURN + .5 / ${SIDES}.) * ${SIDES}.), frame = clip == 4. ? mod(moment, ${MOMENTS}.) : floor(moment / ${FRAMES}. * ${MOMENTS}.);
  return (vec2(seen * ${MOMENTS}. + mod(frame, ${MOMENTS}.), clip * 2. + steep) + corner) / vec2(${SIDES * MOMENTS}., ${CLIPS.length * 2}.);
}`;

/** A body far away: a square that faces the camera, with the small picture that fits its movement and its side. */
const CARD = `${HEAD}${ACT}${PICTURE}
layout(location = 3) in vec3 place; layout(location = 4) in vec2 way; layout(location = 5) in uvec2 did; layout(location = 6) in uint soul;
uniform mat4 lens; out vec2 at; out vec3 spot; flat out mat3 face; flat out uint who; out float high;
float chance_(uint soul) { return hash(ivec2(int(soul & 0xFFFFu), 41)); }
void main() {
  float clip, moment; act(did, soul, clip, moment);
  vec2 corner = vec2(gl_VertexID & 1, gl_VertexID >> 1); vec3 to = normalize(-place - vec3(0., 1., 0.)), side = normalize(vec3(to.z, 0., -to.x)), up = cross(to, side);
  float tall = .93 + .15 * hash(ivec2(int(soul & 0xFFFFu), 1)), steep = step(.44, to.y);
  at = picture(length(way) > .05 ? normalize(way) : vec2(0., -1.), side.xz, normalize(to.xz), clip, moment, steep, corner);
  // From 400 to 500 meters fewer and fewer are drawn one by one: there the ground shows a crowd (see GROUND_PAINT).
  if (chance_(soul) < smoothstep(400., 500., length(place.xz))) { gl_Position = vec4(2., 2., 2., 1.); return; }
  spot = place + vec3(0., 1.05 * tall, 0.) + (side * (corner.x - .5) * ${BOX[0].toFixed(2)} + up * (corner.y - .5) * ${BOX[1].toFixed(2)}) * tall;
  face = mat3(side, up, to); who = soul; high = corner.y * ${BOX[1].toFixed(2)} - .1;
  gl_Position = lens * vec4(spot, 1.);
}`;
const CARD_PAINT = `${HEAD}${WORLD}${LOOKS}
in vec2 at; in vec3 spot; flat in mat3 face; flat in uint who; in float high; out vec4 color; uniform sampler2D slopes, stuffs; uniform float samples;
void main() {
  vec4 made = texture(stuffs, at); if (made.a < .25) discard;
  vec4 s = texture(slopes, at); vec3 n = normalize(face * (s.xyz * 2. - 1.) + vec3(0., .001, 0.));
  vec3 own = cloth(0, who) * made.r + cloth(1, who) * made.g + cloth(2, who) * made.b + vec3(.03) * max(0., made.a - made.r - made.g - made.b); own /= max(.3, made.a);
  float blot = noise(vec2(float(who & 0xFFFFu) * .37, high * 5.)); own *= .45 + .75 * blot;
  own = mix(own, vec3(.052, .0055, .0045), step(.80, blot) * .7);
  vec3 c = own * lit(spot, n, s.a / max(.5, made.a), .12, high / 1.7);
  if (((who >> 16) & 15u) == 4u) c = c * .3 + vec3(6., 1.7, .22) * smoothstep(.3, .8, noise(vec2(high * 4. - seconds * 6., float(who & 255u)))) * .8;
  color = vec4(c, samples > 1. ? smoothstep(.25, .75, made.a) : 1.);
}`;

/**
 * The shadows of bodies on the ground: each is the small picture of the body as the light sees it, laid flat. They go into a
 * picture of their own, where the darker one wins, so two shadows on the same spot are not darker than one. The ground is
 * even, so nothing has to be compared: what the picture says at a pixel is right for the ground at that pixel.
 */
const SHADE = `${HEAD}${ACT}${PICTURE}
layout(location = 3) in vec3 place; layout(location = 4) in vec2 way; layout(location = 5) in uvec2 did; layout(location = 6) in uint soul;
uniform mat4 lens; uniform vec3 eye; uniform vec4 from, cone; out vec2 at, on; out float much;
void main() {
  // from is a lamp's place, or with w = 0 the way to a light far away, or with w < 0 no light at all: then it is dark under the feet.
  vec2 corner = vec2(gl_VertexID & 1, gl_VertexID >> 1); float y = place.y + eye.y, clip, moment; act(did, soul, clip, moment); on = corner * 2. - 1.; at = vec2(0.);
  much = smoothstep(56., 38., length(place)) * step(y, clip == 3. ? 30. : .7);
  vec2 g = place.xz + on * (clip == 4. ? .95 : .62);
  if (from.w >= 0.) {
    vec3 to = from.w > 0. ? from.xyz - place - vec3(0., 1., 0.) : from.xyz; float far = length(to.xz), long_ = min(far / max(.02, to.y), 5.); vec2 h = to.xz / far, side = vec2(h.y, -h.x);
    if (from.w > 0. && dot(-normalize(to), cone.xyz) < cone.w) much = 0.;
    at = picture(length(way) > .05 ? normalize(way) : vec2(0., -1.), side, h, clip, moment, 0., corner);
    g = place.xz + side * on.x * ${(BOX[0] / 2).toFixed(3)} - h * (y + corner.y * ${BOX[1].toFixed(2)} - .1) * long_;
  }
  gl_Position = much > 0. ? lens * vec4(g.x, .01 - eye.y, g.y, 1.) : vec4(2., 2., 2., 1.);
}`;
const SHADE_PAINT = `${HEAD}
in vec2 at, on; in float much; out vec4 color; uniform sampler2D stuffs; uniform vec4 from;
void main() { color = vec4(from.w < 0. ? pow(max(0., 1. - dot(on, on)), 1.5) * much * .85 : smoothstep(.15, .75, texture(stuffs, at).a) * much); }`;

/** The ground: trampled mud with puddles, dark under the feet of many, burnt where something exploded. */
const GROUND = `${HEAD}
uniform mat4 lens; uniform vec3 eye; out vec3 at;
void main() { vec2 q = vec2(gl_VertexID & 1, gl_VertexID >> 1) * 2. - 1.; at = vec3(q.x * 2200., -eye.y, q.y * 2200.); gl_Position = lens * vec4(at, 1.); }`;
const GROUND_PAINT = `${HEAD}${WORLD}${LOOKS}
in vec3 at; out vec4 color; uniform sampler2D scars, shade; uniform float speed, rain;
// Beyond 400 meters nobody is drawn one by one any more. There this looks along the line of sight, one square meter after the
// other and as high as a body is, whether somebody stands in the way. d is that line, and w tells whether it met anybody.
vec4 others(vec3 d) {
  const mat2 ASKEW = mat2(.843, .538, -.538, .843);                                                 // rows that run along a line of sight would show as stripes
  float back = min(1.9 / max(.004, -d.y), 14.); vec3 from = at - d * back; vec2 ahead = normalize(d.xz), way = ASKEW * ahead, side = vec2(way.y, -way.x), p = ASKEW * (from.xz + eye.xz + vec2(0., speed));
  float down = -d.y / length(d.xz), far = length(at); ivec2 cell = ivec2(floor(p)), to = ivec2(sign(way)); vec2 each = 1. / max(abs(way), 1e-4), next = (vec2(to) * (vec2(cell) - p) + vec2(to) * .5 + .5) * each;
  for (int i = 0; i < 18; i++) {
    float one = hash(cell);
    if (one < .82) {
      vec2 c = vec2(cell) + .08 + .84 * vec2(hash(cell + 91), hash(cell + 177)) - p; float t = dot(c, way), y = from.y + eye.y - down * t, off = dot(c, side), tall = 1.62 + .22 * one, h = y / tall;
      float broad = h > .86 ? .095 : h > .50 ? .21 + .08 * sin(one * 90. + seconds * 6.) * step(h, .75) : .15;
      if (h > 0. && h < 1. && abs(off) < broad) {
        uint soul = uint(one * 79000.); vec2 turn = vec2(ahead.y, -ahead.x) * -off / broad * .9; vec3 n = normalize(vec3(turn.x - ahead.x, .25, turn.y - ahead.y));
        return vec4(cloth(h > .86 ? 0 : h > .50 ? 1 : 2, soul) * lit(at, n, .35 + .65 * h, .1, h), 1.);
      }
    }
    if (next.x < next.y) { cell.x += to.x; next.x += each.x; } else { cell.y += to.y; next.y += each.y; }
  }
  return vec4(0.);
}
void main() {
  vec2 p = at.xz + eye.xz; float far = length(at), fine = smoothstep(90., 10., far); vec3 to = -at / far;
  float mud = fbm(p * .11), rut = fbm(p * vec2(.9, .35) + 30.), grit = noise(p * 14.) * .5 + noise(p * 41.) * .5;
  vec2 e = vec2(.12, 0.); float h = fbm(p * 1.7); vec3 n = normalize(vec3((h - fbm((p + e.xy) * 1.7)) * 3.2, 1., (h - fbm((p + e.yx) * 1.7)) * 3.2) * vec3(fine, 1., fine) + vec3(0., .001, 0.));
  vec3 own = mix(vec3(.034, .028, .023), vec3(.075, .063, .051), mud) * (.45 + .75 * rut) * mix(1., .6 + .7 * grit, fine);
  float level = mud + .22 * (rut - .5) + .06 * (h - .5) - .055 * rain, wet = smoothstep(.56, .42, level), pool = smoothstep(.395, .385, level); own *= mix(1., .40, wet);
  if (p.y < 96.) {                                                                                 // behind the wall is a street: asphalt, with cracks and papers
    float crack = smoothstep(.022, .0, abs(fbm(p * .9) - .5)) * fine; own = mix(vec3(.030, .029, .029), vec3(.050, .047, .043), rut) * (.6 + .8 * grit * fine) * (1. - .7 * crack);
    float litter = hash(ivec2(floor(p * 2.7))); vec2 l = abs(fract(p * 2.7) - .5); own = mix(own, vec3(.11, .10, .085) * (.5 + litter * 20.), step(litter, .035) * step(max(l.x, l.y), .22 + 4. * litter) * fine);
    wet = smoothstep(.60, .40, level); pool = smoothstep(.45, .43, level);
  }
  vec4 scar = texture(scars, p / 1024.); own = mix(own, vec3(.010, .009, .009), scar.r); pool *= 1. - scar.r;
  shadow = texelFetch(shade, ivec2(gl_FragCoord.xy) / 2, 0);
  float full = pile(at.xz).r * 16., open = 1. / (1. + full * .55); n = normalize(mix(n, vec3(0., 1., 0.), pool * .93));
  vec3 c = own * lit(at, n, open, .08 + wet * 1.3 + pool * 3., .25);
  // Standing water shows the sky, more of it the flatter one looks at it, and less where many legs stand before it.
  float glass = .03 + .97 * pow(1. - max(0., to.y), 5.); vec3 wave = normalize(n + vec3(noise(p * 3.1 + seconds * .5) - .5, 0., noise(p * 3.1 + 40. - seconds * .4) - .5) * .14 * (.3 + fine)); c = mix(c, heaven(reflect(-to, wave)) * (.16 + .30 * noise(p * .7 + 9.)), pool * glass * open * open * (1. - .8 * shadow.g));
  c += vec3(2.2, .46, .06) * scar.g * scar.g * smoothstep(.42, .72, fbm(p * 1.3 + vec2(0., seconds * .22)));
  float many = smoothstep(395., 500., length(at.xz)) * smoothstep(112., 135., p.y);
  if (many > 0.) {
    vec4 one = others(-to); float mean = smoothstep(800., 1500., far);                               // so far away that a pixel shows many of them: their mean
    vec3 all = vec3(.066, .062, .053) * (lit(at, vec3(0., 1., 0.), .75, .05, .8) * .7 + lit(at, normalize(vec3(to.x, .5, to.z)), .7, .05, .8) * .3) * (.75 + .5 * noise(p * .35));
    c = mix(c, mix(mix(c * .6, one.rgb, one.w), all, mean), many);
  }
  c = mix(c, haze + heaven(-to) * .35, smoothstep(500., 2100., far) * .97);                        // the horizon lies in haze
  color = vec4(c, 1.);
}`;

/** Everything made of blocks: the wall, its towers, the city, wrecks. */
const BLOCK = `${HEAD}
layout(location = 0) in vec3 middle; layout(location = 1) in vec3 half_; layout(location = 2) in vec2 kind; uniform mat4 lens; uniform vec3 eye; out vec3 at, own; out vec2 on; flat out vec3 n; flat out vec4 sort;
void main() {
  int side = gl_VertexID / 6, k = gl_VertexID % 6; vec2 q = vec2(k == 1 || k == 2 || k == 4 ? 1. : -1., k == 2 || k == 4 || k == 5 ? 1. : -1.);
  float s = side % 2 == 0 ? 1. : -1.; vec3 c = side < 2 ? vec3(s, q.y, q.x * -s) : side < 4 ? vec3(q.x, s, q.y * -s) : vec3(q.x * s, q.y, s);
  n = side < 2 ? vec3(s, 0., 0.) : side < 4 ? vec3(0., s, 0.) : vec3(0., 0., s);
  vec3 m = middle - eye; m.x -= floor(m.x / 1024. + .5) * 1024.;                                    // the nearest of its copies along the wall
  own = c * half_; at = m + own; on = side < 2 ? own.zy : side < 4 ? own.xz : own.xy; sort = vec4(kind, middle.x + middle.z * 3.1, half_.y);
  gl_Position = lens * vec4(at, 1.);
}`;
const BLOCK_PAINT = `${HEAD}${WORLD}
in vec3 at, own; in vec2 on; flat in vec3 n; flat in vec4 sort; out vec4 color;
void main() {
  vec3 p = at + eye, k = n, c = vec3(0.), glow = vec3(0.); int kind = int(sort.x + .5); float seed = sort.z, far = length(at), shine = .1, open = 1.;
  if (kind == 0) {                                                                                 // concrete, cast in panels
    vec2 q = on / vec2(4., 3.), i = floor(q), f = abs(fract(q) - .5); float joint = sort.w < 1. ? 1. : smoothstep(.5, .485, f.x) * smoothstep(.5, .48, f.y), age = fbm(p.xy * .22 + p.z * .2), run = fbm(vec2(on.x * 1.6, on.y * .09 + seed)), holes = smoothstep(.040, .025, length((fract(q * 2.) - .5) * vec2(1., .75))) * smoothstep(90., 20., far) * step(1., sort.w);
    c = vec3(.150, .145, .135) * (.45 + .85 * age) * (.8 + .3 * hash(ivec2(i) + int(seed))) * mix(.30, 1., joint) * (1. - .6 * holes);
    c *= mix(1., .38, smoothstep(.45, .72, run));                                                  // water has run down it for years
    float low = smoothstep(15., 0., p.y) * step(.5, k.z); c = mix(c, vec3(.045, .006, .005), low * smoothstep(.38, .62, fbm(on * vec2(.8, .35) + 7.)) * .85);      // and blood
    k = normalize(k + (vec3(noise(on * 5.), noise(on * 5. + 9.), noise(on * 5. + 21.)) - .5) * .25);
    open = .55 + .45 * joint; shine = .15;
  } else if (kind == 1) { c = vec3(.055, .058, .062) * (.6 + .7 * noise(on * 7. + seed)); c = mix(c, vec3(.11, .045, .02), smoothstep(.55, .75, fbm(on * 1.7 + seed)) * .8); shine = .7; }        // steel, with rust
  else if (kind == 2) {                                                                            // a house of the city: burnt out, and in some it still burns
    float style = hash(seed + 2.); vec2 q = (on + 100.) / (style < .28 ? vec2(1.9, 3.3) : style < .50 ? vec2(5.2, 3.3) : style < .78 ? vec2(2.5, 3.3) : vec2(3.4, 3.3)), i = floor(q), f = fract(q); float side = step(abs(n.y), .5), one = hash(ivec3(ivec2(i), int(seed)));
    float window = side * (style < .28 ? step(.32, f.x) * step(f.x, .74) * step(.10, f.y) : style < .50 ? step(.36, f.y) * step(f.y, .80) * step(.05, f.x) : step(.24, f.x) * step(f.x, .76) * step(.26, f.y) * step(f.y, .80));
    c = mix(vec3(.080, .074, .068), vec3(.060, .046, .040), step(.6, hash(seed + 4.))) * (.30 + .95 * fbm(on * .3 + seed)) * mix(1., .40 + .25 * one, window);
    c *= mix(1., .45, smoothstep(.45, .75, fbm(vec2(on.x * .8, on.y * .06) + seed)));                // soot and rain
    // Where a shell went in, one looks into the floors.
    float hole = smoothstep(.605, .625, fbm(on * .085 + seed * 1.7)) * side; c = mix(c, vec3(.045, .040, .036) * step(.86, fract((on.y + 100.) / 3.3)) + .004, hole); window *= 1. - hole;
    float fire = smoothstep(.56, .84, fbm(on * vec2(.060, .042) + seed + 3.) * (.50 + .70 * hash(seed + 1.))), flicker = .35 + 1.1 * noise(vec2(seconds * 6. + one * 50., one * 9.));
    float inside = smoothstep(.0, .6, 1. - f.y) * (.5 + .9 * noise(on * 1.9 + vec2(0., -seconds * 1.5)));                                                                                                   // it is brightest at the foot of a window
    glow = vec3(3.6, .86, .10) * fire * window * step(.30, one) * flicker * inside * (.3 + 1.5 * one * one) + vec3(.50, .12, .018) * fire * fire * side;
  } else if (kind == 3) glow = vec3(9., 6.6, 3.9) * sort.y;                                        // a lamp
  else if (kind == 4) glow = vec3(6., .25, .12) * (sort.y > 1.5 ? step(.5, fract(seconds * .8)) : 1.);                                                                                             // a red light
  color = vec4(c * lit(at, k, open, shine, 1.) + glow, 1.);
}`;

/** The sky: heavy clouds, lit from below by the burning city, columns of smoke over it, sometimes lightning within. */
const SKY = `${HEAD}${WORLD}
in vec2 at; out vec4 color; uniform mat3 aim; uniform vec2 wide; uniform float bolt; uniform vec2 where_;
void main() {
  vec3 d = normalize(aim * vec3((at * 2. - 1.) * wide, 1.)); float up = max(.008, d.y), side = atan(d.x, -d.z), city = max(0., cos(side));
  vec2 q = d.xz / (up + .14) * .75 + seconds * vec2(.006, .004); float c1 = fbm(q * 1.1 + eye.xz * .0006), c2 = fbm(q * 2.7 + c1 * 2.4 + 5.), thick = smoothstep(.30, .78, c1 * .62 + c2 * .5);
  vec3 c = above * mix(.12, .85, thick * c2 * 1.4);
  c += burning * pow(city, 3.) * (exp(-up * 8.) * .34 + .115 * thick * c2 * exp(-up * 2.6));
  // The moon shows where the clouds are thin, and lights their edges around it.
  float close = max(0., dot(d, normalize(MOON * vec3(1., .55, 1.)))); vec3 face = normalize(MOON * vec3(1., .55, 1.)), e1 = normalize(cross(face, vec3(0., 1., 0.))); vec2 m = vec2(dot(d, e1), dot(d, cross(e1, face))) / .0185;
  c += moon * smoothstep(1., .955, length(m)) * step(0., dot(d, face)) * (1.6 + 3.4 * fbm(m * 1.7 + 11.)) * smoothstep(.95, .35, thick);
  c += moon * (pow(close, 30.) * (.16 + 1.1 * thick * (1. - thick)) + pow(close, 5.) * .11 * c2);
  for (int i = 0; i < 6; i++) {
    float a = hash(float(i) * 7.3 + 3.), b = hash(float(i) * 3.1 + 8.), middle = (float(i) - 2.5) * .46 + (a - .5) * .3 + up * (.25 + .6 * b), broad = .022 + .05 * a + up * (.16 + .22 * b);
    float billow = fbm(vec2(side * 7. - up * 3., up * 6. - seconds * .035) + float(i) * 5.), body = smoothstep(1.1, .35, abs(side - middle) / broad + (billow - .5) * 1.9) * smoothstep(.95, .10, up / (.45 + .5 * b));
    c = mix(c, burning * .30 * exp(-up * 11.) * billow + above * .20 * billow * billow, body * .92);
  }
  c += vec3(.62, .72, 1.) * bolt * exp(-dot(q - where_, q - where_) * .55) * (.35 + 1.4 * thick) * 2.4;
  color = vec4(mix(haze + heaven(d) * .35, c, smoothstep(-.01, .10, d.y)), 1.);
}`;

/** How much air there is on a way, when it gets thinner upwards: `scale` is 1 / the height at which a third is left. */
const AIR = `
float air(float slope, float far, float scale) { float k = slope * scale; return exp(-max(0., eye.y) * scale) * (abs(k) > 1e-4 ? (1. - exp(-far * k)) / k : far); }`;

/** Fog, and the beams that the searchlights draw into it. This runs at half the size. */
const FOG = `${HEAD}${WORLD}${AIR}
in vec2 at; out vec4 color; uniform sampler2D depth; uniform mat3 aim; uniform vec2 wide, planes; uniform float dust;
void main() {
  float z = textureLod(depth, at, 0.).r; vec3 d = aim * vec3((at * 2. - 1.) * wide, 1.); float ahead = planes.x * planes.y / (planes.y - z * (planes.y - planes.x)), long_ = length(d), far = min(ahead * long_, 1400.); d /= long_;
  // Two layers: fog up to the top of the wall, and the dust that the feet of so many raise.
  float fog = murk * air(d.y, far, .045), low = dust * air(d.y, far, .45), left = exp(-max(0., fog + low));
  float city = max(0., -d.z / max(1e-3, length(d.xz))), toMoon = max(0., dot(d, normalize(MOON * vec3(1., .4, 1.))));
  vec3 c = (haze + burning * (pow(city, 4.) * .055 + .002) + moon * pow(toMoon, 6.) * .20) * (1. - left);
  float start = hash(ivec3(gl_FragCoord.xy, int(seconds * 60.))); vec3 beam = vec3(0.);
  for (int i = 0; i < ${SPOTS}; i++) {
    // Where does the line of sight run inside the beam? That is where two surfaces meet: a line and a cone.
    vec3 from = -spots[i * 3].xyz, way = spots[i * 3 + 1].xyz; float edge = spots[i * 3].w, k = edge * edge, dv = dot(d, way), fv = dot(from, way), a = dv * dv - k, b = dv * fv - dot(d, from) * k, e = fv * fv - dot(from, from) * k, root = b * b - a * e;
    if (root <= 0. || spots[i * 3 + 2].x < .01) continue;
    root = sqrt(root); float t1 = (-b - root) / a, t2 = (-b + root) / a, near = min(t1, t2), end = max(t1, t2);
    if (a > 0.) { if (dv > 0.) { near = end; end = 1e4; } else { end = near; near = 0.; } }
    else if (fv + dv * (near + end) * .5 < 0.) continue;                                            // that is the cone behind the lamp
    near = max(0., near); end = min(far, end); if (end <= near) continue;
    end = min(end, near + 260.); float pace = (end - near) / 12., sum = 0., reach = spots[i * 3 + 1].w;
    for (int s = 0; s < 12; s++) {
      float t = near + (float(s) + start) * pace; vec3 p = d * t, v = p + from; float r = length(v), round_ = smoothstep(edge, 1., dot(v / r, way));
      sum += round_ * round_ / (1. + r * r / (reach * reach * .16)) * (.35 + 1.1 * noise((p.xz + eye.xz) * .055 + vec2(p.y * .06, seconds * .16))) * exp(-max(0., p.y + eye.y) * .010) * exp(-murk * .6 * t) * smoothstep(-6., 70., t);   // a beam around the camera itself would be a white wall
    }
    beam += spots[i * 3 + 2].rgb * sum * pace * (.6 + 1.4 * pow(max(0., dv), 4.));
  }
  beam *= min(murk, .0060) * 3.; c += beam / (1. + dot(beam, vec3(.33)) * 4.2);
  for (int i = 0; i < ${LAMPS}; i++) {                                                             // and a glow around every other light
    vec4 from = lamps[i * 2]; if (from.w <= 0.) continue;
    float t = clamp(dot(from.xyz, d), 0., far), r = length(from.xyz - d * t) / from.w;
    c += lamps[i * 2 + 1].rgb * exp(-r * r * 11.) * .035 * lamps[i * 2 + 1].w;
  }
  color = vec4(c, left);
}`;

/** The picture so far, seen through the fog. */
const THROUGH = `${HEAD}
in vec2 at; out vec4 color; uniform sampler2D light, fog;
void main() { vec4 f = texture(fog, at); color = vec4(texture(light, at).rgb * f.a + f.rgb, 1.); }`;

/**
 * The cloud of the bomb. Nothing of it is a picture: the shader walks along each line of sight, asks at every step how much
 * smoke is there and how hot it is, and how much of the moon's light arrives. A formula gives the smoke's shape (a ring that
 * rolls, a stem, dust at its foot), and noise gives it its heaps. This runs at half the size.
 */
const CLOUD = `${HEAD}${WORLD}${AIR}
in vec2 at; out vec4 color; uniform sampler3D swirl; uniform sampler2D depth; uniform mat3 aim; uniform vec2 wide, planes; uniform vec4 bomb;
float age, high, ring, thick;
// x: how dense the smoke is at a place, as seen from the cloud's foot; y: how hot.
vec2 smoke(vec3 p) {
  float q = length(p.xz), a = atan(p.z, p.x) / TURN; vec2 s = vec2(q - ring, p.y - high);
  // The ring rolls: up on its inside, outwards at the top, and down on the outside. The noise goes with it.
  vec2 t = turned(age * .42) * s;
  float cap = length(s * vec2(1., 1.08)) - thick, dome = (length(vec3(p.x, (p.y - high - thick * .15) * 1.9, p.z)) - ring * 1.05) * .55;
  float trunk = max(q - (6. + ring * .10 + 17. * exp(-p.y * .07) + thick * .5 * smoothstep(high * .45, high, p.y)), p.y - high), skirt = (length(vec3(p.x, p.y * (5.5 + 2. * sin(a * 31. + 2.)), p.z)) - (36. + ring * 1.2) * (1. + .16 * sin(a * 19.) + .11 * sin(a * 44. + 1.))) * .20;
  float head = min(cap, dome), low = min(trunk, skirt), h = clamp(.5 + .5 * (low - head) / 16., 0., 1.), d = mix(low, head, h) - 16. * h * (1. - h), n;
  if (d > 30.) return vec2(0.);
  float n1 = h < 1. ? texture(swirl, vec3(p.x, p.y - age * 17., p.z) / 74.).r * .6 + texture(swirl, vec3(p.x, p.y - age * 21., p.z) / 27.).r * .4 : 0.;
  float n2 = h > 0. ? texture(swirl, vec3(t / 88., a * 5.)).r * .62 + texture(swirl, vec3(t / 31., a * 14.)).r * .38 : 0.;
  n = mix(n1, n2, h); d += (.52 - n) * mix(17., thick * 1.3, h);
  float hot = exp(-dot(s, s) / (thick * thick * .55)) * h + .5 * smoothstep(high * .15, high, p.y) * exp(-q * q / 220.);
  return vec2(smoothstep(0., -8., d), hot * (.10 + 1.5 * smoothstep(.66, .34, n)));                // between the heaps one looks into the fire
}
void main() {
  age = bomb.w; float grow = 1. - exp(-age * .20); high = 14. + 178. * (1. - exp(-age * .155)); ring = 12. + 58. * grow; thick = 15. + 30. * grow; color = vec4(0.);
  float z = textureLod(depth, at, 0.).r; vec3 d = aim * vec3((at * 2. - 1.) * wide, 1.); float ahead = planes.x * planes.y / (planes.y - z * (planes.y - planes.x)), long_ = length(d), far = ahead * long_; d /= long_;
  // Only the way through a cylinder around the cloud counts.
  vec3 from = -bomb.xyz; float broad = ring + thick * 1.7 + 6., top = high + thick * 1.8, a = dot(d.xz, d.xz), b = dot(from.xz, d.xz), root = b * b - a * (dot(from.xz, from.xz) - broad * broad);
  if (root <= 0.) return;
  float t1 = -from.y / d.y, t2 = (top - from.y) / d.y, near = max(max(0., (-b - sqrt(root)) / a), min(t1, t2)), end = min(min(far, (-b + sqrt(root)) / a), max(t1, t2));
  if (end <= near) return;
  float pace = (end - near) / 48., t = near + pace * hash(ivec3(gl_FragCoord.xy, int(seconds * 60.))), left = 1., mean = 0., heat = exp(-age * .125);
  vec3 sum = vec3(0.), silver = moon * (.60 + 3.2 * pow(max(0., dot(d, MOON)), 4.));
  for (int i = 0; i < 48 && left > .02; i++, t += pace) {
    vec3 p = from + d * t; vec2 s = smoke(p);
    if (s.x < .01) continue;
    float shade = smoke(p + MOON * 6.).x * 9. + smoke(p + MOON * 19.).x * 18. + smoke(p + MOON * 48.).x * 34., city = smoke(p + FIRE * 11.).x;
    vec3 c = silver * (.03 + exp(-shade * .085)) + above * (.35 + .5 * p.y / top) + burning * .055 * exp(-city * 1.9);
    // The fire inside lights the smoke from below and between the heaps, and where it is hottest one sees it.
    vec2 k = vec2(length(p.xz) - ring, p.y - high); float hot = s.y * heat;
    c += vec3(1., .27, .045) * heat * heat * 7. * exp(-length(k + vec2(0., thick * .6)) / (thick * .75)) * (1.12 - s.x) * (.25 + s.y);
    c = c * mix(vec3(.30, .245, .205), vec3(.42, .36, .31), clamp(p.y / high, 0., 1.)) + vec3(1., .07 + .55 * hot, .008 + .30 * hot * hot) * hot * hot * 10.;
    float much = 1. - exp(-s.x * .15 * pace);
    sum += left * much * c; mean += left * much * t; left *= 1. - much;
  }
  float much = 1. - left; if (much < .003) return;
  float clear = exp(-murk * .8 * air(d.y, mean / much, .045)); color = vec4(sum * clear + haze * 1.2 * (1. - clear) * much, much);
}`;

/** Lays a picture that was drawn at half the size over the light. */
const LAY = `${HEAD}
in vec2 at; out vec4 color; uniform sampler2D from; void main() { color = texture(from, at); }`;

/**
 * Noise in three dimensions that looks like heaped balls: for each place, how near the next of some scattered points is, once
 * for large balls and once for small ones.
 * @param {number} size How many places there are along each side; at the edges it starts over.
 * @returns {Uint8Array} One byte for each place.
 */
function makeSwirl(size) {
  const roll = dice(5), sum = new Float32Array(size ** 3);
  for (const [cells, share] of [[4, .65], [8, .35]]) {
    const points = Float32Array.from({ length: cells ** 3 * 3 }, roll), around = (c) => (c + cells) % cells;
    for (let z = 0, at = 0; z < size; z++) for (let y = 0; y < size; y++) for (let x = 0; x < size; x++, at++) {
      const px = x * cells / size, py = y * cells / size, pz = z * cells / size;
      let least = 9;
      for (let k = Math.floor(pz) - 1; k < pz + 1; k++) for (let j = Math.floor(py) - 1; j < py + 1; j++) for (let i = Math.floor(px) - 1; i < px + 1; i++) {
        const p = ((around(k) * cells + around(j)) * cells + around(i)) * 3, u = i + points[p] - px, v = j + points[p + 1] - py, w = k + points[p + 2] - pz, d = u * u + v * v + w * w;
        if (d < least) least = d;
      }
      sum[at] += share * (1 - Math.min(1, Math.sqrt(least)));
    }
  }
  const most = sum.reduce((a, b) => Math.max(a, b)), least = sum.reduce((a, b) => Math.min(a, b));
  return Uint8Array.from(sum, (v) => (v - least) / (most - least) * 255);
}

/** Smoke, fire, sparks and tracers: soft squares that face the camera, drawn out along their way when they are fast. */
const PUFF = `${HEAD}
layout(location = 0) in vec4 place; layout(location = 1) in vec4 tint; layout(location = 2) in vec4 more; uniform mat4 lens; uniform mat3 aim; out vec2 on; out vec4 hue; flat out vec4 sort; out float ahead; out vec3 at;
void main() {
  vec2 q = vec2(gl_VertexID & 1, gl_VertexID >> 1) * 2. - 1.; vec3 p = place.xyz, side = aim[0], up = aim[1]; on = q; hue = tint; sort = vec4(more.w, place.w, more.y, 0.);
  if (more.w < .5) sort.w = more.x;
  if (more.w > 1.5) { vec3 v = more.xyz; up = cross(normalize(v), normalize(p)); up = normalize(up + 1e-5) * max(place.w, length(p) * .0009); p += v * q.x * .5 + up * q.y; sort.z = 0.; }
  else { float a = more.x; p += (side * (cos(a) * q.x - sin(a) * q.y) + up * (sin(a) * q.x + cos(a) * q.y)) * place.w; }
  gl_Position = lens * vec4(p, 1.); ahead = dot(p, aim[2]); at = p;
}`;
const PUFF_PAINT = `${HEAD}${WORLD}
in vec2 on; in vec4 hue; in vec3 at; flat in vec4 sort; in float ahead; out vec4 color; uniform sampler2D depth; uniform vec2 planes; uniform mat3 aim; uniform float grain;   // grain: how many pixels of the picture one of this target is wide
void main() {
  float z = texelFetch(depth, ivec2(gl_FragCoord.xy * grain), 0).r, wall = planes.x * planes.y / (planes.y - z * (planes.y - planes.x)), r = length(on), left = exp(-murk * .8 * ahead);
  if (ahead > wall + .2) discard;
  if (sort.x > 1.5) { float a = (1. - on.y * on.y) * smoothstep(1., .2, abs(on.x)); color = vec4(hue.rgb * a * left, 0.); return; }
  if (r > 1.) discard;
  if (sort.x < 0.) { color = vec4(hue.rgb * (1. - r * r) * left, 0.); return; }
  float soft = clamp((wall - ahead) / (sort.y * .7 + .05), 0., 1.) * smoothstep(sort.y * .25, sort.y * 1.1 + 1., ahead);
  if (sort.x > .5) {                                                                               // fire only adds light: white inside, red where it ends
    float n = fbm(on * 1.5 + sort.z * 40. - vec2(0., seconds * 1.3)), a = smoothstep(1., .0, r + (n - .45) * 1.5) * soft * hue.a; color = vec4(mix(hue.rgb * vec3(.55, .22, .12), hue.rgb * vec3(1.25, 1.5, 1.8), a) * a * a * left, 0.); return;
  }
  float n = fbm(on * 1.4 + sort.z * 40. + vec2(0., seconds * .12)), a = smoothstep(1., .1, r + (n - .5) * 1.3) * soft * hue.a;
  // Each cloud is lit like a ball with bumps. k is its slope at this pixel, as the camera sees it, turned into the world.
  vec2 u = on * 2.1 + sort.z * 40. + vec2(0., seconds * .12), bump = vec2(noise(u + vec2(.35, 0.)) - noise(u - vec2(.35, 0.)), noise(u + vec2(0., .35)) - noise(u - vec2(0., .35))), s = turned(sort.w) * (on - bump * 1.3);
  vec3 k = normalize(aim[0] * s.x + aim[1] * s.y - aim[2] * sqrt(max(.04, 1. - min(1., dot(s, s))))), q = at + eye;
  vec3 c = hue.rgb * (above * (1. + k.y) + haze + burning * (q.z < 100. ? .42 : .12) * max(0., dot(k, FIRE) * .7 + .3) + moon * max(0., dot(k, MOON) * .75 + .25) * .55);
  for (int i = 0; i < ${LAMPS}; i++) { vec4 from = lamps[i * 2]; if (from.w > 0.) { vec3 to = from.xyz - at; float l = length(to); c += hue.rgb * lamps[i * 2 + 1].rgb * pow(max(0., 1. - l / from.w), 2.) * max(0., dot(k, to / l) * .72 + .28); } }
  a *= .35 + .65 * left; color = vec4((c * left + (haze + burning * .01) * (1. - left)) * a, a);
}`;

/** Draws the plain, the wall and everybody on it. */
export class Night {
  /** @param {import("./kit.mjs").Kit} kit What to draw with. */
  constructor(kit) {
    this.kit = kit;
    this.body = kit.program(BODY, BODY_PAINT);
    this.shot = kit.program(SHOT, SHOT_PAINT);
    this.card = kit.program(CARD, CARD_PAINT);
    this.ground = kit.program(GROUND, GROUND_PAINT);
    this.block = kit.program(BLOCK, BLOCK_PAINT);
    this.sky = kit.program(COVER, SKY);
    this.fog = kit.program(COVER, FOG);
    this.through = kit.program(COVER, THROUGH);
    this.puff = kit.program(PUFF, PUFF_PAINT);
    this.dark = kit.program(SHADE, SHADE_PAINT);
    this.cloud = kit.program(COVER, CLOUD);
    this.lay = kit.program(COVER, LAY);
    this.blocks = 0;
    this.scars = new Uint8Array(1024 * 1024 * 2);
  }

  /** Makes the body, its movements and the small pictures of it. Once, when the programs are ready. */
  prepare() {
    const { kit } = this, { gl } = kit, { near, far } = makeBody(), { data, wide, high } = makeMoves();
    this.moves = kit.texture(wide, high, [gl.RGBA32F, gl.RGBA, gl.FLOAT], { data, nearest: true });
    this.entries = gl.createBuffer();
    this.room = 0;
    this.near = this.surface(near);
    this.far = this.surface(far);
    this.cards = gl.createVertexArray();
    gl.bindVertexArray(this.cards);
    this.instance();
    this.puffs = gl.createBuffer();
    this.puffAt = this.fields(this.puffs, [4, 4, 4]);
    this.blockData = gl.createBuffer();
    this.blockAt = this.fields(this.blockData, [3, 3, 2]);
    this.crowd = kit.texture(1024, 1024, [gl.RG8, gl.RG, gl.UNSIGNED_BYTE], { repeat: true });
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);                            // the world starts over along the wall only
    this.scar = kit.texture(1024, 1024, [gl.RG8, gl.RG, gl.UNSIGNED_BYTE], { repeat: true, data: this.scars });
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    this.swirl = kit.volume(48, makeSwirl(48));
    this.photograph(near.order.length);
  }

  /**
   * Puts a surface on the graphics chip, ready to be drawn many times.
   * @param {{data: Uint32Array, order: Uint16Array}} surface From {@link makeBody}.
   * @returns {{how: WebGLVertexArrayObject, count: number}} How to read it, and how many corners its triangles have.
   */
  surface({ data, order }) {
    const { gl } = this.kit, how = gl.createVertexArray(), corners = gl.createBuffer(), triangles = gl.createBuffer();
    gl.bindVertexArray(how);
    gl.bindBuffer(gl.ARRAY_BUFFER, corners);
    gl.bufferData(gl.ARRAY_BUFFER, data, gl.STATIC_DRAW);
    gl.enableVertexAttribArray(0); gl.vertexAttribPointer(0, 3, gl.FLOAT, false, 20, 0);
    gl.enableVertexAttribArray(1); gl.vertexAttribPointer(1, 4, gl.BYTE, true, 20, 12);
    gl.enableVertexAttribArray(2); gl.vertexAttribIPointer(2, 4, gl.UNSIGNED_BYTE, 20, 16);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, triangles);
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, order, gl.STATIC_DRAW);
    this.instance();
    return { how, count: order.length };
  }

  /**
   * Tells how to read the module's entries, one for each body. The arrays begin where a list begins, so this is said again
   * before each list.
   * @param {number} [from] The place of the first entry in bytes.
   */
  instance(from = 0) {
    const { gl } = this.kit;
    gl.bindBuffer(gl.ARRAY_BUFFER, this.entries);
    for (let i = 3; i < 7; i++) { gl.enableVertexAttribArray(i); gl.vertexAttribDivisor(i, 1); }
    gl.vertexAttribPointer(3, 3, gl.FLOAT, false, 20, from);
    gl.vertexAttribPointer(4, 2, gl.BYTE, true, 20, from + 12);
    gl.vertexAttribIPointer(5, 2, gl.UNSIGNED_BYTE, 20, from + 14);
    gl.vertexAttribIPointer(6, 1, gl.UNSIGNED_INT, 20, from + 16);
  }

  /**
   * Tells how to read a buffer of floating-point numbers, one entry for each thing.
   * @param {WebGLBuffer} buffer The buffer.
   * @param {number[]} parts How many numbers each field has.
   * @returns {WebGLVertexArrayObject} How to read it.
   */
  fields(buffer, parts) {
    const { gl } = this.kit, how = gl.createVertexArray(), size = parts.reduce((a, b) => a + b) * 4;
    gl.bindVertexArray(how);
    gl.bindBuffer(gl.ARRAY_BUFFER, buffer);
    for (let i = 0, at = 0; i < parts.length; at += parts[i++] * 4) { gl.enableVertexAttribArray(i); gl.vertexAttribPointer(i, parts[i], gl.FLOAT, false, size, at); gl.vertexAttribDivisor(i, 1); }
    return how;
  }

  /**
   * Takes the small pictures: every kind of movement at eight moments from eight sides, from the ground and from above.
   * @param {number} count How many corners the fine surface's triangles have.
   */
  photograph(count) {
    const { kit } = this, { gl } = kit, across = SIDES * MOMENTS, down = CLIPS.length * 2, w = across * CELL[0], h = down * CELL[1], frame = gl.createFramebuffer(), deep = gl.createRenderbuffer();
    gl.bindFramebuffer(gl.FRAMEBUFFER, frame);
    [this.slopes, this.stuffs] = [0, 1].map((i) => {
      const id = gl.createTexture();
      gl.bindTexture(gl.TEXTURE_2D, id);
      gl.texStorage2D(gl.TEXTURE_2D, 4, gl.RGBA8, w, h);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
      gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0 + i, gl.TEXTURE_2D, id, 0);
      return id;
    });
    gl.bindRenderbuffer(gl.RENDERBUFFER, deep);
    gl.renderbufferStorage(gl.RENDERBUFFER, gl.DEPTH_COMPONENT24, w, h);
    gl.framebufferRenderbuffer(gl.FRAMEBUFFER, gl.DEPTH_ATTACHMENT, gl.RENDERBUFFER, deep);
    gl.drawBuffers([gl.COLOR_ATTACHMENT0, gl.COLOR_ATTACHMENT1]);
    gl.viewport(0, 0, w, h);
    gl.clearColor(.5, .5, 1, 0);
    gl.enable(gl.DEPTH_TEST);
    gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
    gl.bindVertexArray(this.near.how);
    for (let clip = 0; clip < CLIPS.length; clip++) for (let steep = 0; steep < 2; steep++) for (let side = 0; side < SIDES; side++) for (let moment = 0; moment < MOMENTS; moment++) {
      const x = side * MOMENTS + moment, y = clip * 2 + steep, row = clip * FRAMES + (CLIPS[clip] === "lie" ? moment : moment * FRAMES / MOMENTS);
      kit.use(this.shot, { moves: this.moves, pose: [row, side / SIDES * Math.PI * 2, steep ? .78 : .12, 0], cell: [(x + .5) / across * 2 - 1, (y + .5) / down * 2 - 1, 1 / across, 1 / down] });
      gl.drawElementsInstanced(gl.TRIANGLES, count, gl.UNSIGNED_SHORT, 0, 1);
    }
    gl.disable(gl.DEPTH_TEST);
    for (const id of [this.slopes, this.stuffs]) { gl.bindTexture(gl.TEXTURE_2D, id); gl.generateMipmap(gl.TEXTURE_2D); }
    gl.deleteFramebuffer(frame);
    gl.deleteRenderbuffer(deep);
  }

  /**
   * Makes the targets for a new size.
   * @param {number} w The picture's width.
   * @param {number} h Its height.
   * @param {number} samples How many samples a pixel gets where edges are.
   */
  fit(w, h, samples) {
    const { kit } = this;
    kit.melt(this.solid); kit.drop(this.scene); kit.drop(this.air); kit.drop(this.shade); kit.drop(this.veil); kit.drop(this.smoke);
    this.samples = samples;
    this.solid = kit.solid(w, h, samples);
    this.scene = kit.target(w, h, { depth: true });
    this.air = kit.target(w >> 1, h >> 1);
    this.veil = kit.target(w >> 1, h >> 1);
    this.smoke = kit.target(w >> 1, h >> 1);
    this.shade = kit.target(w >> 1, h >> 1, { format: [kit.gl.RGBA8, kit.gl.RGBA, kit.gl.UNSIGNED_BYTE] });
  }

  /**
   * Sets what is made of blocks.
   * @param {number[]} list Eight numbers for each: its middle, half its size, what it is made of, and how bright a lamp is.
   */
  build(list) {
    const { gl } = this.kit;
    this.blocks = list.length / 8;
    gl.bindBuffer(gl.ARRAY_BUFFER, this.blockData);
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array(list), gl.STATIC_DRAW);
  }

  /**
   * Burns a round spot into the ground.
   * @param {number} x Its middle along the wall. @param {number} z Its middle away from the wall. @param {number} r Its radius. @param {number} hot How much it glows, 0 to 1.
   */
  scorch(x, z, r, hot) {
    const { gl } = this.kit, top = Math.max(0, Math.floor(z - r)), bottom = Math.min(1023, Math.ceil(z + r));
    for (let j = top; j <= bottom; j++) for (let i = Math.floor(x - r); i <= x + r; i++) {
      const a = Math.atan2(j - z, i - x), d = Math.hypot(i - x, j - z) / r * (1 + .28 * Math.sin(a * 5 + x) + .18 * Math.sin(a * 11 + z)) + Math.random() * .22, at = (j * 1024 + (i & 1023)) * 2;
      if (d > 1) continue;
      this.scars[at] = Math.max(this.scars[at], 255 * Math.min(1, 1.6 * (1 - d)));
      this.scars[at + 1] = Math.max(this.scars[at + 1], 255 * hot * (1 - d));
    }
    gl.bindTexture(gl.TEXTURE_2D, this.scar);
    gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, top, 1024, bottom - top + 1, gl.RG, gl.UNSIGNED_BYTE, this.scars, top * 2048);
  }

  /** Lets the spots cool down, an eighth of the ground at a time. @param {number} turn Which picture this is. */
  cool(turn) {
    const { gl } = this.kit, from = (turn % 32) * 32 * 2048;
    for (let i = from + 1; i < from + 65536; i += 2) if (this.scars[i]) this.scars[i] = Math.max(0, this.scars[i] - 11);
    gl.bindTexture(gl.TEXTURE_2D, this.scar);
    gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, (turn % 32) * 32, 1024, 32, gl.RG, gl.UNSIGNED_BYTE, this.scars, from);
  }

  /**
   * Draws one picture into `kit.light`.
   * @param {object} picture What to draw. `bytes` and `lists` are the module's memory and in it, for near, farther and far
   *   bodies, the place and number of their entries; `crowd` the place of the map of piles. `eye`, `lens`, `aim`, `wide` and
   *   `planes` are the camera. `air` has the light of the night, `dust` how thick it is over the ground, `spots` and `lamps` the lights, `puffs` the smoke and
   *   fire (`soft`) and the sparks, rain and ashes (`sharp`), twelve numbers each, `bomb` the place of its foot and its age in seconds or null, `rain` how wet it is, 0 to 1, `calm` how many of the bodies only stagger, `way` how far the horde has come, `seconds` the time, `bolt` and `where` the lightning.
   */
  draw({ bytes, lists, crowd, eye, lens, aim, wide, planes, air, dust, spots, lamps, puffs, bomb, rain, calm, way, seconds, bolt, where }) {
    const { kit } = this, { gl } = kit, world = { eye, ...air, spots, lamps, crowd: this.crowd, seconds }, total = lists.reduce((sum, [, count]) => sum + count, 0);
    gl.bindTexture(gl.TEXTURE_2D, this.crowd);
    gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, 1024, 1024, gl.RG, gl.UNSIGNED_BYTE, bytes, crowd);
    gl.bindBuffer(gl.ARRAY_BUFFER, this.entries);
    if (total * 20 > this.room) gl.bufferData(gl.ARRAY_BUFFER, this.room = Math.max(total * 24, 1 << 20), gl.STREAM_DRAW);
    let at = 0;
    const from = lists.map(([place, count]) => { const own = at; if (count) gl.bufferSubData(gl.ARRAY_BUFFER, own, bytes, place, count * 20); at += count * 20; return own; });

    // The shadows on the ground: from the fire, under the feet, and from the two searchlights that count most.
    kit.into(this.shade);
    gl.clearColor(0, 0, 0, 0);
    gl.clear(gl.COLOR_BUFFER_BIT);
    gl.enable(gl.BLEND);
    gl.blendEquation(gl.MAX);
    const lights = [[-.146, .238, -.960, 0], [0, 1, 0, -1], ...[0, 1].map((i) => [...spots.subarray(i * 12, i * 12 + 3), 1])];
    for (const [i, light] of lights.entries()) {
      if (i > 1 && spots[(i - 2) * 12 + 8] < .1 || i === 0 && eye[2] < 150) continue;
      gl.colorMask(i === 0, i === 1, i === 2, i === 3);
      kit.use(this.dark, { lens, eye, calm, stuffs: this.stuffs, from: light, cone: i > 1 ? [...spots.subarray((i - 2) * 12 + 4, (i - 2) * 12 + 7), spots[(i - 2) * 12 + 3]] : [0, 0, 0, 0] });
      gl.bindVertexArray(this.cards);
      for (const list of [0, 1]) if (lists[list][1]) { this.instance(from[list]); gl.drawArraysInstanced(gl.TRIANGLE_STRIP, 0, 4, lists[list][1]); }
    }
    gl.colorMask(true, true, true, true);
    gl.blendEquation(gl.FUNC_ADD);

    gl.disable(gl.BLEND);
    gl.bindFramebuffer(gl.FRAMEBUFFER, this.solid.frame);
    gl.viewport(0, 0, kit.w, kit.h);
    gl.enable(gl.DEPTH_TEST);
    gl.depthMask(true);
    gl.clearColor(0, 0, 0, 1);
    gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
    // The blocks first: whatever the wall hides costs little after that.
    kit.use(this.block, { ...world, lens });
    gl.bindVertexArray(this.blockAt);
    gl.drawArraysInstanced(gl.TRIANGLES, 0, 36, this.blocks);
    const common = { ...world, lens, calm, moves: this.moves };
    for (const [i, { how, count }] of [[0, this.near], [1, this.far]]) {
      if (!lists[i][1]) continue;
      kit.use(this.body, { ...common, smooth_: i ? 0 : 1 });
      gl.bindVertexArray(how);
      this.instance(from[i]);
      gl.drawElementsInstanced(gl.TRIANGLES, count, gl.UNSIGNED_SHORT, 0, lists[i][1]);
    }
    if (lists[2][1]) {
      kit.use(this.card, { ...common, slopes: this.slopes, stuffs: this.stuffs, samples: this.samples });
      if (this.samples > 1) gl.enable(gl.SAMPLE_ALPHA_TO_COVERAGE);
      gl.bindVertexArray(this.cards);
      this.instance(from[2]);
      gl.drawArraysInstanced(gl.TRIANGLE_STRIP, 0, 4, lists[2][1]);
      gl.disable(gl.SAMPLE_ALPHA_TO_COVERAGE);
    }
    gl.bindVertexArray(kit.empty);
    kit.use(this.ground, { ...world, lens, scars: this.scar, shade: this.shade.texture, speed: way, rain });
    gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
    // The sky last, and only where nothing else is.
    gl.depthFunc(gl.LEQUAL);
    gl.depthRange(1, 1);
    kit.use(this.sky, { ...world, aim, wide, bolt, where_: where });
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    gl.depthRange(0, 1);
    gl.depthFunc(gl.LESS);
    gl.disable(gl.DEPTH_TEST);

    kit.settle(this.solid, this.scene);
    kit.cover(this.fog, { ...world, depth: this.scene.depth, aim, wide, planes, dust }, this.air);
    kit.cover(this.through, { light: this.scene.texture, fog: this.air.texture }, kit.light);
    if (bomb) {
      kit.cover(this.cloud, { ...world, swirl: this.swirl, depth: this.scene.depth, aim, wide, planes, bomb }, this.veil);
      gl.enable(gl.BLEND);
      gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
      kit.cover(this.lay, { from: this.veil.texture }, kit.light);
      gl.disable(gl.BLEND);
    }
    // Clouds of smoke lie over each other, ten and more deep after an explosion near by. They have no fine edges, so they are drawn
    // with a quarter of the pixels and then laid over the picture. Sparks and rain are thin and need all of them.
    gl.enable(gl.BLEND);
    gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
    if (puffs.soft.length) {
      kit.into(this.smoke);
      gl.clearColor(0, 0, 0, 0);
      gl.clear(gl.COLOR_BUFFER_BIT);
      this.float(puffs.soft, { ...world, lens, aim, planes, depth: this.scene.depth, grain: 2 });
      kit.cover(this.lay, { from: this.smoke.texture }, kit.light);
    }
    if (puffs.sharp.length) { kit.into(kit.light); this.float(puffs.sharp, { ...world, lens, aim, planes, depth: this.scene.depth, grain: 1 }); }
    gl.disable(gl.BLEND);
  }

  /** Draws what floats in the air into the current target. @param {number[]} puffs Twelve numbers for each, the farthest first. @param {object} values The uniforms. */
  float(puffs, values) {
    const { kit } = this, { gl } = kit;
    gl.bindBuffer(gl.ARRAY_BUFFER, this.puffs);
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array(puffs), gl.STREAM_DRAW);
    kit.use(this.puff, values);
    gl.bindVertexArray(this.puffAt);
    gl.drawArraysInstanced(gl.TRIANGLE_STRIP, 0, 4, puffs.length / 12);
  }
}
