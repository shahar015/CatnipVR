# CLAUDE.md — catnip

Guidance for Claude sessions working in this repo. Read `HANDOFF.md` for current
project state and what to do next; this file is about *how* to work here.

## What this is

**catnip** is a modding toolchain for *Keep Talking and Nobody Explodes* on Meta Quest.
The Quest port has no official mod support. The goal is to run existing community
modules (which are PC C# + Unity asset bundles) on the headset, installed through a
browser-based tool.

Only the first slice is built: `Catnip.Core` (the `.catmod` package format, the sidecar
script-reattachment model, manifest validation, the repo index) and `catnip-repo` (the
CLI that publishes a mod repository index). The converter, in-game bridge, on-device
agent, and web installer are all still ahead.

## Layout

```
src/Catnip.Core/         netstandard2.0 library — formats, validation, index
src/Catnip.RepoTool/     net8.0 CLI — publishes index.json
tests/Catnip.Core.Tests/ xUnit, net8.0
docs/superpowers/specs/  design docs (read the design spec before changing formats)
docs/superpowers/plans/  implementation plans
backups/                 local device backups — git-ignored, never commit
```

## Commands

```bash
dotnet build Catnip.sln --no-incremental   # must be 0 warnings, 0 errors
dotnet test                                # currently 112 tests, all green
dotnet run --project src/Catnip.RepoTool -- --mods <dir> --base-url <url> --out index.json
```

## Hard constraints

These are not preferences. Breaking them breaks a consumer you cannot see from here.

- **`src/Catnip.Core` targets netstandard2.0 with `LangVersion` pinned to 7.3.** The same
  assembly is loaded by the Unity editor, by MelonLoader inside an IL2CPP game on an
  Android headset, and by a net8.0 CLI. No records, `init`, target-typed `new`, switch
  expressions, or nullable reference types in Core. `using` **statements**, not
  declarations. The test project is net8.0 and has no such limits.
- **Newtonsoft.Json 13.0.3 is Core's only runtime NuGet dependency.** Unity and
  MelonLoader both supply it; System.Text.Json is painful in Unity.
- **JSON wire names are a cross-process contract.** All camelCase via explicit
  `[JsonProperty]`. `index.json` is consumed by a browser app in another language — a
  rename there breaks every installer in the field and produces no compile error here.
  `tests/Catnip.Core.Tests/GoldenJsonTests.cs` pins every name; if a golden test fails,
  that is the test doing its job. Change wire names only with a coordinated
  `schemaVersion` bump.
- **`SidecarFieldKind` is a closed enum.** `StringEnumConverter` throws on an unknown
  name, so members may be appended, never reordered or renamed, and `Null` must stay
  first. `sidecar.json`'s `schemaVersion` is the escape hatch and is enforced on read.
- **`.catmod` entries are exactly** `manifest.json`, `module.bundle`, `Module.dll`,
  `sidecar.json`, `cover.png` (cover optional). `CatmodPackage` enforces an allowlist —
  do not weaken it. Anything that later *extracts* a `.catmod` onto a device must
  extract only those five names, by name, to fixed destinations. Never a naive
  extract-all loop.

## Conventions

- TDD: write the failing test, watch it fail for the right reason, then implement.
  Several bugs this repo caught were found because a test was verified non-vacuous by
  reverting the fix and confirming red.
- Commits end with `Co-Authored-By: Claude Fable 5 <noreply@anthropic.com>`.
- Design goes in `docs/superpowers/specs/`, plans in `docs/superpowers/plans/`. Read the
  design spec's "Carried-forward constraints" and "P0 recon results" sections before
  touching anything format- or device-related.
- Prefer explicit `git add <paths>` over `git add -A`; scratch and worktrees live nearby.

## Working with the headset

Hard-won lessons. Ignoring these produces confident wrong conclusions.

- **The game's own logging is broken on Android.** KTaNE routes logs through log4net,
  which throws on `ConfigurationManager` at startup. **Absence of log lines proves
  nothing.** Prefer behavioural probes over log greps.
- **The game pauses instantly when the headset is taken off** (`HMDUnmounted` →
  `OnApplicationPause`). Any on-device test needs it actually worn, or it silently
  proves nothing. Two tests read as false negatives this way.
- **`am force-stop` then relaunch, and confirm boot lines appear** (`MemoryManager`,
  `ApplicationInfo`, `Built from`). A resumed process logs no boot sequence, so a
  capture can look empty when nothing actually restarted.
- **A launch with no controllers awake is silently blocked and reads like a crash** —
  Horizon OS's `RequiresControllersLaunchInterceptor` fires, *no app process spawns*, and
  logcat has zero Unity/MelonLoader lines. Verify a pid exists (`pidof <pkg>`) before
  trusting any capture. Third member of the false-negative family with HMDUnmounted and
  resumed-process.
- `/sdcard` is **case-insensitive** — `mods` and `Mods` are one directory.
- `adb` lives at `%LOCALAPPDATA%\Android\Sdk\platform-tools\adb.exe`. On Windows Git Bash,
  `/sdcard/...` args get mangled into Windows paths — prefix adb-shell commands with
  `export MSYS_NO_PATHCONV=1 MSYS2_ARG_CONV_EXCL='*'`. Pin the serial (`adb -s <serial>`);
  a second device (the user's phone) often attaches over wireless debugging.
- Reinstalling a re-signed APK requires an uninstall, which **wipes save data**. The user
  has confirmed on-device KTaNE save loss is acceptable — their real progress lives on the
  SteamVR/PC copy — so an uninstall-reinstall need not block on a save backup (back up as
  courtesy, not a gate).
- **No `java` on PATH, but Android Studio's bundled JRE works** for `apksigner`/`apktool`:
  `"/c/Program Files/Android/Android Studio/jbr/bin/java.exe"`. NDK `lldb-server` (aarch64)
  for native backtraces of a **debuggable** build lives under
  `…/Sdk/ndk/<ver>/toolchains/llvm/prebuilt/windows-x86_64/lib/clang/*/lib/linux/aarch64/`.

## Reverse engineering the game

- Cpp2IL `diffable-cs` gives readable type/member surfaces; `dll_il_recovery` yields
  `throw null` bodies on AOT arm64 and is useless for logic. Use **`isil`** for real
  instruction-level behaviour.
- A small ICSharpCode.Decompiler console app is the reliable way to read managed DLLs;
  `ilspycmd` fought its runtime here.
- MSBuild staleness trap: restoring a file from a backup restores its old mtime, so the
  rebuild is skipped and tests run against a stale DLL. Touch the file or build
  `--no-incremental` before trusting any revert-and-verify check.

## Game provenance

catnip patches whichever copy of the game is installed and does not inspect provenance.
Do **not** add support, compatibility shims, or testing for pirated repacks.

Independently of that: always develop and test against a legitimately owned, unmodified
build. The VRP repack used in early recon injects `libfrda.so` (Frida), which collides
with MelonLoader's dobby hooks and is the leading suspect for the P1 deadlock. Repacks
confound results — treat any finding from one as provisional.

## Scope discipline

Public distribution of converted modules is **out of scope**. Only ~1.5% of the ~2,477
community modules carry any license (a 400-repo sample found 399 with none), so
redistributing converted builds needs permission that does not currently exist. The
project is personal-use-first by explicit decision. Do not add mod-hosting or
publishing features without revisiting that.
