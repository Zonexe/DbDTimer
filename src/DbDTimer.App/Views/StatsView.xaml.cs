using DbDTimer.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace DbDTimer.App.Views;

// Fully qualified: System.Windows.Forms.UserControl is ambiguous with WPF's.
public partial class StatsView : System.Windows.Controls.UserControl
{
    public StatsView()
    {
        InitializeComponent();
        DataContext = App.Services.GetRequiredService<StatsViewModel>();
    }
}
