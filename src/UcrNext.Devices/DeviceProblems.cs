using System.Runtime.InteropServices;
using System.Text;

namespace UcrNext.Devices;

/// <summary>A connected USB or HID device that Windows marks as having a problem (Device Manager's yellow mark).</summary>
public sealed record DeviceProblem(string Name, string InstanceId, int Code, string Meaning, string Advice);

/// <summary>Reads Device Manager's problem codes for connected USB and HID devices.</summary>
public static class DeviceProblems
{
    public static IReadOnlyList<DeviceProblem> Find()
    {
        var list = new List<DeviceProblem>();
        IntPtr set = SetupDiGetClassDevsW(IntPtr.Zero, null, IntPtr.Zero, DIGCF_ALLCLASSES | DIGCF_PRESENT);
        if (set == INVALID_HANDLE) return list;
        try
        {
            var info = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
            for (uint i = 0; SetupDiEnumDeviceInfo(set, i, ref info); i++)
            {
                if (CM_Get_DevNode_Status(out uint status, out uint problem, info.DevInst, 0) != 0) continue;
                if ((status & DN_HAS_PROBLEM) == 0 || problem == 0) continue;
                string id = InstanceId(info.DevInst);
                if (!IsInputRelated(id)) continue;
                if (problem == CM_PROB_DISABLED) continue; // switched off on purpose
                string name = Property(set, ref info, SPDRP_FRIENDLYNAME) ?? Property(set, ref info, SPDRP_DEVICEDESC) ?? id;
                var (meaning, advice) = Explain((int)problem);
                list.Add(new DeviceProblem(name, id, (int)problem, meaning, advice));
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return list;
    }

    /// <summary>USB and HID devices (controllers, encoders, hubs), not every device in the PC.</summary>
    public static bool IsInputRelated(string instanceId) =>
        instanceId.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase) ||
        instanceId.StartsWith("HID\\", StringComparison.OrdinalIgnoreCase) ||
        (!instanceId.StartsWith("USBSTOR\\", StringComparison.OrdinalIgnoreCase) && instanceId.Contains("VID_", StringComparison.OrdinalIgnoreCase));

    /// <summary>Plain-language meaning and what to do, for the common problem codes.</summary>
    public static (string Meaning, string Advice) Explain(int code) => code switch
    {
        43 => ("Windows stopped it because it reported problems (code 43). On USB this is usually \"Device Descriptor Request Failed\".",
               "Unplug it and plug it into another USB port, preferably on the PC itself rather than a hub. Try another cable. If it keeps coming back, the device or its USB lead is failing."),
        10 => ("The device can't start (code 10).",
               "Unplug and replug it. If it stays, reinstall its driver in Device Manager or try another USB port."),
        28 => ("No driver is installed for it (code 28).",
               "Install the driver from the device maker, or let Windows Update look for one in Device Manager."),
        18 or 3 or 39 or 31 or 37 or 52 => ($"Its driver didn't load properly (code {code}).",
               "Reinstall the device's driver (Device Manager → Uninstall device, then unplug and replug it)."),
        24 => ("It is not fully present or is missing a driver (code 24).", "Unplug it, wait a few seconds and plug it back in."),
        12 => ("It doesn't have enough resources (code 12).", "Try another USB port; too many devices may share one controller."),
        19 or 32 => ($"Its configuration in Windows is damaged or set to off (code {code}).", "Uninstall the device in Device Manager, then unplug and replug it."),
        21 or 47 => ($"Windows is removing it or it was prepared for removal (code {code}).", "Unplug it and plug it back in."),
        _ => ($"Device Manager reports problem code {code}.", "Open Device Manager, find the device with the yellow mark and check its status."),
    };

    private static string InstanceId(uint devInst)
    {
        var sb = new StringBuilder(512);
        return CM_Get_Device_IDW(devInst, sb, sb.Capacity, 0) == 0 ? sb.ToString() : "";
    }

    private static string? Property(IntPtr set, ref SP_DEVINFO_DATA info, uint prop)
    {
        var buf = new byte[1024];
        if (!SetupDiGetDeviceRegistryPropertyW(set, ref info, prop, out _, buf, (uint)buf.Length, out uint size)) return null;
        var s = Encoding.Unicode.GetString(buf, 0, (int)Math.Min(size, (uint)buf.Length)).TrimEnd('\0');
        return s.Length == 0 ? null : s;
    }

    private const uint DIGCF_PRESENT = 0x2, DIGCF_ALLCLASSES = 0x4;
    private const uint DN_HAS_PROBLEM = 0x400, CM_PROB_DISABLED = 22;
    private const uint SPDRP_DEVICEDESC = 0x0, SPDRP_FRIENDLYNAME = 0xC;
    private static readonly IntPtr INVALID_HANDLE = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA
    {
        public uint cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(IntPtr classGuid, string? enumerator, IntPtr parent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref SP_DEVINFO_DATA data);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceRegistryPropertyW(IntPtr set, ref SP_DEVINFO_DATA data, uint property, out uint regType, byte[] buffer, uint size, out uint required);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_DevNode_Status(out uint status, out uint problem, uint devInst, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_IDW(uint devInst, StringBuilder buffer, int length, uint flags);
}
