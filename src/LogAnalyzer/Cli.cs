using System.IO.Compression;

namespace LogAnalyzer;

/// <summary>An error whose message is meant to be shown to the user as it is.</summary>
public sealed class UserException(string message) : Exception(message);

public static class Cli
{
    private const string Help = """
        Summarises errors in log files and finds sudden increases.

        Usage:
          log-analyzer <file>... [options]

        Files ending in .gz are decompressed. Use - to read from standard input.

        Options:
          --level <level>     Lowest level to report: debug, info, warning, error, fatal (default: error)
          --top <number>      Number of errors to list (default: 10)
          --interval <time>   Interval for finding increases, such as 5m, 1h or 1d (default: automatic)
          --json              Write the report as JSON
          -h, --help          Show this help
        """;

    /// <summary>Run the tool and return its exit code.</summary>
    public static int Run(string[] args, Func<Stream> openInput, TextWriter output, TextWriter errors)
    {
        try
        {
            if (args.Length == 0 || args.Contains("-h") || args.Contains("--help"))
            {
                output.WriteLine(Help);
                return 0;
            }

            var options = Options.Parse(args);
            var log = new LogCollector(options.Level);
            foreach (var file in options.Files) Read(file, openInput, log);
            if (log.Entries == 0)
            {
                throw new UserException(
                    "No log entries found. Lines must start with a timestamp like 2026-01-31 10:15:00, "
                    + "or be in the common access log format.");
            }

            var report = Report.Create(log, options.Top, options.Interval);
            if (options.Json) report.WriteJson(output);
            else report.WriteText(output);
            return 0;
        }
        catch (UserException error)
        {
            errors.WriteLine($"Error: {error.Message}");
            return 1;
        }
    }

    private static void Read(string file, Func<Stream> openInput, LogCollector log)
    {
        try
        {
            // Allow other programs to keep writing: the log may belong to a running service.
            using var stream = file == "-"
                ? openInput()
                : new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var content = file.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)
                ? new GZipStream(stream, CompressionMode.Decompress)
                : stream;
            using var reader = new StreamReader(content, bufferSize: 64 * 1024);
            log.ReadAll(reader);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            throw new UserException($"Cannot read {file}: {error.Message}");
        }
    }

    private sealed record Options(List<string> Files, Level Level, int Top, TimeSpan? Interval, bool Json)
    {
        public static Options Parse(string[] args)
        {
            var options = new Options([], Level.Error, 10, null, false);
            for (var i = 0; i < args.Length; i++)
            {
                var name = args[i];
                switch (name)
                {
                    case "--json": options = options with { Json = true }; break;
                    case "--level": options = options with { Level = ParseLevel(Value()) }; break;
                    case "--top": options = options with { Top = ParseTop(Value()) }; break;
                    case "--interval": options = options with { Interval = ParseInterval(Value()) }; break;
                    case ['-', _, ..]: throw new UserException($"Unknown option {name}. Run log-analyzer --help.");
                    default: options.Files.Add(name); break;
                }

                string Value() => ++i < args.Length ? args[i] : throw new UserException($"{name} needs a value.");
            }

            return options.Files.Count > 0 ? options : throw new UserException("Name at least one log file.");
        }

        private static Level ParseLevel(string text) => text.ToLowerInvariant() switch
        {
            "debug" => Level.Debug,
            "info" => Level.Info,
            "warning" => Level.Warning,
            "error" => Level.Error,
            "fatal" => Level.Fatal,
            _ => throw new UserException("--level must be debug, info, warning, error or fatal."),
        };

        private static int ParseTop(string text) =>
            int.TryParse(text, out var top) && top > 0
                ? top
                : throw new UserException("--top must be a whole number above 0.");

        private static TimeSpan ParseInterval(string text)
        {
            var minutes = text.Length == 0 ? 0 : text[^1] switch { 'm' => 1, 'h' => 60, 'd' => 24 * 60, _ => 0 };
            return minutes > 0 && int.TryParse(text[..^1], out var amount) && amount is > 0 and <= 1000
                ? TimeSpan.FromMinutes(amount * minutes)
                : throw new UserException("--interval must be a time such as 5m, 1h or 1d.");
        }
    }
}
