using DefaultEcs;
using RoguelikeToolkit.Entities.Factory;
using RoguelikeToolkit.Entities.Repository;

#pragma warning disable CS1591
namespace RoguelikeToolkit.Entities.Tests;

[Component]
public struct PlainStats
{
    public int Power { get; set; }

    public string? Title { get; set; }

    public Dice? Damage { get; set; }
}

[Component]
public struct StructWithHiddenList
{
    private List<int>? _seen;

    public int Value
    {
        readonly get => _seen?.Count ?? 0;
        set => _seen = Enumerable.Repeat(0, value).ToList();
    }

    public readonly void Grow() => _seen!.Add(0);
}

public class Pocket
{
    public int Coins { get; set; }
}

[Component]
public class Purse
{
    public Pocket? Pocket { get; set; }

    public Ticket? Ticket { get; set; }
}

public class Ticket
{
    public Ticket(int number) => Number = number;

    public int Number { get; }
}

[Collection("SequentialWarningHook")]
public sealed class SpawnPlanTests : IDisposable
{
    private readonly List<string> _warnings = new();
    private readonly EntityTemplateRepository _repository = new();
    private readonly World _world = new();
    private readonly EntityFactory _factory;

    public SpawnPlanTests()
    {
        EntityDiagnostics.WarningHandler = _warnings.Add;
        _factory = new EntityFactory(_repository, _world);
    }

    public void Dispose()
    {
        EntityDiagnostics.WarningHandler = null;
        _world.Dispose();
    }

    [Fact]
    public void Entities_do_not_share_struct_components()
    {
        _repository.LoadTemplate("mob", "Components:\n  PlainStats: {Power: 3, Title: grunt, Damage: 1d6}\n");
        var first = Spawn("mob");
        first.Get<PlainStats>().Power = 99;

        var second = Spawn("mob").Get<PlainStats>();

        Assert.Equal(3, second.Power);
        Assert.Equal("grunt", second.Title);
        Assert.Same(first.Get<PlainStats>().Damage, second.Damage);
    }

    [Fact]
    public void Mutable_state_created_by_a_struct_setter_is_not_shared()
    {
        _repository.LoadTemplate("mob", "Components:\n  StructWithHiddenList: {Value: 2}\n");

        Spawn("mob").Get<StructWithHiddenList>().Grow();

        Assert.Equal(2, Spawn("mob").Get<StructWithHiddenList>().Value);
    }

    [Fact]
    public void Entities_do_not_share_class_components_or_objects_nested_in_them()
    {
        _repository.LoadTemplate("mob", "Components:\n  Purse:\n    Pocket: {Coins: 5}\n");
        var first = Spawn("mob").Get<Purse>();
        first.Pocket!.Coins = 0;

        var second = Spawn("mob").Get<Purse>();

        Assert.NotSame(first, second);
        Assert.Equal(5, second.Pocket!.Coins);
    }

    [Fact]
    public void Registered_parsers_still_run_for_every_spawn()
    {
        var next = 0;
        TemplateValueParsers.Register(_ => new Ticket(++next));
        try
        {
            _repository.LoadTemplate("mob", "Components:\n  Purse: {Ticket: next}\n");

            var first = Spawn("mob").Get<Purse>().Ticket!;
            var second = Spawn("mob").Get<Purse>().Ticket!;

            Assert.Equal(first.Number + 1, second.Number);
        }
        finally
        {
            TemplateValueParsers.Unregister<Ticket>();
        }
    }

    [Fact]
    public void Typo_warns_once_per_template_and_not_once_per_spawn()
    {
        _repository.LoadTemplate("mob", "Components:\n  PlainStats: {Powr: 3}\n");

        Spawn("mob");
        Spawn("mob");

        Assert.Contains("Powr", Assert.Single(_warnings));
    }

    [Fact]
    public void Invalidation_recompiles_changed_templates()
    {
        _repository.LoadTemplate("base", "Components:\n  PlainStats: {Power: 1}\n");
        _repository.LoadTemplate("mob", "Inherits: [base]\n");
        Spawn("mob");

        _repository.RemoveTemplate("base");
        _repository.LoadTemplate("base", "Components:\n  PlainStats: {Power: 2}\n");
        _factory.InvalidateEffectiveTemplateCache();

        Assert.Equal(2, Spawn("mob").Get<PlainStats>().Power);
    }

    [Fact]
    public void ValidateTemplates_reports_every_broken_template_and_spawns_nothing()
    {
        _repository.LoadTemplate("fine", "Components:\n  PlainStats: {Power: 1}\n");
        _repository.LoadTemplate("bad-component", "Components:\n  Nope: {x: 1}\n");
        _repository.LoadTemplate("bad-value", "Components:\n  PlainStats: {Power: strong}\n");
        _repository.LoadTemplate("bad-base", "Inherits: [missing]\n");
        _repository.LoadTemplate("bad-child", "Tags: [x]\nkid:\n  Components:\n    PlainStats: {Damage: 2d}\n");

        var e = Assert.Throws<AggregateException>(() => _factory.ValidateTemplates());

        Assert.Equal(4, e.InnerExceptions.Count);
        Assert.All(new[] { "bad-component", "bad-value", "bad-base", "bad-child" }, name =>
            Assert.Contains(e.InnerExceptions, inner => inner.Message.Contains($"'{name}'")));
        Assert.Empty(_world);
    }

    [Fact]
    public void ValidateTemplates_accepts_a_healthy_repository()
    {
        _repository.LoadTemplate("fine", "Components:\n  PlainStats: {Power: 1}\nkid:\n  Tags: [x]\n");

        _factory.ValidateTemplates();

        Assert.Empty(_world);
        Assert.Empty(_warnings);
    }

    private Entity Spawn(string name)
    {
        Assert.True(_factory.TryCreate(name, out var entity));
        return entity;
    }
}
