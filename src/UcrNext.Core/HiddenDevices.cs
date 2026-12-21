namespace UcrNext.Core;

/// <summary>
/// Which devices to hide from games with HidHide (<see cref="Profile.HideDevices"/>), and the HidHide command line
/// that gets there from what UCR-Next hid before. UCR-Next only ever unhides devices it hid itself.
/// </summary>
public static class HiddenDevices
{
    /// <summary>
    /// The devices to hide right now: those of every switched-on profile while mapping is on, else none.
    /// A profile's programs list is not used: a game looks for its controllers when it starts, before it is in front.
    /// </summary>
    public static List<DeviceMatch> Wanted(IEnumerable<Profile> profiles, bool mapping)
    {
        var list = new List<DeviceMatch>();
        if (!mapping) return list;
        foreach (var p in profiles.Where(p => p.Enabled))
            foreach (var m in p.HideDevices)
                if (!list.Any(x => x.DeviceId.Equals(m.DeviceId, StringComparison.OrdinalIgnoreCase) && x.Name.Equals(m.Name, StringComparison.OrdinalIgnoreCase)))
                    list.Add(m);
        return list;
    }

    /// <summary>
    /// HidHideCLI arguments that hide <paramref name="hide"/> and unhide <paramref name="unhide"/> (device instance paths),
    /// keep <paramref name="appPath"/> on HidHide's list of programs that still see hidden devices, and switch hiding
    /// on when something is hidden. Empty when there is nothing to change.
    /// </summary>
    public static List<string> Commands(string appPath, IEnumerable<string> hide, IEnumerable<string> unhide, bool cloakOn)
    {
        var args = new List<string>();
        var h = hide.ToList();
        var u = unhide.ToList();
        if (h.Count == 0 && u.Count == 0 && !cloakOn) return args;
        if (h.Count > 0) { args.Add("--app-reg"); args.Add(appPath); }
        foreach (var d in u) { args.Add("--dev-unhide"); args.Add(d); }
        foreach (var d in h) { args.Add("--dev-hide"); args.Add(d); }
        if (cloakOn) args.Add("--cloak-on");
        return args;
    }
}
