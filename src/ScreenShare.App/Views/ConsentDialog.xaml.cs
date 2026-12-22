using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ScreenShare.Core.Net;

namespace ScreenShare.App.Views;

// A null code means a plaintext link: show the warning instead of a code.
public sealed partial class ConsentDialog : ContentDialog
{
    public ConsentDialog(ConsentRequest request)
    {
        InitializeComponent();
        PhoneText.Text = $"{request.PhoneName} wants to share its screen.";
        CodeText.Text = request.Code;
        if (request.Code is null)
        {
            CodeText.Visibility = Visibility.Collapsed;
            HintText.Text = "This connection is not encrypted and has no pairing code. " +
                "Anyone on this network can watch the screen. Allow only if you just started it on your phone.";
        }
    }
}
