using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace DragoAnt.Analyzers;

/// <summary>What source generators write during the build of this project: nobody can change it here, apart from the code of a person in a Razor file.</summary>
internal sealed class GeneratorOutput
{
    private readonly string? _folder;

    public GeneratorOutput(AnalyzerOptions options)
    {
        // WHY: the props file of the package brings the first property to the compiler, and the .NET SDK the second.
        var settings = options.AnalyzerConfigOptionsProvider.GlobalOptions;
        if (settings.TryGetValue("build_property.CompilerGeneratedFilesOutputPath", out var folder) && !string.IsNullOrWhiteSpace(folder))
        {
            _ = settings.TryGetValue("build_property.ProjectDir", out var project);
            var path = Path.Combine(project ?? string.Empty, folder);
            _folder = Slashes(Path.IsPathRooted(path) ? Path.GetFullPath(path) : path).TrimEnd('/') + "/";
        }
    }

    /// <summary>Whether a source generator wrote the file.</summary>
    public bool Has(string path) =>
        !Path.IsPathRooted(path)
        || path.Split('/', '\\').Contains("obj", StringComparer.OrdinalIgnoreCase)
        || (_folder is not null && Slashes(path).StartsWith(_folder, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether the code comes from a Razor file, where a person wrote it. Only that code has a #line that names the file.</summary>
    public static bool IsFromRazor(SyntaxTree tree, TextSpan place) =>
        IsRazor(tree) && tree.GetMappedLineSpan(place) is { HasMappedPath: true, Path: var path }
        && (path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".cshtml", StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether the generated file can hold code of a Razor file. Quick, because it is asked for each operation.</summary>
    // WHY: Names.razor becomes Names_razor.g.cs, and since the .NET 11 SDK also Names_razor.decl.g.cs for its @code.
    public static bool IsRazor(SyntaxTree tree) =>
        tree.FilePath.EndsWith(".g.cs", StringComparison.Ordinal)
        && (tree.FilePath.IndexOf("_razor.", StringComparison.OrdinalIgnoreCase) >= 0 || tree.FilePath.IndexOf("_cshtml.", StringComparison.OrdinalIgnoreCase) >= 0);

    private static string Slashes(string path) => path.Replace('\\', '/');
}
