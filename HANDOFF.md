# HANDOFF — catnip

**Last session:** 2026-07-27
**State:** P0 recon complete (GO). Core packaging slice built and merged (139 tests green).

**This session, in one paragraph:** ran the pending no-op experiment → **clean negative**
(MelonLoader deadlocks even with both fixes disabled). Then, designing the Scotland2 pivot,
a "will this pay off?" decomposition surfaced **gate 4**: running a module's C# logic under
IL2CPP requires a *hosted managed runtime + Il2CppInterop ClassInjector* — which is exactly
MelonLoader's architecture, and exactly the layer that deadlocked. Scotland2's native hook
solves only the *easy* loader gates (1–3) and leaves gate 4's managed stack to be rebuilt
from scratch. **So the decision changed: before committing to Scotland2, get a definitive
verdict on WHY MelonLoader deadlocks** — fixable bug ⇒ MelonLoader delivers gates 1–4;
structural ⇒ then build the stack ourselves on Scotland2 (or cut C# modules). Full reasoning:
`docs/superpowers/specs/2026-07-27-catnip-gate4-and-melonloader-diagnosis.md`.

**Next action: capture a native backtrace of the deadlock.** The unlock is a
`debuggable=true` build (enables `run-as`/`lldb-server` on the non-rooted Quest). Built and
validated **offline this session**: `devtools/axml_debuggable.py` flips `android:debuggable`
in the *compiled* manifest (no apktool/internet needed), then zipalign + apksigner. The
KTaNE manifest already declares `debuggable=false`, so it's a 4-byte in-place flip — verified
by aapt2 (`application-debuggable`) and a byte-identical round-trip self-test. **The build is
ready but NOT yet installed (headset was disconnected).** See the runbook below.

- **No-op experiment evidence:** LemonLoader 0.6.5.1 still stops at `0 Plugins loaded.`
  (`Loading Il2CppAssemblyGenerator...` never prints). Genuine deadlock: `/proc/<pid>/stat`
  byte-identical across 6s (`state=S utime=393 stime=56 threads=49`), 0% CPU, zero
  exceptions in logcat. Refutes the leaked-lock hypothesis (no throw ⇒ no lock to leak).
- Scotland2 remains the documented fallback **if the verdict is structural** — not the
  immediate next step. Clean-build experiment already ruled out Frida.

Converter track is still Unity-gated; Unity 2022.3.62f3 install pending.

Read `CLAUDE.md` first for constraints and device gotchas. This file is *what happened
and what to do next*.

## Next-session runbook — install debuggable build, capture backtrace

Needs the headset (controllers awake + worn). All tooling is offline/local; the
`debuggable.apk` staged in scratchpad is **this-PC-only** — on another PC, rebuild it:

```bash
export MSYS_NO_PATHCONV=1 MSYS2_ARG_CONV_EXCL='*'
ADB="$LOCALAPPDATA/Android/Sdk/platform-tools/adb.exe"; S=2G0YC1ZG4400R7
BT="$LOCALAPPDATA/Android/Sdk/build-tools/36.0.0"; JBR="/c/Program Files/Android/Android Studio/jbr/bin"
PKG=com.steelcrategames.keeptalkingandnobodyexplodes
# 1. pull the installed (deadlocking, debuggable=false) build
"$ADB" -s $S pull "$("$ADB" -s $S shell pm path $PKG | tr -d '\r' | sed s/package://)" installed.apk
# 2. flip debuggable in its manifest
unzip -o installed.apk AndroidManifest.xml -d ex
python devtools/axml_debuggable.py patch ex/AndroidManifest.xml ex/AndroidManifest.patched.xml
#    (re-inject with a zip tool preserving per-entry compression; see prior session's python snippet)
# 3. zipalign + sign (v3 verified good on Android 14; add --v2-signing-enabled true if install complains)
"$BT/zipalign.exe" -p -f 4 debuggable-unsigned.apk aligned.apk
"$JBR/java.exe" -jar "$BT/lib/apksigner.jar" sign --ks ks --ks-key-alias catnip \
   --ks-pass pass:android --key-pass pass:android --out debuggable.apk aligned.apk
# 4. install (wipes saves — user OK'd it) and reproduce
"$ADB" -s $S uninstall $PKG; "$ADB" -s $S install debuggable.apk
"$ADB" -s $S shell monkey -p $PKG -c android.intent.category.LAUNCHER 1
#    confirm pid + still hangs at "0 Plugins loaded." (Latest.log)
# 5. backtrace: run-as $PKG cat /proc/<pid>/task/*/{comm,syscall,wchan}  then push NDK lldb-server
#    and `thread backtrace all`; OR run-as $PKG kill -6 <pid> for a debuggerd tombstone.
# 6. verdict: fixable bug vs structural (MonoMod misdetecting CoreCLR-on-Android as Mono).
```

---

## Resuming on another machine

```bash
git clone https://github.com/shahar015/CatnipVR.git catnip   # or: git fetch
cd catnip
git checkout dev && git pull
bash devtools/bootstrap.sh      # re-fetches everything git-ignored, then builds the dev tools
```

Then read this file's **"Pending experiment"** section — that is the next action.

`bootstrap.sh` is re-runnable and restores `tools/` (LemonLoader installer + `melon_data.zip`,
the arm64 `libunity.so`) and `external/ktanemodkit`. It prints what it cannot restore:

- **`backups/clean-apk-<date>/base.apk`** — the known-clean Meta-store baseline (~150 MB).
  Deliberately not in git (copyrighted game code). **Copy it across manually.** Otherwise
  re-obtaining it means reinstalling KTaNE from the Meta store and re-pulling, because the
  headset currently has a *patched* build installed. Verify any copy is clean:
  `lib/arm64-v8a` must not contain `libfrda.so`/`libscript.so`.
- **Unity 2022.3.62f3 + Android Build Support** — converter track only, interactive install.
- **.NET 8 SDK** and **platform-tools (`adb`)** if absent.

**Good news: the pending experiment needs no PC to run.** The patched APK is already installed
on the headset, and MelonLoader writes `Latest.log` to
`/sdcard/MelonLoader/<pkg>/MelonLoader/`, which persists. Wake the controllers, wear the
headset, launch the game — then from any machine:
`adb -s <serial> shell cat /sdcard/MelonLoader/<pkg>/MelonLoader/Latest.log`
and check whether `Loading Il2CppAssemblyGenerator...` appears.

Authored tooling lives in **`devtools/`** (tracked); see `devtools/README.md`. It is *not* in
`tools/`, which is git-ignored — that is exactly how last session's patch invocation got lost.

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

0. ~~START HERE: run the pending no-op experiment.~~ **DONE 2026-07-27 — clean negative.**
   MelonLoader still deadlocks with both fixes no-op'd. **But gate-4 analysis (see the
   2026-07-27 spec) shows running module C# needs MelonLoader's exact managed stack, so
   the path is NOT the Scotland2 spike yet — it's the native-backtrace diagnosis** (step 2,
   now unblocked: the `debuggable=true` build is built via `devtools/axml_debuggable.py`).
   Scotland2 (step 3) only if the verdict is structural. Follow the "Next-session runbook".
1. ~~Remove the Frida confound.~~ **DONE, and it was not the cause** — see the verdict above.
2. **Native backtraces are now warranted but currently blocked.** `debuggerd -b <pid>` refuses
   (`root is required`), the Quest is not rooted, and the app is not debuggable so `run-as`
   fails (`package not debuggable`). Unprivileged `wchan` reads return `0`. **The unlock is
   cheap: our patch pipeline can set `android:debuggable="true"` in the manifest**, which
   enables `run-as` and an `lldb-server` attach. Do that before investing in deeper diagnosis
   — it converts guesswork into an actual blocked frame. (`PatchManifest` already rewrites the
   manifest, so there is an obvious place to add it.)
3. If structural → Scotland2 fallback; start by proving a native hook can make
   `GetModSource()` return `Local` and `GetModFolders()` return a real path, then see
   whether the game's own loader picks up a mod folder.
4. Whatever the runtime, the bridge still needs a managed story for module C#:
   `Mod.LoadModAssemblies()` cannot work under IL2CPP (AOT, no JIT), so module types
   must be injected and the game's own assembly-load call neutralised.

## Clean-build experiment — COMPLETE, and the verdict is negative

**Question:** does LemonLoader boot past `0 Plugins loaded.` on a clean, legitimately-owned
build? **Answer: no. It hangs identically.** The Frida/dobby collision hypothesis is dead.

Evidence (2026-07-26 21:52-21:54, clean store build + LemonLoader 0.6.5.1):

- `Loading Il2CppAssemblyGenerator...` — the decisive line — **never printed**. Log stops at
  `0 Plugins loaded.`, same as the repack session. Confirmed in both logcat and MelonLoader's
  own `Latest.log`.
- **Genuinely deadlocked, not slow:** `/proc/<pid>/stat` sampled three times 3s apart was
  byte-identical (`state=S utime=419 stime=58 threads=50`). 0% CPU.
- **It was a real cold start:** Unity's `MemoryManager` / `ApplicationInfo` / `Built from`
  markers are all present, satisfying the force-stop guardrail.
- Both pre-hang errors reproduce **identically** to the repack session.
- **Ruled out:** network (WiFi up, `ping 1.1.1.1` fine) and missing generator deps
  (`Cpp2IL.Core.dll`, `LibCpp2IL.dll`, `Il2CppInterop.*` all extracted locally). So the hang
  is not a stalled download.

### Root-cause analysis — and one hypothesis to NOT retry

**REFUTED: "strip the `modreq(IsExternalInit)` from `Il2CppInterop.Runtime.dll`."**
Do not attempt this. It was proposed on the theory that MelonLoader expected a plain setter,
but a scan of all 67 bundled assemblies shows MelonLoader's own **`Il2Cpp.dll` references
those setters WITH the modreq** (`set_LogSuccess`, `set_Interfaces`,
`RuntimeConfiguration::set_UnityVersion`, `set_DetourProvider`). The shipped pairing is
internally *consistent*; stripping the modifier would break four working references and fix
nothing. The earlier `HANDOFF` phrasing ("ABI mismatch inside the shipped bundle") is
misleading in that specific sense.

**Current best hypothesis — a leaked MonoMod lock.** `Il2CppInteropFixes.Install()` reflects
on `ClassInjector`/`InjectorHelpers` and ILHooks
`ClassInjector.RegisterTypeInIl2Cpp(Type, RegisterTypeOptions)` — whose body sets those
init-only properties. MonoMod clones that IL to build the detour and appears to **drop the
custom modifiers**, so the re-emitted `set_LogSuccess` reference cannot bind:

```
MissingMethodException: void ...RegisterTypeOptions.set_LogSuccess(bool)
  at System.RuntimeMethodHandle.GetFunctionPointer()
  at MonoMod.Core.Platforms.Runtimes.MonoRuntime.Compile(MethodBase)
  at MonoMod...ManagedDetourState.AddILHook(SingleILHookState, Boolean takeLock)  <-- holds a lock
  ... at MelonLoader.Fixes.Il2CppInteropFixes.Install()
```

An exception escaping `AddILHook` without releasing that lock would make the **next** Harmony
operation (`MelonHarmonyEarlyInit`) block forever — which matches 0% CPU with every thread in
`S`. Worth noting: the frame is **`MonoRuntime`**, yet MelonLoader logs `Runtime Type: net8`
and loads `libcoreclr.so`. If MonoMod is misdetecting CoreCLR-on-Android as Mono, that is a
structural problem and a strong lead in its own right (unverified — needs checking).

### Pending experiment — RESOLVED 2026-07-27: clean negative, Scotland2 pivot confirmed

Both failing fixes were no-op'd with Mono.Cecil (`tools/interopfix/`, `--noop` mode) and
baked into a patched APK. **Outcome: still stops at `0 Plugins loaded.`** — the fixes are
**not** the cause. Full run evidence (device `2G0YC1ZG4400R7`, pid 28736, 17:05):

- Real cold start: pid spawned, controllers awake + headset worn, no launch-interceptor
  block. MelonLoader booted its banner (`Il2cpp · 2022.3.62f3 · net8 · Preferences
  Loaded! · 0 Plugins loaded.`) then froze — **`Loading Il2CppAssemblyGenerator...` never
  printed**, identical to the repack and clean-build sessions.
- **Genuine deadlock, not slow:** `/proc/28736/stat` byte-identical across 6s
  (`state=S utime=393 stime=56 threads=49`), 0% CPU, all 49 threads sleeping. `Latest.log`
  frozen at 29 lines.
- **Zero MelonLoader exceptions in logcat** — with the fixes no-op'd, `DotnetAssemblyLoad
  ContextFix` / `Il2CppInteropFixes` don't run, so nothing throws. Only Oculus system noise
  (DNS failures for `graph.oculus.com`; WiFi offline — irrelevant, 0% CPU rules out a
  download stall).

**What this refutes:** the leaked-MonoMod-lock hypothesis. No throw ⇒ no lock to leak, yet
it hangs at the same point ⇒ the hang is downstream of / independent of those two fixes
(in `Core.Initialize()`'s trailing events or inside `MelonModule.Load`). Surviving lead:
MonoMod misdetecting CoreCLR-on-Android as Mono (`MonoRuntime` frame under a `net8` runtime)
— structural, in a binary 16 months behind its source, whose fork was already rejected.

- Build artifacts (git-ignored, still on disk if needed for a native backtrace later):
  patched `MelonLoader/net8/MelonLoader.dll` 829,952 → 717,824 bytes (Cecil dropped the
  PDB; harmless); APK `scratchpad/patchwork2/out/base.apk`. The patched APK remains
  installed on the headset (`installerPackageName=null`, `libBootstrap.so`+`libdobby.so`
  present in `lib/arm64`).
- **Optional, not taken:** `android:debuggable="true"` via the patch pipeline → `run-as` +
  `lldb-server` for a native backtrace of the exact hang frame. The pivot decision does not
  require it; kept as a cheap confirmation option if MelonLoader is ever revisited.

## How the clean build got here

**The repack is gone; the headset now runs the genuine Meta-store build.**

- **The clean build is installed and verified clean.** `installerPackageName=com.oculus.ocms`
  (installed by the Oculus store client — provenance evidence, not just absence-of-tells),
  v87 / 1.10.15, single `base.apk`, no splits. `libfrda.so`, `libscript.so`, `libdobby.so`
  and `libBootstrap.so` are **all absent** both from the extracted lib dir and from inside
  the APK. The only extra natives are Meta's own `assets/lib/arm64-v8a/libxplat_perflogger_*`,
  normal for a store build.
- **The clean APK is captured** at `backups/clean-apk-2026-07-26/base.apk` —
  150,667,047 bytes, sha256 `a4484afbc11133ec94850c97b0c18393f7cde332f204dfc7d7e3df3e4c457c6d`.
  This is the patch input for Step 2. Re-pullable, but keep it: it is the known-clean baseline.
- **Save data:** the store reinstall gave the app a new uid (`u0_a160` → `u0_a163`) and reset
  its XMLs to defaults, so the previously-restored saves are gone *from the device*. They
  remain intact in `backups/ktane-savedata-2026-07-26/` (7 XMLs). Restore after Step 2's
  patched install, not before — another uninstall is coming.
  - **`adb pull` of the files dir silently drops most XMLs.** It reported "6 files pulled,
    0 skipped" while pulling only `playerSettings.xml` plus the `il2cpp` subdir. Pull save
    XMLs **individually and check sizes**; do not trust the summary line.
- **Unity version resolved: `2022.3.62f3`.** Confirmed by two independent authoritative
  sources — `lib/arm64-v8a/libunity.so` (engine binary) and `assets/bin/Data/data.unity3d`
  (the build's serialized assets) — agreeing with MelonLoader's own runtime report.
  **Red herring:** `assets/bin/Data/unity default resources` reports `2022.3.54f1`; it is a
  built-in editor asset whose version string lags the player. Ignore it.

### Tooling now staged locally (all git-ignored)

- `tools/lemoninstaller/` — LemonLoader **0.6.5.1** `lemoninstaller-win-x64.zip` extracted;
  `tools/melon_data.zip` alongside it.
- `tools/unity-deps/2022.3.62/libunity.so` — arm64-v8a, verified ELF `EM_AARCH64`.
  **Note the accepted mismatch:** this binary reports `2022.3.62f1` vs the game's `f3`. The
  deps repo only publishes 3-component tags (`2022.3.62`), so the patch letter is
  interchangeable *by design* — assets are per-ABI `libunity.so.<abi>` files, **not** a zip
  (the earlier "`<ver>.zip`" assumption 404s).
- `external/ktanemodkit` — re-cloned (Qkrisi fork). It had been lost: `external/` is
  git-ignored and was never committed, so "cloned (done)" in the converter plan did not
  survive the session. Verified against the fresh clone: `ProjectVersion.txt` =
  **2017.4.22f1**, and `AssetBundler.cs:72-78` hardcodes `StandaloneOSX`/`StandaloneWindows`
  exactly as documented. **Undocumented second Standalone site:** `AssetBundler.cs:258`
  calls `PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Standalone)` —
  the Android switch must change this too, not just the `target` property.

### The headless patch invocation — recovered from the binary, not from memory

It was genuinely lost (absent from the repo and from PowerShell history). Recovered by
dumping metadata from the shipped `MelonLoader.Installer.Core.dll`:

- `PatchArguments` — **parameterless ctor + 10 public *fields***: `TargetApkPath`,
  `LibraryApkPath`, `ExtraSplitApkPaths`, `OutputApkDirectory`, `TempDirectory`,
  `MelonDataPath`, `UnityDependenciesPath`, `UnityVersion`
  (`AssetRipper.Primitives.UnityVersion?`), `PackageName`, `IsSplit`.
- `Patcher(PatchArguments, IPatchLogger)` → `.Run()` → `bool`; `IPatchLogger.Log(message)`.
- **Do not write this driver from the GitHub source.** Current master models
  `PatchArguments` as *properties with a 10-arg constructor*; the shipped 0.6.5.1 binary
  uses *fields with a default ctor*. Source-derived code will not compile against the DLL
  we have. Our build is single-APK, so `IsSplit=false` and the split paths stay empty.

### LemonLoader upstream, re-checked 2026-07-26

- **Still no newer release: 0.6.5.1 (2025-03-14) remains newest**, and workflows were
  deleted (2024-11-28) so there are still no CI artifacts. Building from source stays
  rejected for the reasons above.
- But the repo is **not abandoned**, which `HANDOFF` previously implied: `Fix SSL
  certificates` and `Update AsmResolver` are dated **2026-07-08**, not part of the old 2024
  batch. The SSL fix is worth remembering — our 0.6.5.1 binary predates it, so if the
  patcher's dependency *download* step fails on certificates, pre-staging
  `tools/unity-deps/` is the workaround (which is why it is already staged).
- **New: `LemonLoader/PregeneratedInteropData`** (pushed 2026-07-08) ships prebuilt
  Il2CppInterop proxy DLLs, explicitly because *"on Quest it can take a long time."* Two
  implications: it targets `Il2CppAssemblyGenerator` — the exact step whose entry line never
  printed — and it undercuts the claim that interop assemblies "only exist once a loader
  boots on-device", which is what currently defers the converter's `Module.dll` recompile.
  Caveat: only three hash-named zips exist (keyed to specific builds), so a KTaNE-Quest one
  is almost certainly not among them — the *mechanism* is the value, not the contents. It
  does **not** explain the hang itself: 0% CPU rules out slow generation.

### Licensing, re-confirmed at larger scale

A 600-repo sweep of `KtaneModules` found **4** repos carrying any license, and the only real
SPDX one (`ModuleCloner`, MIT) is a tool, not a module. This reconfirms the 399/400 finding
at 6× the sample. First conversion target is therefore chosen on simplicity, kept private in
git-ignored `external/`, and nothing derived from it gets published.

## Traps found the hard way (2026-07-26 evening) — read before any device work

- **A launch with no controllers awake is silently blocked, and looks like a crash.** Horizon
  OS intercepts it: `ActivityLaunchInterceptorController: RequiresControllersLaunchInterceptor`
  → `dialogId=common_system_dialog_app_launch_blocked_controller_required`. **No app process
  ever spawns**, so logcat has zero MelonLoader lines and zero Unity markers. This wasted one
  full test cycle and reads exactly like a hard failure. It is a *third* member of the
  headset-false-negative family alongside HMDUnmounted and resumed-process. **Verify a pid
  exists (`pidof <pkg>`) before believing any capture.**
- **The patcher DELETES the files you pass it.** `CleanUp` removes `Args.MelonDataPath` and
  `Args.UnityDependenciesPath` — it assumes they were downloaded to temp. It ate the only
  copies of `melon_data.zip` and the deps zip. **Keep originals in `tools/pristine/` and hand
  the patcher disposable copies** (`tools/run1/`).
- **`/sdcard/MelonLoader/<pkg>/` survives app uninstall** (it is not app-private). A stale
  `net8/MelonLoader.dll` there can shadow a freshly patched one. `rm -rf` it before any test
  that changes MelonLoader's own assemblies.
- **`DetectUnityVersion` is broken on this APK — always pass `UnityVersion` explicitly.** Its
  primary path reads `assets/bin/Data/globalgamemanagers`, which the Quest build does not
  contain; the `data.unity3d` fallback then throws
  `NotSupportedException: This stream from ZipArchiveEntry does not support seeking`
  (AssetsTools seeks; a compressed zip entry stream cannot). Supplying the version makes the
  step return early. This is a genuine LemonLoader 0.6.5.1 bug and would block the GUI too.
- **The patch replaces the game's `libunity.so`** with MelonLoader's dependency build:
  17,156,472 (`f3`) → 25,175,544 (`f1`). By design — it needs an unstripped `libunity` — but
  the running engine then reports `2022.3.62f1` while the asset metadata says `f3`. Not a new
  variable versus the repack session (that did the same), but a candidate factor if odd
  behaviour shows up later.
- Minor: MelonLoader logs `Game Arch: x64` on an arm64 device. Cosmetic as far as we know.

## Device / environment state

- Quest 3, Android 14, developer mode on, connected over USB. Serial **`2G0YC1ZG4400R7`**
  (model `Quest_3`).
- **A second device is often attached.** The user's S26 Ultra connects over wireless
  debugging (and appears *twice* — IP plus mDNS name), so bare `adb shell` fails with
  "more than one device". **Always pin `adb -s 2G0YC1ZG4400R7`.**
- **The headset now has the clean Meta-store build** (see above) — *not* the
  MelonLoader-patched repack, and not the VRP repack. **Do not reinstall from
  `C:\RSL\Rookie\...`**; that path is the repack and re-injects the Frida confound. The
  store build is the baseline now, and `backups/clean-apk-2026-07-26/base.apk` is its copy.
- Save data preserved in `backups/ktane-savedata-2026-07-26/` (git-ignored). Restore by
  pushing the XMLs back to `/sdcard/Android/data/<pkg>/files/`.
- The `mods/` dir and the `CatnipProbe` probe mod are **gone** — wiped by the store
  reinstall.
- Patching recipe: LemonLoader's `MelonLoader.Installer.Core.dll` driven headlessly (the
  shipped installer is a MAUI GUI) — API surface recorded above. Unity deps for
  **2022.3.62** at `LavaGang/MelonLoader.UnityDependencies`, already staged.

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
