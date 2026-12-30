using System.IO.Compression;

namespace DragoAnt.Roslyn.Shared.Consumer.Tests;

/// <summary>Builds of <c>Contoso.Shop</c>, whose analyzer asks for the map of packages.</summary>
public sealed class AnalyzerPackageMapTests(ConsumerBuild build)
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

    private async Task<string> BuildAsync(params string[] arguments) =>
        (await build.Consume(TestContext.Current.CancellationToken, "build", "Contoso.Shop", ["--no-incremental", .. arguments])).EnsureSuccess().Output;
}
