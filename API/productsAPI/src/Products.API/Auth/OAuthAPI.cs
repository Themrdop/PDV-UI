using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Primitives;

namespace Products.API.Auth;

/// <summary>
/// The parameters of an OAuth 2.0 authorization request (RFC 6749 section 4.1.1 + PKCE).
/// </summary>
internal sealed record AuthorizeRequest(string ClientId,
                                        string RedirectUri,
                                        string ResponseType,
                                        string Scope,
                                        string State,
                                        string CodeChallenge,
                                        string CodeChallengeMethod)
{
  public static AuthorizeRequest From(IEnumerable<KeyValuePair<string, StringValues>> values)
  {
    var map = values.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

    // A parameter sent more than once is ambiguous, so it is treated as missing.
    string Single(string key) => map.TryGetValue(key, out var value) && value.Count == 1 ? value[0] ?? string.Empty : string.Empty;

    return new AuthorizeRequest(Single("client_id"),
                                Single("redirect_uri"),
                                Single("response_type"),
                                Single("scope"),
                                Single("state"),
                                Single("code_challenge"),
                                Single("code_challenge_method"));
  }
}

internal sealed record TokenResponse([property: JsonPropertyName("access_token")] string AccessToken,
                                     [property: JsonPropertyName("token_type")] string TokenType,
                                     [property: JsonPropertyName("expires_in")] int ExpiresIn,
                                     [property: JsonPropertyName("scope")] string Scope,
                                     [property: JsonPropertyName("refresh_token"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RefreshToken);

internal sealed record OAuthError([property: JsonPropertyName("error")] string Error,
                                  [property: JsonPropertyName("error_description")] string Description);

internal sealed record UserInfoResponse(string Sub, string Name, string Email, string Role);

/// <summary>
/// OAuth 2.0 authorization server: authorization code + PKCE for the desktop app, refresh token rotation and
/// client credentials for background services. Users are the ones managed through <see cref="UserAPI"/>.
/// </summary>
public class OAuthAPI
{
  private const int MaxStateLength = 512;
  private const int MaxCredentialLength = 256;

  internal static IResult ShowLogin(HttpContext context, ClientRegistry clients)
  {
    var request = AuthorizeRequest.From(context.Request.Query);
    var (failure, _, _) = Validate(context, request, clients);

    return failure ?? Html(context, LoginPage.Render(request));
  }

  internal static async Task<IResult> Login(HttpContext context,
                                            ClientRegistry clients,
                                            IUserRepository userRepository,
                                            IGrantRepository grantRepository,
                                            LoginThrottle throttle,
                                            AuthSettings settings,
                                            ILogger<OAuthAPI> logger,
                                            CancellationToken cancellationToken)
  {
    if (!context.Request.HasFormContentType)
      return Html(context, LoginPage.RenderError("La solicitud no es válida."), StatusCodes.Status400BadRequest);

    var form = await context.Request.ReadFormAsync(cancellationToken);
    var request = AuthorizeRequest.From(form);

    // Everything is validated again: the hidden fields of the form are attacker-controlled input.
    var (failure, client, scope) = Validate(context, request, clients);
    if (failure is not null)
      return failure;

    var username = (Param(form, "username") ?? string.Empty).Trim();
    var password = Param(form, "password") ?? string.Empty;

    if (username.Length == 0 || password.Length == 0)
      return Html(context, LoginPage.Render(request, "Ingrese su correo y contraseña."));

    if (throttle.IsLocked(username))
      return Html(context, LoginPage.Render(request, "Demasiados intentos fallidos. Intente de nuevo en unos minutos."));

    try
    {
      var user = username.Length <= MaxCredentialLength && password.Length <= MaxCredentialLength
        ? await userRepository.GetUserByEmail(username, cancellationToken)
        : null;

      // Accounts that still hold a plaintext password (empty salt) cannot log in until they are migrated.
      var valid = user is not null && !string.IsNullOrEmpty(user.Salt) && PasswordHasher.Verify(password, user.Password, user.Salt);
      if (user is null || string.IsNullOrEmpty(user.Salt))
        PasswordHasher.VerifyDecoy(password);

      if (!valid)
      {
        throttle.RecordFailure(username);
        logger?.LogWarning("Inicio de sesion fallido para el cliente {clientId}", client!.ClientId);

        return Html(context, LoginPage.Render(request, "Correo o contraseña incorrectos."));
      }

      throttle.Reset(username);

      if (!Roles.IsValid(user!.Role))
        return Html(context, LoginPage.Render(request, "Su cuenta no tiene un rol válido. Contacte al administrador."));

      var now = DateTime.UtcNow;
      var code = TokenService.NewOpaqueToken();

      await grantRepository.Store(new PersistedGrant
      {
        Id = TokenService.HashOpaqueToken(code),
        Type = PersistedGrant.AuthorizationCode,
        SubjectId = user.Id,
        ClientId = client!.ClientId,
        Scope = scope!,
        CreatedAt = now,
        ExpiresAt = now.AddSeconds(settings.Options.AuthorizationCodeSeconds),
        SessionExpiresAt = now.AddHours(settings.Options.RefreshTokenAbsoluteHours),
        CodeChallenge = request.CodeChallenge,
        RedirectUri = request.RedirectUri,
      }, cancellationToken);

      logger?.LogInformation("Se emitio un codigo de autorizacion para el usuario {userId}", user.Id);

      return Redirect(context, request, ("code", code));
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
      logger?.LogError("Error en el inicio de sesion, exception: {ex}", ex);

      return Html(context, LoginPage.Render(request, "Ocurrió un error. Intente de nuevo."), StatusCodes.Status500InternalServerError);
    }
  }

  internal static async Task<IResult> Token(HttpContext context,
                                            ClientRegistry clients,
                                            IUserRepository userRepository,
                                            IGrantRepository grantRepository,
                                            TokenService tokens,
                                            AuthSettings settings,
                                            ILogger<OAuthAPI> logger,
                                            CancellationToken cancellationToken)
  {
    NoStore(context);

    if (!context.Request.HasFormContentType)
      return TokenError("invalid_request", "The body must be application/x-www-form-urlencoded.");

    var form = await context.Request.ReadFormAsync(cancellationToken);

    var (client, failure) = AuthenticateClient(context, form, clients);
    if (failure is not null)
      return failure;

    try
    {
      return Param(form, "grant_type") switch
      {
        GrantTypes.AuthorizationCode => await ExchangeCode(form, client!, userRepository, grantRepository, tokens, settings, cancellationToken),
        GrantTypes.RefreshToken => await RotateRefreshToken(form, client!, userRepository, grantRepository, tokens, settings, cancellationToken),
        GrantTypes.ClientCredentials => ClientCredentials(form, client!, tokens),
        _ => TokenError("unsupported_grant_type", "The grant_type is not supported."),
      };
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
      logger?.LogError("Error emitiendo token, exception: {ex}", ex);

      return Results.Json(new OAuthError("server_error", "The server could not process the request."), statusCode: StatusCodes.Status500InternalServerError);
    }
  }

  internal static async Task<IResult> Revoke(HttpContext context,
                                             ClientRegistry clients,
                                             IGrantRepository grantRepository,
                                             CancellationToken cancellationToken)
  {
    NoStore(context);

    if (!context.Request.HasFormContentType)
      return TokenError("invalid_request", "The body must be application/x-www-form-urlencoded.");

    var form = await context.Request.ReadFormAsync(cancellationToken);

    var (_, failure) = AuthenticateClient(context, form, clients);
    if (failure is not null)
      return failure;

    var token = Param(form, "token");
    if (!string.IsNullOrEmpty(token))
      await grantRepository.Consume(PersistedGrant.RefreshToken, TokenService.HashOpaqueToken(token), cancellationToken);

    // RFC 7009: success is reported even for unknown tokens. Access tokens are short lived and simply expire.
    return Results.Ok();
  }

  internal static IResult UserInfo(ClaimsPrincipal user) =>
    Results.Ok(new UserInfoResponse(user.FindFirstValue("sub") ?? string.Empty,
                                    user.FindFirstValue("name") ?? string.Empty,
                                    user.FindFirstValue("email") ?? string.Empty,
                                    user.FindFirstValue("role") ?? string.Empty));

  private static async Task<IResult> ExchangeCode(IFormCollection form,
                                                  OAuthClient client,
                                                  IUserRepository userRepository,
                                                  IGrantRepository grantRepository,
                                                  TokenService tokens,
                                                  AuthSettings settings,
                                                  CancellationToken cancellationToken)
  {
    if (!client.AllowsGrant(GrantTypes.AuthorizationCode))
      return TokenError("unauthorized_client", "The client may not use this grant type.");

    var code = Param(form, "code");
    var redirectUri = Param(form, "redirect_uri");
    var verifier = Param(form, "code_verifier");

    if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(redirectUri) || !Pkce.IsValidVerifier(verifier))
      return TokenError("invalid_request", "code, redirect_uri and a valid code_verifier are required.");

    // The code is burned on first use, even when the checks below fail.
    var grant = await grantRepository.Consume(PersistedGrant.AuthorizationCode, TokenService.HashOpaqueToken(code), cancellationToken);

    if (grant is null ||
        grant.ClientId != client.ClientId ||
        grant.RedirectUri != redirectUri ||
        string.IsNullOrEmpty(grant.CodeChallenge) ||
        !Pkce.Verify(verifier!, grant.CodeChallenge))
      return TokenError("invalid_grant", "The authorization code is invalid, expired or already used.");

    return await IssueUserTokens(grant, client, userRepository, grantRepository, tokens, settings, cancellationToken);
  }

  private static async Task<IResult> RotateRefreshToken(IFormCollection form,
                                                        OAuthClient client,
                                                        IUserRepository userRepository,
                                                        IGrantRepository grantRepository,
                                                        TokenService tokens,
                                                        AuthSettings settings,
                                                        CancellationToken cancellationToken)
  {
    if (!client.AllowsGrant(GrantTypes.RefreshToken))
      return TokenError("unauthorized_client", "The client may not use this grant type.");

    var refreshToken = Param(form, "refresh_token");
    if (string.IsNullOrEmpty(refreshToken))
      return TokenError("invalid_request", "refresh_token is required.");

    // Single use: the presented token is gone for good and a new one replaces it.
    var grant = await grantRepository.Consume(PersistedGrant.RefreshToken, TokenService.HashOpaqueToken(refreshToken), cancellationToken);

    if (grant is null || grant.ClientId != client.ClientId || grant.SessionExpiresAt <= DateTime.UtcNow)
      return TokenError("invalid_grant", "The refresh token is invalid, expired or already used.");

    return await IssueUserTokens(grant, client, userRepository, grantRepository, tokens, settings, cancellationToken);
  }

  private static IResult ClientCredentials(IFormCollection form, OAuthClient client, TokenService tokens)
  {
    if (!client.IsConfidential || !client.AllowsGrant(GrantTypes.ClientCredentials))
      return TokenError("unauthorized_client", "The client may not use this grant type.");

    var scope = client.ResolveScope(Param(form, "scope"));
    if (scope is null)
      return TokenError("invalid_scope", "The requested scope is not allowed for this client.");

    var token = tokens.CreateForClient(client, scope);

    // RFC 6749 section 4.4.3: no refresh token for client credentials.
    return Results.Json(new TokenResponse(token.Value, "Bearer", token.ExpiresInSeconds, scope, null));
  }

  private static async Task<IResult> IssueUserTokens(PersistedGrant grant,
                                                     OAuthClient client,
                                                     IUserRepository userRepository,
                                                     IGrantRepository grantRepository,
                                                     TokenService tokens,
                                                     AuthSettings settings,
                                                     CancellationToken cancellationToken)
  {
    var user = await userRepository.GetUserById(grant.SubjectId, cancellationToken);

    if (user is null || !Roles.IsValid(user.Role))
      return TokenError("invalid_grant", "The user is no longer allowed to sign in.");

    var accessToken = tokens.CreateForUser(user, client.ClientId, grant.Scope);

    string? refreshToken = null;

    if (client.AllowsGrant(GrantTypes.RefreshToken))
    {
      var now = DateTime.UtcNow;
      var idleExpiry = now.AddHours(settings.Options.RefreshTokenIdleHours);
      refreshToken = TokenService.NewOpaqueToken();

      await grantRepository.Store(new PersistedGrant
      {
        Id = TokenService.HashOpaqueToken(refreshToken),
        Type = PersistedGrant.RefreshToken,
        SubjectId = user.Id,
        ClientId = client.ClientId,
        Scope = grant.Scope,
        CreatedAt = now,
        // Sliding idle window, capped by the absolute lifetime of the original sign-in.
        ExpiresAt = idleExpiry < grant.SessionExpiresAt ? idleExpiry : grant.SessionExpiresAt,
        SessionExpiresAt = grant.SessionExpiresAt,
      }, cancellationToken);
    }

    return Results.Json(new TokenResponse(accessToken.Value, "Bearer", accessToken.ExpiresInSeconds, grant.Scope, refreshToken));
  }

  /// <summary>
  /// Client authentication per RFC 6749 section 2.3: HTTP Basic or body parameters. Public clients only identify themselves.
  /// </summary>
  private static (OAuthClient? Client, IResult? Failure) AuthenticateClient(HttpContext context, IFormCollection form, ClientRegistry clients)
  {
    var hasBasic = TryReadBasicCredentials(context.Request, out var basicId, out var basicSecret);
    var bodyId = Param(form, "client_id");
    var bodySecret = Param(form, "client_secret");

    if (hasBasic && (bodySecret is not null || (bodyId is not null && bodyId != basicId)))
      return (null, TokenError("invalid_request", "Use a single client authentication method."));

    var client = clients.Find(hasBasic ? basicId : bodyId);

    if (client is null || (client.IsConfidential && !client.SecretMatches(hasBasic ? basicSecret : bodySecret)))
    {
      if (hasBasic)
        context.Response.Headers.WWWAuthenticate = "Basic realm=\"pdv\"";

      return (null, TokenError("invalid_client", "Client authentication failed.", StatusCodes.Status401Unauthorized));
    }

    return (client, null);
  }

  private static bool TryReadBasicCredentials(HttpRequest request, out string clientId, out string clientSecret)
  {
    clientId = clientSecret = string.Empty;

    if (!AuthenticationHeaderValue.TryParse(request.Headers.Authorization.ToString(), out var header) ||
        !string.Equals(header.Scheme, "Basic", StringComparison.OrdinalIgnoreCase) ||
        string.IsNullOrEmpty(header.Parameter))
      return false;

    try
    {
      var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(header.Parameter));
      var separator = decoded.IndexOf(':');

      if (separator < 0)
        return false;

      // RFC 6749 section 2.3.1: id and secret are form-urlencoded before being Base64 encoded.
      clientId = WebUtility.UrlDecode(decoded[..separator]);
      clientSecret = WebUtility.UrlDecode(decoded[(separator + 1)..]);

      return true;
    }
    catch (FormatException)
    {
      return false;
    }
  }

  private static (IResult? Failure, OAuthClient? Client, string? Scope) Validate(HttpContext context, AuthorizeRequest request, ClientRegistry clients)
  {
    var client = clients.Find(request.ClientId);

    // Without a trusted client and redirect URI the user must never be redirected (RFC 6749 section 4.1.2.1).
    if (client is null || !client.AllowsGrant(GrantTypes.AuthorizationCode))
      return (Html(context, LoginPage.RenderError("La aplicación no está registrada."), StatusCodes.Status400BadRequest), null, null);

    if (!client.AllowsRedirectUri(request.RedirectUri))
      return (Html(context, LoginPage.RenderError("La dirección de redirección no está permitida."), StatusCodes.Status400BadRequest), null, null);

    IResult Error(string error, string description) =>
      Redirect(context, request, ("error", error), ("error_description", description));

    if (request.State.Length > MaxStateLength)
      return (Error("invalid_request", "The state parameter is too long."), null, null);

    if (request.ResponseType != "code")
      return (Error("unsupported_response_type", "Only response_type=code is supported."), null, null);

    if (!Pkce.IsValidChallenge(request.CodeChallenge) || request.CodeChallengeMethod != Pkce.S256)
      return (Error("invalid_request", "PKCE with code_challenge_method=S256 is required."), null, null);

    var scope = client.ResolveScope(request.Scope);
    if (scope is null)
      return (Error("invalid_scope", "The requested scope is not allowed for this client."), null, null);

    return (null, client, scope);
  }

  private static IResult Redirect(HttpContext context, AuthorizeRequest request, params (string Key, string Value)[] parameters)
  {
    NoStore(context);
    context.Response.Headers["Referrer-Policy"] = "no-referrer";

    var query = parameters.ToDictionary(parameter => parameter.Key, parameter => (string?)parameter.Value);

    if (request.State.Length is > 0 and <= MaxStateLength)
      query["state"] = request.State;

    return Results.Redirect(QueryHelpers.AddQueryString(request.RedirectUri, query));
  }

  private static IResult Html(HttpContext context, string html, int statusCode = StatusCodes.Status200OK)
  {
    var headers = context.Response.Headers;
    NoStore(context);
    headers["X-Frame-Options"] = "DENY";
    headers["X-Content-Type-Options"] = "nosniff";
    headers["Referrer-Policy"] = "no-referrer";
    // form-action is left out on purpose: the successful login answers with a redirect to the app's redirect URI.
    headers["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'";

    context.Response.StatusCode = statusCode;

    return Results.Content(html, "text/html; charset=utf-8", Encoding.UTF8);
  }

  private static IResult TokenError(string error, string description, int statusCode = StatusCodes.Status400BadRequest) =>
    Results.Json(new OAuthError(error, description), statusCode: statusCode);

  private static void NoStore(HttpContext context)
  {
    context.Response.Headers.CacheControl = "no-store";
    context.Response.Headers.Pragma = "no-cache";
  }

  private static string? Param(IFormCollection form, string key) =>
    form.TryGetValue(key, out var values) && values.Count == 1 ? values[0] : null;
}