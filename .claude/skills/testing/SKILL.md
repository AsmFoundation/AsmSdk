---
name: testing
description: Run, read, extend and measure AsmSdk's test suite, and take a change through the .NET SDK bands and CI. Four xunit v3 projects on Microsoft.Testing.Platform mirror the .NET SDK's test kinds. tests/AsmSdk.Tests is end to end (in-place classes, the Build/Clean/Rebuild/Evaluation/Publish/Pack kinds run in parallel, OpenBugs for known bugs); tests/AsmSdk.Tasks.Tests, tests/AsmSdk.Bindings.Tests and tests/AsmSdk.InlineAssembly.Tests run in-process. The skill covers filters for one class, test, theory row or scenario; reading a local or CI log with the bundled summarizer; every ASMSDK_TEST_* switch and skip reason; adding a fact, a tests/scenarios scenario.json, a test project or a sample; running another .NET 10 or 11 band locally; CI on a temporary branch; target, task, diagnostic and C# line coverage. Use it whenever you run, write, fix, debug or review AsmSdk tests or scenarios, chase a failing or skipped test or a red CI run, check how an SDK band behaves, or answer "is this covered?", even when the user only says "run the tests" in the AsmSdk repository.
keywords: asmsdk tests, AsmSdk.Tests, dotnet test, xunit v3, Microsoft.Testing.Platform, scenario.json, tests/scenarios, ASMSDK_TEST_RUN, ci.yml, sdk band, test coverage
keywords-sparse: run the tests, add a test, why was this skipped, ci is red, run one scenario, test on 10.0.1xx, is this covered, coverage report
---

# Testing AsmSdk

`tests/AsmSdk.Tests` is AsmSdk's test suite, and every test in it is end to end. The assembly
fixture packs the SDK from this checkout. Each test then builds real projects with `dotnet`
against a NuGet cache of the suite's own, and checks the files, the bytes and what the programs
print. ELF is read with the bundled llvm-readobj; PE, Mach-O and wasm with readers of the
suite's own. Nothing mocks MSBuild, so a pass means a user's command works, and a skip means it
was not tried.

On 2026-11-26 the suite had 29 classes and 520 cases, 15 of them scenarios. The whole suite
took about 25 minutes on the owner's Windows PC and 17 to 23 minutes per CI machine.

The same day, the tests began mirroring the .NET SDK's own test kinds (the owner's choice; plan
in the catalog, `asmsdk/plans/sdk-mirrored-tests.md`). With assembly inside C# (2026-12-30) there are four projects:

| Project | What it holds | Time |
|---|---|---|
| `tests/AsmSdk.Tests` | the end-to-end suite. Today's 29 classes build `tests/projects` in place, one at a time, in the `InPlaceCollection`. The mirrored kinds are folders (`Build/`, `Clean/`, `Rebuild/`, `Evaluation/`, `Publish/`, `Pack/`, `TestFrameworkTests/`) whose tests each build a copy of their own, in parallel. | about 21-26 min |
| `tests/AsmSdk.Tasks.Tests` | the 23 MSBuild tasks in-process with a `MockBuildEngine`; the ASM code registry (`GivenThatWeHaveAsmCodes`); the public surface baseline (`GivenThatWeHaveAPublicSurface`, `Surface.Shipped.txt`) | seconds |
| `tests/AsmSdk.Bindings.Tests` | the bindings generator in Roslyn's `CSharpGeneratorDriver`, with generated C# compared against `Approved/` | seconds |
| `tests/AsmSdk.InlineAssembly.Tests` | assembly inside C# (`src/AsmFoundation.Sdk.InlineAssembly*`): the reader, the checks, the translators, the build step's parts and the editor's, each asked directly. Its end-to-end half is `InlineAssemblyTests` | 1-2 min |

This skill covers running the suite, reading what it says, adding to it, taking a change
through the other SDK bands and CI, and measuring coverage. Read the repository's own pages
first rather than re-deriving them:

| Page | What it settles |
|---|---|
| `README.md`, "Development" | the three commands: stage the toolchain, run the suite, the delivery QA |
| `docs/ecosystem/scenarios.md` | the scenario format: properties, placeholders, services, packages, rules |
| `docs/ecosystem/samples.md`, "How they are checked" | what the samples' tests check |
| `docs/guide/dotnet-cli.md` | each `dotnet` command with asm projects, and where the SDK bands differ |
| `.github/workflows/ci.yml` (its header) | what each CI machine runs, installs and requires |

This skill's own files, for when the task needs them:

- `references/suite-map.md`: every class (what it proves, what it needs), the fixture's
  helpers, the `ASMSDK_TEST_*` switches, every skip reason.
- `references/bands-and-ci.md`: how the bands differ, running another band here, the CI
  machines, CI on a temporary branch, reading a CI run.
- `references/coverage.md`: measuring targets, tasks, diagnostics and C# lines, and the
  2026-11-26 baseline.
- `scripts/test-log-summary.cs`: summarizes a local or CI log (§3).
- `scripts/binlog-coverage/` and `scripts/coverage.settings.xml`: the coverage tools (§6).

## 1. Before the first run

- **Stage the toolchain once per checkout:** `dotnet run toolchain/fetch.cs -- --rid <rid>`
  (win-x64, win-arm64, linux-x64, linux-arm64 or osx-arm64). Without it, every test fails, with
  this command in its message. The tools land in `artifacts/toolchain/<rid>`. A new worktree
  can copy that folder from another checkout instead of downloading 0.7-2 GB again.
- **Know which SDK runs.** `global.json` pins none: it only selects Microsoft.Testing.Platform.
  So `dotnet` is the newest SDK installed; check with `dotnet --version`.
  - CI's x64 machines run 10.0.404 and its Arm64 machines 11.0.100.
  - AsmSdk supports every .NET 10 band and .NET 11 (the owner, 2026-11-26).
  - The bands behave differently (§7).
- **One run per checkout at a time.** The fixture starts by deleting what the last run left:
  - `artifacts/test-nuget`, `test-packages`, `test-run` and `scenarios`;
  - the test packages in `artifacts/packages`;
  - every `bin/` and `obj/` under `samples/` and `tests/projects/`.

  A second run in the same folder deletes the first one's work. That includes another
  session's run, and `tests/qa/delivery-matrix.cs`, which builds the same projects. Both runs
  then fail in ways that look like SDK bugs. If another session may be testing, use a worktree
  of your own: `git worktree add ../AsmSdk.wt-<topic> -b <topic>`.

## 2. Run it

The in-process projects need no fixture and no toolchain, and finish in seconds, the third one in a minute or two. They may run
beside an end-to-end run, which no second end-to-end run may (§1):

```sh
dotnet test --project tests/AsmSdk.Tasks.Tests/AsmSdk.Tasks.Tests.csproj
dotnet test --project tests/AsmSdk.Bindings.Tests/AsmSdk.Bindings.Tests.csproj
dotnet test --project tests/AsmSdk.InlineAssembly.Tests/AsmSdk.InlineAssembly.Tests.csproj
```

The end-to-end suite runs from the repository root as
`dotnet test --project tests/AsmSdk.Tests/AsmSdk.Tests.csproj -c Release`, plus the options
below, which work for every project. Release is what CI runs. Each line was checked with
`--list-tests` on 2026-11-26. A whole mirrored kind runs with `--filter-namespace`, for
example `AsmSdk.Tests.Build`.

| To run | Add |
|---|---|
| everything | nothing |
| one class | `--filter-class AsmSdk.Tests.PackTests` |
| one test, all its theory rows | `--filter-method AsmSdk.Tests.PackTests.Consumers_pin_the_version_under_test` |
| rows by display name | `--filter-display-name '*(rid: "osx-x64")'` (`*` at either end only) |
| one scenario | `--filter-trait "Scenario=CliBuild"` |
| every scenario | `--filter-class AsmSdk.Tests.ScenarioTests` |
| several classes | `--filter-class '*BindingsTests'`, or the option twice |
| what a filter selects, without running | `--list-tests`, **last**: it takes an optional `text` or `json` and swallows a following option |
| each case's own log under its result | `--output detailed` |
| stop at the first failure | `--stop-on-fail on` |
| make every skip a failure | `--fail-skips on`, for a run meant to prove a machine runs everything |
| what CI runs: everything but the known bugs | `--filter-not-trait "Category=OpenBugs"` |
| only the known bugs, to see whether one is fixed | `--filter-trait "Category=OpenBugs"` |

- **Known bugs (OpenBugs).** A test tagged `[OpenBugs]` reproduces a bug that was found and not
  fixed yet: it asserts the right behavior and fails. CI filters the category out on every step;
  a run without a filter includes it, so a local full run shows those failures by design (a
  plain `dotnet test` of a project with OpenBugs ends "Failed!"). Read each OpenBugs failure
  against its documented reason: a different message is a second bug. Each one is listed in the
  bug ledger of the catalog plan `asmsdk/plans/dotnet-integration.md` (§4 says how to file one).
  Checked 2026-11-28 with `--list-tests`: the CI filter lists none of them, and the OpenBugs
  filter lists exactly them.
- **Combining filters.** The same option given twice is an OR. Different options are an AND:
  `--filter-class AsmSdk.Tests.PackTests --filter-trait "Scenario=CliBuild"` selects nothing.
- **The fixture comes first in every run,** about 30 s here: clean, pack the SDK, the toolchain
  and the templates, build `samples/Samples.slnx`.
- **Long runs.** Anything over a couple of minutes:
  - run it in the background with `--output detailed`;
  - redirect the output to a log outside the repository (the session's scratchpad);
  - read the log with the summarizer (§3) while the run goes on and after it ends.
- **A hung command cannot hang the run.**
  - Each command a test starts is killed with its whole process tree after 20 minutes
    (`Command.Timeout`). Its test then fails with "(killed after 00:20:00)".
  - xunit reports any test that runs past 60 s (`longRunningTestSeconds`). Build-heavy tests
    do, so those notices are normal.
  - `--timeout 60m` caps a whole run.

## 3. Read the result

Summarize a log, local or CI, with the bundled tool, a .NET file-based app:

```sh
dotnet run .claude/skills/testing/scripts/test-log-summary.cs -- <log> [--job <name>] [--classes] [--all]
```

It prints the run's own totals, each failure with the first lines of its message, and the skips
grouped by reason. It reads a log that is still being written. A CI run's log holds five jobs,
and it summarizes each one separately. It exits with 1 when anything failed.

Use it rather than grep, because these logs mislead a grep in three ways:

- **Nested summaries.** Tests that run `dotnet test` themselves (AsmUnitTests and the
  plug-and-play scenarios) echo their child's `Test run summary`, indented, into the log. The
  first `total:` a grep finds is a child's: it said 32 on 2026-11-26. The run's own summary is
  the last one at column 0.
- **Scenario names.** Scenario cases are named by their commands
  (`CliBuild: dotnet build … (scenario: "CliBuild")`), not `AsmSdk.Tests.…`. A search for the
  namespace misses all 15.
- **CI log decorations.** CI logs (`gh run view <id> --log`) put job, step and timestamp
  columns and colour codes on every line. CI runs at normal verbosity, so its logs list only
  skips and failures.

What the outcomes mean:

- **A skip is a reason, never a pass.** A test that needs something the machine lacks calls
  `Assert.Skip`, naming what is missing and, where one exists, the switch that controls it.
  - The causes: WSL with a distribution; Docker running Linux containers (amd64 for KvAsmClient
    and the x64 musl cases); x64 emulation; wasmtime or Node; .NET's wasm workloads on an SDK
    that builds net10.0 apps; a caller's compilers; an SDK band; the OS.
  - Before calling a behaviour covered, check that its tests did not skip everywhere you ran
    them. On 2026-11-26, four WSL cases ran on no CI machine at all.
- **A failure names its command.** The message holds the command, its exit status and the tail
  of its output. A scenario's message also names the step (`KvAsmClient, step 2/2: …`) and the
  unmet expectation.
  - The outputs stay where they were made: `tests/projects/<Project>/bin` and `obj`,
    `samples/…`, `artifacts/scenarios/<Name>` (a fresh copy of the scenario each run) and
    `artifacts/test-run`.
  - To reproduce, run the command from there with the test environment (§7, first trap).
- **Fix the SDK, not the expectation,** unless the expectation was wrong. Then say so in the
  commit.

## 4. Add or change a test

| What you are proving | Where it goes |
|---|---|
| a task's logic or error path (a file that cannot be read or written, an odd input) | `tests/AsmSdk.Tasks.Tests`, `GivenAn<Task>`: set the task's parameters and a `MockBuildEngine`, then check `Execute()`, the engine's `Errors`, `Warnings` and `Messages`, and the files written. `TestFolder.Lock(file)` makes a read or write fail on every OS |
| what a text of assembly inside C# means, a mark on it, or its translation | `tests/AsmSdk.InlineAssembly.Tests`: a case in `AnalyzerCases.cs` (the mark stands in the C#: `[|word|]{ASM0201}`), `TranslationCases.cs` or `ReaderCases.cs`. A new instruction in a translator also gets texts in `tests/projects/InlineCorpus/Texts.cs`; `results.txt` beside it is what the program prints on x64, without the last line |
| what the package makes of the C# around a text (functions in functions, a variable that gets its value late) | `tests/projects/InlineTour`, with a check of its own; and, when C# has a new way to write something, a case in `tests/AsmSdk.Tests/Infrastructure/RandomPrograms.cs`, whose random programs exist once with texts and once in C#. `ASM_RANDOM_SEED=<number>` gives the end-to-end test other programs |
| what the bindings generator writes or reports | `tests/AsmSdk.Bindings.Tests`, through `GeneratorHarness.Run` (the app's source, API files, C# version); generated C# goes through `Approval.Verify` |
| a default of the SDK (a property, an item list) | `tests/AsmSdk.Tests/Evaluation/`, with `GetValuesCommand` (MSBuild's `-getProperty` and `-getItem`): nothing is built |
| a build, clean, rebuild, publish or pack behaviour | the kind's folder of `tests/AsmSdk.Tests`, named after the dotnet/sdk class it mirrors. The project comes from `sdk.CopyTestAsset("<tests/projects name>")` (copied with every folder it points into) or `sdk.CreateTestProject(new TestAsmProject { ... })`, and runs through `new BuildCommand(sdk, asset).Execute(...).ShouldPass()` and the folder assertions |
| how .NET projects of any language take asm code through packages and projects (wrappers, levels, publish forms, frameworks) | `tests/AsmSdk.Tests/Integration/`, as a package chain: `sdk.CreateChain(identifier)` adds levels bottom-up (`AddAsm`, `AddLibrary(name, language, [new("Asm", Hop.Package, Shape.Embedded)])`, `AddApp`), `PackRequired()` packs what the package hops need into the chain's own feed and version, then `Build`/`RunBuilt`/`Publish`/`RunPublished`; `BuildOutput` reads where the library went (files, deps.json, compiled types, imported package targets). A theory's rows each pass an identifier, so each is a chain of its own |
| a user's journey: several `dotnet` commands on a small repository | a scenario: `tests/scenarios/<Name>/` with a `.slnx`, its projects and `scenario.json`, and no C#. The format and its rules are in `docs/ecosystem/scenarios.md` |
| a project shape the SDK must build, or must refuse with a code | `tests/projects/<Name>/`, used through `CopyTestAsset` in a mirrored class. An older class builds it in place with `sdk.BuildTestProject("<Name>")` |
| a sample the docs walk through | `samples/` and `Samples.slnx`, and a test of what its page says in `ExampleGalleryTests` (the screensavers and fourteen small programs; a new one gets a file of its own, `ExampleGalleryTests.<Sample>.cs`) or `ExampleTests` |

Reviewed data that a change must update in the same commit:

- **A new ASM code:** document it, and assert it in a test. If no test can assert it yet,
  add it to `GivenThatWeHaveAsmCodes.Untested` with the reason. A code raised in a second
  place goes into `SharedCodes` with its one meaning.
- **A new, renamed or removed public target, property, item type or task:** run the surface
  test with `ASMSDK_TEST_ACCEPT=1`, review the diff of `Surface.Shipped.txt`, and add a
  CHANGELOG entry.
- **A change to the generated C#:** run the generator tests with `ASMSDK_TEST_ACCEPT=1` and
  review the diff of `Approved/`.

How tests are written here:

- **Copies, in parallel, for anything new.** A mirrored class builds only its own copies,
  so it runs in parallel with the other mirrored classes. A class that builds
  `tests/projects` or `samples` in place carries `[Collection(InPlaceCollection.Name)]`, which
  runs it alone after the parallel ones. Give each theory row its own copy: pass an identifier
  to `CopyTestAsset` or `CreateTestProject`, or the rows share one folder and delete it under
  each other. `maxParallelThreads` is 8 (`xunit.runner.json`), the fastest measured on
  2026-11-26 for the 43 first copy tests. On this PC's 32 threads: serial 129-136 s, 4 threads
  54-56 s, 8 threads 41 s (one outlier at 73 s), 16 threads 44 s, 32 threads 43 s. Pinned to 4
  logical processors, like a CI runner: serial 156 s, 4 threads 130 s, 8 threads 117 s.
  Measure again before changing it (`--max-threads N` overrides it for one run).
- **Through the fixture.** A class takes it in its primary constructor:
  `public sealed class FooTests(SdkUnderTest sdk)`. The mirrored classes run their commands
  through the framework's command classes, which go through `sdk.DotnetIn`. The older classes
  run them with:
  - `sdk.Dotnet(...)` for MSBuild commands;
  - `sdk.DotnetCommand(...)` for the others (`tool install`, `nuget`), which reject `-nologo`;
  - `sdk.DotnetRun(...)` for `dotnet run`.

  They carry the test environment: the isolated NuGet cache, none of the host's `MSBUILD*`
  variables, no node reuse. A `dotnet` started any other way tests the developer's machine.
  `sdk.Once("name", ...)` runs a step that several tests share only once.
- **Machine-dependent: skip with the reason.** Check for the tool or the host first, and call
  `Assert.Skip` with what is missing and the switch. Never pass without running; never fail
  because of a machine's state.
  - Until 2026-11-23, a Docker Desktop that was installed but stopped failed every Docker
    test, and a machine's state read as an SDK failure.
  - Where CI must prove a path, a switch turns its skips into failures:
    `ASMSDK_TEST_WASM_APPS=required`, `ASMSDK_TEST_CALLERS=required`.
- **Process-wide state: run alone.** A test that changes something every test sees (a
  variable of the test process, such as `PATH` for a fake `wasmtime`) joins a collection
  declared `[CollectionDefinition(DisableParallelization = true)]`, which runs after the
  parallel ones (`ProcessEnvironmentCollection` in Tasks.Tests), and puts the value back in
  a `finally`.
- **A consumer in another language or framework:** `ConsumerProjects.WriteCSharp`,
  `WriteFSharp` and `WriteVisualBasic` write the app; its output is `ConsumerProjects.Expected`.
  .NET Framework apps (`net48`) build anywhere and run only on Windows; mind their defaults:
  C# 7.3, and an exe's implicit RID win-x86, which the SDK refuses with ASM0040. That implicit
  RID is Windows-only: .NET names a .NET Framework program's RID only on Windows and only for
  `PlatformTarget` x64 (win-x64) and x86 or none (win-x86) (measured 2026-11-27). AsmSdk
  serves the RID a program's `PlatformTarget` names (x64, x86, ARM64, ARM) on every build
  machine (2026-11-28), so only the default, no `PlatformTarget`, still builds the AnyCPU way
  on CI's Linux and macOS machines. Set `RuntimeIdentifier` or `PlatformTarget` when a test
  means one RID, or assert per OS.
- **Band-dependent: branch on the band.** `sdk.SdkVersion()` gives the running SDK;
  `sdk.DotnetRunPassesEnvironmentToBuild()` (10.0.300 and later) is the model. A behaviour an
  older band lacks skips with the band in the reason.
- **Theory rows of strings, numbers or enums.** `preEnumerateTheories` is on, so each row is
  its own case, filterable by display name and named in the logs. Row data xunit cannot
  serialize folds the theory back into a single case.
- **Deterministic and pinned.** Fixed seeds; integer or self-checked floating-point output;
  pinned package and image versions; no warnings (the scenarios build with
  `TreatWarningsAsErrors`).
- **Documented like the rest.** An XML summary on every test and helper, saying what it proves
  and why that matters, and comments wherever the code is not obvious.
- **A bug fix comes with a test that fails without it.** Prove it: stash the fix and see the
  new test fail, restore the fix and see it pass. Say so in the commit.
- **A bug found while adding coverage: file it as OpenBugs, don't fix it** (the owner's rule of
  2026-11-27, after NumSharp's). Coverage keeps growing; the fix is its own later piece of work.
  1. Write the test that asserts the RIGHT behavior. It must fail now, for the reason you
     found; run it and read the failure.
  2. Put it in `OpenBugs.<Area>.cs` in its kind folder (`Integration/OpenBugs.Integration.cs`;
     `OpenBugs.cs` at the project's root for a bug of no single area), in a class named like
     any other test here (`GivenThatWeWantAWrappersLayoutToReachItsPackageUsers`, dotnet/sdk's style), and
     tag the class `[OpenBugs]` (`tests/Shared/OpenBugsAttribute.cs`, linked into all three
     projects). Its summary says what is wrong; its remarks give the ledger id, when it was
     found, the reproduction, and expected against actual with the commit measured.
  3. Add its row to the bug ledger of the catalog plan, and say so in the commit.
  4. When the bug is fixed and the test passes on every machine, remove the tag, move the test
     to an ordinary file of its folder (or a new `GivenThatWeWant…` file), rewrite its summary
     as a regression pin that says what it guards, and strike the ledger row. A fix's own
     commit retires the OpenBugs test that reproduces it. A fix made on a branch without the
     test (another session's) is retired by the commit after the merge that brings the two
     together, once the audit shows the test passing: OB-1 and OB-2 on 2026-11-28, whose fixes
     came with tests of their own, so the old reproductions say what they add beside them.

  `GivenThatWeHaveOpenBugs` (Tasks.Tests) fails when a tag sits outside an OpenBugs file
  (`OpenBugs.cs`, `OpenBugs.*.cs`; the name is compared ordinally), or a class in one lacks the
  tag. The code registry does not count a code that only an OpenBugs test asserts.
- **The OpenBugs audit,** before a release and whenever a fix lands: run
  `--filter-trait "Category=OpenBugs"` on Windows, and on Linux through WSL. Each test must
  still fail for its documented reason; one that passes everywhere is retired (step 4 above).
- **A new scenario** also gets its row in the table of `docs/ecosystem/scenarios.md`. On
  2026-11-26 the five `Cli*` scenarios were missing there; `docs/guide/dotnet-cli.md`
  describes them.
- **A new switch** goes into the CHANGELOG, into `ci.yml` if CI must set it, and into
  `references/suite-map.md`.

## 5. Take a change to main

The owner's flow for the AsmFoundation repos, since 2026-11-21:

- Commit to `main` directly, with no pull requests.
- CI is proven on a temporary branch first.
- No tags, packages or releases until the owner says so. A `vX.Y.Z` tag publishes to
  nuget.org, which cannot be undone.

The steps:

1. **Here:** the classes you touched, then the whole suite. A change to CLI, MSBuild or restore
   behaviour also runs on the other bands (`references/bands-and-ci.md`). On 2026-11-26, SDK
   10.0.101 found a 0.4.0 bug that both CI bands had passed.
2. **CI on a temporary branch:**
   - push `HEAD:ci/<topic>` and run `gh workflow run ci.yml --ref ci/<topic>`;
   - follow the run, read failures with `gh run view <id> --log-failed`, and read skips with
     the summarizer on `gh run view <id> --log`;
   - the exact commands are in `references/bands-and-ci.md`.
3. **Green on all five machines:** fast-forward `main`, push it, and delete the temporary
   branch.

**CI time is on hold** (the owner, 2026-11-26: "avoid ci time for now").
- A push to `main` runs CI by itself, and so does a dispatch.
- Commit locally, and don't push or dispatch until the owner lifts the hold.
- Say in your reply which commits are held.
- The owner's catalog (`asmsdk`, Decisions) records whether the hold still applies.

## 6. Measure coverage

`references/coverage.md` has the recipe and what each measurement cannot see:

- binary logs of every build (`ASMSDK_TEST_MSBUILD_LOGGING_ARGS`, which needs SDK 11),
  replayed by `scripts/binlog-coverage`;
- line coverage with dotnet-coverage (`scripts/coverage.settings.xml`).

Baseline, 2026-11-26:

| Measure | Covered |
|---|---|
| SDK targets | 85 of 88 exercised |
| Tasks | 23 of 23 |
| ASM codes | 60 of 83 |
| C# lines, tasks | 86.4% |
| C# lines, generator | 78.1% |

## 7. Traps

Each of these cost a session real time.

- **Reproduce in the test environment.** Outside the suite, two things go stale:
  - your own NuGet cache may serve an `AsmFoundation.Sdk` with the same version and older
    content (the version doesn't change between iterations, and a cache keeps its first copy);
  - a long-lived MSBuild node keeps an old copy of the SDK's tasks.

  Re-run a failed command with `NUGET_PACKAGES=<repo>/artifacts/test-nuget`,
  `MSBUILDDISABLENODEREUSE=1` and no `MSBUILD*` variables.
- **The machine's cache can hold a dev build under a released version.** A 0.3.0 once came
  from a worktree's feed. Check `.nupkg.metadata`'s `source` before trusting a manual build on
  a released SDK.
- **A `.nupkg` copied in with a newer timestamp makes `dotnet pack` skip.** Delete it first.
- **Under `dotnet test`, `--show-live-output on` printed nothing.** `--output detailed` shows
  each test's log under its result.
- **SDK bands differ in ways CI's two bands don't show.** The details are in
  `references/bands-and-ci.md` and `docs/guide/dotnet-cli.md`:
  - `dotnet run -e` reaches the build only from 10.0.300;
  - before 10.0.300, `dotnet watch` refuses non-.NET projects in hot-reload mode (use
    `--no-hot-reload`);
  - 10.0.4xx drops a launch profile that has a comment or a trailing comma inside it;
  - 10.0.1xx's NuGet lists direct project references as transitive.
- **Git Bash on Windows:**
  - a PATH entry must be `/c/...`, because `C:/...` splits at the colon;
  - it drops `ProgramFiles(x86)`, which NativeAOT needs to find Visual Studio. The fixture
    restores it for the tests' own commands, not for yours;
  - quoting through `cmd //c "…"` and `wsl … bash -c "…"` loses escapes, and once wrote stray
    files into another repository. Write a script file and run that instead.
- **WSL from Windows:** `wsl.exe` rejects empty arguments. On the owner's PC, Windows cannot
  reach a server inside WSL at `localhost`: use the address from `hostname -I`.
- **Docker Desktop must be running** for the Docker cases. When it is stopped, they skip with
  the reason (since 2026-11-23). `linux/amd64` containers on an Arm64 machine need emulation.
- **Durations from Claude's shell are not foreground durations.** Windows runs a process
  started without a window as EcoQoS background work, on the i9's efficiency cores, about 2×
  slower. Compare like with like.
- **Don't kill `dotnet` processes on the owner's machine** to unstick a run. Stop and ask.
- **`ASMSDK_TEST_ACCEPT=1` rewrites every baseline its run reaches:** the generator's
  `Approved/` files and `Surface.Shipped.txt`. Filter the run to what you meant to accept,
  and read the diff before committing.
- **A test that builds while an end-to-end run is going:** the running test host locks
  `tests/AsmSdk.Tests/bin/Release`. Compile with `-c Debug` to check your code, and don't start
  a second end-to-end run.
- **Trying a fix by editing the extracted SDK** (`<NUGET_PACKAGES>/asmfoundation.sdk/<v>/...`)
  in a scratch project: run every `dotnet` command there with `-nodeReuse:false` and
  `DOTNET_CLI_USE_MSBUILD_SERVER=0`. A node left by an earlier command keeps the file's old
  text: on 2026-11-26 a patched target still showed its old condition in `-preprocess`, and
  the fix looked like it had failed. The tests pass `-nodeReuse:false` themselves.
- **"Did this target run?"** MSBuild 18's console logger never prints a target skipped for a
  false condition, not even at `-v:diag`. Record a binary log (`-bl:<scratch>/x.binlog`) and
  replay it with `scripts/binlog-coverage`: its `conditionFalse` and `executed` counts answer.
  A target missing from both was never scheduled at all.
- **Two runs back to back:** a process of the last build of one run can still hold its copy
  folder when the next run's fixture deletes `artifacts/tests`. `TestAssetsManager.DeleteFolder`
  waits up to 10 s, then fails with what to do. Before it waited, a 32-thread run started
  right after another failed all 43 tests in 3 s.
- **A run that prints nothing for minutes, at no CPU: look for a benchmark's core guard.**
  On 2026-11-27 the fixture's first `dotnet pack` waited 13 minutes in the C# compiler task,
  then a trimmed publish waited in ILLink. Both programs run with Server GC
  (`System.GC.Server: true` in their runtimeconfig), whose GC threads are pinned one per
  processor. Another session's benchmark ran `guard.exe 3,5,7,9`, spinning at High priority on
  those processors, so the GC threads pinned there got no time: every collection, and with it
  the whole process, waited. Signs: the process gains no CPU, one of its threads stays
  "Ready", and `dotnet-stack report -p <pid>` gets no answer. On the waiting client,
  `dotnet-stack` (installed with `dotnet tool install dotnet-stack --tool-path <scratch>/tools`)
  shows `ManagedCompiler.ExecuteTool`. Proven with a probe: Server GC with the threads pinned,
  worst collection 23.2 s; with `DOTNET_GCNoAffinitize=1`, 43.6 ms. Look with Get-Process for
  High-priority processes (`guard`, `crc32c-*`). Don't stop another session's benchmark or
  the shared compiler server (`dotnet build-server shutdown`); tell the owner. To go on, run
  with `DOTNET_GCNoAffinitize=1`, `UseSharedCompilation=false` (no shared server, each compile
  in its own process) and `DOTNET_CLI_USE_MSBUILD_SERVER=0`. Use a separate worktree when a
  stalled run still holds this one's `obj/` folders.
- **`--` inside an XML comment breaks every build.** A targets comment that quoted
  `--no-build` made MSBuild refuse the file (MSB4024), so every project failed to load and the
  failures looked unrelated. After editing the SDK's XML, parse each file once:
  `python -c "import sys,xml.dom.minidom as m; [m.parse(f) for f in sys.argv[1:]]" src/AsmFoundation.Sdk/*/*.props src/AsmFoundation.Sdk/*/*.targets`
  (the ten files of `Sdk/`, `targets/` and `buildTransitive/`; an error names the file and line).
- **`-p:` on the command line splits at `,` and `;`,** and a property function's result is
  escaped (`%3B` stays literal inside a property). For a list in a scratch build, use another
  separator and split it in the project, or `[MSBuild]::Unescape`.
- **Container image archives:** the archive may be gzip, and so may each layer, whatever its
  name (the base image's layers are gzip blobs named `layer.tar`). Look at the first two bytes
  (`1F 8B`) before giving a stream to `TarReader`, which otherwise fails with "Unable to parse
  number".
- **IDE behavior is checked by hand, on a disposable desktop** (skill `claude-desktops`), never
  on the owner's screen. VS Code with the C# Dev Kit, 2026-11-27 (results in
  `docs/guide/ides.md`, Per IDE):
  - use a **Windows worker desktop** (50 GB of disk). A Linux desktop keeps its home in the
    container layer on its k3s node's disk: installing the .NET SDK and VS Code there filled
    the node (3.9 GB free) and Kubernetes evicted the desktop for DiskPressure;
  - copy in the SDK's `.nupkg` (a local feed folder), a `nuget.config` mapping
    `AsmFoundation.*` to it, a `global.json` with `msbuild-sdks`, and a two-project `.slnx`;
  - on Tiny11's PowerShell 5.1, `Invoke-WebRequest` took about 14 minutes for VS Code's
    406 MB zip (busy all the while, 440 s of CPU), and `Expand-Archive` had unpacked nothing
    after several minutes. `tar.exe -xf` (in System32) unpacked it, and the Dev Kit installed,
    within 3 minutes. Untried but the usual cures for the download: `curl.exe -L -o`, or
    `$ProgressPreference = 'SilentlyContinue'` first. Install the Dev Kit with
    `code.cmd --install-extension ms-dotnettools.csdevkit`;
  - before the first start, write `%APPDATA%\Code\User\settings.json` with
    `security.workspace.trust.enabled: false`, `workbench.startupEditor: none`,
    `update.mode: none`; then dismiss the Copilot sign-in ("Continue without Signing In") and
    the theme page ("Get Started");
  - start VS Code with `PATH` and `DOTNET_ROOT` naming the installed SDK
    (`cmd /c "set PATH=C:\dotnet;%PATH%&& start "" C:\vscode\Code.exe <folder>"`);
  - Dev Kit 3.40 has no Solution Explorer and no ".NET: Build" command: Build, Rebuild,
    Clean, Restore and Publish are on the solution's context menu in **C# Project Details**.
    Its logs are under `%APPDATA%\Code\logs\<session>\window1\exthost\ms-dotnettools.*`.
- **A changed generated row breaks other classes' string checks.** The loader's table gained a
  third column (`"false"`, not optional) on 2026-11-27, and `NativeLayoutTests` asserted the
  two-column row in the end-to-end run. Before changing generated text, search the tests for
  the old text (`new[] {` in assertions).
- **A lowered priority fails one test on Linux** (2026-12-25, measured both ways). Under
  `nice -n 10`, the first build of `GivenThatWeWantToShutDownTheBuildServers` leaves no MSBuild
  node running, so the test's own control stops it ("the build left no MSBuild process running
  (node reuse off?)"). At normal priority it passes. When a run was started with `nice`, repeat
  that class without it before looking for a bug; the other tests don't mind.
- **An MSBuild server can hold the test cache for hours** (2026-11-28). A build that ran
  inside SDK 11's MSBuild server (`MSBuild.exe /nodemode:8`, often started by another session)
  left task DLLs of `artifacts/test-nuget` loaded, and every later fixture failed in `Clean`
  ("Access to the path 'Microsoft.Testing.Platform.MSBuild.dll' is denied"). Find the holder
  read-only (PowerShell: the `Modules` of `MSBuild`, `dotnet` and `VBCSCompiler` processes that
  lie under `artifacts\`), never kill it; run the suite from a second worktree of the same
  commit instead (`git worktree add --detach`, then copy `artifacts/toolchain` in: 122 MB),
  and keep commands of your own out of the server with `DOTNET_CLI_USE_MSBUILD_SERVER=false`.
- **`dotnet test` on Microsoft.Testing.Platform passes unknown switches to the test program.**
  Through `sdk.DotnetIn` it received `-nodeReuse:false` and stopped ("Unknown option
  '--nodeReuse'", exit 5), and its build, now with node reuse, went to the MSBuild server
  above. Use `sdk.DotnetCommandIn`, which turns both off by environment.
- **The test copier reads project-file comments.** `CopyTestAsset` copies every folder a
  project file names with `../`, comments included: `obj/.../AsmBindings` in a comment made it
  look for `tests/projects/AsmBindings` (DirectoryNotFoundException). Spell such paths out.
- **F# in the chains:** under central package management the F# SDK adds no FSharp.Core (name
  it, or the app fails at run time loading FSharp.Core); FSharp.Core's `printf` is not
  NativeAOT-safe (IL2104, IL3053, then NotSupportedException), so the chains' F# apps print
  with `Console.WriteLine`.
