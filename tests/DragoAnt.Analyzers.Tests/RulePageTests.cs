using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;

namespace DragoAnt.Analyzers.Tests;

/// <summary>
/// Compiles every C# block of a page in <c>docs/rules</c> and runs the rule over it. A line with <c>&lt;- DA0000</c> is reported and no other line is.
/// A block under <c>Reported</c> without such a line has at least one finding. An <c>ini</c> block counts for the C# blocks below it in the same section.
/// </summary>
public sealed class RulePageTests
{
    /// <summary>What the blocks take for granted.</summary>
    private const string Reader = """
        global using System; global using System.Collections.Generic; global using System.Diagnostics.CodeAnalysis; global using System.IO;
        global using System.Globalization; global using System.Linq; global using System.Net.Http; global using System.Text; global using System.Threading.Tasks; global using Contoso;

        namespace Contoso
        {
            public class Order { public int Id => 0; public string Name => ""; public DateTime Date => default; }
            public class Database { public IQueryable<Order> Orders => null!; }
            public class OrderResult { public bool Succeeded => false; public OrderResult OnFailure(Action<string> run) => this; }
            public class IdentityResult { public bool Succeeded => false; }
            public class Outcome { public int Code => 0; }
            public class NotFoundResult { }
            public class User { public int Id => 0; }

            public class Orders
            {
                public Order? Load(int id) => null;
                public Task<Order?> LoadAsync(int id) => Task.FromResult<Order?>(null);
                public OrderResult Cancel(int id) => new();
                public Task<OrderResult> CancelAsync(int id) => Task.FromResult(new OrderResult());
                public Outcome Retry(int id) => new();
            }

            public class Users
            {
                public User? Find(int id) => null;
                public Task<IdentityResult> SetTwoFactorEnabledAsync(User user, bool enabled) => Task.FromResult(new IdentityResult());
            }

            public class Log { public void Write(string text) { } public void LogInformation(string text, params object[] values) { } }
        }

        partial class Page
        {
            private readonly int id = 5;
            private readonly int[] items = [];
            private readonly HashSet<string> names = [];
            private readonly List<string> parts = [];
            private readonly Database db = new();
            private readonly Order order = new();
            private readonly StringBuilder text = new();
            private readonly double width = 1.5;
            private readonly decimal price = 1.5m;
            private readonly int count = 5;
            private readonly object? value = null;
            private readonly Uri uri = new("https://contoso.com");
            private readonly User user = new();
            private readonly Orders orders = new();
            private readonly Orders? archive = null;
            private readonly Users users = new();
            private readonly Users userManager = new();
            private readonly HttpClient httpClient = new();
            private readonly StreamReader reader = null!;
            private readonly Log log = new();
            private readonly Log logger = new();
        }
        """;

    private static readonly ImmutableSortedDictionary<string, DiagnosticAnalyzer> Rules = typeof(CommentSaysWhyAnalyzer).Assembly.GetTypes()
        .Where(type => type.IsSubclassOf(typeof(DiagnosticAnalyzer)) && !type.IsAbstract)
        .Select(type => (DiagnosticAnalyzer)Activator.CreateInstance(type)!)
        .ToImmutableSortedDictionary(rule => rule.SupportedDiagnostics.Single().Id, rule => rule, StringComparer.Ordinal);

    public static TheoryData<string> Ids() => new(Rules.Keys);

    public static TheoryData<string, string, int> Blocks()
    {
        var data = new TheoryData<string, string, int>();
        foreach (var id in Rules.Keys)
        {
            foreach (var block in Read(id))
            {
                data.Add(id, block.Section, block.Line);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Blocks))]
    public async Task The_rule_reports_what_the_page_says(string id, string section, int line)
    {
        var token = TestContext.Current.CancellationToken;
        var block = Read(id).Single(one => one.Line == line);
        var references = await ReferenceAssemblies.Net.Net90.ResolveAsync(LanguageNames.CSharp, token);
        var (compilation, page, above) = Compile(block.Code, references);

        var found = (await compilation.WithAnalyzers([Rules[id]], new AnalyzerOptions([], new Settings(block.Settings))).GetAnalyzerDiagnosticsAsync(token))
            .Where(one => one.Location.SourceTree == page)
            .Select(one => one.Location.GetLineSpan().StartLinePosition.Line - above + line)
            .Distinct().Order().ToList();

        var marked = block.Code.Split('\n').Index().Where(one => one.Item.Contains($"<- {id}", StringComparison.Ordinal)).Select(one => one.Index + line).ToList();
        if (section == "Reported" && marked.Count == 0)
        {
            Assert.NotEmpty(found);
            return;
        }

        Assert.Equal(marked, found);
        Assert.False(section == "Not reported" && marked.Count > 0, "A block under 'Not reported' has a line that is reported.");
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void The_page_shows_bad_code_good_code_and_corner_cases(string id)
    {
        var sections = Read(id).Select(block => block.Section).ToHashSet(StringComparer.Ordinal);

        Assert.Superset(new HashSet<string>(StringComparer.Ordinal) { "Reported", "Not reported", "Corner cases" }, sections);
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public async Task The_rule_is_listed_in_the_article_and_in_the_readme(string id)
    {
        var token = TestContext.Current.CancellationToken;

        Assert.Contains($"| [`{id}`](./rules/{id}.md) |", await File.ReadAllTextAsync(Path.Combine(Repository.Root, "docs", "rules-for-agents.md"), token), StringComparison.Ordinal);
        Assert.Contains($"| [`{id}`](./docs/rules/{id}.md) |", await File.ReadAllTextAsync(Path.Combine(Repository.Root, "README.md"), token), StringComparison.Ordinal);
    }

    /// <summary>A block is a whole file, members of a class, or statements of a method: the first of these that compiles.</summary>
    private static (CSharpCompilation Compilation, SyntaxTree Page, int LinesAbove) Compile(string code, ImmutableArray<MetadataReference> references)
    {
        var parse = new CSharpParseOptions(LanguageVersion.Latest);
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable);
        var errors = new List<string>();
        foreach (var (before, after) in new[]
                 {
                     ("", ""),
                     ("partial class Page\n{\n", "\n}\n"),
                     ("partial class Page\n{\nasync Task<object?> Run()\n{\n", "\nawait Task.Yield();\nreturn null;\n}\n}\n"),
                 })
        {
            var page = CSharpSyntaxTree.ParseText(before + code + after, parse, "/Page.cs");
            var compilation = CSharpCompilation.Create("Page", [CSharpSyntaxTree.ParseText(Reader, parse, "/Reader.cs"), page], references, options);
            var wrong = compilation.GetDiagnostics().Where(one => one.Severity == DiagnosticSeverity.Error).ToList();
            if (wrong.Count == 0)
            {
                return (compilation, page, before.Count(character => character == '\n'));
            }

            errors.AddRange(wrong.Select(one => one.ToString()));
        }

        Assert.Fail("The block does not compile as a file, as members or as statements:\n" + string.Join('\n', errors));
        return default;
    }

    private static List<Block> Read(string id)
    {
        var blocks = new List<Block>();
        var (section, settings, language, start) = ("", "", (string?)null, 0);
        var lines = File.ReadAllLines(Path.Combine(Repository.Root, "docs", "rules", id + ".md"));
        foreach (var (index, line) in lines.Index())
        {
            if (language is null && line.StartsWith("## ", StringComparison.Ordinal))
            {
                (section, settings) = (line[3..], "");
            }
            else if (language is null && line.StartsWith("```", StringComparison.Ordinal))
            {
                (language, start) = (line[3..], index + 1);
            }
            else if (language is not null && line == "```")
            {
                var code = string.Join('\n', lines[start..index]);
                settings += language == "ini" ? code + "\n" : "";
                if (language == "csharp")
                {
                    blocks.Add(new Block(section, start + 1, code, settings));
                }

                language = null;
            }
        }

        return blocks;
    }

    private sealed record Block(string Section, int Line, string Code, string Settings);

    private sealed class Settings(string text) : AnalyzerConfigOptionsProvider
    {
        private readonly Values _values = new(AnalyzerConfigSet.Create(ImmutableArray.Create(AnalyzerConfig.Parse(text, "/.editorconfig"))).GetOptionsForSourcePath("/Page.cs").AnalyzerOptions);

        public override AnalyzerConfigOptions GlobalOptions => _values;

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _values;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _values;
    }

    private sealed class Values(ImmutableDictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value) => values.TryGetValue(key, out value);
    }
}
