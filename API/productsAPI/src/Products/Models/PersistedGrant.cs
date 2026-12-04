namespace Products.Models
{
  /// <summary>
  /// Server-side record of a single-use OAuth artifact (authorization code or refresh token).
  /// </summary>
  public class PersistedGrant
  {
    public const string AuthorizationCode = "authorization_code";
    public const string RefreshToken = "refresh_token";

    /// <summary>
    /// SHA-256 hash of the opaque value given to the client, so a database leak cannot be replayed.
    /// </summary>
    public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string SubjectId { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;
    public string Scope { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    /// <summary>
    /// Absolute end of a refresh-token chain; copied unchanged when the token is rotated.
    /// </summary>
    public DateTime SessionExpiresAt { get; set; }
    public string? CodeChallenge { get; set; }
    public string? RedirectUri { get; set; }
  }
}