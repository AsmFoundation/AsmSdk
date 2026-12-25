/**
 * A helper thread: a worker with an instance of its own, over the memory that all of them share. It says that it is
 * ready and then calls help(), which never returns. So this worker hears nothing that is sent to it later. The page
 * ends it, by closing or with terminate().
 */
onmessage = async ({ data: { module, memory } }) => {
  const imports = { env: { memory } };
  const { exports } = await WebAssembly.instantiate(module, imports);
  postMessage("ready");
  exports.help();
};
