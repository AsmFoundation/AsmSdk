# Every pixel is real

A screensaver in which a world rains down, grain by grain: sand, water, lava, wood and gold. The camera goes so close
that each grain is a square, and back again until 33 million of them are in the picture. Every one falls, flows,
burns or melts by itself. Wizards fight there, straight through the rock. Meteors fall, a mountain spits fire, and
after some minutes the ground opens and everything pours out.

<figure class="ex-shot ex-saver" data-show="pixels">
<div class="ex-stage"><video src="media/pixels.mp4" poster="media/pixels.jpg" width="960" height="540" autoplay muted loop playsinline aria-label="A cave in which sand, water and lava fall. Two wizards throw fire at each other and blow holes into the rock"></video>
<div class="ex-starts"><button type="button" class="ex-start">Play it here</button><button type="button" class="ex-full">Full screen <kbd>F11</kbd></button></div></div>
<figcaption>There are many flashes of light in it. It uses most of your processor's cores and the graphics chip while it plays. In Firefox, open it <a href="media/screensavers/index.html#pixels" target="_blank">on a page of its own</a>: there it gets its threads.</figcaption>
</figure>
<script type="module" src="media/screensavers/live.js"></script>

To have it on your own computer, in the repository's `samples` folder
([how to get it](index.md#running-them)):

```sh
dotnet run --project Screensavers/Web
```

Then open `http://localhost:5220/#pixels` and press F11. The keys 1, 2 and 3 change to
[The Horde](horde.md) and [The Folding War](war.md) and back.

## One question, asked everywhere

[`pixels.wasm.s`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Screensavers/Pixels/pixels.wasm.s)
moves the grains. A cell of the world is one byte: five bits say what it is, three give it a shade of its
own. The kinds are numbered by weight, from fire and steam to rock. So all of falling is one question, asked
of two cells above each other: is the upper one the heavier one? Then they change places. Sand sinks in
water, smoke rises, oil swims, and no rule says a word about sand, smoke or oil.

SIMD asks that question for sixteen pairs of cells at once. The world is cut into blocks of two by two cells
that know nothing of each other, so each thread can have blocks of its own, and nobody has to wait. After
every step the blocks begin one cell further. Eight such steps make a picture.

Then come the things that need more than one question. Fires burn, lava turns water into steam, acid eats.
Whatever hangs in the air without a hold breaks off. An explosion turns the ground around it into thousands
of grains that fly in a bow, and each of them lands somewhere as a real one.

Most of a world lies still. It is also cut into pieces of 64 by 32 cells, and where nothing has moved for some steps,
nobody looks until something moves beside it.

## How fast it is

Milliseconds for one picture of 8.3 million grains, all of them in motion, on an Intel Core i9-13900K with Node.js 22:

| 1 thread | 4 threads | 8 threads | 16 threads |
|---:|---:|---:|---:|
| 38 | 9.6 | 5.5 | 3.5 |

At 60 pictures a second there are 16.7 of them for everything. `node Screensavers/check.mjs speed` measures it on
your computer.

The speed comes from SIMD and from all the cores, and C or C# with the same SIMD instructions can reach it as well.
What assembly brings is that you write those instructions down directly, and that the finished module has 9.8 KB.

WebGL draws the picture from the same bytes. The light goes through the cells as well: lava glows through cracks
in the rock, and a flame lights up a cave.

The largest world has 33 million cells, sixteen for every pixel of a Full HD screen. A GeForce RTX 4060 Ti draws it
60 times a second. When the saver starts, it tries out what your computer can carry. The small graphics chip inside
the i9, an Intel UHD 770, gets 8 million cells and a smaller picture, which the browser enlarges. It draws 39 to 60 of
those a second.

## How it is checked

By [`ExampleGalleryTests`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleGalleryTests.cs)
with [`check.mjs`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Screensavers/check.mjs), which runs the
module in Node. Eight kinds of grains fall into each other for 300 pictures, and none may be lost or made. One
thread and four have to make the same world, to the last bit, and so do a world whose quiet places rest and one that
never rests. The page itself plays in a browser without a window.
