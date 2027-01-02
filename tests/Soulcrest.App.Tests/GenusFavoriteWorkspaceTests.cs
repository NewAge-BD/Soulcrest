using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Soulcrest.App.Components;
using Soulcrest.App.Network;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class GenusFavoriteWorkspaceTests
{
    private static readonly GenusInsightFavoriteKey Key = new("cogni", 1, "FixingDamage");

    [Fact]
    public async Task StoredGlobalFavoritesStayStarredAndCanBeClearedPerSlotAfterTheGlobalListWasRemoved()
    {
        await using var f = new Fixture(storedGlobal: Key.StatId);
        var html = await f.Render();
        var reads = f.Source.Reads;
        Assert.Contains("aria-pressed=\"true\"", Star(html));

        html = await f.ClickStar();
        Assert.False(f.Favorites!.Snapshot.Contains(Key));
        Assert.True(f.Favorites.Snapshot.Contains(Key with { Slot = 5 }));
        Assert.Contains("aria-pressed=\"false\"", Star(html));

        html = await f.ClickStar();
        Assert.True(f.Favorites.Snapshot.Contains(Key));
        Assert.Contains("aria-pressed=\"true\"", Star(html));
        Assert.Equal(reads, f.Source.Reads);
        Assert.Contains("data-workspace-section=\"genus-insight\"", html);
    }

    [Fact]
    public async Task WorkspaceRefreshesForExternalFavoriteChangesEvenWithoutTheGenusStateService()
    {
        await using var f = new Fixture();
        Assert.Contains("aria-pressed=\"false\"", Star(await f.Render()));
        await Task.Run(() => f.Favorites!.Toggle(Key));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!Star(await f.Page!.Html()).Contains("aria-pressed=\"true\"")) await Task.Delay(20, timeout.Token);
    }

    [Fact]
    public async Task FailedSaveKeepsTheOldSelectionAndShowsTheProductionError()
    {
        await using var f = new Fixture(failSave: true);
        await f.Render();
        var html = await f.ClickStar();
        Assert.Empty(f.Favorites!.Snapshot.Favorites);
        Assert.Contains("aria-pressed=\"false\"", Star(html));
        Assert.Contains("role=\"alert\"", html);
        Assert.Contains(UiText.T("Favorit konnte nicht gespeichert werden. Bitte erneut versuchen."), html);
        Assert.DoesNotContain(f.Path, html);
    }

    [Fact]
    public async Task MissingFavoriteServiceDisablesTheStars()
    {
        await using var f = new Fixture(includeFavorites: false);
        await f.Render();
        Assert.True(await f.Page!.IsDisabled(StarButton));
        Assert.False(File.Exists(f.Path));
    }

    private const string StarButton = "[data-genus-favorite='FixingDamage']";
    private static string Star(string html) => Button(html, "data-genus-favorite", Key.StatId);

    private static string Button(string html, string attribute, string value) => Regex.Match(html,
        "<button[^>]*" + attribute + "=\"" + Regex.Escape(value) + "\"[^>]*>").Value;

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _language = UiText.Language;
        private readonly OwnSkillStateService _skills;
        private readonly CharacterCombatStateService _character;
        private readonly ServiceProvider _services;
        private readonly ViewRenderer _renderer;
        private readonly string _folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "soulcrest-global-favorite-ui-" + Guid.NewGuid().ToString("N"));
        internal string Path => System.IO.Path.Combine(_folder, "favorites.json");
        internal GenusInsightFavoriteService? Favorites { get; }
        internal QuietSource Source { get; } = new();
        internal RenderedView? Page { get; private set; }
        internal Fixture(bool includeFavorites = true, bool failSave = false, string? storedGlobal = null)
        {
            Directory.CreateDirectory(_folder);
            if (storedGlobal is not null) GenusInsightFavoriteServiceTests.StoreGlobal(Path, storedGlobal);
            UiText.Language = "en";
            _skills = new(Source, static _ => null);
            _character = new(Source, _skills, static _ => null);
            var services = new ServiceCollection().AddLogging().AddSingleton(_character);
            if (includeFavorites)
            {
                Favorites = new(Path, (path, value) =>
                {
                    if (failSave) throw new IOException("Synthetic private path must remain hidden.");
                    JsonFile.Save(path, value);
                });
                services.AddSingleton(Favorites);
            }
            _services = services.BuildServiceProvider();
            _renderer = new(_services, _services.GetRequiredService<ILoggerFactory>());
        }
        /// <summary>Opens the tab and the first slot, whose table has the stars.</summary>
        internal async Task<string> Render()
        {
            Page = await _renderer.RenderAsync<CombatScoreWorkspaceView>((nameof(CombatScoreWorkspaceView.Section), "genus-insight"));
            return await Page.Click("[data-genus-slot='1']");
        }
        internal Task<string> ClickStar() => Page!.Click(StarButton);
        public async ValueTask DisposeAsync()
        {
            await _renderer.CloseAsync(); await _services.DisposeAsync(); _character.Dispose(); _skills.Dispose();
            UiText.Language = _language; Directory.Delete(_folder, true);
        }
    }

    private sealed class QuietSource : INetworkCharacterCombatSource, INetworkSkillSource
    {
        internal int Reads;
        public bool Running => false;
        public NetworkCharacterCombatSnapshot CombatSnapshot { get { Interlocked.Increment(ref Reads); return NetworkCharacterCombatSnapshot.Empty; } }
        public NetworkSkillSnapshot SkillSnapshot { get { Interlocked.Increment(ref Reads); return NetworkSkillSnapshot.Empty; } }
        public event Action? Changed { add { } remove { } }
        public event Action? OwnCharacterChanged { add { } remove { } }
    }
}
