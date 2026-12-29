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

    [Fact]
    public async Task Every_rule_has_a_page()
    {
        foreach (var rule in new CommentSaysWhyAnalyzer().SupportedDiagnostics)
        {
            var page = Path.Combine(Repository, "docs", "rules", rule.Id + ".md");
            Assert.StartsWith($"# {rule.Id}: ", await File.ReadAllTextAsync(page), StringComparison.Ordinal);
            Assert.EndsWith($"/docs/rules/{rule.Id}.md", rule.HelpLinkUri, StringComparison.Ordinal);
        }
    }

    private static string Repository
    {
        get
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(folder.FullName, "DragoAnt.Roslyn.slnx")))
            {
                folder = folder.Parent ?? throw new InvalidOperationException("The tests run outside the repository.");
            }

            return folder.FullName;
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
