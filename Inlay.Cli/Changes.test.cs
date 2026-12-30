using System.Diagnostics;

namespace Inlay.Cli;

public sealed class ChangesTests : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("inlay-changes-").FullName;

    [Fact]
    public void ABranchIncludesItsCommitsItsEditsAndNewFiles()
    {
        Git("init", "-q", "-b", "main");
        Commit("a.test.cs", "1\n2\n3\n");
        Git("update-ref", "refs/remotes/origin/main", "HEAD");
        Commit("a.test.cs", "1\ncommitted\n3\n");
        File.WriteAllText(Path.Combine(root, "a.test.cs"), "1\ncommitted\nedited\n");
        File.WriteAllText(Path.Combine(root, "new.test.cs"), "1\n");

        var changes = Changes.OnBranch(root)!;

        Assert.Equal(["a.test.cs", "new.test.cs"], changes.Files);
        Assert.Equal([(2, 3)], changes.Ranges("a.test.cs"));
        Assert.Equal([(1, int.MaxValue)], changes.Ranges("new.test.cs"));
    }

    [Fact]
    public void AFolderOutsideGitHasNoKnownChanges() => Assert.Null(Changes.OnBranch(root));

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(root, recursive: true);
    }

    void Commit(string file, string text)
    {
        File.WriteAllText(Path.Combine(root, file), text);
        Git("add", ".");
        Git("-c", "user.name=Test", "-c", "user.email=test@example.test", "-c", "commit.gpgsign=false", "commit", "-qm", "change");
    }

    void Git(params string[] args)
    {
        using var process = Process.Start(new ProcessStartInfo("git", args) { WorkingDirectory = root })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }
}
