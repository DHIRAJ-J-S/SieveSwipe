using Microsoft.UI.Xaml.Controls;
using SieveSwipe.ViewModels;

namespace SieveSwipe.Views;

public sealed partial class SummaryPage : UserControl
{
    public SummaryPage(SummaryViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public SummaryViewModel ViewModel { get; }
}
