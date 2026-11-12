using GrandPrix.Server.Admin;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

// --------------------------------------------------
// 1. DATABASE INITIALIZATION
// --------------------------------------------------

string masterDbFile = Path.Combine(
    builder.Environment.ContentRootPath,
    "Master.db"
);

string attendanceDbFile = Path.Combine(
    builder.Environment.ContentRootPath,
    "Attendance.db"
);

Console.WriteLine($"[DATABASE] Master DB: {Path.GetFullPath(masterDbFile)}");
Console.WriteLine($"[DATABASE] Attendance DB: {Path.GetFullPath(attendanceDbFile)}");

DatabaseManager.InitializeMasterDatabase(masterDbFile);
DatabaseManager.InitializeAttendanceDatabase(attendanceDbFile);


// --------------------------------------------------
// 2. STUDENT REGISTRATION
// --------------------------------------------------

app.MapPost("/register", async (RegistrationRequest request) =>
{
    if (string.IsNullOrWhiteSpace(request.StudentName) ||
        string.IsNullOrWhiteSpace(request.StudentEmail) ||
        string.IsNullOrWhiteSpace(request.ActivationCode))
    {
        return Results.BadRequest(new
        {
            message = "Please provide your name, email, and activation code."
        });
    }

    var result = await DatabaseManager.ActivateStudentAsync(
        masterDbFile,
        request.StudentName,
        request.StudentEmail,
        request.ActivationCode
    );

    Console.WriteLine($"[REGISTER] Success: {result.Success}");
    Console.WriteLine($"[REGISTER] Message: {result.Message}");
    Console.WriteLine($"[REGISTER] Student ID: {result.StudentId}");

    if (!result.Success)
    {
        return Results.BadRequest(new
        {
            message = result.Message
        });
    }

    return Results.Ok(new
    {
        message = result.Message,
        studentId = result.StudentId,
        token = result.Token
    });
});


// --------------------------------------------------
// 4. ATTENDANCE SUBMISSION
// --------------------------------------------------

// Phone sends:
// Authorization: Bearer <permanent student token>
//
// JSON body:
// {
//     "otp": "583921"
// }

app.MapPost("/attendance", async (
    AttendanceRequest attendanceRequest,
    HttpRequest request) =>
{
    // Step 1: Validate the student's permanent token.

    if (!TryGetBearerToken(request, out string token))
    {
        return Results.Unauthorized();
    }

    int? studentId = await DatabaseManager.GetStudentByTokenAsync(
        masterDbFile,
        token
    );

    if (studentId == null)
    {
        return Results.Unauthorized();
    }


    // Step 2: Validate the classroom OTP.

    if (string.IsNullOrWhiteSpace(attendanceRequest.Otp))
    {
        return Results.BadRequest(new
        {
            message = "Please enter the classroom OTP."
        });
    }

    var otpResult = await DatabaseManager.ValidateClassroomOtpAsync(
        masterDbFile,
        attendanceRequest.Otp.Trim()
    );

    if (!otpResult.Success)
    {
        return Results.BadRequest(new
        {
            message = otpResult.Message
        });
    }


    // Step 3: Record attendance.

    await DatabaseManager.RecordAttendanceAsync(
        attendanceDbFile,
        studentId.Value
    );

    Console.WriteLine(
        $"[ATTENDANCE] Student {studentId.Value} successfully signed in."
    );

    return Results.Ok(new
    {
        message = "Attendance recorded successfully."
    });
});


// --------------------------------------------------
// 5. ATTENDANCE CHECK
// --------------------------------------------------

// Phone sends its permanent token through:
// Authorization: Bearer <token>

app.MapGet("/attendance", async (HttpRequest request) =>
{
    if (!TryGetBearerToken(request, out string token))
    {
        return Results.Unauthorized();
    }

    int? studentId = await DatabaseManager.GetStudentByTokenAsync(
        masterDbFile,
        token
    );

    if (studentId == null)
    {
        return Results.Unauthorized();
    }

    bool isPresent = await DatabaseManager.GetAttendanceStatusAsync(
        attendanceDbFile,
        studentId.Value
    );

    return Results.Ok(new
    {
        signedIn = isPresent
    });
});


// --------------------------------------------------
// 6. TOKEN EXTRACTION
// --------------------------------------------------

bool TryGetBearerToken(HttpRequest request, out string token)
{
    token = string.Empty;

    string authorization = request.Headers.Authorization.ToString();

    if (!authorization.StartsWith(
        "Bearer ",
        StringComparison.OrdinalIgnoreCase))
    {
        return false;
    }

    token = authorization.Substring(7).Trim();

    return !string.IsNullOrWhiteSpace(token);
}


// --------------------------------------------------
// 7. ADMIN DASHBOARD
// --------------------------------------------------

app.MapAdminEndpoints(masterDbFile);
app.MapAdminDatabaseEndpoints(masterDbFile, attendanceDbFile);


// --------------------------------------------------
// 8. START SERVER
// --------------------------------------------------

app.Run("http://0.0.0.0:5134");


// --------------------------------------------------
// REQUEST MODELS
// --------------------------------------------------

public record RegistrationRequest(
    string StudentName,
    string StudentEmail,
    string ActivationCode
);

public record AttendanceRequest(
    string Otp
);