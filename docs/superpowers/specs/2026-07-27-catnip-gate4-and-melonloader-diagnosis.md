# Gate 4 (running module C#) and the MelonLoader diagnosis decision — 2026-07-27

This note records a strategic finding and a decision that **revises**, within the same
session, the earlier "pivot to Scotland2 now" conclusion. Read it alongside the
2026-07-25 design spec (MelonLoader chosen, Scotland2 documented fallback) and HANDOFF.

## What prompted it

After the no-op experiment came back a clean negative (MelonLoader deadlocks even with both
failing fixes disabled — see HANDOFF "Pending experiment"), the plan was to pivot to a
Scotland2 native-hook spike (flip the two `AbstractServices` stubs, reuse the game's loader).
While designing that spike, one question — *will this whole effort actually pay off?* —
forced a decomposition of the project into gates, and gate 4 changed the plan.

## The gates, and where the risk actually lives

The project ("run existing community KTaNE modules on Quest") only works if all hold:

1. **Scotland2 injects and runs a native mod in KTaNE.** High confidence (~85%). Mature,
   generic il2cpp tooling; fails in a completely different way than MelonLoader (pure
   native, no managed runtime, no MonoMod-on-CoreCLR).
2. **Resolve the two methods by name and hook them.** High confidence (~85%). Ecosystem
   bread-and-butter; P0 confirmed both methods exist with readable names.
3. **Flipping the two stubs makes the game's own loader load a mod.** Moderate (~60%). The
   genuine unknown the loader spike would answer. Even failure is cheap and informative.
4. **Running the module's C# logic on-device.** The real make-or-break, and it is
   **largely independent of the loader choice**.

## The gate-4 finding

Running a module's C# method bodies under IL2CPP has **exactly two** mechanisms:

- **(A) Host a managed runtime in-process** (Mono/CoreCLR) and JIT the module DLL, bridging
  to il2cpp via Il2CppInterop "unhollowed" proxy assemblies + `ClassInjector.
  RegisterTypeInIl2Cpp<T>()` so the game can `AddComponent<T>` the injected MonoBehaviour.
- **(B) AOT-compile each module through IL2CPP** in the converter and inject the compiled
  native types.

Research findings that pin this down:

- **Every** managed-C#-on-il2cpp solution (MelonLoader, BepInEx, Alpha1) uses path A. There
  is **no off-the-shelf way to run C# mods on Quest il2cpp** — the Beat Saber Quest scene
  sidesteps it entirely by writing mods in C++. Il2CppInterop's own docs state injected
  types need a hosted Mono domain; AssemblyUnhollower output needs "loaders like MelonLoader
  that offer a Mono domain in the IL2CPP game process."
- **Path B is not an established capability.** `custom-types` injects *C++-authored* types,
  not compiled-from-C# assemblies. Nobody does path B; treat it as unproven R&D.

**Therefore path A is effectively the only road — and path A is MelonLoader's architecture.**
Managed host + Il2CppInterop + ClassInjector is precisely what MelonLoader bundles, and
precisely the layer (`Il2CppInteropFixes` / `ClassInjector`) where it deadlocked.

## The consequence for strategy

- **MelonLoader, if its deadlock is fixable, solves gates 1–4 in one package.** Scotland2's
  native-hook path solves only gates 1–3 (the *easy* part) and leaves gate 4's managed stack
  to be rebuilt from scratch — i.e. re-treading MelonLoader's hardest ground ourselves (the
  "custom Scotland2-hosted .NET runtime" fallback, previously rejected as a maintenance
  nightmare).
- Crucially, MelonLoader already **proved the runtime-hosting half works**: before the hang
  it loaded `libcoreclr.so`, reported `Runtime Type: net8`, and ran managed code
  (`Preferences Loaded!`). It did **not** hang on "can managed code run"; it hung in the
  interop/type-injection layer — the exact layer gate 4 needs.

So the highest-value next action is **not** the Scotland2 loader spike (the easy part). It is
a **definitive verdict on whether MelonLoader's managed stack can run on KTaNE/Quest at all**,
because that stack is the reference implementation of gate 4.

## Decision (revises "pivot to Scotland2 now")

**Diagnose the MelonLoader deadlock definitively via a native backtrace**, then branch:

- **Fixable bug** (a stubbable method, a patchable MonoMod/CoreCLR misdetection, a resolvable
  lock) → MelonLoader delivers gates 1–4; the Scotland2 pivot is unnecessary.
- **Structural** (unpatchable without forking MonoMod / the runtime) → confirmed; then build
  the managed stack ourselves (path A on Scotland2) or cut arbitrary C# modules from scope.

Abandoning MelonLoader *as the shipping loader binary* (16 months stale, unmaintained) may
still be right — but its stack is unavoidable for gate 4, so it is the cheapest probe we have
of whether gate 4 is even possible on this game.

Honest odds: the loader spike would likely pass but proves little about survival; the
end-to-end project ("run real community modules") is maybe **30–50%**, with almost all
uncertainty in gate 4.

## The diagnosis (approach; executable runbook is a separate plan)

**Objective:** native (and if possible managed) backtrace of the frozen process, pinpointing
the blocking frame → the fixable-vs-structural verdict.

**Method:**
1. Produce a `android:debuggable="true"` build of the deadlocking configuration. This is the
   unlock: a debuggable app can be `ptrace`d by `shell`/`run-as`, enabling `lldb-server`
   attach and `/proc/<pid>/task/*` reads that currently return 0. **Done offline this
   session** (no clean APK / internet needed): pull the *installed* deadlocking build and
   flip its manifest with `devtools/axml_debuggable.py`. KTaNE's manifest already declares
   `android:debuggable=false`, so it is a 4-byte in-place value flip (no string/attr
   insertion, no re-index) — the tool also handles the insert case as a fallback. Verified
   by a byte-identical parse→serialize round-trip and by `aapt2` reporting
   `application-debuggable`. Then `zipalign` + `apksigner` (Android Studio's JBR `java`);
   v3 signature verifies (sufficient for Android 14). This supersedes the earlier
   "extend `patchdriver` + re-patch a clean base.apk" plan.
2. Reproduce the hang (controllers awake + worn, force-stop + launch) and **confirm it still
   stops at `0 Plugins loaded.`** — debuggable can alter runtime paths; re-verify before
   trusting a trace.
3. Cheap first pass via `run-as`: `/proc/<pid>/task/*/{comm,syscall,wchan}` to find the
   blocked thread(s) and lock waits (expect a `futex`). Then NDK `lldb-server` + host `lldb`
   → `thread backtrace all`.
4. Cross-reference the blocking frame with `Core.Initialize()` trailing events /
   `MelonModule.Load` and the standing lead that **MonoMod misdetects CoreCLR-on-Android as
   Mono** (`MonoRuntime` frame under a `net8` runtime).
5. Verdict + branch as above.

**Expectation-setting:** deadlock backtraces can be inconclusive (all threads parked in
`futex`, real culprit obscured), and "fixable" may still mean nontrivial work. This is the
cheapest decisive-ish probe, not a guarantee.

## Prerequisites / gaps (as of this machine, 2026-07-27)

- ~~Clean `base.apk` missing locally~~ — **no longer a blocker.** We flip `debuggable` on the
  *installed* build offline (`devtools/axml_debuggable.py`); no clean APK or internet needed.
- **No JDK on PATH**, but Android Studio's bundled JRE works for `apksigner`:
  `"/c/Program Files/Android/Android Studio/jbr/bin/java.exe"`.
- ✅ NDK 28 `lldb-server` (aarch64), build-tools 36.x (`aapt2`/`zipalign`/`apksigner.jar`),
  Python 3.14, adb, dotnet all present. The installed deadlocking APK is pullable (187 MB).
- **The only remaining gate is the headset**: install + reproduce + attach need it worn with
  controllers awake. The `debuggable.apk` (189 MB, v3-signed) is staged in scratchpad but is
  **this-PC-only** (git-ignored game code) — rebuild it per HANDOFF's runbook on another PC.
- Re-sign + reinstall wipes save data — the user has confirmed this is acceptable (real
  progress lives on the SteamVR/PC copy).

## Tooling facts worth keeping (Quest il2cpp managed modding)

- `beatsaber-hook` is game-agnostic despite its name (QuestPackageManager); `bs-cordl` is the
  genuinely Beat-Saber-specific piece (its metadata headers) — we would resolve KTaNE methods
  **by name** and never use `bs-cordl`.
- Scotland2 (`libsl2.so`) is placed at `/sdcard/ModData/<pkg>/Modloader/`, injected via a
  proxy `libmain.so`; native mods expose `setup`/`load`/`late_load` (`load` after
  `il2cpp_init`, hooked via Flamingo). Relevant only if the verdict is "structural → build
  our own stack on Scotland2."
