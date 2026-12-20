using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LogAnalyzer;

public sealed record Report(
    long Lines,
    long Entries,
    DateTime From,
    DateTime To,
    IReadOnlyDictionary<Level, long> Levels,
    int DifferentErrors,
    IReadOnlyList<ErrorGroup> TopErrors,
    int IntervalMinutes,
    IReadOnlyList<Spike> Spikes)
{
    private const string TimeFormat = "yyyy-MM-dd HH:mm";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static Report Create(LogCollector log, int top, TimeSpan? interval)
    {
        var length = interval ?? SpikeDetector.ChooseInterval(log.From, log.To);
        return new Report(
            log.Lines,
            log.Entries,
            log.From,
            log.To,
            Enum.GetValues<Level>().Where(level => log.CountOf(level) > 0).ToDictionary(level => level, log.CountOf),
            log.Groups.Count,
            [.. log.Groups.OrderByDescending(group => group.Count).ThenBy(group => group.First).Take(top)],
            (int)length.TotalMinutes,
            SpikeDetector.Find(log, length));
    }

    public void WriteJson(TextWriter output) => output.WriteLine(JsonSerializer.Serialize(this, JsonOptions));

    public void WriteText(TextWriter output)
    {
        output.WriteLine($"{Entries:N0} entries in {Lines:N0} lines, {Format(From)} to {Format(To)}");
        output.WriteLine(string.Join(", ", Levels.OrderByDescending(level => level.Key)
            .Select(level => $"{level.Key.ToString().ToLowerInvariant()}: {level.Value:N0}")));

        output.WriteLine();
        output.WriteLine($"Most frequent errors ({TopErrors.Count:N0} of {DifferentErrors:N0})");
        if (TopErrors.Count == 0) output.WriteLine("  none");
        foreach (var error in TopErrors)
        {
            output.WriteLine($"{error.Count,10:N0}  {error.Message}");
            output.WriteLine($"{"",10}  first {Format(error.First)}, last {Format(error.Last)}");
        }

        output.WriteLine();
        output.WriteLine($"Sudden increases (per {IntervalName()})");
        if (Spikes.Count == 0) output.WriteLine("  none");
        foreach (var spike in Spikes)
        {
            output.WriteLine(
                $"  {Format(spike.Start)} to {Format(spike.End)}: {spike.Count:N0} errors, "
                + $"up to {spike.Peak:N0} per {IntervalName()} (usually {spike.Usual:0.#})");
            output.WriteLine($"    mainly: {spike.MainMessage} ({spike.MainCount:N0})");
        }
    }

    private static string Format(DateTime time) => time.ToString(TimeFormat);

    private string IntervalName() => IntervalMinutes switch
    {
        1 => "minute",
        60 => "hour",
        24 * 60 => "day",
        _ when IntervalMinutes % 60 == 0 => $"{IntervalMinutes / 60} hours",
        _ => $"{IntervalMinutes} minutes",
    };
}
