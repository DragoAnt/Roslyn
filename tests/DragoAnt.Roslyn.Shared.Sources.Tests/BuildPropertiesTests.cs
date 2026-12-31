using Microsoft.CodeAnalysis.Diagnostics;

namespace DragoAnt.Roslyn.Shared.Tests;

public sealed class BuildPropertiesTests
{
    [Theory]
    [InlineData("Northwind.Orders", "Northwind.Orders")]
    [InlineData("  1.2.0 ", "1.2.0")]
    [InlineData("", null)]
    [InlineData("  ", null)]
    public void Get_TrimsTheValue_AndTakesBlankForMissing(string value, string? expected) =>
        BuildProperties.Get(new Options("build_property.PackageId", value), "PackageId").Should().Be(expected);

    [Fact]
    public void Get_WithoutTheProperty_IsNull() =>
        BuildProperties.Get(new Options("PackageId", "Northwind.Orders"), "PackageId").Should().BeNull();

    private sealed class Options(string name, string text) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? value)
        {
            value = key == name ? text : null;
            return value is not null;
        }
    }
}
