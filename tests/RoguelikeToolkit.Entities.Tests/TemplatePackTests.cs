using RoguelikeToolkit.Entities.Exceptions;
using RoguelikeToolkit.Entities.Repository;

#pragma warning disable CS1591
namespace RoguelikeToolkit.Entities.Tests;

public sealed class TemplatePackTests : IDisposable
{
    private const string Pack = "Rat:\n  Tags: [vermin]\nBat:\n  Tags: [vermin]\n  Wing:\n    Tags: [part]\nBlank: {}\n";

    private readonly string _folder = Directory.CreateTempSubdirectory("rltk-pack-").FullName;
    private readonly EntityTemplateRepository _repository = new();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void File_with_only_named_blocks_loads_one_template_per_block(bool asFolder)
    {
        var file = Write("pack.yaml", Pack);

        if (asFolder)
        {
            _repository.LoadTemplateFolder(_folder);
        }
        else
        {
            _repository.LoadTemplate(new FileInfo(file));
        }

        Assert.Equal(new[] { "Bat", "Blank", "Rat" }, _repository.TemplateNames.OrderBy(name => name, StringComparer.Ordinal));
        Assert.Equal(2, _repository.GetByTags("vermin").Count());
        Assert.True(_repository.TryGetByName("bat", out var bat));
        Assert.Equal("Bat", bat.Name);
        Assert.Equal("Wing", Assert.Single(bat.EmbeddedTemplates).Name);
    }

    [Fact]
    public void Json_packs_work_too()
    {
        Write("pack.json", "{\"Rat\": {\"Tags\": [\"vermin\"]}, \"Bat\": {\"Tags\": [\"vermin\"]}}");

        _repository.LoadTemplateFolder(_folder);

        Assert.Equal(2, _repository.GetByTags("vermin").Count());
    }

    [Fact]
    public void Any_template_property_at_the_top_keeps_the_file_a_single_template()
    {
        Write("chest.yaml", "Tags: [loot]\nCoin:\n  Tags: [gold]\n");

        _repository.LoadTemplateFolder(_folder);

        Assert.Equal("chest", Assert.Single(_repository.TemplateNames));
    }

    [Fact]
    public void Explicitly_named_content_stays_a_single_template()
    {
        _repository.LoadTemplate("group", Pack);

        Assert.Equal("group", Assert.Single(_repository.TemplateNames));
    }

    [Fact]
    public void Name_clash_across_files_leaves_the_repository_unchanged()
    {
        Write("a.yaml", "Rat:\n  Tags: [one]\nCat:\n  Tags: [one]\n");
        Write("b.yaml", "rat:\n  Tags: [two]\n");

        Assert.Throws<TemplateAlreadyExistsException>(() => _repository.LoadTemplateFolder(_folder));

        Assert.Empty(_repository.TemplateNames);
        Assert.Empty(_repository.GetByTags("one"));
    }

    [Fact]
    public void Single_file_pack_is_atomic_and_errors_name_the_broken_template()
    {
        _repository.LoadTemplate("Cat", "Tags: [pet]\n");
        var clash = Write("clash.yaml", "Rat:\n  Tags: [one]\nCat:\n  Tags: [one]\n");
        Assert.Throws<TemplateAlreadyExistsException>(() => _repository.LoadTemplate(new FileInfo(clash)));
        Assert.Equal("Cat", Assert.Single(_repository.TemplateNames));

        var broken = Write("broken.yaml", "Rat:\n  Tags: [one]\nBat:\n  Tags: nope\n");
        var e = Assert.Throws<FailedToParseException>(() => _repository.LoadTemplate(new FileInfo(broken)));
        Assert.Contains("Bat", e.Message);
    }

    private string Write(string name, string content)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, content);
        return path;
    }
}
