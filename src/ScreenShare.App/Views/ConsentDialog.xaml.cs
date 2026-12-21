using Microsoft.UI.Xaml.Controls;
using ScreenShare.Core.Net;

namespace ScreenShare.App.Views;

// M7 replaces the code with an unencrypted warning when request.Code is null.
public sealed partial class ConsentDialog : ContentDialog
{
    public ConsentDialog(ConsentRequest request)
    {
        InitializeComponent();
        PhoneText.Text = $"{request.PhoneName} wants to share its screen.";
        CodeText.Text = request.Code;
    }
}
