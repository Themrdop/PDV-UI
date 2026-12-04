using System.IdentityModel.Tokens.Jwt;
using System.Net;

namespace Product.API.Auth.Test;

[TestFixture]
public class ClientCredentialsTests : ApiTestBase
{
  private const string ServiceId = "electronicbill";
  private const string ServiceSecret = AuthApiFactory.ElectronicBillSecret;

  private Task<HttpResponseMessage> RequestToken(string? scope = null, string? secret = ServiceSecret, bool basic = false)
  {
    var form = new Dictionary<string, string> { ["grant_type"] = "client_credentials" };

    if (scope is not null)
      form["scope"] = scope;

    if (basic)
      return OAuthFlow.TokenAsync(Client, form, ServiceId, secret);

    form["client_id"] = ServiceId;
    if (secret is not null)
      form["client_secret"] = secret;

    return OAuthFlow.TokenAsync(Client, form);
  }

  private async Task<string> ServiceToken(string? scope = null) =>
    (await OAuthFlow.ReadTokensAsync(await RequestToken(scope))).AccessToken;

  [Test]
  public async Task ValidCredentials_IssueAnAccessTokenWithoutARefreshToken()
  {
    var response = await RequestToken();

    response.StatusCode.Should().Be(HttpStatusCode.OK);
    response.Headers.CacheControl!.NoStore.Should().BeTrue();
    var tokens = await OAuthFlow.ReadTokensAsync(response);
    tokens.RefreshToken.Should().BeNull("RFC 6749 section 4.4.3");
    tokens.Scope.Should().Be("commerce:read bills:write certificate:read");

    var jwt = new JwtSecurityTokenHandler().ReadJwtToken(tokens.AccessToken);
    jwt.Claims.Should().Contain(claim => claim.Type == "sub" && claim.Value == ServiceId);
    jwt.Claims.Should().NotContain(claim => claim.Type == "role", "services are not staff");
  }

  [Test]
  public async Task HttpBasicAuthenticationIsSupported()
  {
    (await RequestToken(basic: true)).StatusCode.Should().Be(HttpStatusCode.OK);
  }

  [Test]
  public async Task AWrongSecret_IsRejected()
  {
    var response = await RequestToken(secret: "wrong");

    response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    (await OAuthFlow.ErrorCodeAsync(response)).Should().Be("invalid_client");
  }

  [Test]
  public async Task AWrongSecretOverBasic_ChallengesWithBasic()
  {
    var response = await RequestToken(secret: "wrong", basic: true);

    response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    response.Headers.WwwAuthenticate.ToString().Should().StartWith("Basic");
  }

  [Test]
  public async Task AMissingSecret_IsRejected()
  {
    (await RequestToken(secret: null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
  }

  [Test]
  public async Task AServiceClientWithoutAConfiguredSecret_IsDisabled()
  {
    var response = await OAuthFlow.TokenAsync(Client, new Dictionary<string, string> { ["grant_type"] = "client_credentials", ["client_id"] = "mailservice", ["client_secret"] = "guess" });

    response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
  }

  [Test]
  public async Task UsingBothAuthenticationMethods_IsAnInvalidRequest()
  {
    var response = await OAuthFlow.TokenAsync(Client,
      new Dictionary<string, string> { ["grant_type"] = "client_credentials", ["client_id"] = ServiceId, ["client_secret"] = ServiceSecret },
      ServiceId, ServiceSecret);

    (await OAuthFlow.ErrorCodeAsync(response)).Should().Be("invalid_request");
  }

  [Test]
  public async Task TheDesktopAppCannotUseClientCredentials()
  {
    var response = await OAuthFlow.TokenAsync(Client, new Dictionary<string, string> { ["grant_type"] = "client_credentials", ["client_id"] = "pdv-ui" });

    (await OAuthFlow.ErrorCodeAsync(response)).Should().Be("unauthorized_client");
  }

  [Test]
  public async Task AServiceCannotUseTheAuthorizationCodeOrRefreshGrants()
  {
    var response = await OAuthFlow.TokenAsync(Client, new Dictionary<string, string>
    {
      ["grant_type"] = "refresh_token",
      ["client_id"] = ServiceId,
      ["client_secret"] = ServiceSecret,
      ["refresh_token"] = "x",
    });

    (await OAuthFlow.ErrorCodeAsync(response)).Should().Be("unauthorized_client");
  }

  [Test]
  public async Task AServiceCanAskForANarrowerScope()
  {
    var tokens = await OAuthFlow.ReadTokensAsync(await RequestToken("commerce:read"));

    tokens.Scope.Should().Be("commerce:read");
  }

  [Test]
  public async Task AServiceCannotAskForAScopeItDoesNotOwn()
  {
    var response = await RequestToken("commerce:read api");

    (await OAuthFlow.ErrorCodeAsync(response)).Should().Be("invalid_scope");
  }

  // ---- what a service token may reach ----

  [Test]
  public async Task AServiceToken_ReachesOnlyTheEndpointsItsScopesAllow()
  {
    var token = await ServiceToken();

    (await SendAsync(HttpMethod.Get, "/GetCommerceInformation", token)).StatusCode.Should().Be(HttpStatusCode.OK);
    (await SendAsync(HttpMethod.Get, "/GetCertificate?commersName=x", token)).StatusCode.Should().Be(HttpStatusCode.OK);
    (await SendAsync(HttpMethod.Put, "/AddElectronicBill", token, Json(new { }))).StatusCode.Should().Be(HttpStatusCode.OK);

    foreach (var url in new[] { "/GetAllProducts", "/GetUsers", "/GetAllBills", "/GetAllCombos", "/GetLogo?commersName=x", "/connect/userinfo" })
      (await SendAsync(HttpMethod.Get, url, token)).StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{url} is not for services");
  }

  [Test]
  public async Task AServiceToken_WithOnlyCommerceRead_CannotDownloadTheCertificateOrWriteBills()
  {
    var token = await ServiceToken("commerce:read");

    (await SendAsync(HttpMethod.Get, "/GetCommerceInformation", token)).StatusCode.Should().Be(HttpStatusCode.OK);
    (await SendAsync(HttpMethod.Get, "/GetCertificate?commersName=x", token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    (await SendAsync(HttpMethod.Put, "/AddElectronicBill", token, Json(new { }))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
  }
}