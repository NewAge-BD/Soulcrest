using System.Collections.Immutable;
using System.Text.Json;
using Soulcrest.App.Services;
using Soulcrest.Core.GenusInsight;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class GenusInsightFavoriteServiceTests
{
    private static readonly GenusInsightFavoriteKey First = new("special", 1, "FixingDamage");
    private static readonly GenusInsightFavoriteKey OtherSlot = new("special", 5, "FixingDamage");

    [Fact]
    public void MissingPreferencesAreEmptyAndReadingCreatesNoFiles()
    {
        using var f = new Folder();
        var service = new GenusInsightFavoriteService(f.Path);
        Assert.Empty(service.Snapshot.Favorites); Assert.False(service.Snapshot.Contains(First));
        Assert.Empty(service.Snapshot.GlobalStats); Assert.Empty(service.Snapshot.SlotOverrides);
        Assert.True(service.CanSave); Assert.False(service.SaveFailed);
        Assert.False(File.Exists(f.Path)); Assert.Empty(Directory.GetFiles(f.Root));
    }

    [Fact]
    public void FavoritesStaySlotScopedPersistAndDoNotMutateOldSnapshots()
    {
        using var f = new Folder();
        var service = new GenusInsightFavoriteService(f.Path);
        var original = service.Snapshot;
        service.Toggle(First);
        var afterFirst = service.Snapshot;
        Assert.True(afterFirst.Contains(First)); Assert.False(afterFirst.Contains(OtherSlot));
        service.Toggle(OtherSlot); service.Toggle(First);
        Assert.False(service.Snapshot.Contains(First)); Assert.True(service.Snapshot.Contains(OtherSlot));
        Assert.Empty(original.Favorites); Assert.Single(afterFirst.Favorites);
        Assert.True(afterFirst.Contains(First));
        var bytes = File.ReadAllBytes(f.Path);
        var reloaded = new GenusInsightFavoriteService(f.Path);
        Assert.False(reloaded.Snapshot.Contains(First)); Assert.True(reloaded.Snapshot.Contains(OtherSlot));
        Assert.Equal(bytes, File.ReadAllBytes(f.Path));
    }

    [Fact]
    public void JsonContainsOnlyGlobalDisplayKeysAndNoRuntimeIdentityOrRoll()
    {
        using var f = new Folder(); var service = new GenusInsightFavoriteService(f.Path); service.Toggle(First);
        using var document = JsonDocument.Parse(File.ReadAllBytes(f.Path));
        Assert.Equal(new[] { "globalStats", "schemaVersion", "slotOverrides" }, document.RootElement.EnumerateObject().Select(row => row.Name).Order());
        Assert.Equal(2, document.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.Empty(document.RootElement.GetProperty("globalStats").EnumerateArray());
        var favorite = Assert.Single(document.RootElement.GetProperty("slotOverrides").EnumerateArray());
        Assert.Equal(new[] { "genus", "isFavorite", "slot", "statId" }, favorite.EnumerateObject().Select(row => row.Name).Order());
        Assert.Equal("special", favorite.GetProperty("genus").GetString());
        Assert.Equal(1, favorite.GetProperty("slot").GetInt32());
        Assert.Equal("FixingDamage", favorite.GetProperty("statId").GetString());
        Assert.True(favorite.GetProperty("isFavorite").GetBoolean());
    }

    [Theory]
    [InlineData("unknown", 1, "FixingDamage")]
    [InlineData("special", 0, "FixingDamage")]
    [InlineData("special", 10, "FixingDamage")]
    [InlineData("special", 2, "FixingDamage")]
    [InlineData("special", 1, "UnknownStat")]
    public void UnknownAndUnavailableStatSlotCombinationsCannotBeFavorited(string genus, int slot, string stat)
    {
        using var f = new Folder(); var service = new GenusInsightFavoriteService(f.Path);
        Assert.Throws<ArgumentOutOfRangeException>(() => service.Toggle(new(genus, (byte)slot, stat)));
        Assert.Empty(service.Snapshot.Favorites); Assert.False(File.Exists(f.Path));
    }

    [Theory]
    [InlineData("duplicate-key")]
    [InlineData("duplicate-property")]
    [InlineData("unknown-stat")]
    [InlineData("unavailable-slot")]
    [InlineData("unknown-field")]
    [InlineData("schema")]
    [InlineData("null-array")]
    [InlineData("null-row")]
    [InlineData("oversized")]
    public void InvalidStoredDataIsPreservedAndNeverSilentlyReplaced(string variant)
    {
        using var f = new Folder();
        const string row = "{\"genus\":\"special\",\"slot\":1,\"statId\":\"FixingDamage\"}";
        var json = "{\"schemaVersion\":1,\"favorites\":[" + row + "]}";
        json = variant switch
        {
            "duplicate-key" => json.Replace(row, row + "," + row, StringComparison.Ordinal),
            "duplicate-property" => json.Replace("\"slot\":1", "\"slot\":1,\"slot\":1", StringComparison.Ordinal),
            "unknown-stat" => json.Replace("FixingDamage", "Unknown", StringComparison.Ordinal),
            "unavailable-slot" => json.Replace("\"slot\":1", "\"slot\":2", StringComparison.Ordinal),
            "unknown-field" => json.Replace("\"slot\":1", "\"profileId\":\"must-not-load\",\"slot\":1", StringComparison.Ordinal),
            "schema" => json.Replace("\"schemaVersion\":1", "\"schemaVersion\":2", StringComparison.Ordinal),
            "null-array" => "{\"schemaVersion\":1,\"favorites\":null}",
            "null-row" => "{\"schemaVersion\":1,\"favorites\":[null]}",
            "oversized" => new string(' ', 512 * 1024 + 1),
            _ => throw new ArgumentOutOfRangeException(nameof(variant))
        };
        File.WriteAllText(f.Path, json);
        var before = File.ReadAllBytes(f.Path);
        var service = new GenusInsightFavoriteService(f.Path);
        Assert.Empty(service.Snapshot.Favorites);
        Assert.False(service.CanSave); Assert.False(service.SaveFailed);
        Assert.Throws<InvalidDataException>(() => service.Toggle(First));
        Assert.Equal(before, File.ReadAllBytes(f.Path));
    }

    [Fact]
    public void FailedSavePreservesBothStateAndEventsAndSuccessfulRetryStillWorks()
    {
        using var f = new Folder();
        var fail = false;
        var service = new GenusInsightFavoriteService(f.Path, (path, value) =>
        {
            if (fail) throw new IOException("Synthetic preference write failure");
            JsonFile.Save(path, value);
        }, GenusInsightCatalog.Default);
        var changed = 0; service.Changed += () => changed++;
        service.Toggle(First);
        var accepted = service.Snapshot; var bytes = File.ReadAllBytes(f.Path);
        fail = true;
        Assert.Throws<IOException>(() => service.Toggle(OtherSlot));
        Assert.Same(accepted, service.Snapshot); Assert.Equal(bytes, File.ReadAllBytes(f.Path)); Assert.Equal(1, changed);
        Assert.True(service.CanSave); Assert.True(service.SaveFailed);
        fail = false; service.Toggle(OtherSlot);
        Assert.True(service.Snapshot.Contains(First)); Assert.True(service.Snapshot.Contains(OtherSlot)); Assert.Equal(2, changed);
        Assert.False(service.SaveFailed);
    }

    [Fact]
    public void StoredGlobalStatsApplyToEveryValidSlotPoolIncludingBothLastBoundFrontStats()
    {
        using var f = new Folder();
        var catalog = GenusInsightCatalog.Default;
        Assert.Equal(89, catalog.Stats.Count);
        foreach (var stat in catalog.Stats.Keys)
        {
            StoreGlobal(f.Path, stat);
            var stored = new GenusInsightFavoriteService(f.Path).Snapshot;
            Assert.Equal(stat, Assert.Single(stored.GlobalStats));
            var expected = catalog.Slots.Where(slot => slot.Options.Any(option => option.StatId == stat))
                .Select(slot => new GenusInsightFavoriteKey(slot.Genus, slot.Slot, stat)).ToImmutableHashSet();
            Assert.NotEmpty(expected);
            Assert.True(expected.SetEquals(stored.Favorites));
            Assert.Empty(stored.SlotOverrides);
        }
    }

    [Fact]
    public void AStoredGlobalStatCanBeClearedAndChosenAgainPerSlotAndStaysStored()
    {
        using var f = new Folder(); StoreGlobal(f.Path, "FixingDamage");
        var service = new GenusInsightFavoriteService(f.Path);
        Assert.True(service.Snapshot.Contains(First)); Assert.True(service.Snapshot.Contains(OtherSlot));
        service.Toggle(First);
        Assert.False(service.Snapshot.Contains(First)); Assert.True(service.Snapshot.Contains(OtherSlot));
        var reloaded = new GenusInsightFavoriteService(f.Path);
        Assert.False(reloaded.Snapshot.Contains(First)); Assert.True(reloaded.Snapshot.Contains(OtherSlot));
        Assert.Contains("FixingDamage", reloaded.Snapshot.GlobalStats);
        reloaded.Toggle(First);
        Assert.True(reloaded.Snapshot.Contains(First)); Assert.True(new GenusInsightFavoriteService(f.Path).Snapshot.Contains(First));
    }

    [Fact]
    public void LegacyFavoritesMigrateLosslesslyOnlyAfterSuccessfulSave()
    {
        using var f = new Folder();
        const string legacy = "{\"schemaVersion\":1,\"favorites\":[{\"genus\":\"special\",\"slot\":1,\"statId\":\"FixingDamage\"},{\"genus\":\"special\",\"slot\":5,\"statId\":\"FixingDamage\"}]}";
        File.WriteAllText(f.Path, legacy);
        var bytes = File.ReadAllBytes(f.Path); var fail = true;
        var service = new GenusInsightFavoriteService(f.Path, (path, value) =>
        {
            if (fail) throw new IOException("Synthetic migration write failure");
            JsonFile.Save(path, value);
        });
        var migrated = service.Snapshot; var changed = 0; service.Changed += () => changed++;
        Assert.True(service.CanSave); Assert.Empty(migrated.GlobalStats); Assert.Equal(2, migrated.SlotOverrides.Count);
        Assert.True(migrated.SlotOverrides[First]); Assert.True(migrated.SlotOverrides[OtherSlot]);
        Assert.Equal(bytes, File.ReadAllBytes(f.Path));
        var added = new GenusInsightFavoriteKey("special", 2, "Defense");
        Assert.Throws<IOException>(() => service.Toggle(added));
        Assert.Same(migrated, service.Snapshot); Assert.Equal(bytes, File.ReadAllBytes(f.Path)); Assert.Equal(0, changed);
        Assert.True(service.SaveFailed);
        fail = false; service.Toggle(added);
        Assert.Equal(1, changed); Assert.False(service.SaveFailed);
        using var document = JsonDocument.Parse(File.ReadAllBytes(f.Path));
        Assert.Equal(2, document.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(3, document.RootElement.GetProperty("slotOverrides").GetArrayLength());
        var reloaded = new GenusInsightFavoriteService(f.Path);
        Assert.True(reloaded.Snapshot.Contains(First)); Assert.True(reloaded.Snapshot.Contains(OtherSlot));
        Assert.True(reloaded.Snapshot.Contains(added)); Assert.Empty(reloaded.Snapshot.GlobalStats);
    }

    [Theory]
    [InlineData("duplicate-global")]
    [InlineData("unknown-global")]
    [InlineData("null-global")]
    [InlineData("duplicate-override")]
    [InlineData("duplicate-property")]
    [InlineData("missing-value")]
    [InlineData("unknown-field")]
    [InlineData("unavailable-slot")]
    [InlineData("null-overrides")]
    [InlineData("null-row")]
    [InlineData("future-schema")]
    public void InvalidSchemaTwoDataBlocksEveryWriteAndPreservesOriginalBytes(string variant)
    {
        using var f = new Folder();
        const string row = "{\"genus\":\"special\",\"slot\":1,\"statId\":\"FixingDamage\",\"isFavorite\":false}";
        var json = "{\"schemaVersion\":2,\"globalStats\":[\"FixingDamage\"],\"slotOverrides\":[" + row + "]}";
        json = variant switch
        {
            "duplicate-global" => json.Replace("[\"FixingDamage\"]", "[\"FixingDamage\",\"FixingDamage\"]", StringComparison.Ordinal),
            "unknown-global" => json.Replace("[\"FixingDamage\"]", "[\"Unknown\"]", StringComparison.Ordinal),
            "null-global" => json.Replace("[\"FixingDamage\"]", "null", StringComparison.Ordinal),
            "duplicate-override" => json.Replace(row, row + "," + row, StringComparison.Ordinal),
            "duplicate-property" => json.Replace("\"isFavorite\":false", "\"isFavorite\":false,\"isFavorite\":true", StringComparison.Ordinal),
            "missing-value" => json.Replace(",\"isFavorite\":false", "", StringComparison.Ordinal),
            "unknown-field" => json.Replace("\"isFavorite\":false", "\"isFavorite\":false,\"profileId\":\"must-not-load\"", StringComparison.Ordinal),
            "unavailable-slot" => json.Replace("\"slot\":1", "\"slot\":2", StringComparison.Ordinal),
            "null-overrides" => json.Replace("[" + row + "]", "null", StringComparison.Ordinal),
            "null-row" => json.Replace(row, "null", StringComparison.Ordinal),
            "future-schema" => json.Replace("\"schemaVersion\":2", "\"schemaVersion\":3", StringComparison.Ordinal),
            _ => throw new ArgumentOutOfRangeException(nameof(variant))
        };
        File.WriteAllText(f.Path, json); var bytes = File.ReadAllBytes(f.Path);
        var service = new GenusInsightFavoriteService(f.Path);
        Assert.False(service.CanSave); Assert.False(service.SaveFailed);
        Assert.Empty(service.Snapshot.Favorites); Assert.Empty(service.Snapshot.GlobalStats); Assert.Empty(service.Snapshot.SlotOverrides);
        Assert.Throws<InvalidDataException>(() => service.Toggle(First));
        Assert.Equal(bytes, File.ReadAllBytes(f.Path)); Assert.False(service.SaveFailed);
    }

    [Fact]
    public void ExistingSnapshotConstructionKeepsEffectiveFavoritesAndUsesEmptyInheritanceMetadata()
    {
        var snapshot = new GenusInsightFavoriteSnapshot(ImmutableHashSet.Create(First));
        Assert.True(snapshot.Contains(First)); Assert.Empty(snapshot.GlobalStats); Assert.Empty(snapshot.SlotOverrides);
    }

    [Fact]
    public void SuccessCallbacksCanReadTheServiceOutsideItsLock()
    {
        using var f = new Folder(); var service = new GenusInsightFavoriteService(f.Path);
        var unlocked = false;
        service.Changed += () => unlocked = Task.Run(() => service.Snapshot.Contains(First)).Wait(TimeSpan.FromSeconds(5));
        service.Toggle(First); Assert.True(unlocked);
    }

    /// <summary>The file of someone who chose a stat for every slot while that list still existed (until 2026-12-25).</summary>
    internal static void StoreGlobal(string path, string stat) =>
        File.WriteAllText(path, "{\"schemaVersion\":2,\"globalStats\":[\"" + stat + "\"],\"slotOverrides\":[]}");

    private sealed class Folder : IDisposable
    {
        internal string Root { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "soulcrest-genus-favorites-" + Guid.NewGuid().ToString("N"));
        internal string Path => System.IO.Path.Combine(Root, "preferences.json");
        internal Folder() => Directory.CreateDirectory(Root);
        public void Dispose() => Directory.Delete(Root, recursive: true);
    }
}
