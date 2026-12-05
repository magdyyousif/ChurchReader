using System.Collections.Concurrent;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using ChurchReader.Server.Data;
using Microsoft.Extensions.Options;

namespace ChurchReader.Server.Auth;

public static class ChurchReaderClaims
{
    public const string ControllerId = "cr:controller_id";
    public const string ControllerName = "cr:controller_name";
}

public sealed record LoginRequest(string Pin, string? DeviceName);

public sealed record AuthStatusResponse(
    bool Authenticated,
    string? ControllerId,
    string? ControllerName,
    bool IsActiveController,
    string? ActiveControllerId,
    string? ActiveControllerName);

public sealed class AdminAuthService(IOptions<ChurchReaderOptions> options)
{
    private const int MaxFailedAttemptsPerWindow = 10;
    private static readonly TimeSpan RateLimitWindow = TimeSpan.FromMinutes(1);
    private readonly ConcurrentDictionary<string, Queue<DateTimeOffset>> _failedAttempts = new();

    public bool IsRateLimited(string clientKey)
    {
        if (!_failedAttempts.TryGetValue(clientKey, out var queue))
        {
            return false;
        }

        var cutoff = DateTimeOffset.UtcNow - RateLimitWindow;
        lock (queue)
        {
            while (queue.Count > 0 && queue.Peek() < cutoff)
            {
                queue.Dequeue();
            }
            return queue.Count >= MaxFailedAttemptsPerWindow;
        }
    }

    public bool VerifyPin(string? providedPin, string clientKey)
    {
        if (string.IsNullOrEmpty(providedPin))
        {
            RecordFailure(clientKey);
            return false;
        }

        var configured = options.Value.AdminPin ?? string.Empty;
        bool valid;

        if (configured.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
        {
            var expectedHex = configured["sha256:".Length..].Trim();
            var providedHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(providedPin)));
            valid = FixedTimeEqualsUtf8(providedHash.ToLowerInvariant(), expectedHex.ToLowerInvariant());
        }
        else
        {
            valid = FixedTimeEqualsUtf8(providedPin, configured);
        }

        if (!valid)
        {
            RecordFailure(clientKey);
        }
        else
        {
            _failedAttempts.TryRemove(clientKey, out _);
        }

        return valid;
    }

    public static ClaimsPrincipal CreatePrincipal(string controllerId, string controllerName)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.Name, controllerName),
            new Claim(ClaimTypes.Role, "Admin"),
            new Claim(ChurchReaderClaims.ControllerId, controllerId),
            new Claim(ChurchReaderClaims.ControllerName, controllerName)
        };
        var identity = new ClaimsIdentity(claims, "ChurchReaderAdminCookie");
        return new ClaimsPrincipal(identity);
    }

    public static (string? ControllerId, string? ControllerName) ExtractController(ClaimsPrincipal? user)
    {
        if (user?.Identity?.IsAuthenticated != true)
        {
            return (null, null);
        }

        return (
            user.FindFirstValue(ChurchReaderClaims.ControllerId),
            user.FindFirstValue(ChurchReaderClaims.ControllerName) ?? user.Identity.Name);
    }

    private void RecordFailure(string clientKey)
    {
        var queue = _failedAttempts.GetOrAdd(clientKey, _ => new Queue<DateTimeOffset>());
        var now = DateTimeOffset.UtcNow;
        var cutoff = now - RateLimitWindow;
        lock (queue)
        {
            while (queue.Count > 0 && queue.Peek() < cutoff)
            {
                queue.Dequeue();
            }
            queue.Enqueue(now);
        }
    }

    private static bool FixedTimeEqualsUtf8(string left, string right)
    {
        var a = Encoding.UTF8.GetBytes(left);
        var b = Encoding.UTF8.GetBytes(right);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }
}
