using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DragoAnt.Analyzers.Tests;

public sealed class IgnoredResultTests
{
    [Theory]
    [InlineData("{|DA0004:Cancel(5)|};")]
    [InlineData("{|DA0004:this.Cancel(5)|};")]
    [InlineData("other?{|DA0004:.Cancel(5)|};")]
    [InlineData("await {|DA0004:CancelAsync(5)|};")]
    [InlineData("await {|DA0004:CancelAsync(5)|}.ConfigureAwait(false);")]
    [InlineData("await {|DA0004:CancelAsync(5)|}.WaitAsync(TimeSpan.FromSeconds(1));")]
    [InlineData("await {|DA0004:CancelAsync(5)|}.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);")]
    [InlineData("await {|DA0004:CancelSoonAsync(5)|}.AsTask();")]
    [InlineData("await {|DA0004:job.WaitAsync()|};")]
    [InlineData("await {|DA0004:CancelSoonAsync(5)|};")]
    [InlineData("{|DA0004:CancelAsync(5)|};")]
    [InlineData("{|DA0004:Ask<string>()|};")]
    [InlineData("{|DA0004:Inherited()|};")]
    [InlineData("{|DA0004:FromInterface()|};")]
    [InlineData("{|DA0004:Field()|};")]
    [InlineData("await {|DA0004:client.PostAsync(\"cancel\", null)|};")]
    [InlineData("Action run = () => { {|DA0004:Cancel(5)|}; };")]
    [InlineData("void Run() => {|DA0004:Cancel(5)|};")]
    public Task A_result_nobody_looks_at_is_reported(string statement) => Verify(InMethod(statement));

    [Theory]
    [InlineData("var result = Cancel(5);")]
    [InlineData("if (!Cancel(5).Succeeded) { return; }")]
    [InlineData("_ = Cancel(5);")]
    [InlineData("_ = await CancelAsync(5);")]
    [InlineData("Cancel(5).OnFailure(Console.WriteLine);")]
    [InlineData("(await CancelAsync(5)).OnFailure(Console.WriteLine);")]
    [InlineData("Cancel(5).Log();")]
    [InlineData("await CancelAsync(5).LogAsync();")]
    [InlineData("await CancelAsync(5).ContinueWith(done => done.Result.Log());")]
    [InlineData("var result = Cancel(5); result.Log();")]
    [InlineData("Action run = () => Cancel(5);")]
    [InlineData("Func<OrderResult> run = () => Cancel(5);")]
    [InlineData("names.Add(\"a\");")]
    [InlineData("await UpsertAsync();")]
    [InlineData("await ReadAsync();")]
    [InlineData("Count();")]
    [InlineData("Defaults();")]
    [InlineData("Text();")]
    [InlineData("Hidden();")]
    [InlineData("await Task.Delay(5);")]
    [InlineData("CancelAsync(5).Wait();")]
    [InlineData("System.Threading.Tasks.Parallel.For(0, 5, _ => { });")]
    public Task What_is_looked_at_or_says_nothing_is_fine(string statement) => Verify(InMethod(statement));

    [Theory]
    [InlineData("Contoso.Count", "{|DA0004:Count()|};")]
    [InlineData("Contoso.Nothing, Contoso.Count", "{|DA0004:Count()|}; {|DA0004:MoreCount()|}; {|DA0004:Cancel(5)|};")]
    [InlineData("Contoso.Reply`1", "{|DA0004:Reply()|};")]
    [InlineData("Contoso.ICounted", "{|DA0004:MoreCount()|}; Count();")]
    [InlineData("Azure.Response", "await {|DA0004:UpsertAsync()|}; await {|DA0004:ReadAsync()|};")]
    [InlineData("Count,, ", "Count();")]
    [InlineData("", "Count(); {|DA0004:Cancel(5)|};")]
    public Task The_settings_name_more_types(string types, string statement) =>
        RuleTest<IgnoredResultAnalyzer>.VerifyAsync(InMethod(statement), ("/.editorconfig", $"root = true\n[*.cs]\nDA0004.result_types = {types}\n"));

    [Fact]
    public async Task A_test_project_is_left_alone()
    {
        var code = CSharpCompilation.Create(
            "test",
            [CSharpSyntaxTree.ParseText(InMethod("Cancel(5);"))],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location), MetadataReference.CreateFromFile(typeof(FactAttribute).Assembly.Location)]);

        Assert.Empty(await code.WithAnalyzers([new IgnoredResultAnalyzer()]).GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken));
        var noTest = code.WithReferences(code.References.Take(1));
        Assert.Single(await noTest.WithAnalyzers([new IgnoredResultAnalyzer()]).GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task The_message_says_what_to_do()
    {
        Assert.Equal(
            "'CancelAsync' returns 'OrderResult', which can say that it failed, and nobody looks at it. Fix: check 'Succeeded' and handle the failure, or write '_ =' in front if a failure does not matter here.",
            await RuleTest<IgnoredResultAnalyzer>.MessageAsync(InMethod("await CancelAsync(5);")));
    }

    private static string InMethod(string statement) =>
        $$"""
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Net.Http;
        using System.Threading.Tasks;

        namespace Azure
        {
            public abstract class Response { public virtual bool IsError { get; } }
        }

        namespace Contoso
        {
            public class TableResponse : Azure.Response { }
            public class OrderResult { public bool Succeeded { get; } public OrderResult OnFailure(Action<string> run) => this; }
            public class CancelResult : OrderResult { }
            public class Answer<T> { public T? Value { get; } public bool IsError { get; } }
            public interface IOutcome { bool IsSuccess { get; } }
            public class Outcome { public readonly bool Failed; }
            public interface ICounted { }
            public class Count { public int Rows { get; } }
            public class MoreCount : Count, ICounted { }
            public class Reply<T> { }
            public class Defaults { public static bool Success => true; }
            public class Text { public string Success => ""; }
            public class Hidden { private bool Success => true; public bool Look() => Success; }

            public static class Extensions { public static OrderResult Log(this OrderResult result) => result; public static async Task<OrderResult> LogAsync(this Task<OrderResult> result) => await result; }
            public class Job { public Task<OrderResult> WaitAsync() => Task.FromResult(new OrderResult()); }

            public class Orders
            {
                private readonly HttpClient client = new();
                private readonly HashSet<string> names = [];
                private readonly Orders? other = null;
                private readonly Job job = new();

                public OrderResult Cancel(int id) => new();
                public Task<OrderResult> CancelAsync(int id) => Task.FromResult(Cancel(id));
                public ValueTask<OrderResult> CancelSoonAsync(int id) => new(Cancel(id));
                public Answer<T> Ask<T>() => new();
                public CancelResult Inherited() => new();
                public IOutcome FromInterface() => null!;
                public Outcome Field() => new();
                public Task<Azure.Response> UpsertAsync() => Task.FromResult<Azure.Response>(new TableResponse());
                public Task<TableResponse> ReadAsync() => Task.FromResult(new TableResponse());
                public Count Count() => new();
                public MoreCount MoreCount() => new();
                public Reply<int> Reply() => new();
                public Defaults Defaults() => new();
                public Text Text() => new();
                public Hidden Hidden() => new();

                public async Task Run()
                {
                    await Task.Yield();
                    {{statement}}
                }
            }
        }
        """;

    private static Task Verify(string source) => RuleTest<IgnoredResultAnalyzer>.VerifyAsync(source);
}
