namespace TinyHands;

internal enum CommandVerb { Unknown, On, Off, Toggle, Clear, Quit, Style, Sound, Pen, Hello, DebugHangRender, DebugHangUi }

/// A command from a tinyhands:// link, the command line or the command pipe. Only the fixed
/// verbs below are recognised; anything else parses as Unknown and is ignored.
internal readonly record struct Command(CommandVerb Verb, string? Arg = null)
{
    public const int MaxLength = 512;

    public static Command Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > MaxLength)
        {
            return new Command(CommandVerb.Unknown);
        }
        var text = raw.Trim();
        if (text.Any(char.IsControl)) // a line break could fake a line in the log
        {
            return new Command(CommandVerb.Unknown);
        }
        foreach (var prefix in new[] { "tinyhands://", "tinyhands:" })
        {
            if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                text = text[prefix.Length..];
                break;
            }
        }
        var parts = text.Trim('/').ToLowerInvariant().Split('/', StringSplitOptions.RemoveEmptyEntries);
        string? arg = parts.Length > 1 ? parts[1] : null;
        return parts.FirstOrDefault() switch
        {
            "on" => new Command(CommandVerb.On),
            "off" => new Command(CommandVerb.Off),
            "toggle" => new Command(CommandVerb.Toggle),
            "clear" => new Command(CommandVerb.Clear),
            "quit" => new Command(CommandVerb.Quit),
            "hello" => new Command(CommandVerb.Hello),
            "style" when arg != null => new Command(CommandVerb.Style, arg),
            "sound" when arg is "on" or "off" or "toggle" => new Command(CommandVerb.Sound, arg),
            "pen" when arg is "line" or "highlighter" or "toggle" => new Command(CommandVerb.Pen, arg),
            "debug-hang-render" => new Command(CommandVerb.DebugHangRender),
            "debug-hang-ui" => new Command(CommandVerb.DebugHangUi),
            _ => new Command(CommandVerb.Unknown),
        };
    }

    public override string ToString() => Arg == null ? Verb.ToString() : $"{Verb}/{Arg}";
}
