using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DragoAnt.Roslyn.Shared.Tests;

public sealed class SiteHelpersTests
{
    [Theory]
    [InlineData("/repo", "/repo/src/Cart.cs", "src/Cart.cs")]
    [InlineData("/repo/", "/repo/src/Cart.cs", "src/Cart.cs")]
    [InlineData(@"C:\Repo\", @"c:\repo\src\Cart.cs", "src/Cart.cs")]
    [InlineData("/", "/Cart.cs", "Cart.cs")]
    [InlineData("/repo", "/repo-old/Cart.cs", null)]
    [InlineData("/repo", "/repo", null)]
    [InlineData("/repo", "/repo/", null)]
    [InlineData("/repo", "Cart.cs", null)]
    [InlineData("/repo", "", null)]
    [InlineData(null, "/repo/Cart.cs", null)]
    public void GetRelativePath_StartsBelowTheRoot(string? root, string path, string? expected) =>
        SiteHelpers.GetRelativePath(root, path).Should().Be(expected);

    [Theory]
    [InlineData("/repo/Cart.cs")]
    [InlineData(@"C:\repo\Cart.cs")]
    [InlineData("Cart.cs")]
    public void GetFileName_KnowsBothSeparators(string path) => SiteHelpers.GetFileName(path).Should().Be("Cart.cs");

    [Theory]
    [InlineData("in method", "Northwind.Cart<T>.Fill")]
    [InlineData("in lambda", "Northwind.Cart<T>.Fill")]
    [InlineData("in local function", "Northwind.Cart<T>.Fill")]
    [InlineData("in constructor", "Northwind.Cart<T>.Cart")]
    [InlineData("in property", "Northwind.Cart<T>.Size")]
    [InlineData("in event", "Northwind.Cart<T>.Filled")]
    [InlineData("in field", "Northwind.Cart<T>.Label")]
    [InlineData("in explicit method", "Northwind.Cart<T>.Dispose")]
    [InlineData("in nested type", "Northwind.Cart<T>.Line.Text")]
    [InlineData("in default value", "Northwind.Cart<T>.Add")]
    public void GetMemberName_IsTheNamedMemberAroundTheCode(string text, string expected)
    {
        var compilation = TestCompilation.Create("""
            using System;
            namespace Northwind;
            class Cart<T> : IDisposable
            {
                string Label = "in field";
                Cart() => Show("in constructor");
                int Size { get { Show("in property"); return 1; } }
                event Action Filled { add => Show("in event"); remove { } }
                void IDisposable.Dispose() => Show("in explicit method");
                void Add(string note = "in default value") { }
                void Show(string text) { }
                void Fill()
                {
                    Show("in method");
                    Action later = () => Show("in lambda");
                    void Local() => Show("in local function");
                    Local();
                    later();
                }
                class Line { string Text => "in nested type"; }
            }
            """);
        compilation.Errors().Should().BeEmpty();
        var literal = compilation.Literal(text);

        var symbol = compilation.GetSemanticModel(literal.SyntaxTree).GetEnclosingSymbol(literal.SpanStart, TestContext.Current.CancellationToken);

        SiteHelpers.GetMemberName(symbol).Should().Be(expected);
    }

    [Fact]
    public void GetMemberName_OutsideAMember_IsNull()
    {
        var compilation = TestCompilation.Create("namespace Northwind; class Cart { }");

        SiteHelpers.GetMemberName(null).Should().BeNull();
        SiteHelpers.GetMemberName(compilation.GlobalNamespace).Should().BeNull();
        SiteHelpers.GetMemberName(compilation.GetTypeByMetadataName("Northwind.Cart")).Should().BeNull();
    }

    [Theory]
    [InlineData("f(1,\r\n2)", 100, "f(1,\n2)", false)]
    [InlineData("f(1)", 4, "f(1)", false)]
    [InlineData("f(1)", 3, "f(1", true)]
    [InlineData("\"é\"", 2, "\"", true)]
    [InlineData("\"é\"", 3, "\"é", true)]
    [InlineData("\"€\"", 3, "\"", true)]
    [InlineData("\"😀\"", 4, "\"", true)]
    [InlineData("\"😀\"", 5, "\"😀", true)]
    [InlineData("\"😀\"", 6, "\"😀\"", false)]
    public void GetText_StopsBeforeTheCharacterThatDoesNotFit(string code, int maxBytes, string expected, bool isCut)
    {
        ExpressionSyntax node = SyntaxFactory.ParseExpression(code);

        var text = SiteHelpers.GetText(node, maxBytes, out var cut);

        text.Should().Be(expected);
        cut.Should().Be(isCut);
        Encoding.UTF8.GetByteCount(text).Should().BeLessThanOrEqualTo(maxBytes);
    }
}
