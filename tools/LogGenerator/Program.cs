// Writes an application log with random errors and one simulated database outage.
// Usage: dotnet run --project tools/LogGenerator -- <output file> <number of entries>

if (args.Length != 2 || !int.TryParse(args[1], out var entries) || entries < 1)
{
    Console.Error.WriteLine("Usage: LogGenerator <output file> <number of entries>");
    return 1;
}

// A fixed seed, so that everyone gets the same file.
var random = new Random(42);
var start = new DateTime(2026, 1, 31);
using var output = new StreamWriter(args[0]) { NewLine = "\n" };

for (var i = 0; i < entries; i++)
{
    var time = start.AddSeconds(86_400.0 * i / entries);
    var outage = time.Hour == 14 && time.Minute is >= 20 and < 32;
    var chance = random.NextDouble();
    var order = random.Next(10_000, 99_999);
    var milliseconds = random.Next(5, 900);
    var timeout = $"Database timeout after {milliseconds + 30_000} ms on db-{random.Next(1, 4)}";

    var (level, message) = chance switch
    {
        _ when outage && chance < 0.5 => ("ERROR", timeout),
        < 0.004 => ("ERROR", $"Payment for order {order} was declined"),
        < 0.007 => ("ERROR", timeout),
        < 0.009 => ("ERROR", $"Cannot read file '/uploads/{order}.png'"),
        < 0.010 => ("FATAL", $"Worker {random.Next(1, 9)} stopped unexpectedly"),
        < 0.040 => ("WARN", $"Slow request: GET /orders/{order} took {milliseconds + 1_000} ms"),
        < 0.200 => ("DEBUG", $"Cache miss for key order:{order}"),
        _ => ("INFO", $"GET /orders/{order} completed in {milliseconds} ms"),
    };
    output.WriteLine($"{time:yyyy-MM-dd HH:mm:ss,fff} [worker-{random.Next(1, 9)}] {level} {message}");
    if (level == "FATAL") output.WriteLine("   at Shop.Worker.Run() in Worker.cs:line 57");
}

return 0;
