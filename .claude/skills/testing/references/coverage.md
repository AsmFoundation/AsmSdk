# Measuring coverage

How to measure what the suite exercises, and how to read each result without fooling yourself.
It was first done on 2026-11-26 (main `dde0601`); the baseline is at the end.

## Contents

- [What each measurement sees](#what-each-measurement-sees)
- [The measurement run](#the-measurement-run)
- [Reading the results](#reading-the-results)
- [Baseline, 2026-11-26](#baseline-2026-11-26)

## What each measurement sees

| Question | Measured with | Blind to |
|---|---|---|
| Which cases ran, passed, skipped, failed | `scripts/test-log-summary.cs` on a detailed log; CI logs for the other machines | nothing in the run, but a case skipped everywhere you ran it covers nothing |
| Which SDK targets and tasks ran | a binary log of every build, replayed by `scripts/binlog-coverage` | `dotnet run`'s own in-process build; targets skipped for a false condition (MSBuild 18 logs none) |
| Which ASM diagnostics fire | the same logs (errors and warnings with an ASM code); `GivenThatWeHaveAsmCodes` checks on every run that each code is asserted or listed as untested | codes a test asserts without a build raising them in a log: count those from the test sources |
| Which RIDs really built | the same logs (`RuntimeIdentifier` of each `.asmproj` build) | - |
| Which C# lines of the tasks and the generator ran | dotnet-coverage over the whole run (`scripts/coverage.settings.xml`) | code that runs only on another OS when you measure on one |

## The measurement run

Binary logs come through `MSBUILD_LOGGING_ARGS`, which only MSBuild 18 reads: run with SDK 11.

1. **Build the SDK's two assemblies with their PDBs inside, for this run only.** The package
   carries no PDB, and dotnet-coverage needs one to map code to lines. Add
   `<DebugType>embedded</DebugType>` to the first `PropertyGroup` of
   `src/AsmFoundation.Sdk.Tasks/AsmFoundation.Sdk.Tasks.csproj` and
   `src/AsmFoundation.Sdk.Bindings/AsmFoundation.Sdk.Bindings.csproj`; the fixture packs them.
   **Revert both afterwards** (`git checkout -- <both files>`): never commit this.
2. **Install dotnet-coverage outside the user's global tools:**
   `dotnet tool install dotnet-coverage --version 18.12.0 --tool-path <scratch>/tools`.
3. **Run the suite under it**, with a binary log per build:

   ```sh
   out=<scratch>/coverage/<label>; mkdir -p "$out/binlogs"
   # One log per build: {} is a unique stamp, so parallel and nested builds never share a file.
   export ASMSDK_TEST_MSBUILD_LOGGING_ARGS="-bl:$out/binlogs/{}.binlog"
   # Each compile in a csc process of its own, which exits and so reports the generator's lines;
   # a shared compiler server would outlive the collection.
   export UseSharedCompilation=false
   <scratch>/tools/dotnet-coverage collect -s .claude/skills/testing/scripts/coverage.settings.xml \
     -f cobertura -o "$out/coverage.cobertura.xml" \
     "dotnet test --project tests/AsmSdk.Tests/AsmSdk.Tests.csproj -c Release --output detailed" \
     > "$out/test.log" 2>&1
   ```

   The full suite took 39m56s this way on 2026-11-26 (about 25 minutes without), and wrote 433
   logs (239 MB) for 11,888 project builds. A filter works as usual.
4. **Replay the logs** (about 6 seconds for those 433):

   ```sh
   dotnet run -c Release --project .claude/skills/testing/scripts/binlog-coverage -- "$out/binlogs" "$out/binlogs.json"
   ```

   It writes `targets` (package-relative `file|name` with run and skip counts), `tasks`,
   `diagnostics` (with a sample message each), `rids`, and any `unreadable` logs.
5. **Revert step 1** and check `git status` shows nothing of the measurement.

## Reading the results

**Targets.** Take the targets the package defines (`<Target Name="...">` in
`src/AsmFoundation.Sdk/Sdk/*.props|targets`, `targets/*.targets`, `buildTransitive/*.targets`)
and intersect them with `binlogs.json`. The path filter also matches the SDK's own pack project
(`WriteVersionProps`, `_PackSdkBindings`, `_PackSdkTasks` of `src/AsmFoundation.Sdk`): those are
not the package's. A defined target the logs never show has not been proven dead. On
2026-11-26 the 12 such targets were:

| Target | Why the logs miss it | Evidence it runs |
|---|---|---|
| `ComputeRunArguments`, `_AsmComputeRunArguments`, `_AsmCheckRunnable`, `_AsmGetRunCandidates`, `_AsmBuildRunLauncher`, `_AsmWriteRunLauncherStamp` | inside `dotnet run`'s own in-process build, which `MSBUILD_LOGGING_ARGS` does not reach | `AsmSelectRunTarget.cs`, the task only they start, had 81% of its lines covered; the WASI tests assert the launcher |
| `_AsmMakeRunLauncherExecutable` | Linux and macOS only (the launcher script's chmod) | the launcher tests pass on those CI machines |
| `_AsmAddWasmNativeFileReferences`, `_AsmWarnWasmBuildInterprets` | a .NET browser app build with the wasm workload, which only CI's x64 machines have | the wasm app tests are `required` there |
| `GetTargetPathWithTargetPlatformMoniker` | never runs, by design: the SDK's empty redefinition drops MSBuild's own `BeforeTargets="GetTargetPath"` hook, which would hand a referencing `.csproj` the native file as an assembly (MSB3246) | the C# reference tests build without MSB3246 |
| `_AsmAddNativeAssetsToPublishDepsFile` | runs only when publish writes its own deps.json (PublishTrimmed, a package with `Publish="false"`, a runtime store) | none: no test publishes that way (a gap) |
| `GetAsmRuntimeIdentifiers` | no caller since 13296a9 (2026-11-19), when `GetAsmConsumerInfo` took over | none: dead; removed 2026-11-27 (below) |

**Tasks.** The `UsingTask` names of the package against `binlogs.json`'s `tasks`; a task the
logs miss can still show covered lines (`AsmSelectRunTarget`, inside `dotnet run`).

**Diagnostics.** The codes the SDK defines: `Code="ASMnnnn"` in the targets, `"ASMnnnn"` in the
Tasks and Bindings sources. A code counts as exercised if a log raised it or a test names it
(the test `.cs` files, `scenario.json`, test `.asmproj` files). Before calling a code
undocumented, expand the ranges the docs use ("`ASM0100` to `ASM0107`"): a literal-only search
reported six documented codes as missing.

**C# lines.** `coverage.cobertura.xml` per assembly and file. Both assemblies have a `Json.cs`:
name the assembly with the file. A measurement on one OS misses the other OSes' paths (the
launcher script, chmod, ELF and Mach-O linking flags when measured on Windows).

**Cases.** Summarize `test.log` with `scripts/test-log-summary.cs`, which reads the run's own
summary and the scenario names correctly (SKILL.md §3).

## Baseline, 2026-11-26

One full run on Windows 11 x64 with SDK 11.0.100 at `dde0601`, plus CI run 45837039367.

| Measure | Result |
|---|---|
| Cases | 520: 500 passed, 20 skipped, 0 failed here; 0 failed on all five CI machines |
| SDK targets | 85 of 88 exercised: 76 in the logs, 6 inside `dotnet run`, 3 on CI only; 1 never runs by design, 2 never run |
| Tasks | 23 of 23 |
| ASM codes | 60 of 83 raised or asserted (54 raised in logs, 54 named by tests); all 83 documented |
| C# lines | tasks 86.4% (6,815 of 7,886), bindings generator 78.1% (1,594 of 2,040) |
| Least covered files | generator `Json.cs` 50%, `AsmWriteCHeader.cs` 53%, `AsmWritePackageBindings.cs` 70%, `AsmLogNasmMessages.cs` 73%, `AsmLayOutProgramDependencies.cs` 74%, `AsmCheckImage.cs` 74% |

Gaps it found:

- 23 ASM codes neither raised nor asserted. 13 need fault injection (a file that cannot be
  read or written): ASM0008, 0026, 0041, 0042, 0045, 0050, 0052, 0061, 0070, 0082, 0094, 0135,
  0144. 4 need a broken toolchain setup: ASM0001, 0002, 0004, 0006. **6 need only a test
  project:** ASM0022 (an unsupported RID), ASM0046 (conflicting BinariesCopyPath), ASM0048 (an
  import library with no location), ASM0060 (a package without the RID's build), ASM0147 (C#
  older than 11) and ASM0148 (colliding package bindings).
- The 4 WSL cases of `ProgramTests` run on no CI machine.
- `docs/guide/extending.md` says a referencing `.csproj` calls
  `GetTargetPathWithTargetPlatformMoniker`; in fact it builds the asm project, whose `Build`
  returns nothing because that target never runs.

Closed since, by the tests that mirror the .NET SDK's kinds (same day, branch `tests/mirror`):

- 12 of the 13 fault-injection codes, in `tests/AsmSdk.Tasks.Tests` (a file held open with
  `FileShare.None`, or a folder where a file should be): all but ASM0094;
- ASM0001 and ASM0002 (`Build/GivenThatWeWantDiagnosticsWhenTheToolchainCannotBeFound`),
  ASM0022 (`GivenAnAsmSelectSources`), ASM0147 (`GivenABindingsGenerator`);
- the replaced settings ASM0100 to ASM0112, each asserted by its literal code
  (`Build/GivenThatWeWantToUseReplacedSettings`), not only through a computed range.

`GivenThatWeHaveAsmCodes` now keeps this count on every run: a code is asserted by a test, or
listed in its `Untested` table with the reason. The measurement above stays the way to see
which codes a real build raises.

Closed on 2026-11-27 (round 2 of the mirrored tests, the owner's "close every gap"): the last
seven codes, so `Untested` is empty and every one of the 85 codes (ASM0057 and ASM0058 are new
that day) is asserted:

| Code | Where | How it is raised |
|---|---|---|
| ASM0004 | `Build/GivenThatWeWantDiagnosticsWhenTheToolchainCannotBeFound` | a toolchain folder of empty placeholder files for nasm, lld and llvm-ar, so the tools "exist" but cannot start (RID linux-arm64, whose link step needs them) |
| ASM0006 | the same class | `-p:AsmHostRid=osx-x64`: a host the bundled toolchain has no build for |
| ASM0046 | `GivenAnAsmResolveNativeLayouts` (Tasks.Tests) | two references of one library with different `BinariesCopyPath` values |
| ASM0048 | `GivenAnAsmLayOutProgramDependencies` | an import library item with no location to copy from |
| ASM0060 | `Pack/GivenThatWeWantToConsumeAnAsmPackage` | a win-x64 program with a `PackageReference` to a static library packed only for linux-x64 |
| ASM0094 | `GivenAnAsmSelectRunTarget` | a fake `wasmtime` on `PATH` and a folder where the launcher file goes (runs in `ProcessEnvironmentCollection`, alone: it changes the process's `PATH`) |
| ASM0148 | `GivenAnAsmWritePackageBindings` | `add_ints` and `addInts` in one package: both bind to `AddInts` |

`GetAsmRuntimeIdentifiers` (the dead target in the table above) was removed the same day, with
no alias; the comments and `docs/asmproj.md` name `GetAsmConsumerInfo`, which the consumer
targets really call.

A target the logs never show can be broken, not only untested: `_AsmAddNativeAssetsToPublishDepsFile`
(in the table above as "none: no test publishes that way") did nothing at all. Its condition
named the publish folder's deps.json, which the .NET SDK writes only later; the first test
that published trimmed (`Publish/GivenThatWeWantToPublishATrimmedApp`) found it, and the fix
made it edit `IntermediateDepsFilePath`. Write the test for a never-run target before
believing its comment.

The owner's copy of the full report (an HTML page with its data) is in their main checkout's
git-ignored `artifacts/coverage/2026-11-26/`, and the catalog note
`asmsdk/notes/test-coverage-2026-11-26.md` summarizes it.
