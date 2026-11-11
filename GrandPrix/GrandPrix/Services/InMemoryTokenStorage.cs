using System.Threading.Tasks;

namespace GrandPrix.Services;

public class InMemoryTokenStorage : ISecureTokenStorage
{
    private static string? _token;

    public Task<string?> GetTokenAsync()
    {
        return Task.FromResult(_token);
    }

    public Task SaveTokenAsync(string token)
    {
        _token = token;
        return Task.CompletedTask;
    }

    public Task ClearTokenAsync()
    {
        _token = null;
        return Task.CompletedTask;
    }
}