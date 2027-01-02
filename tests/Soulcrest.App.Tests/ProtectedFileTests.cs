using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class ProtectedFileTests : IDisposable
{
    private readonly ArcanaDraftTests.TempFolder _folder = new();
    private string Path => System.IO.Path.Combine(_folder.FullName, "plans.json");
    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("""{"a":null}""")]
    [InlineData("""{"a":["much too long for this file"]}""")]
    public void AnUnusableFileIsNeverReplaced(string content)
    {
        File.WriteAllText(Path, content);
        var file = new ProtectedFile(Path, maximumBytes: 20);
        Assert.Null(file.Load<Dictionary<string, string[]>>(saved => saved.Values.All(value => value is not null)));
        file.Save(new Dictionary<string, string[]> { ["b"] = [] });
        Assert.True(file.Error);
        Assert.False(file.Stores);
        Assert.Equal(content, File.ReadAllText(Path));
        Assert.Single(Directory.GetFiles(_folder.FullName));
    }

    [Fact]
    public void AMissingFileIsNoErrorAndASavedOneIsReadAgain()
    {
        var file = new ProtectedFile(Path);
        Assert.Null(file.Load<Dictionary<string, int>>(_ => true));
        Assert.False(file.Error);
        file.Save(new Dictionary<string, int> { ["a"] = 4 });
        Assert.Equal(4, new ProtectedFile(Path).Load<Dictionary<string, int>>(_ => true)!["a"]);
    }

    [Fact]
    public void AFailedSaveIsReportedAndTriedAgainWithTheNextOne()
    {
        var file = new ProtectedFile(Path);
        file.Save(1);
        using (File.Open(Path, FileMode.Open, FileAccess.Read, FileShare.None)) file.Save(2);
        Assert.True(file.Error);
        Assert.True(file.Stores);
        file.Save(3);
        Assert.False(file.Error);
        Assert.Equal("3", File.ReadAllText(Path));
    }

    [Fact]
    public void APartThatTurnsOutUnusableStopsSaving()
    {
        File.WriteAllText(Path, "[1]");
        var file = new ProtectedFile(Path);
        Assert.NotNull(file.Load<int[]>(_ => true));
        file.Reject();
        file.Save(new[] { 2 });
        Assert.Equal("[1]", File.ReadAllText(Path));
        Assert.True(file.Error);
    }

    [Fact]
    public void WithoutAPathNothingIsStored()
    {
        var file = new ProtectedFile(null);
        Assert.Null(file.Load<int[]>(_ => true));
        file.Save(new[] { 2 });
        Assert.False(file.Error || file.Stores);
    }
}
