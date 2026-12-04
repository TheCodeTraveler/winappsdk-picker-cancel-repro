using System;
using System.Runtime.InteropServices;
using System.Text;

namespace PickerCancelRepro;

internal static class Win32
{
    public const uint WM_CLOSE = 0x0010;
    const uint GW_OWNER = 4;
    const string CommonDialogClassName = "#32770";

    delegate bool EnumWindowsProc(IntPtr windowHandle, IntPtr parameter);

    [DllImport("user32.dll")]
    static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll")]
    static extern IntPtr GetWindow(IntPtr windowHandle, uint command);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassName(IntPtr windowHandle, StringBuilder className, int maxCount);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr windowHandle);

    [DllImport("user32.dll")]
    static extern bool IsWindow(IntPtr windowHandle);

    [DllImport("user32.dll")]
    public static extern bool IsWindowEnabled(IntPtr windowHandle);

    [DllImport("user32.dll")]
    public static extern bool PostMessage(IntPtr windowHandle, uint message, IntPtr wParam, IntPtr lParam);

    public static bool IsDialogVisible(IntPtr dialogHandle) => IsWindow(dialogHandle) && IsWindowVisible(dialogHandle);

    public static IntPtr FindVisibleDialogOwnedBy(IntPtr ownerHandle)
    {
        var found = IntPtr.Zero;
        var className = new StringBuilder(64);

        EnumWindows((windowHandle, _) =>
        {
            className.Clear();
            GetClassName(windowHandle, className, className.Capacity);

            if (className.ToString() == CommonDialogClassName
                && IsWindowVisible(windowHandle)
                && GetWindow(windowHandle, GW_OWNER) == ownerHandle)
            {
                found = windowHandle;
                return false;
            }

            return true;
        }, IntPtr.Zero);

        return found;
    }
}
