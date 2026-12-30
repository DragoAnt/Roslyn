namespace DragoAnt.Analyzers.Tests;

public sealed class ExceptionSaysWhatTests
{
    [Theory]
    [InlineData("throw {|DA0005:new InvalidOperationException()|};")]
    [InlineData("throw {|DA0005:new Exception()|};")]
    [InlineData("throw {|DA0005:new InvalidOperationException(\"\")|};")]
    [InlineData("throw {|DA0005:new InvalidOperationException(null)|};")]
    [InlineData("throw {|DA0005:new InvalidOperationException(message: \" \")|};")]
    [InlineData("throw {|DA0005:new KeyNotFoundException()|};")]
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
