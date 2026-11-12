using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading.Tasks;

namespace GrandPrix.Server.Admin;

public static class AdminDatabaseDashboard
{
    public static void MapAdminDatabaseEndpoints(
        this WebApplication app,
        string masterDbFile,
        string attendanceDbFile)
    {
        // ------------------------------------------
        // DISPLAY DATABASE DASHBOARD
        // ------------------------------------------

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


        // ------------------------------------------
        // IMPORT STUDENT ROSTER
        // ------------------------------------------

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


        // ------------------------------------------
        // RESET CLASS ATTENDANCE
        // ------------------------------------------
        //
        // Student accounts and permanent tokens
        // remain untouched.
        //
        // Attendance records and current classroom
        // OTP are deleted.
        // ------------------------------------------

        app.MapPost(
            "/admin/database/reset-attendance",
            async (HttpContext context) =>
        {
            if (!IsLocalRequest(context))
                return Results.StatusCode(403);

            try
            {
                using var connection =
                    CreateAdminConnection(masterDbFile);

                await connection.OpenAsync();

                await AttachAttendanceDatabaseAsync(
                    connection,
                    attendanceDbFile
                );

                using var transaction =
                    connection.BeginTransaction();

                // Clear attendance records.
                using var attendanceCommand =
                    connection.CreateCommand();

                attendanceCommand.Transaction = transaction;

                attendanceCommand.CommandText = @"
                    DELETE FROM attendance.AttendanceList;
                ";

                int deletedRecords =
                    await attendanceCommand.ExecuteNonQueryAsync();


                // Invalidate the current classroom OTP.
                using var otpCommand =
                    connection.CreateCommand();

                otpCommand.Transaction = transaction;

                otpCommand.CommandText = @"
                    DELETE FROM ClassroomOtp
                    WHERE Id = 1;
                ";

                await otpCommand.ExecuteNonQueryAsync();


                transaction.Commit();

                Console.WriteLine(
                    $"[ADMIN] Class attendance reset. " +
                    $"{deletedRecords} attendance records cleared."
                );

                return Results.Ok(new
                {
                    message =
                        $"Class attendance reset successfully. " +
                        $"{deletedRecords} attendance records cleared. " +
                        "Student accounts and tokens remain active."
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


        // ------------------------------------------
        // RESET ALL STUDENT ACCOUNTS
        // ------------------------------------------
        //
        // The approved roster is preserved.
        // All registrations, tokens, attendance,
        // and classroom OTP are reset.
        // ------------------------------------------

        app.MapPost(
            "/admin/database/reset-all",
            async (HttpContext context) =>
        {
            if (!IsLocalRequest(context))
                return Results.StatusCode(403);

            try
            {
                using var connection =
                    CreateAdminConnection(masterDbFile);

                await connection.OpenAsync();

                await AttachAttendanceDatabaseAsync(
                    connection,
                    attendanceDbFile
                );

                using var transaction =
                    connection.BeginTransaction();


                // Deactivate every student and invalidate credentials.
                using var masterCommand =
                    connection.CreateCommand();

                masterCommand.Transaction = transaction;

                masterCommand.CommandText = @"
                    UPDATE Students
                    SET
                        IsActivated = 0,
                        ActivationCodeHash = NULL,
                        ActivationCodeExpiresUtc = NULL,
                        TokenHash = NULL,
                        RegisteredAtUtc = NULL;
                ";

                int affectedStudents =
                    await masterCommand.ExecuteNonQueryAsync();


                // Clear all attendance records.
                using var attendanceCommand =
                    connection.CreateCommand();

                attendanceCommand.Transaction = transaction;

                attendanceCommand.CommandText = @"
                    DELETE FROM attendance.AttendanceList;
                ";

                await attendanceCommand.ExecuteNonQueryAsync();


                // Invalidate the current classroom OTP.
                using var otpCommand =
                    connection.CreateCommand();

                otpCommand.Transaction = transaction;

                otpCommand.CommandText = @"
                    DELETE FROM ClassroomOtp
                    WHERE Id = 1;
                ";

                await otpCommand.ExecuteNonQueryAsync();


                transaction.Commit();

                Console.WriteLine(
                    $"[ADMIN] Full reset completed. " +
                    $"{affectedStudents} student accounts reset."
                );

                return Results.Ok(new
                {
                    message =
                        $"Full reset completed. " +
                        $"{affectedStudents} student accounts were reset, " +
                        "all attendance records were cleared, " +
                        "and the classroom OTP was invalidated."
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


        // ------------------------------------------
        // RESET ONE STUDENT ACCOUNT
        // ------------------------------------------

        app.MapPost(
            "/admin/database/reset-student",
            async (
                HttpContext context,
                ResetStudentRequest request) =>
        {
            if (!IsLocalRequest(context))
                return Results.StatusCode(403);

            if (string.IsNullOrWhiteSpace(request.StudentEmail))
            {
                return Results.BadRequest(new
                {
                    message = "Please enter the student's university email."
                });
            }

            try
            {
                using var connection =
                    CreateAdminConnection(masterDbFile);

                await connection.OpenAsync();

                await AttachAttendanceDatabaseAsync(
                    connection,
                    attendanceDbFile
                );

                using var transaction =
                    connection.BeginTransaction();


                // Find the student.
                using var findCommand =
                    connection.CreateCommand();

                findCommand.Transaction = transaction;

                findCommand.CommandText = @"
                    SELECT StudentID
                    FROM Students
                    WHERE Email = $email COLLATE NOCASE;
                ";

                findCommand.Parameters.AddWithValue(
                    "$email",
                    request.StudentEmail.Trim()
                );

                object? studentResult =
                    await findCommand.ExecuteScalarAsync();

                if (studentResult == null)
                {
                    return Results.NotFound(new
                    {
                        message = "No student with that email was found."
                    });
                }

                int studentId =
                    Convert.ToInt32(studentResult);


                // Revoke token and reset registration.
                using var resetCommand =
                    connection.CreateCommand();

                resetCommand.Transaction = transaction;

                resetCommand.CommandText = @"
                    UPDATE Students
                    SET
                        IsActivated = 0,
                        ActivationCodeHash = NULL,
                        ActivationCodeExpiresUtc = NULL,
                        TokenHash = NULL,
                        RegisteredAtUtc = NULL
                    WHERE StudentID = $studentId;
                ";

                resetCommand.Parameters.AddWithValue(
                    "$studentId",
                    studentId
                );

                await resetCommand.ExecuteNonQueryAsync();


                // Clear this student's attendance record.
                using var attendanceCommand =
                    connection.CreateCommand();

                attendanceCommand.Transaction = transaction;

                attendanceCommand.CommandText = @"
                    DELETE FROM attendance.AttendanceList
                    WHERE StudentID = $studentId;
                ";

                attendanceCommand.Parameters.AddWithValue(
                    "$studentId",
                    studentId
                );

                await attendanceCommand.ExecuteNonQueryAsync();


                transaction.Commit();

                Console.WriteLine(
                    $"[ADMIN] Student account {studentId} reset."
                );

                return Results.Ok(new
                {
                    message =
                        $"Account {studentId} has been reset. " +
                        "You can now generate a new activation code."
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


        // ------------------------------------------
        // RETRIEVE STUDENT AND ATTENDANCE RECORDS
        // ------------------------------------------

        app.MapGet(
            "/admin/database/students",
            async (HttpContext context) =>
        {
            if (!IsLocalRequest(context))
                return Results.StatusCode(403);

            try
            {
                var students =
                    new List<DatabaseStudentRow>();

                using var connection =
                    CreateAdminConnection(masterDbFile);

                await connection.OpenAsync();

                await AttachAttendanceDatabaseAsync(
                    connection,
                    attendanceDbFile
                );

                using var command =
                    connection.CreateCommand();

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

                using var reader =
                    await command.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    students.Add(new DatabaseStudentRow(
                        reader.GetInt32(0),
                        reader.GetString(1),
                        reader.GetString(2),
                        reader.GetInt32(3) == 1,
                        !reader.IsDBNull(4) &&
                            reader.GetInt32(4) == 1,
                        reader.IsDBNull(5)
                            ? null
                            : reader.GetString(5)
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


    // ------------------------------------------
    // DATABASE CONNECTION HELPERS
    // ------------------------------------------

    private static SqliteConnection CreateAdminConnection(
        string masterDbFile)
    {
        var connectionString =
            new SqliteConnectionStringBuilder
            {
                DataSource = masterDbFile,
                Pooling = false
            }.ToString();

        return new SqliteConnection(connectionString);
    }


    private static async Task AttachAttendanceDatabaseAsync(
        SqliteConnection connection,
        string attendanceDbFile)
    {
        using var attachCommand =
            connection.CreateCommand();

        attachCommand.CommandText =
            "ATTACH DATABASE $attendanceDbFile AS attendance;";

        attachCommand.Parameters.AddWithValue(
            "$attendanceDbFile",
            attendanceDbFile
        );

        await attachCommand.ExecuteNonQueryAsync();
    }


    // ------------------------------------------
    // LOCAL REQUEST CHECK
    // ------------------------------------------

    private static bool IsLocalRequest(HttpContext context)
    {
        var address =
            context.Connection.RemoteIpAddress;

        return address != null &&
               IPAddress.IsLoopback(address);
    }
}


// ------------------------------------------
// RESPONSE AND REQUEST MODELS
// ------------------------------------------

public record DatabaseStudentRow(
    int StudentID,
    string Name,
    string Email,
    bool IsActivated,
    bool Attended,
    string? RecordedAtUtc
);

public record ResetStudentRequest(string StudentEmail);