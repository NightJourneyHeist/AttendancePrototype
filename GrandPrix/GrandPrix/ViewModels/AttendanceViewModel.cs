using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GrandPrix.Services;
using System;
using System.Threading.Tasks;

namespace GrandPrix.ViewModels;

public partial class AttendanceViewModel : ViewModelBase
{
    private readonly AttendanceApiClient _apiClient;
    private readonly SessionService _sessionService;

    public AttendanceViewModel(
        AttendanceApiClient apiClient,
        SessionService sessionService)
    {
        _apiClient = apiClient;
        _sessionService = sessionService;
    }

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = "Ready.";

    [ObservableProperty]
    public partial bool IsPresent { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }


    // ------------------------------------------
    // SUBMIT ATTENDANCE
    // ------------------------------------------

    [RelayCommand]
    private async Task SubmitAttendanceAsync()
    {
        try
        {
            IsBusy = true;
            StatusMessage = "Submitting attendance...";

            string? token = await _sessionService.GetTokenAsync();

            if (string.IsNullOrWhiteSpace(token))
            {
                StatusMessage = "No registered session found.";
                return;
            }

            ApiMessageResponse result =
                await _apiClient.SubmitAttendanceAsync(token);

            StatusMessage = result.Message;

            // Update the displayed status after submission.
            IsPresent = true;
        }
        catch (ApiException ex)
        {
            StatusMessage = ex.Message;
        }
        catch (Exception ex)
        {
            StatusMessage = $"Submission failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }


    // ------------------------------------------
    // CHECK ATTENDANCE
    // ------------------------------------------

    [RelayCommand]
    private async Task CheckAttendanceAsync()
    {
        try
        {
            IsBusy = true;
            StatusMessage = "Checking attendance...";

            string? token = await _sessionService.GetTokenAsync();

            if (string.IsNullOrWhiteSpace(token))
            {
                StatusMessage = "No registered session found.";
                return;
            }

            AttendanceStatusResponse result =
                await _apiClient.CheckAttendanceAsync(token);

            IsPresent = result.SignedIn;

            StatusMessage = IsPresent
                ? "You have been marked present."
                : "You haven't submitted attendance yet.";
        }
        catch (ApiException ex)
        {
            StatusMessage = ex.Message;
        }
        catch (Exception ex)
        {
            StatusMessage = $"Check failed: Something went wrong. . .{ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }
}