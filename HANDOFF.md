# HANDOFF — catnip

**Last session:** 2026-07-25 → 2026-07-26
**State:** P0 recon complete (GO). Core packaging slice built and merged. MelonLoader
boots on the headset but deadlocks before mod loading — that is the open problem.

Read `CLAUDE.md` first for constraints and device gotchas. This file is *what happened
and what to do next*.

---

## The goal

Run existing community KTaNE modules on Meta Quest. Community modules are PC C# +
Unity asset bundles; the Quest build is IL2CPP/arm64. Personal use first — see the
scope note at the end.

## What is built and merged

`Catnip.Core` (netstandard2.0) + `catnip-repo` (net8.0 CLI). 139 tests, clean build.

- `.catmod` package format — zip read/write, entry allowlist, bounded reads against
  decompression bombs, single-handle SHA-256 (no TOCTOU between validate and hash)
- `.catmod` extraction onto a device folder — `CatmodPackage.Extract` writes only the
  five allowlisted names, by name, from the same archive handle it validated; a tampered
  package writes nothing at all (the install step, needed by whichever loader wins)
- Sidecar script-reattachment model — the format that records MonoBehaviours stripped
  from prefabs at build time for replay at runtime
- `SidecarValidator` — enforces the model's invariants (component ids present + unique,
  every ComponentRef resolves, array/elementKind rules) at pack and install time, so a
  broken sidecar fails on the PC rather than inside the bridge on the headset
- Manifest validation, repo index builder, golden-JSON wire-name tests

This slice is runtime-agnostic: it survives whichever loader we end up using.

## Converter track (started 2026-07-26, parallel to the loader question)

Off-device work on the conversion pipeline, which is mostly loader-invariant. Two design
docs, both grounded in the actual ModKit source (cloned to `external/ktanemodkit`, the
maintained Qkrisi fork, git-ignored):

- `docs/superpowers/specs/2026-07-26-catnip-modkit-toolchain-findings.md` — the facts. The
  headline: the ModKit is Unity **2017.4.22f1** and builds **Standalone-only** bundles; the
  Quest is 2022.3.62f3/IL2CPP/arm64. Two version gaps to bridge. Also records the game's
  on-disk mod layout (`mod.bundle` + `modInfo.json`) and how it maps to catnip's names.
- `docs/superpowers/plans/2026-07-26-catnip-converter-plan.md` — the staged plan. Fork the
  ModKit's `AssetBundler`, insert a strip+sidecar pre-pass before `BuildAssetBundles`,
  switch the hardcoded Standalone target to `BuildTarget.Android`, emit a `.catmod` via
  `Catnip.Core`. Splits the buildable-now half (Android bundle + sidecar) from the
  loader-dependent `Module.dll` interop recompile (deferred).

**Next converter step is Unity-gated, not headset-gated:** Spike 0 (does a trivial prefab
build to an Android bundle on 2022.3.62f3 at all) needs Unity installed. Spikes 1-2 also
need one simple open-source module cloned into `external/`. In-game validation (P2) still
needs the headset + a working loader.

## P0 recon results — the important finding

Performed against the installed Quest build (v87 / 1.10.15) on a Quest 3 using Cpp2IL
plus live device observation. Full detail is in
`docs/superpowers/specs/2026-07-25-catnip-ktane-quest-modding-design.md`.

**KTaNE's mod system is fully present in the Quest build — not stripped.** `ModManager`
(`CheckAndLoadMods`, `LoadMod`, `LoadModAssetBundles`), `Mod` (`LoadBundle`,
`AddModTypes`, `ReplaceShaders`), the whole `ModManager*` UI family, and
`KMFramework.dll` are all there. The device even writes `modSettings.xml`.

**The entire gate is two platform-service stubs.** Neither `ServicesOculus` nor
`ServicesAndroid` overrides them, and nothing else in the binary does:

| Method | Quest behaviour (verified in ISIL) | Needs to be |
| --- | --- | --- |
| `AbstractServices.GetModSource()` | `Move W0, W31; Return` → `0` = `Invalid` | `Local` (1) |
| `AbstractServices.GetModFolders()` | allocates and returns an empty `List<string>` | our mods dir |

Everything downstream is intact. This is why a planted probe mod was never read, why a
clean boot shows no mod phase, and why **no mod UI appears in any binder** —
`ShouldShowModBrochure()` gates on `ModsFound()`. One root cause, three symptoms.

**Consequence for the design:** the bridge should *feed* the game's own loader via two
Harmony patches rather than reimplement it. That deletes a large chunk of planned work.

Also learned: mods do **not** load at boot. The only real caller of `CheckAndLoadMods`
is `ModManagerState.LoadModsAndShowManualInstructions` (the in-game Mod Manager
screen); the other caller is a dev harness (`BrianTestLoadingManager`).

## Where we got stuck

LemonLoader (MelonLoader's Android fork) **does boot inside KTaNE on the Quest**:

```
MelonLoader v0.6.5 Open-Beta · OS: Android 14
Game Type: Il2cpp · Unity Version: 2022.3.62f3 · Runtime Type: net8
Preferences Loaded! · Loading UserLibs... · 0 Plugins loaded.
```

Then it **hard-deadlocks** — 0% CPU, ~8.5s total CPU time, frozen indefinitely. Log
stops at `0 Plugins loaded.` and never reaches mod loading.

Per `Core.Initialize()`, the next steps are `MelonHarmonyEarlyInit` →
`OnPreInitialization` → return → `PreStart()` → `PreSetup()` →
`Il2CppAssemblyGenerator.Run()`. That method's first action after `MelonModule.Load` is
to log `"Loading Il2CppAssemblyGenerator..."` — **which never prints**. So the hang is
in the trailing events of `Initialize()` or inside `MelonModule.Load`.

Two errors precede it, both caught and logged:

1. `DotnetAssemblyLoadContextFix.Install()` → `NullReferenceException: Null method for MelonLoader`
2. `Il2CppInteropFixes.Install()` → `MissingMethodException: Il2CppInterop.Runtime.Injection.RegisterTypeOptions.set_LogSuccess(bool)`

**#2 is a confirmed ABI mismatch inside the shipped bundle.** `LogSuccess` exists but is
declared `init`-only, which emits `set_LogSuccess` with a `modreq(IsExternalInit)`, so a
plain-setter lookup misses. MelonLoader's fixes were compiled against a different
Il2CppInterop than the one it ships. This matters beyond the hang: `RegisterTypeOptions`
belongs to **ClassInjector**, the API we need for injecting module types.

**Why:** the newest LemonLoader release is **0.6.5.1 (2025-03-14)**, but the repo has
later unreleased commits ("0.6.6 Fixes", "Fix SSL certificates", "Update AsmResolver")
and a *"Delete workflows"* commit, so there are no CI artifacts either. We are running a
binary ~16 months behind its own source, whose Android support the official wiki calls
*"a work in progress… use with caution."* The patching itself was clean — this is not a
mistake in how it was applied.

## Decision for next session: option 2, then option 3

Agreed with the user, with reasoning worth preserving:

1. **Briefly debug the 0.6.5.1 deadlock** — get native thread backtraces and pinpoint
   where it blocks. Timebox it. The goal is a verdict: small fixable bug, or structural.
2. **If structural, switch to the Scotland2 fallback** (Approach C in the design doc).

**Building LemonLoader from source was explicitly rejected**, and the reason should
survive: it would mean maintaining forks of MonoMod, Il2CppInterop, HarmonyX *and* a
custom .NET runtime for linux-bionic. That cost recurs on every future update — a
maintenance nightmare, not a one-time expense.

P0 improved option 3's odds: because the game's own loader handles bundles, shaders,
prefab wiring, and registration, the two service stubs could plausibly be patched with a
**native** hook, shrinking what needs a managed runtime at all.

## Concrete next steps

> These are operationalised as a step-by-step checklist in
> `docs/superpowers/plans/2026-07-26-catnip-clean-build-experiment.md` — start there.
> It resolves the deadlock question by ruling out the Frida/dobby collision first (step 2
> below), and specifies obtaining a *clean* store APK rather than the VRP repack that the
> "restore stock game" note under Device state points at.

1. Restart the patched game, then capture native backtraces of the hung process
   (49 threads) to find the blocking frame. `debuggerd -b <pid>` if permitted, otherwise
   thread `stat`/`wchan` via `/proc/<pid>/task/*`. Determine whether it blocks on a lock,
   a synchronous network call, or the `libfrda` Frida hooks the base APK already injects.
2. **Do this before the deep debugging — it may answer everything in one step.** The base
   APK used for all testing so far is a VRP repack containing `libfrda.so` +
   `libscript.so` (Frida injection). MelonLoader injects its own hooks via dobby. **Two
   hooking frameworks in one process is a classic deadlock source, and it was never
   ruled out** — so every result from the patched-build session is confounded by it.
   The user owns the game legitimately; installing the clean store build and patching
   *that* is the single cleanest experiment available. If MelonLoader boots on a clean
   build, the bug is found immediately and the thread-backtrace work is unnecessary.
3. If structural → Scotland2 fallback; start by proving a native hook can make
   `GetModSource()` return `Local` and `GetModFolders()` return a real path, then see
   whether the game's own loader picks up a mod folder.
4. Whatever the runtime, the bridge still needs a managed story for module C#:
   `Mod.LoadModAssemblies()` cannot work under IL2CPP (AOT, no JIT), so module types
   must be injected and the game's own assembly-load call neutralised.

## Device / environment state

- Quest 3, Android 14, developer mode on, connected over USB.
- **The headset currently has the MelonLoader-patched build installed** (it hangs at
  load). To restore the stock game: `adb uninstall com.steelcrategames.keeptalkingandnobodyexplodes`
  then install `C:\RSL\Rookie\Keep Talking and Nobody Explodes v87+1.10.15 -VRP\com.steelcrategames.keeptalkingandnobodyexplodes.apk`.
- Save data backed up to `backups/ktane-savedata-2026-07-26/` (git-ignored). Restore by
  pushing the XMLs back to `/sdcard/Android/data/<pkg>/files/`.
- A probe mod may remain at `.../files/mods/CatnipProbe` — harmless.
- Patching recipe that worked: LemonLoader's `MelonLoader.Installer.Core.dll` driven
  headlessly (the shipped installer is a MAUI GUI). Unity deps for **2022.3.62** exist at
  `LavaGang/MelonLoader.UnityDependencies`.

## Mod sourcing (settled, no action needed yet)

- Steam Workshop binaries are **unusable** — PC asset bundles will not load on Android.
  Everything must be rebuilt from source. This is physics, not licensing.
- Source is abundant and machine-readable: `ktane.timwi.de/json/raw` indexes 2,477
  modules (2,340 with `SourceUrl`), and `github.com/KtaneModules` mirrors ~2,097 repos.
- **Licensing blocks public redistribution:** only 37 of 2,477 declare a license, and a
  400-repo sample found 399 with none (no license = all rights reserved).
- Plan: personal use first, prove the concept, *then* one conversation with the KTaNE
  community about republishing — not 2,400 individual asks. The user's reasoning: you
  can't ask for permission for something unproven, and you can't prove it without
  testing privately first.
