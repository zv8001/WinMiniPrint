using System.Runtime.InteropServices;
using System.Text;

namespace WinMiniPrint;

internal static class WindowsBluetoothPicker
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SystemTime
    {
        public ushort Year;
        public ushort Month;
        public ushort DayOfWeek;
        public ushort Day;
        public ushort Hour;
        public ushort Minute;
        public ushort Second;
        public ushort Milliseconds;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct BluetoothDeviceInfo
    {
        public uint Size;
        public ulong Address;
        public uint ClassOfDevice;
        [MarshalAs(UnmanagedType.Bool)] public bool Connected;
        [MarshalAs(UnmanagedType.Bool)] public bool Remembered;
        [MarshalAs(UnmanagedType.Bool)] public bool Authenticated;
        public SystemTime LastSeen;
        public SystemTime LastUsed;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)] public string Name;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SelectDeviceParams
    {
        public uint Size;
        public uint NumberOfClasses;
        public IntPtr Classes;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Info;
        public IntPtr ParentWindow;
        [MarshalAs(UnmanagedType.Bool)] public bool ForceAuthentication;
        [MarshalAs(UnmanagedType.Bool)] public bool ShowAuthenticated;
        [MarshalAs(UnmanagedType.Bool)] public bool ShowRemembered;
        [MarshalAs(UnmanagedType.Bool)] public bool ShowUnknown;
        [MarshalAs(UnmanagedType.Bool)] public bool AddNewDeviceWizard;
        [MarshalAs(UnmanagedType.Bool)] public bool SkipServicesPage;
        public IntPtr DeviceCallback;
        public IntPtr Parameter;
        public uint NumberOfDevices;
        public IntPtr Devices;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool DeviceCallback(IntPtr parameter, ref BluetoothDeviceInfo device);

    [DllImport("bthprops.cpl", EntryPoint = "BluetoothSelectDevices", SetLastError = true,
        CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BluetoothSelectDevices(ref SelectDeviceParams parameters);

    [DllImport("bthprops.cpl", EntryPoint = "BluetoothSelectDevicesFree", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BluetoothSelectDevicesFree(ref SelectDeviceParams parameters);

    public static (string Name, string Address)? Select(IntPtr owner)
    {
        DeviceCallback callback = FilterCanonPrinters;
        var parameters = new SelectDeviceParams
        {
            Size = (uint)Marshal.SizeOf<SelectDeviceParams>(),
            Info = "Select your Canon Zoemini 2 / Ivy 2 printer.",
            ParentWindow = owner,
            ShowAuthenticated = true,
            ShowRemembered = true,
            ShowUnknown = true,
            AddNewDeviceWizard = false,
            SkipServicesPage = true,
            DeviceCallback = Marshal.GetFunctionPointerForDelegate(callback),
            NumberOfDevices = 1,
        };

        bool selected = BluetoothSelectDevices(ref parameters);
        try
        {
            if (!selected || parameters.Devices == IntPtr.Zero || parameters.NumberOfDevices == 0)
                return null;
            BluetoothDeviceInfo device = Marshal.PtrToStructure<BluetoothDeviceInfo>(parameters.Devices);
            return (string.IsNullOrWhiteSpace(device.Name) ? "Canon Mini Printer" : device.Name.Trim(),
                FormatAddress(device.Address));
        }
        finally
        {
            if (parameters.Devices != IntPtr.Zero)
                BluetoothSelectDevicesFree(ref parameters);
            GC.KeepAlive(callback);
        }
    }

    private static bool FilterCanonPrinters(IntPtr _, ref BluetoothDeviceInfo device)
    {
        string name = device.Name ?? string.Empty;
        return name.Contains("canon", StringComparison.OrdinalIgnoreCase)
            || name.Contains("mini printer", StringComparison.OrdinalIgnoreCase)
            || name.Contains("pv223", StringComparison.OrdinalIgnoreCase)
            || name.Contains("ivy 2", StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatAddress(ulong address)
    {
        var builder = new StringBuilder(17);
        for (int i = 5; i >= 0; i--)
        {
            if (builder.Length != 0) builder.Append(':');
            builder.Append(((address >> (i * 8)) & 0xFF).ToString("X2"));
        }
        return builder.ToString();
    }
}
