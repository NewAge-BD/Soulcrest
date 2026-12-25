using System.Text.Json;
using System.Text.Json.Serialization;
using Soulcrest.App.Network;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;

namespace Soulcrest.App.Components;

/// <summary>Own skill levels for the debug port, without any identity. Never serialize the character snapshot.</summary>
public static class CombatSkillObservationPresentation
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    public static CombatSkillObservationDto? Create(CharacterCombatSnapshot? snapshot)
    {
        if (snapshot?.IsFresh != true || string.IsNullOrWhiteSpace(snapshot.ProfileId)) return null;
        var current = snapshot is { SkillStatus: NetworkCombatSourceStatus.Complete, SkillsObservedAt: not null, Generation: > 0 };
        var stigma = StigmaCatalog.Default.Skills.Select(skill => skill.Id).ToHashSet();
        return new(snapshot.Generation, snapshot.Sequence, snapshot.SkillStatus, current, snapshot.SkillsObservedAt,
            current ? Array.AsReadOnly(snapshot.Skills.Values.OrderBy(skill => skill.SkillId)
                .Select(skill => new CombatObservedSkillDto(skill.SkillId, skill.TotalLevel, skill.OriginalLevel, stigma.Contains(skill.SkillId))).ToArray()) : null);
    }

    public static string Serialize(CombatSkillObservationDto observation) => JsonSerializer.Serialize(observation, JsonOptions);
}

public sealed record CombatSkillObservationDto(long Generation, long Sequence, NetworkCombatSourceStatus Status, bool IsFresh,
    DateTimeOffset? ObservedAt, IReadOnlyList<CombatObservedSkillDto>? Skills)
{
    public int Schema { get; init; } = 1;
}

public sealed record CombatObservedSkillDto(int Id, int Total, int Original, bool Stigma);
