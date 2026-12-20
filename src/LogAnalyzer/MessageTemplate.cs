using System.Text.RegularExpressions;

namespace LogAnalyzer;

/// <summary>
/// Replaces the variable parts of a message, so that "Order 17 failed" and "Order 42 failed"
/// count as the same error: "Order * failed".
/// </summary>
public static partial class MessageTemplate
{
    private const int MaxLength = 300;

    [GeneratedRegex(
        """
          "[^"]*"                                                   # quoted text
        | (?<!\w)'[^']*'(?!\w)                                      # but not the apostrophe in "can't"
        | \b[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}\b    # GUID
        | \b0x[0-9a-fA-F]+\b
        | \b(?=[0-9a-fA-F]*[0-9])[0-9a-fA-F]{8,}\b                  # hash or other hexadecimal id
        | [0-9]+([.,:][0-9]+)*                                      # number, IP address or time
        """,
        RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture)]
    private static partial Regex VariablePart();

    [GeneratedRegex(@"[\s\p{Cc}]+")]
    private static partial Regex Blank();

    public static string From(ReadOnlySpan<char> message)
    {
        var text = message[..Math.Min(message.Length, MaxLength)].ToString();
        // Control characters go too: printing them could change the colours or title of a terminal.
        return Blank().Replace(VariablePart().Replace(text, "*"), " ").Trim();
    }
}
