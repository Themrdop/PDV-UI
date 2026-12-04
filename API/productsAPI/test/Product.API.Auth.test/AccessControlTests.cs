using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Product.API.Auth.Test;

[TestFixture]
public class AccessControlTests : ApiTestBase
{
  [Test]
  public void OnlyTheLoginAndHealthEndpointsAreAnonymous()
  {
    // Guards "secure by default": a new endpoint is protected unless someone opts out, and opting out fails this test.
    var anonymous = Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
      .OfType<RouteEndpoint>()
      .Where(endpoint => endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
      .Select(endpoint => endpoint.RoutePattern.RawText)
      .Distinct()
      .OrderBy(route => route);

    anonymous.Should().Equal("/", "/connect/authorize", "/connect/revoke", "/connect/token");
  }

  [Test]
  public async Task EveryOtherEndpointRejectsRequestsWithoutAToken()
  {
    var routes = Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
      .OfType<RouteEndpoint>()
      .Where(endpoint => endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null)
      .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? new List<string>())
        .Select(method => (Method: new HttpMethod(method), Path: endpoint.RoutePattern.RawText!)))
      .ToList();

    routes.Should().HaveCountGreaterThan(20);

    foreach (var (method, path) in routes)
    {
      var response = await SendAsync(method, path);

      response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, $"{method} {path} must require authentication");
    }
  }

  [Test]
  public async Task AnonymousAccess_ToTheHealthCheckAndTheApiDocs_StillWorks()
  {
    (await SendAsync(HttpMethod.Get, "/")).StatusCode.Should().Be(HttpStatusCode.OK);
    (await SendAsync(HttpMethod.Get, "/swagger/v1/swagger.json")).StatusCode.Should().Be(HttpStatusCode.OK);
  }

  [Test]
  public async Task TheChallengeAdvertisesBearerTokens()
  {
    var response = await SendAsync(HttpMethod.Get, "/GetAllProducts");

    response.Headers.WwwAuthenticate.ToString().Should().StartWith("Bearer");
  }

  // ---- roles ----

  [TestCase("GET", "/GetAllProducts")]
  [TestCase("GET", "/GetAllBills")]
  [TestCase("GET", "/GetCommerceInformation")]
  [TestCase("GET", "/GetLogo?commersName=x")]
  [TestCase("GET", "/connect/userinfo")]
  public async Task ACashier_CanUseThePointOfSale(string method, string url)
  {
    (await SendAsync(new HttpMethod(method), url, CashierToken)).StatusCode.Should().Be(HttpStatusCode.OK);
  }

  [TestCase("GET", "/GetUsers")]
  [TestCase("GET", "/GetUserById?id=admin-id")]
  [TestCase("POST", "/AddUser")]
  [TestCase("POST", "/UpdateUser")]
  [TestCase("DELETE", "/DeleteUser?id=admin-id")]
  [TestCase("POST", "/UpdateCommerceInformation")]
  [TestCase("POST", "/SaveCertificateForCommerce")]
  [TestCase("POST", "/SaveLogo")]
  [TestCase("GET", "/GetCertificate?commersName=x")]
  [TestCase("PUT", "/AddElectronicBill")]
  public async Task ACashier_CannotAdministerTheSystem(string method, string url)
  {
    var response = await SendAsync(new HttpMethod(method), url, CashierToken, method == "GET" || method == "DELETE" ? null : Json(new { }));

    response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
  }

  [TestCase("GET", "/GetUsers")]
  [TestCase("GET", "/GetUserById?id=admin-id")]
  [TestCase("GET", "/GetCertificate?commersName=x")]
  [TestCase("GET", "/GetAllProducts")]
  public async Task AnAdministrator_CanDoItAll(string method, string url)
  {
    (await SendAsync(new HttpMethod(method), url, AdminToken)).StatusCode.Should().Be(HttpStatusCode.OK);
  }

  [Test]
  public async Task ACashier_CannotCreateAnAdministrator()
  {
    var response = await SendAsync(HttpMethod.Post, "/AddUser", CashierToken, Json(new { name = "Eve", email = "eve@pdv.test", password = "Sup3r-secret", role = Roles.Administrator }));

    response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    Factory.Users.Store.Values.Should().NotContain(user => user.Email == "eve@pdv.test");
  }

  // ---- token validation ----

  [Test]
  public async Task ATokenWithATamperedPayload_IsRejected()
  {
    var parts = TestJwt.Mint().Split('.');
    var forged = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("{\"sub\":\"x\",\"role\":\"Administrador\",\"scope\":\"api\",\"exp\":4102444800,\"iss\":\"pdv-api\",\"aud\":\"pdv-api\"}"))
      .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    (await SendAsync(HttpMethod.Get, "/GetUsers", $"{parts[0]}.{forged}.{parts[2]}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
  }

  [Test]
  public async Task ATokenSignedWithAnotherKey_IsRejected()
  {
    var token = TestJwt.Mint(signingKey: "another-signing-key-another-signing-key");

    (await SendAsync(HttpMethod.Get, "/GetUsers", token)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
  }

  [Test]
  public async Task AnUnsignedToken_IsRejected()
  {
    (await SendAsync(HttpMethod.Get, "/GetUsers", TestJwt.Mint(signed: false))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
  }

  [Test]
  public async Task AnExpiredToken_IsRejected()
  {
    var token = TestJwt.Mint(expires: DateTime.UtcNow.AddMinutes(-5));

    (await SendAsync(HttpMethod.Get, "/GetUsers", token)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
  }

  [TestCase("someone-else", "pdv-api")]
  [TestCase("pdv-api", "someone-else")]
  public async Task ATokenForAnotherIssuerOrAudience_IsRejected(string issuer, string audience)
  {
    var token = TestJwt.Mint(issuer: issuer, audience: audience);

    (await SendAsync(HttpMethod.Get, "/GetUsers", token)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
  }

  [Test]
  public async Task AValidTokenWithoutTheApiScope_IsForbidden()
  {
    var token = TestJwt.Mint(new[] { new Claim("sub", "admin-id"), new Claim("role", Roles.Administrator) });

    (await SendAsync(HttpMethod.Get, "/GetUsers", token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
  }

  [Test]
  public async Task AValidTokenWithAnUnknownRole_IsForbidden()
  {
    var token = TestJwt.Mint(new[] { new Claim("sub", "x"), new Claim("role", "Superusuario"), new Claim("scope", "api") });

    (await SendAsync(HttpMethod.Get, "/GetAllProducts", token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
  }

  [Test]
  public async Task AnAuthorizationHeaderWithoutTheBearerScheme_IsRejected()
  {
    var request = new HttpRequestMessage(HttpMethod.Get, "/GetAllProducts");
    request.Headers.TryAddWithoutValidation("Authorization", AdminToken);

    (await Client.SendAsync(request)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
  }

  // ---- CORS ----

  [Test]
  public async Task Preflight_ToAProtectedEndpoint_IsAnsweredWithoutAToken()
  {
    var request = new HttpRequestMessage(HttpMethod.Options, "/GetUsers");
    request.Headers.Add("Origin", "http://localhost:3000");
    request.Headers.Add("Access-Control-Request-Method", "GET");
    request.Headers.Add("Access-Control-Request-Headers", "authorization");

    var response = await Client.SendAsync(request);

    response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    response.Headers.GetValues("Access-Control-Allow-Origin").Should().ContainSingle("*");
    response.Headers.GetValues("Access-Control-Allow-Headers").Single().Should().Contain("authorization");
  }

  [Test]
  public async Task AnUnauthorizedResponse_StillCarriesCorsHeaders_SoTheBrowserCanReadIt()
  {
    var request = new HttpRequestMessage(HttpMethod.Get, "/GetUsers");
    request.Headers.Add("Origin", "http://localhost:3000");

    var response = await Client.SendAsync(request);

    response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    response.Headers.GetValues("Access-Control-Allow-Origin").Should().ContainSingle("*");
  }
}