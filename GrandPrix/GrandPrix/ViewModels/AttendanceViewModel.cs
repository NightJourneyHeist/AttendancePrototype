using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using GrandPrix.Services;
using System;
using System.Linq;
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


    // ------------------------------------------
    // OBSERVABLE PROPERTIES
    // ------------------------------------------

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = "Ready.";

    [ObservableProperty]
    public partial string Otp { get; set; } = "";

    [ObservableProperty]
    public partial bool IsPresent { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }


    // ------------------------------------------
    // 1. SUBMIT ATTENDANCE
    // ------------------------------------------

    [RelayCommand]
    private async Task SubmitAttendanceAsync()
    {
        // Take a snapshot of the current input.
        string enteredOtp = Otp?.Trim() ?? "";

        Console.WriteLine("[PHONE] Submit Attendance button pressed.");
        Console.WriteLine($"[PHONE] ViewModel OTP: '{enteredOtp}'");
        Console.WriteLine($"[PHONE] ViewModel OTP length: {enteredOtp.Length}");

        if (string.IsNullOrWhiteSpace(enteredOtp) ||
            enteredOtp.Length != 6 ||
            !enteredOtp.All(char.IsDigit))
        {
            StatusMessage = "Please enter a valid six-digit OTP.";
            return;
        }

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
                await _apiClient.SubmitAttendanceAsync(
                    token,
                    enteredOtp
                );

            StatusMessage = result.Message;
            IsPresent = true;

            Otp = "";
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
            Console.WriteLine($"[PHONE] Exception: {ex}");
        }
        finally
        {
            IsBusy = false;
        }
    }


    // ------------------------------------------
    // 2. CHECK ATTENDANCE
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
            Console.WriteLine($"[PHONE] Exception: {ex}");
        }
        finally
        {
            IsBusy = false;
        }
    }


    // ------------------------------------------
    // 3. INVALID SESSION
    // ------------------------------------------

    private async Task HandleInvalidSessionAsync()
    {
        StatusMessage =
            "Your account session is no longer valid. Returning to registration...";

        await _onInvalidSession();
    }
}