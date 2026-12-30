using System.Collections.Immutable;
using Soulcrest.App.Network;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Services;

public static partial class DiagnosticContributors
{
    internal static DiagnosticResult CraftingStockState(CraftingStockSnapshot snapshot, DateTimeOffset now)
    {
        ImmutableArray<NetworkStockScope> scopes = snapshot.Scopes.IsDefault ? [] : snapshot.Scopes;
        var status = snapshot.StorageError is not null ? DiagnosticStatus.Error
            : !snapshot.Available ? DiagnosticStatus.Waiting
            : snapshot.IsFresh && snapshot.IsComplete ? DiagnosticStatus.Healthy : DiagnosticStatus.Warning;
        return AnonymousState("crafting-stock", status, now,
            ("profileBound", snapshot.Available), ("fresh", snapshot.IsFresh), ("complete", snapshot.IsComplete),
            ("effectiveItemKinds", snapshot.EffectiveItems.Count), ("observedItemKinds", snapshot.ObservedItems.Count),
            ("observedMinimumItemKinds", snapshot.ObservedMinimumItems.Count), ("manualItemKinds", snapshot.ManualItems.Count),
            ("manualOverrideItemKinds", snapshot.EffectiveItems.Count(row => row.Value.Origin == StockOrigin.ManualOverride)),
            ("legacyManualItemKinds", snapshot.EffectiveItems.Count(row => row.Value.Origin == StockOrigin.LegacyManual)),
            ("freshItemKinds", snapshot.EffectiveItems.Count(row => row.Value.Freshness == StockFreshness.Fresh)),
            ("historicalItemKinds", snapshot.EffectiveItems.Count(row => row.Value.Freshness == StockFreshness.Historical)),
            ("scopeCount", scopes.Length), ("knownScopeCount", scopes.Count(scope => scope.Completeness is StockCompleteness.Partial or StockCompleteness.Complete)),
            ("completeScopeCount", scopes.Count(scope => scope.Completeness == StockCompleteness.Complete)),
            ("bagScopeKnown", scopes.Any(scope => scope.Scope == StockScope.Bag && scope.Completeness is StockCompleteness.Partial or StockCompleteness.Complete)),
            ("characterStorageScopeKnown", scopes.Any(scope => scope.Scope == StockScope.CharacterStorage && scope.Completeness is StockCompleteness.Partial or StockCompleteness.Complete)),
            ("serverStorageScopeKnown", scopes.Any(scope => scope.Scope == StockScope.ServerStorage && scope.Completeness is StockCompleteness.Partial or StockCompleteness.Complete)),
            ("storageError", snapshot.StorageError is not null));
    }

    private sealed class CraftingReader(IServiceProvider services, string featureId) : Reader(services, featureId)
    {
        public static readonly Area<CraftingReader> Features = new((services, id) => new(services, id))
        {
        };

        private DiagnosticResult Crafting()
        {
            var service = Existing<CraftingCalculatorService>();
            if (service is null) return Missing();
            var state = service.Snapshot;
            var proficiency = Existing<CraftingProficiencyStateService>();
            var source = proficiency?.Snapshot;
            var result = state.Result;
            var transfer = state.SelectedRecipeId is { } recipeId && service.Catalog.FindRecipe(recipeId) is { } recipe
                && Soulcrest.Core.Crafting.TransferCraftingRules.IsTransfer(service.Catalog, recipe);
            var dependencyMap = transfer ? null : CraftingDependencyMapProjection.Build(service.Catalog, state);
            var priceTradeability = service.NeededItems(state).Select(id => service.Catalog.FindItem(id)?.IsTradable).ToArray();
            var oldestPrice = state.BuyPrices.Values.Concat(state.SellPrices.Values)
                .Where(row => row.IsMarket)
                .Select(row => row.ObservedAt).Min();
            var priceAge = oldestPrice is { } pricedAt ? DateTimeOffset.UtcNow - pricedAt : (TimeSpan?)null;
            var status = state.IsError || proficiency?.StorageError is not null || state.ScenarioStorage.Error is not null ? DiagnosticStatus.Error
                : !service.Active || state.Busy || state.SelectedRecipeId is null || state.ObservedLevels.Count == 0 && state.SimulatedLevels.Count == 0
                    ? DiagnosticStatus.Waiting
                : state.PriceRefreshFailure is not null ? DiagnosticStatus.Warning
                : result?.Status == Soulcrest.Core.Crafting.CraftingPlanStatus.Complete && state.ProficiencyFresh
                    && priceAge is { } quoteAge && quoteAge >= TimeSpan.Zero && quoteAge <= ExchangeMarketCache.FetchTtl
                    && state.CalculatedAt is { } at && DateTimeOffset.UtcNow - at is { TotalSeconds: >= 0 and <= 60 } ? DiagnosticStatus.Healthy
                : DiagnosticStatus.Warning;
            // Planning may be healthy while the requested observed crafting progress still has no qualified source.
            if (FeatureId == "crafting-dependency-map" && status == DiagnosticStatus.Healthy) status = DiagnosticStatus.Warning;
            return Result(status, ("metadataBuild", service.Catalog.MetadataBuild), ("recipeCount", service.Catalog.Recipes.Length),
                ("qualifiedRecipeCount", service.Catalog.Recipes.Count(row => row.MechanicsQualified)),
                ("itemCount", service.Catalog.Items.Length), ("npcOfferCount", service.Catalog.NpcOffers.Length),
                ("profession", state.Profession), ("recipeSelected", state.SelectedRecipeId is not null),
                ("settingsFaction", string.IsNullOrWhiteSpace(state.Faction) ? null : CraftingCalculatorPresentation.Faction(state.Faction)),
                ("selectedRecipeFaction", state.SelectedRecipeId is { } factionRecipe && service.Catalog.FindRecipe(factionRecipe) is { } factionDefinition
                    ? CraftingCalculatorPresentation.Faction(factionDefinition.Faction) : null),
                ("factionCompatibleRootCount", service.Catalog.Recipes.Count(row => !service.Catalog.IsComboRecipe(row.Id)
                    && CraftingCalculatorPresentation.MatchesFaction(row.Faction, state.Faction))),
                ("calculationMode", transfer ? "transfer-costs-only" : "market-profit"),
                ("planPresentation", transfer ? "transfer-tree" : "dependency-map"),
                ("dependencyMapItems", dependencyMap?.Nodes.Length),
                ("dependencyMapEdges", dependencyMap?.Nodes.Sum(node => node.DependencyItemIds.Length)),
                ("dependencyMapTruncated", dependencyMap?.Truncated),
                ("dependencyQuantitiesKnown", dependencyMap?.QuantitiesKnown),
                ("stockCoverageSource", "manual-scenario"),
                ("stockCoveredItemKinds", dependencyMap?.Nodes.Count(node => node.IsComplete)),
                ("craftEventSourceAvailable", false), ("observedCraftLossSourceAvailable", false),
                ("transferEquipmentType", transfer ? state.Subcategory : null),
                ("transferRootCount", service.Catalog.Recipes.Count(row => !service.Catalog.IsComboRecipe(row.Id)
                    && Soulcrest.Core.Crafting.TransferCraftingRules.IsTransfer(service.Catalog, row))),
                ("transferGuaranteeSource", transfer ? Soulcrest.Core.Crafting.TransferCraftingRules.PolicyGuaranteeSource : null),
                ("ownedItemKinds", state.OwnedItems.Count),
                ("ownedEquipmentKinds", state.OwnedItems.Count(row => Soulcrest.Core.Crafting.TransferCraftingRules.IsEquipment(service.Catalog, row.Key))),
                ("targetMode", CraftingCalculatorPresentation.IsComboEquipmentTarget(service.Catalog, state.SelectedRecipeId) ? "exact-combo-output" : "starting-recipe-attempts"), ("targetAttempts", state.TargetAttempts),
                ("exactComboTarget", CraftingCalculatorPresentation.IsComboEquipmentTarget(service.Catalog, state.SelectedRecipeId)),
                ("referenceSimulation", !state.ReferenceLevels.IsEmpty), ("referenceProfessionCount", state.ReferenceLevels.Count),
                ("simulationSamples", state.SimulationSamples),
                ("requiredProfessionCount", state.RequiredProficiencyLevels.Count),
                ("scenarioStorageAvailable", state.ScenarioStorage.Available), ("scenarioStorageReadOnly", state.ScenarioStorage.IsReadOnly),
                ("scenarioStorageDirty", state.ScenarioStorage.IsDirty), ("scenarioStorageSavedAtUtc", state.ScenarioStorage.SavedAt),
                ("scenarioStorageError", state.ScenarioStorage.Error),
                ("proficiencySourceAvailable", source is not null), ("proficiencyFresh", state.ProficiencyFresh),
                ("usingSavedProficiency", state.UsingSavedProficiency), ("observedProfessionCount", state.ObservedLevels.Count),
                ("simulatedProfessionCount", state.SimulatedLevels.Count), ("proficiencyObservedAtUtc", state.ProficiencyObservedAt?.ToUniversalTime()),
                ("marketKnown", state.ServerName is not null), ("buyPriceCount", state.BuyPrices.Count),
                ("marketEligibleItemCount", priceTradeability.Count(tradable => tradable == true)),
                ("excludedNonTradableItemCount", priceTradeability.Count(tradable => tradable == false)),
                ("unknownTradeabilityItemCount", priceTradeability.Count(tradable => tradable is null)),
                ("salePriceCount", state.SellPrices.Count), ("busy", state.Busy),
                ("retainingResultDuringRefresh", state.Busy && state.Result is not null),
                ("averageFallbackPriceCount", state.BuyPrices.Values.Concat(state.SellPrices.Values)
                    .Where(row => row.Source == Soulcrest.Core.Crafting.CraftingPriceSource.ExchangeAverage).Select(row => row.ItemId).Distinct().Count()),
                ("priceRefreshFailureStage", state.PriceRefreshFailure?.Stage.ToString()),
                ("priceRefreshFailureKind", state.PriceRefreshFailure?.Kind.ToString()),
                ("priceRefreshHttpStatus", state.PriceRefreshFailure?.HttpStatus),
                ("priceRefreshRetryAtUtc", state.PriceRefreshFailure?.RetryAt?.ToUniversalTime()),
                ("calculationFailureStage", state.CalculationFailure?.Stage.ToString()),
                ("calculationFailureKind", state.CalculationFailure?.Kind.ToString()),
                ("requiredPriceCount", state.RequiredPriceCount), ("oldestPriceObservedAtUtc", oldestPrice?.ToUniversalTime()),
                ("oldestPriceAgeSeconds", priceAge?.TotalSeconds),
                ("active", service.Active), ("calculatedAtUtc", state.CalculatedAt?.ToUniversalTime()),
                ("calculationStatus", result?.Status.ToString()), ("calculationIssueCount", result?.Issues.Length),
                ("completedSimulationCount", result?.Samples), ("hasExpectedCost", result?.ExpectedCost is not null),
                ("hasP90Budget", result?.P90Cost is not null), ("hasProfit", result?.ExpectedProfit is not null),
                ("hasExactTargetOutput", result?.TargetOutput is not null),
                ("expectedOutputKinds", result?.Outputs.Length),
                ("expectedOutputQuantity", result?.Outputs.Sum(row => row.ExpectedQuantity)),
                ("hasExpectedNetRevenue", result?.ExpectedNetRevenue is not null));
        }

        private DiagnosticResult CraftingStock() => Existing<CraftingStockService>() is { } stock
            ? CraftingStockState(stock.Snapshot, DateTimeOffset.UtcNow) : Missing();
    }
}
