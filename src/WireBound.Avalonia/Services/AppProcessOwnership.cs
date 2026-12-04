namespace WireBound.Avalonia.Services;

internal static class AppProcessOwnership
{
    public static string? GetOwnerExecutable(string helperPath)
    {
        if (!Path.IsPathFullyQualified(helperPath)) return null;

        // Steam's bundled CEF helper has a fixed location relative to its client.
        // Callers match the resulting path against the exact client executable.
        return OperatingSystem.IsWindows()
            ? SteamOwner(helperPath, @"\bin\cef\cef.win64\steamwebhelper.exe", @"\steam.exe", StringComparison.OrdinalIgnoreCase)
            : SteamOwner(helperPath, "/ubuntu12_64/steamwebhelper", "/ubuntu12_32/steam", StringComparison.Ordinal);
    }

    private static string? SteamOwner(string path, string helperSuffix, string clientSuffix, StringComparison comparison) =>
        path.EndsWith(helperSuffix, comparison) ? path[..^helperSuffix.Length] + clientSuffix : null;
}
