using WireBound.Platform.Abstract.Helpers;

namespace WireBound.Avalonia.Services;

public sealed record AppTrafficFilter(string AppIdentifier, string ExecutablePath, string DisplayName)
{
    public static StringComparer PathComparer { get; } =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public bool MatchesPath(string path) => PathComparer.Equals(ExecutablePath, path)
        || PathComparer.Equals(ExecutablePath, AppProcessOwnership.GetOwnerExecutable(path));

    public bool MatchesHistoryApp(string appIdentifier, string path) => MatchesPath(path)
        && appIdentifier == (PathComparer.Equals(ExecutablePath, path) ? AppIdentifier : AppIdentity.ComputeAppIdentifier(path));
}

/// <summary>Retains the independently clearable app drill-down for each traffic view.</summary>
public sealed class AppTrafficContext
{
    public AppTrafficFilter? Connections { get; private set; }
    public AppTrafficFilter? History { get; private set; }

    public event Action? ConnectionsChanged;
    public event Action? HistoryChanged;

    public void SetConnections(AppTrafficFilter? app)
    {
        if (Connections == app) return;
        Connections = app;
        ConnectionsChanged?.Invoke();
    }

    public void SetHistory(AppTrafficFilter? app)
    {
        if (History == app) return;
        History = app;
        HistoryChanged?.Invoke();
    }
}
