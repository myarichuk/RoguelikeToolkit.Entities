# Usage: querying, spawning, pooling, save/load, modding

## Querying templates

```csharp
repository.TryGetByName("goblin", out var template); // O(1), case-insensitive
var fighters = repository.GetByTags("enemy", "melee"); // inverted index: cost follows matches, not repo size
var all = repository.GetByTags(); // empty query returns everything
```

`GetByTags` requires ALL tags and is case-insensitive. The index reflects tags as of load;
mutating a loaded template afterwards does not update it (call
`EntityFactory.InvalidateEffectiveTemplateCache()` and prefer re-loading for mod content).

Live entities use `EntityExtension`: `entity.HasTags("enemy")`,
`parent.GetChildrenWithTags("enemy")`.

## Spawning

```csharp
var factory = new EntityFactory(repository, world);
if (factory.TryCreate("goblin", out var entity)) { /* ... */ }
```

Each template is compiled into a spawn plan on first use (inheritance resolved, component types looked up, values
converted), together with its children, which are linked with `SetAsParentOf`. If a spawn throws, the partially built entity
and its children are removed from the world. `factory.ValidateTemplates()` compiles everything up front. Components are
never shared between entities:
dice strings and scripts share one parsed, immutable instance per distinct source (scripts hold no
execution state; the `ScriptHost` passed at execution does). Global components are first-write-wins: the first spawned
entity sets the world's copy, later spawns link to it.

Template typos surface through `EntityDiagnostics.WarningHandler`: a template property that matches
no component member (renamed property, field instead of property) warns instead of silently dropping.
Hard failures (unknown component type, null value, cycles) throw with template + member context.

## Pooling

Entity recycling is DefaultEcs' job (`World`). The library only pools short-lived traversal buffers
(`Queue`/`Stack` in `EmbeddedTemplateGraphIterator`, entity sets in `EntityExtensions`) through a
small internal bounded lock-free pool. Pooled containers are cleared
on return and iterators are single-threaded; spawning itself rents nothing per spawn.

## Save/load

`EntityPersistence.Save(Stream)` writes all entities and global components, `Load(Stream)` replaces them with the saved
ones. Streams can be forward-only, so with RoguelikeToolkit.DataStore the save joins the turn's transaction:
`blobs.Write("entities", saves.Save)`.

- `Load` checks the whole save first. A damaged, newer or unsuitable save throws `InvalidDataException` and the world
  keeps its entities.
- Loaded entities are new. Look up entities the game holds outside of components again (the player, for example, by
  tag). DefaultEcs subscriptions fire for the removed and the added entities.
- The same state gives the same bytes, and a changed number changes only its own bytes. A spawn, a death or a changed
  text moves the bytes after it.

### What a component may contain

All fields are saved, private ones and those behind auto-properties included. Mark the rest `[field: NonSerialized]`.

| Value | Saved as |
| --- | --- |
| numbers, `bool`, `char`, `string`, `decimal`, nullables | the value |
| enums | the name, so members may be reordered but not renamed |
| `Dice`, scripts (after `EntityScripting.Register()`), types with `TemplateValueParsers.Register(parse, format)` | text |
| `Guid`, `TimeSpan`, `DateTime`, `DateTimeOffset`, `Uri`, `Version` | text |
| `T[]`, `List<T>`, `HashSet<T>`, `Dictionary<K, V>`, or an interface holding one | the items; comparers: default, ordinal, ordinal ignoring case |
| `Entity` | a reference to the loaded entity; `default` if it was disposed |
| your classes and structs, `Vector2`, tuples | field by field; objects used twice stay one object, cycles work |
| a derived type in a base, interface or `object` member | needs `AllowType<T>("name")` |

Everything else (delegates, multi-dimensional arrays, engine nodes, other collections, chains deeper than 128 objects)
makes `Save` throw `NotSupportedException` naming the component and member, before anything reaches the stream.
Values shared between entities with `SetSameAs` become separate copies when they are structs.

### Old saves

Components and members are found by name. A new member keeps the value
the parameterless constructor gives it (zero or null without one), a removed one is dropped with
a warning through `EntityDiagnostics`, and an `int` that became a `long` just works. The rest is up to the game:

```csharp
var saves = new EntityPersistence(world);
if (savedGameVersion < 3) // the version the game keeps for the whole save
{
    saves.Rename<Health>("HitPoints")  // was called HitPoints
        .Ignore("Stench")              // no longer exists
        .Upgrade<OldSpeed, Speed>("Speed", old => new Speed { TilesPerTurn = old.Value / 10f });
}

saves.Load(stream);

public struct OldSpeed { public int Value { get; set; } } // the old members, without [Component]
```

`EntityPersistence.FormatVersion` is the version of the storage format itself. Every release reads all older ones.

### Unity and AOT

Saving uses reflection only. On top of `AotComponentRegistry.Register<T>()` per component, keep the fields and
constructors of nested types from being stripped (`link.xml` or `[Preserve]`).

## Modding / hot-reload

Loading is additive: `LoadTemplate` / `LoadTemplateFolder` reject duplicate names with
`TemplateAlreadyExistsException`. Folder loads are atomic — parsing runs in parallel off to the
side, and on any failure an `AggregateException` (one inner exception per file) is thrown with the
repository left unchanged:

```csharp
await repository.LoadTemplateFolderAsync("Mods/Extra", cancellationToken);
```

To hot-reload a mod, load it into a fresh `EntityTemplateRepository` (+ `EntityFactory`) and drop the old pair, or replace
single templates with `RemoveTemplate` + `LoadTemplate`. If you replace or mutate an already-loaded template in place,
call `factory.InvalidateEffectiveTemplateCache()`; plain loading never needs it.

## Template format (YAML vs JSON)

Write YAML for authoring (comments, anchors, readability), ship JSON (or a packed single file) for
spawn-time loading — the same loader reads both (`.yaml`/`.json`, extension case-insensitive).
A file whose top level holds only named blocks is a pack: one template per block.
Only the last extension is stripped, so `boss.final.yaml` loads as `boss.final`. Relative
`$ref` / `$merge-ref` paths resolve against the referencing file's directory.

```yaml
Components:
  foobar:
    stringProperty: abcdef
    numProperty: 123
Tags: [enemy, melee]
Inherits: [base-fighter]
sword:
  Components:
    foobar:
      stringProperty: sharp
```
