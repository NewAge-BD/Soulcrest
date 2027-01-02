using System.Text;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>Recordings stay in their folder: nothing outside is read, overwritten or deleted.</summary>
public sealed class SafeStorageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "Soulcrest-SafeStorage-" + Guid.NewGuid().ToString("N"));
    private readonly string _outside = Path.Combine(Path.GetTempPath(), "Soulcrest-Outside-" + Guid.NewGuid().ToString("N"));
    private readonly string _id = Guid.NewGuid().ToString("N");

    public SafeStorageTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, _id)); Directory.CreateDirectory(_outside);
        File.WriteAllText(Path.Combine(_outside, "keep.json"), "keep");
    }

    [Fact]
    public void ASessionIsDeletedWithEverythingInIt()
    {
        File.WriteAllText(Path.Combine(_root, _id, "state.json"), "x");
        Assert.False(new SessionFolders(_root).Delete(_id));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_root));
    }

    [Fact]
    public void ASessionWithALinkInsideIsNotDeleted()
    {
        using var link = new FolderLink(Path.Combine(_root, _id, "link"), _outside);
        Assert.Throws<InvalidDataException>(() => new SessionFolders(_root).Delete(_id));
        Assert.True(Directory.Exists(Path.Combine(_root, _id)));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(_outside, "keep.json")));
    }

    [Fact]
    public void ADeletedSessionThatCannotBeRemovedYetIsRemovedLater()
    {
        var blocked = new SessionFolders(_root, delete: _ => throw new IOException("Synthetic."));
        Assert.True(blocked.Delete(_id)); Assert.Empty(blocked.All()); Assert.True(blocked.CleanUp());
        var later = new SessionFolders(_root);
        Assert.False(later.CleanUp()); Assert.Empty(Directory.EnumerateDirectories(_root));
    }

    [Fact]
    public void OnlyFoldersWithASessionIdAreSessions()
    {
        Directory.CreateDirectory(Path.Combine(_root, "notes"));
        Directory.CreateDirectory(Path.Combine(_root, Guid.Empty.ToString("N")));
        Assert.Equal(new[] { Path.Combine(_root, _id) }, new SessionFolders(_root).All());
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../other")]
    [InlineData("")]
    public void ANameNeverLeadsOutOfItsFolder(string name) =>
        Assert.Throws<InvalidDataException>(() => SafeStorage.Child(_root, name));

    [Fact]
    public void AFileBehindALinkIsNotOverwritten()
    {
        using var link = new FolderLink(Path.Combine(_root, "link"), _outside);
        Assert.Throws<InvalidDataException>(() => SafeStorage.Write(Path.Combine(_root, "link", "keep.json"), "new"u8.ToArray()));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(_outside, "keep.json")));
        Assert.Single(Directory.EnumerateFiles(_outside));
    }

    [Fact]
    public void AFailedWriteLeavesTheFormerContentAndNothingElse()
    {
        var path = Path.Combine(_root, "new", "state.json");
        SafeStorage.Write(path, Encoding.UTF8.GetBytes("first"));
        Assert.Throws<IOException>(() => SafeStorage.Write(path, Encoding.UTF8.GetBytes("second"), (_, _) => throw new IOException("Synthetic.")));
        Assert.Equal("first", File.ReadAllText(path)); Assert.Single(Directory.EnumerateFiles(Path.GetDirectoryName(path)!));
        SafeStorage.Write(path, Encoding.UTF8.GetBytes("third"));
        Assert.Equal("third", File.ReadAllText(path));
    }

    [Fact]
    public void AFolderInPlaceOfTheFileIsRefused()
    {
        Assert.Throws<InvalidDataException>(() => SafeStorage.Write(Path.Combine(_root, _id), [1]));
        Assert.Single(Directory.EnumerateFileSystemEntries(_root));
    }

    [Theory]
    [InlineData(@"\\synthetic.invalid\share\state.json")]
    [InlineData(@"C:\synthetic\state.json:stream")]
    public void NetworkPathsAndAlternateStreamsAreRefused(string path) => Assert.Throws<InvalidDataException>(() => SafeStorage.Check(path));

    public void Dispose() { Directory.Delete(_root, recursive: true); Directory.Delete(_outside, recursive: true); }
}
