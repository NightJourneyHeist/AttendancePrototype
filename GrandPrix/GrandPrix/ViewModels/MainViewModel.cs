using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using GrandPrix.Services;
using GrandPrix.Views;

namespace GrandPrix.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    [ObservableProperty]
    private Control _currentView = null!;

    public MainViewModel()
    {
        // Create the API client.
        var apiClient = new AttendanceApiClient();

        // Create temporary token storage.
        var storage = new InMemoryTokenStorage();

        // Create the session service.
        var sessionService = new SessionService(storage);

        // Create the registration ViewModel.
        var registrationViewModel = new RegistrationViewModel(
            apiClient,
            sessionService
        );

        // Create the registration page and assign its ViewModel.
        CurrentView = new RegistrationView
        {
            DataContext = registrationViewModel
        };
    }
}