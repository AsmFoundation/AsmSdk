# Screensavers: three worlds that assembly keeps moving

Three screensavers for the browser. In each of them, hand-written WebAssembly moves everything there is, on all
cores of the processor, sixty times a second. WebGL draws it. There is no picture, no model and no film among the files:
all of it is worked out while it plays.

| | |
|---|---|
| [![Two wizards fight in a cave of falling sand, water and lava](https://asmfoundation.github.io/AsmSdk/examples/media/pixels.jpg)](https://asmfoundation.github.io/AsmSdk/examples/pixels.html) | **[Every pixel is real](https://asmfoundation.github.io/AsmSdk/examples/pixels.html)**<br>A world of up to 33 million grains that fall, flow, burn and melt |
| [![A crowd of the undead piles up at a high wall at night](https://asmfoundation.github.io/AsmSdk/examples/media/horde.jpg)](https://asmfoundation.github.io/AsmSdk/examples/horde.html) | **[The Horde](https://asmfoundation.github.io/AsmSdk/examples/horde.html)**<br>A million of the undead climb over each other and over a wall |
| [![A hero among painted soldiers under clouds of gold leaf](https://asmfoundation.github.io/AsmSdk/examples/media/war.jpg)](https://asmfoundation.github.io/AsmSdk/examples/war.html) | **[The Folding War](https://asmfoundation.github.io/AsmSdk/examples/war.html)**<br>A million painted soldiers, sorted anew for every picture |

Click a picture to see it on AsmSdk's site, where it plays in the page. To have them on your own computer, start them
in the repository's `samples` folder ([how to get it](https://asmfoundation.github.io/AsmSdk/examples/index.html#running-them)):

```sh
dotnet run --project Screensavers/Web
```

Then open `http://localhost:5220` and press F11. The keys 1, 2 and 3 change the saver. It is a web page and does not
register itself with your system: to let it come by itself, start a browser with the address, for example with
`chrome --kiosk http://localhost:5220/#horde` in a scheduled task.

Each saver tries out the processor and the graphics chip when it starts, and takes as many grains, bodies or soldiers as
they can carry. A small graphics chip, as in most laptops, gets fewer of them, and draws a smaller picture that the browser
enlarges, so that it keeps moving. The savers need a browser with WebGL 2. The first two have flashes of light in them.

## What is where

| File | What it does |
|---|---|
| [`Pixels/pixels.wasm.s`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Screensavers/Pixels/pixels.wasm.s) | grains that fall, flow, burn, fly and break off |
| [`Horde/horde.wasm.s`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Screensavers/Horde/horde.wasm.s) | bodies that push and climb, and what the camera sees of them |
| [`War/war.wasm.s`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Screensavers/War/war.wasm.s) | soldiers in regiments who fight, sorted from back to front |
| [`Shared/crew.inc`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Screensavers/Shared/crew.inc) | the threads: a job is cut into parts, and whoever is free takes the next one |
| [`Shared/words.inc`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Screensavers/Shared/words.inc) | macros that say `c = a + b` in one line and give names to locals |
| [`Web/Program.cs`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Screensavers/Web/Program.cs) | a web server that sends the two headers that threads need |
| [`Web/wwwroot`](https://github.com/AsmFoundation/AsmSdk/tree/main/samples/Screensavers/Web/wwwroot) | the page. `stage.mjs` plays a saver in a worker, `kit.mjs` has the WebGL that all three share, and the files of each saver begin with its name |
| [`check.mjs`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Screensavers/check.mjs) | checks the modules in Node, and measures them with `node check.mjs speed` |

The three projects differ in little more than their names and the memory that they may ask for. `Shared` holds what they
have in common: `AsmIncludeDirectory` in each project file is the folder in which `.include` looks.

How threads, SIMD and the graphics chip get into a web page, one step at a time, is what the
[Gears guide](https://asmfoundation.github.io/AsmSdk/examples/gears.html) explains. These savers are the same thing at
full size.
