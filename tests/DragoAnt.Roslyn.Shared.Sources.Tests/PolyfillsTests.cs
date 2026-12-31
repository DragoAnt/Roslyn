using System.Reflection;

namespace DragoAnt.Roslyn.Shared.Tests;

public sealed class PolyfillsTests
{
    /// <summary>The host targets <c>netstandard2.0</c>, as an analyzer does, so its copy has the type.</summary>
    [Fact]
    public void OnNetStandard_TheTypeForRecordsIsThere() =>
        typeof(BuildProperties).Assembly.GetType("System.Runtime.CompilerServices.IsExternalInit").Should().NotBeNull()
            .And.Subject.As<TypeInfo>().IsNotPublic.Should().BeTrue();
}
