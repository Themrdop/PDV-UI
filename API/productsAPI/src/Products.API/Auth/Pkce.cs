using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;

namespace Products.API.Auth;

/// <summary>
/// RFC 7636 helpers. Only the S256 method is supported; "plain" offers no protection and is rejected.
/// </summary>
public static partial class Pkce
{
  public const string S256 = "S256";

  [GeneratedRegex(@"^[A-Za-z0-9._~-]{43,128}\z")]
  private static partial Regex VerifierPattern();

  // BASE64URL(SHA-256) is always exactly 43 characters.
  [GeneratedRegex(@"^[A-Za-z0-9_-]{43}\z")]
  private static partial Regex ChallengePattern();

  public static bool IsValidVerifier(string? verifier) => verifier is not null && VerifierPattern().IsMatch(verifier);

  public static bool IsValidChallenge(string? challenge) => challenge is not null && ChallengePattern().IsMatch(challenge);

  public static string ComputeChallenge(string verifier) =>
    WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

  public static bool Verify(string verifier, string challenge) =>
    CryptographicOperations.FixedTimeEquals(
      Encoding.ASCII.GetBytes(ComputeChallenge(verifier)),
      Encoding.ASCII.GetBytes(challenge));
}