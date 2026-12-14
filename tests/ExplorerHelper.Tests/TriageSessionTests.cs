using ExplorerHelper.Models;
using ExplorerHelper.Services;

namespace ExplorerHelper.Tests;

public sealed class TriageSessionTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("eh-triage-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private FileEntry MakeFile(string relative)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, relative);
        return new FileEntry(new FileInfo(path));
    }

    [Fact]
    public void Folders_are_never_marked()
    {
        var session = new TriageSession();
        var folder = new FileEntry(new DirectoryInfo(_root));
        session.Set(folder, TriageFlag.Reject);
        Assert.Empty(session.Marked);
        Assert.Equal(TriageFlag.None, folder.Flag);
    }

    [Fact]
    public void Rebind_puts_marks_back_on_a_reloaded_folder_and_adopts_the_new_entries()
    {
        var session = new TriageSession();
        session.Set(MakeFile("a.txt"), TriageFlag.Reject);

        var reloaded = MakeFile("a.txt");
        session.Rebind([reloaded]);

        Assert.Equal(TriageFlag.Reject, reloaded.Flag);
        Assert.Same(reloaded, Assert.Single(session.Marked));
    }

    [Fact]
    public void Marks_span_folders_and_pending_can_be_scoped_to_one()
    {
        var session = new TriageSession();
        session.Set(MakeFile(@"one\b.txt"), TriageFlag.Keep);
        session.Set(MakeFile(@"one\a.txt"), TriageFlag.Keep);
        session.Set(MakeFile(@"two\c.txt"), TriageFlag.Keep);

        Assert.Equal(2, session.FolderCount);
        Assert.Equal(["a.txt", "b.txt", "c.txt"], session.Pending(TriageFlag.Keep).Select(e => e.Name));
        Assert.Single(session.Pending(TriageFlag.Keep, Path.Combine(_root, "two")));
    }

    [Fact]
    public void Rename_follows_the_mark_and_forget_drops_it()
    {
        var session = new TriageSession();
        var entry = MakeFile("old.txt");
        session.Set(entry, TriageFlag.Reject);

        var newPath = Path.Combine(_root, "new.txt");
        session.Rename(entry.FullPath, newPath);
        Assert.Equal(TriageFlag.Reject, session.FlagFor(newPath));
        Assert.Equal(TriageFlag.None, session.FlagFor(entry.FullPath));

        session.Forget(newPath);
        Assert.Empty(session.Marked);
    }

    [Fact]
    public void Clearing_unflags_every_entry()
    {
        var session = new TriageSession();
        var entry = MakeFile("x.txt");
        session.Set(entry, TriageFlag.Keep);
        session.Clear();
        Assert.Equal(TriageFlag.None, entry.Flag);
        Assert.Empty(session.Marked);
    }
}
