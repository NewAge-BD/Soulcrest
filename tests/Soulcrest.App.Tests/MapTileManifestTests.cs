using System.Text.Json;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class MapTileManifestTests
{
    [Fact]
    public void ManifestReadsDynamicMapIdsAndBothOriginalAndLegacyGeometry()
    {
        var maps = MapTileManifest.ParseManifest(JsonSerializer.Serialize(new { maps = new object[]
        {
            new { id = "altgard", label = "Altgard", tiles = "altgard/tiles512/{z}_{x}_{y}.webp", size = 8192, refZoom = 5, tileSize = 512, minNativeZoom = 1, maxNativeZoom = 5 },
            new { id = "verteron", label = "Verteron", tiles = "verteron/tiles/{z}/{x}/{y}.png", size = 4096, refZoom = 4, maxNativeZoom = 4 },
            new { id = "abyss-reshanta-a", label = "Lower Reshanta", tiles = "abyss-reshanta-a/tiles512/{z}_{x}_{y}.webp", size = 4096, refZoom = 4, tileSize = 512, minNativeZoom = 1, maxNativeZoom = 4 },
        } }));
        Assert.Equal(3, maps.Count);
        Assert.Equal(8192, maps["altgard"].Size);
        Assert.Equal(5, maps["altgard"].RefZoom);
        Assert.Equal(256, maps["verteron"].TileSize);
        Assert.Equal(0, maps["verteron"].MinNativeZoom);
        Assert.Equal(512, maps["abyss-reshanta-a"].TileSize);
    }

    [Theory]
    [InlineData("https://remote.invalid/{z}_{x}_{y}.webp")]
    [InlineData("../outside/{z}_{x}_{y}.webp")]
    [InlineData("/root/{z}_{x}_{y}.webp")]
    [InlineData("map/{z}_{x}_{y}.svg")]
    [InlineData("map/{z}_{x}_{y}_{q}.webp")]
    [InlineData("map/{z}_{x}.webp")]
    [InlineData("map/{z}_{x}_{y}.webp?remote=1")]
    [InlineData("map\\{z}_{x}_{y}.webp")]
    public void UnsafeOrUnknownTileTemplatesAreRejectedBeforeAnyFileProbe(string template)
    {
        var row = new { id = "sample-map", tiles = template, size = 4096, refZoom = 4, maxNativeZoom = 4 };
        Assert.Empty(MapTileManifest.ParseManifest(JsonSerializer.Serialize(new { maps = new[] { row } })));
    }

    [Fact]
    public void ConflictingDuplicateMapIdsAreNotGuessed()
    {
        var row = new { id = "sample-map", label = "Sample map", tiles = "sample-map/{z}_{x}_{y}.webp", size = 4096, refZoom = 4, maxNativeZoom = 4 };
        Assert.Empty(MapTileManifest.ParseManifest(JsonSerializer.Serialize(new { maps = new[] { row, row } })));
        Assert.Empty(MapTileManifest.ParseManifest("{invalid"));
        Assert.Empty(MapTileManifest.ParseManifest("{\"maps\":{}}"));
        Assert.Empty(MapTileManifest.ParseManifest("[]"));
        Assert.Empty(MapTileManifest.ParseManifest("null"));
    }

    [Fact]
    public void ExplicitInvalidOptionalGeometryNeverSilentlyUsesLegacyDefaults()
    {
        var row = new { id = "sample-map", tiles = "sample-map/{z}_{x}_{y}.webp", size = 4096, refZoom = 4, maxNativeZoom = 4, tileSize = "invalid" };
        Assert.Empty(MapTileManifest.ParseManifest(JsonSerializer.Serialize(new { maps = new[] { row } })));
        Assert.Empty(MapTileManifest.Load(@"\\unavailable.invalid\mapdata"));
        Assert.False(MapTileManifest.TileExists(@"\\unavailable.invalid\mapdata", "map/1_0_0.webp"));
    }

    [Fact]
    public void FileProbesStayWithinTheSelectedLocalMapdataDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "soulcrest-route-map-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(directory, "sample-map"));
        try
        {
            File.WriteAllText(Path.Combine(directory, "sample-map", "1_0_0.webp"), "isolated placeholder; no actual image decoding");
            Assert.True(MapTileManifest.TileExists(directory, "sample-map/1_0_0.webp"));
            Assert.False(MapTileManifest.TileExists(directory, "../outside.webp"));
            Assert.False(MapTileManifest.TileExists(directory, "https://remote.invalid/file.webp"));
            Assert.False(MapTileManifest.TileExists(directory, "sample-map/missing.webp"));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
