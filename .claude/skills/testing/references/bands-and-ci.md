# SDK bands and CI

How the .NET SDK bands differ for AsmSdk, how to run the suite on another band on this
machine, what each CI machine runs, and how a change goes through CI before `main` moves.

## Contents

- [The bands](#the-bands)
- [Run the suite on another band](#run-the-suite-on-another-band)
- [The CI machines](#the-ci-machines)
- [CI on a temporary branch](#ci-on-a-temporary-branch)
- [Reading a CI run](#reading-a-ci-run)

## The bands

**Supported: .NET 10, every band (10.0.1xx to 10.0.4xx), and .NET 11** (the owner, 2026-11-26).
A failure on any of them is a bug.

**Who runs what.** No `global.json` pins an SDK, so `dotnet` is the newest one installed:

- this machine: whatever `dotnet --version` says (11.0.100 on 2026-11-26);
- CI's x64 machines (linux-x64, win-x64): 10.0.404, installed by setup-dotnet into a folder of
  their own so that the wasm workloads can be added to it;
- CI's Arm64 machines (linux-arm64, win-arm64, osx-arm64): 11.0.100, the image's own SDK, which
  outranks setup-dotnet's 10.0.x because nothing pins a version.

No CI machine runs 10.0.1xx to 10.0.3xx, and CI time is not to be spent on a job for them (the
owner, 2026-11-26). Run them here before a change to CLI, MSBuild, restore or packaging
behaviour lands, and before a release: the 10.0.101 run of 2026-11-26 found a 0.4.0 bug that
both CI bands passed (fixed in f518765).

**Measured differences (2026-11-26).** `docs/guide/dotnet-cli.md` has the ones users meet.

| What | Where it differs | What AsmSdk and its tests do |
|---|---|---|
| `dotnet run -e NAME=value` | reaches the build (as items) only from 10.0.300; 11 also reads them back | wasmtime, WSL and Docker get the variables from 10.0.300 on (WSL through the launcher); before it, those tests skip with "SDK {version}'s dotnet run passes -e to no build" |
| `dotnet watch` in hot-reload mode | refuses a project that is not .NET 6+ before 10.0.300 | use `--no-hot-reload` there; `WatchTests` skips the hot-reload case before 10.0.300 |
| a launch profile with a comment or a trailing comma inside it | 10.0.4xx's `dotnet run` drops the selected profile ("could not be applied") | documented as a .NET bug; keep profiles strict JSON |
| `dotnet watch`'s project graph | 10.0.4xx loads a static graph with `DesignTimeBuild=true` and crashes on two nodes of one project and framework | graph-only references skip design-time builds (5b068b3) |
| a piped stdout under 10.0.4xx's `dotnet run` (runtime 10.0.15) | `AttachConsole` replaces it with a console handle that dies after `FreeConsole` | the launcher creates `Console.Out` before any console switch |
| `-graph` target lists | MSBuild 18.0 (10.0.1xx) declares `ProjectReferenceTargets` in the C#-only `Microsoft.Managed.After.targets` | the SDK declares its own, the main reference target first (1578393) |
| restore's project references | 10.0.1xx's NuGet writes direct project references as transitive ones | object files were linked twice ("duplicate symbol"); deduplicated by full path (f518765) |
| net10.0 browser apps on SDK 11.0.100 | with `wasm-tools-net10`, .NET's ManagedToNativeGenerator fails apps made with `Microsoft.NET.Sdk` ("Could not find assembly 'System.Private.CoreLib'") | CI's x64 machines use a .NET 10 SDK for the wasm app tests; here, on 11.0.100, those tests skip |
| a .NET 10 SDK without wasm-tools | reports `UsingBrowserRuntimeWorkload=true` for net10.0 apps | the SDK also checks `MissingWorkloadPack` |
| older SDKs' ILCompiler packages | carry security advisories | NU1901-NU1904 stay warnings in `tests/projects` and `samples` |

To read the SDK's own source for a behaviour: 11.0.100 is the dotnet/sdk tag
`sdk-11.0.100-rtm` (the tag `v11.0.100` is a preview commit, measured 2026-11-26).

## Run the suite on another band

Install the band alone in a folder of its own, outside the repository (the session's
scratchpad), and put that folder first on `PATH` for the run. Alone, because the `dotnet`
muxer picks the newest SDK in its own folder's `sdk/` (no `global.json` pins one): with one SDK
there, the band is certain. First on `PATH`, because every `dotnet` the tests start is found
there too.

```sh
# Once per band (Windows; on Linux and macOS: dotnet-install.sh --version ... --install-dir ...).
curl -sSL -o dotnet-install.ps1 https://dot.net/v1/dotnet-install.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File dotnet-install.ps1 -Version 10.0.101 -InstallDir 'C:\<scratch>\sdk10101'

# In the shell that runs the suite:
export DOTNET_ROOT='C:/<scratch>/sdk10101'
export PATH="/c/<scratch>/sdk10101:$PATH"   # Git Bash: /c/... form, a C:/... entry splits at the colon
export DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=false DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 DOTNET_NOLOGO=1
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_CLI_UI_LANGUAGE=en
dotnet --version                            # must print the band before anything else runs
dotnet test --project tests/AsmSdk.Tests/AsmSdk.Tests.csproj -c Release --output detailed > <scratch>/band-10.0.101.log 2>&1
```

- `DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=false`: a new SDK's first run would otherwise add its tools
  folder to the user's `PATH` and profile.
- Put wasmtime on `PATH` too, or the WASI cases skip (CI installs 39.0.1).
- Run one band at a time in one checkout (the fixture cleans shared folders, see SKILL.md §1).
- Compare with the machine's own SDK on the same classes; a difference is either a band
  behaviour to handle (and document in `docs/guide/dotnet-cli.md`) or a bug.

## The CI machines

From `.github/workflows/ci.yml`; its header comment says why each machine runs what it runs.

| Machine | Runner | SDK | `ASMSDK_TEST_RUN` and `_DOTNET_RUN` | `_WASM_APPS` | `_CALLERS` | Also installed |
|---|---|---|---|---|---|---|
| win-x64 | windows-2025 | 10.0.404 | none | required | auto | wasm-tools and wasi-experimental, WASI SDK 25.0, wasmtime |
| win-arm64 | windows-11-arm | 11.0.100 | none | auto | auto | wasmtime (x64 runs under emulation) |
| linux-x64 | ubuntu-24.04 | 10.0.404 | native | required | required | wasm workloads, WASI SDK, wasmtime, Zig 0.17.1 (g++, Python, Rust, Go come with the image) |
| linux-arm64 | ubuntu-24.04-arm | 11.0.100 | none | auto | auto | wasmtime |
| osx-arm64 | macos-15 | 11.0.100 | none | auto | auto | wasmtime (Rosetta runs x64) |

- **Triggers:** a push to `main`, a pull request, `workflow_dispatch`, and `workflow_call` from
  `release.yml` (a release is tested exactly like a push). A push to `main` therefore spends CI
  time by itself.
- **Each job:** stage the toolchain (cached by the hash of `toolchain/versions.json` and
  `toolchain/fetch.cs`), then the three in-process projects (`tests/AsmSdk.Tasks.Tests`,
  `tests/AsmSdk.Bindings.Tests`, `tests/AsmSdk.InlineAssembly.Tests`: one to three minutes, so a broken task,
  generator or translator fails the job before the long run starts), then `dotnet test --project tests/AsmSdk.Tests/AsmSdk.Tests.csproj -c Release`
  at normal verbosity, then keep the staged toolchain as an artifact for `release.yml`. The
  unit-test step came with the mirrored tests (branch `tests/mirror`, 2026-11-26) and has not run
  on CI yet: the first push after the hold proves it on all five machines.
- **Duration** (run 45837039367, 2026-11-26): 17 to 23 minutes per machine, 23 minutes wall
  clock; the five jobs run in parallel and none waits for another.
- **What only CI proves:** each Arm64 platform's code running natively (Windows on Arm, Linux
  ARM64, Apple silicon), x64 under emulation, the macOS paths, and the .NET wasm apps (linked on
  the x64 machines only).

## CI on a temporary branch

The owner's flow for the AsmFoundation repos: `main` moves only to a commit CI has proven, with
no pull request. **On hold since 2026-11-26 ("avoid ci time for now"): ask before pushing or
dispatching anything.**

```sh
git fetch origin && git rebase origin/main        # other sessions push to main too
env -u GH_TOKEN -u GITHUB_TOKEN git push origin HEAD:refs/heads/ci/<topic>
env -u GH_TOKEN -u GITHUB_TOKEN gh workflow run ci.yml --ref ci/<topic>
env -u GH_TOKEN -u GITHUB_TOKEN gh run list --workflow ci.yml --branch ci/<topic> --limit 1   # the run's id
env -u GH_TOKEN -u GITHUB_TOKEN gh run view <id> --json status,conclusion,jobs \
  --jq '{status, conclusion, jobs: [.jobs[] | "\(.name): \(.status) \(.conclusion)"]}'
# All five green: move main to exactly that commit, then remove the branch.
git push origin HEAD:main            # with the env -u prefix; fails if main moved meanwhile (fetch, rebase, run again)
env -u GH_TOKEN -u GITHUB_TOKEN git push origin --delete ci/<topic>
```

- `env -u GH_TOKEN -u GITHUB_TOKEN`: on the owner's machine both variables hold a stale token
  that `git push` and `gh` would use before the valid `gh auth` login.
- Poll the run's status in waits of under five minutes rather than blocking on
  `gh run watch` for half an hour.
- Never tag `vX.Y.Z`, push packages or create releases without the owner's word: a tag on
  AsmSdk publishes to nuget.org, which cannot be undone.

## Reading a CI run

```sh
env -u GH_TOKEN -u GITHUB_TOKEN gh run view <id> --log-failed > <scratch>/ci-failed.log   # only the failed steps
env -u GH_TOKEN -u GITHUB_TOKEN gh run view <id> --log > <scratch>/ci.log                 # every job, every step
dotnet run .claude/skills/testing/scripts/test-log-summary.cs -- <scratch>/ci.log          # each machine on its own
dotnet run .claude/skills/testing/scripts/test-log-summary.cs -- <scratch>/ci.log --job win-arm64 --all
```

A CI log lists failures and skips only (normal verbosity), each line behind job, step and
timestamp columns and colour codes; the summarizer strips them and summarizes each job on its
own. To see a passing test's own output from CI, the test has to fail or the workflow would
need `--output detailed`: reproduce on the machine's band here instead, or ask before changing
the workflow.
