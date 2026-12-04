using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace Products.API.Auth;

/// <summary>
/// Validated auth configuration plus the resolved token signing key.
/// </summary>
public sealed class AuthSettings
{
  public const int MinimumSigningKeyLength = 32;

  public AuthSettings(AuthOptions options, bool allowEphemeralKey)
  {
    EnsurePositive(options.AccessTokenMinutes, nameof(options.AccessTokenMinutes));
    EnsurePositive(options.AuthorizationCodeSeconds, nameof(options.AuthorizationCodeSeconds));
    EnsurePositive(options.RefreshTokenIdleHours, nameof(options.RefreshTokenIdleHours));
    EnsurePositive(options.RefreshTokenAbsoluteHours, nameof(options.RefreshTokenAbsoluteHours));
    EnsurePositive(options.MaxFailedLogins, nameof(options.MaxFailedLogins));
    EnsurePositive(options.LockoutMinutes, nameof(options.LockoutMinutes));

    Options = options;

    if (string.IsNullOrWhiteSpace(options.SigningKey))
    {
      if (!allowEphemeralKey)
        throw new InvalidOperationException(
          $"Auth:SigningKey is required. Set the Auth__SigningKey environment variable to a random value of at least {MinimumSigningKeyLength} characters.");

      // Development convenience: tokens simply stop being valid when the process restarts.
      IsEphemeralKey = true;
      SigningKey = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(64));
      return;
    }

    if (options.SigningKey.Length < MinimumSigningKeyLength)
      throw new InvalidOperationException($"Auth:SigningKey must be at least {MinimumSigningKeyLength} characters long.");

    SigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.SigningKey));
  }

  public AuthOptions Options { get; }
  public SymmetricSecurityKey SigningKey { get; }
  public bool IsEphemeralKey { get; }

  private static void EnsurePositive(int value, string name)
  {
    if (value <= 0)
      throw new InvalidOperationException($"Auth:{name} must be greater than zero.");
  }
}