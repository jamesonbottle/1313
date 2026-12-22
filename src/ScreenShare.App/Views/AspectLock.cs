using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using ScreenShare.Core.Display;
using Windows.Graphics;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace ScreenShare.App.Views;

// While locked, the window has the video's shape: WM_SIZING holds it during a border drag, sizes set
// another way (start, snap, other programs) are corrected afterwards, and maximize is off.
// Full screen is left alone. UI thread only; lives as long as the window.
internal sealed unsafe class AspectLock
{
    private const uint SizingMessage = 0x0214; // WM_SIZING
    private const uint DestroyedMessage = 0x0082; // WM_NCDESTROY
    private const uint EnterSizeMoveMessage = 0x0231; // WM_ENTERSIZEMOVE
    private const uint ExitSizeMoveMessage = 0x0232; // WM_EXITSIZEMOVE
    private const nuint SubclassId = 1;

    private readonly AppWindow _window;
    private readonly HWND _handle;
    private GCHandle _self;
    private int _videoWidth;
    private int _videoHeight;
    private int _widthBefore;
    private bool _dragging;

    public AspectLock(Window window)
    {
        _window = window.AppWindow;
        _handle = (HWND)WinRT.Interop.WindowNative.GetWindowHandle(window);
        _self = GCHandle.Alloc(this);
        PInvoke.SetWindowSubclass(_handle, &OnMessage, SubclassId, (nuint)(nint)GCHandle.ToIntPtr(_self));
        _window.Changed += (_, args) =>
        {
            if (args.DidSizeChange || args.DidPresenterChange)
            {
                Fit();
            }
        };
    }

    public void Lock(int videoWidth, int videoHeight)
    {
        _videoWidth = videoWidth;
        _videoHeight = videoHeight;
        _widthBefore = _window.Size.Width;
        Fit();
    }

    // The window gets its old width back: the waiting screen and the consent dialog need the room.
    public void Unlock()
    {
        if (_videoWidth == 0)
        {
            return;
        }

        _videoWidth = _videoHeight = 0;
        if (_window.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsMaximizable = true;
            if (presenter.State == OverlappedPresenterState.Restored)
            {
                _window.Resize(new SizeInt32(_widthBefore, _window.Size.Height));
            }
        }
    }

    // Keeps the height and sets the width to match; a video too wide for the screen lowers the height.
    private void Fit()
    {
        if (_dragging || _videoWidth == 0 || _window.Presenter is not OverlappedPresenter presenter)
        {
            return;
        }

        presenter.IsMaximizable = false;
        if (presenter.State == OverlappedPresenterState.Maximized)
        {
            presenter.Restore();
            return;
        }

        var size = _window.Size;
        var client = _window.ClientSize;
        if (presenter.State != OverlappedPresenterState.Restored || client.Height <= 0)
        {
            return;
        }

        var frameWidth = size.Width - client.Width;
        var height = client.Height;
        var width = AspectLimit.Width(height, _videoWidth, _videoHeight);
        var maxWidth = DisplayArea.GetFromWindowId(_window.Id, DisplayAreaFallback.Nearest).WorkArea.Width - frameWidth;
        if (width > maxWidth)
        {
            width = maxWidth;
            height = AspectLimit.Height(width, _videoWidth, _videoHeight);
        }

        width = Math.Max(width, MinClientWidth(frameWidth));
        if (width != client.Width || height != client.Height)
        {
            _window.Resize(new SizeInt32(width + frameWidth, height + size.Height - client.Height));
        }
    }

    private int MinClientWidth(int frameWidth) =>
        PInvoke.GetSystemMetricsForDpi(SYSTEM_METRICS_INDEX.SM_CXMINTRACK, PInvoke.GetDpiForWindow(_handle))
            - frameWidth;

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
            _videoHeight,
            MinClientWidth(size.Width - client.Width));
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
