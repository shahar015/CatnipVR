# Conversion Pipeline — Implementation Plan

Grounded in the actual ModKit source (`external/ktanemodkit`, the maintained Qkrisi fork,
Unity 2017.4.22f1) read on 2026-07-26, and the `Catnip.Core` `.catmod`/sidecar model.
Read `docs/superpowers/specs/2026-07-26-catnip-modkit-toolchain-findings.md` (the facts)
and the design spec's "Script reattachment" section first.

## Goal

Turn one open-source KTaNE module's Unity source into a `.catmod` whose `module.bundle`
loads on the **Quest** (Unity 2022.3.62f3 / IL2CPP / arm64 / Android) and whose
`sidecar.json` lets the bridge reattach the stripped custom scripts at runtime.

## The invariant / loader-dependent split (why this is worth doing before the headset)

The converter produces two things; only one depends on the unresolved loader question:

- **Loader-invariant, buildable + unit-testable now (PC-only):** the Android `module.bundle`
  (custom scripts stripped, `KM*` components kept) and `sidecar.json`. Nothing here knows
  or cares whether MelonLoader or Scotland2 hosts the bridge.
- **Loader-dependent, deferred:** recompiling the module's C# (`{ModID}.dll` → `Module.dll`)
  against the **Il2CppInterop-generated interop assemblies**, which only exist once a loader
  boots on-device. The bundle+sidecar do not block on it, so we build them first.

**End-to-end validation** ("a converted module loads and registers in KTaNE on Quest" — the
P2 milestone) needs the headset **and** a working loader. Everything below is PC-only build
progress with in-game proof deferred; each step is tagged accordingly.

## What the ModKit build actually does (the pipeline we fork)

From `Assets/Editor/Scripts/AssetBundler.cs`:

1. Rewrites module MonoScripts to reference the mod assembly `{ModID}.dll` (not
   `Assembly-CSharp`), compiles the module C# into `{ModID}.dll`.
2. Copies managed plugins from `Assets/Plugins`, **excluding** assemblies already in KTaNE
   (`KMFramework.dll`, `Newtonsoft.Json.dll`, `0Harmony.dll`, …).
3. Writes `modInfo.json` (`ModConfig.ToJson()`: `id/title/author/description/version/
   unityVersion`).
4. `BuildPipeline.BuildAssetBundles(TEMP, Deterministic|CollectDependencies, target)` where
   **`target` is hardcoded to `StandaloneWindows`/`StandaloneOSX`** (lines 72-80) — the
   single Android seam.
5. Copies the `mod.bundle` file to `build/{ModID}/`.

`UpdateMaterialInfo()` also stamps `KMMaterialInfo` (shader names) for the game's runtime
shader replacement, and warns on non-whitelisted shaders — relevant, see risks.

## The catnip converter = this pipeline, forked, plus a strip+sidecar pre-pass

Insert between step 3 and 4, and change step 4's target:

**A. Sidecar pre-pass (the R&D core), before building the bundle:**
For each prefab tagged `mod.bundle`, on a *working copy* of the prefab:
1. Enumerate components. Classify each as **keep** (Unity built-in, or a `KM*`/ModKit type
   that exists in the game binary — P0 confirmed `KMFramework.dll` is present on Quest) or
   **strip** (a custom MonoBehaviour whose type lives in the module assembly `{ModID}`).
2. For each strip target: record a `SidecarComponent` (id, `gameObjectPath`, `typeName`,
   `enabled`, and each serialized field per the field-encoding contract) into the
   `SidecarManifest`, then remove the component from the working-copy prefab.
3. Build the bundle from the working copies, so the shipped bundle has the GameObjects
   **without** the custom scripts (no dangling `{ModID}` MonoScript references), while the
   `KM*` components remain and bind to the game's own `KMFramework` at load.

Encode field values per
`docs/superpowers/specs/2026-07-26-catnip-sidecar-field-encoding-contract.md`; resolve
`UnityEngine.Object` references to `AssetRef` / `ObjectPath` / `ComponentRef` there.

**B. Android target:** replace the `target` property with `BuildTarget.Android`; switch the
active build target (`EditorUserBuildSettings.SwitchActiveBuildTarget`), and set
`PlayerSettings` scripting backend IL2CPP + `ARM64` to match the Quest runtime. Confirm
`CollectDependencies` semantics on 2022.3 (the flag is deprecated; the ModKit already
suppresses the warning).

**C. Emit the `.catmod`:** feed the outputs into `Catnip.Core.CatmodPackage.Pack` —
`module.bundle` (the built bundle), `sidecar.json` (from the pre-pass), `manifest.json`
(catnip's richer `CatmodManifest`, not the ModKit's `modInfo.json` — the on-device agent
synthesizes `modInfo.json` from it), `Module.dll` (deferred; the interop-recompiled DLL),
optional `cover.png`. `Pack` already validates manifest + sidecar, closing the loop with the
code already built.

## The version-jump decision — resolve with a spike, do not assume

The ModKit is Unity **2017.4.22f1**; we need **2022.3.62f3**. Two paths:

- **(a) Upgrade the clone in place** — open `external/ktanemodkit` in 2022.3.62f3 and let
  Unity migrate it. Keeps the assembly-naming, shader/material, exclusion logic. Risk: the
  MSBuild path (hardcoded MSBuild 14.0) and `ModkitCompiler` may break; API drift.
- **(b) Fresh minimal 2022.3 project** — a clean project with `KMFramework.dll`, the module
  source, and a from-scratch Android bundler. Avoids migrating cruft; reimplements less than
  it looks (the core is `tag assets "mod.bundle"` + `BuildAssetBundles(..., Android)`).

**Spike 0 decides it:** open the clone in 2022.3.62f3, attempt a stock `Build AssetBundle`,
and see what breaks. Cheap, and it also flushes out the `KMFramework.dll` binding risk below.

## Staged plan

- **Spike 0 — toolchain reality check** *(PC-only)*: Unity 2022.3.62f3 opens the ModKit
  clone (or a fresh project); a trivial prefab tagged `mod.bundle` builds to an **Android**
  bundle at all. Decides upgrade-vs-fresh and surfaces `KMFramework`/IL2CPP blockers.
- **Spike 1 — sidecar generation** *(PC-only, unit-testable)*: the strip+record pre-pass on
  a real simple module's prefab; assert the emitted `sidecar.json` validates
  (`SidecarValidator`) and captures every serialized field (the torture-module fixture from
  the encoding-contract doc is the acceptance test).
- **Spike 2 — `.catmod` emission** *(PC-only)*: wire A+B+C so one module yields a validated
  `.catmod`. Everything except `Module.dll` (deferred) is real.
- **P2 gate — in-game** *(needs headset + working loader)*: the bundle loads, types inject,
  sidecar replays, module registers in Free Play. Deferred until the deadlock is resolved.

## What we need on disk / installed

- Unity **2022.3.62f3** + Android Build Support (SDK/NDK/OpenJDK) — downloading now.
- `external/ktanemodkit` — cloned (done).
- **One simple open-source module's source** to convert — pick a minimal regular module
  (few custom scripts, no custom shaders) from `github.com/KtaneModules`. Clone into
  `external/` so it is readable and git-ignored. Needed for Spikes 1-2.

## Open risks (each is a spike output, not an assumption)

1. **`KMFramework.dll` binds under 2022.3?** It is built against 2017.4 `UnityEngine`
   (later split into modules). If it fails to load in-editor, rebuild it from
   `qkrisi/ktanemodframework` for 2022.3. (Spike 0.)
2. **Shaders.** The ModKit whitelists specific `KT/*` and mobile shaders; custom/Standard
   shaders "break on game update requiring rebuild." A converted module must resolve to
   shaders present on the Quest build — pick a first module that uses only whitelisted ones.
3. **IL2CPP AssetBundle compatibility.** A 2022.3 Android bundle must actually load in the
   Quest's 2022.3.62f3 IL2CPP player — same minor, so expected to work, but unproven until P2.
4. **The `Module.dll` interop recompile is loader-dependent** and cannot be done or tested
   until a loader boots on-device. The bundle+sidecar are built without it; it is a separate
   later workstream, not part of Spikes 0-2.

## Guardrails

- Personal-use scope only (design spec's provenance/redistribution note). The converted
  outputs and `external/` module checkouts are not committed or published here.
- Match `Catnip.Core` wire names exactly when writing `sidecar.json` — golden tests pin them.
