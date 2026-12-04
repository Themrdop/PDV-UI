using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;

namespace Products.API.Auth;

/// <summary>
/// Slows down password guessing by temporarily locking a username after repeated failures. Keyed by the
/// submitted username (whether or not it exists) so the lockout itself reveals nothing about accounts.
/// </summary>
public sealed class LoginThrottle
{
  private readonly IMemoryCache cache;
  private readonly AuthOptions options;

  public LoginThrottle(IMemoryCache cache, AuthSettings settings)
  {
    this.cache = cache;
    options = settings.Options;
  }

  public bool IsLocked(string username) =>
    cache.TryGetValue(Key(username), out Attempts? attempts) && attempts!.LockedUntil > DateTime.UtcNow;

  public void RecordFailure(string username)
  {
    var attempts = cache.GetOrCreate(Key(username), entry =>
    {
      entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(Math.Max(15, options.LockoutMinutes + 1));
      return new Attempts();
    })!;

    lock (attempts)
    {
      attempts.Failures++;

      if (attempts.Failures >= options.MaxFailedLogins)
      {
        attempts.LockedUntil = DateTime.UtcNow.AddMinutes(options.LockoutMinutes);
        attempts.Failures = 0;
      }
    }
  }

  public void Reset(string username) => cache.Remove(Key(username));

  // Hashing bounds the key size regardless of what an attacker submits.
  private static string Key(string username) =>
    "login:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(username.Trim().ToLowerInvariant())));

  private sealed class Attempts
  {
    public int Failures;
    public DateTime? LockedUntil;
  }
}