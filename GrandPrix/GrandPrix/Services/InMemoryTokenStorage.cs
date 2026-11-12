using System;
using System.IO;
using System.Threading.Tasks;

namespace GrandPrix.Services;

public class InMemoryTokenStorage : ISecureTokenStorage
{
    private readonly string _filePath;

    public InMemoryTokenStorage()
    {
        string folder = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData
        );

        _filePath = Path.Combine(folder, "student_token.txt");
    }

    public async Task<string?> GetTokenAsync()
    {
        if (!File.Exists(_filePath))
            return null;

        string token = await File.ReadAllTextAsync(_filePath);

        return string.IsNullOrWhiteSpace(token) ? null : token;
    }

    public async Task SaveTokenAsync(string token)
    {
        string? folder = Path.GetDirectoryName(_filePath);

        if (!string.IsNullOrEmpty(folder))
            Directory.CreateDirectory(folder);

        await File.WriteAllTextAsync(_filePath, token);
    }

    public Task ClearTokenAsync()
    {
        if (File.Exists(_filePath))
            File.Delete(_filePath);

        return Task.CompletedTask;
    }
}