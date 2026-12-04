using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Products.API.Auth;

namespace Product.API.Auth.Test;

public record Tokens(string AccessToken, string? RefreshToken, int ExpiresIn, string Scope);

/// <summary>
/// What the desktop app does, step by step, so tests can drive (and tamper with) the OAuth 2.0 flow.
/// </summary>
public static class OAuthFlow
{
  public static string NewVerifier() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

  public static Task<HttpResponseMessage> AuthorizePageAsync(HttpClient client, string verifier, string state = "state-123", string clientId = "pdv-ui",
                                                              string redirectUri = AuthApiFactory.RedirectUri, string? scope = "api") =>
    client.GetAsync("/connect/authorize" + QueryString(verifier, state, clientId, redirectUri, scope));

  public static Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password, string verifier, string state = "state-123",
                                                     string clientId = "pdv-ui", string redirectUri = AuthApiFactory.RedirectUri, string? scope = "api")
  {
    var form = new Dictionary<string, string>
    {
      ["client_id"] = clientId,
      ["redirect_uri"] = redirectUri,
      ["response_type"] = "code",
      ["state"] = state,
      ["code_challenge"] = Pkce.ComputeChallenge(verifier),
      ["code_challenge_method"] = "S256",
      ["username"] = email,
      ["password"] = password,
    };

    if (scope is not null)
      form["scope"] = scope;

    return client.PostAsync("/connect/authorize", new FormUrlEncodedContent(form));
  }

  public static Task<HttpResponseMessage> TokenAsync(HttpClient client, Dictionary<string, string> form, string? basicClientId = null, string? basicSecret = null)
  {
    var request = new HttpRequestMessage(HttpMethod.Post, "/connect/token") { Content = new FormUrlEncodedContent(form) };

    if (basicClientId is not null)
      request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{basicClientId}:{basicSecret}")));

    return client.SendAsync(request);
  }

  public static Task<HttpResponseMessage> ExchangeCodeAsync(HttpClient client, string code, string verifier, string redirectUri = AuthApiFactory.RedirectUri) =>
    TokenAsync(client, new Dictionary<string, string>
    {
      ["grant_type"] = "authorization_code",
      ["client_id"] = "pdv-ui",
      ["code"] = code,
      ["redirect_uri"] = redirectUri,
      ["code_verifier"] = verifier,
    });

  public static Task<HttpResponseMessage> RefreshAsync(HttpClient client, string refreshToken) =>
    TokenAsync(client, new Dictionary<string, string>
    {
      ["grant_type"] = "refresh_token",
      ["client_id"] = "pdv-ui",
      ["refresh_token"] = refreshToken,
    });

  /// <summary>
  /// Login + code exchange, i.e. everything a signed-in desktop app has done.
  /// </summary>
  public static async Task<Tokens> SignInAsync(HttpClient client, string email, string password)
  {
    var verifier = NewVerifier();
    var login = await LoginAsync(client, email, password, verifier);
    login.StatusCode.Should().Be(HttpStatusCode.Redirect, "valid credentials must end in a redirect with a code");

    var code = RedirectParameters(login)["code"];
    var response = await ExchangeCodeAsync(client, code, verifier);
    response.StatusCode.Should().Be(HttpStatusCode.OK);

    return await ReadTokensAsync(response);
  }

  public static async Task<Tokens> ReadTokensAsync(HttpResponseMessage response)
  {
    using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    var root = json.RootElement;

    return new Tokens(root.GetProperty("access_token").GetString()!,
                      root.TryGetProperty("refresh_token", out var refresh) ? refresh.GetString() : null,
                      root.GetProperty("expires_in").GetInt32(),
                      root.GetProperty("scope").GetString()!);
  }

  public static async Task<string> ErrorCodeAsync(HttpResponseMessage response)
  {
    using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

    return json.RootElement.GetProperty("error").GetString()!;
  }

  public static HttpRequestMessage Authorized(HttpMethod method, string url, string accessToken, HttpContent? content = null)
  {
    var request = new HttpRequestMessage(method, url) { Content = content };
    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

    return request;
  }

  public static string Location(HttpResponseMessage response) => response.Headers.Location!.OriginalString;

  /// <summary>
  /// The query string of the redirect back to the app (custom scheme URIs are not reliably parsed by System.Uri).
  /// </summary>
  public static Dictionary<string, string> RedirectParameters(HttpResponseMessage response)
  {
    var location = Location(response);
    var query = location[(location.IndexOf('?') + 1)..];

    return QueryHelpers.ParseQuery(query).ToDictionary(pair => pair.Key, pair => pair.Value.ToString());
  }

  private static string QueryString(string verifier, string state, string clientId, string redirectUri, string? scope)
  {
    var query = new Dictionary<string, string?>
    {
      ["response_type"] = "code",
      ["client_id"] = clientId,
      ["redirect_uri"] = redirectUri,
      ["state"] = state,
      ["code_challenge"] = Pkce.ComputeChallenge(verifier),
      ["code_challenge_method"] = "S256",
    };

    if (scope is not null)
      query["scope"] = scope;

    return QueryHelpers.AddQueryString(string.Empty, query);
  }
}