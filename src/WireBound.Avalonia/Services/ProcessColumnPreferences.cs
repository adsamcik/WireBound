using WireBound.Avalonia.ViewModels;
using WireBound.Platform.Abstract.Helpers;

namespace WireBound.Avalonia.Services;

/// <summary>Stores the Processes table layout independently of full application settings saves.</summary>
public sealed class ProcessColumnPreferences
{
    internal static IReadOnlyCollection<ProcessUsageSortColumn> DefaultColumns { get; } =
    [
        ProcessUsageSortColumn.Cpu,
        ProcessUsageSortColumn.PrivateMemory,
        ProcessUsageSortColumn.Download,
        ProcessUsageSortColumn.Upload,
        ProcessUsageSortColumn.Session
    ];

    private const string FormatVersion = "1";
    private readonly string _path;

    public ProcessColumnPreferences() : this(AppDataPaths.GetPath("process-columns.txt")) { }

    internal ProcessColumnPreferences(string path) => _path = path;

    internal async Task<IReadOnlyCollection<ProcessUsageSortColumn>> LoadAsync()
    {
        string[] lines;
        try
        {
            lines = await File.ReadAllLinesAsync(_path).ConfigureAwait(false);
        }
        catch (FileNotFoundException)
        {
            return DefaultColumns;
        }
        catch (DirectoryNotFoundException)
        {
            return DefaultColumns;
        }

        if (lines.Length == 0 || lines[0] != FormatVersion) return DefaultColumns;

        var selected = new HashSet<ProcessUsageSortColumn>();
        foreach (var line in lines.Skip(1))
        {
            if (Enum.TryParse<ProcessUsageSortColumn>(line, out var column) && line == column.ToString())
            {
                selected.Add(column);
            }
        }

        return selected;
    }

    internal async Task SaveAsync(IReadOnlyCollection<ProcessUsageSortColumn> columns)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var staging = _path + ".tmp";
        try
        {
            await File.WriteAllLinesAsync(staging, [FormatVersion, .. columns.Select(column => column.ToString())])
                .ConfigureAwait(false);
            File.Move(staging, _path, overwrite: true);
        }
        finally
        {
            File.Delete(staging);
        }
    }
}
