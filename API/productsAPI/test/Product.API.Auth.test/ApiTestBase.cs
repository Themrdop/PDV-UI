using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;

namespace Product.API.Auth.Test;

/// <summary>
/// One real host per fixture, with the administrator's and cashier's access tokens obtained through the real flow.
/// </summary>
public abstract class ApiTestBase
{
  protected AuthApiFactory Factory = null!;
  protected HttpClient Client = null!;
  protected string AdminToken = null!;
  protected string CashierToken = null!;

  [OneTimeSetUp]
  public async Task StartHost()
  {
    Factory = new AuthApiFactory();
    Client = Factory.CreateApiClient();
    AdminToken = (await OAuthFlow.SignInAsync(Client, AuthApiFactory.AdminEmail, AuthApiFactory.AdminPassword)).AccessToken;
    CashierToken = (await OAuthFlow.SignInAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword)).AccessToken;
  }

  [SetUp]
  public void ResetState() => Factory.ResetState();

  [OneTimeTearDown]
  public void StopHost()
  {
    Client.Dispose();
    Factory.Dispose();
  }

  protected Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string? accessToken = null, HttpContent? content = null)
  {
    var request = new HttpRequestMessage(method, url) { Content = content };

    if (accessToken is not null)
      request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

    return Client.SendAsync(request);
  }

  protected static StringContent Json(object value) =>
    new(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json");

  protected static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
  {
    using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

    return document.RootElement.Clone();
  }
}

public static class TestJwt
{
  /// <summary>
  /// A token that passes (or deliberately fails) validation: defaults match what the API issues.
  /// </summary>
  public static string Mint(IEnumerable<Claim>? claims = null,
                            string signingKey = AuthApiFactory.SigningKey,
                            string issuer = "pdv-api",
                            string audience = "pdv-api",
                            DateTime? expires = null,
                            bool signed = true)
  {
    var now = DateTime.UtcNow;
    claims ??= new[] { new Claim("sub", "admin-id"), new Claim("role", Roles.Administrator), new Claim("scope", "api") };

    var credentials = signed
      ? new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)), SecurityAlgorithms.HmacSha256)
      : null;

    var token = new JwtSecurityToken(issuer, audience, claims, now.AddMinutes(-10), expires ?? now.AddMinutes(10), credentials);

    return new JwtSecurityTokenHandler().WriteToken(token);
  }
}