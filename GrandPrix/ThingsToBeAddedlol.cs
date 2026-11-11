using System.Security.Cryptography;
using Microsoft.AspNetCore.Mvc;
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://0.0.0.0:5134");
var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapGet("/", () => Results.Redirect("/lecturer/attendance"));
// Lecturer Controls & Access Management

bool attendanceOpen = false;
bool databaseAccessAllowed = false;
string? currentOtp = null;
DateTime otpExpiry = DateTime.MinValue;

var presentStudents = new HashSet<string>();

// Student Attendance with Access and OTP Validation
app.MapPost("/attendance", async (StudentData studentData) =>
{
// error checking in case of bad request
if (!databaseAccessAllowed)
return Results.BadRequest("Database access denied.");

if (!attendanceOpen)  
    return Results.BadRequest("Attendance is closed.");  

if (string.IsNullOrWhiteSpace(studentData.StudentId))  
    return Results.BadRequest("Student ID is required.");  

// in case the student fails to give the right password in the given time  
if (currentOtp == null ||   
studentData.OTP != currentOtp || DateTime.UtcNow > otpExpiry)  
{  
    return Results.BadRequest("Invalid or expired OTP.");  
}  
// if the student is already in the database, ignore their attendance request   
if (presentStudents.Contains(studentData.StudentId))  
    return Results.BadRequest("Attendance already registered.");  

// add the student to the database if everything is ok  
presentStudents.Add(studentData.StudentId);  
// locate the attendance file

string filePath = Path.Combine(
app.Environment.ContentRootPath,
"Attendance.txt"
);

// use a format string to enter the student data
string logEntry =
$"StudentID: {studentData.StudentId} | {DateTime.Now}\n";

// save attendance data to the file
await File.AppendAllTextAsync(filePath, logEntry);
return Results.Ok($"Welcome {studentData.StudentId}!");

});
// Lecturer Interface & Monitoring

app.MapGet("/lecturer/attendance", async () =>
{
// location of attendance file
string filePath = Path.Combine(
app.Environment.ContentRootPath,
"Attendance.txt"
);

// if the file doesn't exits print the erorr  
if (!File.Exists(filePath))  
{  
    return Results.Ok(new List<string>());  
}  
  
var attendanceData = await File.ReadAllLinesAsync(filePath);  

return Results.Ok(attendanceData);

});
// Open attendance session
app.MapPost("/lecturer/session/open", () =>
{
attendanceOpen = true;
return Results.Ok("Attendance session opened.");
});

// Close attendance session
app.MapPost("/lecturer/session/close", () =>
{
attendanceOpen = false;
currentOtp = null;
return Results.Ok("Attendance session closed.");
});

// Generate OTP
app.MapPost("/lecturer/otp", () =>
{
// don't accept requests if the server isn't open
if (!attendanceOpen)
return Results.BadRequest("Open attendance first.");

currentOtp = RandomNumberGenerator  
    .GetInt32(100000, 1000000)  
    .ToString();  

otpExpiry = DateTime.UtcNow.AddMinutes(5);  

return Results.Ok(new  
{  
    OTP = currentOtp,  
    ExpiresAt = otpExpiry  
});

});
// Reset attendance records
app.MapPost("/lecturer/attendance/reset", async () =>
{
string filePath = Path.Combine(
app.Environment.ContentRootPath,
"Attendance.txt"
);

await File.WriteAllTextAsync(filePath, "");  

return Results.Ok("Attendance records reset.");

});
// Grant database access
app.MapPost("/lecturer/database/grant", () =>
{
databaseAccessAllowed = true;

return Results.Ok("Database access granted.");

});

// Deny database access
app.MapPost("/lecturer/database/deny", () =>
{
databaseAccessAllowed = false;

return Results.Ok("Database access denied.");

});

app.Run();

// creates a way to store student data from post request
public record StudentData(string StudentId, string OTP);