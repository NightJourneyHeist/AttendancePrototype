using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;

namespace GrandPrix.Services;

public class AttendanceApiClient
{
    // Bailey's IP address.
    private const string BaileyAddress = "http://192.168.1.100/";

    // One shared HTTP client for all requests.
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

    // Serialize JSON into a string first.
    string json = JsonSerializer.Serialize(
        payload,
        _jsonOptions
    );

    using var request = new HttpRequestMessage(
        HttpMethod.Post,
        "register"
    );

    // StringContent calculates Content-Length.
    request.Content = new StringContent(
        json,
        System.Text.Encoding.UTF8,
        "application/json"
    );

    Console.WriteLine($"[PHONE] Registration JSON: {json}");
    Console.WriteLine(
        $"[PHONE] Content-Length: {request.Content.Headers.ContentLength}"
    );

    return await SendRequestAsync<RegistrationResponse>(request);
}


    // ------------------------------------------
    // 2. SUBMIT ATTENDANCE
    // ------------------------------------------

    public async Task<ApiMessageResponse> SubmitAttendanceAsync(string token)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "attendance"
        );

        // Attach the permanent student token.
        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        return await SendRequestAsync<ApiMessageResponse>(request);
    }


    // ------------------------------------------
    // 3. CHECK ATTENDANCE
    // ------------------------------------------

    public async Task<AttendanceStatusResponse> CheckAttendanceAsync(string token)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "attendance"
        );

        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        return await SendRequestAsync<AttendanceStatusResponse>(request);
    }


    // ------------------------------------------
    // 4. SHARED REQUEST HANDLER
    // ------------------------------------------

    private static async Task<T> SendRequestAsync<T>(
        HttpRequestMessage request)
    {
        using HttpResponseMessage response =
            await _httpClient.SendAsync(request);

        string responseBody =
            await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
        {
            string message = $"Server error: {(int)response.StatusCode}";

            try
            {
                var error = JsonSerializer.Deserialize<ApiMessageResponse>(
                    responseBody,
                    _jsonOptions
                );

                if (!string.IsNullOrWhiteSpace(error?.Message))
                    message = error.Message;
            }
            catch (JsonException)
            {
                // Keep the default error message.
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
// SERVER RESPONSE MODELS
// ------------------------------------------

public record RegistrationRequest(
    string StudentName,
    string StudentEmail,
    string ActivationCode
);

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