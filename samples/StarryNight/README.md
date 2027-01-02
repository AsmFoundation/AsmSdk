# The Starry Night in words

![The Starry Night by van Gogh, made of thousands of small words in blue and yellow that run along his brushstrokes](starry-night.jpg)

Vincent van Gogh, in a letter of 1888: “If you look carefully you'll see that some stars are lemony, others have a pink,
green, forget-me-not blue glow.” This program paints his night with nothing but such words. Every word is the name of
the color it stands on, and it runs along the brushstroke that was there.

The names are 916 colors that [the readers of XKCD](https://xkcd.com/color/rgb/) agreed on, as the rows of a SQLite
table. SQLite cannot compare colors, so it loads a function that can: `vec_distance`, written in assembly, from the
[Colors](https://asmfoundation.github.io/AsmSdk/examples/colors.html) example next door.

## Running it

It needs the [.NET 10 SDK](https://dotnet.microsoft.com/download), on Windows, Linux or macOS. The assembler comes from
nuget.org with the first build, and the painting from Wikimedia Commons with the first run.

```sh
git clone --depth 1 https://github.com/AsmFoundation/AsmSdk
cd AsmSdk/samples/StarryNight/Night
dotnet run -c Release
```

| Command | What it makes |
|---|---|
| `dotnet run -c Release` | The Starry Night, `starry-night.png`, and its moon, near enough to read it, `moon.png` |
| `dotnet run -c Release -- photo.jpg` | the same with a picture of yours: `photo-words.png` |
| `dotnet run -c Release -- photo.jpg 1720 1795 4` | and what is around that spot of it, four times as large: `photo-detail.png` |
| `dotnet run -c Release -- check` | paints with the function in assembly and with two in C#, and compares the pictures word for word; a picture can follow |
| `dotnet run -c Release -- race 9` | times the three, and SQLite alone, in nine rounds |

Pictures with visible brushstrokes, hair or grass come out best: the words need a direction.

## What is where

- [`../Colors/Vec`](../Colors/Vec): the extension for SQLite, in assembly for x64 and for ARM64. This program uses it as it
  is.
- [`Night/Distance.cs`](Night/Distance.cs): gives SQLite the function: the one in assembly, one as a C# lambda, one with C#'s
  function pointers.
- [`Night/Names.cs`](Night/Names.cs): the table, the question for the nearest name that still fits, and the way colors are
  compared: in [OKLab](https://bottosson.github.io/posts/oklab/), where two colors are as far apart as they look.
- [`Night/Painting.cs`](Night/Painting.cs): reads the picture, and finds which way the brush went at every spot.
- [`Night/Lines.cs`](Night/Lines.cs): covers it with lines along the strokes, evenly side by side.
- [`Night/Words.cs`](Night/Words.cs): fills the lines with words and draws them.
- [`Night/Contest.cs`](Night/Contest.cs): `check` and `race`.
- [`Night/Program.cs`](Night/Program.cs): the commands above.

## Where things come from

- The painting: [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Van_Gogh_-_Starry_Night_-_Google_Art_Project.jpg),
  public domain. It hangs in the Museum of Modern Art in New York.
- The letter: to his sister Willemien, 9 and about 14 September 1888, number 678 in the Van Gogh Museum's
  [edition](https://web.archive.org/web/20260927143728/https://vangoghletters.org/vg/letters/let678/letter.html).
- The names: [xkcd's color survey](https://blog.xkcd.com/2010/05/03/color-survey-results/), CC0.
- The lines: B. Jobard and W. Lefer, [Creating Evenly-Spaced Streamlines of Arbitrary Density](https://doi.org/10.1007/978-3-7091-6876-9_5), 1997.
- The letters, `Night/words.ttf`: [Archivo](https://github.com/Omnibus-Type/Archivo), cut down to what the names need, under the
  [SIL Open Font License](Night/words-OFL.txt).
