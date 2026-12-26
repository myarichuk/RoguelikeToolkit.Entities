using System.Numerics;
using DefaultEcs;
using RoguelikeToolkit.Entities.Components;
using RoguelikeToolkit.Entities.Extensions;
using RoguelikeToolkit.Entities.Factory;
using RoguelikeToolkit.Entities.Persistence;
using RoguelikeToolkit.Entities.Repository;
using RoguelikeToolkit.Entities.Scripting.Jint;

#pragma warning disable CS1591
namespace RoguelikeToolkit.Entities.Tests;

public enum SavedMood
{
    Calm,
    Angry,
}

public interface ISavedEffect
{
}

[Component]
public struct SavedHealth
{
    public int Max { get; set; }

    public int Current { get; set; }
}

public struct SavedGold : IValueComponent<int>
{
    public int Value { get; set; }
}

public class SavedCreatureBase
{
    private int _secret;

    public int Secret() => _secret;

    public void SetSecret(int value) => _secret = value;
}

[Component]
public class SavedCreature : SavedCreatureBase
{
    private int _secret = 7;

    public SavedCreature(string id) => Id = id;

    public string Id { get; }

    public int OwnSecret
    {
        get => _secret;
        set => _secret = value;
    }

    public SavedMood Mood { get; set; }

    public SavedMood? MaybeMood { get; set; }

    public Dice? Damage { get; set; }

    public double Weight { get; set; }

    public decimal Price { get; set; }

    public ulong Big { get; set; }

    public char Glyph { get; set; }

    public Vector2 Position { get; set; }

    public (int X, string? Y) Pair { get; set; }

    public Guid Unique { get; set; }

    public TimeSpan Age { get; set; }

    public DateTime Born { get; set; }

    [field: NonSerialized]
    public object? Cache { get; set; }

    public event Action? Died;

    public void Kill() => Died?.Invoke();
}

[Component]
public class SavedCollections
{
    public int[]? Array { get; set; }

    public List<string?>? List { get; set; }

    public HashSet<int>? Set { get; set; }

    public Dictionary<string, int>? Map { get; set; }

    public IReadOnlyList<int>? AsInterface { get; set; }

    public List<object>? Loose { get; set; }

    public HashSet<Entity>? Entities { get; set; }
}

public class SavedNode
{
    public string? Name { get; set; }

    public SavedNode? Next { get; set; }
}

[Component]
public class SavedGraph
{
    public SavedNode? First { get; set; }

    public SavedNode? Second { get; set; }

    public object? Any { get; set; }

    public ISavedEffect? Effect { get; set; }
}

public class SavedPoison : ISavedEffect
{
    public int Turns { get; set; }
}

[Component]
public class SavedTarget
{
    public Entity Entity { get; set; }
}

[Component(IsGlobal = true)]
public class SavedRules
{
    public string? Difficulty { get; set; }
}

[Component(IsGlobal = true)]
public struct SavedClock
{
    public int Turn { get; set; }
}

[Component]
public class SavedScripted
{
    public EntityScript? OnHit { get; set; }
}

[Component]
public class SavedNewShape
{
    public string? Name { get; set; }

    public long Count { get; set; }

    public int Added { get; set; } = 5;

    public SavedNode? Kept { get; set; }
}

[Component]
public class SavedOldShape
{
    public string? Name { get; set; }

    public int Count { get; set; }

    public SavedNode? Dropped { get; set; }

    public SavedNode? Kept { get; set; }
}

public class SavedUnnamed
{
    public int Value { get; set; }
}

// other tests of this class count warnings, and the handler is process-wide
[Collection("SequentialWarningHook")]
public sealed class EntityPersistenceTests : IDisposable
{
    // FillSampleWorld as written by format version 1. Never regenerate it: when the format changes, add a sample of
    // the new version next to it, because old saves have to stay readable.
    private const string Version1Sample =
        "UkxURQEAAAAuBAAAtySLuNABAAACAAAAAQAAAAAAAAAAEQAADgQAAABoYXJkAAAAAAACAAAAAQAAAAIAAAAFAAAAAwAAAAARAQAUAgAAAAYBAA" +
        "AABgIAAAAAABUCAAAADgEAAABhABUIAAAAAQEC/wMCBP3/BQQABwUAAAAI+v////////8KAADgQBcCAQAAAA4EAAAAR29sZAYBAAAAFgACAAAA" +
        "BgUAAAAGBAAAAAQAAAAAEQIADggAAAAwMTozMDowMAn//////////w4cAAAAMjAyNi0wMS0wMlQwMzowNDowNS4wMDAwMDAwWg8FAAAAAA1AAA" +
        "4FAAAAb3JjLTEADwYAAAARAwAGBAAAAA4EAAAAZm91chEEAAoAAMA/CgAAAMAM4gQAAAAAAAAAAAAAAAACAAYAAAAADiQAAAA2Zjk2MTlmZi04" +
        "Yjg2LWQwMTEtYjQyZC0wMGMwNGZjOTY0ZmYLmpmZmZmZuT8GBwAAAAcAAAABEQUABgUAAAAIAAAAABEGAAYDAAAABgoAAAAAAAAAAgEBAAAAAQ" +
        "AAAP////8CAAAACQAAAAARBwAAEgoAAAARCAAGAwAAABEJAA4EAAAAbG9vcBMCAAAAJwAAAAALAAAAABEKABABAAAADAAAAAoAAABTYXZlZFJ1" +
        "bGVzAgAAAEFJBAAAAEJvc3MQAAAAU2F2ZWRDb2xsZWN0aW9ucw0AAABTYXZlZENyZWF0dXJlBQAAADJkNiszBQAAAEFuZ3J5CQAAAFNhdmVkR2" +
        "9sZAsAAABTYXZlZEhlYWx0aAoAAABTYXZlZEdyYXBoBgAAAHBvaXNvbgsAAABTYXZlZFRhcmdldAsAAAABAAAACgAAAERpZmZpY3VsdHkHAAAA" +
        "BQAAAEFycmF5CwAAAEFzSW50ZXJmYWNlCAAAAEVudGl0aWVzBAAAAExpc3QFAAAATG9vc2UDAAAATWFwAwAAAFNldBAAAAADAAAAQWdlAwAAAE" +
        "JpZwQAAABCb3JuBgAAAERhbWFnZQQAAABEaWVkBQAAAEdseXBoAgAAAElkCQAAAE1heWJlTW9vZAQAAABNb29kBAAAAFBhaXIIAAAAUG9zaXRp" +
        "b24FAAAAUHJpY2U5AAAAUm9ndWVsaWtlVG9vbGtpdC5FbnRpdGllcy5UZXN0cy5TYXZlZENyZWF0dXJlQmFzZS5fc2VjcmV0BgAAAFVuaXF1ZQ" +
        "YAAABXZWlnaHQHAAAAX3NlY3JldAIAAAAFAAAASXRlbTEFAAAASXRlbTICAAAAAQAAAFgBAAAAWQEAAAAFAAAAVmFsdWUCAAAABwAAAEN1cnJl" +
        "bnQDAAAATWF4BAAAAAMAAABBbnkGAAAARWZmZWN0BQAAAEZpcnN0BgAAAFNlY29uZAEAAAAFAAAAVHVybnMCAAAABAAAAE5hbWUEAAAATmV4dA" +
        "EAAAAGAAAARW50aXR5";

    private readonly World _world = new();
    private readonly World _loaded = new();
    private readonly List<string> _warnings = new();

    public EntityPersistenceTests() => EntityDiagnostics.WarningHandler = _warnings.Add;

    public void Dispose()
    {
        EntityDiagnostics.WarningHandler = null;
        _world.Dispose();
        _loaded.Dispose();
    }

    [Fact]
    public void All_kinds_of_members_come_back()
    {
        var creature = new SavedCreature("orc-1")
        {
            OwnSecret = 11,
            Mood = SavedMood.Angry,
            MaybeMood = SavedMood.Angry,
            Damage = Dice.Parse("2d6+3"),
            Weight = 0.1,
            Price = 12.50m,
            Big = ulong.MaxValue,
            Glyph = '@',
            Position = new Vector2(1.5f, -2),
            Pair = (4, "four"),
            Unique = Guid.NewGuid(),
            Age = TimeSpan.FromTicks(123456789),
            Born = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
            Cache = new object(),
        };
        creature.SetSecret(22);
        _world.CreateEntity().Set(creature);

        var result = Reload().Single().Get<SavedCreature>();

        Assert.NotSame(creature, result);
        Assert.Equal("orc-1", result.Id);
        Assert.Equal(11, result.OwnSecret);
        Assert.Equal(22, result.Secret());
        Assert.Equal(SavedMood.Angry, result.Mood);
        Assert.Equal(SavedMood.Angry, result.MaybeMood);
        Assert.Equal("2d6+3", result.Damage!.Expression);
        Assert.Equal(0.1, result.Weight);
        Assert.Equal(12.50m, result.Price);
        Assert.Equal(ulong.MaxValue, result.Big);
        Assert.Equal('@', result.Glyph);
        Assert.Equal(creature.Position, result.Position);
        Assert.Equal(creature.Pair, result.Pair);
        Assert.Equal(creature.Unique, result.Unique);
        Assert.Equal(creature.Age, result.Age);
        Assert.Equal(creature.Born, result.Born);
        Assert.Equal(DateTimeKind.Utc, result.Born.Kind);
        Assert.Null(result.Cache);
    }

    [Fact]
    public void Collections_come_back()
    {
        var other = _world.CreateEntity();
        _world.CreateEntity().Set(new SavedCollections
        {
            Array = new[] { 1, 2, 3 },
            List = new List<string?> { "a", null, "ü" },
            Set = new HashSet<int> { 5, 4 },
            Map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["Gold"] = 1 },
            AsInterface = new List<int> { 9 },
            Loose = new List<object> { 1, "x", 2.5, new List<object> { true }, new Dictionary<object, object> { ["k"] = 3L } },
            Entities = new HashSet<Entity> { other },
        });

        var entities = Reload();
        var result = entities[1].Get<SavedCollections>();

        Assert.Equal(new[] { 1, 2, 3 }, result.Array);
        Assert.Equal(new[] { "a", null, "ü" }, result.List);
        Assert.Equal(new[] { 5, 4 }, result.Set);
        Assert.Equal(1, result.Map!["GOLD"]);
        Assert.Equal(new[] { 9 }, Assert.IsType<List<int>>(result.AsInterface));
        Assert.Equal(new object[] { 1, "x", 2.5 }, result.Loose!.Take(3));
        Assert.Equal(new object[] { true }, result.Loose![3]);
        Assert.Equal(3L, ((Dictionary<object, object>)result.Loose[4])["k"]);
        Assert.Equal(entities[0], result.Entities!.Single());
    }

    [Fact]
    public void Shared_and_cyclic_objects_keep_their_identity_across_entities()
    {
        var node = new SavedNode { Name = "loop" };
        node.Next = node;
        _world.CreateEntity().Set(new SavedGraph { First = node, Second = node });
        _world.CreateEntity().Set(new SavedGraph { First = node });

        var entities = Reload();

        var first = entities[0].Get<SavedGraph>();
        Assert.Same(first.First, first.First!.Next);
        Assert.Same(first.First, first.Second);
        Assert.Same(first.First, entities[1].Get<SavedGraph>().First);
    }

    [Fact]
    public void Entity_references_point_at_the_loaded_entities()
    {
        var hunter = _world.CreateEntity();
        var prey = _world.CreateEntity();
        var corpse = _world.CreateEntity();
        hunter.Set(new SavedTarget { Entity = prey });
        prey.Set(new SavedTarget { Entity = corpse });
        corpse.Dispose();

        var entities = Reload();

        Assert.Equal(2, entities.Length);
        Assert.Equal(entities[1], entities[0].Get<SavedTarget>().Entity);
        Assert.False(entities[1].Get<SavedTarget>().Entity.IsAlive);
    }

    [Fact]
    public void A_reference_into_another_world_is_refused()
    {
        _world.CreateEntity().Set(new SavedTarget { Entity = _loaded.CreateEntity() });

        var error = Assert.Throws<NotSupportedException>(() => SaveBytes(_world));

        Assert.Contains("SavedTarget", error.Message, StringComparison.Ordinal);
        Assert.Contains("another world", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Hierarchy_tags_and_enabled_state_come_back()
    {
        var repository = new EntityTemplateRepository();
        repository.LoadTemplate("rider", "Tags: [Rider]\nComponents:\n  SavedHealth: { Max: 10 }\n  SavedGold: 3\nmount:\n  Tags: [Mount]\n");
        var factory = new EntityFactory(repository, _world);
        Assert.True(factory.TryCreate("rider", out var rider));
        Assert.True(factory.TryCreate("rider", out var second));
        rider.Disable<SavedGold>();
        second.Disable();

        var riders = Reload().Where(entity => entity.HasTags("rider")).ToArray();

        Assert.Equal(2, riders.Length);
        Assert.True(Assert.Single(riders[0].GetChildren()).HasTags("mount"));
        Assert.False(riders[0].IsEnabled<SavedGold>());
        Assert.Equal(3, riders[0].Get<SavedGold>().Value);
        Assert.True(riders[0].IsEnabled<SavedHealth>());
        Assert.True(riders[0].IsEnabled());
        Assert.False(riders[1].IsEnabled());

        // the entities share one tag set, but not its changes
        riders[0].Tags().Add("Boss");
        Assert.False(riders[1].HasTags("Boss"));

        // the parent link works both ways
        riders[0].Dispose();
        Assert.Equal(2, _loaded.Count());
    }

    [Fact]
    public void Global_components_are_shared_again_after_loading()
    {
        _world.Set(new SavedRules { Difficulty = "hard" });
        _world.Set(new SavedClock { Turn = 42 });
        var linked = _world.CreateEntity();
        linked.SetSameAsWorld<SavedRules>();
        linked.SetSameAsWorld<SavedClock>();
        _world.CreateEntity().Set(new SavedClock { Turn = 42 });

        var entities = Reload();
        _loaded.Get<SavedClock>().Turn = 43;

        Assert.Equal("hard", _loaded.Get<SavedRules>().Difficulty);
        Assert.Same(_loaded.Get<SavedRules>(), entities[0].Get<SavedRules>());
        Assert.Equal(43, entities[0].Get<SavedClock>().Turn);
        Assert.Equal(42, entities[1].Get<SavedClock>().Turn);
    }

    [Fact]
    public void Loading_replaces_what_the_world_had()
    {
        _world.CreateEntity().Set(new SavedGold { Value = 1 });
        var old = _loaded.CreateEntity();
        old.Set(new SavedGold { Value = 99 });
        _loaded.Set(new SavedRules { Difficulty = "old" });

        var entity = Assert.Single(Reload());

        Assert.False(old.IsAlive);
        Assert.Equal(1, entity.Get<SavedGold>().Value);
        Assert.False(_loaded.Has<SavedRules>());
    }

    [Fact]
    public void Saving_a_loaded_world_gives_the_same_bytes()
    {
        FillMixedWorld(_world);
        var bytes = SaveBytes(_world);

        Assert.Equal(bytes, SaveBytes(_world));

        // the second load reuses the ids of disposed entities, in another order
        for (var i = 0; i < 3; i++)
        {
            new EntityPersistence(_loaded).Load(new MemoryStream(bytes));
            Assert.Equal(bytes, SaveBytes(_loaded));
        }
    }

    [Fact]
    public void A_changed_number_changes_only_its_own_bytes()
    {
        FillMixedWorld(_world);
        var before = SaveBytes(_world);
        _world.First(entity => entity.Has<SavedHealth>()).Get<SavedHealth>().Current = int.MinValue;

        var after = SaveBytes(_world);

        Assert.Equal(before.Length, after.Length);
        Assert.InRange(before.Skip(16).Zip(after.Skip(16)).Count(pair => pair.First != pair.Second), 1, 4);
    }

    [Fact]
    public void Scripts_are_saved_as_source_and_shared_after_loading()
    {
        EntityScripting.Register();
        const string source = "entity.Dispose();";
        _world.CreateEntity().Set(new SavedScripted { OnHit = new EntityScript(source) });
        _world.CreateEntity().Set(new SavedScripted { OnHit = new EntityScript(source) });

        var entities = Reload();

        Assert.Equal(source, entities[0].Get<SavedScripted>().OnHit!.Source);
        Assert.Same(entities[0].Get<SavedScripted>().OnHit, entities[1].Get<SavedScripted>().OnHit);
    }

    [Fact]
    public void Values_of_other_types_than_declared_need_permission()
    {
        _world.CreateEntity().Set(new SavedGraph { Effect = new SavedPoison { Turns = 3 }, Any = new SavedPoison { Turns = 4 } });

        var error = Assert.Throws<NotSupportedException>(() => SaveBytes(_world));
        Assert.Contains("'Any'", error.Message, StringComparison.Ordinal);
        Assert.Contains("AllowType", error.Message, StringComparison.Ordinal);

        var bytes = SaveBytes(_world, saves => saves.AllowType<SavedPoison>("poison"));
        Assert.Contains(
            "'poison'",
            Assert.Throws<InvalidDataException>(() => new EntityPersistence(_loaded).Load(new MemoryStream(bytes))).Message,
            StringComparison.Ordinal);

        new EntityPersistence(_loaded).AllowType<SavedPoison>("poison").Load(new MemoryStream(bytes));
        var graph = _loaded.Single().Get<SavedGraph>();
        Assert.Equal(3, Assert.IsType<SavedPoison>(graph.Effect).Turns);
        Assert.Equal(4, Assert.IsType<SavedPoison>(graph.Any).Turns);
    }

    [Fact]
    public void What_cannot_be_saved_is_named_and_leaves_the_stream_empty()
    {
        var creature = new SavedCreature("x");
        creature.Died += () => { };
        _world.CreateEntity().Set(creature);
        using var stream = new MemoryStream();

        var error = Assert.Throws<NotSupportedException>(() => new EntityPersistence(_world).Save(stream));

        Assert.Contains("SavedCreature", error.Message, StringComparison.Ordinal);
        Assert.Contains("Died", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, stream.Length);
    }

    [Fact]
    public void Endless_chains_and_custom_comparers_fail_cleanly()
    {
        var head = new SavedNode();
        for (var i = 0; i < 100_000; i++)
        {
            head = new SavedNode { Next = head };
        }

        var entity = _world.CreateEntity();
        entity.Set(new SavedGraph { First = head });
        Assert.Contains("deeper", Assert.Throws<NotSupportedException>(() => SaveBytes(_world)).Message, StringComparison.Ordinal);

        entity.Remove<SavedGraph>();
        entity.Set(new SavedCollections { Map = new Dictionary<string, int>(StringComparer.InvariantCulture) });
        Assert.Contains("comparer", Assert.Throws<NotSupportedException>(() => SaveBytes(_world)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Component_types_without_a_name_are_refused_unless_ignored()
    {
        var entity = _world.CreateEntity();
        entity.Set(new SavedUnnamed());
        entity.Set(new SavedGold { Value = 2 });

        Assert.Contains("SavedUnnamed", Assert.Throws<NotSupportedException>(() => SaveBytes(_world)).Message, StringComparison.Ordinal);

        new EntityPersistence(_loaded).Load(new MemoryStream(SaveBytes(_world, saves => saves.Ignore<SavedUnnamed>())));
        Assert.Equal(2, _loaded.Single().Get<SavedGold>().Value);
        Assert.False(_loaded.Single().Has<SavedUnnamed>());
    }

    [Fact]
    public void Changed_members_are_matched_by_name()
    {
        var node = new SavedNode { Name = "shared" };
        _world.CreateEntity().Set(new SavedOldShape { Name = "n", Count = 3, Dropped = node, Kept = node });

        var saves = new EntityPersistence(_loaded).Rename<SavedNewShape>("SavedOldShape");
        saves.Load(new MemoryStream(SaveBytes(_world)));

        var result = _loaded.Single().Get<SavedNewShape>();
        Assert.Equal("n", result.Name);
        Assert.Equal(3L, result.Count);
        Assert.Equal(5, result.Added);

        // the object was stored under the dropped member, the kept one only refers to it
        Assert.Equal("shared", result.Kept!.Name);
        Assert.Contains("Dropped", Assert.Single(_warnings), StringComparison.Ordinal);
    }

    [Fact]
    public void Numbers_that_no_longer_fit_are_refused()
    {
        _world.CreateEntity().Set(new SavedNewShape { Count = long.MaxValue });

        var error = Assert.Throws<InvalidDataException>(
            () => new EntityPersistence(_loaded).Rename<SavedOldShape>("SavedNewShape").Load(new MemoryStream(SaveBytes(_world))));

        Assert.Contains("'Count'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Upgrades_convert_old_components()
    {
        _world.CreateEntity().Set(new SavedHealth { Max = 10, Current = 4 });
        var old = new SavedOldShape { Name = "12" };
        _world.CreateEntity().Set(old);
        _world.CreateEntity().Set(old);

        new EntityPersistence(_loaded)
            .Upgrade<SavedHealth, SavedHealth>("SavedHealth", hp => new SavedHealth { Max = hp.Max * 10, Current = hp.Current * 10 })
            .Upgrade<SavedUpgradeSource, SavedNewShape>("SavedOldShape", saved => new SavedNewShape { Count = int.Parse(saved.Name!) })
            .Load(new MemoryStream(SaveBytes(_world)));

        var entities = _loaded.ToArray();
        Assert.Equal(40, entities[0].Get<SavedHealth>().Current);
        Assert.Equal(12, entities[1].Get<SavedNewShape>().Count);
        Assert.Same(entities[1].Get<SavedNewShape>(), entities[2].Get<SavedNewShape>());
    }

    [Fact]
    public void Unknown_components_are_refused_unless_ignored_or_renamed()
    {
        _world.CreateEntity().Set(new SavedGold { Value = 1 });
        var bytes = ReplaceText(SaveBytes(_world), "SavedGold", "SavedGone");

        var error = Assert.Throws<InvalidDataException>(() => new EntityPersistence(_loaded).Load(new MemoryStream(bytes)));
        Assert.Contains("SavedGone", error.Message, StringComparison.Ordinal);

        new EntityPersistence(_loaded).Ignore("SavedGone").Load(new MemoryStream(bytes));
        Assert.False(_loaded.Single().Has<SavedGold>());

        new EntityPersistence(_loaded).Rename<SavedGold>("SavedGone").Load(new MemoryStream(bytes));
        Assert.Equal(1, _loaded.Single().Get<SavedGold>().Value);
    }

    [Fact]
    public void Version_1_saves_stay_readable()
    {
        FillSampleWorld(_world);
        var sample = Convert.FromBase64String(Version1Sample);

        new EntityPersistence(_loaded).AllowType<SavedPoison>("poison").Load(new MemoryStream(sample));

        var entity = _loaded.First();
        Assert.Equal(3, entity.Get<SavedHealth>().Current);
        Assert.Equal("2d6+3", entity.Get<SavedCreature>().Damage!.Expression);
        Assert.Equal(new object[] { true, (sbyte)-1, (byte)2, (short)-3, (ushort)4, 5u, -6L, 7f }, entity.Get<SavedCollections>().Loose);

        // saving compares everything else
        Assert.Equal(
            Convert.ToBase64String(SaveBytes(_world, saves => saves.AllowType<SavedPoison>("poison"))),
            Convert.ToBase64String(SaveBytes(_loaded, saves => saves.AllowType<SavedPoison>("poison"))));
    }

    [Fact]
    public void The_format_does_not_change_without_a_new_version()
    {
        FillSampleWorld(_world);

        // when FormatVersion goes up, compare with the sample of that version instead
        Assert.Equal(1, EntityPersistence.FormatVersion);
        Assert.Equal(Version1Sample, Convert.ToBase64String(SaveBytes(_world, saves => saves.AllowType<SavedPoison>("poison"))));
    }

    [Fact]
    public void Newer_versions_are_refused_by_number()
    {
        var bytes = SaveBytes(_world);
        bytes[4] = EntityPersistence.FormatVersion + 1;

        var error = Assert.Throws<InvalidDataException>(() => new EntityPersistence(_loaded).Load(new MemoryStream(bytes)));

        Assert.Contains($"version {EntityPersistence.FormatVersion + 1}", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Damaged_saves_never_touch_the_world()
    {
        FillMixedWorld(_world);
        var bytes = SaveBytes(_world);
        var survivor = _loaded.CreateEntity();
        survivor.Set(new SavedGold { Value = 77 });
        var saves = new EntityPersistence(_loaded);

        for (var length = 0; length < bytes.Length; length += 7)
        {
            Assert.Throws<InvalidDataException>(() => saves.Load(new MemoryStream(bytes, 0, length)));
        }

        for (var i = 0; i < bytes.Length; i++)
        {
            var damaged = (byte[])bytes.Clone();
            damaged[i] ^= 0x41;
            Assert.Throws<InvalidDataException>(() => saves.Load(new MemoryStream(damaged)));
        }

        Assert.Equal(survivor, _loaded.Single());
        Assert.Equal(77, survivor.Get<SavedGold>().Value);
    }

    [Fact]
    public void Forged_saves_fail_as_bad_data_or_load()
    {
        FillMixedWorld(_world);
        var bytes = SaveBytes(_world);
        var saves = new EntityPersistence(_loaded);
        var random = new Random(1);

        for (var round = 0; round < 20_000; round++)
        {
            var forged = (byte[])bytes.Clone();
            forged[random.Next(16, forged.Length)] = (byte)random.Next(256);
            FixChecksum(forged);
            try
            {
                saves.Load(new MemoryStream(forged));
            }
            catch (InvalidDataException)
            {
            }
        }
    }

    [Fact]
    public void Streams_may_be_sequential_and_slow_and_are_left_where_the_save_ends()
    {
        FillMixedWorld(_world);
        using var stream = new MemoryStream();
        var saves = new EntityPersistence(_world);
        saves.Save(new TrickleStream(stream));
        stream.WriteByte(123);
        stream.Position = 0;

        new EntityPersistence(_loaded).Load(new TrickleStream(stream));

        Assert.Equal(_world.Count(), _loaded.Count());
        Assert.Equal(123, stream.ReadByte());
    }

    // every kind of value the format has; changing this changes the version 1 sample
    private static void FillSampleWorld(World world)
    {
        world.Set(new SavedRules { Difficulty = "hard" });
        var entity = world.CreateEntity();
        entity.Set(new TagsComponent { Value = new TagSet(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Boss", "AI" }) });
        entity.SetSameAsWorld<SavedRules>();
        entity.Set(new SavedHealth { Max = 10, Current = 3 });
        entity.Set(new SavedGold { Value = 5 });
        entity.Disable<SavedGold>();
        entity.Set(new SavedCreature("orc-1")
        {
            Mood = SavedMood.Angry,
            Damage = Dice.Parse("2d6+3"),
            Weight = 0.1,
            Price = 12.50m,
            Big = ulong.MaxValue,
            Glyph = '@',
            Position = new Vector2(1.5f, -2),
            Pair = (4, "four"),
            Unique = new Guid("6f9619ff-8b86-d011-b42d-00c04fc964ff"),
            Age = TimeSpan.FromMinutes(90),
            Born = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
        });
        entity.Set(new SavedCollections
        {
            Array = new[] { 1, 2 },
            List = new List<string?> { "a", null },
            Set = new HashSet<int> { 5, 4 },
            Map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["Gold"] = 1 },
            Loose = new List<object> { true, (sbyte)-1, (byte)2, (short)-3, (ushort)4, 5u, -6L, 7f },
        });

        var node = new SavedNode { Name = "loop" };
        node.Next = node;
        var child = world.CreateEntity();
        child.Set(new SavedGraph { First = node, Effect = new SavedPoison { Turns = 3 } });
        child.Set(new SavedTarget { Entity = entity });
        child.Disable();
        entity.SetAsParentOf(child);
    }

    private static void FillMixedWorld(World world)
    {
        world.Set(new SavedRules { Difficulty = "hard" });
        var shared = new SavedNode { Name = "shared" };
        var parent = world.CreateEntity();
        parent.Set(new SavedCreature("boss") { Damage = Dice.Parse("1d4"), Mood = SavedMood.Angry });
        parent.Set(new SavedHealth { Max = 5, Current = 5 });
        for (var i = 0; i < 5; i++)
        {
            var child = world.CreateEntity();
            child.Set(new SavedGold { Value = i });
            child.Set(new SavedHealth { Max = i, Current = i });
            child.Set(new SavedGraph { First = shared, Second = new SavedNode { Next = shared }, Any = 1.5f });
            child.Set(new SavedTarget { Entity = parent });
            child.Set(new SavedCollections { Map = new Dictionary<string, int> { ["a"] = i }, Set = new HashSet<int> { 3, 1 } });
            child.SetSameAsWorld<SavedRules>();
            parent.SetAsParentOf(child);
        }
    }

    private static byte[] SaveBytes(World world, Action<EntityPersistence>? configure = null)
    {
        var saves = new EntityPersistence(world);
        configure?.Invoke(saves);
        using var stream = new MemoryStream();
        saves.Save(stream);
        return stream.ToArray();
    }

    private static byte[] ReplaceText(byte[] save, string from, string to)
    {
        var text = System.Text.Encoding.Latin1.GetString(save).Replace(from, to, StringComparison.Ordinal);
        var result = System.Text.Encoding.Latin1.GetBytes(text);
        FixChecksum(result);
        return result;
    }

    private static void FixChecksum(byte[] save) =>
        BitConverter.TryWriteBytes(save.AsSpan(12), Crc32.Compute(save.AsSpan(16)));

    private Entity[] Reload()
    {
        new EntityPersistence(_loaded).Load(new MemoryStream(SaveBytes(_world)));
        return _loaded.ToArray();
    }

    private sealed class SavedUpgradeSource
    {
        public string? Name { get; set; }
    }

    // like the blob streams of DataStore: forward only, and a read may return less than asked
    private sealed class TrickleStream : Stream
    {
        private readonly Stream _inner;

        public TrickleStream(Stream inner) => _inner = inner;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, Math.Min(count, 3));

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);
    }
}
