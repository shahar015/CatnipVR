# Catnip — Modding Tool for Keep Talking and Nobody Explodes on Meta Quest

**Date:** 2026-07-25
**Status:** Approved design, pending implementation plan

## Problem

KTaNE officially supports mods only on PC/Mac. The Quest (standalone) version has no
mod support and no existing community modding project. The goal is to play existing
community modded modules on the Quest version, with a BMBF/ModsBeforeFriday-level
"plug in, click, play" experience.

## Goal & success criteria

1. A starter pack of ~5–15 popular open-source, ModKit-API-only modules playable in
   the Quest version's Free Play.
2. A browser-based tool (WebUSB + ADB) where a user patches the game and installs
   mods with single clicks — no manual sideloading knowledge required.
3. A repeatable conversion pipeline so coverage can grow after v1 without per-module
   hand work (for well-behaved modules).

Out of scope for v1: boss/needy/widget mods that hook game internals, Twitch Plays,
mission packs, on-Quest (PC-free) installer app, closed-source workshop-only modules.

## Constraints & context

- Quest build is expected to be Unity IL2CPP/ARM64 (Meta requirement) — cannot load
  managed PC mod DLLs directly; PC asset bundles are not Android-compatible.
- Module content source: open-source module repos on GitHub + the official ModKit
  (user also owns PC Steam version for reference/extraction when at their PC).
- User's Quest has developer mode enabled. Only the user's legitimately owned APK is
  patched; no game files are ever redistributed.
- Phase 0 recon on the real APK is the go/no-go gate for the chosen runtime.

## Chosen approach

**MelonLoader Android (LemonLoader) runtime + rebuild-from-source conversion
pipeline + custom web installer.** Alternatives considered:

- *Beat Saber-style native C++ stack (QuestPatcher/Scotland2):* rejected — every
  module would be a manual C++ port; cannot deliver the existing C# ecosystem.
- *Custom Scotland2-hosted .NET runtime:* documented fallback if MelonLoader Android
  proves incompatible in Phase 0. Package format, converter, bridge, and web app are
  designed to survive that swap.

## Architecture

Four components; users only ever touch the first.

### 1. Catnip web app (user-facing)

Modeled on ModsBeforeFriday: static site, Chromium WebUSB → ADB. Features v1:
"Mod My Game" (patch flow), mod list with Install/Uninstall, per-module manual link
(ktane.timwi.de), "Download logs", "Restore stock game", re-patch after game update.
Considered forking MBF's MIT-licensed Rust agent + frontend and adapting from Beat
Saber to KTaNE rather than starting clean.

### 2. Catnip agent (on-device worker)

Small native binary pushed over ADB and executed by the web app. Responsibilities:
pull/patch/re-sign/reinstall the APK (embedding MelonLoader Android bootstrap +
native libs, adding storage permission to the manifest), back up the original APK to
the PC first, manage mod-folder files, collect logs, write the safe-mode flag.

### 3. Catnip-bridge (C# MelonLoader mod inside the game)

**Revised after P0 recon (see "P0 recon results" below).** The Quest build ships the
complete PC mod loader; it is only starved of inputs by two platform-service stubs. So
the bridge *feeds* the game's own loader rather than reimplementing it:

1. Harmony-patch `AbstractServices.GetModSource()` to return `ModSourceEnum.Local` and
   `AbstractServices.GetModFolders()` to return the catnip mods directory. The game's
   `ModManager.CheckAndLoadMods` → `LoadMod` → `LoadModAssetBundles` path then runs
   unmodified, including shader replacement, prefab wiring, and module registration.
2. Supply the managed side ourselves: `Mod.LoadModAssemblies()` cannot work under
   IL2CPP (AOT, no JIT to execute a mod DLL), so the bridge injects each module's
   component types via Il2CppInterop `ClassInjector` and neutralises the game's own
   assembly-loading call so it cannot abort the load.
3. Reattach scripts per the sidecar manifest (see "Script reattachment").
4. Isolation: each package's load is wrapped so one bad mod is skipped and reported,
   never a crash loop. A safe-mode flag file skips all mods.

Restoring the mod sources is expected to re-enable the in-game mod UI as a side
effect, since `ShouldShowModBrochure()` gates on `ModsFound()`, which is false today
purely because no mod source exists.

### 4. Conversion pipeline + mod repository (offline/CI)

Tooling around the official ModKit Unity project. Per module: fetch the open-source
repo, rebuild asset bundles targeting Android, recompile module C# against the
Il2CppInterop-generated interop assemblies, generate the sidecar manifest, emit a
versioned `.catmod`, publish to a GitHub-hosted repo with a static `index.json`
(GitHub Pages) that the web app reads.

## `.catmod` package format

Zip containing:

- `manifest.json` — id, name, version, author, module type (v1: regular only;
  "needy" value reserved for post-v1), target game version(s), dependencies,
  manual URL
- `module.bundle` — Android AssetBundle
- `Module.dll` — recompiled managed code
- `sidecar.json` — script-reattachment manifest (see below)
- `cover.png`

## Script reattachment (the R&D core)

IL2CPP cannot resolve MonoBehaviours serialized in an asset bundle when the scripts
live in a managed mod DLL. Solution split across build time and runtime:

- **Build time (converter, in Unity editor):** walk each module prefab; strip every
  custom MonoBehaviour; record into `sidecar.json` the component type, GameObject
  path, and all serialized field values, with Unity object references recorded as
  bundle-asset paths / prefab-internal paths. Unity-internal and ModKit (KM*)
  components remain in the bundle untouched — those types exist in the game binary.
- **Runtime (bridge):** instantiate the prefab, then replay the sidecar:
  `AddComponent` each ClassInjector-injected type and restore fields via reflection,
  resolving recorded references back to loaded assets/objects.

Known risks: field types not covered by the restore logic (mitigated by a "torture
module" test fixture covering every serialized field type), execution-order
differences vs. serialized wake-up, and Il2CppInterop compatibility with the game's
Unity version (checked in Phase 0).

## Error handling & safety

- **Version pinning:** repo index declares compatible game version(s) per mod; the
  web app refuses unverifiable combinations; game updates prompt a re-patch flow.
- **Reversibility:** APK backup before reinstall; "Restore stock game" is a
  first-class button.
- **Diagnosability:** MelonLoader logs on-device; one-click log download in the web
  app from day one.
- **Blast-radius control:** per-mod load isolation + safe mode (above).

## Testing

- Converter: unit tests for prefab walking and sidecar generation against fixture
  modules.
- Bridge: field-restore logic exercised by the torture module.
- End-to-end: scripted on-device smoke test — install starter pack, launch, pull
  logs over adb, assert every module registered.
- Every phase ends with a defined on-device checkpoint.

## Phases

- **P0 — Recon (go/no-go):** pull APK; dump with Cpp2IL/Il2CppDumper; confirm Unity
  and IL2CPP metadata versions; confirm the game's mod-manager code exists in the
  Quest build; boot MelonLoader Android on it. Requires the user at their PC with
  the Quest. Outcome decides MelonLoader vs. fallback runtime.
- **P1 — Hello world:** trivial MelonMod logs from inside KTaNE on the headset.
- **P2 — First module (the milestone):** one hand-converted open-source module
  playable in Free Play. Proves DLL load, class injection, bundle load, sidecar
  replay, and game registration end-to-end.
- **P3 — Converter + starter pack:** automate P2's manual steps; publish 5–15
  modules to the repo.
- **P4 — Web app:** MBF-style patch + install experience replacing dev scripts.
- **P5 — Polish / community release:** only if the user opts to ship publicly
  (adds distribution, support, and maintenance considerations).

## P0 recon results (2026-07-26) — GO

Performed against the installed Quest build (v87 / 1.10.15) on a Quest 3, using
Cpp2IL (`diffable-cs` + `isil`) plus live `adb logcat` observation.

**Environment (confirmed):** Unity 2022.3.62f3, IL2CPP, arm64-v8a only, stripping
enabled, Android 14. Persistent path is
`/sdcard/Android/data/com.steelcrategames.keeptalkingandnobodyexplodes/files`, and
note it is **case-insensitive** (`mods` and `Mods` are one directory).

**The mod system is present, not stripped.** `Assembly-CSharp` contains the full PC
loader — `ModManager` (`CheckAndLoadMods`, `LoadMod`, `LoadModAssetBundles`,
`AddModContent`, `GetModPathsFromFolder`), `Mod` (`LoadBundle`, `AddModTypes`,
`ReplaceShaders`, `AddMissions`), `ModInfo`, `ModSourceEnum { Invalid, Local,
SteamWorkshop }`, the whole `ModManager*` UI family, and `KMFramework.dll` as its own
assembly. The device even writes `modSettings.xml` (`<DisabledModPaths />`) at
`files/`.

**Why nothing loads — the entire gate is two stubs.** Neither `ServicesOculus` nor
`ServicesAndroid` overrides them, and no other type in the binary does either:

| Method | Quest behaviour (from ISIL) | Needs to be |
| --- | --- | --- |
| `AbstractServices.GetModSource()` | `Move W0, W31; Return` — returns `0` = `Invalid` | `Local` (1) |
| `AbstractServices.GetModFolders()` | allocates and returns an empty `List<string>` | the catnip mods dir |

Downstream consequences observed live: a probe mod planted at `files/mods/CatnipProbe`
was never read; a full clean boot into gameplay produced no mod phase between the
title scene and the setup room; and no mod UI appears in any binder or the freeplay
suitcase — consistent with `ShouldShowModBrochure()` gating on `ModsFound()`.

**Also learned:**

- Mods do **not** load at boot in the shipping path. The only real caller of
  `CheckAndLoadMods` is `ModManagerState.LoadModsAndShowManualInstructions` (the
  in-game Mod Manager screen, reachable from `SetupMenuPage`/`SetupRoom`); the other
  caller, `BrianTestLoadingManager`, is a self-referential dev harness.
- The game routes its own logging through log4net, which throws on Android
  (`ConfigurationManager` unsupported), so **absence of mod lines in logcat is weak
  evidence** — prefer behavioural probes over log greps.
- The game pauses immediately on `HMDUnmounted`, so any on-device test needs the
  headset actually worn or it silently proves nothing.
- Cpp2IL `dll_il_recovery` yields `throw null` bodies for these methods; the `isil`
  output is what carries real instruction-level behaviour on AOT arm64.

**Still unproven (needs hardware):** MelonLoader Android booting on Unity 2022.3.62f3
IL2CPP arm64, and the script-reattachment core.

## Installer form factor — decided 2026-07-26

**v1 stays the PC web app** (WebUSB + ADB), as originally chosen. P0 changed nothing
about the intended end-user experience: plug in the Quest, open the site, click patch,
pick mods, install. All of the complexity found during recon — the two service stubs,
the loader deadlock, the runtime choice — is builder-side and invisible to users.

**Bonus from P0:** restoring the mod sources should also re-enable KTaNE's own in-game
Mod Manager (it hides itself only because `ModsFound()` is false), giving in-headset
enable/disable for free.

**On a Quest-only (PC-free) installer** — possible but deliberately deferred. Precedent
exists: BMBF was an on-device patcher, and LemonLoader already ships
`com.lavagang.melonloader.installer.apk`. The two halves differ sharply in difficulty:

- *Patching the game* is hard on-device — needs `REQUEST_INSTALL_PACKAGES`, a system
  install dialog rendered as a 2D panel in VR, and an uninstall first (signature
  changes), which wipes save data unless the app backs it up and restores it.
- *Installing mods* is trivial on-device — a `.catmod` is a file copied into a folder.

Since patching is once-per-game-update and installing mods is the recurring action, the
realistic target is **PC once, Quest forever after**. Note that even a fully on-device
catnip needs a PC or SideQuest to bootstrap its own APK, so "never touch a PC" is not
honestly reachable. Nothing in the `.catmod` format, the index, or the bridge assumes
*who* copies the files, so an on-device front-end can be added later without redoing the
foundation. Revisit after P2, when we know how often repatching is actually needed.

## Scope: game provenance

catnip patches whichever copy of the game is installed; it does not inspect provenance.
The project does **not** add support, compatibility work, or testing for pirated
repacks, and does not advertise such support.

There is also a hard technical reason to avoid them: the VRP repack used during early
recon injects `libfrda.so` (Frida) into the process, which collides with MelonLoader's
own dobby hooks and is the leading unexplained suspect for the P1 deadlock. **Always
develop and test against a legitimately owned, unmodified build** — repacks confound
every result.

## Carried-forward constraints (from the Core packaging slice)

The first implementation slice (`Catnip.Core` + `catnip-repo`, plan
`2026-07-25-catnip-core-packaging.md`) surfaced decisions that bind later plans.
Recorded here because they outlive that plan's working notes.

**Binding on the deploy/agent task:**

- Do NOT extract a `.catmod` with a naive extract-all loop. Extract only the five
  known entry names, by name, to fixed destinations. `CatmodPackage` now enforces
  an entry allowlist at validation time, so a hostile name cannot reach the
  device — but the extractor must not reintroduce the hole.

**Binding on the converter plan:**

- Decide `Pack` byte-reproducibility *before* any CI publishes packages.
  `CreateEntryFromFile` stamps source mtimes into the zip, so today every rebuild
  of an unchanged module yields a different `sha256` and churns the repo index.
- A sidecar validator is still owed: `SidecarComponent.Id` uniqueness,
  `SidecarComponentRef.ComponentId` resolvability, and detection of a `value` key
  that is *absent* rather than explicitly null (`NullValueHandling.Include`
  governs nulls, not missing members). The shape-only model cannot catch these,
  and a converter emitting duplicate or dangling ids misresolves silently at
  runtime.
- `SidecarFieldKind` is a closed wire format: `StringEnumConverter` throws on an
  unrecognized name. Members may be appended, never reordered or renamed, and
  `Null` must stay first. `sidecar.json`'s `schemaVersion` is the escape hatch and
  is enforced on read.

**Binding on the installer plan:**

- `index.json` publishes `hasCover` as a boolean but no way to *fetch* the cover,
  because this slice publishes no extracted assets. Add a URL or an extraction
  endpoint when the installer needs thumbnails.
- The index's JSON wire names are pinned by golden-file tests in
  `Catnip.Core.Tests`. A rename breaks every installer in the field and produces
  no compile error in this repo — change them only with a coordinated
  `schemaVersion` bump.

**Engineering notes:**

- First follow-up task: extract the CLI body into
  `RepoToolRunner.Run(RepoToolArgs, TextWriter, TextWriter) : int` in Core.
  `Program.cs` has six catch clauses with zero automated coverage; arg parsing is
  already in Core and well tested.
- If CI is added it must be Windows-hosted, or the three `WindowsOnlyFact` tests
  silently report Skipped and the pack-cleanup coverage evaporates.
- Restoring a file from a backup restores its old mtime, so MSBuild may skip the
  rebuild and run tests against a stale assembly. Any revert-and-verify check must
  touch the file or build `--no-incremental`.
