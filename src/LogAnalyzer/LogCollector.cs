using System.Runtime.InteropServices;

namespace LogAnalyzer;

/// <summary>All occurrences of one kind of error.</summary>
public sealed class ErrorGroup(string message, DateTime time)
{
    public string Message { get; } = message;
    public long Count { get; private set; }
    public DateTime First { get; private set; } = time;
    public DateTime Last { get; private set; } = time;

    internal void Add(DateTime time)
    {
        Count++;
        if (time < First) First = time;
        if (time > Last) Last = time;
    }
}

/// <summary>
/// Collects statistics line by line. Memory use depends on the number of different errors and on
/// the minutes in which they occur, not on the size of the log.
/// </summary>
public sealed class LogCollector(Level minimumLevel, int maxGroups = 10_000)
{
    private const string OtherMessages = "(other messages)";

    private readonly Dictionary<string, int> _groupIds = [];
    private readonly List<ErrorGroup> _groups = [];
    private readonly Dictionary<(long Minute, int Group), int> _perMinute = [];
    private readonly long[] _levels = new long[Enum.GetValues<Level>().Length];

    public long Lines { get; private set; }
    public long Entries { get; private set; }
    public DateTime From { get; private set; } = DateTime.MaxValue;
    public DateTime To { get; private set; } = DateTime.MinValue;
    public IReadOnlyList<ErrorGroup> Groups => _groups;

    /// <summary>Number of matching entries for each minute and index into <see cref="Groups"/>.</summary>
    public IReadOnlyDictionary<(long Minute, int Group), int> PerMinute => _perMinute;

    public long CountOf(Level level) => _levels[(int)level];

    public void ReadAll(TextReader reader)
    {
        var lines = new LineReader(reader);
        while (lines.TryRead(out var line)) Add(line);
    }

    public void Add(ReadOnlySpan<char> line)
    {
        Lines++;
        if (!LogParser.TryParse(line, out var entry)) return;

        Entries++;
        _levels[(int)entry.Level]++;
        if (entry.Time < From) From = entry.Time;
        if (entry.Time > To) To = entry.Time;
        if (entry.Level < minimumLevel) return;

        var message = MessageTemplate.From(entry.Message);
        if (entry.Status != 0) message = $"{message} -> {entry.Status}";
        var group = GroupId(message, entry.Time);
        _groups[group].Add(entry.Time);
        CollectionsMarshal.GetValueRefOrAddDefault(
            _perMinute, (entry.Time.Ticks / TimeSpan.TicksPerMinute, group), out _)++;
    }

    private int GroupId(string message, DateTime time)
    {
        if (_groupIds.TryGetValue(message, out var id)) return id;
        // Without a limit, a log full of unique messages could fill the memory.
        if (_groups.Count >= maxGroups)
        {
            message = OtherMessages;
            if (_groupIds.TryGetValue(message, out id)) return id;
        }

        id = _groups.Count;
        _groupIds.Add(message, id);
        _groups.Add(new ErrorGroup(message, time));
        return id;
    }
}
