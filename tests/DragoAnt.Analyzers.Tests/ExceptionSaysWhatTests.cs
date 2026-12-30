using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DragoAnt.Analyzers.Tests;

public sealed class ExceptionSaysWhatTests
{
    [Theory]
    [InlineData("throw {|DA0005:new InvalidOperationException()|};")]
    [InlineData("throw {|DA0005:new Exception()|};")]
    [InlineData("throw {|DA0005:new InvalidOperationException(\"\")|};")]
    [InlineData("throw {|DA0005:new InvalidOperationException(null)|};")]
    [InlineData("throw {|DA0005:new InvalidOperationException(message: \" \")|};")]
    [InlineData("throw {|DA0005:new InvalidOperationException(string.Empty)|};")]
    [InlineData("throw {|DA0005:new InvalidOperationException(null, null)|};")]
    [InlineData("throw {|DA0005:new KeyNotFoundException()|};")]
    [InlineData("throw {|DA0005:new CartException(\"\")|};")]
    [InlineData("throw {|DA0005:new RequiredTextException(\"\")|};")]
    [InlineData("throw {|DA0005:new RequiredTextException(null!)|};")]
    [InlineData("throw {|DA0005:new RequiredTextException(default!)|};")]
    [InlineData("throw {|DA0005:new RequiredTextException(string.Empty)|};")]
    [InlineData("throw {|DA0005:new NullTextException()|};")]
    [InlineData("throw {|DA0005:new NullTextException(null)|};")]
    [InlineData("throw {|DA0005:new BelowNullTextException()|};")]
    [InlineData("throw {|DA0005:new TextAndInnerException()|};")]
    [InlineData("throw {|DA0005:new OptionalException(\"\")|};")]
    [InlineData("throw {|DA0005:new()|};")]
    [InlineData("var size = names.Length > 0 ? names.Length : throw {|DA0005:new FormatException()|};")]
    [InlineData("throw {|DA0005:new CartException()|};")]
    [InlineData("throw {|DA0005:new EmptyCartException()|};")]
    public Task An_exception_without_a_message_is_reported(string statement) => Verify(InMethod(statement));

    [Theory]
    [InlineData("throw new InvalidOperationException(\"The cart is empty\");")]
    [InlineData("throw new InvalidOperationException(names[0]);")]
    [InlineData("throw new InvalidOperationException(null, new Exception(\"The cart is empty\"));")]
    [InlineData("throw new InvalidOperationException { Data = { [\"cart\"] = 5 } };")]
    [InlineData("throw new NotImplementedException();")]
    [InlineData("throw new NotSupportedException();")]
    [InlineData("throw new OperationCanceledException();")]
    [InlineData("throw new TaskCanceledException();")]
    [InlineData("throw new System.Diagnostics.UnreachableException();")]
    [InlineData("throw new EndOfStreamException();")]
    [InlineData("throw new System.Text.Json.JsonException();")]
    [InlineData("throw new ArgumentException();")]
    [InlineData("throw new ArgumentNullException();")]
    [InlineData("throw new OwnMessageException();")]
    [InlineData("throw new BaseTextException();")]
    [InlineData("throw new BelowBaseTextException();")]
    [InlineData("throw new PrimaryException();")]
    [InlineData("throw new OptionalException();")]
    [InlineData("throw new NoPlaceException();")]
    [InlineData("throw new RequiredTextException(names[0]);")]
    [InlineData("throw new TextAndInnerException(inner: new Exception(\"The cart is empty\"));")]
    [InlineData("throw new TextAndInnerException(code: 5);")]
    [InlineData("throw new CallerException();")]
    [InlineData("throw new FallbackException();")]
    [InlineData("throw new FallbackException(\"\");")]
    [InlineData("throw new BelowOptionalException();")]
    [InlineData("throw new OtherConstructorException(\"\");")]
    [InlineData("throw new CartNameException();")]
    [InlineData("throw new JsonCartException();")]
    [InlineData("var error = new InvalidOperationException();")]
    [InlineData("try { } catch { throw; }")]
    public Task An_exception_that_says_something_is_fine(string statement) => Verify(InMethod(statement));

    [Theory]
    [InlineData("string Name { get => \"\"; set => throw new InvalidOperationException(); }")]
    [InlineData("string Name { get => \"\"; set { throw new InvalidOperationException(); } }")]
    [InlineData("void Load() => throw new InvalidOperationException();")]
    [InlineData("void Load() { throw new InvalidOperationException(); }")]
    [InlineData("void Load() { Clear(); throw {|DA0005:new InvalidOperationException()|}; }")]
    [InlineData("void Load(int id) { if (id == 0) { throw {|DA0005:new InvalidOperationException()|}; } }")]
    [InlineData("int Load(int id) => id switch { 0 => 1, _ => throw {|DA0005:new InvalidOperationException()|} };")]
    [InlineData("Action Load() => () => throw {|DA0005:new InvalidOperationException()|};")]
    public Task A_member_that_only_throws_is_fine(string member) => Verify($"using System;\npublic class Cart {{ void Clear() {{ }} {member} }}");

    [Fact]
    public async Task The_editor_and_the_build_agree_about_an_exception_of_another_project()
    {
        var token = TestContext.Current.CancellationToken;
        var system = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
        var errors = CSharpCompilation.Create(
            "errors",
            [CSharpSyntaxTree.ParseText("public class CartException : System.Exception { public CartException() { } public CartException(string message) : base(message) { } }", cancellationToken: token)],
            [system],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var built = new MemoryStream();
        Assert.True(errors.Emit(built, cancellationToken: token).Success);

        foreach (var reference in new MetadataReference[] { errors.ToMetadataReference(), MetadataReference.CreateFromImage(built.ToArray()) })
        {
            var shop = CSharpCompilation.Create(
                "shop", [CSharpSyntaxTree.ParseText("class Cart { void Run() { Run(); throw new CartException(); } }", cancellationToken: token)], [system, reference]);
            Assert.Empty(await shop.WithAnalyzers([new ExceptionSaysWhatAnalyzer()]).GetAnalyzerDiagnosticsAsync(token));
        }
    }

    [Fact]
    public async Task The_message_says_what_to_do() => Assert.Equal(
        "This 'InvalidOperationException' has no message, so whoever reads the log has to find out what went wrong. Fix: pass a message that says it, with the values that led here.",
        await RuleTest<ExceptionSaysWhatAnalyzer>.MessageAsync(InMethod("throw new InvalidOperationException();")));

    private static string InMethod(string statement) =>
        $$"""
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.IO;
        using System.Text.Json;
        using System.Threading.Tasks;

        public class CartException : Exception
        {
            public CartException() { }
            public CartException(string message) : base(message) { }
        }

        public class EmptyCartException : CartException
        {
            public EmptyCartException() : base() { }
            public EmptyCartException(string message) : base(message) { }
        }

        public class OwnMessageException : Exception
        {
            public OwnMessageException() { }
            public OwnMessageException(string cart) { }
            public override string Message => "The cart is empty";
        }

        public class BaseTextException : Exception
        {
            public BaseTextException() : base("The cart is empty") { }
            public BaseTextException(string message) : base(message) { }
        }

        public class BelowBaseTextException : BaseTextException
        {
            public BelowBaseTextException() { }
            public BelowBaseTextException(string message) : base(message) { }
        }

        public class PrimaryException() : Exception("The cart is empty")
        {
            public PrimaryException(string cart) : this() { }
        }

        public class OptionalException(string message = "The cart is empty") : Exception(message);

        public class RequiredTextException(string message) : Exception(message);

        public class NullTextException(string? message = null) : Exception(message);

        public class BelowNullTextException(string? message = null) : NullTextException(message);

        public class BelowOptionalException : OptionalException
        {
            public BelowOptionalException() { }
            public BelowOptionalException(string message) : base(message) { }
        }

        public class TextAndInnerException : Exception
        {
            public TextAndInnerException(string? message = null, Exception? inner = null, int code = 0) : base(message, inner) { }
        }

        public class CallerException([System.Runtime.CompilerServices.CallerMemberName] string? message = null) : Exception(message);

        public class FallbackException(string? message = null) : Exception(message ?? "The cart is empty");

        public class OtherConstructorException : Exception
        {
            public OtherConstructorException() : base("The cart is empty") { }
            public OtherConstructorException(string? cart = null, int code = 0) : this() { }
        }

        public class CartNameException : Exception
        {
            public CartNameException(string? cart = null) => Cart = cart;
            public string? Cart { get; }
        }

        public class NoPlaceException : Exception { }

        public class JsonCartException : JsonException
        {
            public JsonCartException() { }
            public JsonCartException(string message) : base(message) { }
        }

        public class Cart
        {
            public void Run(string[] names)
            {
                Array.Sort(names);
                {{statement}}
            }
        }
        """;

    private static Task Verify(string source) => RuleTest<ExceptionSaysWhatAnalyzer>.VerifyAsync(source);
}
