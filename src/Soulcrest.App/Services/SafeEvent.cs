namespace Soulcrest.App.Services;

/// <summary>
/// Raises a <c>Changed</c> event from a capture or tracking thread. Every subscriber runs on its own: one that
/// throws (a save that fails because the file is locked) is logged to errors.log instead of ending the
/// thread that raised the event, and the other subscribers still run (review 2026-10-07).
/// </summary>
public static class SafeEvent
{
    /// <param name="stillValid">Asked before every subscriber; the first no keeps the value from the remaining ones.</param>
    /// <param name="logDetails">False when an exception text could quote the value and the value must not reach a log.</param>
    public static void Raise<T>(Action<T>? handler, T value, string source, Func<bool>? stillValid = null, bool logDetails = true)
    {
        if (handler is null) return;
        foreach (var subscriber in handler.GetInvocationList().Cast<Action<T>>())
        {
            if (stillValid?.Invoke() == false) return;
            try { subscriber(value); }
            catch (Exception e)
            {
                var where = $"{source} → {subscriber.Method.DeclaringType?.Name}.{subscriber.Method.Name}";
                if (logDetails) LogFile.Error(where, e);
                else LogFile.Append("errors.log", $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {where}: failed, details withheld{Environment.NewLine}");
            }
        }
    }

    public static void Raise(Action? handler, string source)
    {
        if (handler is null)
            return;
        foreach (var subscriber in handler.GetInvocationList().Cast<Action>())
        {
            try
            {
                subscriber();
            }
            catch (Exception e)
            {
                LogFile.Error($"{source} → {subscriber.Method.DeclaringType?.Name}.{subscriber.Method.Name}", e);
            }
        }
    }
}
