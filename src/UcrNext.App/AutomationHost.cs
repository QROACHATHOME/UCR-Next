using System.Windows.Interop;
using UcrNext.Core;

namespace UcrNext.App;

/// <summary>Connects the automation API ("ucrnext api …") to the running app.</summary>
internal sealed class AutomationHost(MainViewModel vm, IControlHost control) : IAutomationHost
{
    private AppServices Services => vm.Services;

    public IControlHost Control => control;
    public string Version => typeof(AutomationHost).Assembly.GetName().Version?.ToString(3) ?? "";

    /// <summary>An open dialog may be working on the profile (press to bind, the wizards, settings).</summary>
    public string? EditBlocked => ComponentDispatcher.IsThreadModal ? "a dialog is open in UCR-Next; close it first" : null;

    public IReadOnlyList<DeviceInfo> Devices => Services.Inputs.Devices.ToList();
    public string DeviceName(string deviceId) => ProfileVm.DeviceName(deviceId);
    public IReadOnlyList<VJoyDeviceInfo> VJoyDevices => Services.VJoy.Devices;
    public IEnumerable<(InputRef Input, double Value)> ReadInputs() => Services.Inputs.ReadAll();
    public void Simulate(InputRef input, double? value) => Services.Inputs.Simulate(input, value);
    public void Watch(object viewer, bool on) => Services.Engine.SetLiveViewer(viewer, on);
    public LiveSnapshot Live() => Services.Engine.GetLiveSnapshot();
    // The engine keeps its list while mapping is off, when nothing is working.
    public IReadOnlyList<Guid> ActiveProfileIds => vm.IsMapping ? Services.Engine.ActiveProfileIds : Array.Empty<Guid>();

    public Guid? SelectedProfileId => vm.Selected?.Model.Id;
    public void SelectProfile(Guid id) => vm.Selected = Find(id);
    public void AddProfile(Profile profile) => vm.AddProfile(profile);
    public void ReplaceProfile(Profile profile) => vm.ReplaceProfile(profile);
    public void DeleteProfile(Guid id) { if (Find(id) is { } p) vm.DeleteProfile(p); }
    private ProfileVm? Find(Guid id) => vm.Profiles.FirstOrDefault(p => p.Model.Id == id);

    public void Revert() => vm.Revert();
    public bool Undo() { if (!vm.CanUndo) return false; vm.Undo(); return true; }
    public bool Redo() { if (!vm.CanRedo) return false; vm.Redo(); return true; }

    public AppSettings Settings => Services.Settings;
    public void SetDeviceSlots(List<DeviceSlot> slots) =>
        vm.ApplySlots(slots, slots.ToDictionary(s => s.Name, s => s.Name, StringComparer.OrdinalIgnoreCase), convert: false);
    public PanelLayout LoadPanel() => PanelLayout.Load(PanelLayout.PathIn(PanelLayout.FolderFor(Services.Store.Directory)));
}
