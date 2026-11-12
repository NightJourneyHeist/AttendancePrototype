using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace GrandPrix.Services;

public class AttendanceApiClient
{
    private const string BaileyAddress = "http://192.168.1.100/";

    private static readonly HttpClient _httpClient = new()
    {
        BaseAddress = new Uri(BaileyAddress),
        Timeout = TimeSpan.FromSeconds(10)
    };

    private static readonly JsonSerializerOptions _jsonOptions =
        new(JsonSerializerDefaults.Web);


    // ------------------------------------------
    // 1. REGISTER STUDENT
    // ------------------------------------------

    public async Task<RegistrationResponse> RegisterAsync(
        string studentName,
        string studentEmail,
        string activationCode)
    {
        var payload = new RegistrationRequest(
            studentName,
            studentEmail,
            activationCode
        );

        string json = JsonSerializer.Serialize(payload, _jsonOptions);

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "register"
        );

        request.Content = new StringContent(
            json,
            Encoding.UTF8,
            "application/json"
        );

        Console.WriteLine("[PHONE] Sending registration request.");
        Console.WriteLine($"[PHONE] Registration JSON: {json}");

        return await SendRequestAsync<RegistrationResponse>(request);
    }


    // ------------------------------------------
    // 2. SUBMIT ATTENDANCE
    // ------------------------------------------

    public async Task<ApiMessageResponse> SubmitAttendanceAsync(
        string token,
        string otp)
    {
        var payload = new AttendanceRequest(otp);

        string json = JsonSerializer.Serialize(payload, _jsonOptions);

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "attendance"
        );

        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        request.Content = new StringContent(
            json,
            Encoding.UTF8,
            "application/json"
        );

        Console.WriteLine("[PHONE] Preparing attendance request.");
        Console.WriteLine($"[PHONE] OTP length: {otp.Length}");
        Console.WriteLine($"[PHONE] Attendance JSON: {json}");
        Console.WriteLine($"[PHONE] Content-Type: {request.Content.Headers.ContentType}");
        Console.WriteLine($"[PHONE] Content-Length: {request.Content.Headers.ContentLength}");

        return await SendRequestAsync<ApiMessageResponse>(request);
    }


    // ------------------------------------------
    // 3. CHECK ATTENDANCE
    // ------------------------------------------

    public async Task<AttendanceStatusResponse> CheckAttendanceAsync(
        string token)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "attendance"
        );

        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        Console.WriteLine("[PHONE] Sending attendance check GET request.");

        return await SendRequestAsync<AttendanceStatusResponse>(request);
    }


    // ------------------------------------------
    // 4. SHARED REQUEST HANDLER
    // ------------------------------------------

    private static async Task<T> SendRequestAsync<T>(
        HttpRequestMessage request)
    {
        Console.WriteLine($"[PHONE] HTTP Method: {request.Method}");
        Console.WriteLine($"[PHONE] Request URI: {request.RequestUri}");

        using HttpResponseMessage response =
            await _httpClient.SendAsync(request);

        string responseBody =
            await response.Content.ReadAsStringAsync();

        Console.WriteLine(
            $"[PHONE] Response status: {(int)response.StatusCode}"
        );

        Console.WriteLine($"[PHONE] Response body: {responseBody}");

        if (!response.IsSuccessStatusCode)
        {
            string message = $"Server error: {(int)response.StatusCode}";

            try
            {
                using JsonDocument document =
                    JsonDocument.Parse(responseBody);

                JsonElement root = document.RootElement;

                if (root.TryGetProperty("message", out var messageElement))
                    message = messageElement.GetString() ?? message;

                else if (root.TryGetProperty("detail", out var detailElement))
                    message = detailElement.GetString() ?? message;

                else if (root.TryGetProperty("title", out var titleElement))
                    message = titleElement.GetString() ?? message;
            }
            catch (JsonException)
            {
                // Keep default error message.
            }

            throw new ApiException(response.StatusCode, message);
        }

        return JsonSerializer.Deserialize<T>(
            responseBody,
            _jsonOptions
        ) ?? throw new ApiException(
            response.StatusCode,
            "The server returned an empty or invalid response."
        );
    }
}


// ------------------------------------------
// SERVER REQUEST MODELS
// ------------------------------------------

public record RegistrationRequest(
    string StudentName,
    string StudentEmail,
    string ActivationCode
);

public record AttendanceRequest(string Otp);


// ------------------------------------------
// SERVER RESPONSE MODELS
// ------------------------------------------

public record RegistrationResponse(
    string Message,
    int StudentId,
    string Token
);

public record ApiMessageResponse(string Message);

public record AttendanceStatusResponse(bool SignedIn);


// ------------------------------------------
// HTTP ERROR
// ------------------------------------------

public class ApiException : Exception
{
    public HttpStatusCode StatusCode { get; }

    public ApiException(HttpStatusCode statusCode, string message)
        : base(message)
    {
        StatusCode = statusCode;
    }
}