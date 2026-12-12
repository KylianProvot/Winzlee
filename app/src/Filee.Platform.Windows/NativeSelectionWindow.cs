namespace Filee.Platform.Windows;

/// <summary>Identity of the foreground window, used to cancel delayed selection reads after a focus change.</summary>
public static class NativeSelectionWindow
{
    public static nint Current => OperatingSystem.IsWindows() ? NativeMethods.GetForegroundWindow() : 0;
}
