using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace DragoAnt.Roslyn.Shared.Tests;

public sealed class PackageMapTests
{
    private static readonly IAssemblySymbol Core = TestCompilation.Create("class C { }").GetSpecialType(SpecialType.System_Object).ContainingAssembly;

    [Theory]
    [InlineData("/repo/obj/analyzer-packages.tsv")]
    [InlineData(@"C:\repo\obj\analyzer-packages.tsv")]
    [InlineData("analyzer-packages.tsv")]
    public void ItKnowsThePackageOfAnAssembly(string path)
    {
        var map = Read(path, $"other\r\n{Core.Name}\tNorthwind.Core\t1.2.0\r\n");

        map.IsMissing.Should().BeFalse();
        map.Find(Core)!.Name.Should().Be("Northwind.Core");
        map.Find(Core)!.Version.Should().Be("1.2.0");
    }

    [Fact]
    public void AProject_HasNoVersion() => Read("analyzer-packages.tsv", Core.Name + "\tNorthwind.Core").Find(Core)!.Version.Should().BeNull();

    [Fact]
    public void WithoutTheFile_ItKnowsNothing()
    {
        var map = Read("/repo/other.tsv", Core.Name + "\tNorthwind.Core\t1.2.0");

        map.IsMissing.Should().BeTrue();
        map.Find(Core).Should().BeNull();
    }

    private static PackageMap Read(string path, string text) => PackageMap.Read([new TextFile(path, text)], TestContext.Current.CancellationToken);

    private sealed class TextFile(string path, string text) : AdditionalText
    {
        public override string Path => path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }
}
