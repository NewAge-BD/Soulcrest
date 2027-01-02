using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Soulcrest.App.Services;

/// <summary>The usual price of one item on one server, which an expensive drop was never compared with.</summary>
internal sealed record AwaitedPrice(int Server, int Item);

/// <summary>
/// What the receipts of one finished session are worth. Without <see cref="Market"/> the session is deleted. If one of the
/// <see cref="Awaited"/> prices becomes known after all, the receipts are needed again.
/// </summary>
internal sealed record SettledReceipts(string SessionId, FileStamp Stamp, string Loot, int Receipts, int Unknown, AwaitedPrice[] Awaited, LootSessionMarketValue? Market)
{
    /// <summary>The part of a session its market values are calculated from.</summary>
    public static string LootOf(LootTrackerSession session)
    {
        var text = new StringBuilder(session.Character?.ProfileId);
        foreach (var row in session.Loot.IsDefault ? [] : session.Loot) text.Append('\n').Append((int)row.Kind).Append(' ').Append(row.Quantity).Append(' ').Append(row.Id);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }
}

/// <summary>
/// One file with the market values of all sessions whose receipts need not be read (user request 2027-01-02). Without
/// it a start reads and checks every receipt again, about 50 KB for each session. It is only a copy: changed receipts never
/// match it, and another build starts again from the receipts, because rules and item catalogs may differ.
/// </summary>
internal sealed class SettledReceiptsFile(string path)
{
    private const long MaximumBytes = 256L * 1024 * 1024;
    private static readonly string Build = typeof(SettledReceiptsFile).Module.ModuleVersionId.ToString("N");
    private sealed record Model(string Build, SettledReceipts[] Sessions);

    public IReadOnlyDictionary<string, SettledReceipts> Read()
    {
        try
        {
            SafeStorage.CheckFile(path);
            if (!File.Exists(path) || new FileInfo(path).Length > MaximumBytes) return new Dictionary<string, SettledReceipts>();
            var model = JsonSerializer.Deserialize<Model>(File.ReadAllBytes(path));
            if (model is not { Sessions: { } sessions } || model.Build != Build || sessions.Any(row => row is null or { Awaited: null } or { Market.Items: null }))
                return new Dictionary<string, SettledReceipts>();
            return sessions.ToDictionary(row => row.SessionId, StringComparer.Ordinal);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException
            or ArgumentException or NotSupportedException) { return new Dictionary<string, SettledReceipts>(); }
    }

    /// <summary>A failure costs only time at the next start.</summary>
    public void Write(IEnumerable<SettledReceipts> sessions)
    {
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new Model(Build, [.. sessions]));
            JsonFile.Retry(() => SafeStorage.Write(path, bytes));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException) { LogFile.Error("Marktwert-Übersicht", error); }
    }
}
