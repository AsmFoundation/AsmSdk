# The Folding War

A screensaver that is a painting. It begins with one hero among enemies, as on a Japanese folding screen. The camera
follows the hero along the front, through a duel, over a charge of riders and a burning castle, while a dragon flies
over the field. It goes back until a million soldiers are one sign, yin and yang. Then it leaves the painting: a screen
of six panels stands in a dark room, folds shut, and opens again in another season.

<figure class="ex-shot ex-saver" data-show="war">
<div class="ex-stage"><video src="media/war.mp4" poster="media/war.jpg" width="960" height="540" autoplay muted loop playsinline aria-label="Painted soldiers fight in huge numbers under clouds of gold leaf. A hero cuts through them, and a dragon flies over a burning castle"></video>
<div class="ex-starts"><button type="button" class="ex-start">Play it here</button><button type="button" class="ex-full">Full screen <kbd>F11</kbd></button></div></div>
<figcaption>It uses most of your processor's cores and the graphics chip while it plays. In Firefox, open it <a href="media/screensavers/index.html#war" target="_blank">on a page of its own</a>: there it gets its threads.</figcaption>
</figure>
<script type="module" src="media/screensavers/live.js"></script>

To have it on your own computer, in the repository's `samples` folder
([how to get it](index.md#running-them)):

```sh
dotnet run --project Screensavers/Web
```

Then open `http://localhost:5220/#war` and press F11. The keys 1, 2 and 3 change to
[Every pixel is real](pixels.md) and [The Horde](horde.md) and back.

## Generals and soldiers

JavaScript is the general. It moves 4,096 regiments: where each one stands, whom it attacks, when it flees.
[`war.wasm.s`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Screensavers/War/war.wasm.s) is everybody
else. Each of 1,011,712 soldiers has a place in a regiment and walks to it, makes room for others, fights when an enemy is
in reach, falls, flies through the air when a hero cuts, and after a while somebody else takes the empty place.

They find each other as [the horde](horde.md) does, in a grid of cells that count. Here a cell counts two numbers, one
for each side, in the two halves of 16 bits. From the counts around it a soldier learns whether enemies are near, and in
which direction.

## A million, from back to front

A painting has no depth that a graphics chip could test. Whoever stands in front has to be painted later. So the soldiers
are sorted by their height on the paper, all of them, for every picture. No comparison is needed for that:

1. Every thread counts how many of its soldiers stand on each of 1,024 rows.
2. One thread adds all these counts up, row after row and thread after thread. Now each count is the place where that
   thread's first soldier of that row belongs.
3. Every thread puts its soldiers there. No two of them ever write to the same place, so nobody waits.

Soldiers on the same row stay in the order that they had, whichever thread was faster. Otherwise they would flicker.

## Painted by a program

There is no picture file in this example. At the start a script draws the soldiers, horses, trees and castles once, with
strokes of ink and pigments, and the graphics chip takes the figures from there. The clan's color is left open and filled in for each
soldier. A hero who can be seen from near by is drawn anew for every picture, so that the scarf moves in the wind.

## How fast it is

Milliseconds for one step of 1,048,576 figures, all of them in the picture and sorted, on an Intel Core i9-13900K with Node.js 22:

| 1 thread | 4 threads | 8 threads | 16 threads |
|---:|---:|---:|---:|
| 39 | 13 | 7.3 | 4.6 |

At 60 pictures a second there are 16.7 of them for everything. `node Screensavers/check.mjs speed` measures it on
your computer.

A GeForce RTX 4060 Ti draws the million 60 times a second in Full HD. When the saver starts, it tries out what your
computer can carry. The small graphics chip inside the i9, an Intel UHD 770, gets half a million soldiers and a smaller
picture, which the browser enlarges. It draws most scenes 60 times a second, and all soldiers at once 33 to 43 times.

The speed comes from the grid, from SIMD and from all the cores. C or C# with the same SIMD instructions can reach it as
well. What assembly brings is that you write those instructions down directly, and that the finished module has
8.2 KB.

## How it is checked

By [`ExampleGalleryTests`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleGalleryTests.cs)
with [`check.mjs`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Screensavers/check.mjs), which runs the module in
Node. Two armies march into each other, and a hero cuts into one of them. All soldiers have to be on the paper and in the
list, the list has to go from back to front, and one thread and four have to make the same battle, to the last bit. The page
itself plays in a browser without a window.
