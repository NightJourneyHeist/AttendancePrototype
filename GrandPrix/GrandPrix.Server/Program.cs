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

// Phone sends:
// {
//     "studentName": "Student Name",
//     "studentEmail": "student@university.edu",
//     "activationCode": "123456789"
// }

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

        Console.WriteLine(
            $"[REGISTER] Success: {result.Success}"
        );

        Console.WriteLine(
            $"[REGISTER] Message: {result.Message}"
        );

        Console.WriteLine(
            $"[REGISTER] Student ID: {result.StudentId}"
        );

    if (!result.Success)
    {
        return Results.BadRequest(new
        {
            message = result.Message
        });
    }

    // Return the permanent token ONCE.
    // The phone must save it securely.

    return Results.Ok(new
    {
        message = result.Message,
        studentId = result.StudentId,
        token = result.Token
    });
});


// --------------------------------------------------
// 3. ATTENDANCE SUBMISSION
// --------------------------------------------------

// Phone sends its permanent token through:
// Authorization: Bearer <token>

app.MapPost("/attendance", async (HttpRequest request) =>
{
    if (!TryGetBearerToken(request, out string token))
    {
        return Results.Unauthorized();
    }

    // Identify the student using their token.
    int? studentId = await DatabaseManager.GetStudentByTokenAsync(
        masterDbFile,
        token
    );

    if (studentId == null)
    {
        return Results.Unauthorized();
    }

    // Record attendance using the identified StudentID.
    await DatabaseManager.RecordAttendanceAsync(
        attendanceDbFile,
        studentId.Value
    );

    return Results.Ok(new
    {
        message = "Attendance recorded successfully."
    });
});


// --------------------------------------------------
// 4. ATTENDANCE CHECK
// --------------------------------------------------

// Phone sends its permanent token through:
// Authorization: Bearer <token>

app.MapGet("/attendance", async (HttpRequest request) =>
{
    if (!TryGetBearerToken(request, out string token))
    {
        return Results.Unauthorized();
    }

    // Identify the student using their token.
    int? studentId = await DatabaseManager.GetStudentByTokenAsync(
        masterDbFile,
        token
    );

    if (studentId == null)
    {
        return Results.Unauthorized();
    }

    // Check only that student's attendance.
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
// 5. TOKEN EXTRACTION
// --------------------------------------------------

// Extracts the permanent token from the Authorization header.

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
// 6. START SERVER
// --------------------------------------------------


// ADMIN DASHBOARD
app.MapAdminEndpoints(masterDbFile);
app.MapAdminDatabaseEndpoints(masterDbFile, attendanceDbFile);


app.Run("http://0.0.0.0:5134");


// --------------------------------------------------
// REQUEST MODELS
// --------------------------------------------------

public record RegistrationRequest(
    string StudentName,
    string StudentEmail,
    string ActivationCode
);