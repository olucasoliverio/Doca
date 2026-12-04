using System.Runtime.InteropServices;

namespace Doca;

/// <summary>
/// Volume keys handled by Doca so only the island's HUD shows, not Windows' own volume OSD.
/// Windows 11 has no setting to turn its OSD off, and the old trick (minimizing the NativeHWNDHost window)
/// stopped working when the flyout moved into the XAML shell. Instead a low-level keyboard hook swallows
/// VK_VOLUME_UP/DOWN/MUTE before the shell sees them and Doca sets the volume itself through Core Audio;
/// the change then reaches the island through the usual IAudioEndpointVolumeCallback.
/// Limits: keys pressed while an elevated window has focus never reach a non-elevated hook (UIPI), so
/// there Windows still handles them; and volume changed by other means (headset buttons, apps) still
/// shows Windows' OSD if Windows decides to.
/// </summary>
internal static class VolumeKeys
{
    private delegate IntPtr LowLevelKeyboardProc(int code, IntPtr msg, IntPtr info);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookEx(int id, LowLevelKeyboardProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr msg, IntPtr info);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);

    private const int WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104;
    private const int VK_VOLUME_MUTE = 0xAD, VK_VOLUME_DOWN = 0xAE, VK_VOLUME_UP = 0xAF;

    // Kept in a static field for the app's lifetime: the GC must not free the thunk under the hook.
    private static LowLevelKeyboardProc? proc;
    private static IntPtr hook;

    /// <summary>Installs the hook (once). It checks the setting on every key, so toggling applies without a restart.</summary>
    public static void Start(DocaConfig cfg)
    {
        if (hook != IntPtr.Zero) return;
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        proc = (code, msg, info) =>
        {
            if (code >= 0 && cfg.DynamicIsland && cfg.IslandVolumeKeys)
            {
                int vk = Marshal.ReadInt32(info); // KBDLLHOOKSTRUCT.vkCode
                if (vk is VK_VOLUME_UP or VK_VOLUME_DOWN or VK_VOLUME_MUTE)
                {
                    int wm = msg.ToInt32();
                    // Work is posted, never done here: a hook slower than LowLevelHooksTimeout is silently removed.
                    if (wm is WM_KEYDOWN or WM_SYSKEYDOWN) dispatcher.BeginInvoke(() => Handle(vk));
                    return new IntPtr(1); // swallow key down and key up alike, or the shell still sees half the press
                }
            }
            return CallNextHookEx(IntPtr.Zero, code, msg, info);
        };
        hook = SetWindowsHookEx(WH_KEYBOARD_LL, proc, GetModuleHandle(null), 0);
        if (hook == IntPtr.Zero) App.Log(new Exception("VolumeKeys: SetWindowsHookEx falhou (" + Marshal.GetLastWin32Error() + ")"));
    }

    private static void Handle(int vk)
    {
        try
        {
            if (vk == VK_VOLUME_MUTE) Audio.ToggleMute();
            else Audio.Step(vk == VK_VOLUME_UP ? 1 : -1);
        }
        catch (Exception ex) { App.Log(ex); }
    }
}
