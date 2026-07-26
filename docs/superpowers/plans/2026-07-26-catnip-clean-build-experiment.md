# Clean-Build Experiment — Runbook (P1 unblock)

> **Runbook, not a code plan.** This is an executable checklist for the *next headset
> session*. It resolves one question and one question only:
>
> **Does LemonLoader (MelonLoader Android) boot past `0 Plugins loaded.` on a *clean,
> legitimately-owned* build of KTaNE, or does it still hard-deadlock?**
>
> The answer decides everything downstream: boot → proceed to P1 bridge work on
> MelonLoader; still hangs → diagnose, then likely pivot to the Scotland2 fallback
> (Approach C in the design spec). Read `HANDOFF.md` and `CLAUDE.md` first.

**Prereqs:** Quest 3 connected over USB, developer mode on, headset *worn* during any
launch test (game pauses instantly on `HMDUnmounted` — an unworn test proves nothing).
`adb` at `%LOCALAPPDATA%\Android\Sdk\platform-tools\adb.exe`. Package id:
`com.steelcrategames.keeptalkingandnobodyexplodes`.

---

## Why this experiment, before any deep debugging

Every result from the last session is **confounded**. The base APK used for all recon
and the failed MelonLoader boot was a **VRP repack that injects `libfrda.so` +
`libscript.so` (Frida)**. MelonLoader installs its own hooks via **dobby**. Two hooking
frameworks in one process is a classic deadlock source and was **never ruled out**.

So the single cleanest experiment is not "capture backtraces of the hung process" — it
is "remove the confound." If MelonLoader boots on a clean build, the deadlock is solved
outright and the thread-backtrace work is unnecessary. If it still hangs on a clean
build, *then* we have a real bug to diagnose, and the diagnosis is trustworthy.

This is also mandated by `CLAUDE.md`: develop and test against a legitimately owned,
unmodified build; treat any finding from a repack as provisional.

---

## The gap this runbook closes

`HANDOFF.md`'s "restore stock game" step points at
`C:\RSL\Rookie\...\com.steelcrategames.keeptalkingandnobodyexplodes.apk` — **that is the
VRP repack**, the exact thing we are trying to eliminate. Re-installing it re-injects
Frida and reproduces the confound. This runbook specifies obtaining and patching the
**clean store APK** instead. Getting that APK is the first real step and is currently
undocumented.

---

## Step 0 — Back up save data (do this first, every time)

Reinstalling a re-signed APK requires an uninstall, which **wipes save data**.

- [ ] `adb shell run-as` is unavailable for this package, so pull the whole files dir:
      `adb pull /sdcard/Android/data/com.steelcrategames.keeptalkingandnobodyexplodes/files "backups/ktane-savedata-<date>/"`
- [ ] Confirm the XMLs are present in the backup (`modSettings.xml`, save/profile XMLs).
- [ ] A prior backup already exists at `backups/ktane-savedata-2026-07-26/`. Keep both.

`backups/` is git-ignored — never commit it.

---

## Step 1 — Obtain a CLEAN store APK

The clean build is the user's legitimately-owned Meta-store copy. The store delivers it
straight to the headset, so we extract the installed APK from the device — we do **not**
reuse any repack file from disk.

- [ ] Install KTaNE from the Meta store onto the Quest (if a repack is currently
      installed, uninstall it first — see Step 2 — so the store build is what's present).
- [ ] Confirm provenance sanity before trusting it as "clean":
      `adb shell pm path com.steelcrategames.keeptalkingandnobodyexplodes`
      then pull every listed APK (base + any splits):
      `adb pull <each path> "backups/clean-apk-<date>/"`
- [ ] **Verify it is actually clean** — the repack's tell is injected native libs.
      Unzip the pulled base APK and confirm **`libfrda.so` and `libscript.so` are absent**
      from `lib/arm64-v8a/`. If either is present, this is still a repack — stop and
      resolve provenance before continuing (a positive result here would be worthless).
- [ ] Record the versionName/versionCode:
      `adb shell dumpsys package com.steelcrategames.keeptalkingandnobodyexplodes | findstr version`
      (expected v87 / 1.10.15; note any drift, it changes the Unity-deps assumption).

> If the store copy is a split APK (`base.apk` + `config.*.apk`), the patcher must
> operate on the merged app. Note which layout you got; it affects the patch step.

---

## Step 2 — Patch the clean build with LemonLoader (headless)

Recipe that worked last session (keep it, just point it at the clean APK):

- [ ] Uninstall whatever is currently installed (wipes data — Step 0 must be done):
      `adb uninstall com.steelcrategames.keeptalkingandnobodyexplodes`
- [ ] Drive LemonLoader's **`MelonLoader.Installer.Core.dll` headlessly** against the
      clean APK from Step 1. (The shipped installer is a MAUI GUI; last session it was
      driven headlessly instead.) **VERIFY the exact invocation from the last session's
      shell history** — it is not captured in the repo and must not be reconstructed from
      memory.
- [ ] Unity dependencies for **2022.3.62** come from
      `LavaGang/MelonLoader.UnityDependencies`. Confirm the version matches Step 1's
      recorded Unity version (2022.3.62f3) exactly.
- [ ] Install the patched, re-signed APK:
      `adb install -r <patched.apk>` (or `install-multiple` if split).
- [ ] Restore save data: push the Step 0 backup XMLs back to
      `/sdcard/Android/data/.../files/`.

**Pin the loader version in your notes:** LemonLoader newest release is **0.6.5.1
(2025-03-14)**. If a newer release or CI artifact has appeared since, prefer it and note
the change — the whole deadlock may be a fixed-since bug. Do **not** build from source
(explicitly rejected: forking MonoMod/Il2CppInterop/HarmonyX + a linux-bionic .NET
runtime is an unbounded maintenance cost).

---

## Step 3 — Launch clean, and capture the decisive log line

The deadlock signature is: log stops at `0 Plugins loaded.`, process at 0% CPU, frozen.
The **decisive positive signal** is the line that never printed last session:
`Loading Il2CppAssemblyGenerator...`. If that appears, the hang is gone.

- [ ] Force a genuine cold start and confirm boot lines actually appear (a resumed
      process logs no boot sequence and a capture can look empty when nothing restarted):
      `adb shell am force-stop com.steelcrategames.keeptalkingandnobodyexplodes`
      then launch. Watch for `MemoryManager`, `ApplicationInfo`, `Built from`.
- [ ] **Wear the headset** for the whole launch (else `OnApplicationPause` freezes it and
      the test silently proves nothing).
- [ ] Capture MelonLoader's own log. Two sources, capture both:
      - the on-device MelonLoader log file (under the app's files/MelonLoader dir), and
      - `adb logcat` filtered live.

A capture snippet (standard adb; safe to run as-is):

```powershell
$adb = "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe"
$pkg = "com.steelcrategames.keeptalkingandnobodyexplodes"
& $adb logcat -c
& $adb shell am force-stop $pkg
& $adb shell monkey -p $pkg -c android.intent.category.LAUNCHER 1
# now PUT THE HEADSET ON, then capture ~60s of logs:
& $adb logcat -d *:V | Select-String -Pattern 'MelonLoader|Il2Cpp|Plugins loaded|MemoryManager|Built from|AssemblyGenerator'
```

---

## Step 4 — Read the result against this decision tree

- [ ] **`Loading Il2CppAssemblyGenerator...` prints (or later mod-load lines appear):**
      **The Frida collision was the cause. Deadlock resolved.**
      → Update `HANDOFF.md`, then proceed to **P1 (Hello-world MelonMod)** on the
        MelonLoader path. The two Harmony bridge patches (`GetModSource`→`Local`,
        `GetModFolders`→our dir) become the next build target.

- [ ] **Still hangs at `0 Plugins loaded.` on the clean build:**
      **The deadlock is real and independent of Frida.** Now the backtrace work is
      warranted and trustworthy:
      1. `debuggerd -b <pid>` if permitted; else per-thread `stat`/`wchan` via
         `/proc/<pid>/task/*` across the ~49 threads to find the blocking frame.
      2. Cross-check the two caught pre-hang errors, which are the leading suspects:
         - `DotnetAssemblyLoadContextFix.Install()` → `NullReferenceException`
         - `Il2CppInteropFixes.Install()` → `MissingMethodException` on
           `RegisterTypeOptions.set_LogSuccess(bool)` — a **confirmed ABI mismatch**
           (`LogSuccess` is `init`-only, emitted with `modreq(IsExternalInit)`, so the
           plain-setter lookup misses). This is inside **ClassInjector**, the very API
           the bridge needs for type injection — so it is load-bearing, not incidental.
      3. Verdict call: small fixable bug vs. structural. Timebox it.

- [ ] **Structural →** pivot to **Scotland2 fallback (Approach C)**. First proof: a
      **native** hook that makes `GetModSource()` return `Local` and `GetModFolders()`
      return a real path, then check whether the game's own loader picks up a mod folder.
      P0 improved these odds — the game's own loader already does bundles, shaders,
      prefab wiring, and registration, so a native hook of just the two stubs may need
      far less managed runtime than a full MelonLoader host.

---

## Guardrails (from CLAUDE.md — do not skip)

- Absence of game log lines proves nothing (KTaNE's log4net throws on Android). Prefer
  **behavioural probes** over log greps — *except* for MelonLoader's *own* log, which is
  the direct instrument here and is what Steps 3–4 read.
- `am force-stop` + confirm boot lines, or you may be reading a resumed process.
- `/sdcard` is case-insensitive (`mods` == `Mods`).
- The probe mod at `.../files/mods/CatnipProbe` is harmless and may remain.

## When done

Record the outcome (booted / still-hangs / structural) and the loader version tested in
`HANDOFF.md`, and delete or tick this runbook's boxes. If it booted, the next plan is the
bridge; if structural, the next plan is the Scotland2 native-hook spike.
