using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UcrNext.Core;

/// <summary>One panel control a game uses, for LED-Next to light (its "lights" message).</summary>
/// <param name="Control">The panel control's id ("P1_B1").</param>
/// <param name="Kind">"button", "stick", "start" or "coin".</param>
/// <param name="Player">1-4, 0 = shared.</param>
/// <param name="Number">The button's number for its player (0 if not a numbered button).</param>
/// <param name="Label">What it does in the game ("push").</param>
public sealed record LedLight(string Control, string Kind, int Player, int Number, string Label);

/// <summary>How the lights reached LED-Next.</summary>
public enum LedNextDelivery { Pipe, Inbox }

/// <summary>
/// Sends the buttons a game uses to LED-Next (https://github.com/QROACHATHOME/LED-Next), which lights them: over its
/// front-end pipe when it runs, else as a file in its inbox (%LOCALAPPDATA%\LED-Next\inbox) that it reads when it starts.
/// LED-Next saves them as a template "UCR-Next: game" and, when the game name matches one game, as that game's lights.
/// </summary>
public static class LedNextLink
{
    public const string PipeName = "LedNext.FrontEnd";

    public static string InboxFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LED-Next", "inbox");

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private sealed record Message(string Event, string Source, string Title, string? Platform, string? ApplicationPath, long SentAtMs, IReadOnlyList<LedLight> Lights);

    /// <summary>The message as one line of JSON, the shape LED-Next's pipe reads.</summary>
    public static string ToJson(string game, string? platform, string? program, IReadOnlyList<LedLight> lights) =>
        JsonSerializer.Serialize(new Message("lights", "UCR-Next", game.Trim(),
            string.IsNullOrWhiteSpace(platform) ? null : platform.Trim(),
            string.IsNullOrWhiteSpace(program) ? null : program.Trim(),
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), lights), Json);

    /// <summary>True if LED-Next is running and listening for front ends.</summary>
    public static bool IsRunning(string pipeName = PipeName)
    {
        // Listing the pipes doesn't connect to one (opening it would use up LED-Next's waiting connection).
        try { return Directory.GetFiles(@"\\.\pipe\").Any(f => string.Equals(Path.GetFileName(f), pipeName, StringComparison.OrdinalIgnoreCase)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    /// <summary>Sends the lights: over the pipe if LED-Next answers within a moment, else into its inbox.</summary>
    public static (LedNextDelivery How, string? File) Send(string game, string? platform, string? program, IReadOnlyList<LedLight> lights,
        string pipeName = PipeName, string? inboxFolder = null)
    {
        var line = ToJson(game, platform, program, lights);
        try
        {
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.Out);
            pipe.Connect(500);
            var bytes = new UTF8Encoding(false).GetBytes(line + "\n");
            pipe.Write(bytes, 0, bytes.Length);
            pipe.Flush();
            return (LedNextDelivery.Pipe, null);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            var folder = inboxFolder ?? InboxFolder;
            Directory.CreateDirectory(folder);
            var safe = string.Concat(game.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
            if (safe.Length > 60) safe = safe[..60];
            var file = Path.Combine(folder, $"ucr-next-{DateTime.Now:yyyyMMdd-HHmmss}-{safe}.json");
            File.WriteAllText(file, line, new UTF8Encoding(false));
            return (LedNextDelivery.Inbox, file);
        }
    }
}
