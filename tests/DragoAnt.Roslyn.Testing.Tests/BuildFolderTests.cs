namespace DragoAnt.Roslyn.Testing.Tests;

public sealed class BuildFolderTests
{
    private const string Project = """
        <Project>
          <Target Name="Build">
            <Message Importance="high" Text="it runs" />
            <WriteLinesToFile File="out/note.txt" Lines="hello" />
            <Error Condition="'$(Fail)'=='true'" Text="told to fail" />
          </Target>
        </Project>
        """;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_build_runs_in_the_folder_and_its_files_can_be_read()
    {
        string path;
        using (var folder = new BuildFolder())
        {
            path = folder.Path;
            folder.Write("src/Shop/Shop.proj", Project);

            var output = await folder.DotNetAsync(["build", "src/Shop/Shop.proj", "-nologo"], Cancel);

            output.Should().Contain("it runs");
            folder.Read("src/Shop/out/note.txt")!.TrimEnd().Should().Be("hello");
            folder.Read("src/Shop/out/other.txt").Should().BeNull();
        }

        Directory.Exists(path).Should().BeFalse();
    }

    [Fact]
    public async Task A_build_that_fails_shows_its_output()
    {
        using var folder = new BuildFolder();
        folder.Write("Shop.proj", Project);

        (await FluentActions.Awaiting(() => folder.DotNetAsync(["build", "Shop.proj", "-p:Fail=true"], Cancel)).Should().ThrowAsync<RoslynTestingException>())
            .Which.Message.Should().StartWith("'dotnet build Shop.proj -p:Fail=true' ended with exit code 1:").And.Contain("told to fail");
    }

    [Fact]
    public async Task A_command_that_takes_too_long_is_stopped()
    {
        using var folder = new BuildFolder { Timeout = TimeSpan.FromMilliseconds(1) };
        folder.Write("Shop.proj", Project);

        await FluentActions.Awaiting(() => folder.DotNetAsync(["build", "Shop.proj"], Cancel)).Should().ThrowAsync<RoslynTestingException>().WithMessage("*did not end within*");
    }
}
