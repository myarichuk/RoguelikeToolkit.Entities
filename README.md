# RoguelikeToolkit.Entities

[![NuGet](https://img.shields.io/nuget/v/RoguelikeToolkit.Entities.svg)](https://www.nuget.org/packages/RoguelikeToolkit.Entities)
[![openupm](https://img.shields.io/npm/v/com.rogueliketoolkit.entities?label=openupm&registry_uri=https://package.openupm.com)](https://openupm.com/packages/com.rogueliketoolkit.entities/)

Data-driven entity templates for [DefaultEcs](https://github.com/Doraku/DefaultEcs), in the spirit of
[Ultimate ADOM's moddable ECS](https://www.ultimate-adom.com/index.php/2018/10/25/making-ultimate-adom-moddable-by-using-entity-component-systems/):
describe entities in YAML/JSON, inherit and compose them, spawn them into a `DefaultEcs.World`.

Targets `net10.0` and `netstandard2.1` (Unity 2021.3+, IL2CPP-safe). MIT.

## Install

- **.NET:** `dotnet add package RoguelikeToolkit.Entities` (depends on DefaultEcs and YamlDotNet only)
- **Scripting (optional):** `dotnet add package RoguelikeToolkit.Entities.Scripting.Jint` (adds Jint)
- **Unity:** see [Unity / IL2CPP](#unity--il2cpp).

## Features

- **YAML and JSON support:** Entity templates can be written in human-readable `.yaml` or `.json` formats.
- **Inheritance:** Templates can inherit from one or more base templates, mixing components and tags together.
- **Embedded templates:** Hierarchies are fully supported, you can embed child entities inside templates.
- **Scripts (optional package):** Components can carry JavaScript (Jint) scripts for data-driven behavior; parsed once, shared, AOT-safe.
- **Dice:** `Dice`-typed component members are parsed from dice notation (`2d6+3`, `4d6k3`); built in, no extra dependencies.
- **Custom value types:** register a parser once (`TemplateValueParsers.Register<T>(...)`) and template strings convert
  to your type; numbers convert range-checked and never lose data silently.

## Quick Start

### 1. Define Templates

Create a file named `templates.yaml` in your project containing your entity definitions. A file that holds only named
blocks, like this one, defines one template per block:

```yaml
# A base template with generic components
EnemyBase:
  Tags:
    - AI
    - CanMove
  Components:
    Health:
      Max: 10
      Current: 10
    Speed:
      Value: 5

# A concrete template that inherits the EnemyBase
Goblin:
  Inherits:
    - EnemyBase
  Tags:
    - Goblin
  Components:
    Attack:
      Damage: "1d4" # This will automatically be parsed into a Dice object!
    Health:
      Max: 15 # Overrides the EnemyBase's Health Max value
```

### 2. Define Components

Template values are written to properties; the class or struct name (or `[Component(Name = "...")]`) is the key used in templates:

```csharp
[Component] public class Health { public int Max { get; set; } public int Current { get; set; } }
[Component] public class Speed { public int Value { get; set; } }
[Component] public class Attack { public Dice? Damage { get; set; } }
```

### 3. Loading Templates & Creating Entities

Load these templates and generate DefaultEcs entities easily:

```csharp
using DefaultEcs;
using RoguelikeToolkit.Entities.Repository;
using RoguelikeToolkit.Entities.Factory;

var world = new World();
var repository = new EntityTemplateRepository();

// Load the templates
repository.LoadTemplateFolder("path/to/my/templates");

// Initialize the factory
var factory = new EntityFactory(repository, world);

// Optional: fail at startup if any template cannot be spawned
factory.ValidateTemplates();

// Create the entity!
if (factory.TryCreate("Goblin", out Entity goblinEntity))
{
    // The goblinEntity now has:
    // - Health component (Max: 15, Current: 0) -- inheritance overrides whole components, not single fields
    // - Speed component (Value: 5)
    // - Attack component (Damage: 1d4)
    // - Tags: "AI", "CanMove", "Goblin"
}
```

## Advanced Examples

### Embedded Entities

You can embed child entities into another template. When `EntityFactory` creates an `OrcRider`, it also creates the embedded `Wolf` and automatically assigns it as a child using `DefaultEcs.Entity.SetAsParentOf`.

```yaml
Wolf:
  Components:
    Speed:
      Value: 10

OrcRider:
  Components:
    Health:
      Max: 20
      Current: 20
  # An empty block embeds the template of that name
  Wolf: {}
```

Give the block content to describe the child in place, or `Inherits` to start from another template under a different
name:

```yaml
Mount:
  Inherits: [Wolf]
  Tags: [Saddled]
```

An empty block whose name matches no template fails when the parent is compiled.

### Querying Templates

```csharp
repository.TryGetByName("Goblin", out var template); // O(1), case-insensitive

// Tag index: cost follows the matches, not the repository size.
// Requires ALL tags; an empty query returns every template.
var meleeEnemies = repository.GetByTags("AI", "CanMove");
```

### Spawning at Scale

A template is compiled on its first spawn: inheritance is resolved, component types are looked up and values are
converted once. Later spawns only create the entity and set its components. Struct components are the cheapest: as long as
they hold nothing mutable, one prepared value is copied into each entity.

```csharp
for (var i = 0; i < 2000; i++)
{
    factory.TryCreate("Goblin", out var goblin);
}
```

Global components are first-write-wins: the first spawned entity sets the world's
shared copy, later spawns link to it. Dice strings (`"1d4"`) share one parse per
distinct expression; scripts likewise share one parsed, immutable instance per distinct source.

### Dice

`Dice` (namespace `RoguelikeToolkit.Entities`) members are populated from template strings, or parse one directly:

```csharp
var damage = Dice.Parse("2d6+3");
damage.Roll();                  // thread-local random source
damage.Roll(new Random(seed));  // reproducible rolls (replays, tests)
Dice.TryParse(text, out var d); // no exceptions on bad input
```

| Syntax | Meaning |
| --- | --- |
| `NdS`, `dS` | N dice with S sides (N defaults to 1); each die rolls 1..S inclusive |
| `d%`, `Nd%` | percentile dice (S = 100) |
| `NdSkK`, `NdSkhK` | roll N, keep the K highest |
| `NdSklK` | roll N, keep the K lowest |
| `NkK` | roll-and-keep shorthand: N d10, keep the K highest |
| `+ - * /`, `( )`, unary `-` | integer arithmetic; `/` truncates toward zero; overflow throws |

Case-insensitive, whitespace ignored. Bounds: at most 1000 dice per term, 1,000,000 sides. Expressions are compiled
once to a flat postfix program; rolling is allocation-free in steady state and instances are safe to share across threads.

### Template value conversion

Template scalars convert to component member types in this order: already assignable; a parser registered for the
member type; enums (case-insensitive name or number); primitives, `string`, `decimal` (invariant culture);
`Guid`, `TimeSpan`, `DateTime`, `DateTimeOffset`, `Uri`, `Version` from strings. Out-of-range numbers throw
`OverflowException`, and a fractional number assigned to an integral member throws `FormatException` (`2.0` is fine,
`2.5` is not). Anything else throws `InvalidCastException` naming the type. Register parsers for your own types:

```csharp
TemplateValueParsers.Register(static s => Color.FromHex(s)); // thread-safe, last registration wins
```

An unquoted value keeps its text when the member is a `string` (`007`, `1.10`), and parsers receive that text too.

`Dice` is registered out of the box. Register parsers before the first spawn. They run on every spawn, so cache inside the parser when the parsed value is
immutable (the dice and script parsers share one instance per distinct source text).

### Scripts

Scripting is a separate package, `RoguelikeToolkit.Entities.Scripting.Jint`, so the core library carries no
JavaScript engine. Register it once at startup:

```csharp
using RoguelikeToolkit.Entities.Scripting.Jint;

EntityScripting.Register(); // before spawning templates with script members
```

Script-typed component members (`EntityScript`, `EntityComponentScript`, `EntityInteractionScript`, `Script`) are
then populated from template strings. Without the registration, spawning such a template throws
`InvalidCastException` naming the script type.

```yaml
Components:
  Behavior:
    OnHit: |
      var h = entity.GetComponent(Health);
      h.Current -= damage;
      entity.SetComponent(Health, h);
    Regen: component.Current += amount;
```

```csharp
[Component]
public class Behavior
{
    public EntityScript? OnHit { get; set; }
    public EntityComponentScript? Regen { get; set; }
}

// one host per thread / simulation loop; it owns the (single) Jint engine
using var host = new ScriptHost(new ScriptHostOptions { ReferenceTypes = new[] { typeof(Health) } });

var behavior = goblin.Get<Behavior>();
behavior.OnHit!.ExecuteOn(host, ref goblin, ("damage", 4));
behavior.Regen!.TryExecuteOn<Health>(host, goblin, ("amount", 2)); // writes the component back via Entity.Set
```

- Scripts are immutable and hold no state: each distinct source is parsed once per process and the instance is shared by
  every entity spawned from the template. Keep state in components.
- Each execution runs in its own function scope (`var`/`function` do not leak between scripts, `return` exits early);
  bindings (`entity`, `component`, `source`/`target`, arguments) are cleared afterwards.
- In scripts, `entity.HasComponent/GetComponent/SetComponent/RemoveComponent(Type)` take any type exposed via
  `ScriptHostOptions.ReferenceTypes` (the same calls exist in C# as `EntityComponentExtensions`). Value-type components come back as copies: write them back with `SetComponent`.
- Limits: 500 statements and recursion depth 1024 per execution by default; `Timeout` and `MemoryLimitBytes` are opt-in.
- `ScriptHost` is not thread-safe (neither is a Jint engine); scripts are, and can run on any number of hosts.

### Catching Template Typos

A template property that matches no component member (renamed property, field
instead of property) warns instead of silently dropping. Hard failures (unknown
component type, null value, cycles) throw with template + member context. A typo warns once per template, when it is compiled.
`factory.ValidateTemplates()` compiles everything up front and reports all broken templates in one `AggregateException`.

```csharp
using RoguelikeToolkit.Entities;

EntityDiagnostics.WarningHandler = message => Console.WriteLine($"[template] {message}");
```

### Save / Load

`EntityPersistence` saves every entity of a world to a stream: component values, tags, parents, references between
entities, disabled state and global components. Loading replaces the world's entities and needs no templates.

```csharp
using RoguelikeToolkit.Entities.Persistence;

var saves = new EntityPersistence(world).Ignore<Sprite>(); // leave out what the game can rebuild

using (var file = File.Create("entities.sav"))
    saves.Save(file);

using (var file = File.OpenRead("entities.sav"))
    saves.Load(file); // throws InvalidDataException and keeps the world's entities if the save is unusable
```

Entities keep the values they were saved with, so editing a template never changes creatures in an existing save.
Components need `[Component]` or `IValueComponent<T>`. See [docs/usage.md](docs/usage.md#saveload) for what a component
may contain, and for renamed components and upgrades of old saves.

### Modding / Hot-Reload

Loading is additive and folder loads are atomic — on any failure an
`AggregateException` (one inner exception per file) is thrown and the repository
is left unchanged:

```csharp
await repository.LoadTemplateFolderAsync("Mods/Extra", cancellationToken);
```

To hot-reload a whole mod, load it into a fresh `EntityTemplateRepository` + `EntityFactory` pair and drop the old one.
For a single template use `repository.RemoveTemplate(name)`, load the new version, and call
`factory.InvalidateEffectiveTemplateCache()`.

### Template Format

Author in YAML (comments, readability), ship JSON or a packed single file for
spawn-time loading — the same loader reads both (`.yaml` / `.json`,
case-insensitive). A file is either one template, named after the file, or a pack of named templates. It is a pack when
its top level holds nothing but named blocks; any template property there (`Components`, `Tags`, `Inherits`, `Name`,
`Description`, `$ref`, `$merge-ref`) makes it a single template whose blocks are embedded children. Relative `$ref` / `$merge-ref` paths resolve against the
referencing file's directory.

## Unity / IL2CPP

The `netstandard2.1` build has no Reflection.Emit on the load/spawn path and no `dynamic`, so it runs under IL2CPP.
CI runs a NativeAOT smoke test (stricter than IL2CPP: no JIT, no runtime generic instantiation, full trimming) on
every PR to keep it that way.

### Install

The UPM package `com.rogueliketoolkit.entities` ships the prebuilt `netstandard2.1` DLL; the optional
`com.rogueliketoolkit.entities.scripting.jint` adds scripting. Their third-party dependencies (DefaultEcs and
YamlDotNet for core, Jint for scripting) come from [UnityNuGet](https://github.com/bdovaz/UnityNuGet) as
`org.nuget.*` packages instead of being bundled: Unity refuses two copies of the same DLL, and Jint/YamlDotNet are
shared with `RoguelikeToolkit.World`. Add both scoped registries to `Packages/manifest.json`:

```json
{
  "scopedRegistries": [
    {
      "name": "OpenUPM",
      "url": "https://package.openupm.com",
      "scopes": ["com.rogueliketoolkit"]
    },
    {
      "name": "UnityNuGet",
      "url": "https://unitynuget-registry.openupm.com",
      "scopes": ["org.nuget"]
    }
  ],
  "dependencies": {
    "com.rogueliketoolkit.entities": "6.0.0",
    "com.rogueliketoolkit.entities.scripting.jint": "6.0.0"
  }
}
```

Drop the scripting line if you do not use scripts. (`openupm add com.rogueliketoolkit.entities` does the OpenUPM half.)

**Without registries:** every GitHub Release also carries `RoguelikeToolkit.Entities-<version>-unity-plugins.zip`
with the whole DLL closure plus a `link.xml`. Unzip into `Assets/Plugins/RoguelikeToolkit.Entities/`, skipping any DLL
your project already has (`System.Runtime.CompilerServices.Unsafe` often is).

### Runtime notes

- **Unity 2022.1+:** works as is.
- **Older IL2CPP / NativeAOT:** register each component type once at startup so its closed generic code exists:
  `AotComponentRegistry.Register<Health>();`
- **Managed code stripping:** the package hands UnityLinker its own `link.xml` (an editor hook; Unity ignores
  `link.xml` files inside packages), preserving this library, DefaultEcs and YamlDotNet (the scripting package does
  the same for itself and Jint). Your
  component types (and the types of their nested struct/class members) are populated by reflection only, so they
  need `[Preserve]` or a `link.xml` of your own under `Assets/`:

  ```xml
  <linker>
    <assembly fullname="MyGame.Components" preserve="all" />
  </linker>
  ```
- **Scripts:** Jint is a pure managed interpreter (no IL emission). Script interop reaches your component types by
  reflection, so they need the same stripping protection. Leave `ScriptHostOptions.MemoryLimitBytes` off on IL2CPP
  (Jint polls `GC.GetAllocatedBytesForCurrentThread` per statement). Jint is pinned to the version
  `RoguelikeToolkit.World.Scripting.Jint` uses: a Unity project can only hold one.

## Docs

- [Wiki](https://github.com/myarichuk/RoguelikeToolkit.Entities/wiki) — getting started, template reference, Unity guide, recipes, troubleshooting.
- [Usage guide](docs/usage.md) — querying, spawning, pooling, save/load, modding, examples.
- [Architecture](docs/architecture.md) — internal creation and inheritance flow.
- [Integration decisions](docs/integrations.md) — why each dependency / perf choice stands.

## Benchmarks & Stress Tests

```bash
dotnet run --project benchmarks/RoguelikeToolkit.Entities.Benchmarks -c Release
dotnet test Library.sln
```

Benchmarks (BenchmarkDotNet, allocation + time) catch perf/allocation regressions;
the test suite includes stress tests (mass spawn, mass load, concurrent reads).
See [benchmarks/README.md](benchmarks/README.md).

Baseline (BenchmarkDotNet 0.15.8;
spawn rows are per 100-entity batch, resolve rows per single cold resolve + 1 spawn):

| Benchmark | Mean | Allocated |
|---|---|---|
| `Load_200_Templates` | 11.54 ms | 5.02 MB |
| `BulkLoad_Then_QueryByTag` | 10.10 ms | 4.76 MB |
| `FolderLoad_200_Files` | 9.56 ms | 6.63 MB |
| `Resolve_Cold_SingleLevel` | 69.59 us | 6.77 KB |
| `Resolve_Cold_TwoLevel` | 52.25 us | 9.23 KB |
| `Spawn_Simple` | 155.2 us | 46.13 KB |
| `Spawn_WithEmbedded` | 373.6 us | 118.78 KB |
| `Spawn_ManyComponents` | 232.6 us | 64.31 KB |

The `Load` rows were measured on Apple M2 (macOS, .NET 10.0.12), the `Resolve` and `Spawn` rows on a 4-core Xeon 2.10 GHz
(Linux, .NET 10.0.16). Do not compare times between the two groups; allocations are comparable.

## Releases

Merging a PR into `main` computes the next version from conventional commits (GitVersion: `feat` minor, `fix`/others
patch, `!`/`BREAKING CHANGE` major), tags `vX.Y.Z`, writes the GitHub Release and publishes the NuGet package plus the
UPM tarball and plugins zip (`tools/upm/pack.py`, template in `upm/com.rogueliketoolkit.entities`) as release assets,
which OpenUPM picks up.

