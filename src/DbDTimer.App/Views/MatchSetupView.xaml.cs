using DbDTimer.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace DbDTimer.App.Views;

// Полная квалификация из-за конфликта System.Windows.Forms.UserControl и WPF UserControl.
public partial class MatchSetupView : System.Windows.Controls.UserControl
{
    public MatchSetupView()
    {
        InitializeComponent();
        DataContext = App.Services.GetRequiredService<MatchSetupViewModel>();
    }
}
