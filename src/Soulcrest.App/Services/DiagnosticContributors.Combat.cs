using Soulcrest.App.Combat;
using Soulcrest.App.Network;
using Soulcrest.Core.GenusInsight;

namespace Soulcrest.App.Services;

public static partial class DiagnosticContributors
{
    private sealed class CombatReader(IServiceProvider services, string featureId) : Reader(services, featureId)
    {
        public static readonly Area<CombatReader> Features = new((services, id) => new(services, id))
        {
            { "character", "Charakter", "Charakter- und Quellenbindung", reader => reader.Character(), "network" },
            { "combat-stat-overview", "Charakter", "Stat Overview", reader => reader.Combat(), "network" },
            { "combat-daevanion", "Charakter", "Daevanion Board und Planung", reader => reader.Daevanion(), "network" },
            { "combat-board-planner", "Charakter", "Daevanion Board Planner", reader => reader.BoardPlanner(), "combat-skill-planner" },
            { "combat-wings", "Charakter", "Wings", reader => reader.Combat(), "network" },
            { "combat-gear", "Charakter", "Gear", reader => reader.Combat(), "network" },
            { "combat-top-gear", "Charakter", "Top-100-Vorlage für Gear", reader => reader.TopGear(), "combat-gear", "combat-skill-planner" },
            { "combat-target-gear", "Charakter", "Ziel-Gear", reader => reader.TargetGear(), "combat-gear", "combat-skill-planner" },
            { "combat-pets", "Charakter", "Pet-Effekte", reader => reader.Combat(), "pets" },
            { "combat-genus-favorites", "Charakter", "Genus Insight: Favorit Stats", reader => GenusInsightFavoriteDiagnostics.Capture(reader.Existing<GenusInsightFavoriteService>(), DateTimeOffset.UtcNow), "system" },
            { "combat-genus-insight", "Charakter", "Genus Insight", reader => reader.Genus(), "network", "combat-genus-favorites" },
            { "combat-pantheon", "Charakter", "Pantheon", reader => reader.Pantheon(), "network" },
            { "combat-pantheon-planner", "Charakter", "Pantheon-Rechner", reader => reader.PantheonPlanner(), "combat-pantheon" },
            { "combat-achievements", "Charakter", "Achievements", reader => reader.Achievements(), "network" },
            { "combat-titles", "Charakter", "Titles", reader => reader.Combat(), "network" },
            { "combat-skill-planner", "Charakter", "Skill Planner", reader => reader.ArcanaPlan(), "system" },
            { "combat-arcana", "Charakter", "Arcana Calculator", reader => reader.ArcanaPlan(), "system" },
            { "combat-skills", "Charakter", "Skills", reader => reader.Skills(), "network" },
        };

        private DiagnosticResult ArcanaPlan() => Existing<ArcanaDraft>() is not { } draft ? Missing() : draft.Health is { } health
            ? Result(health.Valid ? DiagnosticStatus.Healthy : DiagnosticStatus.Warning,
                ("cards", health.Cards), ("skills", health.Skills), ("skillTexts", Soulcrest.Core.Combat.SkillInfoCatalog.Default.Described), ("goals", health.Goals), ("elapsedMs", health.ElapsedMs),
                ("manualClass", draft.Selection.Length > 0), ("automaticSkillSlots", draft.HasAutomaticSlots), ("panelOverlay", draft.PanelOverlayEnabled),
                ("liveGearMode", draft.UseLiveGear), ("comparesGear", draft.Comparing), ("comparisonCalculated", draft.LiveResult is not null), ("liveGearKnown", draft.LiveGear is not null), ("liveCalculated", draft.LiveSolution is not null), ("liveIncomplete", draft.LiveProblem is not null),
                ("liveGearSkills", draft.LiveGear?.Gear.Count), ("ownedArcanaCards", draft.LiveGear?.Cards.Count(c => !c.Unread)), ("unreadWornCards", draft.LiveGear?.Cards.Count(c => c.Unread)), ("allOwnedCardsKnown", draft.LiveGear?.AllCards), ("ownLiveTargets", draft.HasLiveInputs), ("freedLiveSlots", draft.LiveGear?.FreeSlots), ("remainingLiveCards", draft.LiveRemaining.Sum(c => c.Value.Length)), ("chosenLiveCards", Enum.GetValues<Soulcrest.Core.Combat.ArcanaCard>().Count(c => draft.LiveCard(c) is not null)), ("liveCardLevelsKnown", draft.LiveGear?.Cards.Count(c => c.Enchant is not null)), ("chosenLiveSets", Enum.GetValues<Soulcrest.Core.Combat.ArcanaCard>().Count(c => draft.LiveSet(c) is not null)), ("limitedLiveSkills", draft.LiveLimits.Count), ("plannedRerolls", draft.LiveSolution?.Rerolls.Values.Sum(p => p.Count)),
                ("panelStage", draft.PanelHealth?.Stage), ("panelReads", draft.PanelHealth?.Reads),
                ("panelRows", draft.PanelHealth?.Rows), ("panelLevelsRead", draft.PanelHealth?.Levels),
                ("panelMisses", draft.PanelHealth?.Misses), ("panelWidth", draft.PanelHealth?.Width),
                ("panelHeight", draft.PanelHealth?.Height),
                ("targetBuildShown", draft.ShowTargetBuild), ("wornSetsDetected", Enum.GetValues<Soulcrest.Core.Combat.ArcanaCard>().Count(card => draft.WornSet(card) != null)), ("arcanaSetsKnown", draft.OwnLoadouts?.Sets.Count), ("activeArcanaSet", draft.OwnLoadouts?.Active), ("shownArcanaSet", draft.ShownLoadout),
                ("heldSoulbinds", draft.Build.Held?.Values.Sum(h => h?.Count(id => id > 0) ?? 0) ?? 0), ("wornCards", draft.Match?.Cards), ("wornSkillsKept", draft.Match?.Kept), ("wornSkillsCompared", draft.Match?.Lines),
                ("ownPlan", draft.PresetProfile is not null), ("presets", draft.Presets.Count), ("enteredCooldowns", draft.Cooldowns.Count), ("ownCooldownReduction", draft.CooldownReduction is not null), ("stigmaSkills", Soulcrest.Core.Combat.StigmaCatalog.Default.Skills.Count),
                ("ownStigmaLevels", draft.OwnStigma?.Count), ("ownStigmaShards", draft.OwnStigmaShards), ("stigmaTargets", draft.StigmaTargets.Count), ("stigmaShards", draft.StigmaShards), ("presetChanged", draft.PresetChanged))
            : Result(DiagnosticStatus.Waiting, ("calculated", false));

        private DiagnosticResult Character()
        {
            if (Existing<CharacterCombatStateService>() is not { } character) return Missing();
            var snapshot = character.Snapshot;
            return Result(snapshot.IsFresh ? DiagnosticStatus.Healthy : DiagnosticStatus.Waiting,
                ("fresh", snapshot.IsFresh), ("profileBound", snapshot.ProfileId is not null),
                ("classKnown", snapshot.ClassId is not null), ("levelKnown", snapshot.CharacterLevel is not null),
                ("combatScoreKnown", snapshot.CurrentCombatScore is not null), ("missingRequirements", snapshot.MissingRequirements.Count),
                ("observedAtUtc", snapshot.ObservedAt?.ToUniversalTime()));
        }

        /// <summary>The collection tabs show a combat score only with a complete live or saved value list.</summary>
        private static bool ScoreAvailable(CharacterCombatStateService character) => character.StatOverview.Snapshot.NativeStats is
            { Value.Count: > 0, Status: Soulcrest.App.Network.NetworkCombatSourceStatus.Complete or Soulcrest.App.Network.NetworkCombatSourceStatus.Stale };

        private static int ValuesWithNamedOrigin(CharacterCombatSnapshot snapshot)
        {
            var rows = snapshot.DisplayStats.Rows.ToDictionary(row => row.Id, StringComparer.Ordinal);
            var sources = CharacterStatSources.Create(snapshot, GearHistory.Current(snapshot) ? GearHistory.Equipped(snapshot) : [], null, null, GenusInsightSnapshot.Empty);
            return rows.Values.Count(row => Soulcrest.Core.Combat.CharacterStatBreakdown.Create(row, rows, Soulcrest.Core.Combat.CombatEffectCatalog.Default, sources.For) is { } parts
                && parts.Increases.Concat(parts.Flat.SelectMany(part => part.Origins)).Any(part => part.Kind is not null || part.AttributeId is not null));
        }

        private DiagnosticResult Combat()
        {
            if (Existing<CharacterCombatStateService>() is not { } character) return Missing();
            var snapshot = character.Snapshot;
            return FeatureId switch
            {
                "combat-stat-overview" => Domain(snapshot.NativeStats, ("nativeStatCount", snapshot.NativeStats.Value?.Count),
                    // Only sources of this snapshot: Pets, Pantheon and Genus Insight have their own diagnosis.
                    ("valuesWithNamedOrigin", ValuesWithNamedOrigin(snapshot)),
                    ("sourceKindsWithTab", Enum.GetValues<Soulcrest.Core.Combat.CharacterStatSourceKind>().Count(kind => CombatWorkspaceCatalog.SectionOf(kind) is not null)),
                    ("displayRuleCount", Soulcrest.Core.Combat.CharacterDisplayStatProjection.Rules.Count),
                    ("tableInferredRuleCount", Soulcrest.Core.Combat.CharacterDisplayStatProjection.Rules.Count(rule =>
                        rule.Qualification == Soulcrest.Core.Combat.CharacterDisplayStatQualification.TableInferred)),
                    ("tableInferredValues", snapshot.DisplayStats.Rows.Count(row => row.Value is not null
                        && row.Status == Soulcrest.Core.Combat.CombatKnowledgeStatus.Complete
                        && row.Qualification == Soulcrest.Core.Combat.CharacterDisplayStatQualification.TableInferred)),
                    ("omittedZeroValues", snapshot.DisplayStats.Rows.Count(row => row.Value is not null
                        && row.Inputs.Any(input => input.IsOmittedZero))),
                    ("combatScoreInputs", snapshot.NativeStats.Value?.Keys.Count(key => Soulcrest.Core.Combat.CombatScoreFormula.Default.NameOf(key) is not null)),
                    ("attributeValues", snapshot.DisplayStats.Rows.Count(row => row.Value is not null && CharacterStatScores.CurveOf(row.Id) is not null)),
                    ("arcanaCardsObserved", snapshot.Equipment.Value?.Items.Count(item => item.Detail.EquipSlot >= CharacterStatSources.FirstArcanaSlot)),
                    ("wornWeaponRated", snapshot.Equipment.Value?.Items.FirstOrDefault(item => item.Detail.EquipSlot == 1) is { } weapon ? Soulcrest.Core.Combat.WeaponScoreBonus.Of(weapon.ItemId) is not (null or 0) : null),
                    ("pantheonEffectsKnown", Existing<PantheonStateService>()?.Snapshot.AreEffectsKnown),
                    ("savedStatProfiles", Existing<ExplorationService>()?.SavedStatProfiles),
                    ("savedStatSourceProfiles", Existing<ExplorationService>()?.SavedSourceProfiles),
                    ("savedStatStorageError", Existing<ExplorationService>()?.StatStorageError),
                    ("hpMaximumKnown", snapshot.HpMaximum.Value is not null), ("mpMaximumKnown", snapshot.MpMaximum.Value is not null),
                    ("evaluationAvailable", snapshot.Breakdown is not null), ("missingRequirements", snapshot.MissingRequirements.Count)),
                "combat-wings" => Domain(snapshot.WingOwnership, ("ownedWings", snapshot.WingOwnership.Value?.Wings.Count),
                    ("catalogueWings", CombatWingDisplayCatalog.Default.Count),
                    ("combatScoreAvailable", ScoreAvailable(character)),
                    ("ownedWingsMissingInCatalogue", snapshot.WingOwnership.Value?.Wings.Keys.Count(id => CombatWingDisplayCatalog.Default.Find(id) is null)),
                    ("equipmentStatus", EnumValue(snapshot.EquippedWing.Status)), ("equipmentFresh", snapshot.EquippedWing.IsFresh),
                    ("shopWingsHidden", Settings?.HideShopWings),
                    ("wingSort", CombatWingsPresentation.SortKey(Settings?.WingSort)),
                    ("wingsWithOrigin", CombatWingOriginCatalog.Default.Wings.Values.Count(wing => wing.Routes.Count > 0)),
                    ("priceStatus", Existing<CombatWingPriceService>()?.Snapshot.Status.ToString()),
                    ("pricedMaterials", Existing<CombatWingPriceService>()?.Snapshot.Quotes.Count),
                    ("priceMaterials", CombatWingPriceService.MarketItems.Length)),
                "combat-gear" => Domain(snapshot.Equipment, ("equipmentItems", snapshot.Equipment.Value?.Items.Length),
                    ("combatScoreAvailable", ScoreAvailable(character)),
                    ("piecesWithoutBaseValues", snapshot.Equipment.Value?.Items.Count(item => item.Detail.EquipSlot is > 0 and < 41 && Soulcrest.Core.Combat.GearStats.Default.Fixed(item) is null)),
                    ("piecesWithoutRollRanges", snapshot.Equipment.Value?.Items.Count(item => item.Detail.EquipSlot is > 0 and < 41 && Soulcrest.Core.Combat.GearStats.Default.Rolls(item.ItemId) is null)),
                    ("piecesWithoutEnhancementLevels", snapshot.Equipment.Value?.Items.Count(item => item.Detail.EquipSlot is > 0 and < 41 && Soulcrest.Core.Combat.GearStats.Default.Steps(item.ItemId) is null)),
                    ("manaStonesWithoutValue", snapshot.Equipment.Value?.Items.Where(item => item.Detail.EquipSlot is > 0 and < 41).SelectMany(item => item.Detail.Magicstones).Count(stone => stone.ItemId != 0 && GearPresentation.StoneValue(stone)[0] == '◆')),
                    ("plannedPieces", Existing<ArcanaDraft>()?.Build.Gear.Count),
                    ("plannedTargets", Existing<ArcanaDraft>()?.Build.Gear.Values.Sum(gear => gear.All.Count(line => line != "-"))),
                    ("philosopherSlotsActivated", Existing<ArcanaDraft>()?.Build.Gear.Values.Count(gear => gear.Philosopher is not (null or "-"))),
                    ("wornPhilosopherRolls", snapshot.Equipment.Value?.Items.Count(GearPresentation.HasPhilosopher)),
                    ("unidentifiedItems", snapshot.Equipment.Value is { } worn
                        ? GearPresentation.UnidentifiedItems(worn.Items) : null),
                    ("unknownRollStats", snapshot.Equipment.Value is { } equipment
                        ? GearPresentation.UnknownStats(equipment.Items.Select(item => item.Detail)) : null),
                    ("soulbindOverlay", Existing<ArcanaDraft>()?.SoulbindOverlayEnabled), ("soulbindStage", Existing<ArcanaDraft>()?.SoulbindHealth?.Stage),
                    ("soulbindShown", Existing<ArcanaDraft>()?.SoulbindHealth?.Reads), ("soulbindMisses", Existing<ArcanaDraft>()?.SoulbindHealth?.Misses),
                    ("soulbindRows", Existing<ArcanaDraft>()?.SoulbindHealth?.Rows), ("soulbindWidth", Existing<ArcanaDraft>()?.SoulbindHealth?.Width),
                    ("soulbindHeight", Existing<ArcanaDraft>()?.SoulbindHealth?.Height), ("soulbindTargetGear", Existing<ArcanaDraft>()?.SoulbindHealth?.TargetGear),
                    ("abnormalStatus", EnumValue(snapshot.Abnormals.Status)), ("abnormalsFresh", snapshot.Abnormals.IsFresh)),
                "combat-pets" => Domain(snapshot.Pets, ("combatScoreAvailable", ScoreAvailable(character)), ("collectionAvailable", Existing<ProgressService>() is not null)),
                "combat-titles" => Domain(snapshot.Titles, ("ownedTitles", snapshot.TitleOwnership.Value?.Count),
                    ("catalogueTitles", CombatTitleDisplayCatalog.Default.Count),
                    ("combatScoreAvailable", ScoreAvailable(character)),
                    ("ownedTitlesMissingInCatalogue", snapshot.TitleOwnership.Value?.Count(id => CombatTitleDisplayCatalog.Default.Find(id) is null)),
                    ("ownershipStatus", EnumValue(snapshot.TitleOwnership.Status)), ("equippedCategories", snapshot.Titles.Value?.EquippedByCategory.Count)),
                _ => throw new InvalidOperationException("Unexpected combat feature.")
            };
        }

        private DiagnosticResult Skills()
        {
            if (Existing<OwnSkillStateService>() is not { } source) return Missing();
            var snapshot = source.Snapshot;
            return Result(!snapshot.IsKnown ? DiagnosticStatus.Waiting : snapshot.IsFresh ? DiagnosticStatus.Healthy : DiagnosticStatus.Warning,
                ("known", snapshot.IsKnown), ("fresh", snapshot.IsFresh), ("skillCount", snapshot.Skills.Count),
                ("ownProfileBound", snapshot.ProfileId is not null), ("observedAtUtc", snapshot.ObservedAt?.ToUniversalTime()));
        }

        private DiagnosticResult TargetGear()
        {
            if (Existing<ArcanaDraft>() is not { } draft) return Missing();
            if (draft.ClassId.Length == 0) return Result(DiagnosticStatus.Waiting);
            var chosen = draft.Build.Gear.Where(gear => gear.Value.Level is not null).ToArray();
            var unknown = chosen.Count(gear => GearExchange.Target(draft.ClassId, gear.Key, gear.Value, null) is null);
            return Result(unknown == 0 ? DiagnosticStatus.Healthy : DiagnosticStatus.Warning, ("targetPieces", chosen.Length), ("targetAccessories", draft.AccessoryGoals), ("targetsWithoutValues", unknown),
                ("targetsWithStars", chosen.Count(gear => GearExchange.Target(draft.ClassId, gear.Key, gear.Value, null) is { } item && item.Detail.EnchantLevel > Soulcrest.Core.Combat.GearStats.Default.Steps(item.ItemId)!.Value.Enchant)),
                ("liveGear", draft.UseLiveGear), ("checking", draft.Checking), ("problem", draft.Problem is not null));
        }

        private DiagnosticResult TopGear()
        {
            if (Existing<ArcanaDraft>() is not { } draft) return Missing();
            // No class was opened yet, so there is no plan to read either.
            if (draft.ClassId.Length == 0) return Result(DiagnosticStatus.Waiting, ("classes", Soulcrest.Core.Combat.TopGearCatalog.Default.Classes.Count));
            var top = draft.TopGear;
            var pieces = Soulcrest.Core.Combat.SkillGear.Active.Concat(Soulcrest.Core.Combat.SkillGear.Passive).ToArray();
            int offered = pieces.Count(piece => Soulcrest.Core.Combat.TopGearCatalog.Default.Worn(draft.ClassId, piece).Count > 0);
            return Result(top is not null && offered == pieces.Length ? DiagnosticStatus.Healthy : DiagnosticStatus.Warning,
                ("classes", Soulcrest.Core.Combat.TopGearCatalog.Default.Classes.Count), ("available", top is not null),
                ("players", top?.Players), ("read", top?.Read.ToString("yyyy-MM-dd", global::System.Globalization.CultureInfo.InvariantCulture)),
                ("piecesWithItems", offered), ("plannedPieces", draft.Build.Gear.Count), ("applied", draft.TopGearApplied),
                ("checking", draft.Checking), ("problem", draft.Problem is not null));
        }

        private DiagnosticResult BoardPlanner()
        {
            if (Existing<DaevanionBoardPlanner>() is not { } planner) return Missing();
            var states = DaevanionBoardPlanner.GroupIds.Select(planner.State).ToArray();
            // Routes only exist while somebody uses the planner; a diagnosis never starts one.
            bool calculated = states.Any(s => s.Plan is not null);
            return Result(planner.StorageError || states.Any(s => s.Failed) ? DiagnosticStatus.Warning
                    : !calculated || states.Any(s => s.Busy) ? DiagnosticStatus.Waiting : DiagnosticStatus.Healthy,
                [("storageError", planner.StorageError), ("liveBoardShown", planner.Live), ("ownLiveBoard", planner.HasLiveBoard), ("liveGearMissing", planner.GearMissing), ("waitingLiveRoutes", planner.WaitingLiveRoutes), ("distributionTargets", Existing<DaevanionDistributionService>()?.Targets),
                 ("distributionStorageError", Existing<DaevanionDistributionService>()?.StorageError),
                 ("nodeScoresMeasured", Existing<DaevanionNodeScoreService>()?.Measured), ("nodeScoresStorageError", Existing<DaevanionNodeScoreService>()?.StorageError),
                 ("ownBoardsFresh", Existing<CharacterCombatStateService>()?.Snapshot.ActivatedBoards.IsFresh), ("ownBoardsSource", Existing<CharacterCombatStateService>()?.Snapshot.ActivatedBoards.Source),
                 ("rememberedBoardCharacters", Existing<DaevanionBoardMemory>()?.Characters), ("boardMemoryStorageError", Existing<DaevanionBoardMemory>()?.StorageError), ("overlayVisible", planner.OverlayVisible), ("guideVisible", planner.GuideVisible), ("statTargets", planner.Targets), ("skillNodeTargets", planner.SkillTargets), ("manualRoutes", planner.ManualRoutes),
                 .. states.Where(s => s.Group.Id.Length > 0).SelectMany(s => new (string, object?)[]
                 {
                     (s.Group.Id + "Boards", s.Group.Boards.Count), (s.Group.Id + "PointsKnown", s.Points.HasValue),
                     (s.Group.Id + "Cost", s.Plan?.Cost), (s.Group.Id + "MissingPoints", s.Missing),
                     (s.Group.Id + "SkillsReached", s.Plan?.SkillsReached), (s.Group.Id + "Maxima", s.Maxima.Count),
                     (s.Group.Id + "Busy", s.Busy), (s.Group.Id + "Failed", s.Failed)
                 })]);
        }

        private DiagnosticResult Daevanion()
        {
            if (Existing<CharacterCombatStateService>()?.Snapshot is not { } snapshot) return Missing();
            return Result(DomainStatus(snapshot.ActivatedBoards), ("boardSourceStatus", EnumValue(snapshot.ActivatedBoards.Status)),
                ("knownBoards", snapshot.ActivatedBoards.Value?.Boards.Count), ("pointPools", snapshot.PointPools.Count),
                ("boardObservationAvailable", Existing<DaevanionService>()?.Snapshot is not null));
        }

        private DiagnosticResult Genus()
        {
            if (Existing<CharacterCombatStateService>() is not { } source) return Missing();
            // The presentation service's Snapshot evaluates and changes preset authority. Diagnose
            // the immutable producer and menu observations without entering that state machine.
            var ownCharacter = source.Snapshot;
            var shared = Existing<INetworkGenusInsightSource>()?.GenusInsightSnapshot;
            var character = GenusInsightStateService.ForGenusSource(ownCharacter, shared);
            var menu = Existing<GenusMenuObservationService>()?.Snapshot;
            if (character.Pets.Value is { } pets && menu?.ViewedPreset is { } viewed)
                character = character with { Pets = character.Pets with { Value = pets with { SelectedGenusPanel = viewed } } };
            var snapshot = GenusInsightProjection.Create(character);
            if (!snapshot.IsCurrent && source.SavedGenusInsight is { } saved) snapshot = GenusInsightProjection.CreateSaved(saved);
            return Result(snapshot.IsCurrent ? DomainStatus(character.Pets) : snapshot.IsHistorical ? DiagnosticStatus.Warning : DiagnosticStatus.Waiting,
                ("current", snapshot.IsCurrent), ("historical", snapshot.IsHistorical), ("boards", snapshot.Boards.Count),
                ("slots", snapshot.Boards.Sum(board => board.Slots.Count)), ("appliedEffects", snapshot.AppliedEffects.Count),
                ("catalogStats", GenusInsightCatalog.Default.Stats.Count),
                ("boundCatalogStats", GenusInsightNativeBindings.Stats.Count),
                ("unboundCatalogStats", GenusInsightCatalog.Default.Stats.Count - GenusInsightNativeBindings.Stats.Count),
                ("rangeQualifiedRolls", snapshot.Boards.Sum(board => board.Slots.Count(slot => slot.RollFraction is not null))),
                ("effectsStatus", EnumValue(snapshot.AppliedEffectsStatus)), ("menuVisible", menu?.MenuVisible),
                ("observedPresetKnown", snapshot.Preset is not null), ("viewedPresetKnown", menu?.ViewedPreset is not null),
                ("presentationServiceAvailable", Existing<GenusInsightStateService>() is not null),
                ("combatPetSourceStatus", EnumValue(ownCharacter.Pets.Status)),
                ("sharedSourceAvailable", shared is not null), ("sharedSourceFresh", shared?.Domain.IsFresh),
                ("sharedSourceStatus", shared is null ? null : EnumValue(shared.Domain.Status)),
                ("observedAtUtc", snapshot.ObservedAt?.ToUniversalTime()));
        }

        private DiagnosticResult Achievements()
        {
            if (Existing<AchievementStateService>() is not { } source) return Missing();
            var snapshot = source.CurrentOwnSnapshot;
            var tracker = Existing<AchievementTrackerService>()?.Snapshot;
            var ingress = Existing<NetworkLootService>()?.AchievementDiagnostics;
            return Result(snapshot.State.Issues.Length > 0 || snapshot.State.HistoryGap ? DiagnosticStatus.Warning
                : snapshot.IsLive ? DiagnosticStatus.Healthy : snapshot.IsHistorical ? DiagnosticStatus.Warning : DiagnosticStatus.Waiting,
                ("live", snapshot.IsLive), ("historical", snapshot.IsHistorical), ("hasProgressEvidence", snapshot.HasProgressEvidence),
                ("observedFamilies", snapshot.State.ObservedFamilyIds.Count),
                ("contradictoryFamilies", snapshot.State.Progress.Families.Values.Count(family => family.Status == Soulcrest.Core.Combat.CombatKnowledgeStatus.Conflict)),
                ("foreignHistoryFacts", snapshot.State.ForeignMilestones),
                ("catalogueFamilies", CombatAchievementDisplayCatalog.Default.Achievements.Count),
                ("observedFamiliesMissingInCatalogue", snapshot.State.ObservedFamilyIds.Count(id => CombatAchievementDisplayCatalog.Default.Find(id) is null)), ("observedCounters", snapshot.State.ObservedValues.Count),
                ("historyGap", snapshot.State.HistoryGap), ("saving", snapshot.State.Saving), ("issues", snapshot.State.Issues.Length),
                ("checkpointWrites", source.StorageActivity.Writes), ("fullHistoryReads", source.StorageActivity.FullReads),
                ("trackerRows", tracker?.Rows.Length), ("trackerLive", tracker?.IsLive),
                ("sourceStatus", ingress is null ? null : EnumValue(ingress.SourceStatus)),
                ("receivedLists", ingress?.Lists5683Framed), ("receivedUpdates", ingress?.Updates5684Framed), ("receivedRewards", ingress?.Rewards5686Framed),
                ("acceptedBaselines", ingress?.AcceptedBaselines), ("acceptedUpdates", ingress?.AcceptedUpdates), ("acceptedRewards", ingress?.AcceptedRewards),
                ("queueOverflows", ingress?.QueueOverflows), ("subscriberFailures", ingress?.SubscriberFailures),
                ("observedAtUtc", snapshot.State.ObservedAt?.ToUniversalTime()));
        }

        private DiagnosticResult PantheonPlanner()
        {
            if (Existing<PantheonPlanService>() is not { } planner) return Missing();
            // The plan only exists after somebody opened the calculator; a diagnosis never starts one.
            var health = planner.Health;
            return Result(planner.StorageError || planner.Failed || health?.Reachable == false ? DiagnosticStatus.Warning
                    : health is null ? DiagnosticStatus.Waiting : DiagnosticStatus.Healthy,
                ("storageError", planner.StorageError), ("solverFailed", planner.Failed), ("goalsReachable", health?.Reachable), ("goals", health?.Goals),
                ("availableDecorations", health?.Pool), ("chosenDecorations", health?.Chosen), ("ownedOnly", health?.OwnedOnly),
                ("elapsedMs", health?.ElapsedMs), ("combatScoreAvailable", Existing<CharacterCombatStateService>() is { } character ? ScoreAvailable(character) : null));
        }

        /// <summary>Values behind the ten God Stats whose gain the Pantheon tab can only name as a percentage.</summary>
        private static int GodStatEffectsWithoutAmount(CharacterCombatStateService character)
        {
            var (snapshot, saved) = character.StatOverview;
            var rows = CharacterAttributeEffects.Rows(snapshot, saved);
            return Soulcrest.Core.Pantheon.PantheonPlanner.Stats.Sum(stat => CharacterAttributeEffects.Between(rows, stat, stat, 0, 1).Count(effect => effect.Amount is null));
        }

        private DiagnosticResult Pantheon()
        {
            // PantheonStateService.Snapshot calls Refresh and may persist profiles. Read the producer only.
            if (Existing<NetworkLootService>() is not { } source) return Missing();
            var snapshot = source.PantheonSnapshot;
            // One placed decoration without catalogue facts hides the effects and the combat score of all places.
            var missing = snapshot.Decorations.Value?.Decorations.Where(pair => Soulcrest.Core.Pantheon.PantheonCatalog.Default.Find(pair.Key) is null)
                .OrderBy(pair => pair.Key).ToArray();
            var result = Domain(snapshot.Decorations, ("sourceRunning", source.Running),
                ("ownBound", snapshot.Character is not null), ("decorations", snapshot.Decorations.Value?.Decorations.Count),
                ("catalogueDecorations", Soulcrest.Core.Pantheon.PantheonCatalog.Default.Items.Count),
                ("ownedDecorationsMissingInCatalogue", missing?.Length), ("placedDecorationsMissingInCatalogue", missing?.Count(pair => pair.Value != 0)),
                ("missingDecorationIds", missing is null ? null : string.Join(',', missing.Take(20).Select(pair => pair.Key))),
                ("combatScoreAvailable", Existing<CharacterCombatStateService>() is { } character ? ScoreAvailable(character) : null),
                ("godStatEffectsWithoutAmount", Existing<CharacterCombatStateService>() is { } values ? GodStatEffectsWithoutAmount(values) : null),
                ("presentationServiceAvailable", Existing<PantheonStateService>() is not null));
            return result.Status == DiagnosticStatus.Healthy && missing is { Length: > 0 }
                ? Result(DiagnosticStatus.Warning, [.. result.Facts.Select(fact => (fact.Key, fact.Value))]) : result;
        }
    }
}
