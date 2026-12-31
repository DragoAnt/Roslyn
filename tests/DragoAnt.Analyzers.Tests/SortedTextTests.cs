using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;

namespace DragoAnt.Analyzers.Tests;

public sealed class SortedTextTests
{
    [Theory]
    [InlineData("names.{|DA0006:OrderBy(n => n)|};", "names.OrderBy(n => n, StringComparer.Ordinal);")]
    [InlineData("names.{|DA0006:OrderBy(n => n, null)|};", "names.OrderBy(n => n, StringComparer.Ordinal);")]
    [InlineData("names.{|DA0006:OrderBy(n => n, default(IComparer<string>))|};", "names.OrderBy(n => n, StringComparer.Ordinal);")]
    [InlineData("names.{|DA0006:OrderByDescending(n => n)|};", "names.OrderByDescending(n => n, StringComparer.Ordinal);")]
    [InlineData("items.OrderBy(i => i.Id).{|DA0006:ThenBy(i => i.Name)|};", "items.OrderBy(i => i.Id).ThenBy(i => i.Name, StringComparer.Ordinal);")]
    [InlineData("items.OrderBy(i => i.Id).{|DA0006:ThenByDescending(i => i.Name)|};", "items.OrderBy(i => i.Id).ThenByDescending(i => i.Name, StringComparer.Ordinal);")]
    [InlineData("names.{|DA0006:Order()|};", "names.Order(StringComparer.Ordinal);")]
    [InlineData("names.{|DA0006:OrderDescending()|};", "names.OrderDescending(StringComparer.Ordinal);")]
    [InlineData("names.AsParallel().{|DA0006:OrderBy(n => n)|};", "names.AsParallel().OrderBy(n => n, StringComparer.Ordinal);")]
    [InlineData("Enumerable.{|DA0006:OrderBy(names, n => n)|};", "Enumerable.OrderBy(names, n => n, StringComparer.Ordinal);")]
    [InlineData("list.{|DA0006:Sort()|};", "list.Sort(StringComparer.Ordinal);")]
    [InlineData("list.{|DA0006:Sort(0, 5, null)|};", "list.Sort(0, 5, StringComparer.Ordinal);")]
    [InlineData("maybe?.{|DA0006:Sort()|};", "maybe?.Sort(StringComparer.Ordinal);")]
    [InlineData("Array.{|DA0006:Sort(array)|};", "Array.Sort(array, StringComparer.Ordinal);")]
    [InlineData("Array.{|DA0006:Sort(array, 0, 5)|};", "Array.Sort(array, 0, 5, StringComparer.Ordinal);")]
    [InlineData("Array.{|DA0006:Sort(array, numbers)|};", "Array.Sort(array, numbers, StringComparer.Ordinal);")]
    [InlineData("array.AsSpan().{|DA0006:Sort()|};", "array.AsSpan().Sort(StringComparer.Ordinal);")]
    [InlineData("_ = {|DA0006:new SortedSet<string>()|};", "_ = new SortedSet<string>(StringComparer.Ordinal);")]
    [InlineData("_ = {|DA0006:new SortedSet<string>(names)|};", "_ = new SortedSet<string>(names, StringComparer.Ordinal);")]
    [InlineData("_ = {|DA0006:new SortedSet<string>|} { \"b\" };", "_ = new SortedSet<string>(StringComparer.Ordinal) { \"b\" };")]
    [InlineData("SortedSet<string> set = {|DA0006:new()|};", "SortedSet<string> set = new(StringComparer.Ordinal);")]
    [InlineData("_ = {|DA0006:new SortedDictionary<string, int>()|};", "_ = new SortedDictionary<string, int>(StringComparer.Ordinal);")]
    [InlineData("_ = {|DA0006:new SortedList<string, int>(5)|};", "_ = new SortedList<string, int>(5, StringComparer.Ordinal);")]
    [InlineData("names.{|DA0006:ToImmutableSortedSet()|};", "names.ToImmutableSortedSet(StringComparer.Ordinal);")]
    [InlineData("items.{|DA0006:ToImmutableSortedDictionary(i => i.Name, i => i.Id)|};", "items.ToImmutableSortedDictionary(i => i.Name, i => i.Id, StringComparer.Ordinal);")]
    [InlineData("ImmutableSortedSet.{|DA0006:Create<string>()|};", "ImmutableSortedSet.Create<string>(StringComparer.Ordinal);")]
    [InlineData("ImmutableSortedSet.{|DA0006:Create(\"b\", \"a\")|};", "ImmutableSortedSet.Create(StringComparer.Ordinal, \"b\", \"a\");")]
    [InlineData("ImmutableSortedSet.{|DA0006:CreateRange(names)|};", "ImmutableSortedSet.CreateRange(StringComparer.Ordinal, names);")]
    [InlineData("ImmutableSortedSet.{|DA0006:CreateBuilder<string>()|};", "ImmutableSortedSet.CreateBuilder<string>(StringComparer.Ordinal);")]
    [InlineData("ImmutableSortedDictionary.{|DA0006:Create<string, int>()|};", "ImmutableSortedDictionary.Create<string, int>(StringComparer.Ordinal);")]
    [InlineData("ImmutableArray.Create(\"b\").{|DA0006:Sort()|};", "ImmutableArray.Create(\"b\").Sort(StringComparer.Ordinal);")]
    [InlineData("_ = string.{|DA0006:Compare(\"a\", \"b\")|};", "_ = string.Compare(\"a\", \"b\", StringComparison.Ordinal);")]
    [InlineData("_ = string.{|DA0006:Compare(null, \"b\")|};", "_ = string.Compare(null, \"b\", StringComparison.Ordinal);")]
    [InlineData("_ = \"a\".{|DA0006:CompareTo(\"b\")|};", "_ = string.Compare(\"a\", \"b\", StringComparison.Ordinal);")]
    [InlineData("list.Sort((a, b) => a.{|DA0006:CompareTo(b)|});", "list.Sort((a, b) => string.Compare(a, b, StringComparison.Ordinal));")]
    [InlineData(
        "names\n            .Where(n => n.Length > 5)\n            .{|DA0006:OrderBy(\n                n => n\n            )|}\n            .ToList();",
        "names\n            .Where(n => n.Length > 5)\n            .OrderBy(\n                n => n, StringComparer.Ordinal\n            )\n            .ToList();")]
    public Task Text_sorted_without_a_comparer_gets_the_ordinal_one(string statement, string expected) => Fixes(InMethod(statement), InMethod(expected));

    [Theory]
    [InlineData("items.{|DA0006:OrderBy(i => (i.Id, i.Name))|};")]
    [InlineData("_ = {|DA0006:new SortedDictionary<(string From, string To), int>()|};")]
    [InlineData("_ = from item in items orderby {|DA0006:item.Name|} select item;")]
    [InlineData("SortedSet<string> set = {|DA0006:[\"b\", \"a\"]|};")]
    [InlineData("ImmutableSortedSet<string> set = {|DA0006:[\"b\", \"a\"]|};")]
    [InlineData("string? a = null; _ = a?.{|DA0006:CompareTo(\"b\")|};")]
    public Task Where_a_comparer_has_no_place_there_is_a_finding_and_no_fix(string statement) => Verify(InMethod(statement));

    [Theory]
    [InlineData("names.OrderBy(n => n, StringComparer.Ordinal);")]
    [InlineData("names.OrderBy(n => n, StringComparer.CurrentCulture);")]
    [InlineData("names.OrderBy(n => n.Length);")]
    [InlineData("items.OrderBy(i => i.Id).ThenBy(i => i.Sign);")]
    [InlineData("items.OrderBy(i => (i.Id, i.Sign));")]
    [InlineData("numbers.Order();")]
    [InlineData("list.Sort((a, b) => string.CompareOrdinal(a, b));")]
    [InlineData("list.Sort(StringComparer.Ordinal);")]
    [InlineData("Array.Sort(numbers);")]
    [InlineData("Array.Sort(numbers, array);")]
    [InlineData("_ = new SortedSet<string>(StringComparer.Ordinal);")]
    [InlineData("_ = new SortedSet<int>();")]
    [InlineData("_ = new SortedDictionary<int, string>();")]
    [InlineData("_ = new HashSet<string>();")]
    [InlineData("SortedSet<int> set = [5];")]
    [InlineData("List<string> all = [\"b\", \"a\"];")]
    [InlineData("numbers.ToImmutableSortedSet();")]
    [InlineData("ImmutableArray.Create(\"b\", \"a\");")]
    [InlineData("_ = string.Compare(\"a\", \"b\", StringComparison.Ordinal);")]
    [InlineData("_ = 5.CompareTo(6);")]
    [InlineData("names.AsQueryable().OrderBy(n => n);")]
    [InlineData("_ = from item in items.AsQueryable() orderby item.Name select item;")]
    [InlineData("items.AsQueryable().Select(i => i.Tags.OrderBy(t => t).First());")]
    [InlineData("Own.OrderBy(\"b\");")]
    public Task A_comparer_a_number_or_a_query_is_fine(string statement) => Verify(InMethod(statement));

    [Fact]
    public Task The_template_of_a_generator_is_looked_at_too() => Verify("// <auto-generated/>\n#nullable enable\n" + InMethod("names.{|DA0006:OrderBy(n => n)|};"), fix: false);

    [Theory]
    [InlineData("C:/repo/src/obj/Debug/net10.0/Gen/Gen.Names/Names.g.cs", 0)]
    [InlineData("Gen/Gen.Names/Names.g.cs", 0)]
    [InlineData("C:/repo/src/Template.g.cs", 1)]
    public async Task What_a_source_generator_wrote_is_left_alone(string path, int findings)
    {
        var references = await ReferenceAssemblies.Net.Net90.ResolveAsync(LanguageNames.CSharp, TestContext.Current.CancellationToken);
        var tree = CSharpSyntaxTree.ParseText("// <auto-generated/>\nusing System.Linq; class C { object M(string[] names) => names.OrderBy(n => n); }", path: path);
        var found = await CSharpCompilation.Create("test", [tree], references).WithAnalyzers([new SortedTextAnalyzer()]).GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);
        Assert.Equal(findings, found.Length);
    }

#if NET11_0_OR_GREATER
    // WHY: only the newest compiler, which the tests for net11.0 use, knows this syntax.
    [Theory]
    [InlineData("[ with(System.StringComparer.Ordinal), \"b\"]", 0)]
    [InlineData("[\"b\"]", 1)]
    public async Task A_comparer_in_a_collection_expression_of_CSharp_15_is_seen(string value, int findings)
    {
        var references = await ReferenceAssemblies.Net.Net90.ResolveAsync(LanguageNames.CSharp, TestContext.Current.CancellationToken);
        var tree = CSharpSyntaxTree.ParseText($"class C {{ System.Collections.Generic.SortedSet<string> names = {value}; }}", new CSharpParseOptions(LanguageVersion.CSharp15));
        var code = CSharpCompilation.Create("test", [tree], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.DoesNotContain(code.GetDiagnostics(TestContext.Current.CancellationToken), found => found.Severity == DiagnosticSeverity.Error);
        Assert.Equal(findings, (await code.WithAnalyzers([new SortedTextAnalyzer()]).GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken)).Length);
    }
#endif

    [Theory]
    [InlineData("true")]
    [InlineData("True")]
    public Task A_project_without_cultures_is_left_alone(string value) =>
        Verify(InMethod("names.OrderBy(n => n);"), settings: ("/.globalconfig", $"is_global = true\nbuild_property.InvariantGlobalization = {value}\n"));

    [Theory]
    [InlineData("is_global = true\ndotnet_diagnostic.CA1310.severity = warning\n", "_ = \"a\".CompareTo(\"b\"); _ = string.Compare(\"a\", \"b\");")]
    [InlineData("is_global = true\ndotnet_diagnostic.CA1310.severity = error\n", "_ = \"a\".CompareTo(\"b\"); names.{|DA0006:Order()|};")]
    [InlineData("is_global = true\ndotnet_diagnostic.CA1310.severity = none\n", "_ = \"a\".{|DA0006:CompareTo(\"b\")|};")]
    public Task What_CA1310_reports_is_not_reported_twice(string config, string statement) => Verify(InMethod(statement), fix: false, ("/.globalconfig", config));

    [Theory]
    [InlineData(
        "names.OrderBy(n => n);",
        "The order of this text depends on the language of the computer, because 'OrderBy' is not told how to compare. Fix: pass StringComparer.Ordinal. This does it for you: 'dotnet format analyzers --diagnostics DA0006 --severity warn'.")]
    [InlineData(
        "items.OrderBy(i => (i.Id, i.Name));",
        "The order of this text depends on the language of the computer, because 'OrderBy' is not told how to compare. Fix: sort by each part on its own, and pass StringComparer.Ordinal for the text.")]
    [InlineData(
        "_ = \"a\".CompareTo(\"b\");",
        "The order of this text depends on the language of the computer, because 'CompareTo' is not told how to compare. Fix: call string.Compare with StringComparison.Ordinal. This does it for you: 'dotnet format analyzers --diagnostics DA0006 --severity warn'.")]
    [InlineData(
        "string? a = null; _ = a?.CompareTo(\"b\");",
        "The order of this text depends on the language of the computer, because 'CompareTo' is not told how to compare. Fix: call string.Compare with StringComparison.Ordinal.")]
    [InlineData(
        "_ = from item in items orderby item.Name select item;",
        "The order of this text depends on the language of the computer, because 'OrderBy' is not told how to compare. Fix: pass StringComparer.Ordinal.")]
    public async Task The_message_says_what_to_do_and_names_the_command_when_there_is_a_fix(string statement, string message)
    {
        var shown = await RuleTest<SortedTextAnalyzer>.MessageAsync(InMethod(statement));

        Assert.Equal(message, shown);
        Assert.True(shown.Length < 300, $"The message has {shown.Length} characters.");
    }

    private static string InMethod(string statement) =>
        $$"""
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Collections.Immutable;
        using System.Linq;

        public static class Own { public static void OrderBy(string name) { } }
        public record Item(int Id, string Name, char Sign, string[] Tags);

        public class Orders
        {
            public void Run(IEnumerable<string> names, List<string> list, List<string>? maybe, string[] array, int[] numbers, Item[] items)
            {
                {{statement}}
            }
        }
        """;

    private static Task Verify(string source, bool fix = true, params (string Path, string Content)[] settings) =>
        fix ? Fixes(source, source, settings) : RuleTest<SortedTextAnalyzer>.VerifyAsync(source, settings);

    private static Task Fixes(string source, string expected, params (string Path, string Content)[] settings)
    {
        var test = new CSharpCodeFixTest<SortedTextAnalyzer, SortedTextCodeFix, DefaultVerifier>
        {
            TestCode = source,
            FixedCode = expected,
            ReferenceAssemblies = ReferenceAssemblies.Net.Net90,
        };
        test.SolutionTransforms.Add((solution, project) =>
            solution.WithProjectParseOptions(project, ((CSharpParseOptions)solution.GetProject(project)!.ParseOptions!).WithLanguageVersion(LanguageVersion.Latest)));
        foreach (var (path, content) in settings)
        {
            test.TestState.AnalyzerConfigFiles.Add((path, content));
        }

        return test.RunAsync(TestContext.Current.CancellationToken);
    }
}
