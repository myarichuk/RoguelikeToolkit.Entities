using DefaultEcs;
using RoguelikeToolkit.Entities;
using RoguelikeToolkit.Entities.Components;
using RoguelikeToolkit.Entities.Extensions;
using RoguelikeToolkit.Entities.Factory;
using RoguelikeToolkit.Entities.Persistence;
using RoguelikeToolkit.Entities.Repository;
using RoguelikeToolkit.Entities.Scripting.Jint;

// Statically known closed generics: what a stricter AOT runtime needs (optional on IL2CPP 2022.1+).
AotComponentRegistry.Register<Health>();
AotComponentRegistry.Register<Stats>();
AotComponentRegistry.Register<Inventory>();
AotComponentRegistry.Register<Speed>();
AotComponentRegistry.Register<Weapon>();
AotComponentRegistry.Register<Rules>();
AotComponentRegistry.Register<Behavior>();
AotComponentRegistry.Register<Diary>();

// script members in templates (Behavior.OnHit/Regen) parse through the Jint package's template parsers
EntityScripting.Register();

var dir = Path.Combine(Path.GetTempPath(), "rltk-aot-smoke-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(dir);
File.WriteAllText(Path.Combine(dir, "EnemyBase.yaml"), """
Tags: [AI, CanMove]
Components:
  Health: { Max: 10, Current: 10 }
  Speed: 5
  Rules: { Difficulty: hard }
""");
File.WriteAllText(Path.Combine(dir, "Goblin.yaml"), """
Inherits: [EnemyBase]
Tags: [Goblin]
Components:
  Health: { Max: 15 }
  Stats: { Strength: 3, Nested: { Luck: 7, Label: lucky } }
  Inventory: { Gold: 12, Bag: { Slots: 4 } }
  Weapon: { Damage: 1d4+1 }
  Behavior:
    OnHit: |
      var h = entity.GetComponent(Health);
      h.Current = h.Max - damage;
      entity.SetComponent(Health, h);
      entity.GetComponent(Inventory).Gold += 1;
    Regen: component.Current += amount;
""");

var warnings = new List<string>();
EntityDiagnostics.WarningHandler = warnings.Add;

var repository = new EntityTemplateRepository();
repository.LoadTemplateFolder(dir);
using var world = new World();
var factory = new EntityFactory(repository, world);

var failures = new List<string>();
void Check(bool ok, string what)
{
    if (!ok)
    {
        failures.Add(what);
    }
}

Check(factory.TryCreate("Goblin", out var goblin), "spawn Goblin");
// inheritance overrides whole components (shallow merge), so Current is not inherited
Check(goblin.Get<Health>().Max == 15 && goblin.Get<Health>().Current == 0, "struct component + inheritance override");
Check(goblin.Get<Speed>().Value == 5, "value component");
Check(goblin.HasTags(new[] { "AI", "Goblin" }), "template tags on the entity");
Check(goblin.Get<Stats>().Strength == 3 && goblin.Get<Stats>().Nested.Luck == 7 && goblin.Get<Stats>().Nested.Label == "lucky", "nested struct");
Check(goblin.Get<Inventory>().Gold == 12 && goblin.Get<Inventory>().Bag?.Slots == 4, "class component + nested class");
Check(goblin.Get<Weapon>().Damage != null, "dice conversion");
Check(goblin.Get<Rules>().Difficulty == "hard" && world.Get<Rules>().Difficulty == "hard", "global component");

for (var i = 0; i < 1000; i++)
{
    Check(factory.TryCreate("Goblin", out _), "mass spawn");
}

// scripting: Jint interpreter, reflection-only interop (no Reflection.Emit, no dynamic)
using (var host = new ScriptHost(new ScriptHostOptions { ReferenceTypes = new[] { typeof(Health), typeof(Inventory) } }))
{
    var behavior = goblin.Get<Behavior>();
    behavior.OnHit!.ExecuteOn(host, ref goblin, ("damage", 4));
    Check(goblin.Get<Health>().Current == 11 && goblin.Get<Inventory>().Gold == 13, "entity script + component interop");
    Check(behavior.Regen!.TryExecuteOn<Health>(host, goblin, ("amount", 2)) && goblin.Get<Health>().Current == 13, "component script on struct");
    Check(factory.TryCreate("Goblin", out var other) && ReferenceEquals(other.Get<Behavior>().OnHit, behavior.OnHit), "template scripts shared");
}

Check(repository.GetByTags("AI", "CanMove").Count() >= 1, "tag query");

// saving and loading: fields through reflection, collections created at runtime
goblin.Set(new Diary
{
    Turns = new[] { 1, 2 },
    Notes = new List<int> { 3 },
    Seen = new HashSet<int> { 4, 5 },
    Kills = new Dictionary<string, int> { ["Orc"] = 6 },
    Rolls = new List<double> { 0.5 },
    Friend = world.First(entity => entity != goblin),
});
using (var stream = new MemoryStream())
{
    new EntityPersistence(world).Save(stream);
    stream.Position = 0;
    using var loadedWorld = new World();
    new EntityPersistence(loadedWorld).Load(stream);

    var loaded = loadedWorld.First(entity => entity.Has<Diary>());
    var diary = loaded.Get<Diary>();
    Check(loadedWorld.Count() == world.Count(), "loaded entity count");
    Check(loaded.Get<Health>().Current == 13 && loaded.Get<Speed>().Value == 5, "loaded structs");
    Check(loaded.Get<Stats>().Nested.Label == "lucky" && loaded.Get<Inventory>().Bag?.Slots == 4, "loaded nested values");
    Check(loaded.Get<Weapon>().Damage?.Expression == "1d4+1", "loaded dice");
    Check(ReferenceEquals(loaded.Get<Behavior>().OnHit, goblin.Get<Behavior>().OnHit), "loaded script");
    Check(ReferenceEquals(loaded.Get<Rules>(), loadedWorld.Get<Rules>()), "loaded global component");
    Check(loaded.HasTags(new[] { "AI", "Goblin" }), "loaded tags");
    Check(
        diary.Turns?.Sum() == 3 && diary.Notes?.Single() == 3 && diary.Seen?.Sum() == 9 && diary.Kills?["Orc"] == 6 && diary.Rolls?.Single() == 0.5,
        "loaded collections");
    Check(diary.Friend.IsAlive && diary.Friend.World == loadedWorld, "loaded entity reference");
}

Directory.Delete(dir, recursive: true);

// expected: one first-write-wins warning per extra spawn of the global Rules component, nothing else
var unexpected = warnings.Where(w => !w.Contains("first write wins")).ToList();
Check(unexpected.Count == 0, "unexpected warnings: " + string.Join(" | ", unexpected));

if (failures.Count > 0)
{
    Console.WriteLine("AOT SMOKE FAILED: " + string.Join("; ", failures.Distinct()));
    return 1;
}

Console.WriteLine("AOT SMOKE OK");
return 0;

[Component]
public struct Health
{
    public int Max { get; set; }

    public int Current { get; set; }
}

public struct Speed : IValueComponent<int>
{
    public int Value { get; set; }
}

[Component]
public struct Stats
{
    public int Strength { get; set; }

    public Luckiness Nested { get; set; }
}

public struct Luckiness
{
    public int Luck { get; set; }

    public string Label { get; set; }
}

[Component]
public class Inventory
{
    public int Gold { get; set; }

    public Bag? Bag { get; set; }
}

public class Bag
{
    public int Slots { get; set; }
}

[Component]
public class Weapon
{
    public Dice? Damage { get; set; }
}

[Component]
public class Behavior
{
    public EntityScript? OnHit { get; set; }

    public EntityComponentScript? Regen { get; set; }
}

[Component]
public class Diary
{
    public int[]? Turns { get; set; }

    public List<int>? Notes { get; set; }

    public HashSet<int>? Seen { get; set; }

    public Dictionary<string, int>? Kills { get; set; }

    public IReadOnlyList<double>? Rolls { get; set; }

    public Entity Friend { get; set; }
}

[Component(IsGlobal = true)]
public class Rules
{
    public string? Difficulty { get; set; }
}
