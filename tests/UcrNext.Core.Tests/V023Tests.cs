using System.IO.Pipes;
using System.Text.Json;

namespace UcrNext.Core.Tests;

/// <summary>Sending the readme wizard's lit buttons to LED-Next.</summary>
public class LedNextLinkTests
{
    private static List<ReadmeMapRow> ChompRows()
    {
        var r = GameReadmeParser.Parse(GameReadmeTests.Chomp);
        return ReadmeMapper.Map(r, r.Groups.Where(g => !g.IsSystem), GameReadmeTests.IpacPanel()).Rows;
    }

    [Fact]
    public void Lights_are_the_controls_the_game_uses()
    {
        var lights = ReadmeMapper.Lights(ChompRows());
        Assert.Equal(new[] { "P1_JOY", "P1_B1", "P1_B2", "P1_COIN", "P2_JOY", "P2_B1", "P2_COIN" }, lights.Select(l => l.Control).OrderBy(c => c[1]).ThenBy(c => c.Contains("JOY") ? 0 : c.Contains("_B") ? 1 : 2).ThenBy(c => c));
        var stick = lights.Single(l => l.Control == "P1_JOY");
        Assert.Equal(("stick", 1, "stick"), (stick.Kind, stick.Player, stick.Label));
        var b2 = lights.Single(l => l.Control == "P1_B2");
        Assert.Equal(("button", 2, "push (Z)"), (b2.Kind, b2.Number, b2.Label));
        Assert.Equal("coin", lights.Single(l => l.Control == "P2_COIN").Kind);
        Assert.DoesNotContain(lights, l => l.Control is "P1_B3" or "P1_START"); // blocked, not used by the game
    }

    [Fact]
    public void Profile_keeps_the_front_end_game_name()
    {
        var r = GameReadmeParser.Parse(GameReadmeTests.Chomp);
        var p = ReadmeMapper.BuildProfile(r, "Chomp", "chomp.exe", ChompRows(), "Pac-Man Battle Royale");
        Assert.Equal(new[] { "Pac-Man Battle Royale" }, p.Games);
        Assert.Equal(new[] { "Pac-Man Battle Royale Chompionship" }, ReadmeMapper.BuildProfile(r, "Chomp", null, ChompRows()).Games);
    }

    [Fact]
    public void The_message_has_the_shape_led_next_reads()
    {
        var json = LedNextLink.ToJson("Chomp", " ", "chomp.exe", new[] { new LedLight("P1_B1", "button", 1, 1, "push") });
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal("lights", root.GetProperty("event").GetString());
        Assert.Equal("UCR-Next", root.GetProperty("source").GetString());
        Assert.Equal("Chomp", root.GetProperty("title").GetString());
        Assert.False(root.TryGetProperty("platform", out _)); // blank → left out
        Assert.Equal("chomp.exe", root.GetProperty("applicationPath").GetString());
        var light = root.GetProperty("lights")[0];
        Assert.Equal("P1_B1", light.GetProperty("control").GetString());
        Assert.Equal(1, light.GetProperty("number").GetInt32());
        Assert.DoesNotContain('\n', json);
    }

    [Fact]
    public void Without_led_next_the_lights_go_to_the_inbox()
    {
        var folder = Path.Combine(Path.GetTempPath(), "ucrnext-inbox-" + Guid.NewGuid().ToString("N"));
        try
        {
            var (how, file) = LedNextLink.Send("Pac-Man: BR", null, null, new[] { new LedLight("P1_B1", "button", 1, 1, "push") },
                pipeName: "UcrNextTest-" + Guid.NewGuid().ToString("N"), inboxFolder: folder);
            Assert.Equal(LedNextDelivery.Inbox, how);
            Assert.True(File.Exists(file));
            Assert.EndsWith("Pac-Man_ BR.json", file);
            Assert.Contains("\"event\":\"lights\"", File.ReadAllText(file!));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task With_led_next_running_the_lights_go_over_the_pipe()
    {
        var name = "UcrNextTest-" + Guid.NewGuid().ToString("N");
        using var server = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var read = Task.Run(async () =>
        {
            await server.WaitForConnectionAsync();
            using var reader = new StreamReader(server);
            return await reader.ReadLineAsync();
        });
        Assert.True(LedNextLink.IsRunning(name));
        var (how, file) = LedNextLink.Send("Chomp", "Windows", null, new[] { new LedLight("P1_B1", "button", 1, 1, "push") }, pipeName: name,
            inboxFolder: Path.Combine(Path.GetTempPath(), "ucrnext-never-" + Guid.NewGuid().ToString("N")));
        Assert.Equal(LedNextDelivery.Pipe, how);
        Assert.Null(file);
        var line = await read.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains("\"platform\":\"Windows\"", line);
        Assert.False(LedNextLink.IsRunning("UcrNextTest-none-" + Guid.NewGuid().ToString("N")));
    }
}
