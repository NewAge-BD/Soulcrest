using System.Drawing;
using System.Text.Json.Serialization;

namespace Soulcrest.App.Services;

/// <summary>Minimap place of one character in screen pixels. Without own anchor values the player stands in the middle.</summary>
public sealed record CharacterMinimap(int X, int Y, int Width, int Height, bool Manual = false, double? AnchorX = null, double? AnchorY = null)
{
    public static CharacterMinimap From(Rectangle area, bool manual) => new(area.X, area.Y, area.Width, area.Height, manual);
    [JsonIgnore] public Rectangle Area => new(X, Y, Width, Height);
}

internal readonly record struct MinimapOwner(string ProfileId, long? CharacterId, CharacterMinimap? Minimap);

/// <summary>Every character has an own HUD layout in the game (user request 2027-01-01), so its minimap place belongs to the profile.</summary>
public sealed partial class ExplorationService
{
    private string? _minimapCharacter;

    /// <summary>
    /// The character whose HUD is on screen: the last one seen entering the world, before that the active profile.
    /// Loading screens and looking at another profile do not change it.
    /// </summary>
    internal MinimapOwner CurrentMinimapOwner()
    {
        lock (_gate)
        {
            _minimapCharacter = _networkCharacter ?? _minimapCharacter;
            var character = _state.Characters.FirstOrDefault(c => c.Id == _minimapCharacter) ?? _state.Characters.Single(c => c.Id == _state.Active);
            return new(character.Id, character.NetworkCharacterId, character.Minimap is { Width: > 0, Height: > 0 } minimap ? minimap : null);
        }
    }

    /// <summary>Raises no event: exploration views do not depend on the minimap, <see cref="GameHudService"/> reports the change.</summary>
    internal void SaveMinimap(string profileId, CharacterMinimap? minimap)
    {
        lock (_gate)
        {
            if (_state.Characters.FirstOrDefault(c => c.Id == profileId) is not { } character || character.Minimap == minimap) return;
            character.Minimap = minimap;
            PersistNetwork();
        }
    }
}
