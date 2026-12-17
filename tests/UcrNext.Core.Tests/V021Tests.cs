using System.Text.Json;

namespace UcrNext.Core.Tests;

/// <summary>Per-profile blocked keys (the keyboard view).</summary>
public class BlockedKeysTests
{
    private static InputRef Key(int vk) => new(MappingEngine.KeyboardDevice, InputKind.Button, vk);

    [Fact]
    public void A_profiles_blocked_keys_are_blocked_only_while_it_is_active_and_mapping_is_on()
    {
        var engine = new MappingEngine(new FakeInput(), new FakeKm(), null);
        engine.SetProfiles(new[] { new Profile { Name = "MAME", Applications = { "mame.exe" }, BlockedKeys = { 0x09, 0x35 } } });

        engine.SetActive(true);
        engine.ForegroundApp = "notepad.exe"; engine.Tick();
        Assert.False(engine.IsBlocked(Key(0x09)));

        engine.ForegroundApp = "mame.exe"; engine.Tick();
        Assert.True(engine.HasBlocks);
        Assert.True(engine.IsBlocked(Key(0x09)));   // Tab
        Assert.True(engine.IsBlocked(Key(0x35)));   // 5
        Assert.False(engine.IsBlocked(Key(0x36)));
        Assert.False(engine.IsBlocked(new InputRef("rawkbd:1234:5678@x", InputKind.Button, 0x09))); // any keyboard only

        engine.SetActive(false);
        Assert.False(engine.IsBlocked(Key(0x09)));
    }

    [Fact]
    public void Disabled_profiles_block_nothing()
    {
        var engine = new MappingEngine(new FakeInput(), new FakeKm(), null);
        engine.SetProfiles(new[] { new Profile { Enabled = false, BlockedKeys = { 0x41 } } });
        engine.SetActive(true);
        Assert.False(engine.IsBlocked(Key(0x41)));
    }

    [Fact]
    public void Blocked_keys_combine_with_bindings_that_block()
    {
        var engine = new MappingEngine(new FakeInput(), new FakeKm(), null);
        engine.SetProfiles(new[]
        {
            new Profile { BlockedKeys = { 0x41 }, Bindings = { new Binding { Input = Key(0x31), Output = OutputRef.Key(0x0D), Block = true } } },
            new Profile { BlockedKeys = { 0x42 } },
        });
        engine.SetActive(true);
        Assert.True(engine.IsBlocked(Key(0x41)));
        Assert.True(engine.IsBlocked(Key(0x42)));
        Assert.True(engine.IsBlocked(Key(0x31)));
        Assert.Equal(3, engine.BlockedInputs.Count);
    }

    [Fact]
    public void Pause_is_never_blocked_so_the_emergency_stop_works()
    {
        var engine = new MappingEngine(new FakeInput(), new FakeKm(), null);
        engine.SetProfiles(new[] { new Profile { BlockedKeys = { 0x13, 0x03, 0x00, 300, 0x41 } } });
        engine.SetActive(true);
        Assert.False(engine.IsBlocked(Key(0x13)));
        Assert.False(engine.IsBlocked(Key(0x03)));
        Assert.True(engine.IsBlocked(Key(0x41)));
        Assert.Single(engine.BlockedInputs);
    }

    [Fact]
    public void A_swapped_key_still_sends_its_replacement()
    {
        // "1 → Enter, blocked": the panel's 1 is swallowed by the hook, the engine sends Enter.
        var input = new KeyboardInput { Down = { 0x31 } }; // the hook still sees a key it swallows
        var km = new FakeKm();
        var engine = new MappingEngine(input, km, null);
        engine.SetProfiles(new[] { new Profile { Bindings = { new Binding { Input = Key(0x31), Output = OutputRef.Key(0x0D), Block = true } } } });
        engine.SetActive(true);
        engine.Tick();
        Assert.True(engine.IsBlocked(Key(0x31)));
        Assert.Equal(new[] { "key 13 down" }, km.Events);
    }

    [Fact]
    public void Blocked_keys_are_saved_with_the_profile()
    {
        var p = new Profile { Name = "x", BlockedKeys = { 0x09, 0x1B } };
        var copy = JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(p))!;
        Assert.Equal(new[] { 0x09, 0x1B }, copy.BlockedKeys);
        Assert.Empty(JsonSerializer.Deserialize<Profile>("{\"Name\":\"old\"}")!.BlockedKeys); // older profiles
    }

    [Fact]
    public void Blocked_keys_are_part_of_the_edit_key_so_they_count_as_unsaved_changes()
    {
        var p = new Profile { Name = "x" };
        string before = ProfileCopy.EditKey(p);
        p.BlockedKeys.Add(0x41);
        Assert.NotEqual(before, ProfileCopy.EditKey(p));
    }
}

internal sealed class KeyboardInput : IInputSource
{
    public HashSet<int> Down { get; } = new();

    public bool TryRead(InputRef input, out double value)
    {
        value = input.DeviceId == MappingEngine.KeyboardDevice && Down.Contains(input.Index) ? 1 : 0;
        return input.DeviceId == MappingEngine.KeyboardDevice;
    }
}
