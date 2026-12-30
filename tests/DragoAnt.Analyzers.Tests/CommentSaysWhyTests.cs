using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;

namespace DragoAnt.Analyzers.Tests;

public sealed class CommentSaysWhyTests
{
    [Fact]
    public Task A_comment_on_its_own_line_goes_with_its_line() => Fixes(
        """
        public class Cart
        {
            {|DA0001:// Adds the item|}
            public void Add(int id) { }
        }
        """,
        """
        public class Cart
        {
            public void Add(int id) { }
        }
        """);

    [Fact]
    public Task Lines_below_each_other_are_one_comment() => Fixes(
        """
        public class Cart
        {
            {|DA0001:// Adds the item
            // to the cart|}
            public void Add(int id) { }
        }
        """,
        """
        public class Cart
        {
            public void Add(int id) { }
        }
        """);

    [Theory]
    [InlineData("// WHY: the order service rejects more than five\n    // since 2024")]
    [InlineData("// TODO: ask the order team")]
    public Task A_reason_below_an_empty_comment_stays(string reason) => Fixes(
        $"public class Cart\n{{\n    {{|DA0001:// The limit|}}\n    {reason}\n    public int Limit = 5;\n}}\n",
        $"public class Cart\n{{\n    {reason}\n    public int Limit = 5;\n}}\n");

    [Fact]
    public Task Behind_code_the_code_stays() => Fixes(
        """
        public class Cart
        {
            public int Limit = 5; {|DA0001:// five|}
            public int Size = 1; {|DA0001:// one|}
        }
        """,
        """
        public class Cart
        {
            public int Limit = 5;
            public int Size = 1;
        }
        """);

    [Fact]
    public Task Inside_a_line_the_code_stays() => Fixes(
        """
        public class Cart
        {
            public void Add(int id {|DA0001:/* of the item */|}) { }
        }
        """,
        """
        public class Cart
        {
            public void Add(int id) { }
        }
        """);

    [Fact]
    public Task A_reason_behind_code_goes_on_below_its_first_line() => Fixes(
        """
        public class Cart
        {
            public int Limit = 5; // WHY: the order service rejects
                                  // more than five
            {|DA0001:// The size|}
            public int Size = 1;
        }
        """,
        """
        public class Cart
        {
            public int Limit = 5; // WHY: the order service rejects
                                  // more than five
            public int Size = 1;
        }
        """);

    [Theory]
    [InlineData("// WHY:")]
    [InlineData("/* WHY: */")]
    [InlineData("//// int size = 5;")]
    [InlineData("/////////////")]
    [InlineData("/**/")]
    [InlineData("/*** The limit ***/")]
    public Task Without_words_or_only_looking_like_documentation_it_goes(string comment) => Fixes(
        $"public class Cart\n{{\n    {{|DA0001:{comment}|}}\n    public int Limit = 5;\n}}\n",
        "public class Cart\n{\n    public int Limit = 5;\n}\n");

    [Fact]
    public Task Before_code_the_indentation_stays() => Fixes(
        "public class Cart\n{\n    {|DA0001:/* one */|} public int Limit = 5;\n}\n",
        "public class Cart\n{\n    public int Limit = 5;\n}\n");

    [Fact]
    public Task Code_without_a_space_behind_the_comment_does_not_join() => Fixes(
        """
        public class Cart
        {
            public int Limit() { return {|DA0001:/* the default */|}5; }
            public int Size() { int{|DA0001:/* one */|}size = 1; return size; }
        }
        """,
        """
        public class Cart
        {
            public int Limit() { return 5; }
            public int Size() { int size = 1; return size; }
        }
        """);

    [Theory]
    [InlineData("// WHY: the order service rejects more than five")]
    [InlineData("//WHY: the order service rejects more than five")]
    [InlineData("/* WHY: the order service rejects more than five */")]
    [InlineData("// WHY: the order service rejects\n    // more than five")]
    [InlineData("/// <summary>The most items.</summary>")]
    [InlineData("/** <summary>The most items.</summary> */")]
    [InlineData("// TODO: ask the order team")]
    [InlineData("// ReSharper disable once InconsistentNaming")]
    [InlineData("//lang=json")]
    [InlineData("/*\n     * WHY: the order service rejects\n     * more than five\n     */")]
    [InlineData("/*\r\n       TODO: ask the order team\r\n     */")]
    [InlineData("// WHY:\n    // the order service rejects more than five")]
    [InlineData("// csharpier-ignore")]
    [InlineData("// NOSONAR")]
    [InlineData("// cSpell:disable-next-line")]
    [InlineData("// Stryker disable once all")]
    [InlineData("// @formatter:off")]
    public async Task What_is_allowed_is_not_reported(string comment)
    {
        var source = $"public class Cart\n{{\n    {comment}\n    public int Limit = 5;\n}}\n";

        await Verify(source);
        Assert.Empty(await WithoutDocumentationFile(source));
    }

    [Fact]
    public Task The_header_of_a_file_and_text_in_a_string_are_not_reported() => Verify(
        """
        // Copyright (c) Contoso
        // Licensed under the MIT license

        public class Cart
        {
            public string Url = "https://contoso.com // no comment";
        }
        """);

#if NET11_0_OR_GREATER
    // WHY: only the newest compiler, which the tests for net11.0 use, knows this syntax.
    [Fact]
    public async Task Comments_in_the_syntax_of_CSharp_15_are_found()
    {
        var tree = CSharpSyntaxTree.ParseText(
            """
            public union Pet(Cat, /* one */ Dog);
            public closed record Gate;
            public static class Names
            {
                extension(IEnumerable<int> list) { public int this[int /* two */ index] => list.ElementAt(index); }
                public static HashSet<string> Set(string[] values) => [with(/* three */ StringComparer.Ordinal), .. values];
                public static void Walk(int[] cells)
                {
                    outer: foreach (var cell in cells) { continue /* four */ outer; }
                }
            }
            """,
            new CSharpParseOptions(LanguageVersion.CSharp15),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Empty(tree.GetDiagnostics(TestContext.Current.CancellationToken));
        var found = await CSharpCompilation.Create("test", [tree]).WithAnalyzers([new CommentSaysWhyAnalyzer()]).GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);
        Assert.Equal(4, found.Length);
    }
#endif

    [Fact]
    public async Task Every_rule_has_a_page()
    {
        foreach (var rule in new CommentSaysWhyAnalyzer().SupportedDiagnostics)
        {
            var page = Path.Combine(Repository.Root, "docs", "rules", rule.Id + ".md");
            Assert.StartsWith($"# {rule.Id}: ", await File.ReadAllTextAsync(page), StringComparison.Ordinal);
            Assert.EndsWith($"/docs/rules/{rule.Id}.md", rule.HelpLinkUri, StringComparison.Ordinal);
        }
    }

    private static Task<System.Collections.Immutable.ImmutableArray<Diagnostic>> WithoutDocumentationFile(string source) =>
        CSharpCompilation
            .Create("test", [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(documentationMode: DocumentationMode.None))])
            .WithAnalyzers([new CommentSaysWhyAnalyzer()])
            .GetAnalyzerDiagnosticsAsync();

    private static Task Verify(string source) => Fixes(source, source);

    private static Task Fixes(string source, string expected) =>
        new CSharpCodeFixTest<CommentSaysWhyAnalyzer, CommentSaysWhyCodeFix, DefaultVerifier>
        {
            TestCode = source,
            FixedCode = expected,
            ReferenceAssemblies = ReferenceAssemblies.NetStandard.NetStandard20,
        }.RunAsync();
}
