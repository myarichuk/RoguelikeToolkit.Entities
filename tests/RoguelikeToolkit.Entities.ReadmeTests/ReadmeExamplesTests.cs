using System.Text.RegularExpressions;
using DefaultEcs;
using RoguelikeToolkit.Entities.Extensions;
using RoguelikeToolkit.Entities.Factory;
using RoguelikeToolkit.Entities.Repository;
using Xunit;

#pragma warning disable CS1591
namespace RoguelikeToolkit.Entities.ReadmeTests;

// The components the README tells the reader to define.
[Component]
public class Health
{
    public int Max { get; set; }

    public int Current { get; set; }
}

[Component]
public class Speed
{
    public int Value { get; set; }
}

[Component]
public class Attack
{
    public Dice? Damage { get; set; }
}

/// <summary>
/// Runs the YAML blocks of README.md exactly as printed, so the documented path cannot rot unnoticed.
/// </summary>
public sealed class ReadmeExamplesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rltk-readme-").FullName;
    private readonly World _world = new();

    public void Dispose()
    {
        _world.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void Quick_start_creates_the_goblin_it_describes()
    {
        var factory = LoadExample("Goblin:");

        Assert.True(factory.TryCreate("Goblin", out var goblin));

        Assert.Equal(15, goblin.Get<Health>().Max);
        Assert.Equal(0, goblin.Get<Health>().Current);
        Assert.Equal(5, goblin.Get<Speed>().Value);
        Assert.Equal("1d4", goblin.Get<Attack>().Damage!.Expression);
        Assert.True(goblin.HasTags(new[] { "AI", "CanMove", "Goblin" }));
    }

    [Fact]
    public void Embedded_entities_example_creates_a_real_wolf()
    {
        var factory = LoadExample("OrcRider:");

        Assert.True(factory.TryCreate("OrcRider", out var rider));

        var wolf = Assert.Single(rider.GetChildren());
        Assert.Equal(10, wolf.Get<Speed>().Value);
    }

    private EntityFactory LoadExample(string marker)
    {
        var readme = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "README.md"));
        var yaml = Regex.Matches(readme, @"```yaml\r?\n(.*?)```", RegexOptions.Singleline)
            .Select(match => match.Groups[1].Value)
            .First(block => block.Contains(marker, StringComparison.Ordinal));

        File.WriteAllText(Path.Combine(_folder, "templates.yaml"), yaml);
        var repository = new EntityTemplateRepository();
        repository.LoadTemplateFolder(_folder);
        return new EntityFactory(repository, _world);
    }
}
