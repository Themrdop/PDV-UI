using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.Tokens;

namespace Products.API.Auth;

public sealed record AccessToken(string Value, int ExpiresInSeconds);

public sealed class TokenService
{
  private static readonly JwtSecurityTokenHandler Handler = new();

  private readonly AuthSettings settings;

  public TokenService(AuthSettings settings)
  {
    this.settings = settings;
  }

  public AccessToken CreateForUser(User user, string clientId, string scope) =>
    Create(new List<Claim>
    {
      new(JwtRegisteredClaimNames.Sub, user.Id),
      new("name", $"{user.Name} {user.LastName}".Trim()),
      new("email", user.Email),
      new("role", user.Role),
    }, clientId, scope);

  public AccessToken CreateForClient(OAuthClient client, string scope) =>
    Create(new List<Claim> { new(JwtRegisteredClaimNames.Sub, client.ClientId) }, client.ClientId, scope);

  /// <summary>
  /// 256 bits of randomness: authorization codes and refresh tokens are opaque, unguessable and stored only as hashes.
  /// </summary>
  public static string NewOpaqueToken() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

  public static string HashOpaqueToken(string token) =>
    WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

  private AccessToken Create(List<Claim> claims, string clientId, string scope)
  {
    var now = DateTime.UtcNow;
    var lifetime = TimeSpan.FromMinutes(settings.Options.AccessTokenMinutes);

    claims.Add(new Claim("scope", scope));
    claims.Add(new Claim("client_id", clientId));
    claims.Add(new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")));
    claims.Add(new Claim(JwtRegisteredClaimNames.Iat, EpochTime.GetIntDate(now).ToString(CultureInfo.InvariantCulture), ClaimValueTypes.Integer64));

    var token = new JwtSecurityToken(
      settings.Options.Issuer,
      settings.Options.Audience,
      claims,
      now,
      now.Add(lifetime),
      new SigningCredentials(settings.SigningKey, SecurityAlgorithms.HmacSha256));

    // RFC 9068 JWT profile for OAuth 2.0 access tokens.
    token.Header["typ"] = "at+jwt";

    return new AccessToken(Handler.WriteToken(token), (int)lifetime.TotalSeconds);
  }
}