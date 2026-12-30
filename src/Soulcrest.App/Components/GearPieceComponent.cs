using Microsoft.AspNetCore.Components;
using Soulcrest.App.Combat;
using Soulcrest.App.Services;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Components;

/// <summary>
/// A block of one worn piece. Its numbers are costly, and the page around it is drawn many times a second in combat, so it is only
/// drawn again when the piece, the scores or the language changed.
/// </summary>
public abstract class GearPieceComponent : MainWindowComponentBase
{
    private (CharacterEquipmentItem Item, CharacterStatScores? Scores, string Language, int Revision)? _shown;

    /// <summary>Null while the stat values are unknown or the plan is for another class.</summary>
    [CascadingParameter] public CharacterStatScores? Scores { get; set; }
    [Parameter, EditorRequired] public CharacterEquipmentItem Item { get; set; } = null!;

    /// <summary>Changes with everything the user opens or closes here.</summary>
    protected int Revision { get; set; }

    protected override bool ShouldRender()
    {
        if (_shown is { } shown && ReferenceEquals(shown.Scores, Scores) && shown.Item == Item && shown.Language == UiText.Language && shown.Revision == Revision) return false;
        if (!base.ShouldRender()) return false;
        _shown = (Item, Scores, UiText.Language, Revision);
        return true;
    }

    // The first render does not ask ShouldRender.
    protected override void OnAfterRender(bool firstRender) { if (firstRender) _shown ??= (Item, Scores, UiText.Language, Revision); }
}
