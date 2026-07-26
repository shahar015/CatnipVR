# Sidecar Field Encoding Contract

**Status:** design reference. Some decisions are SETTLED (already encoded in
`Catnip.Core` and pinned by tests); others are OPEN and must be resolved when the
converter is built. This document exists to stop the converter (encode, build-time) and
the bridge (decode, runtime) from drifting on how a stripped field's value is represented
— the design spec's acknowledged **#1 R&D risk** ("field types not covered by the restore
logic"). It is loader-invariant: the same contract holds whether the bridge is hosted by
MelonLoader or the Scotland2 fallback.

Read alongside `Sidecar.cs` (the model), `SidecarValidator.cs` (structural rules already
enforced), and the design spec's "Script reattachment" section.

---

## The problem in one paragraph

IL2CPP cannot resolve a MonoBehaviour serialized in an asset bundle when its script lives
in a managed mod DLL. So the converter **strips** every custom MonoBehaviour from the
prefab at build time and records, per component, each serialized field's value into
`sidecar.json`; the bridge **replays** that at runtime — `AddComponent` the injected type,
then set each field. The value must survive that round-trip losslessly. Both sides must
agree, byte-for-meaning, on the encoding. Neither side can compile against the other.

## What Unity actually serializes (the universe the converter must cover)

A field is serialized by Unity iff it is an instance field that is either `public` or
carries `[SerializeField]`, and is **not** `static`, `const`, `readonly`, or a property.
The converter must record exactly this set from each stripped component — no more (don't
record non-serialized fields; the runtime wouldn't have set them either), no less
(a missed field reattaches at its type default and the module misbehaves silently).

Unity serializes these value shapes, and **only** these:

- primitives: `bool`, integer types, `float`, `double`, `string` (`char` is edge — see OPEN)
- `enum` (Unity stores the underlying integer)
- built-in serializable structs: `Vector2/3/4`, `Quaternion`, `Color`, `Color32`, `Rect`,
  `Bounds`, `Matrix4x4`, `LayerMask`, and the heavier `AnimationCurve`, `Gradient`
- `UnityEngine.Object` references (assets, GameObjects, Components)
- user `[Serializable]` structs/classes (recursively, by value)
- `T[]` and `List<T>` of any of the above (single level)

Explicitly **out** (Unity does not serialize; the converter should skip and, where a module
depends on one, flag it as unconvertible rather than silently drop it): `Dictionary<,>`,
`HashSet<>`, multidimensional `[,]` and jagged `[][]` arrays, nested containers
(`List<List<T>>`), interfaces/abstract fields **without** `[SerializeReference]`, and
arbitrary generics other than `List<>`.

## The kind-by-kind contract

`SidecarFieldKind` (closed enum, append-only) is the discriminator. For each kind: the
Unity source type, the JSON encoding of `SidecarField.value`, and how the bridge restores
it.

| Kind | Unity source | `value` JSON encoding | Runtime restore | Status |
| --- | --- | --- | --- | --- |
| `Null` | any reference field that is null | explicit JSON `null` (never omitted) | leave field at null | **SETTLED** — pinned by `NullKindFieldRoundTripsAsNullTokenNotClrNull` |
| `Boolean` | `bool` | JSON `true`/`false` | assign | **SETTLED** |
| `Number` | int/float/double/… | JSON number | coerce to the field's declared numeric type | **SETTLED shape, OPEN precision** (see below) |
| `String` | `string` | JSON string | assign | **SETTLED** |
| `Enum` | `enum` | **OPEN**: member name vs underlying integer | parse to the enum type | **OPEN** (tests use the name, but nothing pins it) |
| `AssetRef` | `UnityEngine.Object` pointing at a bundle asset | JSON string = bundle-asset path | load asset from bundle, assign | SETTLED encoding, resolution runtime-side |
| `ObjectPath` | ref to a GameObject/Transform inside the prefab | JSON string = prefab-internal hierarchy path | resolve against instantiated prefab | SETTLED encoding, resolution runtime-side |
| `ComponentRef` | ref to another **stripped custom** component | `{ "componentId": "<id>" }` | resolve to the component added for that id | **SETTLED** — shape pinned by `SidecarComponentRef` + validator |
| `Array` | `T[]` / `List<T>` | JSON array; each element per `elementKind` | rebuild array/List of the field's element type | SETTLED shape; `elementKind` required + non-`array` (validator) |
| `Object` | built-in struct or user `[Serializable]` | JSON object of the value's own fields | construct and set recursively | **SETTLED shape, OPEN field-name source** |

## Cross-cutting decisions

**Enum encoding — OPEN, decide before the converter.** By member *name* is robust to enum
reordering and readable, but fails if the module's enum is renamed between the recorded
build and the running DLL, and needs a name→value parse. By *integer* matches what Unity
stores and is rename-proof but reorder-fragile and opaque. **A pure member-name encoding is
not merely a preference but is *insufficient*: a `[Flags]` enum can hold a composite value
(e.g. `3 = A|B`) that has no single member name, which Unity stores as a plain int.** So the
usable options narrow to: (a) always integer; or (b) a string that is a member name when one
exists and a decimal number otherwise (like `Enum.ToString()`), decoded with `Enum.Parse`.
Because the module DLL is rebuilt from the same source the sidecar was generated from, names
are stable within a `.catmod`, so (b) keeps readability without losing flags — recommend (b),
and once chosen a golden test must pin it (and cover a flags value with no name).

**Number precision — OPEN.** A single `Number` kind spans int/long/float/double. JSON
round-trips doubles exactly but the *decode* must coerce to the field's declared type;
that type is only known at runtime (from the injected field). Confirm no precision loss for
`float` (JSON has no float/double distinction) — likely fine, but a torture-module case
must prove it. Consider whether `long`/`ulong` beyond 2^53 need string encoding.

**Null vs missing.** A `Null`-kind field writes an explicit JSON `null`; an *absent* field
entry means "converter did not record it" (a bug, or a non-serialized field), not "set to
null". The two are distinct and already handled distinctly in the model.

**Reference resolution is runtime-side, but the *target space* is a build-time contract.**
Three reference kinds cover three targets: asset-in-bundle (`AssetRef`), object-in-prefab
(`ObjectPath`), custom-component (`ComponentRef`). See the gap below.

## Known gaps in the current kind set (surface, don't paper over)

1. **Reference to a built-in (non-custom) Component.** A field
   `public MeshRenderer target;` points at a Component that stays in the bundle. `ObjectPath`
   locates the *GameObject*, but not *which component* on it. No kind expresses "the
   `MeshRenderer` on object X". Needs either an `ObjectPath` extension (path + component
   type) or a new appended kind. **Decide before P2 if any starter-pack module uses one.**
2. **`[SerializeReference]` polymorphic fields** (Unity 2019.3+; the Quest build is
   2022.3). These serialize by a managed type plus a graph, not by value into one of the
   above. Out of scope for v1 unless a target module needs it; if so, it is a kind of its
   own, not an `Object`.
3. **Heavy built-in structs** — `AnimationCurve`, `Gradient`, `Matrix4x4` — nominally fit
   `Object`, but their field layout is Unity-internal and may not round-trip through a naive
   `{fieldName: value}` walk. Each needs an explicit sub-encoding or a torture case proving
   the generic `Object` walk suffices.
4. **`Object`-kind field-name source.** The nested object's JSON keys must match the names
   the runtime uses to set them back. For a user `[Serializable]` type that is the managed
   field names; for a built-in struct it is the struct's serialized accessors (`x/y/z`,
   `r/g/b/a`). Pin per built-in type.

## The torture module (acceptance test for the whole pipeline)

Per the design spec, a fixture module whose one MonoBehaviour carries **one field of every
supported shape** plus the edge cases above, with non-default values. It is the executable
definition of "the restore logic is complete": convert it, then assert at runtime that
every field reads back its authored value. Field checklist:

- each primitive (incl. the `char` and large-`long` edges), a `string` with unicode + empty
- an `enum` (multi-value), whichever encoding is chosen
- each built-in struct listed above, at a non-default value
- a user `[Serializable]` class (nested, ≥2 levels) and a user struct
- one `AssetRef`, one `ObjectPath`, one `ComponentRef`, and the built-in-component-ref gap case
- arrays/Lists: of a primitive, of `Object`, of `ComponentRef`, plus an empty and a null one
- a `null` reference field, and a disabled component (the `enabled=false` path)

When the torture module round-trips clean, the converter's encoder and the bridge's decoder
are proven mutually consistent for every kind — which is the whole point of this contract.

## What is already enforced in code (so this doc and the code cannot drift)

`SidecarValidator` (structural, not value-semantic) already guarantees, at pack and install
time: component ids present + unique; `typeName` present; `gameObjectPath` non-null (empty =
prefab root); field names present; `Array` declares a non-`array` `elementKind` and non-array
fields declare none; every `ComponentRef` (and each element of a `ComponentRef` array)
resolves to a declared id. This contract governs the *value* layer the validator does not
police; a future value-level check (e.g., "`Enum` value is a string") can be added here once
the OPEN decisions are settled.
