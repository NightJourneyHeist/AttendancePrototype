using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using GrandPrix.Services;
using GrandPrix.Views;
using System;
using System.Threading.Tasks;

namespace GrandPrix.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    [ObservableProperty]
    private Control _currentView = null!;

    private readonly AttendanceApiClient _apiClient;
    private readonly SessionService _sessionService;

    public MainViewModel()
    {
        _apiClient = new AttendanceApiClient();

        var storage = new InMemoryTokenStorage();
        _sessionService = new SessionService(storage);

        _ = InitializeAsync();
    }


    private async Task InitializeAsync()
    {
        try
        {
            bool hasSession = await _sessionService.HasSessionAsync();

            if (hasSession)
                ShowAttendanceView();
            else
                ShowRegistrationView();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[SESSION] Startup error: {ex.Message}");
            ShowRegistrationView();
        }
    }


    private void ShowRegistrationView()
    {
        var registrationViewModel = new RegistrationViewModel(
            _apiClient,
            _sessionService
        );

        registrationViewModel.RegistrationCompleted += ShowAttendanceView;

        CurrentView = new RegistrationView
        {
            DataContext = registrationViewModel
        };
    }


    private void ShowAttendanceView()
    {
        var attendanceViewModel = new AttendanceViewModel(
            _apiClient,
            _sessionService,
            HandleInvalidSessionAsync
        );

        CurrentView = new AttendanceView
        {
            DataContext = attendanceViewModel
        };
    }


    private async Task HandleInvalidSessionAsync()
    {
        Console.WriteLine("[SESSION] Server rejected token. Clearing local session.");

        await _sessionService.ClearSessionAsync();

        ShowRegistrationView();
    }
}