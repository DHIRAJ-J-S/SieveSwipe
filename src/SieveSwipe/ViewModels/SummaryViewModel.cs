using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SieveSwipe.Core.Models;

namespace SieveSwipe.ViewModels;

public partial class SummaryViewModel : ObservableObject
{
    private readonly Action _onSortAnotherFolder;

    public SummaryViewModel(ReviewSessionSummary summary, Action onSortAnotherFolder)
    {
        Summary = summary;
        _onSortAnotherFolder = onSortAnotherFolder;
    }

    public ReviewSessionSummary Summary { get; }

    [RelayCommand]
    private void SortAnotherFolder() => _onSortAnotherFolder();
}
