using System.IdentityModel.Tokens.Jwt;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Products.API.Auth;

namespace Product.API.Auth.Test;

[TestFixture]
public class AuthorizationCodeFlowTests : ApiTestBase
{
  // The login page HTML-encodes non-ASCII characters, so expectations are compared in their encoded form.
  private static readonly string WrongPasswordMessage = WebUtility.HtmlEncode("Correo o contraseña incorrectos.");

  // ---- the hosted login page (GET /connect/authorize) ----

  [Test]
  public async Task LoginPage_ForARegisteredClient_IsServedWithStrictSecurityHeaders()
  {
    var response = await OAuthFlow.AuthorizePageAsync(Client, OAuthFlow.NewVerifier());

    response.StatusCode.Should().Be(HttpStatusCode.OK);
    response.Content.Headers.ContentType!.MediaType.Should().Be("text/html");
    response.Headers.CacheControl!.NoStore.Should().BeTrue();
    response.Headers.GetValues("X-Frame-Options").Should().ContainSingle("DENY");
    response.Headers.GetValues("Content-Security-Policy").Single().Should().Contain("default-src 'none'").And.Contain("frame-ancestors 'none'");

    var html = await response.Content.ReadAsStringAsync();
    html.Should().Contain("name=\"username\"").And.Contain("name=\"password\"").And.Contain("name=\"client_id\" value=\"pdv-ui\"");
  }

  [Test]
  public async Task LoginPage_EncodesWhateverTheRequestCarries()
  {
    var response = await OAuthFlow.AuthorizePageAsync(Client, OAuthFlow.NewVerifier(), state: "\"><script>alert(1)</script>");

    var html = await response.Content.ReadAsStringAsync();

    html.Should().NotContain("<script>alert(1)").And.Contain("&lt;script&gt;");
  }

  [Test]
  public async Task LoginPage_ForAnUnknownClient_ShowsAnErrorAndNeverRedirects()
  {
    var response = await OAuthFlow.AuthorizePageAsync(Client, OAuthFlow.NewVerifier(), clientId: "someone-else");

    response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    response.Headers.Location.Should().BeNull();
  }

  [TestCase("https://evil.example/callback")]
  [TestCase("com.electron.pdv:/oauth2redirect/")]
  [TestCase("com.electron.pdv:/other")]
  public async Task LoginPage_ForAnUnregisteredRedirectUri_ShowsAnErrorAndNeverRedirects(string redirectUri)
  {
    var response = await OAuthFlow.AuthorizePageAsync(Client, OAuthFlow.NewVerifier(), redirectUri: redirectUri);

    response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    response.Headers.Location.Should().BeNull();
  }

  [Test]
  public async Task Authorize_WithoutPkce_ReturnsAnErrorToTheClientTogetherWithState()
  {
    var response = await Client.GetAsync($"/connect/authorize?response_type=code&client_id=pdv-ui&redirect_uri={Uri.EscapeDataString(AuthApiFactory.RedirectUri)}&state=keep-me");

    response.StatusCode.Should().Be(HttpStatusCode.Redirect);
    var parameters = OAuthFlow.RedirectParameters(response);
    parameters["error"].Should().Be("invalid_request");
    parameters["state"].Should().Be("keep-me");
  }

  [Test]
  public async Task Authorize_WithThePlainChallengeMethod_IsRefused()
  {
    var challenge = Pkce.ComputeChallenge(OAuthFlow.NewVerifier());
    var response = await Client.GetAsync($"/connect/authorize?response_type=code&client_id=pdv-ui&redirect_uri={Uri.EscapeDataString(AuthApiFactory.RedirectUri)}&code_challenge={challenge}&code_challenge_method=plain");

    OAuthFlow.RedirectParameters(response)["error"].Should().Be("invalid_request");
  }

  [Test]
  public async Task Authorize_WithAnUnsupportedResponseType_IsRefused()
  {
    var challenge = Pkce.ComputeChallenge(OAuthFlow.NewVerifier());
    var response = await Client.GetAsync($"/connect/authorize?response_type=token&client_id=pdv-ui&redirect_uri={Uri.EscapeDataString(AuthApiFactory.RedirectUri)}&code_challenge={challenge}&code_challenge_method=S256");

    OAuthFlow.RedirectParameters(response)["error"].Should().Be("unsupported_response_type");
  }

  [Test]
  public async Task Authorize_WithAScopeTheClientDoesNotOwn_IsRefused()
  {
    var response = await OAuthFlow.AuthorizePageAsync(Client, OAuthFlow.NewVerifier(), scope: "api certificate:read");

    OAuthFlow.RedirectParameters(response)["error"].Should().Be("invalid_scope");
  }

  // ---- signing in (POST /connect/authorize) ----

  [Test]
  public async Task Login_WithValidCredentials_RedirectsToTheAppWithACodeAndState()
  {
    var response = await OAuthFlow.LoginAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword, OAuthFlow.NewVerifier(), state: "abc");

    response.StatusCode.Should().Be(HttpStatusCode.Redirect);
    OAuthFlow.Location(response).Should().StartWith(AuthApiFactory.RedirectUri + "?");
    response.Headers.GetValues("Referrer-Policy").Should().ContainSingle("no-referrer");
    var parameters = OAuthFlow.RedirectParameters(response);
    parameters["state"].Should().Be("abc");
    parameters["code"].Length.Should().BeGreaterOrEqualTo(43);
  }

  [Test]
  public async Task Login_StoresOnlyAHashOfTheCode()
  {
    var response = await OAuthFlow.LoginAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword, OAuthFlow.NewVerifier());
    var code = OAuthFlow.RedirectParameters(response)["code"];

    Factory.Grants.Grants.Keys.Should().NotContain(code);
    Factory.Grants.Grants.Keys.Should().Contain(TokenService.HashOpaqueToken(code));
  }

  [Test]
  public async Task Login_EmailIsCaseInsensitive()
  {
    var response = await OAuthFlow.LoginAsync(Client, AuthApiFactory.CashierEmail.ToUpperInvariant(), AuthApiFactory.CashierPassword, OAuthFlow.NewVerifier());

    response.StatusCode.Should().Be(HttpStatusCode.Redirect);
  }

  [Test]
  public async Task Login_WithAWrongPassword_ShowsTheFormAgainWithoutRedirecting()
  {
    var response = await OAuthFlow.LoginAsync(Client, AuthApiFactory.CashierEmail, "not-the-password", OAuthFlow.NewVerifier());

    response.StatusCode.Should().Be(HttpStatusCode.OK);
    response.Headers.Location.Should().BeNull();
    (await response.Content.ReadAsStringAsync()).Should().Contain(WrongPasswordMessage);
  }

  [Test]
  public async Task Login_WithAnUnknownEmail_IsIndistinguishableFromAWrongPassword()
  {
    var unknown = await OAuthFlow.LoginAsync(Client, "nobody@pdv.test", "whatever-123", OAuthFlow.NewVerifier());
    var wrong = await OAuthFlow.LoginAsync(Client, AuthApiFactory.CashierEmail, "whatever-123", OAuthFlow.NewVerifier());

    unknown.StatusCode.Should().Be(wrong.StatusCode);
    (await unknown.Content.ReadAsStringAsync()).Should().Contain(WrongPasswordMessage);
  }

  [Test]
  public async Task Login_AfterTooManyFailures_LocksTheAccountEvenForTheRightPassword()
  {
    const string email = "locked@pdv.test";
    var (hash, salt) = PasswordHasher.Hash("Right-passw0rd");
    Factory.Users.Store["locked"] = new User { Id = "locked", Email = email, Role = Roles.Cashier, Password = hash, Salt = salt };

    for (var attempt = 0; attempt < 5; attempt++)
      await OAuthFlow.LoginAsync(Client, email, "wrong-passw0rd", OAuthFlow.NewVerifier());

    var response = await OAuthFlow.LoginAsync(Client, email, "Right-passw0rd", OAuthFlow.NewVerifier());

    response.StatusCode.Should().Be(HttpStatusCode.OK, "the account is locked, so no code is issued");
    (await response.Content.ReadAsStringAsync()).Should().Contain("Demasiados intentos");
  }

  [Test]
  public async Task Login_WithMissingFields_AsksForThem()
  {
    var response = await OAuthFlow.LoginAsync(Client, AuthApiFactory.CashierEmail, string.Empty, OAuthFlow.NewVerifier());

    (await response.Content.ReadAsStringAsync()).Should().Contain(WebUtility.HtmlEncode("Ingrese su correo y contraseña."));
  }

  [Test]
  public async Task Login_ForAnAccountWithoutAValidRole_IsRefused()
  {
    var (hash, salt) = PasswordHasher.Hash("Right-passw0rd");
    Factory.Users.Store["norole"] = new User { Id = "norole", Email = "norole@pdv.test", Role = "", Password = hash, Salt = salt };

    var response = await OAuthFlow.LoginAsync(Client, "norole@pdv.test", "Right-passw0rd", OAuthFlow.NewVerifier());

    response.Headers.Location.Should().BeNull();
    (await response.Content.ReadAsStringAsync()).Should().Contain(WebUtility.HtmlEncode("rol válido"));
  }

  [Test]
  public async Task Login_ForAnAccountThatStillHoldsAPlaintextPassword_IsRefused()
  {
    Factory.Users.Store["legacy"] = new User { Id = "legacy", Email = "legacy@pdv.test", Role = Roles.Cashier, Password = "plaintext-passw0rd" };

    var response = await OAuthFlow.LoginAsync(Client, "legacy@pdv.test", "plaintext-passw0rd", OAuthFlow.NewVerifier());

    response.Headers.Location.Should().BeNull();
  }

  [Test]
  public async Task Login_RevalidatesTheHiddenFormFields()
  {
    var verifier = OAuthFlow.NewVerifier();

    var response = await OAuthFlow.LoginAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword, verifier, redirectUri: "https://evil.example/callback");

    response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    response.Headers.Location.Should().BeNull();
  }

  // ---- exchanging the code (POST /connect/token) ----

  [Test]
  public async Task Token_ForAValidCode_IssuesAnAccessTokenAndARefreshToken()
  {
    var verifier = OAuthFlow.NewVerifier();
    var login = await OAuthFlow.LoginAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword, verifier);

    var response = await OAuthFlow.ExchangeCodeAsync(Client, OAuthFlow.RedirectParameters(login)["code"], verifier);

    response.StatusCode.Should().Be(HttpStatusCode.OK);
    response.Headers.CacheControl!.NoStore.Should().BeTrue();
    response.Headers.Pragma.ToString().Should().Contain("no-cache");
    var json = await ReadJsonAsync(response);
    json.GetProperty("token_type").GetString().Should().Be("Bearer");
    json.GetProperty("expires_in").GetInt32().Should().Be(15 * 60);
    json.GetProperty("scope").GetString().Should().Be("api");
    json.GetProperty("refresh_token").GetString().Should().NotBeNullOrEmpty();

    var jwt = new JwtSecurityTokenHandler().ReadJwtToken(json.GetProperty("access_token").GetString());
    jwt.Header["typ"].Should().Be("at+jwt");
    jwt.Claims.Should().Contain(claim => claim.Type == "sub" && claim.Value == "cashier-id")
                       .And.Contain(claim => claim.Type == "role" && claim.Value == Roles.Cashier)
                       .And.Contain(claim => claim.Type == "email" && claim.Value == AuthApiFactory.CashierEmail)
                       .And.Contain(claim => claim.Type == "scope" && claim.Value == "api")
                       .And.Contain(claim => claim.Type == "client_id" && claim.Value == "pdv-ui");
    jwt.Claims.Should().NotContain(claim => claim.Type == "password" || claim.Type == "salt");
  }

  [Test]
  public async Task Token_TheRefreshTokenIsStoredOnlyAsAHash()
  {
    var tokens = await OAuthFlow.SignInAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword);

    Factory.Grants.Grants.Keys.Should().NotContain(tokens.RefreshToken!);
    Factory.Grants.Grants.Keys.Should().Contain(TokenService.HashOpaqueToken(tokens.RefreshToken!));
  }

  [Test]
  public async Task Token_TheAccessTokenOpensTheApi_AndUserInfoDescribesTheUser()
  {
    var tokens = await OAuthFlow.SignInAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword);

    var products = await SendAsync(HttpMethod.Get, "/GetAllProducts", tokens.AccessToken);
    var userInfo = await SendAsync(HttpMethod.Get, "/connect/userinfo", tokens.AccessToken);

    products.StatusCode.Should().Be(HttpStatusCode.OK);
    var json = await ReadJsonAsync(userInfo);
    json.GetProperty("sub").GetString().Should().Be("cashier-id");
    json.GetProperty("name").GetString().Should().Be("Carlos Cajero");
    json.GetProperty("email").GetString().Should().Be(AuthApiFactory.CashierEmail);
    json.GetProperty("role").GetString().Should().Be(Roles.Cashier);
  }

  [Test]
  public async Task Token_ACodeCanOnlyBeUsedOnce()
  {
    var verifier = OAuthFlow.NewVerifier();
    var code = OAuthFlow.RedirectParameters(await OAuthFlow.LoginAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword, verifier))["code"];

    var first = await OAuthFlow.ExchangeCodeAsync(Client, code, verifier);
    var second = await OAuthFlow.ExchangeCodeAsync(Client, code, verifier);

    first.StatusCode.Should().Be(HttpStatusCode.OK);
    second.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    (await OAuthFlow.ErrorCodeAsync(second)).Should().Be("invalid_grant");
  }

  [Test]
  public async Task Token_AStolenCodeIsUselessWithoutTheVerifier_AndIsBurnedByTheAttempt()
  {
    var verifier = OAuthFlow.NewVerifier();
    var code = OAuthFlow.RedirectParameters(await OAuthFlow.LoginAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword, verifier))["code"];

    var attacker = await OAuthFlow.ExchangeCodeAsync(Client, code, OAuthFlow.NewVerifier());
    var legitimate = await OAuthFlow.ExchangeCodeAsync(Client, code, verifier);

    (await OAuthFlow.ErrorCodeAsync(attacker)).Should().Be("invalid_grant");
    legitimate.StatusCode.Should().Be(HttpStatusCode.BadRequest, "the code was consumed by the failed attempt");
  }

  [Test]
  public async Task Token_TheRedirectUriMustMatchTheOneOfTheAuthorizationRequest()
  {
    var verifier = OAuthFlow.NewVerifier();
    var code = OAuthFlow.RedirectParameters(await OAuthFlow.LoginAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword, verifier))["code"];

    var response = await OAuthFlow.ExchangeCodeAsync(Client, code, verifier, redirectUri: "com.electron.pdv:/other");

    (await OAuthFlow.ErrorCodeAsync(response)).Should().Be("invalid_grant");
  }

  [Test]
  public async Task Token_AnExpiredCodeIsRejected()
  {
    var verifier = OAuthFlow.NewVerifier();
    var code = OAuthFlow.RedirectParameters(await OAuthFlow.LoginAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword, verifier))["code"];
    Factory.Grants.Grants[TokenService.HashOpaqueToken(code)].ExpiresAt = DateTime.UtcNow.AddSeconds(-1);

    var response = await OAuthFlow.ExchangeCodeAsync(Client, code, verifier);

    (await OAuthFlow.ErrorCodeAsync(response)).Should().Be("invalid_grant");
  }

  [Test]
  public async Task Token_ACodeCannotBeExchangedForAUserThatNoLongerExists()
  {
    var verifier = OAuthFlow.NewVerifier();
    var code = OAuthFlow.RedirectParameters(await OAuthFlow.LoginAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword, verifier))["code"];
    Factory.Users.Store.TryRemove("cashier-id", out _);

    var response = await OAuthFlow.ExchangeCodeAsync(Client, code, verifier);

    (await OAuthFlow.ErrorCodeAsync(response)).Should().Be("invalid_grant");
  }

  [Test]
  public async Task Token_ARefreshTokenCannotBeUsedAsAnAuthorizationCode()
  {
    var tokens = await OAuthFlow.SignInAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword);

    var response = await OAuthFlow.ExchangeCodeAsync(Client, tokens.RefreshToken!, OAuthFlow.NewVerifier());

    (await OAuthFlow.ErrorCodeAsync(response)).Should().Be("invalid_grant");
  }

  [Test]
  public async Task Token_WithoutTheRequiredParameters_IsAnInvalidRequest()
  {
    var response = await OAuthFlow.TokenAsync(Client, new Dictionary<string, string> { ["grant_type"] = "authorization_code", ["client_id"] = "pdv-ui", ["code"] = "x" });

    response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    (await OAuthFlow.ErrorCodeAsync(response)).Should().Be("invalid_request");
  }

  [Test]
  public async Task Token_AMalformedVerifierIsAnInvalidRequest()
  {
    var response = await OAuthFlow.ExchangeCodeAsync(Client, "some-code", "short");

    (await OAuthFlow.ErrorCodeAsync(response)).Should().Be("invalid_request");
  }

  [Test]
  public async Task Token_ThePasswordGrantIsNotSupported()
  {
    var response = await OAuthFlow.TokenAsync(Client, new Dictionary<string, string>
    {
      ["grant_type"] = "password",
      ["client_id"] = "pdv-ui",
      ["username"] = AuthApiFactory.CashierEmail,
      ["password"] = AuthApiFactory.CashierPassword,
    });

    (await OAuthFlow.ErrorCodeAsync(response)).Should().Be("unsupported_grant_type");
  }

  [Test]
  public async Task Token_AnUnknownClientIsRejected()
  {
    var response = await OAuthFlow.TokenAsync(Client, new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["client_id"] = "ghost", ["refresh_token"] = "x" });

    response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    (await OAuthFlow.ErrorCodeAsync(response)).Should().Be("invalid_client");
  }

  [Test]
  public async Task Token_OnlyAcceptsFormEncodedBodies()
  {
    var response = await SendAsync(HttpMethod.Post, "/connect/token", content: Json(new { grant_type = "refresh_token" }));

    (await OAuthFlow.ErrorCodeAsync(response)).Should().Be("invalid_request");
  }

  // ---- refresh tokens ----

  [Test]
  public async Task Refresh_IssuesNewTokens_AndTheUsedRefreshTokenStopsWorking()
  {
    var first = await OAuthFlow.SignInAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword);

    var refreshed = await OAuthFlow.RefreshAsync(Client, first.RefreshToken!);

    refreshed.StatusCode.Should().Be(HttpStatusCode.OK);
    var second = await OAuthFlow.ReadTokensAsync(refreshed);
    second.RefreshToken.Should().NotBe(first.RefreshToken);
    (await SendAsync(HttpMethod.Get, "/GetAllProducts", second.AccessToken)).StatusCode.Should().Be(HttpStatusCode.OK);

    var replay = await OAuthFlow.RefreshAsync(Client, first.RefreshToken!);
    (await OAuthFlow.ErrorCodeAsync(replay)).Should().Be("invalid_grant");
    (await OAuthFlow.RefreshAsync(Client, second.RefreshToken!)).StatusCode.Should().Be(HttpStatusCode.OK);
  }

  [Test]
  public async Task Refresh_ConcurrentUseOfTheSameToken_SucceedsOnlyOnce()
  {
    var tokens = await OAuthFlow.SignInAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword);

    var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => OAuthFlow.RefreshAsync(Client, tokens.RefreshToken!)));

    responses.Count(response => response.StatusCode == HttpStatusCode.OK).Should().Be(1);
  }

  [Test]
  public async Task Refresh_KeepsTheAbsoluteSessionLimit()
  {
    var tokens = await OAuthFlow.SignInAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword);
    var original = Factory.Grants.Grants[TokenService.HashOpaqueToken(tokens.RefreshToken!)];

    var refreshed = await OAuthFlow.ReadTokensAsync(await OAuthFlow.RefreshAsync(Client, tokens.RefreshToken!));

    var rotated = Factory.Grants.Grants[TokenService.HashOpaqueToken(refreshed.RefreshToken!)];
    rotated.SessionExpiresAt.Should().Be(original.SessionExpiresAt, "rotating must not extend the original sign-in forever");
    rotated.ExpiresAt.Should().BeCloseTo(DateTime.UtcNow.AddHours(12), TimeSpan.FromMinutes(1));
  }

  [Test]
  public async Task Refresh_AfterTheSessionLimit_IsRejected()
  {
    var tokens = await OAuthFlow.SignInAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword);
    Factory.Grants.Grants[TokenService.HashOpaqueToken(tokens.RefreshToken!)].SessionExpiresAt = DateTime.UtcNow.AddMinutes(-1);

    var response = await OAuthFlow.RefreshAsync(Client, tokens.RefreshToken!);

    (await OAuthFlow.ErrorCodeAsync(response)).Should().Be("invalid_grant");
  }

  [Test]
  public async Task Refresh_ForAnIdleExpiredToken_IsRejected()
  {
    var tokens = await OAuthFlow.SignInAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword);
    Factory.Grants.Grants[TokenService.HashOpaqueToken(tokens.RefreshToken!)].ExpiresAt = DateTime.UtcNow.AddMinutes(-1);

    var response = await OAuthFlow.RefreshAsync(Client, tokens.RefreshToken!);

    (await OAuthFlow.ErrorCodeAsync(response)).Should().Be("invalid_grant");
  }

  [Test]
  public async Task Refresh_PicksUpTheCurrentRoleOfTheUser()
  {
    var tokens = await OAuthFlow.SignInAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword);
    Factory.Users.Store["cashier-id"].Role = Roles.Administrator;

    var refreshed = await OAuthFlow.ReadTokensAsync(await OAuthFlow.RefreshAsync(Client, tokens.RefreshToken!));

    (await SendAsync(HttpMethod.Get, "/GetUsers", refreshed.AccessToken)).StatusCode.Should().Be(HttpStatusCode.OK);
  }

  [Test]
  public async Task Refresh_ForAUserWhoWasDeleted_IsRejected()
  {
    var tokens = await OAuthFlow.SignInAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword);
    Factory.Users.Store.TryRemove("cashier-id", out _);

    var response = await OAuthFlow.RefreshAsync(Client, tokens.RefreshToken!);

    (await OAuthFlow.ErrorCodeAsync(response)).Should().Be("invalid_grant");
  }

  [Test]
  public async Task Refresh_AnAuthorizationCodeCannotBeUsedAsARefreshToken()
  {
    var code = OAuthFlow.RedirectParameters(await OAuthFlow.LoginAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword, OAuthFlow.NewVerifier()))["code"];

    var response = await OAuthFlow.RefreshAsync(Client, code);

    (await OAuthFlow.ErrorCodeAsync(response)).Should().Be("invalid_grant");
  }

  // ---- revocation (POST /connect/revoke) ----

  [Test]
  public async Task Revoke_MakesTheRefreshTokenUnusable()
  {
    var tokens = await OAuthFlow.SignInAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword);

    var revoked = await Client.PostAsync("/connect/revoke", new FormUrlEncodedContent(new Dictionary<string, string> { ["client_id"] = "pdv-ui", ["token"] = tokens.RefreshToken! }));

    revoked.StatusCode.Should().Be(HttpStatusCode.OK);
    (await OAuthFlow.ErrorCodeAsync(await OAuthFlow.RefreshAsync(Client, tokens.RefreshToken!))).Should().Be("invalid_grant");
  }

  [Test]
  public async Task Revoke_AnUnknownTokenStillSucceeds()
  {
    var response = await Client.PostAsync("/connect/revoke", new FormUrlEncodedContent(new Dictionary<string, string> { ["client_id"] = "pdv-ui", ["token"] = "never-issued" }));

    response.StatusCode.Should().Be(HttpStatusCode.OK);
  }

  [Test]
  public async Task Revoke_RequiresAKnownClient()
  {
    var response = await Client.PostAsync("/connect/revoke", new FormUrlEncodedContent(new Dictionary<string, string> { ["client_id"] = "ghost", ["token"] = "x" }));

    response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
  }
}