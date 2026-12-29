using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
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
        await using var f = new Fixture();
        f.Favorites!.ToggleGlobal(Key.StatId);
        var html = await f.Render();
        Assert.DoesNotContain("data-genus-global", html);
        var reads = f.Source.Reads;
        Assert.Contains("aria-pressed=\"true\"", Star(await f.Table()));

        await f.Change("ToggleGenusFavorite", Key);
        Assert.False(f.Favorites.Snapshot.Contains(Key));
        Assert.True(f.Favorites.Snapshot.Contains(Key with { Slot = 5 }));
        Assert.Contains("aria-pressed=\"false\"", Star(await f.Table()));

        await f.Change("ToggleGenusFavorite", Key);
        Assert.True(f.Favorites.Snapshot.Contains(Key));
        Assert.Equal(reads, f.Source.Reads);
        Assert.Equal("genus-insight", f.View!.Section);
    }

    [Fact]
    public async Task WorkspaceRefreshesForExternalFavoriteChangesEvenWithoutTheGenusStateService()
    {
        await using var f = new Fixture();
        await f.Render();
        Assert.Contains("aria-pressed=\"false\"", Star(await f.Table()));
        await Task.Run(() => f.Favorites!.Toggle(Key));
        Assert.Contains("aria-pressed=\"true\"", Star(await f.Table()));
    }

    [Fact]
    public async Task FailedSaveKeepsTheOldSelectionAndShowsTheProductionError()
    {
        await using var f = new Fixture(failSave: true);
        await f.Render();
        await f.Change("ToggleGenusFavorite", Key);
        var html = await f.Table();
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
        Assert.Contains("disabled", Star(await f.Table()));
        Assert.False(File.Exists(f.Path));
    }

    private static string Star(string html) => Button(html, "data-genus-favorite", Key.StatId);

    private static string Button(string html, string attribute, string value) => Regex.Match(html,
        "<button[^>]*" + attribute + "=\"" + Regex.Escape(value) + "\"[^>]*>").Value;

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _language = UiText.Language;
        private readonly OwnSkillStateService _skills;
        private readonly CharacterCombatStateService _character;
        private readonly ServiceProvider _services;
        private readonly HtmlRenderer _renderer;
        private HtmlRootComponent _root;
        private readonly string _folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "soulcrest-global-favorite-ui-" + Guid.NewGuid().ToString("N"));
        internal string Path => System.IO.Path.Combine(_folder, "favorites.json");
        internal GenusInsightFavoriteService? Favorites { get; }
        internal QuietSource Source { get; } = new();
        internal CapturedWorkspace? View { get; private set; }
        internal Fixture(bool includeFavorites = true, bool failSave = false)
        {
            Directory.CreateDirectory(_folder);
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
        internal Task<string> Render() => _renderer.Dispatcher.InvokeAsync(async () =>
        {
            _root = await _renderer.RenderComponentAsync<CapturedWorkspace>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(CombatScoreWorkspaceView.Section)] = "genus-insight",
                [nameof(CapturedWorkspace.Captured)] = (Action<CapturedWorkspace>)(view => View = view)
            }));
            return WebUtility.HtmlDecode(_root.ToHtmlString());
        });
        internal Task<string> Change<T>(string callback, T value) => _renderer.Dispatcher.InvokeAsync(async () =>
        {
            await View!.Change(callback, value);
            return WebUtility.HtmlDecode(_root.ToHtmlString());
        });
        /// <summary>The table opens only for a chosen slot, so this renders the tab with the values the workspace forwards.</summary>
        internal Task<string> Table() => _renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = View!.Forwarded();
            var root = await _renderer.RenderComponentAsync<SlotOneView>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                ["Favorites"] = parameters["GenusFavorites"], ["ToggleFavorite"] = parameters["ToggleGenusFavorite"],
                ["FavoriteError"] = parameters["GenusFavoriteError"]
            }));
            return WebUtility.HtmlDecode(root.ToHtmlString());
        });
        public async ValueTask DisposeAsync()
        {
            await _renderer.DisposeAsync(); await _services.DisposeAsync(); _character.Dispose(); _skills.Dispose();
            UiText.Language = _language; Directory.Delete(_folder, true);
        }
    }

    public sealed class SlotOneView : CombatGenusInsightView
    {
        protected override void OnInitialized() => typeof(CombatGenusInsightView)
            .GetField("_slot", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(this, (byte?)1);
    }

    public sealed class CapturedWorkspace : CombatScoreWorkspaceView
    {
        [Parameter] public Action<CapturedWorkspace>? Captured { get; set; }
        protected override void OnInitialized() { base.OnInitialized(); Captured?.Invoke(this); }
#pragma warning disable BL0006 // Exercise the actual callbacks forwarded to the production category component.
        // The tab content sits inside the cascading combat scores.
        private void Content(RenderTreeBuilder tree)
        {
            using var page = new RenderTreeBuilder();
            typeof(CombatScoreWorkspaceView).GetMethod("BuildRenderTree", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(this, [page]);
            var frames = page.GetFrames();
            var content = Enumerable.Range(0, frames.Count).Select(index => frames.Array[index]).Single(frame =>
                frame.FrameType == RenderTreeFrameType.Attribute && frame.AttributeName == "ChildContent" && frame.AttributeValue is RenderFragment);
            ((RenderFragment)content.AttributeValue)(tree);
        }
        internal async Task Change<T>(string name, T value)
        {
            using var tree = new RenderTreeBuilder();
            Content(tree);
            var frames = tree.GetFrames();
            var frame = Enumerable.Range(0, frames.Count).Select(index => frames.Array[index]).Single(frame =>
                frame.FrameType == RenderTreeFrameType.Attribute && frame.AttributeName == name);
            await Assert.IsType<EventCallback<T>>(frame.AttributeValue).InvokeAsync(value);
            StateHasChanged();
        }
        internal IReadOnlyDictionary<string, object?> Forwarded()
        {
            using var tree = new RenderTreeBuilder();
            Content(tree);
            var frames = tree.GetFrames();
            return Enumerable.Range(0, frames.Count).Select(index => frames.Array[index])
                .Where(frame => frame.FrameType == RenderTreeFrameType.Attribute && frame.AttributeName.Contains("GenusFavorite", StringComparison.Ordinal))
                .ToDictionary(frame => frame.AttributeName, frame => (object?)frame.AttributeValue);
        }
#pragma warning restore BL0006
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
