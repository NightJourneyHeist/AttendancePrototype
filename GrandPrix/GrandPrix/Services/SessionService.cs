using System;
using System.Threading.Tasks;

namespace GrandPrix.Services;


// ------------------------------------------
// SECURE STORAGE INTERFACE
// ------------------------------------------

// The platform-specific implementation will use
// Android's secure storage.

public interface ISecureTokenStorage
{
    Task<string?> GetTokenAsync();

    Task SaveTokenAsync(string token);

    Task ClearTokenAsync();
}


// ------------------------------------------
// SESSION SERVICE
// ------------------------------------------

public class SessionService
{
    private readonly ISecureTokenStorage _storage;

    public SessionService(ISecureTokenStorage storage)
    {
        _storage = storage;
    }


    // Retrieve the saved token.
    public Task<string?> GetTokenAsync()
    {
        return _storage.GetTokenAsync();
    }


    // Check whether a student has a saved session.
    public async Task<bool> HasSessionAsync()
    {
        string? token = await _storage.GetTokenAsync();

        return !string.IsNullOrWhiteSpace(token);
    }


    // Save the token received after registration.
    public Task SaveTokenAsync(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw new ArgumentException("Invalid student token.");

        return _storage.SaveTokenAsync(token);
    }


    // Clear the saved session.
    public Task ClearSessionAsync()
    {
        return _storage.ClearTokenAsync();
    }
}