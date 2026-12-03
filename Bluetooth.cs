using System.Runtime.InteropServices;
using Windows.Devices.Enumeration;
using Windows.Devices.Enumeration.Pnp;
using Windows.Devices.Radios;

namespace Doca;

/// <summary>A paired device. LeId is set for Bluetooth LE devices, which come from WinRT instead of bthprops.</summary>
internal sealed record BtDevice(ulong Address, string Name, uint ClassOfDevice, bool Connected, int? Battery, string? LeId = null)
{
    public string AddressHex => Address.ToString("x12");
    public bool IsLowEnergy => LeId != null;
    public int MajorClass => (int)((ClassOfDevice >> 8) & 0x1F);
    public int MinorClass => (int)((ClassOfDevice >> 2) & 0x3F);
    public bool IsAudio => MajorClass == 4;

    public string Glyph => MajorClass switch
    {
        4 => MinorClass is 5 or 7 ? "" : "", // loudspeaker / portable audio vs. headset/headphones
        5 => (MinorClass & 0x10) != 0 ? "" : (MinorClass & 0x20) != 0 ? "" : "", // keyboard / mouse / gamepad
        2 => "",
        1 => "",
        _ => "",
    };
}

/// <summary>
/// Bluetooth for the menu bar: radio on/off (WinRT Radios), paired devices (bthprops), and
/// connect/disconnect of audio devices through the same KS "one-shot reconnect" request
/// Windows' own Sound flyout uses.
/// </summary>
internal static class Bluetooth
{
    #region Radios (Bluetooth and Wi-Fi on/off)

    private static Radio? btRadio, wifiRadio;
    private static bool radiosLoaded;

    public static async Task LoadRadiosAsync()
    {
        if (radiosLoaded) return;
        try
        {
            await Radio.RequestAccessAsync();
            foreach (var r in await Radio.GetRadiosAsync())
            {
                if (r.Kind == RadioKind.Bluetooth) btRadio ??= r;
                if (r.Kind == RadioKind.WiFi) wifiRadio ??= r;
            }
        }
        catch (Exception ex) { App.Log(ex); }
        radiosLoaded = true;
    }

    public static bool HasAdapter => btRadio != null;
    public static bool IsOn => btRadio?.State == RadioState.On;
    public static bool HasWifiRadio => wifiRadio != null;
    public static bool WifiOn => wifiRadio?.State == RadioState.On;

    public static async Task<bool> SetOnAsync(bool on) => await SetRadioAsync(btRadio, on);
    public static async Task<bool> SetWifiOnAsync(bool on) => await SetRadioAsync(wifiRadio, on);

    private static async Task<bool> SetRadioAsync(Radio? r, bool on)
    {
        if (r == null) return false;
        try { return await r.SetStateAsync(on ? RadioState.On : RadioState.Off) == RadioAccessStatus.Allowed; }
        catch (Exception ex) { App.Log(ex); return false; }
    }

    #endregion

    #region Paired devices

    [StructLayout(LayoutKind.Sequential)]
    private struct SEARCH_PARAMS
    {
        public int dwSize;
        [MarshalAs(UnmanagedType.Bool)] public bool fReturnAuthenticated, fReturnRemembered, fReturnUnknown, fReturnConnected, fIssueInquiry;
        public byte cTimeoutMultiplier;
        public IntPtr hRadio;
    }

    [StructLayout(LayoutKind.Sequential)] private struct SYSTEMTIME { public ushort a, b, c, d, e, f, g, h; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVICE_INFO
    {
        public int dwSize;
        public ulong Address;
        public uint ulClassofDevice;
        [MarshalAs(UnmanagedType.Bool)] public bool fConnected, fRemembered, fAuthenticated;
        public SYSTEMTIME stLastSeen, stLastUsed;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)] public string szName;
    }

    [DllImport("bthprops.cpl")] private static extern IntPtr BluetoothFindFirstDevice(ref SEARCH_PARAMS p, ref DEVICE_INFO info);
    [DllImport("bthprops.cpl")] private static extern bool BluetoothFindNextDevice(IntPtr find, ref DEVICE_INFO info);
    [DllImport("bthprops.cpl")] private static extern bool BluetoothFindDeviceClose(IntPtr find);

    private static Dictionary<string, int> battery = new();

    /// <summary>Paired devices, connected first. Local query only (no radio inquiry), so it is fast.</summary>
    public static List<BtDevice> Devices()
    {
        var list = new List<BtDevice>();
        try
        {
            var p = new SEARCH_PARAMS
            {
                dwSize = Marshal.SizeOf<SEARCH_PARAMS>(),
                fReturnAuthenticated = true, fReturnRemembered = true, fReturnConnected = true,
            };
            var info = new DEVICE_INFO { dwSize = Marshal.SizeOf<DEVICE_INFO>() };
            IntPtr find = BluetoothFindFirstDevice(ref p, ref info);
            if (find == IntPtr.Zero) return list;
            do
            {
                if (info.fRemembered || info.fAuthenticated)
                {
                    var hex = info.Address.ToString("x12");
                    list.Add(new BtDevice(info.Address, info.szName, info.ulClassofDevice, info.fConnected,
                        battery.TryGetValue(hex, out var b) ? b : null));
                }
                info = new DEVICE_INFO { dwSize = Marshal.SizeOf<DEVICE_INFO>() };
            } while (BluetoothFindNextDevice(find, ref info));
            BluetoothFindDeviceClose(find);
        }
        catch (DllNotFoundException) { }
        catch (Exception ex) { App.Log(ex); }
        // LE devices (BLE keyboards, mice…) are invisible to bthprops. A device that speaks both shows up
        // in both lists (the Echo Dot has an LE node), so the classic entry wins.
        foreach (var le in leDevices)
            if (!list.Any(d => d.Name.Equals(le.Name, StringComparison.OrdinalIgnoreCase))) list.Add(le);
        return list.OrderByDescending(d => d.Connected).ThenBy(d => d.Name).ToList();
    }

    private static List<BtDevice> leDevices = new();
    private const string LeProtocol = "{bb7bb05e-5972-42b5-94fc-76eaa7084d49}";

    /// <summary>Paired Bluetooth LE devices, cached for <see cref="Devices"/> (an async WinRT query, so it is refreshed apart).</summary>
    public static async Task RefreshLowEnergyAsync()
    {
        var result = new List<BtDevice>();
        try
        {
            string q = $"System.Devices.Aep.ProtocolId:=\"{LeProtocol}\" AND System.Devices.Aep.IsPaired:=System.StructuredQueryType.Boolean#True";
            var all = await DeviceInformation.FindAllAsync(q, new[] { "System.Devices.Aep.IsConnected", "System.Devices.Aep.DeviceAddress" }, DeviceInformationKind.AssociationEndpoint);
            foreach (var d in all)
            {
                if (string.IsNullOrWhiteSpace(d.Name)) continue;
                bool connected = d.Properties.TryGetValue("System.Devices.Aep.IsConnected", out var c) && c is true;
                ulong addr = 0;
                if (d.Properties.TryGetValue("System.Devices.Aep.DeviceAddress", out var a) && a is string s)
                    ulong.TryParse(s.Replace(":", ""), System.Globalization.NumberStyles.HexNumber, null, out addr);
                result.Add(new BtDevice(addr, d.Name, 0, connected, battery.TryGetValue(addr.ToString("x12"), out var b) ? b : null, d.Id));
            }
        }
        catch (Exception ex) { App.Log(ex); }
        leDevices = result;
    }

    /// <summary>Battery level published by connected devices (Windows 11 "{104EA319…} 2" property).</summary>
    public static async Task RefreshBatteryAsync()
    {
        const string BatteryKey = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
        var result = new Dictionary<string, int>();
        try
        {
            var objs = await PnpObject.FindAllAsync(PnpObjectType.Device, new[] { BatteryKey, "System.Devices.DeviceInstanceId" },
                "System.Devices.ClassGuid:=\"{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}\"");
            foreach (var o in objs)
            {
                if (!o.Properties.TryGetValue(BatteryKey, out var v) || v is not byte) continue;
                byte level = (byte)v;
                var id = (o.Properties.TryGetValue("System.Devices.DeviceInstanceId", out var i) ? i as string : null) ?? o.Id;
                var m = System.Text.RegularExpressions.Regex.Match(id.ToLowerInvariant(), "([0-9a-f]{12})");
                if (m.Success) result[m.Groups[1].Value] = level;
            }
        }
        catch (Exception ex) { App.Log(ex); }
        battery = result;
    }

    #endregion

    #region Connect / disconnect audio devices (KSPROPERTY_ONESHOT_RECONNECT / DISCONNECT)

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    }

    [ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDeviceTopology
    {
        [PreserveSig] int GetConnectorCount(out uint count);
        [PreserveSig] int GetConnector(uint index, out IConnector connector);
    }

    [ComImport, Guid("9c2c4058-23f5-41de-877a-df3af236a09e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IConnector
    {
        [PreserveSig] int GetType(out int type);
        [PreserveSig] int GetDataFlow(out int flow);
        [PreserveSig] int ConnectTo(IConnector other);
        [PreserveSig] int Disconnect();
        [PreserveSig] int IsConnected(out bool connected);
        [PreserveSig] int GetConnectedTo(out IConnector other);
        [PreserveSig] int GetConnectorIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IKsControl
    {
        [PreserveSig] int KsProperty(ref KSPROPERTY property, uint propertyLength, IntPtr data, uint dataLength, out uint returned);
    }

    [StructLayout(LayoutKind.Sequential)] private struct KSPROPERTY { public Guid Set; public uint Id; public uint Flags; }

    private static readonly Guid KSPROPSETID_BtAudio = new("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D");

    /// <summary>Asks the Bluetooth audio driver to (re)connect or disconnect the device. Returns false when no audio endpoint matched.</summary>
    public static bool SetAudioConnected(BtDevice device, bool connect)
    {
        bool sent = false;
        try
        {
            // Not `new` of a [ComImport] class: the enumerator is a process-wide singleton and Audio.cs
            // keeps one alive, so the runtime hands back its cached wrapper typed as Audio's own
            // MMDeviceEnumerator class and the cast throws InvalidCastException ("X to X").
            var en = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"))!)!;
            if (en.EnumAudioEndpoints(2 /* eAll */, 0xF /* all states: disconnected ones are "unplugged" */, out var col) != 0) return false;
            col.GetCount(out uint n);
            var topoIid = typeof(IDeviceTopology).GUID;
            var ksIid = typeof(IKsControl).GUID;
            var done = new HashSet<string>();
            for (uint i = 0; i < n; i++)
            {
                if (col.Item(i, out var endpoint) != 0) continue;
                if (endpoint.Activate(ref topoIid, 23, IntPtr.Zero, out object t) != 0) continue;
                var topo = (IDeviceTopology)t;
                if (topo.GetConnector(0, out var connector) != 0) continue;
                if (connector.GetDeviceIdConnectedTo(out string filterId) != 0) continue;
                // The KS filter id of a Bluetooth endpoint embeds the device address.
                string id = filterId.ToLowerInvariant();
                if (!id.Contains("bth") || !id.Contains(device.AddressHex) || !done.Add(id)) continue;
                if (en.GetDevice(filterId, out var filter) != 0) continue;
                if (filter.Activate(ref ksIid, 23, IntPtr.Zero, out object k) != 0) continue;
                var prop = new KSPROPERTY { Set = KSPROPSETID_BtAudio, Id = connect ? 0u : 1u, Flags = 1 /* KSPROPERTY_TYPE_GET */ };
                ((IKsControl)k).KsProperty(ref prop, (uint)Marshal.SizeOf<KSPROPERTY>(), IntPtr.Zero, 0, out _);
                sent = true;
            }
        }
        catch (Exception ex) { App.Log(ex); }
        return sent;
    }

    #endregion

    #region Connect / disconnect / forget any classic device

    [StructLayout(LayoutKind.Sequential)] private struct FIND_RADIO_PARAMS { public int dwSize; }

    [DllImport("bthprops.cpl")] private static extern int BluetoothEnumerateInstalledServices(IntPtr radio, ref DEVICE_INFO info, ref int count, [Out] Guid[] services);
    [DllImport("bthprops.cpl")] private static extern int BluetoothSetServiceState(IntPtr radio, ref DEVICE_INFO info, ref Guid service, int flags);
    [DllImport("bthprops.cpl")] private static extern int BluetoothRemoveDevice(ref ulong address);
    [DllImport("bthprops.cpl")] private static extern IntPtr BluetoothFindFirstRadio(ref FIND_RADIO_PARAMS p, out IntPtr radio);
    [DllImport("bthprops.cpl")] private static extern bool BluetoothFindRadioClose(IntPtr find);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(IntPtr device, uint code, ref ulong input, int inputSize, IntPtr output, int outputSize, out int returned, IntPtr overlapped);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);

    private const uint IOCTL_BTH_DISCONNECT_DEVICE = 0x41000C; // CTL_CODE(FILE_DEVICE_BLUETOOTH, 3, METHOD_BUFFERED, FILE_ANY_ACCESS)

    // Profiles whose driver, when (re)installed, makes Windows page the device and open the link:
    // A2DP sink, Hands-Free, Headset, HID.
    private static readonly Guid[] ConnectingServices =
    {
        new("0000110B-0000-1000-8000-00805F9B34FB"), new("0000111E-0000-1000-8000-00805F9B34FB"),
        new("00001108-0000-1000-8000-00805F9B34FB"), new("00001124-0000-1000-8000-00805F9B34FB"),
    };

    /// <summary>
    /// Connects or disconnects a paired device without Windows' Settings. Audio devices first try the KS
    /// one-shot request (instant, what the Sound flyout does); otherwise connecting turns the device's
    /// profiles off and on again, which is how Settings' own "Connect" reaches devices that have no audio
    /// endpoint yet (endpoint missing, keyboards…), and disconnecting drops the link at the radio.
    /// </summary>
    public static async Task<bool> ConnectAsync(BtDevice d, bool connect)
    {
        if (d.IsLowEnergy) return false;
        if (d.IsAudio && SetAudioConnected(d, connect)) return true;
        return await Task.Run(() => connect ? CycleServices(d.Address) : DropLink(d.Address));
    }

    private static DEVICE_INFO? Find(ulong address)
    {
        var p = new SEARCH_PARAMS { dwSize = Marshal.SizeOf<SEARCH_PARAMS>(), fReturnAuthenticated = true, fReturnRemembered = true, fReturnConnected = true };
        var info = new DEVICE_INFO { dwSize = Marshal.SizeOf<DEVICE_INFO>() };
        IntPtr find = BluetoothFindFirstDevice(ref p, ref info);
        if (find == IntPtr.Zero) return null;
        try
        {
            do
            {
                if (info.Address == address) return info;
                info = new DEVICE_INFO { dwSize = Marshal.SizeOf<DEVICE_INFO>() };
            } while (BluetoothFindNextDevice(find, ref info));
        }
        finally { BluetoothFindDeviceClose(find); }
        return null;
    }

    private static bool CycleServices(ulong address)
    {
        try
        {
            if (Find(address) is not DEVICE_INFO info) return false;
            int count = 32;
            var services = new Guid[count];
            if (BluetoothEnumerateInstalledServices(IntPtr.Zero, ref info, ref count, services) != 0) return false;
            var cycle = services.Take(count).Where(ConnectingServices.Contains).ToList();
            bool ok = false;
            foreach (var s in cycle)
            {
                var g = s;
                int off = BluetoothSetServiceState(IntPtr.Zero, ref info, ref g, 0 /* DISABLE */);
                int on = BluetoothSetServiceState(IntPtr.Zero, ref info, ref g, 1 /* ENABLE */);
                if (on == 0) ok = true;
                else App.Log(new Exception($"BluetoothSetServiceState {s} {info.szName}: off={off} on={on}"));
            }
            return ok;
        }
        catch (Exception ex) { App.Log(ex); return false; }
    }

    private static bool DropLink(ulong address)
    {
        try
        {
            var p = new FIND_RADIO_PARAMS { dwSize = Marshal.SizeOf<FIND_RADIO_PARAMS>() };
            IntPtr find = BluetoothFindFirstRadio(ref p, out IntPtr radio);
            if (find == IntPtr.Zero) return false;
            BluetoothFindRadioClose(find);
            try
            {
                ulong a = address;
                if (DeviceIoControl(radio, IOCTL_BTH_DISCONNECT_DEVICE, ref a, sizeof(ulong), IntPtr.Zero, 0, out _, IntPtr.Zero)) return true;
                App.Log(new Exception($"IOCTL_BTH_DISCONNECT_DEVICE: {Marshal.GetLastWin32Error()}"));
                return false;
            }
            finally { CloseHandle(radio); }
        }
        catch (Exception ex) { App.Log(ex); return false; }
    }

    /// <summary>Removes the pairing (Settings' "Remove device").</summary>
    public static async Task<bool> ForgetAsync(BtDevice d)
    {
        try
        {
            if (d.LeId != null)
            {
                var info = await DeviceInformation.CreateFromIdAsync(d.LeId);
                var r = await info.Pairing.UnpairAsync();
                return r.Status is DeviceUnpairingResultStatus.Unpaired or DeviceUnpairingResultStatus.AlreadyUnpaired;
            }
            ulong a = d.Address;
            return await Task.Run(() => BluetoothRemoveDevice(ref a) == 0);
        }
        catch (Exception ex) { App.Log(ex); return false; }
    }

    #endregion

    #region Pairing new devices

    public enum PairPrompt { Confirm, ShowPin, ComparePin, EnterPin }

    /// <summary>
    /// Pairs through WinRT custom pairing, so no Windows dialog shows up: ask answers the device's request
    /// (true + optional PIN accepts). It is called on a thread pool thread.
    /// </summary>
    public static async Task<string?> PairAsync(string id, Func<PairPrompt, string, Task<(bool ok, string? pin)>> ask)
    {
        try
        {
            var info = await DeviceInformation.CreateFromIdAsync(id);
            var custom = info.Pairing.Custom;
            async void OnRequest(DeviceInformationCustomPairing _, DevicePairingRequestedEventArgs e)
            {
                var deferral = e.GetDeferral();
                try
                {
                    var prompt = e.PairingKind switch
                    {
                        DevicePairingKinds.DisplayPin => PairPrompt.ShowPin,
                        DevicePairingKinds.ConfirmPinMatch => PairPrompt.ComparePin,
                        DevicePairingKinds.ProvidePin => PairPrompt.EnterPin,
                        _ => PairPrompt.Confirm,
                    };
                    var (ok, pin) = await ask(prompt, e.Pin ?? "");
                    if (ok)
                    {
                        if (prompt == PairPrompt.EnterPin) e.Accept(pin ?? "");
                        else e.Accept();
                    }
                }
                catch (Exception ex) { App.Log(ex); }
                finally { deferral.Complete(); }
            }
            custom.PairingRequested += OnRequest;
            try
            {
                var kinds = DevicePairingKinds.ConfirmOnly | DevicePairingKinds.DisplayPin | DevicePairingKinds.ConfirmPinMatch | DevicePairingKinds.ProvidePin;
                var r = await custom.PairAsync(kinds, DevicePairingProtectionLevel.Default);
                return r.Status switch
                {
                    DevicePairingResultStatus.Paired or DevicePairingResultStatus.AlreadyPaired => null,
                    DevicePairingResultStatus.AuthenticationTimeout => "O tempo para confirmar acabou.",
                    DevicePairingResultStatus.PairingCanceled or DevicePairingResultStatus.RejectedByHandler => "Pareamento cancelado.",
                    DevicePairingResultStatus.AuthenticationFailure or DevicePairingResultStatus.Failed => "O dispositivo recusou o código.",
                    DevicePairingResultStatus.ConnectionRejected or DevicePairingResultStatus.NoSupportedProfiles => "O dispositivo recusou a conexão.",
                    DevicePairingResultStatus.NotReadyToPair or DevicePairingResultStatus.HardwareFailure => "O dispositivo não está em modo de pareamento.",
                    _ => $"Não foi possível parear ({r.Status}).",
                };
            }
            finally { custom.PairingRequested -= OnRequest; }
        }
        catch (Exception ex) { App.Log(ex); return "Não foi possível parear."; }
    }

    #endregion
}

internal sealed record BtFound(string Id, string Name, bool LowEnergy);

/// <summary>
/// Looks for unpaired devices nearby (classic and LE) while alive. An unpaired-AEP watcher makes Windows
/// run an inquiry/LE scan, like Settings' "Add device". Events arrive on a thread pool thread.
/// </summary>
internal sealed class BtScanner : IDisposable
{
    private const string ClassicProtocol = "{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}", LeProtocol = "{bb7bb05e-5972-42b5-94fc-76eaa7084d49}";
    private readonly DeviceWatcher watcher;
    private readonly Dictionary<string, DeviceInformation> seen = new();

    /// <summary>Raised with the current list of named devices whenever it changes.</summary>
    public event Action<List<BtFound>>? Changed;

    public BtScanner()
    {
        string q = $"(System.Devices.Aep.ProtocolId:=\"{ClassicProtocol}\" OR System.Devices.Aep.ProtocolId:=\"{LeProtocol}\")" +
                   " AND System.Devices.Aep.IsPaired:=System.StructuredQueryType.Boolean#False";
        watcher = DeviceInformation.CreateWatcher(q, new[] { "System.Devices.Aep.ProtocolId" }, DeviceInformationKind.AssociationEndpoint);
        watcher.Added += (_, d) => { lock (seen) seen[d.Id] = d; Raise(); };
        // LE advertisements often name the device only in a later update.
        watcher.Updated += (_, u) => { lock (seen) { if (seen.TryGetValue(u.Id, out var d)) d.Update(u); } Raise(); };
        watcher.Removed += (_, u) => { lock (seen) seen.Remove(u.Id); Raise(); };
        watcher.Start();
    }

    private void Raise()
    {
        List<BtFound> list;
        lock (seen)
        {
            list = seen.Values
                // Unnamed LE beacons and "Bluetooth XX:XX:…" placeholders are noise nobody can pick from.
                .Where(d => !string.IsNullOrWhiteSpace(d.Name) && !d.Name.StartsWith("Bluetooth ", StringComparison.OrdinalIgnoreCase))
                .Select(d => new BtFound(d.Id, d.Name, d.Properties.TryGetValue("System.Devices.Aep.ProtocolId", out var p) && p is Guid g && g == new Guid(LeProtocol)))
                .GroupBy(f => f.Name).Select(g => g.OrderBy(f => f.LowEnergy).First()) // same device over classic and LE: pair the classic one
                .OrderBy(f => f.Name).ToList();
        }
        Changed?.Invoke(list);
    }

    public void Dispose()
    {
        try { if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) watcher.Stop(); }
        catch (Exception ex) { App.Log(ex); }
    }
}
