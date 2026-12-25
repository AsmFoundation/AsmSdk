/**
 * The pulls, computed by the graphics chip. WebAssembly has no instruction that reaches it. A page can, through
 * WebGPU, and what runs there is written in WebGPU's own language, WGSL. This file is the way there and back.
 */

/** Stars that each of the module's arrays has room for. */
const ROOM = 32768;

/** The work for one star. The chip does it for thousands of stars at once. The arithmetic is gravity.wasm.s's. */
const SHADER = `
  @group(0) @binding(0) var<storage, read> stars: array<f32>;         // x, y, z, mass: one array after the other
  @group(0) @binding(1) var<storage, read_write> pulls: array<f32>;   // x, y, z
  @group(0) @binding(2) var<uniform> count: u32;
  const room = ${ROOM}u;

  fn place(star: u32) -> vec3f { return vec3f(stars[star], stars[star + room], stars[star + 2 * room]); }

  @compute @workgroup_size(64)
  fn main(@builtin(global_invocation_id) id: vec3u) {
    let here = place(id.x);
    var sum = vec3f(0);
    for (var other = 0u; other < count; other++) {
      let way = place(other) - here;
      let near = inverseSqrt(dot(way, way) + 0.0025);
      sum += way * (stars[other + 3 * room] * near * near * near);
    }
    pulls[id.x] = sum.x;
    pulls[id.x + room] = sum.y;
    pulls[id.x + 2 * room] = sum.z;
  }`;

/**
 * Opens the graphics chip for the module's arrays.
 *
 * @param {WebAssembly.Memory} memory the module's memory. The chip cannot see it, so every pull copies there and back.
 * @param {number} stars where the ten arrays begin: the chip reads the first four and writes the next three.
 * @param {"high-performance" | "low-power"} preference which chip to ask for on a computer with two. It is a wish.
 *   Chrome on Windows does not grant it, so look at `name` for what came of it.
 * @returns {Promise<{name: string, pull: (count: number) => Promise<void>, close: () => void} | null>}
 *   `name` is the chip. `pull` resolves when the pulls are in the module's memory; it rejects when the chip has gone,
 *   after a driver's update for example. `close` gives the chip's memory back. Null where the browser offers no chip.
 * @throws {GPUPipelineError | DOMException} when the browser refuses the shader or gives no access to the chip.
 */
export async function openGpu(memory, stars, preference) {
  const wish = { powerPreference: preference };
  const adapter = await navigator.gpu?.requestAdapter(wish);
  if (!adapter) return null;
  const device = await adapter.requestDevice();
  const { STORAGE, UNIFORM, COPY_SRC, COPY_DST, MAP_READ } = GPUBufferUsage;
  const [input, output] = [4 * ROOM * 4, 3 * ROOM * 4];       // bytes: arrays x stars x 4
  const source = device.createBuffer({ size: input, usage: STORAGE | COPY_DST });
  const target = device.createBuffer({ size: output, usage: STORAGE | COPY_SRC });
  const count = device.createBuffer({ size: 4, usage: UNIFORM | COPY_DST });
  // The chip may not write into a buffer that JavaScript reads. So the pulls are copied once more, into this one.
  const answer = device.createBuffer({ size: output, usage: MAP_READ | COPY_DST });

  const pipeline = await device.createComputePipelineAsync({
    layout: "auto",
    compute: { module: device.createShaderModule({ code: SHADER }) },
  });
  const buffers = device.createBindGroup({
    layout: pipeline.getBindGroupLayout(0),
    entries: [source, target, count].map((buffer, binding) => ({ binding, resource: { buffer } })),
  });

  return {
    name: [adapter.info.vendor, adapter.info.architecture].filter(Boolean).join(" ") || "a chip without a name",
    async pull(howMany) {
      device.queue.writeBuffer(source, 0, memory.buffer, stars, input);
      device.queue.writeBuffer(count, 0, Uint32Array.of(howMany));
      const commands = device.createCommandEncoder();
      const pass = commands.beginComputePass();
      pass.setPipeline(pipeline);
      pass.setBindGroup(0, buffers);
      pass.dispatchWorkgroups(Math.ceil(howMany / 64));       // groups of 64 stars, as the shader says
      pass.end();
      commands.copyBufferToBuffer(target, 0, answer, 0, output);
      device.queue.submit([commands.finish()]);
      // The chip works now, and this thread is free until it is done.
      await answer.mapAsync(GPUMapMode.READ);
      const pulls = new Uint8Array(answer.getMappedRange());
      new Uint8Array(memory.buffer, stars + input, output).set(pulls);
      answer.unmap();
    },
    close: () => device.destroy(),
  };
}
