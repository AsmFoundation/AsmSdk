/**
 * What the three screensavers draw with: WebGL 2 programs, targets that hold more light than a screen can show, and the
 * last step, which turns light into a picture as a camera does: glow around what is bright, an exposure that follows the
 * scene, a film's tones, a little grain.
 *
 * A saver draws light into `kit.light` and calls `kit.finish()`. It runs in a worker, on a canvas that the page has
 * handed over, so nothing here touches the page.
 */

/** The vertex shader of everything that covers a whole target. `at` runs from 0 to 1, and up is positive. */
export const COVER = `#version 300 es
out vec2 at;
void main() { at = vec2(gl_VertexID & 1, gl_VertexID >> 1) * 2.; gl_Position = vec4(at * 2. - 1., 0., 1.); }`;

/**
 * What every other shader begins with: precision, a few numbers, and noise that looks alike on every graphics chip. The
 * noise takes its random numbers from a texture, `dots`, which {@link Kit.use} sets by itself. It could work them out in
 * place, but then the compiler copies that work to every call: one shader took it 22 seconds, and takes it one like this.
 */
export const HEAD = `#version 300 es
precision highp float; precision highp int; precision highp sampler2D; precision highp usampler2D; precision highp sampler2DArray; precision highp sampler3D;
const float TURN = 6.2831853;
uint mixed(uint x) { x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; return x ^ (x >> 16); }
float hash(ivec2 p) { return float(mixed(uint(p.x) * 0x9E3779B1u ^ mixed(uint(p.y)))) * 2.3283064e-10; }
float hash(ivec3 p) { return float(mixed(uint(p.x) * 0x9E3779B1u ^ mixed(uint(p.y) + 0x51ED270Bu * uint(p.z)))) * 2.3283064e-10; }
float hash(float n) { return float(mixed(floatBitsToUint(n))) * 2.3283064e-10; }
uniform sampler2D dots;
float noise(vec2 p) {
  ivec2 i = ivec2(floor(p)), a = i & 255, b = (i + 1) & 255; vec2 f = fract(p); f = f * f * (3. - 2. * f);
  return mix(mix(texelFetch(dots, a, 0).r, texelFetch(dots, ivec2(b.x, a.y), 0).r, f.x), mix(texelFetch(dots, ivec2(a.x, b.y), 0).r, texelFetch(dots, b, 0).r, f.x), f.y);
}
float fbm(vec2 p) { float v = 0., a = .5; for (int i = 0; i < 5; i++) { v += a * noise(p); p = mat2(1.6, 1.2, -1.2, 1.6) * p + 7.3; a *= .5; } return v; }
mat2 turned(float a) { float c = cos(a), s = sin(a); return mat2(c, s, -s, c); }
`;

/** Halves a picture. The first time it also weighs single bright pixels down, which would flicker as large glows. */
const HALVE = `${HEAD}
in vec2 at; out vec4 color; uniform sampler2D from; uniform vec2 texel; uniform float first;
void main() {
  vec3 sum = vec3(0.); float weights = 0.;
  for (int i = 0; i < 4; i++) {
    vec3 c = max(texture(from, at + (vec2(i & 1, i >> 1) - .5) * texel).rgb, 0.);
    float w = first > 0. ? 1. / (1. + max(c.r, max(c.g, c.b))) : 1.;
    sum += c * w; weights += w;
  }
  color = vec4(sum / weights, 1.);
}`;

/** Doubles a picture softly; it is added to the next larger one. */
const DOUBLE = `${HEAD}
in vec2 at; out vec4 color; uniform sampler2D from; uniform vec2 texel;
void main() {
  vec3 c = vec3(0.);
  for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++) c += texture(from, at + vec2(x, y) * texel).rgb * float((2 - abs(x)) * (2 - abs(y))) / 16.;
  color = vec4(c, 1.);
}`;

/**
 * How bright the scene is, as one pixel that follows it slowly. A camera and an eye do the same: a cave opens up after a
 * second, and an explosion dazzles.
 */
const METER = `${HEAD}
out vec4 color; uniform sampler2D from, before; uniform float rate, fresh;
void main() {
  float sum = 0.;
  for (int y = 0; y < 8; y++) for (int x = 0; x < 12; x++) sum += log2(max(dot(textureLod(from, (vec2(x, y) + .5) / vec2(12., 8.), 0.).rgb, vec3(.25, .6, .15)), 1e-4));
  float now = sum / 96., last = texelFetch(before, ivec2(0), 0).r;
  color = vec4(fresh > 0. ? now : mix(last, now, rate));
}`;

/** The last step: light and glow through exposure and a film's tones to the screen. */
const PRINT = `${HEAD}
in vec2 at; out vec4 color; uniform sampler2D light, glow, meter; uniform float bloom, exposure, follow, vignette, grain, film, fade, seconds; uniform vec3 tint;
// The curve of a film: dark tones keep some depth, and bright colors turn towards white without a hard edge.
vec3 print(vec3 x) { return clamp((x * (2.51 * x + .03)) / (x * (2.43 * x + .59) + .14), 0., 1.); }
void main() {
  vec3 c = max(texture(light, at).rgb, 0.);
  c = mix(c, texture(glow, at).rgb, bloom);
  float seen = exp2(texelFetch(meter, ivec2(0), 0).r);
  c *= exposure * mix(1., clamp(.16 / seen, .25, 6.), follow) * tint;
  vec2 q = at - .5; c *= 1. - vignette * smoothstep(.10, .78, dot(q, q) * 1.7);
  c = mix(c / (1. + max(vec3(0.), c - .8) * .8), print(c), film);
  c = pow(clamp(c * fade, 0., 1.), vec3(1. / 2.2));
  color = vec4(c + (hash(ivec3(gl_FragCoord.xy, int(seconds * 60.))) - .5) * grain, 1.);
}`;

/** A canvas with its programs and targets. */
export class Kit {
  /**
   * @param {OffscreenCanvas} canvas Its size is the picture's size in the screen's own pixels.
   * @param {object} look How light becomes a picture: `bloom` (0 to 1, how much of the light spreads), `exposure`, `follow`
   *   (0 to 1, how far the exposure follows the scene), `vignette`, `grain` and `film` (1: a film's tones; 0: colors
   *   stay as they are painted, and only the brightest are bent back).
   * @throws {Error} When the browser has no WebGL 2, or cannot draw into targets of 16-bit floating-point numbers.
   */
  constructor(canvas, look) {
    this.canvas = canvas;
    this.look = { bloom: .1, exposure: 1, follow: 0, vignette: .3, grain: .02, film: 1, fade: 1, tint: [1, 1, 1], ...look };
    const gl = this.gl = canvas.getContext("webgl2", { antialias: false, alpha: false, depth: false, stencil: false, powerPreference: "high-performance" });
    if (!gl) throw new Error("This browser has no WebGL 2");
    if (!gl.getExtension("EXT_color_buffer_float") && !gl.getExtension("EXT_color_buffer_half_float")) throw new Error("This graphics chip cannot draw into floating-point targets");
    gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1);
    this.empty = gl.createVertexArray();
    const roll = dice(1), numbers = Uint8Array.from({ length: 65536 }, () => roll() * 256);
    this.dots = this.texture(256, 256, [gl.R8, gl.RED, gl.UNSIGNED_BYTE], { data: numbers, nearest: true, repeat: true });
    this.programs = [];
    this.halve = this.program(COVER, HALVE);
    this.double = this.program(COVER, DOUBLE);
    this.meter = this.program(COVER, METER);
    this.print = this.program(COVER, PRINT);
    this.meters = [this.target(1, 1), this.target(1, 1)];
    this.fresh = 1;
    this.w = this.h = 0;
    this.most = Infinity;                               // how many pixels a picture may have: weigh() finds out
  }

  /**
   * Begins to compile a program. The compiler may work beside this thread: {@link ready} says when all are done, and
   * asking a program for anything earlier would wait for it.
   * @param {string} vertex Source of the vertex shader.
   * @param {string} fragment Source of the fragment shader.
   * @param {string[]} [captured] Outputs of the vertex shader to write into a buffer.
   * @returns {{id: WebGLProgram, uniforms: ?Map<string, {at: WebGLUniformLocation, type: number}>}} The program.
   */
  program(vertex, fragment, captured) {
    const gl = this.gl, id = gl.createProgram(), shaders = [];
    for (const [kind, source] of [[gl.VERTEX_SHADER, vertex], [gl.FRAGMENT_SHADER, fragment]]) {
      const shader = gl.createShader(kind);
      gl.shaderSource(shader, source);
      gl.compileShader(shader);
      gl.attachShader(id, shader);
      shaders.push(shader);
    }
    if (captured) gl.transformFeedbackVaryings(id, captured, gl.INTERLEAVED_ATTRIBS);
    gl.linkProgram(id);
    const program = { id, uniforms: null, shaders };
    this.programs.push(program);
    return program;
  }

  /**
   * Looks the uniforms of a finished program up, so that {@link use} can set them by name and by their real type.
   * @param {object} program From {@link program}.
   * @throws {Error} With the compiler's words, when a source is wrong.
   */
  look_up(program) {
    const gl = this.gl, { id, shaders } = program;
    if (!gl.getProgramParameter(id, gl.LINK_STATUS)) throw new Error(shaders.map((shader) => gl.getShaderInfoLog(shader)).join("\n") || gl.getProgramInfoLog(id));
    program.uniforms = new Map();
    for (let i = 0; i < gl.getProgramParameter(id, gl.ACTIVE_UNIFORMS); i++) {
      const { name, type, size } = gl.getActiveUniform(id, i);
      program.uniforms.set(name.replace("[0]", ""), { at: gl.getUniformLocation(id, name), type, size });
    }
  }

  /**
   * Waits until every program is compiled, without holding up anything else.
   * @returns {Promise<void>} Done when all of them can be used at once.
   * @throws {Error} When one of them does not compile.
   */
  async ready() {
    const gl = this.gl, beside = gl.getExtension("KHR_parallel_shader_compile");
    for (const program of this.programs) {
      while (beside && !gl.getProgramParameter(program.id, beside.COMPLETION_STATUS_KHR)) await new Promise((done) => setTimeout(done, 10));
      if (!program.uniforms) this.look_up(program);
    }
  }

  /**
   * Makes a program current and sets its uniforms. Textures get their units in the order in which they come.
   * @param {object} program From {@link program}.
   * @param {object} values A number, an array or a texture for each uniform's name. Names that the compiler has dropped are
   *   ignored.
   */
  use(program, values) {
    const gl = this.gl;
    if (!program.uniforms) this.look_up(program);
    gl.useProgram(program.id);
    let unit = 0;
    for (const name in values) {
      const uniform = program.uniforms.get(name);
      if (!uniform) continue;
      const { at, type } = uniform, value = values[name], list = typeof value === "number" ? [value] : value;
      switch (type) {
        case gl.SAMPLER_2D: case gl.UNSIGNED_INT_SAMPLER_2D: case gl.SAMPLER_2D_ARRAY: case gl.SAMPLER_2D_SHADOW:
          gl.activeTexture(gl.TEXTURE0 + unit);
          gl.bindTexture(type === gl.SAMPLER_2D_ARRAY ? gl.TEXTURE_2D_ARRAY : gl.TEXTURE_2D, value);
          gl.uniform1i(at, unit++);
          break;
        case gl.SAMPLER_3D:
          gl.activeTexture(gl.TEXTURE0 + unit);
          gl.bindTexture(gl.TEXTURE_3D, value);
          gl.uniform1i(at, unit++);
          break;
        case gl.FLOAT: gl.uniform1fv(at, list); break;
        case gl.FLOAT_VEC2: gl.uniform2fv(at, list); break;
        case gl.FLOAT_VEC3: gl.uniform3fv(at, list); break;
        case gl.FLOAT_VEC4: gl.uniform4fv(at, list); break;
        case gl.FLOAT_MAT3: gl.uniformMatrix3fv(at, false, list); break;
        case gl.FLOAT_MAT4: gl.uniformMatrix4fv(at, false, list); break;
        case gl.INT: gl.uniform1iv(at, list); break;
        case gl.INT_VEC2: gl.uniform2iv(at, list); break;
        default: throw new Error(`The kit cannot set ${name} yet`);
      }
    }
    const dots = program.uniforms.get("dots");
    if (dots) {
      gl.activeTexture(gl.TEXTURE0 + unit);
      gl.bindTexture(gl.TEXTURE_2D, this.dots);
      gl.uniform1i(dots.at, unit);
    }
  }

  /**
   * Makes a texture.
   * @param {number} w Its width.
   * @param {number} h Its height.
   * @param {number[]} format Internal format, format and type, as `texImage2D` takes them.
   * @param {object} [more] `data` to fill it with, `nearest` to read it without smoothing, `repeat` to continue it at its
   *   edges, `mips` when it gets smaller copies of itself.
   * @returns {WebGLTexture} The texture.
   */
  texture(w, h, [inside, format, type], { data = null, nearest = false, repeat = false, mips = false } = {}) {
    const gl = this.gl, id = gl.createTexture(), wrap = repeat ? gl.REPEAT : gl.CLAMP_TO_EDGE, plain = nearest ? gl.NEAREST : gl.LINEAR;
    gl.bindTexture(gl.TEXTURE_2D, id);
    gl.texImage2D(gl.TEXTURE_2D, 0, inside, w, h, 0, format, type, data);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, mips ? gl.LINEAR_MIPMAP_LINEAR : plain);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, plain);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, wrap);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, wrap);
    return id;
  }

  /**
   * Makes a texture with three dimensions, which is read smoothly and starts over at its edges.
   * @param {number} size How many bytes it has along each side.
   * @param {Uint8Array} data The bytes, row after row and layer after layer.
   * @returns {WebGLTexture} The texture.
   */
  volume(size, data) {
    const gl = this.gl, id = gl.createTexture();
    gl.bindTexture(gl.TEXTURE_3D, id);
    gl.texImage3D(gl.TEXTURE_3D, 0, gl.R8, size, size, size, 0, gl.RED, gl.UNSIGNED_BYTE, data);
    for (const [name, value] of [[gl.TEXTURE_MIN_FILTER, gl.LINEAR], [gl.TEXTURE_MAG_FILTER, gl.LINEAR], [gl.TEXTURE_WRAP_S, gl.REPEAT], [gl.TEXTURE_WRAP_T, gl.REPEAT], [gl.TEXTURE_WRAP_R, gl.REPEAT]]) gl.texParameteri(gl.TEXTURE_3D, name, value);
    return id;
  }

  /**
   * Makes something to draw into, of 16-bit floating-point numbers unless told otherwise.
   * @param {number} w Its width.
   * @param {number} h Its height.
   * @param {object} [more] `format` for another kind of texture, `nearest` and `mips` as in {@link texture}, `depth` for a
   *   depth texture beside it.
   * @returns {{texture: WebGLTexture, frame: WebGLFramebuffer, w: number, h: number, depth: ?WebGLTexture}} The target.
   * @throws {Error} When the graphics chip does not draw into such a target.
   */
  target(w, h, { format, nearest, mips, depth } = {}) {
    const gl = this.gl, texture = this.texture(w, h, format ?? [gl.RGBA16F, gl.RGBA, gl.HALF_FLOAT], { nearest, mips }), frame = gl.createFramebuffer();
    gl.bindFramebuffer(gl.FRAMEBUFFER, frame);
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, texture, 0);
    let deep = null;
    if (depth) {
      deep = this.texture(w, h, [gl.DEPTH_COMPONENT24, gl.DEPTH_COMPONENT, gl.UNSIGNED_INT], { nearest: true });
      gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.DEPTH_ATTACHMENT, gl.TEXTURE_2D, deep, 0);
    }
    if (gl.checkFramebufferStatus(gl.FRAMEBUFFER) !== gl.FRAMEBUFFER_COMPLETE) throw new Error("This graphics chip refuses a target");
    return { texture, frame, w, h, depth: deep };
  }

  /**
   * Makes a target for solid things: with depth, and with several samples in each pixel, which smooth the edges.
   * @param {number} w Its width.
   * @param {number} h Its height.
   * @param {number} samples How many samples a pixel has; the chip may offer fewer. 0 draws without smoothing.
   * @returns {{frame: WebGLFramebuffer, w: number, h: number, parts: WebGLRenderbuffer[]}} The target. {@link settle} makes a picture
   *   of it, and {@link melt} gives its memory back.
   * @throws {Error} When the graphics chip does not draw into such a target.
   */
  solid(w, h, samples) {
    const gl = this.gl, frame = gl.createFramebuffer(), many = Math.min(samples, gl.getParameter(gl.MAX_SAMPLES)), parts = [];
    gl.bindFramebuffer(gl.FRAMEBUFFER, frame);
    for (const [at, format] of [[gl.COLOR_ATTACHMENT0, gl.RGBA16F], [gl.DEPTH_ATTACHMENT, gl.DEPTH_COMPONENT24]]) {
      const part = gl.createRenderbuffer();
      gl.bindRenderbuffer(gl.RENDERBUFFER, part);
      gl.renderbufferStorageMultisample(gl.RENDERBUFFER, many, format, w, h);
      gl.framebufferRenderbuffer(gl.FRAMEBUFFER, at, gl.RENDERBUFFER, part);
      parts.push(part);
    }
    if (gl.checkFramebufferStatus(gl.FRAMEBUFFER) !== gl.FRAMEBUFFER_COMPLETE) throw new Error("This graphics chip refuses a target with depth");
    return { frame, w, h, parts };
  }

  /**
   * Turns the samples of a solid target into a picture and its depth.
   * @param {object} from From {@link solid}.
   * @param {object} to From {@link target}, of the same size and with depth.
   */
  settle(from, to) {
    const gl = this.gl;
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, from.frame);
    gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, to.frame);
    gl.blitFramebuffer(0, 0, from.w, from.h, 0, 0, to.w, to.h, gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT, gl.NEAREST);
  }

  /**
   * Gives a solid target's memory back.
   * @param {?object} target From {@link solid}; nothing happens for null.
   */
  melt(target) {
    if (!target) return;
    for (const part of target.parts) this.gl.deleteRenderbuffer(part);
    this.gl.deleteFramebuffer(target.frame);
  }

  /**
   * Gives a target's memory back.
   * @param {?object} target From {@link target}; nothing happens for null.
   */
  drop(target) {
    if (!target) return;
    this.gl.deleteTexture(target.texture);
    if (target.depth) this.gl.deleteTexture(target.depth);
    this.gl.deleteFramebuffer(target.frame);
  }

  /**
   * Takes a new size for the picture and makes the targets that depend on it. The picture gets this size, or a smaller one when
   * the graphics chip is too slow for it ({@link weigh}). Then the browser enlarges it. `w` and `h` tell the size that it has.
   * @param {number} w The width in the screen's own pixels.
   * @param {number} h The height.
   * @returns {boolean} Whether anything changed. Targets of the saver's own have to be made again then, too.
   */
  fit(w, h) {
    this.wanted = [w, h];
    this.least = Math.min(.5, 960 / w);                 // smaller than that, one would see little more than fog
    const share = Math.min(1, Math.max(this.least, Math.sqrt(this.most / (w * h))));
    [w, h] = [Math.max(64, Math.round(w * share)), Math.max(64, Math.round(h * share))];
    if (this.w === w && this.h === h) return false;
    this.drop(this.light);
    for (const step of this.steps ?? []) this.drop(step);
    [this.canvas.width, this.canvas.height, this.w, this.h] = [w, h, w, h];
    this.light = this.target(w, h);
    this.steps = [];
    for (let i = 1; i <= 7; i++) this.steps.push(this.target(Math.max(2, w >> i), Math.max(2, h >> i)));
    return true;
  }

  /**
   * How long the graphics chip needs for a picture. What the processor does before does not count: it works on the next picture
   * while the chip draws this one, and a smaller picture would not make its part any shorter.
   * @param {() => void} draw Draws it, {@link finish} included.
   * @param {number} enough Milliseconds. What is faster than this is not drawn again.
   * @returns {number} Milliseconds, the best of some tries.
   */
  time(draw, enough) {
    const { gl } = this, pixel = new Uint8Array(4), start = performance.now();
    let best = 1e9;
    // A chip that has rested is slow for a moment, and prepares its programs for the first pictures. So it gets several
    // tries, and the best one counts. A chip that is far too slow is not asked for long.
    for (let i = 0; i < 8 && best > enough && (i < 3 || performance.now() - start < 200); i++) {
      draw();
      const given = performance.now();
      gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, pixel);                 // waits until everything is drawn
      best = Math.min(best, performance.now() - given);
    }
    return best;
  }

  /**
   * Finds out how large a picture this chip can draw in time, and lets no picture be larger from then on. Many graphics
   * chips are a part of the processor, and draw a tenth of what a large one does. They get a smaller picture: a little soft on
   * the screen, but it moves. Nobody sees the pictures drawn here, because a canvas shows only what is there in the end.
   * @param {() => void} draw Draws the heaviest picture of the show in the present size, {@link finish} included.
   * @param {(w: number, h: number) => void} fit Makes the saver's own targets for a size.
   * @returns {number} Milliseconds for such a picture in the size that it has from now on. More than some 25 means that the
   *   picture is as small as it gets, and that there has to be less in it.
   */
  weigh(draw, fit) {
    const [w, h] = this.wanted;
    /** Sets the most pixels. @param {number} most How many. @returns {number} How many the picture has then. */
    const take = (most) => { this.most = most; if (this.fit(w, h)) fit(this.w, this.h); return this.w * this.h; };
    const many = take(Infinity), large = this.time(draw, 10), few = take(0), small = this.time(draw, 6);
    // One part of the time grows with the picture, and the rest is there at any size.
    const grows = Math.max(1e-9, (large - small) / Math.max(1, many - few)), rest = Math.max(0, small - grows * few);
    // 60 pictures a second. If that cost more than half of the pixels, 40 have to do.
    let most = (15.5 - rest) / grows;
    if (most < many / 2) most = Math.min(many / 2, (24 - rest) / grows);
    return rest + grows * take(Math.max(0, most));
  }

  /**
   * Makes the picture smaller, because it takes too long after all.
   * @returns {boolean} False when it is as small as it gets.
   */
  lower() {
    if (this.w <= Math.ceil(this.wanted[0] * this.least)) return false;
    this.most = this.w * this.h * .66;
    return true;
  }

  /**
   * Makes a target current.
   * @param {?object} target From {@link target}; null is the screen.
   */
  into(target) {
    const gl = this.gl;
    gl.bindFramebuffer(gl.FRAMEBUFFER, target ? target.frame : null);
    gl.viewport(0, 0, target ? target.w : this.w, target ? target.h : this.h);
  }

  /**
   * Runs a program over every pixel of a target.
   * @param {object} program From {@link program}, with {@link COVER} as its vertex shader.
   * @param {object} values Its uniforms.
   * @param {?object} target Where to; null is the screen.
   */
  cover(program, values, target) {
    const gl = this.gl;
    this.into(target);
    this.use(program, values);
    gl.bindVertexArray(this.empty);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
  }

  /** Forgets how bright the scene was: after a cut, the exposure starts where it belongs. */
  cut() { this.fresh = 1; }

  /**
   * Adds the glow, finds the exposure and prints the light to the screen.
   * @param {number} seconds The time, for the grain.
   * @param {number} dt Seconds since the last picture, for the exposure.
   * @param {object} [light] The target to print, when it is not `kit.light`.
   */
  finish(seconds, dt, light = this.light) {
    const gl = this.gl;
    gl.disable(gl.BLEND);
    let from = light;
    for (const [i, step] of this.steps.entries()) {
      this.cover(this.halve, { from: from.texture, texel: [1 / from.w, 1 / from.h], first: i === 0 ? 1 : 0 }, step);
      from = step;
    }
    const [now, last] = this.meters;
    this.cover(this.meter, { from: this.steps[4].texture, before: last.texture, rate: 1 - Math.exp(-dt * 1.6), fresh: this.fresh }, now);
    this.meters.reverse();
    this.fresh = 0;
    gl.enable(gl.BLEND);
    gl.blendFunc(gl.ONE, gl.ONE);
    for (let i = this.steps.length - 1; i > 0; i--) this.cover(this.double, { from: this.steps[i].texture, texel: [1 / this.steps[i].w, 1 / this.steps[i].h] }, this.steps[i - 1]);
    gl.disable(gl.BLEND);
    // The steps have been added up. Divided by their number, the glow is as bright as the light it comes from.
    this.cover(this.print, { ...this.look, bloom: this.look.bloom / 5, light: light.texture, glow: this.steps[0].texture, meter: now.texture, seconds }, null);
  }
}

/**
 * Moves towards a value, equally fast at any number of pictures a second.
 * @param {number} from The value now.
 * @param {number} to Where it goes. It comes ever closer and never quite arrives.
 * @param {number} rate How fast: after 1 / rate seconds, two thirds of the way are done.
 * @param {number} dt Seconds since the last picture.
 * @returns {number} The value for this picture.
 */
export const ease = (from, to, rate, dt) => to + (from - to) * Math.exp(-rate * dt);

/**
 * A step from 0 to 1 that begins and ends without a jerk.
 * @param {number} from Up to here it is 0.
 * @param {number} to From here on it is 1.
 * @param {number} x Where to look.
 * @returns {number} The value there.
 */
export const smooth = (from, to, x) => { const t = Math.min(1, Math.max(0, (x - from) / (to - from))); return t * t * (3 - 2 * t); };

/**
 * A repeatable chance: the same seed gives the same numbers. Never use it where somebody could gain from guessing.
 * @param {number} seed Which row of numbers.
 * @returns {() => number} Gives the next number, from 0 up to 1.
 */
export const dice = (seed) => {
  let s = seed >>> 0;
  return () => {
    s = s + 0x6D2B79F5 | 0;
    let t = Math.imul(s ^ s >>> 15, 1 | s);
    t = t + Math.imul(t ^ t >>> 7, 61 | t) ^ t;
    return ((t ^ t >>> 14) >>> 0) / 4294967296;
  };
};
