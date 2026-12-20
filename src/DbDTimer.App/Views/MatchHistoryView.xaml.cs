using DbDTimer.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace DbDTimer.App.Views;

// Полная квалификация из-за конфликта System.Windows.Forms.UserControl и WPF UserControl.
public partial class MatchHistoryView : System.Windows.Controls.UserControl
{
    public MatchHistoryView()
    {
        InitializeComponent();
        DataContext = App.Services.GetRequiredService<MatchHistoryViewModel>();
    }
}
