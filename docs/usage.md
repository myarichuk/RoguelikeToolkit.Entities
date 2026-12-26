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

There is no built-in save format. The recommended pattern: persist the template name plus dynamic
component state, then load by re-spawning and re-applying state:

```csharp
// save
Save(enemyTemplateName, entity.Get<Health>().Value, entity.Get<Position>());
// load
factory.TryCreate(savedTemplateName, out var entity);
entity.Set(new Health { Value = savedHp });
```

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
