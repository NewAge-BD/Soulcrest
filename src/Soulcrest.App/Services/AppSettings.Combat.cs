namespace Soulcrest.App.Services;

/// <summary>Character pages.</summary>
public sealed partial class AppSettings
{
    /// <summary>Wings tab without the purely cosmetic turquoise shop wings (user request 2026-12-27).</summary>
    public bool HideShopWings { get; set; }

    /// <summary>One of <c>CombatWingsPresentation.SortKeys</c>; anything else counts as sorting by grade.</summary>
    public string? WingSort { get; set; }

    /// <summary>User request 2026-10-22: remember node visibility independently of the master switch.</summary>
    public bool DaevanionNodeContentVisible { get; set; } = true;

    /// <summary>User request 2026-10-22: persistent independent stat highlights, replaced as a whole.</summary>
    public List<string> DaevanionHighlightedStatIds { get; set; } = [];
}
