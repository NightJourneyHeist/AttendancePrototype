using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using System.Net;

namespace GrandPrix.Server.Admin;

public static class AdminDatabaseDashboard
{
    public static void MapAdminDatabaseEndpoints(
        this WebApplication app,
        string masterDbFile,
        string attendanceDbFile)
    {
        // 1. Display the database dashboard.
        app.MapGet("/admin/database", (HttpContext context) =>
        {
            if (!IsLocalRequest(context))
                return Results.StatusCode(403);

            string htmlPath = Path.Combine(
                app.Environment.ContentRootPath,
                "Admin",
                "AdminDatabasePage.html"
            );

            if (!File.Exists(htmlPath))
                return Results.NotFound("AdminDatabasePage.html not found.");

            return Results.Content(
                File.ReadAllText(htmlPath),
                "text/html"
            );
        });


        // 2. Initialize both database schemas.
        app.MapPost("/admin/database/initialize", (HttpContext context) =>
        {
            if (!IsLocalRequest(context))
                return Results.StatusCode(403);

            try
            {
                DatabaseManager.InitializeMasterDatabase(masterDbFile);
                DatabaseManager.InitializeAttendanceDatabase(attendanceDbFile);

                return Results.Ok(new
                {
                    message = "Both databases initialized successfully."
                });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new
                {
                    message = ex.Message
                });
            }
        });


        // 3. Import the approved student roster from CSV.
        app.MapPost("/admin/database/import", async (HttpContext context) =>
        {
            if (!IsLocalRequest(context))
                return Results.StatusCode(403);

            string csvFilePath = Path.Combine(
                app.Environment.ContentRootPath,
                "Roster.csv"
            );

            if (!File.Exists(csvFilePath))
            {
                return Results.BadRequest(new
                {
                    message = $"Student roster not found: {csvFilePath}"
                });
            }

            try
            {
                await DatabaseManager.ImportStudentRosterAsync(
                    masterDbFile,
                    csvFilePath
                );

                return Results.Ok(new
                {
                    message = "Student roster imported successfully."
                });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new
                {
                    message = ex.Message
                });
            }
        });


        // 4. Retrieve student and attendance information.
        app.MapGet("/admin/database/students", async (HttpContext context) =>
        {
            if (!IsLocalRequest(context))
                return Results.StatusCode(403);

            try
            {
                var students = new List<DatabaseStudentRow>();

                // Connect to Master.db.
                using var connection = new SqliteConnection(
                    $"Data Source={masterDbFile}"
                );

                await connection.OpenAsync();

                // Attach Attendance.db to the same connection.
                using var attachCommand = connection.CreateCommand();

                attachCommand.CommandText = @"
                    ATTACH DATABASE $attendanceDbFile AS attendance;
                ";

                attachCommand.Parameters.AddWithValue(
                    "$attendanceDbFile",
                    attendanceDbFile
                );

                await attachCommand.ExecuteNonQueryAsync();


                // Retrieve records from both databases.
                using var command = connection.CreateCommand();

                command.CommandText = @"
                    SELECT
                        S.StudentID,
                        S.Name,
                        S.Email,
                        S.IsActivated,
                        A.Attended,
                        A.RecordedAtUtc
                    FROM Students S
                    LEFT JOIN attendance.AttendanceList A
                        ON S.StudentID = A.StudentID
                    ORDER BY S.StudentID;
                ";

                using var reader = await command.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    students.Add(new DatabaseStudentRow(
                        reader.GetInt32(0),
                        reader.GetString(1),
                        reader.GetString(2),
                        reader.GetInt32(3) == 1,
                        !reader.IsDBNull(4) && reader.GetInt32(4) == 1,
                        reader.IsDBNull(5) ? null : reader.GetString(5)
                    ));
                }

                return Results.Ok(students);
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new
                {
                    message = ex.Message
                });
            }
        });
    }


    // Only allow local requests to access the admin dashboard.
    private static bool IsLocalRequest(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress;

        return address != null && IPAddress.IsLoopback(address);
    }
}


// Data returned to the database dashboard.
public record DatabaseStudentRow(
    int StudentID,
    string Name,
    string Email,
    bool IsActivated,
    bool Attended,
    string? RecordedAtUtc
);