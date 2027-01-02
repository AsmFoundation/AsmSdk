# Rubber ducks

![All oceans as a black map, drawn by colored dots: yellow ones in the Pacific, red ones in the Atlantic, blue ones in the Indian Ocean, green ones in the Arctic; around the Antarctic the colors mix, and the coasts shine](world.jpg)

On 10 January 1992 a ship lost [28,800 bath toys](https://en.wikipedia.org/wiki/Friendly_Floatees_spill) in the
North Pacific: yellow ducks, red beavers, blue turtles and green frogs. Here a million of them fall in on the same
day, spread evenly over all oceans: yellow into the Pacific, red into the Atlantic, blue into the Indian Ocean,
green into the Arctic. They drift through the real currents, the real ice and the real winds of the years that
followed. C# fetches the sea, and assembly moves the toys, eight at a time, every hour.

The picture is the first anniversary. Nobody drew the coasts: those are toys that came ashore. After ten years the
toys have gathered in five places, and these are the five garbage patches of the world.

## Running it

It needs the [.NET 10 SDK](https://dotnet.microsoft.com/download) and an x64 processor with AVX2, which
nearly every PC of the last ten years has. The assembler comes from nuget.org with the first build. A year of the
whole ocean is half a gigabyte; it stays in the folder `data`, and later runs need no network.

```sh
git clone --depth 1 https://github.com/AsmFoundation/AsmSdk
cd AsmSdk/samples/RubberDucks/Ducks
dotnet run -c Release
```

| Command | What it does |
|---|---|
| `dotnet run -c Release` | a million toys over all oceans, for a year, and a map of it: `world-1.bmp` |
| `dotnet run -c Release -- world 10` | the same for ten years, with a map for each; where the toys have gathered, and whether the nets of real ships were full there (5 GB) |
| `dotnet run -c Release -- throw -34.1 18.3 3` | 28,800 toys from any place, here from Cape Town, for three years: `throw.bmp`. A day can follow, as `2005-07-01` |
| `dotnet run -c Release -- accident 2007-07-14` | a million toys where the ship was: who gets through the Arctic Ocean to England? `arctic.bmp` (8 GB) |
| `dotnet run -c Release -- shares` | how much wind does a new toy catch? Crowds for each answer, and when they come to Sitka in Alaska |
| `dotnet run -c Release -- buoys 1993 2019` | is it the real sea? Crowds are let go around real buoys in all oceans, and thirty days later the program looks where the buoys are |
| `dotnet run -c Release -- tara` | is it the real ice? A crowd beside a schooner that let herself be frozen in |
| `dotnet run -c Release -- check` | compares the assembly with two versions in C#, toy for toy, on a made-up sea. It needs no data |
| `dotnet run -c Release -- race 4` | times the three versions, here on four cores |

The sea is there from February 1980 to December 2020.

## What is where

- [`Flotsam/drift.asm`](Flotsam/drift.asm): one hour for eight toys at a time. The library is this one file.
- [`Ducks/Ocean.cs`](Ducks/Ocean.cs): the currents, the ice and the winds, fetched in small pieces, and the table
  that the assembly reads.
- [`Ducks/Blosc.cs`](Ducks/Blosc.cs): unpacks the winds.
- [`Ducks/Coast.cs`](Ducks/Coast.cs): the coasts on which the toys run aground.
- [`Ducks/Oceans.cs`](Ducks/Oceans.cs): where one ocean ends and the next one begins, and how a million toys are spread
  over all of them.
- [`Ducks/Crowd.cs`](Ducks/Crowd.cs): the toys: how much wind they catch, when they leak, and how the tide fetches them
  from the beaches.
- [`Ducks/Judges.cs`](Ducks/Judges.cs): the nets, the buoys and the schooner.
- [`Ducks/Rivals.cs`](Ducks/Rivals.cs): the same hour twice in C#, as a plain loop and with .NET's SIMD types. All
  three leave every toy on exactly the same spot.
- [`Ducks/Map.cs`](Ducks/Map.cs): the pictures.
- [`Ducks/Program.cs`](Ducks/Program.cs): the commands above.

## What was set, and what was not

Three numbers were chosen so that they fit: a new toy catches 1.75% of the wind, because then the tenth one comes to
Sitka when the first ten real ones were found there; and the push of small eddies and the buoys' share of the wind fit
the buoys of 1992 and 1993 in the North Pacific. Two come from papers: after ten months the toys leak and catch less
wind, and a toy on a beach goes back into the sea after 171 days on average. For the garbage patches, the nets, the
buoys of all other oceans and years, and the ice nothing was set.

## Where the sea comes from

Nothing of it is in this repository: the program fetches it from those who made it, and keeps their terms.

| What | From | Cite |
|---|---|---|
| Currents and ice: every half degree, the currents every five days, the ice every month | [SODA 3.15.2](https://www.soda.umd.edu/), University of Maryland | J. A. Carton, G. A. Chepurin and L. Chen, [SODA3: A New Ocean Climate Reanalysis](https://doi.org/10.1175/JCLI-D-18-0149.1), *Journal of Climate*, 2018 |
| Winds: every six hours, every 1.5 degrees | [ERA5](https://cds.climate.copernicus.eu/), from the copy of [WeatherBench 2](https://weatherbench2.readthedocs.io/) | H. Hersbach and others, [The ERA5 global reanalysis](https://doi.org/10.1002/qj.3803), *Quarterly Journal of the Royal Meteorological Society*, 2020; S. Rasp and others, [WeatherBench 2](https://doi.org/10.1029/2023MS004019), 2024 |
| Nets: 12,507 tows of ships since 1971 | the study's [repository](https://github.com/wincowgerDEV/ocean_plastic_modeling) | M. Eriksen and others, [A growing plastic smog](https://doi.org/10.1371/journal.pone.0281596), *PLOS ONE*, 2023 |
| Buoys | NOAA's [Global Drifter Program](https://www.aoml.noaa.gov/global-drifter-program/) | R. Lumpkin and L. Centurioni, [Global Drifter Program quality-controlled 6-hour interpolated data](https://doi.org/10.25921/7ntx-z961), 2019 |
| Coasts | [Natural Earth](https://www.naturalearthdata.com/), public domain | |

What the program draws and prints from the winds contains modified Copernicus Climate Change Service information.
Neither the European Commission nor ECMWF is responsible for any use of it.

How toys behave at sea, on beaches and in the ice comes from these papers:

- C. C. Ebbesmeyer and W. J. Ingraham, [Pacific toy spill fuels ocean current pathways research](https://doi.org/10.1029/94EO01056), *Eos*, 1994
- C. C. Ebbesmeyer, W. J. Ingraham, T. C. Royer and C. E. Grosch, [Tub toys orbit the Pacific Subarctic Gyre](https://doi.org/10.1029/2007EO010001), *Eos*, 2007
- V. Onink and others, [Global simulations of marine plastic transport show plastic trapping in coastal zones](https://doi.org/10.1088/1748-9326/abecbd), *Environmental Research Letters*, 2021
- T. Nordam and others, [Improving oil spill trajectory modelling in the Arctic](https://doi.org/10.1016/j.marpolbul.2019.01.019), *Marine Pollution Bulletin*, 2019
- B.-M. Sinnhuber, [Changes in Arctic sea ice drift speed over the last 130 years](https://doi.org/10.5194/egusphere-2026-2561), preprint, 2026
