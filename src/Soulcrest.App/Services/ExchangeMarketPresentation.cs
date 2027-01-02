namespace Soulcrest.App.Services;

/// <summary>Labels of the public reference prices.</summary>
public static class ExchangeMarketPresentation
{
    public static string TradeabilityHint => UiText.T("Individuelle Bindung und Handelbarkeit sind nicht bestätigt; die Schätzung setzt Handelbarkeit voraus.");

    public static string Faction(string value) => value.ToLowerInvariant() switch
    {
        "elyos" => "Elyos",
        "asmodian" or "asmodians" => "Asmodian",
        _ => value,
    };
}
