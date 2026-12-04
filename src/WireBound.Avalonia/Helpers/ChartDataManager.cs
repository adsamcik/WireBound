using LiveChartsCore.Defaults;
using WireBound.Core.Helpers;

namespace WireBound.Avalonia.Helpers;

/// <summary>
/// Manages chart data buffering, downsampling, and statistics for network speed charts.
/// Encapsulates the data storage and provides filtered/downsampled data for display.
/// </summary>
public class ChartDataManager
{
    private volatile CircularBuffer<(DateTime Time, long Download, long Upload)> _dataBuffer;
    private readonly Lock _bufferWriteLock = new();
    private readonly int _maxDisplayPoints;

    // Statistics tracking (thread-safe via Interlocked)
    private long _peakDownloadBps;
    private long _peakUploadBps;
    private long _totalDownloadBps;
    private long _totalUploadBps;
    private int _sampleCount;

    /// <summary>
    /// Maximum number of data points to store in the buffer.
    /// </summary>
    public int MaxBufferSize { get; }

    /// <summary>
    /// Maximum number of points to display after downsampling.
    /// </summary>
    public int MaxDisplayPoints => _maxDisplayPoints;

    /// <summary>
    /// Peak download speed in bytes per second since last reset.
    /// Thread-safe: uses volatile read.
    /// </summary>
    public long PeakDownloadBps => Volatile.Read(ref _peakDownloadBps);

    /// <summary>
    /// Peak upload speed in bytes per second since last reset.
    /// Thread-safe: uses volatile read.
    /// </summary>
    public long PeakUploadBps => Volatile.Read(ref _peakUploadBps);

    /// <summary>
    /// Average download speed in bytes per second since last reset.
    /// Thread-safe: uses volatile reads.
    /// </summary>
    public long AverageDownloadBps
    {
        get
        {
            var count = Volatile.Read(ref _sampleCount);
            return count > 0 ? Volatile.Read(ref _totalDownloadBps) / count : 0;
        }
    }

    /// <summary>
    /// Average upload speed in bytes per second since last reset.
    /// Thread-safe: uses volatile reads.
    /// </summary>
    public long AverageUploadBps
    {
        get
        {
            var count = Volatile.Read(ref _sampleCount);
            return count > 0 ? Volatile.Read(ref _totalUploadBps) / count : 0;
        }
    }

    /// <summary>
    /// Number of samples collected since last reset.
    /// </summary>
    public int SampleCount => Volatile.Read(ref _sampleCount);

    /// <summary>
    /// Number of data points currently in the buffer.
    /// </summary>
    public int BufferCount => _dataBuffer.Count;

    /// <summary>
    /// Creates a new ChartDataManager with the specified buffer and display limits.
    /// </summary>
    /// <param name="maxBufferSize">Maximum number of data points to store (default: 3600 for 1 hour at 1Hz)</param>
    /// <param name="maxDisplayPoints">Maximum points to display after downsampling (default: 300)</param>
    public ChartDataManager(int maxBufferSize = 3600, int maxDisplayPoints = 300)
    {
        MaxBufferSize = maxBufferSize;
        _maxDisplayPoints = maxDisplayPoints;
        _dataBuffer = new CircularBuffer<(DateTime Time, long Download, long Upload)>(maxBufferSize);
    }

    /// <summary>
    /// Adds a new data point to the buffer and updates statistics.
    /// </summary>
    /// <param name="time">Timestamp of the data point</param>
    /// <param name="downloadBps">Download speed in bytes per second</param>
    /// <param name="uploadBps">Upload speed in bytes per second</param>
    public void AddDataPoint(DateTime time, long downloadBps, long uploadBps)
    {
        lock (_bufferWriteLock)
        {
            _dataBuffer.Add((time, downloadBps, uploadBps));
            UpdateStatistics(downloadBps, uploadBps);
        }
    }

    /// <summary>
    /// Updates peak and average statistics with a new sample.
    /// Thread-safe: uses Interlocked operations.
    /// </summary>
    private void UpdateStatistics(long downloadBps, long uploadBps)
    {
        InterlockedMax(ref _peakDownloadBps, downloadBps);
        InterlockedMax(ref _peakUploadBps, uploadBps);

        Interlocked.Add(ref _totalDownloadBps, downloadBps);
        Interlocked.Add(ref _totalUploadBps, uploadBps);
        Interlocked.Increment(ref _sampleCount);
    }

    private static void InterlockedMax(ref long location, long value)
    {
        long current;
        do
        {
            current = Volatile.Read(ref location);
            if (value <= current) return;
        } while (Interlocked.CompareExchange(ref location, value, current) != current);
    }

    /// <summary>
    /// Gets buffered data filtered by time range, applying downsampling if needed.
    /// </summary>
    /// <param name="rangeSeconds">Number of seconds to include from now</param>
    /// <returns>
    /// Tuple containing download points and upload points, downsampled if exceeding MaxDisplayPoints.
    /// </returns>
    public (List<DateTimePoint> Download, List<DateTimePoint> Upload) GetDisplayData(int rangeSeconds)
    {
        var cutoff = DateTime.Now.AddSeconds(-rangeSeconds);
        var relevantData = _dataBuffer.AsEnumerable(d => d.Time >= cutoff);
        var downloadPoints = new List<DateTimePoint>();
        var uploadPoints = new List<DateTimePoint>();
        foreach (var data in relevantData)
        {
            downloadPoints.Add(new DateTimePoint(data.Time, data.Download));
            uploadPoints.Add(new DateTimePoint(data.Time, data.Upload));
        }

        // Apply LTTB downsampling if we have too many points
        if (downloadPoints.Count > _maxDisplayPoints)
        {
            downloadPoints = LttbDownsampler.Downsample(downloadPoints, _maxDisplayPoints);
            uploadPoints = LttbDownsampler.Downsample(uploadPoints, _maxDisplayPoints);
        }

        return (downloadPoints, uploadPoints);
    }

    /// <summary>
    /// Gets buffered data filtered by time range on a background thread, applying LTTB downsampling if needed.
    /// Use this for expensive operations to keep the UI thread responsive.
    /// </summary>
    /// <param name="rangeSeconds">Number of seconds to include from now</param>
    /// <returns>
    /// Tuple containing download points and upload points, downsampled if exceeding MaxDisplayPoints.
    /// </returns>
    public Task<(List<DateTimePoint> Download, List<DateTimePoint> Upload)> GetDisplayDataAsync(int rangeSeconds)
    {
        return Task.Run(() => GetDisplayData(rangeSeconds));
    }

    /// <summary>
    /// Gets all buffered data as enumerable (no filtering or downsampling).
    /// </summary>
    public IEnumerable<(DateTime Time, long Download, long Upload)> GetRawData()
    {
        return _dataBuffer.AsEnumerable();
    }

    /// <summary>
    /// Gets buffered data filtered by time range without downsampling.
    /// </summary>
    /// <param name="rangeSeconds">Number of seconds to include from now</param>
    public IEnumerable<(DateTime Time, long Download, long Upload)> GetRawData(int rangeSeconds)
    {
        var cutoff = DateTime.Now.AddSeconds(-rangeSeconds);
        return _dataBuffer.AsEnumerable(d => d.Time >= cutoff);
    }

    /// <summary>
    /// Clears all buffered data and resets statistics.
    /// </summary>
    public void Clear()
    {
        lock (_bufferWriteLock)
        {
            _dataBuffer.Clear();
            ResetStatistics();
        }
    }

    /// <summary>
    /// Resets statistics without clearing the buffer.
    /// Thread-safe: uses Interlocked operations.
    /// </summary>
    public void ResetStatistics()
    {
        Interlocked.Exchange(ref _peakDownloadBps, 0);
        Interlocked.Exchange(ref _peakUploadBps, 0);
        Interlocked.Exchange(ref _totalDownloadBps, 0);
        Interlocked.Exchange(ref _totalUploadBps, 0);
        Interlocked.Exchange(ref _sampleCount, 0);
    }

    /// <summary>
    /// Loads historical data into the buffer and updates statistics.
    /// </summary>
    /// <param name="history">Historical data points to load</param>
    public void LoadHistory(IEnumerable<(DateTime Time, long Download, long Upload)> history)
    {
        var storedSamples = history.ToArray();
        if (storedSamples.Length == 0) return;

        lock (_bufferWriteLock)
        {
            // The first live samples can arrive while the history query is still running.
            // Publish one ordered buffer so trimming and downsampling see them in time order.
            var merged = new CircularBuffer<(DateTime Time, long Download, long Upload)>(MaxBufferSize);
            foreach (var sample in storedSamples.Concat(_dataBuffer.AsEnumerable()).OrderBy(sample => sample.Time))
                merged.Add(sample);

            foreach (var (_, download, upload) in storedSamples)
                UpdateStatistics(download, upload);

            _dataBuffer = merged;
        }
    }
}
