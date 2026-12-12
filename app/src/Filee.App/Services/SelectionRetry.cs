namespace Filee.App.Services;

/// <summary>Lets Explorer publish a just-changed selection without using files from another foreground window.</summary>
internal static class SelectionRetry
{
    internal static async Task<IReadOnlyList<string>> ReadAsync(Func<IReadOnlyList<string>> read,
        Func<nint> foreground, bool retry, Func<Task>? delay = null)
    {
        var original = foreground();
        var files = read();
        if (!retry || original == 0) return files;
        for (var attempt = 0; files.Count == 0 && attempt < 3; attempt++)
        {
            await (delay?.Invoke() ?? Task.Delay(60));
            if (foreground() != original) return [];
            files = read();
        }
        return files;
    }
}
