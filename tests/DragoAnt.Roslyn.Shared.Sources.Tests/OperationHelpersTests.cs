using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace DragoAnt.Roslyn.Shared.Tests;

public sealed class OperationHelpersTests
{
    private const string Code = """
        class Cart
        {
            private readonly long _limit = 7;
            void Show(object value) { }
            void Fill(int count)
            {
                Show(((object)(count)));
                System.Action later = () => Show("later");
            }
            long Size { get { Show("size"); return 1; } }
        }
        """;

    private static readonly Compilation Compilation = TestCompilation.Create(Code);

    [Fact]
    public void Unwrap_GoesThroughConversionsAndParentheses()
    {
        var argument = Operation<IInvocationOperation>(Compilation.Single<InvocationExpressionSyntax>(call => call.ToString().Contains("count", StringComparison.Ordinal))).Arguments[0];

        argument.Value.Should().BeAssignableTo<IConversionOperation>();
        var value = OperationHelpers.Unwrap(argument.Value);
        value.Should().BeAssignableTo<IParameterReferenceOperation>();
        OperationHelpers.Unwrap(value).Should().BeSameAs(value);
        OperationHelpers.GetUser(value).Should().BeSameAs(argument);
    }

    [Theory]
    [InlineData("later", MethodKind.AnonymousFunction)]
    [InlineData("size", MethodKind.PropertyGet)]
    public void GetEnclosingMethod_IsTheNearestOne(string text, MethodKind kind) =>
        OperationHelpers.GetEnclosingMethod(Operation<IOperation>(Compilation.Literal(text)))!.MethodKind.Should().Be(kind);

    [Fact]
    public void AnInitializer_HasNoMethod_OnlyAField()
    {
        var seven = Operation<IOperation>(Compilation.Single<LiteralExpressionSyntax>(l => l.Token.ValueText == "7"));

        OperationHelpers.GetEnclosingMethod(seven).Should().BeNull();
        OperationHelpers.GetEnclosingSymbol(seven)!.Name.Should().Be("_limit");
    }

    private static T Operation<T>(SyntaxNode node)
        where T : IOperation =>
        (T)Compilation.GetSemanticModel(node.SyntaxTree).GetOperation(node, TestContext.Current.CancellationToken)!;
}
