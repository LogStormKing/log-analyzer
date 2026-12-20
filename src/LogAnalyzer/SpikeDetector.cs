namespace LogAnalyzer;

/// <param name="End">End of the spike, not included.</param>
/// <param name="Peak">Highest number of errors in one interval of the spike.</param>
/// <param name="Usual">Typical number of errors per interval in the whole log.</param>
/// <param name="MainMessage">The most frequent error during the spike.</param>
public sealed record Spike(
    DateTime Start, DateTime End, long Count, long Peak, double Usual, string MainMessage, long MainCount);

public static class SpikeDetector
{
    private const int MaxIntervals = 1_000_000;
    private const int PreferredIntervals = 300;
    private const int MinimumIntervals = 5;
    private const int MinimumErrors = 10;
    private const double Sensitivity = 5;

    private static readonly int[] IntervalMinutes = [1, 5, 15, 60, 6 * 60, 24 * 60];

    /// <summary>Pick the shortest interval that keeps the number of intervals manageable.</summary>
    public static TimeSpan ChooseInterval(DateTime from, DateTime to)
    {
        var minutes = (to - from).TotalMinutes;
        var interval = IntervalMinutes.FirstOrDefault(m => minutes / m <= PreferredIntervals, IntervalMinutes[^1]);
        return TimeSpan.FromMinutes(interval);
    }

    /// <summary>
    /// Find intervals with far more errors than usual. "Usual" is the median, and the spread is the
    /// median absolute deviation: unlike the mean, neither is moved much by the spikes themselves.
    /// </summary>
    public static IReadOnlyList<Spike> Find(LogCollector log, TimeSpan interval)
    {
        if (log.Entries == 0) return [];
        var size = (long)interval.TotalMinutes;
        var first = log.From.Ticks / TimeSpan.TicksPerMinute / size;
        var last = log.To.Ticks / TimeSpan.TicksPerMinute / size;
        if (last - first >= MaxIntervals)
        {
            throw new UserException("The log covers too much time for this interval. Choose a longer --interval.");
        }

        // Intervals without errors count as zero, so a quiet log has a low usual value.
        var counts = new long[last - first + 1];
        if (counts.Length < MinimumIntervals) return [];
        foreach (var ((minute, _), count) in log.PerMinute) counts[minute / size - first] += count;

        var usual = Median(counts.Select(count => (double)count));
        var spread = 1.4826 * Median(counts.Select(count => Math.Abs(count - usual)));
        // Random counts vary by about the square root of their average, even when the spread is zero.
        var limit = usual + Sensitivity * Math.Max(spread, Math.Sqrt(Math.Max(usual, 1)));

        var spikes = new List<Spike>();
        for (var i = 0; i < counts.Length; i++)
        {
            if (!IsSpike(counts[i])) continue;
            var start = i;
            while (i + 1 < counts.Length && IsSpike(counts[i + 1])) i++;

            var (startMinute, endMinute) = ((first + start) * size, (first + i + 1) * size);
            var main = log.PerMinute
                .Where(entry => entry.Key.Minute >= startMinute && entry.Key.Minute < endMinute)
                .GroupBy(entry => entry.Key.Group, entry => (long)entry.Value)
                .Select(group => (Group: group.Key, Count: group.Sum()))
                .MaxBy(group => group.Count);
            var range = counts[start..(i + 1)];
            spikes.Add(new Spike(
                ToTime(startMinute), ToTime(endMinute), range.Sum(), range.Max(), usual,
                log.Groups[main.Group].Message, main.Count));
        }

        return spikes;

        bool IsSpike(long count) => count >= MinimumErrors && count > limit;
        static DateTime ToTime(long minute) => new(minute * TimeSpan.TicksPerMinute);
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }
}
