namespace LogAnalyzer;

public enum Level
{
    Unknown,
    Debug,
    Info,
    Warning,
    Error,
    Fatal,
}

/// <summary>One parsed log line. The message points into the line it was parsed from.</summary>
public readonly ref struct LogLine(DateTime time, Level level, ReadOnlySpan<char> message, int status = 0)
{
    public DateTime Time { get; } = time;
    public Level Level { get; } = level;
    public ReadOnlySpan<char> Message { get; } = message;

    /// <summary>HTTP status code, or 0 when the line is not from an access log.</summary>
    public int Status { get; } = status;
}

public static class LogParser
{
    private const int TimestampLength = 19;
    private const int MaxWordsBeforeLevel = 6;
    private const string MonthNames = "JanFebMarAprMayJunJulAugSepOctNovDec";

    /// <summary>
    /// Recognises application logs ("2026-01-31 10:15:00,123 ERROR message") and web server access
    /// logs in the common and combined format. Returns false for lines without a timestamp, such as
    /// the lines of a stack trace.
    /// </summary>
    public static bool TryParse(ReadOnlySpan<char> line, out LogLine result) =>
        TryParseApplication(line, out result) || TryParseAccess(line, out result);

    private static bool TryParseApplication(ReadOnlySpan<char> line, out LogLine result)
    {
        result = default;
        if (line.StartsWith('[')) line = line[1..];
        if (line.Length < TimestampLength
            || line[4] is not ('-' or '/') || line[7] != line[4]
            || line[10] is not (' ' or 'T')
            || !TryNumber(line[..4], out var year)
            || !TryNumber(line[5..7], out var month)
            || !TryNumber(line[8..10], out var day)
            || !TryTime(line[11..TimestampLength], year, month, day, out var time))
        {
            return false;
        }

        // Skip fractions and the time zone that may be attached to the timestamp.
        var rest = line[TimestampLength..];
        var end = rest.IndexOfAny(' ', '\t', ']');
        rest = end < 0 ? default : TrimSeparators(rest[end..]);

        var level = FindLevel(rest, out var message);
        result = new LogLine(time, level, message);
        return true;
    }

    private static bool TryParseAccess(ReadOnlySpan<char> line, out LogLine result)
    {
        result = default;
        // 203.0.113.9 - - [31/Jan/2026:10:15:00 +0000] "GET /path?query HTTP/1.1" 500 1234
        var open = line.IndexOf('[');
        if (open < 0 || line.Length < open + 22) return false;
        var stamp = line.Slice(open + 1, 20);
        if (stamp[2] != '/' || stamp[6] != '/' || stamp[11] != ':'
            || !TryNumber(stamp[..2], out var day)
            || !TryNumber(stamp[7..11], out var year)
            || !TryTime(stamp[12..], year, MonthNumber(stamp[3..6]), day, out var time))
        {
            return false;
        }

        var rest = line[(open + 21)..];
        var quote = rest.IndexOf('"');
        if (quote < 0) return false;
        var request = rest[(quote + 1)..];
        var endOfRequest = request.IndexOf("\" ");
        if (endOfRequest < 0 || request.Length < endOfRequest + 5
            || !TryNumber(request.Slice(endOfRequest + 2, 3), out var status))
        {
            return false;
        }

        request = request[..endOfRequest];
        var protocol = request.LastIndexOf(" HTTP/");
        if (protocol >= 0) request = request[..protocol];
        var query = request.IndexOf('?');
        if (query >= 0) request = request[..query];

        var level = status >= 500 ? Level.Error : status >= 400 ? Level.Warning : Level.Info;
        result = new LogLine(time, level, request, status);
        return true;
    }

    /// <summary>The level may follow a thread name or a process id, so look at the first few words.</summary>
    private static Level FindLevel(ReadOnlySpan<char> text, out ReadOnlySpan<char> message)
    {
        var rest = text;
        for (var i = 0; i < MaxWordsBeforeLevel && !rest.IsEmpty; i++)
        {
            var space = rest.IndexOfAny(' ', '\t');
            var level = ParseLevel(space < 0 ? rest : rest[..space]);
            rest = space < 0 ? default : rest[space..].TrimStart();
            if (level != Level.Unknown)
            {
                message = TrimSeparators(rest);
                return level;
            }
        }

        message = text;
        return Level.Unknown;
    }

    private static Level ParseLevel(ReadOnlySpan<char> word)
    {
        var name = word.Trim("[](){}<>:|,");
        var decorated = name.Length < word.Length;
        // Laravel writes the environment first: "production.ERROR:".
        name = name[(name.LastIndexOf('.') + 1)..];
        if (name.Length is < 3 or > 11) return Level.Unknown;
        // "started without error" is not a level: lower-case words need a bracket or a colon.
        if (!decorated && name.ContainsAnyExceptInRange('A', 'Z')) return Level.Unknown;

        if (Is(name, "INFO") || Is(name, "INF") || Is(name, "INFORMATION") || Is(name, "NOTICE")) return Level.Info;
        if (Is(name, "DEBUG") || Is(name, "DBG") || Is(name, "TRACE") || Is(name, "VERBOSE")) return Level.Debug;
        if (Is(name, "WARN") || Is(name, "WARNING") || Is(name, "WRN")) return Level.Warning;
        if (Is(name, "ERROR") || Is(name, "ERR") || Is(name, "SEVERE")) return Level.Error;
        if (Is(name, "FATAL") || Is(name, "FTL") || Is(name, "CRITICAL") || Is(name, "CRIT")) return Level.Fatal;
        return Level.Unknown;

        static bool Is(ReadOnlySpan<char> name, string level) =>
            name.Equals(level, StringComparison.OrdinalIgnoreCase);
    }

    private static ReadOnlySpan<char> TrimSeparators(ReadOnlySpan<char> text) => text.TrimStart(" \t]:-|");

    private static int MonthNumber(ReadOnlySpan<char> name)
    {
        var position = MonthNames.AsSpan().IndexOf(name, StringComparison.OrdinalIgnoreCase);
        return position >= 0 && position % 3 == 0 ? position / 3 + 1 : 0;
    }

    /// <summary>Parse "HH:mm:ss" and combine it with a date.</summary>
    private static bool TryTime(ReadOnlySpan<char> text, int year, int month, int day, out DateTime time)
    {
        time = default;
        if (text[2] != ':' || text[5] != ':'
            || !TryNumber(text[..2], out var hour) || hour > 23
            || !TryNumber(text[3..5], out var minute) || minute > 59
            || !TryNumber(text[6..8], out var second) || second > 59
            || year < 1 || month is < 1 or > 12
            || day < 1 || day > DateTime.DaysInMonth(year, month))
        {
            return false;
        }

        time = new DateTime(year, month, day, hour, minute, second);
        return true;
    }

    private static bool TryNumber(ReadOnlySpan<char> digits, out int value)
    {
        value = 0;
        foreach (var digit in digits)
        {
            if (!char.IsAsciiDigit(digit)) return false;
            value = value * 10 + (digit - '0');
        }

        return true;
    }
}
