using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Globalization;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

public static class DatabaseManager
{
    // ==========================================
    // MASTER DATABASE
    // ==========================================

    // Creates the database responsible for student identification.
    public static void InitializeMasterDatabase(string dbFileName)
    {
        using var connection = new SqliteConnection($"Data Source={dbFileName}");
        connection.Open();

        var command = connection.CreateCommand();

        command.CommandText = @"
            CREATE TABLE IF NOT EXISTS Students (
                StudentID INTEGER PRIMARY KEY,
                Name TEXT NOT NULL,
                Email TEXT NOT NULL UNIQUE,
                ActivationCodeHash TEXT,
                ActivationCodeExpiresUtc TEXT,
                TokenHash TEXT UNIQUE,
                IsActivated INTEGER NOT NULL DEFAULT 0,
                RegisteredAtUtc TEXT
            );
        ";

        command.ExecuteNonQuery();
    }


    // Imports the pre-approved student roster from a CSV file.
    // Expected format: StudentID,Name,Email
    // Existing students are not overwritten.
    public static async Task<int> ImportStudentRosterAsync(
        string dbFileName,
        string csvFilePath)
    {
        if (!File.Exists(csvFilePath))
            throw new FileNotFoundException("Student roster file not found.", csvFilePath);

        using var connection = new SqliteConnection($"Data Source={dbFileName}");
        await connection.OpenAsync();

        using var transaction = connection.BeginTransaction();

        int importedCount = 0;

        await foreach (string line in File.ReadLinesAsync(csvFilePath))
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;

            string[] parts = line.Split(',', 3);

            // Skip the header or malformed rows.
            if (parts.Length != 3 ||
                !int.TryParse(parts[0].Trim(), out int studentId))
            {
                continue;
            }

            string studentName = parts[1].Trim().Trim('"');
            string studentEmail = parts[2].Trim().Trim('"').ToLowerInvariant();

            if (string.IsNullOrWhiteSpace(studentName) ||
                string.IsNullOrWhiteSpace(studentEmail))
            {
                continue;
            }

            var command = connection.CreateCommand();
            command.Transaction = transaction;

            command.CommandText = @"
                INSERT OR IGNORE INTO Students
                    (StudentID, Name, Email)
                VALUES
                    ($id, $name, $email);
            ";

            command.Parameters.AddWithValue("$id", studentId);
            command.Parameters.AddWithValue("$name", studentName);
            command.Parameters.AddWithValue("$email", studentEmail);

            importedCount += await command.ExecuteNonQueryAsync();
        }

        transaction.Commit();

        return importedCount;
    }


    // Lecturer generates an activation code for an existing student.
    // Returns the original code so it can be given to the student in person.
    // Returns null if the student doesn't exist or is already activated.
    public static async Task<string?> IssueActivationCodeAsync(
        string dbFileName,
        string studentEmail)
    {
        using var connection = new SqliteConnection($"Data Source={dbFileName}");
        await connection.OpenAsync();

        var checkCommand = connection.CreateCommand();

        checkCommand.CommandText = @"
            SELECT IsActivated
            FROM Students
            WHERE Email = $email COLLATE NOCASE;
        ";

        checkCommand.Parameters.AddWithValue(
            "$email", studentEmail.Trim().ToLowerInvariant());

        var result = await checkCommand.ExecuteScalarAsync();

        if (result == null || Convert.ToInt32(result) == 1)
            return null;

        // Generate a nine-digit activation code.
        string activationCode =
            RandomNumberGenerator.GetInt32(0, 1_000_000_000).ToString("D9");

        string codeHash = HashSecret(activationCode);

        string expiryTime =
            DateTimeOffset.UtcNow.AddMinutes(15).ToString("O");

        var updateCommand = connection.CreateCommand();

        updateCommand.CommandText = @"
            UPDATE Students
            SET ActivationCodeHash = $hash,
                ActivationCodeExpiresUtc = $expiry
            WHERE Email = $email COLLATE NOCASE
              AND IsActivated = 0;
        ";

        updateCommand.Parameters.AddWithValue("$hash", codeHash);
        updateCommand.Parameters.AddWithValue("$expiry", expiryTime);
        updateCommand.Parameters.AddWithValue(
            "$email", studentEmail.Trim().ToLowerInvariant());

        int rowsAffected = await updateCommand.ExecuteNonQueryAsync();

        return rowsAffected > 0 ? activationCode : null;
    }


    // Activates a student account and issues its permanent token.
    public static async Task<RegistrationResult> ActivateStudentAsync(
        string dbFileName,
        string studentName,
        string studentEmail,
        string activationCode)
    {
        using var connection = new SqliteConnection($"Data Source={dbFileName}");
        await connection.OpenAsync();

        using var transaction = connection.BeginTransaction();

        var command = connection.CreateCommand();
        command.Transaction = transaction;

        command.CommandText = @"
            SELECT StudentID, IsActivated,
                   ActivationCodeHash, ActivationCodeExpiresUtc
            FROM Students
            WHERE Email = $email COLLATE NOCASE
              AND Name = $name COLLATE NOCASE;
        ";

        command.Parameters.AddWithValue(
            "$email", studentEmail.Trim().ToLowerInvariant());

        command.Parameters.AddWithValue("$name", studentName.Trim());

        int studentId;
        int isActivated;
        string? storedCodeHash;
        string? expiryTime;

        using (var reader = await command.ExecuteReaderAsync())
        {
            if (!await reader.ReadAsync())
            {
                return new RegistrationResult(
                    false, "Student not found in the approved roster.");
            }

            studentId = reader.GetInt32(0);
            isActivated = reader.GetInt32(1);

            storedCodeHash = reader.IsDBNull(2)
                ? null
                : reader.GetString(2);

            expiryTime = reader.IsDBNull(3)
                ? null
                : reader.GetString(3);
        }

        if (isActivated == 1)
        {
            return new RegistrationResult(
                false, "This student is already registered.");
        }

        if (string.IsNullOrEmpty(storedCodeHash) ||
            string.IsNullOrEmpty(expiryTime))
        {
            return new RegistrationResult(
                false, "No activation code has been issued.");
        }

        if (!DateTimeOffset.TryParse(
                expiryTime,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out DateTimeOffset expiresAt) ||
            DateTimeOffset.UtcNow > expiresAt)
        {
            return new RegistrationResult(
                false, "Activation code has expired.");
        }

        string submittedCodeHash = HashSecret(activationCode);

        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(storedCodeHash),
                Encoding.UTF8.GetBytes(submittedCodeHash)))
        {
            return new RegistrationResult(
                false, "Incorrect activation code.");
        }

        // Generate the permanent token.
        string token = CreateStudentToken();
        string tokenHash = HashSecret(token);

        var updateCommand = connection.CreateCommand();
        updateCommand.Transaction = transaction;

        updateCommand.CommandText = @"
            UPDATE Students
            SET TokenHash = $token,
                IsActivated = 1,
                ActivationCodeHash = NULL,
                ActivationCodeExpiresUtc = NULL,
                RegisteredAtUtc = $registered
            WHERE StudentID = $id
              AND IsActivated = 0;
        ";

        updateCommand.Parameters.AddWithValue("$token", tokenHash);
        updateCommand.Parameters.AddWithValue(
            "$registered", DateTimeOffset.UtcNow.ToString("O"));
        updateCommand.Parameters.AddWithValue("$id", studentId);

        int rowsAffected = await updateCommand.ExecuteNonQueryAsync();

        if (rowsAffected == 0)
        {
            return new RegistrationResult(
                false, "Account activation failed.");
        }

        transaction.Commit();

        // The original token is returned once to the phone.
        // Only its hash is stored in the Master DB.
        return new RegistrationResult(
            true, "Registration successful.", studentId, token);
    }


    // Finds the student associated with a permanent token.
    // Returns null if the token is invalid.
    public static async Task<int?> GetStudentByTokenAsync(
        string dbFileName,
        string studentToken)
    {
        using var connection = new SqliteConnection($"Data Source={dbFileName}");
        await connection.OpenAsync();

        var command = connection.CreateCommand();

        command.CommandText = @"
            SELECT StudentID
            FROM Students
            WHERE TokenHash = $token;
        ";

        command.Parameters.AddWithValue("$token", HashSecret(studentToken));

        var result = await command.ExecuteScalarAsync();

        if (result != null && result != DBNull.Value)
            return Convert.ToInt32(result);

        return null;
    }


    // ==========================================
    // ATTENDANCE DATABASE
    // ==========================================

    // Creates the database responsible for attendance records.
    public static void InitializeAttendanceDatabase(string dbFileName)
    {
        using var connection = new SqliteConnection($"Data Source={dbFileName}");
        connection.Open();

        var command = connection.CreateCommand();

        command.CommandText = @"
            CREATE TABLE IF NOT EXISTS AttendanceList (
                StudentID INTEGER PRIMARY KEY,
                Attended INTEGER NOT NULL DEFAULT 0
                    CHECK (Attended IN (0, 1)),
                RecordedAtUtc TEXT
            );
        ";

        command.ExecuteNonQuery();
    }


    // Records attendance using the verified StudentID.
    // Repeated submissions do not overwrite the original attendance time.
    public static async Task<bool> RecordAttendanceAsync(
        string dbFileName,
        int studentId)
    {
        using var connection = new SqliteConnection($"Data Source={dbFileName}");
        await connection.OpenAsync();

        var command = connection.CreateCommand();

        command.CommandText = @"
            INSERT INTO AttendanceList
                (StudentID, Attended, RecordedAtUtc)
            VALUES
                ($id, 1, $time)
            ON CONFLICT(StudentID) DO UPDATE SET
                Attended = 1,
                RecordedAtUtc = COALESCE(
                    AttendanceList.RecordedAtUtc,
                    excluded.RecordedAtUtc
                );
        ";

        command.Parameters.AddWithValue("$id", studentId);
        command.Parameters.AddWithValue(
            "$time", DateTimeOffset.UtcNow.ToString("O"));

        int rowsAffected = await command.ExecuteNonQueryAsync();

        return rowsAffected > 0;
    }


    // Returns true if the student attended, false if not.
    public static async Task<bool> GetAttendanceStatusAsync(
        string dbFileName,
        int studentId)
    {
        using var connection = new SqliteConnection($"Data Source={dbFileName}");
        await connection.OpenAsync();

        var command = connection.CreateCommand();

        command.CommandText = @"
            SELECT EXISTS (
                SELECT 1
                FROM AttendanceList
                WHERE StudentID = $id
                  AND Attended = 1
            );
        ";

        command.Parameters.AddWithValue("$id", studentId);

        var result = await command.ExecuteScalarAsync();

        return Convert.ToInt32(result) == 1;
    }

    // in case something goes wrong, here is a way to reset the student's account so they can sign in again
    public static async Task<bool> ResetStudentRegistrationAsync(
        string dbFileName,
        int studentId)
    {
        using var connection = new SqliteConnection($"Data Source={dbFileName}");
        await connection.OpenAsync();

        var command = connection.CreateCommand();

        command.CommandText = @"
            UPDATE Students
            SET TokenHash = NULL,
                IsActivated = 0,
                ActivationCodeHash = NULL,
                ActivationCodeExpiresUtc = NULL,
                RegisteredAtUtc = NULL
            WHERE StudentID = $id;
        ";

        command.Parameters.AddWithValue("$id", studentId);

        int rowsAffected = await command.ExecuteNonQueryAsync();

        return rowsAffected > 0;
    }


    // ==========================================
    // SECURITY HELPERS
    // ==========================================

    // Generates a permanent token with 128 bits of randomness.
    private static string CreateStudentToken()
    {
        byte[] tokenBytes = RandomNumberGenerator.GetBytes(16);

        return Convert.ToHexString(tokenBytes);
    }


    // Hashes activation codes and permanent tokens before database storage.
    private static string HashSecret(string secret)
    {
        byte[] secretBytes = Encoding.UTF8.GetBytes(secret);

        byte[] hashBytes = SHA256.HashData(secretBytes);

        return Convert.ToHexString(hashBytes);
    }
}


// Returned by ActivateStudentAsync.
public record RegistrationResult(
    bool Success,
    string Message,
    int? StudentId = null,
    string? Token = null
);