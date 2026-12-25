// AsmSdk site: options for DocFX's modern template (docs/template/public/main.js).
//
// The modern template imports this module and reads the exported object:
//   - defaultTheme 'auto' follows the reader's OS setting; the toggle still switches it.
//   - iconLinks adds the GitHub icon to the top bar.
//   - configureHljs teaches highlight.js the names this site uses for NASM and WGSL code fences.
export default {
  defaultTheme: 'auto',
  iconLinks: [
    {
      icon: 'github',
      href: 'https://github.com/AsmFoundation/AsmSdk',
      title: 'AsmSdk on GitHub'
    }
  ],

  /**
   * Registers ```nasm and ```asm as aliases of highlight.js's x86asm grammar, so NASM
   * samples are highlighted wherever they are written with the natural fence name.
   * ```wgsl, WebGPU's shader language, has no grammar in highlight.js and would stay plain,
   * with a warning in the reader's console. It borrows Rust's, whose fn, let, comments and
   * number suffixes it shares.
   * @param {object} hljs The highlight.js instance the template uses.
   */
  configureHljs: (hljs) => {
    // Guards: a highlight.js build without the grammar would throw on the alias; keep pages working.
    if (hljs.getLanguage('x86asm')) {
      hljs.registerAliases(['nasm', 'asm'], { languageName: 'x86asm' })
    }
    if (hljs.getLanguage('rust')) {
      hljs.registerAliases(['wgsl'], { languageName: 'rust' })
    }
  }
}
