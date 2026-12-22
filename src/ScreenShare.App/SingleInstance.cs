using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace ScreenShare.App;

// One receiver per Windows session. A second one would advertise the PC again, and the phone would list
// it twice, as "name" and "name (1)". A named mutex, so copies in different folders count as the same app.
internal static unsafe class SingleInstance
{
    private const string WindowTitle = "ScreenShare Receiver"; // as in MainWindow.xaml

    private static Mutex? _mutex; // held until the process ends

    // false = another receiver runs; its window has been brought forward.
    public static bool TryClaim()
    {
        _mutex = new Mutex(false, @"Local\ScreenShare.Receiver", out var first);
        if (first)
        {
            return true;
        }

        fixed (char* title = WindowTitle)
        {
            var window = PInvoke.FindWindow(default(PCWSTR), new PCWSTR(title));
            if (!window.IsNull)
            {
                if (PInvoke.IsIconic(window))
                {
                    PInvoke.ShowWindow(window, SHOW_WINDOW_CMD.SW_RESTORE);
                }

                PInvoke.SetForegroundWindow(window);
            }
        }

        return false;
    }
}
