# Third-party notices

The `AsmFoundation.Sdk` package contains only this repository's own files
(Apache-2.0).

The `AsmFoundation.Toolchain.<rid>` packages also redistribute unmodified
tools. Their license texts travel inside each package, in `tools/`:

| Component | Version | License | File in the package |
|---|---|---|---|
| [NASM](https://www.nasm.us) (`nasm`) | 3.02 | BSD-2-Clause | `tools/LICENSE.nasm.txt` |
| [LLVM](https://llvm.org) (`lld`, `llvm-ar`, `llvm-readobj`) | 23.1.5 | Apache-2.0 WITH LLVM-exception | `tools/LICENSE.llvm.txt` |

**Where the binaries come from:**

- **NASM on Windows:** the official `nasm-3.02-win64.zip`.
- **NASM on Linux and macOS:** built, unmodified, from the official
  `nasm-3.02.tar.xz`. The Linux build is linked statically.
- **The LLVM tools:** taken unmodified from the official LLVM 23.1.5 release
  archives on GitHub.

Every source archive is pinned by SHA-256 in
[toolchain/versions.json](toolchain/versions.json), and the build verifies it
before use.

The `AsmFoundation.Sdk.InlineAssembly` package redistributes two tools, the same files: `nasm` and
`llvm-mc`, a part of LLVM. They are in `tools/<rid>/` for each of the five build machines, with the two
license texts beside them.

Programs built with AsmFoundation.Sdk contain none of these tools. A program
built for `TargetFramework=libc` links glibc **dynamically** at run time: it ships
no glibc code.

One sample brings a file that is not this repository's own work: `samples/Clear/dive.mp4`, six
seconds of [NEEMO XVII B Roll](https://commons.wikimedia.org/wiki/File:NEEMO_XVII_B_Roll_(35405778986).webm)
by NASA Analogs, scaled down. The film is in the public domain. The films and the pictures on that
sample's page and on Turbo's in the documentation come from it too.

The documentation's page about Colors brings SQLite: `docs/examples/media/colors/sqlite3.wasm` is the file
`dist/sqlite3.wasm` of the npm package [`@sqlite.org/sqlite-wasm`](https://www.npmjs.com/package/@sqlite.org/sqlite-wasm)
3.53.4-build2, unchanged. SQLite is in the public domain, and the package is under the Apache License 2.0. The names of
colors next to it (`colors.txt`, also in `samples/Colors/App`) come from the [XKCD color survey](https://xkcd.com/color/rgb/),
CC0 1.0.

`samples/Turbo` brings no part of FFmpeg or x264. Its tools and its page load published builds of FFmpeg
from npm's packages on the jsDelivr CDN: `@ffmpeg/core`, which contains x264 and is under the GPL 2.0 or
later, and two of `@libav.js`, under the LGPL 2.1.
