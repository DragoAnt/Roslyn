using System.Text;

namespace DragoAnt.Roslyn.Shared.Tests;

public sealed class DocumentFileTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("document-file-").FullName;

    private string Document => Path.Combine(_folder, "new folder", "calls.json");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Write_MakesTheFolder_ReplacesTheFile_AndLeavesNothingElse()
    {
        DocumentFile.Write(Document, "a long first text");
        DocumentFile.Write(Document, "é€😀");

        File.ReadAllBytes(Document).Should().Equal(Encoding.UTF8.GetBytes("é€😀"));
        Directory.GetFiles(_folder, "*", SearchOption.AllDirectories).Should().Equal(Document);
    }

    [Fact]
    public void AFileThatCannotBeWritten_IsAFault_AndStopsNothing()
    {
        Directory.CreateDirectory(Document);
        var faults = new FaultLog();

        faults.Try("the document", () => DocumentFile.Write(Document, "text")).Should().BeFalse();

        faults.Count.Should().Be(1);
        Directory.GetFiles(_folder, "*", SearchOption.AllDirectories).Should().BeEmpty();
    }
}
