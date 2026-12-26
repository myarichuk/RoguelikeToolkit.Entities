using DefaultEcs;
using RoguelikeToolkit.Entities.Exceptions;
using RoguelikeToolkit.Entities.Extensions;
using RoguelikeToolkit.Entities.Factory;
using RoguelikeToolkit.Entities.Repository;

#pragma warning disable CS1591
namespace RoguelikeToolkit.Entities.Tests;

[Component]
public class LooseBag
{
    public List<object>? Items { get; set; }

    public object? Anything { get; set; }
}

[Component]
public class TextLabel
{
    public string? Text { get; set; }

    public Dice? Roll { get; set; }

    public double Number { get; set; }
}

public sealed class SpawnedEntityTests : IDisposable
{
    private readonly EntityTemplateRepository _repository = new();
    private readonly World _world = new();
    private readonly EntityFactory _factory;

    public SpawnedEntityTests() => _factory = new EntityFactory(_repository, _world);

    public void Dispose() => _world.Dispose();

    [Fact]
    public void Template_tags_reach_the_entity_including_inherited_ones()
    {
        _repository.LoadTemplate("base", "Tags: [AI]\n");
        _repository.LoadTemplate("goblin", "Inherits: [base]\nTags: [Goblin]\nkid:\n  Tags: [Small]\n");

        var goblin = Spawn("goblin");

        Assert.True(goblin.HasTags(new[] { "ai", "GOBLIN" }));
        Assert.Single(goblin.GetChildrenWithTags("small"));
    }

    [Fact]
    public void Changing_tags_of_one_entity_affects_nobody_else()
    {
        _repository.LoadTemplate("goblin", "Tags: [AI]\n");
        var first = Spawn("goblin");
        var second = Spawn("goblin");

        first.Tags().Add("Boss");
        first.Tags().Remove("AI");

        Assert.Equal(new[] { "Boss" }, first.Tags());
        Assert.Equal(new[] { "AI" }, second.Tags());
        Assert.Equal(new[] { "AI" }, Spawn("goblin").Tags());
    }

    [Fact]
    public void Template_lists_are_copied_per_entity()
    {
        _repository.LoadTemplate("chest", "Components:\n  LooseBag:\n    Items: [a, [b, c]]\n    Anything: [x]\n");
        var first = Spawn("chest").Get<LooseBag>();

        first.Items!.Add("stolen");
        ((List<object>)first.Items[1]).Clear();
        ((List<object>)first.Anything!).Clear();

        var later = Spawn("chest").Get<LooseBag>();
        Assert.Equal(2, later.Items!.Count);
        Assert.Equal(2, ((List<object>)later.Items[1]).Count);
        Assert.Single((List<object>)later.Anything!);
    }

    [Theory]
    [InlineData("Components:\n  Foobar: {numProperty: 1}\n  NoSuchThing: {x: 1}\n")]
    [InlineData("Components:\n  Foobar: {numProperty: 1}\nkidA:\n  Components:\n    Foobar: {numProperty: 1}\nkidB:\n  Components:\n    Foobar: {numProperty: oops}\n")]
    public void Failed_spawn_leaves_nothing_in_the_world(string yaml)
    {
        _repository.LoadTemplate("broken", yaml);

        Assert.ThrowsAny<Exception>(() => _factory.TryCreate("broken", out _));

        Assert.Empty(_world);
    }

    [Fact]
    public void Disposed_child_leaves_its_parent()
    {
        _repository.LoadTemplate("chest", "coin:\n  Tags: [loot]\ngem:\n  Tags: [loot]\n");
        var chest = Spawn("chest");

        chest.GetChildren()[0].Dispose();

        Assert.True(Assert.Single(chest.GetChildren()).IsAlive);
        Assert.Single(chest.GetChildrenWithTags("loot"));
    }

    [Fact]
    public void Child_of_two_parents_leaves_both_and_unlinking_one_keeps_the_other()
    {
        var a = _world.CreateEntity();
        var b = _world.CreateEntity();
        var kept = _world.CreateEntity();
        var disposed = _world.CreateEntity();
        a.SetAsParentOf(kept);
        b.SetAsParentOf(kept);
        a.SetAsParentOf(disposed);
        b.SetAsParentOf(disposed);

        a.RemoveFromParentsOf(kept);
        disposed.Dispose();

        Assert.Empty(a.GetChildren());
        Assert.Equal(kept, Assert.Single(b.GetChildren()));
        a.Dispose();
        Assert.True(kept.IsAlive);
        b.Dispose();
        Assert.False(kept.IsAlive);
    }

    [Theory]
    [InlineData("007")]
    [InlineData("1.10")]
    [InlineData("1.0")]
    [InlineData("0x1F")]
    [InlineData("1e3")]
    [InlineData("true")]
    [InlineData("True")]
    [InlineData("42")]
    [InlineData("-1.5")]
    public void Unquoted_scalars_keep_their_text_in_string_members(string text)
    {
        _repository.LoadTemplate("label", $"Components:\n  TextLabel:\n    Text: {text}\n");

        Assert.Equal(text, Spawn("label").Get<TextLabel>().Text);
    }

    [Fact]
    public void Unquoted_numbers_still_convert_and_reach_registered_parsers()
    {
        _repository.LoadTemplate("label", "Components:\n  TextLabel:\n    Number: 1.10\n    Roll: 5\n");
        var label = Spawn("label").Get<TextLabel>();

        Assert.Equal(1.1, label.Number);
        Assert.Equal(5, label.Roll!.Roll());
    }

    [Fact]
    public void Name_and_description_are_read_from_the_template()
    {
        _repository.LoadTemplate("goblin", "Name: Grik\nDescription: 007\nTags: [AI]\n");

        Assert.True(_repository.TryGetByName("goblin", out var template));
        Assert.Equal("Grik", template.Name);
        Assert.Equal("007", template.Description);
        Assert.True(Spawn("goblin").HasTags("AI"));
    }

    [Fact]
    public void Non_text_description_is_rejected_with_a_clear_message()
    {
        var e = Assert.Throws<FailedToParseException>(() => _repository.LoadTemplate("goblin", "Description: [a, b]\n"));

        Assert.Contains("'Description' must be text", e.Message);
    }

    [Theory]
    [InlineData("Wolf: {}")]
    [InlineData("Wolf:\n  Inherits: [Wolf]")]
    [InlineData("Wolf:\n  Tags: [Mount]\n  Inherits: [Wolf]")]
    [InlineData("Mount:\n  Inherits: [Wolf]")]
    public void Embedded_block_can_refer_to_a_template_by_name(string block)
    {
        _repository.LoadTemplate("Wolf", "Components:\n  Foobar: {numProperty: 10}\n");
        _repository.LoadTemplate("Rider", "Tags: [Rider]\n" + block + "\n");

        var wolf = Assert.Single(Spawn("Rider").GetChildren());

        Assert.Equal(10, wolf.Get<Foobar>().NumProperty);
    }

    [Fact]
    public void Empty_embedded_block_without_a_matching_template_fails_and_names_it()
    {
        _repository.LoadTemplate("Rider", "Tags: [Rider]\nWlof: {}\n");

        var e = Assert.Throws<InvalidOperationException>(() => _factory.TryCreate("Rider", out _));

        Assert.Contains("Wlof", e.Message);
    }

    [Fact]
    public void Template_that_embeds_itself_by_name_is_reported_as_a_cycle()
    {
        _repository.LoadTemplate("Hydra", "Tags: [Head]\nHydra: {}\n");

        var e = Assert.Throws<InvalidOperationException>(() => _factory.TryCreate("Hydra", out _));

        Assert.Contains("Cyclic", e.Message);
        Assert.Empty(_world);
    }

    private Entity Spawn(string name)
    {
        Assert.True(_factory.TryCreate(name, out var entity));
        return entity;
    }
}
