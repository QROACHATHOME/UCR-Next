using System.Text.Json;
using System.Text.Json.Nodes;

namespace UcrNext.Core.Tests;

public class ProfileListTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ucrnext-tests-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    [Theory]
    [InlineData(ProfileSort.NameAscending, "alpha,Beta,Gamma")]
    [InlineData(ProfileSort.NameDescending, "Gamma,Beta,alpha")]
    [InlineData(ProfileSort.NewestFirst, "Beta,alpha,Gamma")]
    [InlineData(ProfileSort.OldestFirst, "alpha,Gamma,Beta")]
    public void Sorts_by_name_or_creation_time(ProfileSort sort, string expected)
    {
        var day = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        var list = new List<Profile>
        {
            new() { Name = "Gamma", Created = day }, new() { Name = "Beta", Created = day.AddMinutes(1) }, new() { Name = "alpha", Created = day },
        };
        list.Sort((a, b) => ProfileListFilter.Compare(sort, a, b));
        Assert.Equal(expected, string.Join(",", list.Select(p => p.Name)));
    }

    [Theory]
    [InlineData(ProfileShow.All, "", false, false, true)]
    [InlineData(ProfileShow.On, "", true, false, true)]
    [InlineData(ProfileShow.On, "", false, false, false)]
    [InlineData(ProfileShow.Active, "", true, false, false)]
    [InlineData(ProfileShow.Active, "", true, true, true)]
    [InlineData(ProfileShow.All, " WHEEL ", false, false, true)]
    [InlineData(ProfileShow.All, "pad", true, true, false)]
    public void Filters(ProfileShow show, string find, bool on, bool active, bool shown) =>
        Assert.Equal(shown, ProfileListFilter.Matches(show, find, "Racing wheel", on, active));

    [Fact]
    public void Creation_date_survives_saving_and_old_files_use_their_own_date()
    {
        var store = new ProfileStore(_dir);
        var p = new Profile { Name = "Old" };
        store.Save(p);
        Assert.NotNull(p.Created);
        Assert.Equal(p.Created, store.Load(p.Id)!.Created);

        // A file from before the date was recorded.
        var file = Directory.GetFiles(_dir, "*.json").Single();
        var node = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        node.Remove("Created");
        File.WriteAllText(file, node.ToJsonString());
        var old = new DateTime(2025, 3, 4, 5, 6, 0);
        File.SetLastWriteTime(file, old);
        var loaded = Assert.Single(store.LoadAll());
        Assert.Equal(old, loaded.Created!.Value.LocalDateTime);
        store.Save(loaded); // replaces the file, so the date must now be in it
        Assert.Equal(old, store.Load(p.Id)!.Created!.Value.LocalDateTime);
    }

    [Fact]
    public void A_copy_gets_its_own_creation_date()
    {
        var p = new Profile { Created = DateTimeOffset.Now.AddYears(-1) };
        Assert.True(ProfileCopy.CloneAsNew(p, "x").Created > p.Created);
    }
}

public class AutomationApiTests
{
    private sealed class Host : IAutomationHost, IControlHost
    {
        public List<Profile> List { get; } = new() { new Profile { Name = "Default" }, new Profile { Name = "Racing", Enabled = false } };
        public int Saves;
        public Dictionary<InputRef, double> Inputs { get; } = new();
        public Action? OnRead;

        public IControlHost Control => this;
        public string Version => "1.2.3";
        public string? EditBlocked { get; set; }
        public IReadOnlyList<DeviceInfo> Devices { get; } = new[] { new DeviceInfo("xinput:0", "Pad", "XInput", 10, 6) };
        public string DeviceName(string id) => id;
        public IReadOnlyList<VJoyDeviceInfo> VJoyDevices { get; } = Array.Empty<VJoyDeviceInfo>();
        public IEnumerable<(InputRef Input, double Value)> ReadInputs() { OnRead?.Invoke(); return Inputs.Select(kv => (kv.Key, kv.Value)).ToList(); }
        public void Simulate(InputRef input, double? value) { }
        public void Watch(object viewer, bool on) { }
        public LiveSnapshot Live() => throw new NotSupportedException();
        public IReadOnlyList<Guid> ActiveProfileIds => IsMapping ? List.Where(p => p.Enabled).Select(p => p.Id).ToList() : new();
        public Guid? SelectedProfileId { get; private set; }
        public void SelectProfile(Guid id) => SelectedProfileId = id;
        public void AddProfile(Profile p) => List.Add(p);
        public void ReplaceProfile(Profile p) { int i = List.FindIndex(x => x.Id == p.Id); var e = List[i].Enabled; List[i] = ProfileCopy.DeepCopy(p); List[i].Enabled = e; }
        public void DeleteProfile(Guid id) => List.RemoveAll(p => p.Id == id);
        public void Revert() { }
        public bool Undo() => false;
        public bool Redo() => false;
        public AppSettings Settings { get; } = new();
        public void SetDeviceSlots(List<DeviceSlot> slots) => Settings.DeviceSlots = slots;
        public PanelLayout LoadPanel() => new();

        public bool IsMapping { get; set; }
        public IReadOnlyList<Profile> Profiles => List;
        public void SetProfileEnabled(Profile profile, bool enabled) => profile.Enabled = enabled;
        public void ReloadProfiles() { }
        public bool HasUnsavedChanges => false;
        public void SaveProfiles() => Saves++;
        public void ShowWindow() { }
        public void HideWindow() { }
        public void Quit() { }
        public IEnumerable<string> StatusLines() { yield return "status"; }
        public IReadOnlyList<string> ActiveProfileNames => Array.Empty<string>();
        public string ImportUcr(string path, bool perDevice) => "";
    }

    private readonly Host _host = new();
    private readonly AutomationApi _api;
    public AutomationApiTests() => _api = new AutomationApi(_host, run => run());

    private JsonNode? Ok(string method, string json = "{}")
    {
        var answer = JsonNode.Parse(_api.Execute($"api {method} {json}"))!;
        Assert.True((bool)answer["ok"]!, answer.ToJsonString());
        return answer["result"];
    }

    private string Error(string method, string json = "{}")
    {
        var answer = JsonNode.Parse(_api.Execute($"api {method} {json}"))!;
        Assert.False((bool)answer["ok"]!, answer.ToJsonString());
        return (string)answer["error"]!;
    }

    [Fact]
    public void Creates_a_whole_profile_in_one_call()
    {
        var r = Ok("profile.create", """
            {"Save":true,"settings":{"name":"New game","Applications":["game.exe"],"GameType":"Racing","BlockedKeys":[9],
             "Bindings":[
               {"Name":"Gas","Input":{"DeviceId":"xinput:0","Kind":"Axis","Index":1},"Output":"xbox 360 #1: RightTrigger",
                "Settings":{"TriggerFullRange":true,"Deadzone":0.1,"Curve":[{"X":0,"Y":0},{"X":1,"Y":1}]},"Group":"Pedals"},
               {"Name":"Fire","Input":{"DeviceId":"keyboard","Kind":"Button","Index":65},"Output":"Key: Space","Block":true,"Group":"pedals"}]}}
            """)!;
        var p = _host.List[^1];
        Assert.Equal("New game", p.Name);
        Assert.False(p.Enabled);
        Assert.Equal("game.exe", Assert.Single(p.Applications));
        Assert.Equal(OutputRef.Xbox(XboxAxis.RightTrigger), p.Bindings[0].Output);
        Assert.Equal(0.1, p.Bindings[0].Settings.Deadzone);
        Assert.Equal(1.0, p.Bindings[0].Settings.Sensitivity); // not given: the default
        Assert.Equal(OutputRef.Key(0x20), p.Bindings[1].Output);
        Assert.Equal(Assert.Single(p.Groups).Id, p.Bindings[1].GroupId);
        Assert.Equal(p.Groups[0].Id, p.Bindings[0].GroupId);
        Assert.Empty(r["Problems"]!.AsArray());
        Assert.Equal(1, _host.Saves);
    }

    [Fact]
    public void Update_changes_only_what_is_given_and_null_restores_the_default()
    {
        var id = _host.List[1].Id;
        Ok("profile.update", """{"Profile":"rac","Changes":{"GameType":"Racing","Games":["Daytona"],"Id":null}}""");
        Ok("binding.add", """{"Profile":"Racing","Bindings":{"Name":"A","Settings":{"Deadzone":0.2,"Invert":true}}}""");
        Ok("binding.update", """{"Profile":"Racing","Binding":"A","Changes":{"Mode":"StickPair","settings":{"deadzone":null,"Sensitivity":1.5}}}""");
        var p = _host.List[1];
        Assert.Equal(id, p.Id);
        Assert.Equal("Racing", p.GameType);
        var b = Assert.Single(p.Bindings);
        Assert.Equal((0, 1.5, true), (b.Settings.Deadzone, b.Settings.Sensitivity, b.Settings.Invert));
        Assert.Single(b.ExtraInputs); // the mode's second input, not bound yet
        Ok("profile.update", """{"Profile":"Racing","Changes":{"Games":null,"Enabled":true}}""");
        Assert.Empty(_host.List[1].Games);
        Assert.True(_host.List[1].Enabled);
        Ok("binding.delete", """{"Profile":"Racing","Binding":"A"}""");
        Assert.Empty(_host.List[1].Bindings);
    }

    [Theory]
    [InlineData("nonsense", "{}")]
    [InlineData("profile.get", "{}")]
    [InlineData("profile.get", """{"Profile":"nobody"}""")]
    [InlineData("profile.get", """{"Profile":"Racing","Extra":1}""")]
    [InlineData("profile.update", """{"Profile":"Racing","Changes":{"Nmae":"x"}}""")]
    [InlineData("profile.update", """{"Profile":"Racing","Changes":{"Name":" "}}""")]
    [InlineData("profile.update", """{"Profile":"Racing","Changes":{"Name":"x"},"Save":"maybe"}""")]
    [InlineData("profile.update", """{"Profile":"Racing","Changes":{"BlockedKeys":[999]}}""")]
    [InlineData("profile.update", """{"Profile":"Racing","Changes":{"Applications":[null]}}""")]
    [InlineData("profile.update", """{"Profile":"Racing","Changes":{"HideDevices":[null]}}""")]
    [InlineData("binding.add", """{"Profile":"Racing","Bindings":[{"Output":"Xbox 360 #9: A"}]}""")]
    [InlineData("binding.add", """{"Profile":"Racing","Bindings":[{"Output":{"Target":"Xbox360","Kind":"Button","Index":99}}]}""")]
    [InlineData("binding.add", """{"Profile":"Racing","Bindings":[{"Output":{"Target":"Xbox360","Kind":"Button","Index":1,"Device":7}}]}""")]
    [InlineData("profile.create", "{not json")]
    [InlineData("profile.list", """{"Sort":"7"}""")]
    public void Mistakes_are_errors_and_change_nothing(string method, string json)
    {
        var before = ProfileCopy.SerializeAll(_host.List);
        Assert.NotEmpty(Error(method, json));
        Assert.Equal(before, ProfileCopy.SerializeAll(_host.List));
    }

    [Fact]
    public void An_open_dialog_blocks_changes_but_not_reading()
    {
        _host.EditBlocked = "dialog";
        Assert.Equal("dialog", Error("profile.create"));
        Ok("profile.get", """{"Profile":"Racing"}""");
        Assert.Equal(2, _host.List.Count);
    }

    [Fact]
    public void Use_switches_the_others_off_and_starts_mapping()
    {
        var state = Ok("profile.use", """{"Profile":"Racing"}""")!;
        Assert.True(_host.IsMapping);
        Assert.Equal("Racing", (string)Assert.Single(state["ActiveProfiles"]!.AsArray())!);
        Assert.Equal("Racing", (string)Assert.Single(Ok("profile.list", """{"Show":"Active"}""")!.AsArray())!["Name"]!);
        Ok("mapping.set", """{"On":false}""");
        Assert.Empty(Ok("profile.list", """{"Show":"Active"}""")!.AsArray());
    }

    [Fact]
    public void Problems_are_listed()
    {
        var r = Ok("profile.create", """{"Settings":{"Bindings":[{"Name":"B","Input":{"DeviceId":"dinput:gone","Kind":"Button","Index":0},"Settings":{"Deadzone":5}}]}}""")!;
        var text = r["Problems"]!.ToJsonString();
        Assert.Contains("no output", text);
        Assert.Contains("dinput:gone", text);
        Assert.Contains("Deadzone", text);
    }

    [Fact]
    public void Schema_covers_every_saved_setting()
    {
        var schema = SettingsSchema.Build();
        void Covers(Type type, JsonObject saved)
        {
            foreach (var (name, _) in saved) Assert.NotNull(schema[type.Name]!["Settings"]![name]);
        }
        Covers(typeof(Profile), JsonSerializer.SerializeToNode(new Profile { Created = DateTimeOffset.Now })!.AsObject());
        Covers(typeof(Binding), JsonSerializer.SerializeToNode(new Binding())!.AsObject());
        Covers(typeof(AxisSettings), JsonSerializer.SerializeToNode(new AxisSettings { Curve = new() })!.AsObject());
        Assert.Equal(Enum.GetValues<BindingMode>().Length, schema["BindingMode"]!["Values"]!.AsArray().Count);
        Assert.Contains("deadzone", (string)schema["AxisSettings"]!["Settings"]!["Sensitivity"]!["About"]!);
    }

    [Fact]
    public void Every_output_offered_is_valid_and_found_by_name()
    {
        var all = OutputNames.All(new[] { new VJoyDeviceInfo(1, Enum.GetValues<VJoyAxis>(), 128, 4) }).ToList();
        Assert.All(all, o => Assert.True(ProfileJson.IsValid(o), o.ToString()));
        Assert.All(all, o => Assert.Equal(o, ProfileJson.FindOutput(OutputNames.Describe(o), all)));
    }

    [Fact]
    public void Wait_reports_the_control_that_changed()
    {
        var button = new InputRef("xinput:0", InputKind.Button, 3, "Y");
        var held = new InputRef("xinput:0", InputKind.Button, 4, "LB");
        _host.Inputs[held] = 1;
        int reads = 0;
        _host.OnRead = () => { if (++reads == 3) _host.Inputs[button] = 1; };
        var hit = Assert.Single(Ok("input.wait", """{"Seconds":5}""")!.AsArray())!;
        Assert.Equal(3, (int)hit["Input"]!["Index"]!);
        Assert.Equal("nothing was pressed", Error("input.wait", """{"Seconds":0.1}"""));
    }

    [Fact]
    public async Task Pipe_carries_long_requests_and_serves_others_meanwhile()
    {
        if (CommandPipe.Send("status", 200) is not null) return; // UCR-Next itself is running on this PC
        using var release = new ManualResetEventSlim();
        using var server = new CommandPipeServer(line => { if (line == "wait") release.Wait(5000); return line.Length.ToString(); });
        var waiting = Task.Run(() => CommandPipe.Send("wait"));
        Assert.Equal("300000", await Task.Run(() => CommandPipe.Send(new string('x', 300_000))));
        release.Set();
        Assert.Equal("4", await waiting);
    }
}
