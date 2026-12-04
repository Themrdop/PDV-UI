namespace Products.API.Auth;

public class AuthOptions
{
  public const string SectionName = "Auth";

  public string Issuer { get; set; } = "pdv-api";
  public string Audience { get; set; } = "pdv-api";

  /// <summary>
  /// HMAC-SHA256 key of at least 32 characters. Required outside Development and it must come from the
  /// environment or a secret store (Auth__SigningKey), never from source control.
  /// </summary>
  public string? SigningKey { get; set; }

  public int AccessTokenMinutes { get; set; } = 15;
  public int AuthorizationCodeSeconds { get; set; } = 60;
  public int RefreshTokenIdleHours { get; set; } = 12;
  public int RefreshTokenAbsoluteHours { get; set; } = 168;
  public int MaxFailedLogins { get; set; } = 5;
  public int LockoutMinutes { get; set; } = 5;

  public BootstrapAdminOptions Bootstrap { get; set; } = new();

  /// <summary>
  /// Registered OAuth clients keyed by client_id. A client that allows client_credentials is only enabled when a Secret is set.
  /// </summary>
  public Dictionary<string, ClientOptions> Clients { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public class BootstrapAdminOptions
{
  public string? Email { get; set; }
  public string? Password { get; set; }
  public string Name { get; set; } = "Administrador";
}

public class ClientOptions
{
  public string? Secret { get; set; }
  public string[] RedirectUris { get; set; } = Array.Empty<string>();
  public string[] Scopes { get; set; } = Array.Empty<string>();
  public string[] GrantTypes { get; set; } = Array.Empty<string>();
}