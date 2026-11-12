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

            CREATE TABLE IF NOT EXISTS ClassroomOtp (
                Id INTEGER PRIMARY KEY CHECK (Id = 1),
                OtpHash TEXT NOT NULL,
                IssuedAtUtc TEXT NOT NULL,
                ExpiresAtUtc TEXT NOT NULL
            );
        ";

        command.ExecuteNonQuery();
    }


    // ==========================================
    // STUDENT ROSTER
    // ==========================================

    public static async Task<int> ImportStudentRosterAsync(
        string dbFileName,
        string csvFilePath)
    {
        if (!File.Exists(csvFilePath))
            throw new FileNotFoundException(
                "Student roster file not found.",
                csvFilePath
            );

        using var connection = new SqliteConnection($"Data Source={dbFileName}");
        await connection.OpenAsync();

        using var transaction = connection.BeginTransaction();

        int importedCount = 0;

        await foreach (string line in File.ReadLinesAsync(csvFilePath))
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;

            string[] parts = line.Split(',', 3);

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


    // ==========================================
    // STUDENT ACTIVATION
    // ==========================================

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
            "$email",
            studentEmail.Trim().ToLowerInvariant()
        );

        var result = await checkCommand.ExecuteScalarAsync();

        if (result == null || Convert.ToInt32(result) == 1)
            return null;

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
            "$email",
            studentEmail.Trim().ToLowerInvariant()
        );

        int rowsAffected = await updateCommand.ExecuteNonQueryAsync();

        return rowsAffected > 0 ? activationCode : null;
    }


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
            "$email",
            studentEmail.Trim().ToLowerInvariant()
        );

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
                    false,
                    "Student not found in the approved roster."
                );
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
                false,
                "This student is already registered."
            );
        }

        if (string.IsNullOrEmpty(storedCodeHash) ||
            string.IsNullOrEmpty(expiryTime))
        {
            return new RegistrationResult(
                false,
                "No activation code has been issued."
            );
        }

        if (!DateTimeOffset.TryParse(
                expiryTime,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out DateTimeOffset expiresAt) ||
            DateTimeOffset.UtcNow > expiresAt)
        {
            return new RegistrationResult(
                false,
                "Activation code has expired."
            );
        }

        string submittedCodeHash = HashSecret(activationCode);

        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(storedCodeHash),
                Encoding.UTF8.GetBytes(submittedCodeHash)))
        {
            return new RegistrationResult(
                false,
                "Incorrect activation code."
            );
        }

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
            "$registered",
            DateTimeOffset.UtcNow.ToString("O")
        );
        updateCommand.Parameters.AddWithValue("$id", studentId);

        int rowsAffected = await updateCommand.ExecuteNonQueryAsync();

        if (rowsAffected == 0)
        {
            return new RegistrationResult(
                false,
                "Account activation failed."
            );
        }

        transaction.Commit();

        return new RegistrationResult(
            true,
            "Registration successful.",
            studentId,
            token
        );
    }


    // ==========================================
    // STUDENT TOKEN VALIDATION
    // ==========================================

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
    // CLASSROOM OTP
    // ==========================================

    // Generates a new six-digit classroom OTP.
    // The previous OTP is replaced immediately.
    // Valid for five minutes.

    public static async Task<string?> IssueClassroomOtpAsync(
        string dbFileName)
    {
        using var connection = new SqliteConnection($"Data Source={dbFileName}");
        await connection.OpenAsync();

        string otp = RandomNumberGenerator
            .GetInt32(0, 1_000_000)
            .ToString("D6");

        string otpHash = HashSecret(otp);

        DateTimeOffset issuedAt = DateTimeOffset.UtcNow;
        DateTimeOffset expiresAt = issuedAt.AddMinutes(5);

        var command = connection.CreateCommand();

        command.CommandText = @"
            INSERT INTO ClassroomOtp
                (Id, OtpHash, IssuedAtUtc, ExpiresAtUtc)
            VALUES
                (1, $hash, $issued, $expires)
            ON CONFLICT(Id) DO UPDATE SET
                OtpHash = excluded.OtpHash,
                IssuedAtUtc = excluded.IssuedAtUtc,
                ExpiresAtUtc = excluded.ExpiresAtUtc;
        ";

        command.Parameters.AddWithValue("$hash", otpHash);
        command.Parameters.AddWithValue("$issued", issuedAt.ToString("O"));
        command.Parameters.AddWithValue("$expires", expiresAt.ToString("O"));

        await command.ExecuteNonQueryAsync();

        return otp;
    }


    // Checks whether the submitted classroom OTP is correct
    // and has not expired.

    public static async Task<OtpValidationResult> ValidateClassroomOtpAsync(
        string dbFileName,
        string submittedOtp)
    {
        using var connection = new SqliteConnection($"Data Source={dbFileName}");
        await connection.OpenAsync();

        var command = connection.CreateCommand();

        command.CommandText = @"
            SELECT OtpHash, ExpiresAtUtc
            FROM ClassroomOtp
            WHERE Id = 1;
        ";

        using var reader = await command.ExecuteReaderAsync();

        if (!await reader.ReadAsync())
        {
            return new OtpValidationResult(
                false,
                "No classroom OTP has been issued."
            );
        }

        string storedHash = reader.GetString(0);
        string expiryTime = reader.GetString(1);

        await reader.CloseAsync();

        if (!DateTimeOffset.TryParse(
                expiryTime,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out DateTimeOffset expiresAt))
        {
            return new OtpValidationResult(
                false,
                "The classroom OTP is invalid."
            );
        }

        if (DateTimeOffset.UtcNow >= expiresAt)
        {
            return new OtpValidationResult(
                false,
                "The classroom OTP has expired. Please ask the lecturer for a new one."
            );
        }

        string submittedHash = HashSecret(submittedOtp);

        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(storedHash),
                Encoding.UTF8.GetBytes(submittedHash)))
        {
            return new OtpValidationResult(
                false,
                "Incorrect classroom OTP."
            );
        }

        return new OtpValidationResult(
            true,
            "Classroom OTP accepted."
        );
    }


    // ==========================================
    // ATTENDANCE DATABASE
    // ==========================================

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


    // Records attendance.
    // Repeated submissions preserve the original attendance time.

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
            "$time",
            DateTimeOffset.UtcNow.ToString("O")
        );

        int rowsAffected = await command.ExecuteNonQueryAsync();

        return rowsAffected > 0;
    }


    // Checks whether the student has attended.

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


    // ==========================================
    // STUDENT ACCOUNT RESET
    // ==========================================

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

    private static string CreateStudentToken()
    {
        byte[] tokenBytes = RandomNumberGenerator.GetBytes(16);

        return Convert.ToHexString(tokenBytes);
    }


    private static string HashSecret(string secret)
    {
        byte[] secretBytes = Encoding.UTF8.GetBytes(secret);

        byte[] hashBytes = SHA256.HashData(secretBytes);

        return Convert.ToHexString(hashBytes);
    }
}


// ==========================================
// RESULT MODELS
// ==========================================

public record RegistrationResult(
    bool Success,
    string Message,
    int? StudentId = null,
    string? Token = null
);

public record OtpValidationResult(
    bool Success,
    string Message
);