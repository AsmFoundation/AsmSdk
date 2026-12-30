/**
 * A helper thread: a worker with an instance of its own, over the memory that all of them share. It says that it is
 * ready and then calls help(), which never returns. So this worker hears nothing that is sent to it later. It ends with
 * the worker that has started it.
 */
onmessage = async ({ data: { module, memory } }) => {
  const { exports } = await WebAssembly.instantiate(module, { env: { memory } });
  postMessage("ready");
  exports.help();
};
