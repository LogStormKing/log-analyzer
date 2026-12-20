# log-analyzer

A command line tool that summarises the errors in log files and finds the moments when they
suddenly increased. It processes 12 million lines in about 2.5 seconds and uses less than 50 MB of
memory.

```text
$ log-analyzer examples/shop.log
10,000 entries in 10,008 lines, 2026-01-31 00:00 to 2026-01-31 23:59
fatal: 8, error: 130, warning: 323, info: 7,936, debug: 1,603

Most frequent errors (4 of 4)
        70  Database timeout after * ms on db-*
            first 2026-01-31 00:38, last 2026-01-31 23:53
        39  Payment for order * was declined
            first 2026-01-31 00:08, last 2026-01-31 23:33
        21  Cannot read file *
            first 2026-01-31 01:48, last 2026-01-31 23:34
         8  Worker * stopped unexpectedly
            first 2026-01-31 00:50, last 2026-01-31 22:47

Sudden increases (per 5 minutes)
  2026-01-31 14:20 to 2026-01-31 14:30: 36 errors, up to 19 per 5 minutes (usually 0)
    mainly: Database timeout after * ms on db-* (36)
```

## Quick start

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
git clone https://github.com/LogStormKing/log-analyzer.git
cd log-analyzer
dotnet run -c Release --project src/LogAnalyzer -- examples/shop.log
```

To install it as a command:

```bash
dotnet pack src/LogAnalyzer -c Release -o artifacts
dotnet tool install --global log-analyzer --add-source artifacts
```

More examples:

```bash
log-analyzer app.log app.log.1.gz          # several files, also compressed
log-analyzer access.log --level warning    # include warnings and HTTP 4xx responses
log-analyzer app.log --interval 1h --json  # JSON output for other programs
cat app.log | log-analyzer -               # read from standard input
```

## Supported formats

- Application logs whose lines start with a timestamp, such as `2026-01-31 10:15:00,123 ERROR ...`
  or `[2026-01-31T10:15:00Z] [main] WARN: ...`
- Web server access logs in the common or combined format. HTTP 5xx counts as an error and 4xx as a
  warning.

Lines without a timestamp, such as stack traces, are counted but not analysed.

## Performance

| Log size | Lines | Time | Peak memory |
|---|---|---|---|
| 93 MB | 1.2 million | 0.66 s | 48 MB |
| 927 MB | 12 million | 2.5 s | 49 MB |

Median of five runs on an AMD Ryzen 9 7945HX with Windows 11 and .NET 10, with the file already in
the disk cache. The logs came from the generator in `tools/LogGenerator`, where about 1.4% of the
entries are errors. A log with more errors takes longer, because only errors are grouped.

```bash
dotnet run -c Release --project tools/LogGenerator -- big.log 12000000
```

## How it works

| File | Purpose |
|---|---|
| `LineReader.cs` | Reads lines without allocating memory for each one |
| `LogParser.cs` | Recognises the timestamp, level and message |
| `MessageTemplate.cs` | Replaces numbers, ids and quoted text with `*` |
| `LogCollector.cs` | Counts entries and groups errors |
| `SpikeDetector.cs` | Finds sudden increases |
| `Report.cs`, `Cli.cs` | Output and command line options |

Design decisions:

- **The log is never loaded as a whole.** Lines are read as spans over one reusable buffer. Memory
  use depends on the number of different errors and on the minutes in which they occur, not on the
  file size.
- **"Usual" is a median, not a mean.** One large outage would raise the mean and could hide
  itself. The median and the median absolute deviation hardly change.
- **Memory use has limits.** Very long lines are cut off, and after 10,000 different errors the
  remaining ones are counted together.
- **Control characters are removed from messages.** Log content often comes from outside, and
  printing it unchanged could manipulate the terminal.

## Limitations

- Time zones are ignored: times are compared as they are written in the log.
- An increase needs at least 10 errors in one interval, so very small ones are not reported.
- Regular daily patterns are not considered. A nightly job that always fails shows up as an
  increase every night.

## Development

```bash
dotnet test
```
