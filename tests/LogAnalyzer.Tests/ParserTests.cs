namespace LogAnalyzer.Tests;

public class ParserTests
{
    [Theory]
    [InlineData("2026-01-31 10:15:07,123 ERROR Disk full", Level.Error, "Disk full")]
    [InlineData("2026-01-31T10:15:07.123Z [main] WARN Disk full", Level.Warning, "Disk full")]
    [InlineData("[2026-01-31 10:15:07] production.ERROR: Disk full", Level.Error, "Disk full")]
    [InlineData("2026-01-31 10:15:07.123 +03:00 [FTL] Disk full", Level.Fatal, "Disk full")]
    [InlineData("2026/01/31 10:15:07 [error] Disk full", Level.Error, "Disk full")]
    [InlineData("2026-01-31 10:15:07 | INFO | Disk full", Level.Info, "Disk full")]
    [InlineData("2026-01-31 10:15:07 Started without error", Level.Unknown, "Started without error")]
    [InlineData("2026-01-31 10:15:07 INFO No ERROR found", Level.Info, "No ERROR found")]
    [InlineData("2026-01-31 10:15:07", Level.Unknown, "")]
    public void Reads_application_logs(string line, Level level, string message)
    {
        Assert.True(LogParser.TryParse(line, out var entry));
        Assert.Equal(new DateTime(2026, 1, 31, 10, 15, 7), entry.Time);
        Assert.Equal(level, entry.Level);
        Assert.Equal(message, entry.Message.ToString());
    }

    [Theory]
    [InlineData(200, Level.Info)]
    [InlineData(404, Level.Warning)]
    [InlineData(503, Level.Error)]
    public void Reads_access_logs(int status, Level level)
    {
        var line = $"203.0.113.9 - bob [31/Jan/2026:10:15:07 +0000] \"GET /cart?id=7 HTTP/1.1\" {status} 512 \"-\" \"curl\"";
        Assert.True(LogParser.TryParse(line, out var entry));
        Assert.Equal(new DateTime(2026, 1, 31, 10, 15, 7), entry.Time);
        Assert.Equal(level, entry.Level);
        Assert.Equal(status, entry.Status);
        Assert.Equal("GET /cart", entry.Message.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   at Shop.Worker.Run() in Worker.cs:line 57")]
    [InlineData("2026-13-01 10:15:07 ERROR impossible month")]
    [InlineData("2026-02-30 10:15:07 ERROR impossible day")]
    [InlineData("2026-01-31 25:15:07 ERROR impossible hour")]
    [InlineData("host - - [31/Foo/2026:10:15:07 +0000] \"GET / HTTP/1.1\" 200 1")]
    [InlineData("host - - [31/Jan/2026:10:15:07 +0000] \"GET / HTTP/1.1")]
    [InlineData("host - - [31/Jan/2026:10:15:07 +0000] \"GET /\" 20")]
    public void Rejects_lines_without_a_valid_entry(string line) => Assert.False(LogParser.TryParse(line, out _));

    [Theory]
    [InlineData("Order 17 failed after 30ms", "Order * failed after *ms")]
    [InlineData("No route to 10.0.0.7:8080", "No route to *")]
    [InlineData("Can't read 'a b.png' or \"c\", won't retry", "Can't read * or *, won't retry")]
    [InlineData("Job 3f2504e0-4f89-11d3-9a0c-0305e82c3301 lost", "Job * lost")]
    [InlineData("Commit 9fceb02d0ae5 at 0xFF", "Commit * at *")]
    [InlineData("The decade was defaced", "The decade was defaced")]
    [InlineData("\u001b[31mred\u001b[0m\ttext", "[*mred [*m text")]
    public void Replaces_variable_parts(string message, string expected) =>
        Assert.Equal(expected, MessageTemplate.From(message));

    [Theory]
    [InlineData("", "")]
    [InlineData("a", "a")]
    [InlineData("a\n", "a")]
    [InlineData("a\r\n\r\nb", "a||b")]
    [InlineData("0123456789abcdefghij\nnext", "0123456789ab|next")]
    [InlineData("0123456789abcdefghij", "0123456789ab")]
    public void Reads_lines_across_buffer_borders_and_cuts_long_ones(string text, string expected)
    {
        for (var bufferSize = 1; bufferSize <= 32; bufferSize++)
        {
            var reader = new LineReader(new StringReader(text), bufferSize, maxLineLength: 12);
            var lines = new List<string>();
            while (reader.TryRead(out var line)) lines.Add(line.ToString());
            Assert.Equal(expected, string.Join('|', lines));
        }
    }
}
