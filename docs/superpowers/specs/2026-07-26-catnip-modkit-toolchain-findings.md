# ModKit / Unity Toolchain — Research Findings (2026-07-26)

Reference facts for building the conversion pipeline, gathered from the official and
community ModKit repos, their wikis, and Unity release data. Confidence is noted per
item; sources at the end. This exists because the converter's Unity setup is far bigger
than "install the ModKit" — the finding below reshapes the whole conversion plan.

## The headline: two version gaps the converter must bridge

The Quest runtime is **Unity 2022.3.62f3, IL2CPP, arm64-v8a, Android** (P0 recon). The
ModKit is not close to that on either axis:

1. **Editor version.** Both `keeptalkinggame/ktanemodkit` and the maintained fork
   `Qkrisi/ktanemodkit` pin **Unity 2017.4.22f1** (`ProjectSettings/ProjectVersion.txt`,
   confirmed directly). Neither has moved toward 2022.3. That is a ~5-year, multi-major
   jump with the usual API/serialization breakage. **HIGH confidence.**
2. **Build target.** The ModKit's `AssetBundler.cs` hardcodes `BuildTarget.StandaloneWindows`
   (and `StandaloneOSX` on Mac). **Android appears nowhere.** Unity asset bundles are
   platform-specific *and* not cross-major, so an existing Standalone `mod.bundle` cannot
   load in the Quest's Android IL2CPP player — rebuilding from source is mandatory, and it
   must be rebuilt for `BuildTarget.Android` on a 2022.3.62f3 editor. **HIGH confidence.**

There is **no documented precedent for KTaNE asset-bundle mods on Quest/Android**; the
studio's position is that modding is desktop-only. So catnip is off the map here —
expect to discover the real blockers empirically. **MEDIUM-HIGH confidence.**

## The ModKit repos

- Official: `github.com/keeptalkinggame/ktanemodkit` — frozen (last code push 2021-06-28).
- Maintained fork: `github.com/Qkrisi/ktanemodkit` — its README says the official kit is
  done and this fork is the one that gets updates (last code push 2026-04-06). Richer wiki.
  **Use this fork as the reference.** Distribution is by clone; no tagged releases surfaced.

## How the ModKit builds a module (the process to fork)

- Menu: **"Keep Talking ModKit" → "Build AssetBundle"**.
- Code: `Assets/Editor/Scripts/AssetBundler.cs` (core), with `ModConfig.cs`,
  `ModKitSettingsEditor.cs`, `KMModuleEditor.cs`. It compiles the module's C# into one
  named assembly, then packages assets tagged with the `mod.bundle` AssetBundle name via
  `BuildAssetBundles(...)` with `CollectDependencies`.
- **We fork/replace this build path to pass `BuildTarget.Android`.** This is the concrete
  seam for the Android rebuild.

## Output layout — what the game's ModManager consumes

Build output lands in `builds/{ModID}/`, copied into the game's `mods/` directory. Files:

- **`mod.bundle`** — the AssetBundle (fixed name; prefabs must carry the `mod.bundle`
  AssetBundle tag to be included).
- **`modInfo.json`** — the manifest. Fields (all camelCase, from `ModConfig.cs`):
  `id`, `title`, `author`, `description`, `version`, `unityVersion`. `unityVersion` is
  auto-filled from `Application.unityVersion` at build (will read the *build* editor's
  version — override it to reflect reality if a loader ever checks it).
- **`{ModID}.dll`** and **`Newtonsoft.Json.dll`** alongside; optional `previewImage.png`,
  `modSettings.json`, PDF manuals under a `Manual/` folder, plugin DLLs from `Assets/Plugins`.

Confidence: **HIGH on the file set** (derived from the authoritative build source). A prose
ModManager spec of required-vs-optional files could not be independently fetched — treat the
minimum as `mod.bundle` + `modInfo.json` + the module DLL pending on-device confirmation.

### Consequence for catnip's on-device layout (connects to `CatmodPackage.Extract`)

catnip's `.catmod` uses its own names (`module.bundle`, `manifest.json`, `Module.dll`,
`sidecar.json`). The game's loader expects **`mod.bundle` + `modInfo.json`**. So whatever
lands a mod on the device must **map catnip names → game names** — `module.bundle` →
`mod.bundle`, and synthesize `modInfo.json` from `manifest.json` (`id/title/author/
description/version/unityVersion`). This is exactly the downstream rename `Extract` was
kept "dumb" to avoid guessing; now the target is known. It is still worth confirming the
Quest `ModManager.GetModPathsFromFolder`/`LoadBundle` filename expectations against the
binary before committing the mapping. **Under IL2CPP the `{ModID}.dll` is NOT loaded by the
game** — the bridge injects module types and replays the sidecar — so the on-device layout
is bundle + synthesized modInfo, not the ModKit's DLL-bearing output verbatim.

## KMFramework

- Shipped as a prebuilt managed **`KMFramework.dll`** in the ModKit (plain DLL reference,
  no asmdef). Source: `github.com/qkrisi/ktanemodframework`.
- Key public types a module uses: `KMBombModule`, `KMNeedyModule`, `KMSelectable`,
  `KMHighlightable`, `KMStatusLightParent`, `KMBombInfo`, `KMAudio`, `KMBossModule`.
- These KM* component types **exist in the Quest binary** (P0 recon found `KMFramework.dll`
  present), so they stay in the bundle and bind to the game's own types — only the module's
  **custom** MonoBehaviours are stripped and replayed via the sidecar. That is the design's
  "ModKit (KM*) components remain in the bundle untouched" invariant, now sourced.
- **Open risk:** the shipped `KMFramework.dll` is built against 2017.4 `UnityEngine`
  (which was later split into modules). It may not bind cleanly in a 2022.3 editor; rebuilding
  it from `qkrisi/ktanemodframework` for 2022.3 may be required. Part of the toolchain spike.

## Unity 2022.3.62f3

Real LTS patch, released 2025-10-28 (changeset `96770f904ca7`), installable via Unity Hub /
the download archive. Android needs **Android Build Support** + **Android SDK & NDK Tools**
+ **OpenJDK**. For the Quest target set **Scripting Backend = IL2CPP**, **Target
Architecture = ARM64** (Mono has no arm64; IL2CPP + NDK required). Hub's bundled Android
modules for this version pin matched NDK/JDK. **HIGH confidence.**

## Bottom line for the conversion plan

1. **Rebuild, never repackage** — existing Standalone bundles can't load on Android.
2. **Do not fight a 2017.4 → 2022.3 in-place project upgrade.** Strongly consider a **fresh
   2022.3.62f3 project** that pulls in only `KMFramework.dll` (rebuilt if needed), the
   module's source (prefabs + scripts), and a **custom Android AssetBundle build script** —
   likely more tractable than upgrading the ModKit project across five years.
3. **Prove the toolchain before automating it:** the first spike is "build *one* module's
   prefab into a 2022.3.62f3 `BuildTarget.Android` bundle at all," which surfaces the
   KMFramework-binding and IL2CPP-asmdef blockers cheaply. PC-only; no headset needed.
4. **End-to-end validation still needs the headset + a working loader** (P2). Toolchain
   build-out is PC-only progress with in-game proof deferred.

## Sources

- Official ModKit: github.com/keeptalkinggame/ktanemodkit — ProjectVersion + `Assets/Editor/Scripts/AssetBundler.cs` + `ModConfig.cs` + Getting-Started wiki
- Maintained fork: github.com/Qkrisi/ktanemodkit (+ KMFramework wiki)
- KMFramework source: github.com/qkrisi/ktanemodframework (orig keeptalkinggame/ktanemodframework)
- Unity 2022.3.62f3 LTS release notes (mirror) + unity.com/releases/editor/archive
- Unity Android SDK/NDK/OpenJDK + IL2CPP/arm64 setup: docs.unity3d.com Android manual

Uncertainty flags: no tagged releases confirmed for either ModKit repo; the ModManager
required-vs-optional file contract is derived from build source, not a prose spec; Unity.com
pages 403'd the fetcher, so Unity version facts come from the search index + a release-notes
mirror (version itself not in doubt).
