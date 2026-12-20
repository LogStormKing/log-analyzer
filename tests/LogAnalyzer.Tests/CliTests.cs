using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace LogAnalyzer.Tests;

public sealed class CliTests : IDisposable
{
    private static readonly DateTime Start = new(2026, 1, 31, 10, 0, 0);

    private readonly string _folder = Directory.CreateTempSubdirectory("log-analyzer-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Save(string name, string content)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static (int Code, string Output, string Errors) Run(string input, params string[] args)
    {
        using var output = new StringWriter();
        using var errors = new StringWriter();
        var code = Cli.Run(args, () => new MemoryStream(Encoding.UTF8.GetBytes(input)), output, errors);
        return (code, output.ToString(), errors.ToString());
    }

    private static JsonElement Analyze(string input, params string[] args)
    {
        var (code, output, errors) = Run(input, ["-", "--json", .. args]);
        Assert.True(code == 0, errors);
        return JsonDocument.Parse(output).RootElement;
    }

    /// <summary>One entry per item: the number of errors to write in each minute.</summary>
    private static string ErrorsPerMinute(IEnumerable<int> counts)
    {
        var log = new StringBuilder();
        foreach (var (minute, count) in counts.Index())
        {
            var time = Start.AddMinutes(minute).ToString("yyyy-MM-dd HH:mm:ss");
            log.Append(time).Append(" INFO alive\n");
            for (var i = 0; i < count; i++) log.Append(time).Append($" ERROR Order {i} failed\n");
        }

        return log.ToString();
    }

    [Fact]
    public void Groups_similar_errors_and_ignores_stack_traces()
    {
        var report = Analyze("""
            2026-01-31 10:00:00 ERROR Order 1 failed
               at Shop.Run()
            2026-01-31 10:05:00 ERROR Disk full
            2026-01-31 10:07:00 ERROR Order 2 failed
            2026-01-31 10:08:00 INFO Order 3 done
            """);
        Assert.Equal(5, report.GetProperty("lines").GetInt32());
        Assert.Equal(4, report.GetProperty("entries").GetInt32());
        Assert.Equal(3, report.GetProperty("levels").GetProperty("error").GetInt32());
        var top = report.GetProperty("topErrors")[0];
        Assert.Equal("Order * failed", top.GetProperty("message").GetString());
        Assert.Equal(2, top.GetProperty("count").GetInt32());
        Assert.Equal(new DateTime(2026, 1, 31, 10, 7, 0), top.GetProperty("last").GetDateTime());
    }

    [Fact]
    public void Level_and_top_select_what_is_listed()
    {
        const string log = """
            2026-01-31 10:00:00 WARN Slow
            2026-01-31 10:00:00 WARN Slow
            2026-01-31 10:00:00 ERROR Broken
            """;
        Assert.Equal(1, Analyze(log).GetProperty("differentErrors").GetInt32());
        var report = Analyze(log, "--level", "warning", "--top", "1");
        Assert.Equal(2, report.GetProperty("differentErrors").GetInt32());
        Assert.Equal("Slow", Assert.Single(report.GetProperty("topErrors").EnumerateArray()).GetProperty("message").GetString());
    }

    [Fact]
    public void Finds_a_sudden_increase_and_names_its_main_error()
    {
        var counts = Enumerable.Range(0, 60).Select(minute => minute is 30 or 31 ? 40 : minute % 3);
        var spike = Assert.Single(Analyze(ErrorsPerMinute(counts)).GetProperty("spikes").EnumerateArray());
        Assert.Equal(Start.AddMinutes(30), spike.GetProperty("start").GetDateTime());
        Assert.Equal(Start.AddMinutes(32), spike.GetProperty("end").GetDateTime());
        Assert.Equal(80, spike.GetProperty("count").GetInt32());
        Assert.Equal(1, spike.GetProperty("usual").GetDouble());
        Assert.Equal("Order * failed", spike.GetProperty("mainMessage").GetString());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(50)]
    public void A_steady_number_of_errors_is_not_an_increase(int errorsPerMinute)
    {
        var random = new Random(1);
        var counts = Enumerable.Range(0, 120).Select(_ => errorsPerMinute + random.Next(errorsPerMinute / 5 + 1));
        Assert.Empty(Analyze(ErrorsPerMinute(counts)).GetProperty("spikes").EnumerateArray());
    }

    [Fact]
    public void Interval_can_be_chosen()
    {
        var log = ErrorsPerMinute(Enumerable.Repeat(1, 90));
        Assert.Equal(1, Analyze(log).GetProperty("intervalMinutes").GetInt32());
        Assert.Equal(15, Analyze(log, "--interval", "15m").GetProperty("intervalMinutes").GetInt32());
    }

    [Fact]
    public void Combines_plain_and_compressed_files_in_any_order()
    {
        var newer = Save("app.log", "2026-01-31 12:00:00 ERROR New\n");
        var older = Path.Combine(_folder, "app.log.1.gz");
        using (var gzip = new GZipStream(File.Create(older), CompressionMode.Compress))
        {
            gzip.Write("2026-01-30 12:00:00 ERROR Old\n"u8);
        }

        var (code, output, _) = Run("", newer, older);
        Assert.Equal(0, code);
        Assert.Contains("2 entries in 2 lines, 2026-01-30 12:00 to 2026-01-31 12:00", output);
    }

    [Fact]
    public void Limits_the_number_of_groups()
    {
        var log = new LogCollector(Level.Error, maxGroups: 2);
        foreach (var name in "abcd") log.Add($"2026-01-31 10:00:00 ERROR Problem {name}");
        Assert.Equal(["Problem a", "Problem b", "(other messages)"], log.Groups.Select(group => group.Message));
        Assert.Equal(2, log.Groups[^1].Count);
    }

    [Fact]
    public void Explains_common_mistakes()
    {
        var log = Save("app.log", "2026-01-31 12:00:00 ERROR x\n");
        (string[] Args, string Message)[] cases =
        [
            ([Path.Combine(_folder, "missing.log")], "Cannot read"),
            ([Save("broken.gz", "not compressed")], "Cannot read"),
            ([Save("notes.txt", "hello\n")], "No log entries found"),
            (["--json"], "Name at least one log file"),
            ([log, "--nope"], "Unknown option --nope"),
            ([log, "--top"], "--top needs a value"),
            ([log, "--top", "0"], "--top must be"),
            ([log, "--level", "loud"], "--level must be"),
            ([log, "--interval", "5"], "--interval must be"),
        ];
        foreach (var (args, message) in cases)
        {
            var (code, output, errors) = Run("", args);
            Assert.Equal(1, code);
            Assert.Empty(output);
            Assert.Contains(message, errors);
        }
    }
}
