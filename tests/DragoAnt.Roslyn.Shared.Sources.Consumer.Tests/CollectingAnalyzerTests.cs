using System.IO.Compression;

namespace DragoAnt.Roslyn.Shared.Consumer.Tests;

/// <summary>Builds of <c>Contoso.Shop</c>, whose analyzer asks for the map of packages and writes a document.</summary>
public sealed class CollectingAnalyzerTests(ConsumerBuild build)
{
    [Fact]
    public void ThePackageThatAsksForIt_CarriesTheTargets()
    {
        using var package = ZipFile.OpenRead(Path.Combine(build.Feed, "Contoso.Inventory.1.0.0.nupkg"));

        package.Entries.Select(e => e.FullName).Where(name => name.StartsWith("build/", StringComparison.Ordinal)).Should()
            .BeEquivalentTo("build/Contoso.Inventory.targets", "build/AnalyzerPackageMap.targets");
    }

    [Fact]
    public async Task TheAnalyzer_KnowsThePackageAndTheProjectOfAnAssembly()
    {
        var output = await BuildAsync();

        output.Should().Contain("warning CTI001: Contoso.Shop.Orders.Send in Orders.cs calls Contoso.Goods.Library of [Contoso.Goods ]")
            .And.Contain("warning CTI001: Contoso.Shop.Orders.Send in Orders.cs calls Newtonsoft.Json of [Newtonsoft.Json 13.0.4]");

        (await BuildAsync("-p:AnalyzerPackageMap=false")).Should().Contain("calls Newtonsoft.Json of [ ]");
    }

    [Fact]
    public async Task TheAnalyzer_WritesOneDocumentForEachFramework()
    {
        await BuildAsync();
        Documents().Should().HaveCount(2).And.OnlyContain(text => text == """{"from":["Contoso.Goods","Newtonsoft.Json"]}""");

        File.Delete(Document("net10.0"));
        (await build.Consume(TestContext.Current.CancellationToken, "build", "Contoso.Shop")).EnsureSuccess();
        Documents().Should().HaveCount(2, "a project without its document compiles again");

        File.Delete(Document("net10.0"));
        Directory.CreateDirectory(Document("net10.0"));
        (await BuildAsync("-p:TreatWarningsAsErrors=true", "-p:WarningsNotAsErrors=CTI001")).Should().Contain("warning CTI900: 1 faults, the first: ").And.Contain("while reading the document");
        Directory.Delete(Document("net10.0"));
    }

    private string Document(string framework) => Path.Combine(build.Consumer, "Contoso.Shop", "obj", "Release", framework, "inventory.json");

    private List<string> Documents() => [.. new[] { "net10.0", "net11.0" }.Select(Document).Where(File.Exists).Select(File.ReadAllText)];

    private async Task<string> BuildAsync(params string[] arguments) =>
        (await build.Consume(TestContext.Current.CancellationToken, "build", "Contoso.Shop", ["--no-incremental", .. arguments])).EnsureSuccess().Output;
}
