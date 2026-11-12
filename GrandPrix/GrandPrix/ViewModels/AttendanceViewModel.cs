using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GrandPrix.Services;
using System;
using System.Net;
using System.Threading.Tasks;

namespace GrandPrix.ViewModels;

public partial class AttendanceViewModel : ViewModelBase
{
    private readonly AttendanceApiClient _apiClient;
    private readonly SessionService _sessionService;
    private readonly Func<Task> _onInvalidSession;

    public AttendanceViewModel(
        AttendanceApiClient apiClient,
        SessionService sessionService,
        Func<Task> onInvalidSession)
    {
        _apiClient = apiClient;
        _sessionService = sessionService;
        _onInvalidSession = onInvalidSession;
    }

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = "Ready.";

    [ObservableProperty]
    public partial bool IsPresent { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }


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
                await _onInvalidSession();
                return;
            }

            ApiMessageResponse result =
                await _apiClient.SubmitAttendanceAsync(token);

            StatusMessage = result.Message;
            IsPresent = true;
        }
        catch (ApiException ex)
        {
            if (ex.StatusCode == HttpStatusCode.Unauthorized)
            {
                await HandleInvalidSessionAsync();
            }
            else
            {
                StatusMessage = ex.Message;
            }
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
                await _onInvalidSession();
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
            if (ex.StatusCode == HttpStatusCode.Unauthorized)
            {
                await HandleInvalidSessionAsync();
            }
            else
            {
                StatusMessage = ex.Message;
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Check failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }


    private async Task HandleInvalidSessionAsync()
    {
        StatusMessage = "Your account session is no longer valid. Returning to registration...";

        await _onInvalidSession();
    }
}