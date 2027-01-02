using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Soulcrest.App.Services;

/// <summary>
/// Strict stores reject every unknown field. A field that only some builds know must still not hide whole sessions: both
/// builds share one data folder, and sessions recorded with market values were unreadable without them (found 2027-01-01).
/// </summary>
internal static class JsonRetiredFields
{
    /// <summary>Reads past this one field where the type does not have it. Every other unknown field stays an error.</summary>
    internal static DefaultJsonTypeInfoResolver Tolerate<T>(string name) => new()
    {
        Modifiers =
        {
            type =>
            {
                if (type.Type != typeof(T) || type.Kind != JsonTypeInfoKind.Object || type.Properties.Any(property => property.Name == name)) return;
                var field = type.CreateJsonPropertyInfo(typeof(JsonElement), name);
                field.Set = static (_, _) => { }; // No getter: never written.
                type.Properties.Add(field);
            }
        }
    };
}
