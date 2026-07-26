# devtools

Authored dev tooling for the device/loader work. Tracked in git **on purpose**: `tools/` is
git-ignored (downloaded binaries and session scratch), and putting authored source there is
how the last session's patch invocation got lost and had to be reverse-engineered out of a
shipped DLL. Don't move these back.

Neither tool is part of `Catnip.sln`. They build standalone and depend on binaries under
`tools/`, which `bootstrap.sh` fetches.

## Fresh machine

```bash
bash devtools/bootstrap.sh     # re-fetches tools/ + external/, then builds both tools
```

Re-runnable; every step no-ops if its output exists. It prints what it *cannot* restore —
read that (chiefly the clean baseline APK, which is not in git because it is copyrighted
game code).

## patchdriver

Drives LemonLoader's `MelonLoader.Installer.Core.dll` headlessly — the shipped installer is
a MAUI GUI, so there is no CLI.

```bash
cd devtools/patchdriver
dotnet run -- <clean-base.apk> <work-dir> <melon_data.zip> <unity-deps.zip> [unityVersion]
```

Writes the patched, re-signed APK to `<work-dir>/out/base.apk`.

Two things that are easy to get wrong, both learned the hard way:

- **Pass disposable copies of the last two arguments.** The patcher's `CleanUp` step
  *deletes* `MelonDataPath` and `UnityDependenciesPath` — it assumes they were downloaded to
  temp. Keep originals in `tools/pristine/`.
- **`unityVersion` defaults to `2022.3.62f3` and must stay explicit.** LemonLoader's own
  `DetectUnityVersion` throws on this APK: its primary path wants
  `assets/bin/Data/globalgamemanagers`, which the Quest build lacks, and the `data.unity3d`
  fallback seeks a `ZipArchiveEntry` stream that cannot seek.

`unity-deps.zip` must contain `arm64-v8a/libunity.so` (forward slashes — Windows PowerShell
5.1's `Compress-Archive` writes backslashes and produces a non-conformant zip).

Written against the **shipped 0.6.5.1 binary**, whose `PatchArguments` has a parameterless
ctor and 10 public *fields*. Upstream master models it as properties with a 10-arg ctor, so
source-derived code will not compile against the DLL in hand. Set `CATNIP_LEMON_DIR` to
override where the installer assemblies are resolved from.

## interopfix

Mono.Cecil inspector/rewriter for the MelonLoader bundle.

```bash
cd devtools/interopfix
dotnet run -- <asm.dll>                              # list init-only setters (modreq returns)
dotnet run -- <asm.dll> --refs                       # who references those setters, and whether WITH modreq
dotnet run -- <asm.dll> --il <TypeSubstring>         # dump call/ldstr/newobj IL of a type
dotnet run -- <asm.dll> --noop <T::M[,T::M]> <out>   # replace void method bodies with 'ret'
```

`--refs` is what refuted the "strip the `modreq(IsExternalInit)`" theory: MelonLoader's own
`Il2Cpp.dll` references those setters *with* the modifier, so the shipped pairing is
internally consistent and stripping it would break four working references. See `HANDOFF.md`.

`--noop` built the pending experiment (disabling `Il2CppInteropFixes::Install` and
`DotnetAssemblyLoadContextFix::Install`). Cecil drops the embedded PDB when rewriting, so
output is smaller and stack traces lose line numbers — harmless.

Local input dirs (`in/`, `allnet8/`) are git-ignored: they hold extracted third-party
binaries and must not be committed.
