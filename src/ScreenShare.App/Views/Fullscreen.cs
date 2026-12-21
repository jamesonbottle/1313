using Microsoft.UI.Windowing;

namespace ScreenShare.App.Views;

// Borderless full screen for one window. UI thread only.
internal sealed class Fullscreen(AppWindow window)
{
    public bool IsOn => window.Presenter.Kind == AppWindowPresenterKind.FullScreen;

    public void Toggle() => Set(!IsOn);

    // false = was not in full screen.
    public bool Exit()
    {
        if (!IsOn)
        {
            return false;
        }

        Set(false);
        return true;
    }

    private void Set(bool on) =>
        window.SetPresenter(on ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Default);
}
