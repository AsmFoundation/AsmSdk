# The Horde

A screensaver for the night. One of the undead staggers out of the fog. Then the camera rises, and there
are a million. They run against the wall of the last city, climb over each other until the pile is as high as the wall,
and pour into the streets. Searchlights, guns and shells hold them off for a while. Each night ends with a bomb,
and the next one has other weather.

<figure class="ex-shot ex-saver" data-show="horde">
<div class="ex-stage"><video src="media/horde.mp4" poster="media/horde.jpg" width="960" height="540" autoplay muted loop playsinline aria-label="At night, thousands of figures run through searchlights towards a high wall and climb over each other"></video>
<div class="ex-starts"><button type="button" class="ex-start">Play it here</button><button type="button" class="ex-full">Full screen <kbd>F11</kbd></button></div></div>
<figcaption>There are flashes of light in it. It uses most of your processor's cores and the graphics chip while it plays. In Firefox, open it <a href="media/screensavers/index.html#horde" target="_blank">on a page of its own</a>: there it gets its threads.</figcaption>
</figure>
<script type="module" src="media/screensavers/live.js"></script>

To have it on your own computer, in the repository's `samples` folder
([how to get it](index.md#running-them)):

```sh
dotnet run --project Screensavers/Web
```

Then open `http://localhost:5220/#horde` and press F11. The keys 1, 2 and 3 change to
[Every pixel is real](pixels.md) and [The Folding War](war.md) and back.

## Nobody knows anybody

To ask each of a million bodies about all the others would take a million times a million questions.
[`horde.wasm.s`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Screensavers/Horde/horde.wasm.s) asks
none. The bodies meet in a grid of 1024 by 1024 cells, each a square meter:

1. Every body adds one to the counter of its cell. Several threads may do that to one cell at the same time, so the
   addition is a single step that nobody can interrupt (`i32.atomic.rmw16.add_u`).
2. Every cell looks at its neighbors' counters: how high is the pile here, and to which side does it push?
3. Every body looks at the cell under it and at the next one on its way, and moves. SIMD does that for four at once.

Nothing in the program is a pile. Where more than three bodies share a square meter, the next ones stand
on top of them. A body can climb a little more than a meter at once. The rest follows: they run against the wall, those
behind climb onto those in front, a ramp grows, and one day it is as high as the wall.

## How fast it is

Milliseconds for one step of 1,048,576 bodies in a dense crowd, on an Intel Core i9-13900K with Node.js 22:

| 1 thread | 4 threads | 8 threads | 16 threads |
|---:|---:|---:|---:|
| 47 | 15 | 8.6 | 5.1 |

At 60 pictures a second there are 16.7 of them for everything. `node Screensavers/check.mjs speed` measures it on
your computer.

The speed comes from the grid, from SIMD and from all the cores. C or C# with the same SIMD instructions can reach it as
well. What assembly brings is that you write those instructions down directly, and that the finished module has
8.5 KB.

The module also finds out whom the camera sees, and how far away each one is. Those near by get a body of 728 triangles
or more, whose arms and legs move. Those behind them are pictures of that body, painted by the graphics chip at the start, and beyond
400 meters the ground itself shows the crowd.

A GeForce RTX 4060 Ti draws the million 60 times a second in Full HD. When the saver starts, it tries out what your
computer can carry. The small graphics chip inside the i9, an Intel UHD 770, gets half a million, fewer of them as full
bodies, and a smaller picture, which the browser enlarges. It draws most scenes 60 times a second, and the pile at
the wall 38 times.

## How it is checked

By [`ExampleGalleryTests`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleGalleryTests.cs)
with [`check.mjs`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Screensavers/check.mjs), which runs the module in
Node. A hundred thousand run against the wall, and a shell falls among them. Nobody may leave the world or get into the
wall, they have to climb over each other, and one thread and four have to make the same night, to the last bit. The page
itself plays in a browser without a window.
