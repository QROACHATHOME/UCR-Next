namespace UcrNext.Core;

/// <summary>
/// Which of the two identical programs Windows starts at logon. Scripts and frontends made for the
/// original UCR may look for a running UCR.exe, and start it again if they only find UCR-Next.exe.
/// </summary>
public static class StartProgram
{
    public const string UcrNext = "UCR-Next.exe";
    public const string Ucr = "UCR.exe";

    /// <summary>What the user typed ("ucr", "UCR-Next.exe", …) as one of the two names, or null.</summary>
    public static string? Parse(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "ucr" or "ucr.exe" => Ucr,
        "ucr-next" or "ucr-next.exe" or "ucrnext" => UcrNext,
        _ => null,
    };

    /// <summary>The program a start command runs (a Run key value, or a task's bare path), or null if it is neither.</summary>
    public static string? FromCommand(string? command)
    {
        string path = ExePath(command);
        return Parse(path[(path.LastIndexOf('\\') + 1)..]);
    }

    /// <summary>The path in a start command: up to the closing quote, or up to ".exe" if it isn't quoted.</summary>
    public static string ExePath(string? command)
    {
        string c = command?.Trim() ?? "";
        if (c.StartsWith('"')) return c[1..].Split('"')[0];
        int end = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return end < 0 ? c : c[..(end + 4)];
    }

    /// <summary>The command in a Task Scheduler definition ("schtasks /Query /XML"), or null.</summary>
    public static string? TaskCommand(string xml)
    {
        const string open = "<Command>", close = "</Command>";
        int a = xml.IndexOf(open, StringComparison.Ordinal);
        int b = a < 0 ? -1 : xml.IndexOf(close, a, StringComparison.Ordinal);
        return b < 0 ? null : System.Net.WebUtility.HtmlDecode(xml[(a + open.Length)..b]).Trim();
    }
}
