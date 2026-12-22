using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using ScreenShare.Core.Display;
using Windows.Graphics;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace ScreenShare.App.Views;

// While locked, dragging the window border stops where the video would get bars above and below.
// WM_SIZING does the stopping. Sizes set without a drag (snap, other programs) are corrected
// afterwards, never during one. Maximized and full screen are left alone. UI thread only.
internal sealed unsafe class AspectLock
{
    private const uint SizingMessage = 0x0214; // WM_SIZING
    private const uint DestroyedMessage = 0x0082; // WM_NCDESTROY
    private const uint EnterSizeMoveMessage = 0x0231; // WM_ENTERSIZEMOVE
    private const uint ExitSizeMoveMessage = 0x0232; // WM_EXITSIZEMOVE
    private const nuint SubclassId = 1;

    private readonly AppWindow _window;
    private GCHandle _self;
    private int _videoWidth;
    private int _videoHeight;
    private bool _dragging;

    public AspectLock(Window window)
    {
        _window = window.AppWindow;
        _self = GCHandle.Alloc(this);
        var handle = (HWND)WinRT.Interop.WindowNative.GetWindowHandle(window);
        PInvoke.SetWindowSubclass(handle, &OnMessage, SubclassId, (nuint)(nint)GCHandle.ToIntPtr(_self));
        _window.Changed += (_, args) =>
        {
            if (args.DidSizeChange)
            {
                Fit();
            }
        };
    }

    public void Lock(int videoWidth, int videoHeight)
    {
        _videoWidth = videoWidth;
        _videoHeight = videoHeight;
        Fit();
    }

    public void Unlock() => _videoWidth = _videoHeight = 0;

    // Shrinks the height of a restored window that is too tall.
    private void Fit()
    {
        if (_dragging || _videoWidth == 0 ||
            _window.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Restored })
        {
            return;
        }

        var client = _window.ClientSize;
        var excess = client.Height - AspectLimit.MaxHeight(client.Width, _videoWidth, _videoHeight);
        if (client.Width > 0 && excess > 0)
        {
            var size = _window.Size;
            _window.Resize(new SizeInt32(size.Width, size.Height - excess));
        }
    }

    private void Limit(SizingEdge edge, RECT* rect)
    {
        if (_videoWidth == 0)
        {
            return;
        }

        var position = _window.Position;
        var size = _window.Size;
        var client = _window.ClientSize;
        var limited = AspectLimit.Apply(
            edge,
            new Bounds(position.X, position.Y, position.X + size.Width, position.Y + size.Height),
            new Bounds(rect->left, rect->top, rect->right, rect->bottom),
            size.Width - client.Width,
            size.Height - client.Height,
            _videoWidth,
            _videoHeight);
        (rect->left, rect->top, rect->right, rect->bottom) =
            (limited.Left, limited.Top, limited.Right, limited.Bottom);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static LRESULT OnMessage(
        HWND window, uint message, WPARAM wParam, LPARAM lParam, nuint id, nuint data)
    {
        var self = (AspectLock)GCHandle.FromIntPtr((nint)data).Target!;
        if (message == SizingMessage)
        {
            self.Limit((SizingEdge)(int)wParam.Value, (RECT*)lParam.Value);
        }
        else if (message == EnterSizeMoveMessage)
        {
            self._dragging = true;
        }
        else if (message == ExitSizeMoveMessage)
        {
            // A drag to a screen edge snaps without WM_SIZING.
            self._dragging = false;
            self.Fit();
        }
        else if (message == DestroyedMessage)
        {
            PInvoke.RemoveWindowSubclass(window, &OnMessage, id);
            self._self.Free();
        }

        return PInvoke.DefSubclassProc(window, message, wParam, lParam);
    }
}
