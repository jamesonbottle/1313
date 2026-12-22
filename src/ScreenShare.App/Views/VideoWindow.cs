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

// Everything about the window's size: full screen, and the sizes allowed while a video is shown
// (WindowSizing). A border drag is held to them through WM_SIZING; other size changes (start, snap,
// other programs) are corrected afterwards; maximize is off. UI thread only; lives as long as the window.
internal sealed unsafe class VideoWindow
{
    private const uint DestroyedMessage = 0x0082; // WM_NCDESTROY
    private const uint SizingMessage = 0x0214; // WM_SIZING
    private const uint DragStartedMessage = 0x0231; // WM_ENTERSIZEMOVE
    private const uint DragEndedMessage = 0x0232; // WM_EXITSIZEMOVE
    private const nuint SubclassId = 1;

    private readonly AppWindow _window;
    private readonly HWND _handle;
    private GCHandle _self;
    private VideoShape? _video;
    private SizeInt32 _sizeBefore;
    private int _dragStartHeight;
    private bool _dragging;

    public VideoWindow(Window window)
    {
        _window = window.AppWindow;
        _handle = (HWND)WinRT.Interop.WindowNative.GetWindowHandle(window);
        _self = GCHandle.Alloc(this);
        PInvoke.SetWindowSubclass(_handle, &OnMessage, SubclassId, (nuint)(nint)GCHandle.ToIntPtr(_self));
        _window.Changed += (_, args) =>
        {
            if (args.DidSizeChange || args.DidPresenterChange)
            {
                Apply();
            }
        };
    }

    private bool IsFullScreen => _window.Presenter.Kind == AppWindowPresenterKind.FullScreen;

    public void ToggleFullScreen() => SetFullScreen(!IsFullScreen);

    // false = was not in full screen.
    public bool ExitFullScreen()
    {
        if (!IsFullScreen)
        {
            return false;
        }

        SetFullScreen(false);
        return true;
    }

    public void Show(VideoShape video)
    {
        if (_window.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized } presenter)
        {
            presenter.Restore();
        }

        _sizeBefore = _window.Size;
        _video = video;
        Apply();
    }

    // Leaves full screen and gives the window its old size back: the waiting screen and the consent
    // dialog need the room.
    public void Hide()
    {
        var shown = _video is not null;
        _video = null;
        ExitFullScreen();
        if (shown && _window.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsMaximizable = true;
            if (presenter.State == OverlappedPresenterState.Restored)
            {
                _window.Resize(_sizeBefore);
            }
        }
    }

    private void SetFullScreen(bool on) =>
        _window.SetPresenter(on ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Default);

    // Brings a restored window to an allowed size, keeping its height where it can, and back on screen.
    private void Apply()
    {
        if (_dragging || _video is not { } video || _window.Presenter is not OverlappedPresenter presenter)
        {
            return;
        }

        presenter.IsMaximizable = false;
        if (presenter.State == OverlappedPresenterState.Maximized)
        {
            presenter.Restore();
            return;
        }

        var client = _window.ClientSize;
        if (presenter.State != OverlappedPresenterState.Restored || client.Height <= 0)
        {
            return;
        }

        var (width, height) = Sizing(video).Size(client.Height);
        if (width == client.Width && height == client.Height)
        {
            return;
        }

        var area = WorkArea();
        var position = _window.Position;
        var outerWidth = width + _window.Size.Width - client.Width;
        var outerHeight = height + _window.Size.Height - client.Height;
        _window.MoveAndResize(new RectInt32(
            Math.Max(area.X, Math.Min(position.X, area.X + area.Width - outerWidth)),
            Math.Max(area.Y, Math.Min(position.Y, area.Y + area.Height - outerHeight)),
            outerWidth,
            outerHeight));
    }

    private RectInt32 WorkArea() =>
        DisplayArea.GetFromWindowId(_window.Id, DisplayAreaFallback.Nearest).WorkArea;

    private WindowSizing Sizing(VideoShape video)
    {
        var frameWidth = _window.Size.Width - _window.ClientSize.Width;
        var frameHeight = _window.Size.Height - _window.ClientSize.Height;
        var area = WorkArea();
        var windowsMinWidth = PInvoke.GetSystemMetricsForDpi(
            SYSTEM_METRICS_INDEX.SM_CXMINTRACK, PInvoke.GetDpiForWindow(_handle));
        return WindowSizing.Within(
            video, area.Width - frameWidth, area.Height - frameHeight, windowsMinWidth - frameWidth);
    }

    private void Drag(SizingEdge edge, RECT* rect)
    {
        if (_video is not { } video)
        {
            return;
        }

        var size = _window.Size;
        var client = _window.ClientSize;
        var bounds = Sizing(video).Drag(
            edge,
            new Bounds(rect->left, rect->top, rect->right, rect->bottom),
            _dragStartHeight,
            size.Width - client.Width,
            size.Height - client.Height);
        (rect->left, rect->top, rect->right, rect->bottom) = (bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static LRESULT OnMessage(
        HWND window, uint message, WPARAM wParam, LPARAM lParam, nuint id, nuint data)
    {
        var self = (VideoWindow)GCHandle.FromIntPtr((nint)data).Target!;
        switch (message)
        {
            case SizingMessage:
                self.Drag((SizingEdge)(int)wParam.Value, (RECT*)lParam.Value);
                break;
            case DragStartedMessage:
                self._dragging = true;
                self._dragStartHeight = self._window.ClientSize.Height;
                break;
            case DragEndedMessage:
                // A drag to a screen edge snaps without WM_SIZING.
                self._dragging = false;
                self.Apply();
                break;
            case DestroyedMessage:
                PInvoke.RemoveWindowSubclass(window, &OnMessage, id);
                self._self.Free();
                break;
        }

        return PInvoke.DefSubclassProc(window, message, wParam, lParam);
    }
}
