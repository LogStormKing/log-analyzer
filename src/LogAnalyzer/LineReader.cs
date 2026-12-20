namespace LogAnalyzer;

/// <summary>
/// Reads lines as spans over one reusable buffer, so that reading allocates nothing per line.
/// A returned line is only valid until the next call.
/// </summary>
public sealed class LineReader(TextReader reader, int bufferSize = 64 * 1024, int maxLineLength = 1024 * 1024)
{
    private char[] _buffer = new char[bufferSize];
    private int _start;
    private int _end;
    private bool _endOfInput;

    /// <summary>Lines longer than the maximum length are cut off, so memory use stays limited.</summary>
    public bool TryRead(out ReadOnlySpan<char> line)
    {
        var scanned = 0;
        while (true)
        {
            var newline = _buffer.AsSpan(_start + scanned, _end - _start - scanned).IndexOf('\n');
            if (newline >= 0)
            {
                var length = scanned + newline;
                line = TrimEnd(_buffer.AsSpan(_start, Math.Min(length, maxLineLength)));
                _start += length + 1;
                return true;
            }

            // Keep the beginning of a long line and drop everything else up to its end.
            scanned = Math.Min(_end - _start, maxLineLength);
            _end = _start + scanned;

            if (_endOfInput)
            {
                line = TrimEnd(_buffer.AsSpan(_start, scanned));
                _start = _end;
                return scanned > 0;
            }

            MakeRoom();
            var read = reader.Read(_buffer, _end, _buffer.Length - _end);
            _endOfInput = read == 0;
            _end += read;
        }
    }

    private void MakeRoom()
    {
        if (_start > 0)
        {
            _buffer.AsSpan(_start, _end - _start).CopyTo(_buffer);
            _end -= _start;
            _start = 0;
        }

        if (_end == _buffer.Length) Array.Resize(ref _buffer, _buffer.Length * 2);
    }

    private static ReadOnlySpan<char> TrimEnd(ReadOnlySpan<char> line) =>
        line.EndsWith('\r') ? line[..^1] : line;
}
