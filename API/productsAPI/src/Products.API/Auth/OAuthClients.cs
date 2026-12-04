using System.Security.Cryptography;
using System.Text;

namespace Products.API.Auth;

public static class GrantTypes
{
  public const string AuthorizationCode = "authorization_code";
  public const string RefreshToken = "refresh_token";
  public const string ClientCredentials = "client_credentials";

  public static readonly IReadOnlyList<string> All = new[] { AuthorizationCode, RefreshToken, ClientCredentials };
}

public sealed class OAuthClient
{
  public OAuthClient(string clientId, ClientOptions options)
  {
    ClientId = clientId;
    Secret = string.IsNullOrEmpty(options.Secret) ? null : options.Secret;
    RedirectUris = options.RedirectUris;
    Scopes = options.Scopes;
    GrantTypes = options.GrantTypes;
  }

  public string ClientId { get; }
  public string? Secret { get; }
  public IReadOnlyList<string> RedirectUris { get; }
  public IReadOnlyList<string> Scopes { get; }
  public IReadOnlyList<string> GrantTypes { get; }

  /// <summary>
  /// Confidential clients must authenticate; public clients (the desktop app) rely on PKCE instead.
  /// </summary>
  public bool IsConfidential => Secret is not null;

  public bool AllowsGrant(string grantType) => GrantTypes.Contains(grantType, StringComparer.Ordinal);

  // Exact string match as required by the OAuth 2.0 security best practices (no prefix or wildcard matching).
  public bool AllowsRedirectUri(string? redirectUri) =>
    !string.IsNullOrEmpty(redirectUri) && RedirectUris.Contains(redirectUri, StringComparer.Ordinal);

  public bool SecretMatches(string? presented)
  {
    if (Secret is null || presented is null)
      return false;

    // Hashing first makes both sides the same length, so the comparison leaks nothing about the secret.
    return CryptographicOperations.FixedTimeEquals(
      SHA256.HashData(Encoding.UTF8.GetBytes(presented)),
      SHA256.HashData(Encoding.UTF8.GetBytes(Secret)));
  }

  /// <summary>
  /// Returns the space-delimited scope to grant, defaulting to every scope of the client, or null when
  /// the request asks for something this client is not allowed to have.
  /// </summary>
  public string? ResolveScope(string? requested)
  {
    if (string.IsNullOrWhiteSpace(requested))
      return string.Join(' ', Scopes);

    var scopes = requested.Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToList();

    return scopes.Count > 0 && scopes.All(scope => Scopes.Contains(scope, StringComparer.Ordinal))
      ? string.Join(' ', scopes)
      : null;
  }
}

public sealed class ClientRegistry
{
  private readonly Dictionary<string, OAuthClient> clients = new(StringComparer.OrdinalIgnoreCase);

  public ClientRegistry(AuthSettings settings, ILogger<ClientRegistry> logger)
  {
    foreach (var (clientId, options) in settings.Options.Clients)
    {
      var unknown = options.GrantTypes.Where(grant => !GrantTypes.All.Contains(grant)).ToList();
      if (unknown.Count > 0)
      {
        logger.LogWarning("El cliente OAuth {clientId} se ignora: tipos de grant desconocidos {grants}", clientId, unknown);
        continue;
      }

      // Without a secret anyone could request tokens with the service's privileges, so it stays disabled.
      if (options.GrantTypes.Contains(GrantTypes.ClientCredentials) && string.IsNullOrEmpty(options.Secret))
      {
        logger.LogWarning("El cliente OAuth {clientId} esta deshabilitado: configure Auth__Clients__{clientId}__Secret", clientId, clientId);
        continue;
      }

      clients[clientId] = new OAuthClient(clientId, options);
    }
  }

  public OAuthClient? Find(string? clientId) =>
    !string.IsNullOrEmpty(clientId) && clients.TryGetValue(clientId, out var client) ? client : null;
}