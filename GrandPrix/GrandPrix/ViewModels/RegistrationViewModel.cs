using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GrandPrix.Services;
using System;
using System.Threading.Tasks;

namespace GrandPrix.ViewModels;

public partial class RegistrationViewModel : ViewModelBase
{
    private readonly AttendanceApiClient _apiClient;
    private readonly SessionService _sessionService;

    // Notifies MainViewModel that registration succeeded.
    public event Action? RegistrationCompleted;

    public RegistrationViewModel(
        AttendanceApiClient apiClient,
        SessionService sessionService)
    {
        _apiClient = apiClient;
        _sessionService = sessionService;
    }

    [ObservableProperty]
    public partial string StudentName { get; set; } = "";

    [ObservableProperty]
    public partial string StudentEmail { get; set; } = "";

    [ObservableProperty]
    public partial string ActivationCode { get; set; } = "";

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = "";

    [ObservableProperty]
    public partial int StudentId { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [RelayCommand]
    private async Task RegisterAsync()
    {
        if (string.IsNullOrWhiteSpace(StudentName) ||
            string.IsNullOrWhiteSpace(StudentEmail) ||
            string.IsNullOrWhiteSpace(ActivationCode))
        {
            StatusMessage = "Please complete all fields.";
            return;
        }

        try
        {
            IsBusy = true;
            StatusMessage = "Registering...";

            RegistrationResponse result = await _apiClient.RegisterAsync(
                StudentName,
                StudentEmail,
                ActivationCode
            );

            await _sessionService.SaveTokenAsync(result.Token);

            StudentId = result.StudentId;
            StatusMessage = result.Message;

            // Only navigate after registration and token storage succeed.
            RegistrationCompleted?.Invoke();
        }
        catch (ApiException ex)
        {
            StatusMessage = ex.Message;
        }
        catch (Exception ex)
        {
            StatusMessage = $"Registration failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }
}