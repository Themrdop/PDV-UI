using System.Net;
using System.Text.Json;
using Products.API.Auth;

namespace Product.API.Auth.Test;

[TestFixture]
public class UserManagementTests : ApiTestBase
{
  private async Task<HttpResponseMessage> AddUser(object user) => await SendAsync(HttpMethod.Post, "/AddUser", AdminToken, Json(user));

  private async Task<HttpResponseMessage> UpdateUser(object user) => await SendAsync(HttpMethod.Post, "/UpdateUser", AdminToken, Json(user));

  private static readonly string[] SecretFields = { "password", "salt", "token", "refreshToken", "refreshTokenExpiryTime", "tokenExpiryTime" };

  private static void ShouldNotExposeSecrets(JsonElement json)
  {
    var names = json.ValueKind == JsonValueKind.Array
      ? json.EnumerateArray().SelectMany(item => item.EnumerateObject().Select(property => property.Name))
      : json.EnumerateObject().Select(property => property.Name);

    names.Select(name => name.ToLowerInvariant()).Should().NotIntersectWith(SecretFields.Select(field => field.ToLowerInvariant()));
  }

  // ---- reading ----

  [Test]
  public async Task GetUsers_NeverReturnsPasswordsSaltsOrTokens()
  {
    var response = await SendAsync(HttpMethod.Get, "/GetUsers", AdminToken);

    response.StatusCode.Should().Be(HttpStatusCode.OK);
    var body = await response.Content.ReadAsStringAsync();
    body.Should().NotContain(Factory.Users.Store["admin-id"].Password).And.NotContain(Factory.Users.Store["admin-id"].Salt);
    var json = JsonDocument.Parse(body).RootElement;
    json.GetArrayLength().Should().Be(2);
    ShouldNotExposeSecrets(json);
    json.EnumerateArray().Select(user => user.GetProperty("email").GetString()).Should().Contain(AuthApiFactory.AdminEmail);
    json.EnumerateArray().First().GetProperty("lastName").GetString().Should().NotBeNull();
  }

  [Test]
  public async Task GetUserById_ReturnsThePublicProfileOnly()
  {
    var response = await SendAsync(HttpMethod.Get, "/GetUserById?id=cashier-id", AdminToken);

    response.StatusCode.Should().Be(HttpStatusCode.OK);
    var json = await ReadJsonAsync(response);
    ShouldNotExposeSecrets(json);
    json.GetProperty("role").GetString().Should().Be(Roles.Cashier);
  }

  [Test]
  public async Task GetUserById_ForAnUnknownUser_IsNotFound()
  {
    (await SendAsync(HttpMethod.Get, "/GetUserById?id=nobody", AdminToken)).StatusCode.Should().Be(HttpStatusCode.NotFound);
  }

  // ---- creating ----

  [Test]
  public async Task AddUser_StoresAHashedPassword_AndReturnsNoSecrets()
  {
    var response = await AddUser(new { name = "Maria", lastname = "Brown", email = "maria@pdv.test", password = "Mar1a-passw0rd", role = Roles.Cashier });

    response.StatusCode.Should().Be(HttpStatusCode.OK);
    var json = await ReadJsonAsync(response);
    ShouldNotExposeSecrets(json);
    json.GetProperty("lastName").GetString().Should().Be("Brown", "the UI posts 'lastname', which still binds");

    var stored = Factory.Users.Store[json.GetProperty("id").GetString()!];
    stored.Password.Should().NotContain("Mar1a-passw0rd");
    stored.Salt.Should().NotBeEmpty();
    PasswordHasher.Verify("Mar1a-passw0rd", stored.Password, stored.Salt).Should().BeTrue();
  }

  [Test]
  public async Task AddUser_TheNewAccountCanSignIn()
  {
    await AddUser(new { name = "Maria", email = "maria@pdv.test", password = "Mar1a-passw0rd", role = Roles.Cashier });

    var tokens = await OAuthFlow.SignInAsync(Client, "maria@pdv.test", "Mar1a-passw0rd");

    (await SendAsync(HttpMethod.Get, "/GetAllProducts", tokens.AccessToken)).StatusCode.Should().Be(HttpStatusCode.OK);
  }

  [Test]
  public async Task AddUser_WithoutARole_BecomesACashier()
  {
    var response = await AddUser(new { name = "Maria", email = "maria@pdv.test", password = "Mar1a-passw0rd" });

    (await ReadJsonAsync(response)).GetProperty("role").GetString().Should().Be(Roles.Cashier);
  }

  [Test]
  public async Task AddUser_IgnoresServerManagedFieldsSentByTheClient()
  {
    var response = await AddUser(new
    {
      id = "chosen-by-client",
      name = "Maria",
      email = "maria@pdv.test",
      password = "Mar1a-passw0rd",
      role = Roles.Cashier,
      salt = "AAAA",
      refreshToken = "stolen",
      token = "stolen",
    });

    var id = (await ReadJsonAsync(response)).GetProperty("id").GetString()!;
    id.Should().NotBe("chosen-by-client");
    var stored = Factory.Users.Store[id];
    stored.Salt.Should().NotBe("AAAA");
    stored.RefreshToken.Should().BeEmpty();
    stored.Token.Should().BeEmpty();
  }

  [TestCase("short")]
  [TestCase("")]
  public async Task AddUser_WithAWeakPassword_IsRejected(string password)
  {
    var response = await AddUser(new { name = "Maria", email = "maria@pdv.test", password, role = Roles.Cashier });

    response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    Factory.Users.Store.Values.Should().NotContain(user => user.Email == "maria@pdv.test");
  }

  [TestCase("not-an-email")]
  [TestCase("Maria <maria@pdv.test>")]
  [TestCase("")]
  public async Task AddUser_WithAnInvalidEmail_IsRejected(string email)
  {
    (await AddUser(new { name = "Maria", email, password = "Mar1a-passw0rd" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
  }

  [Test]
  public async Task AddUser_WithAnUnknownRole_IsRejected()
  {
    (await AddUser(new { name = "Maria", email = "maria@pdv.test", password = "Mar1a-passw0rd", role = "Superusuario" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
  }

  [Test]
  public async Task AddUser_WithoutAName_IsRejected()
  {
    (await AddUser(new { name = " ", email = "maria@pdv.test", password = "Mar1a-passw0rd" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
  }

  [Test]
  public async Task AddUser_WithAnEmailThatIsAlreadyTaken_IsAConflict_IgnoringCase()
  {
    var response = await AddUser(new { name = "Other", email = AuthApiFactory.CashierEmail.ToUpperInvariant(), password = "Mar1a-passw0rd" });

    response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    Factory.Users.Store.Should().HaveCount(2);
  }

  // ---- updating ----

  [Test]
  public async Task UpdateUser_WithoutAPassword_KeepsTheCurrentOneAndTheSessions()
  {
    var tokens = await OAuthFlow.SignInAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword);
    var before = Factory.Users.Store["cashier-id"];

    var response = await UpdateUser(new { id = "cashier-id", name = "Carla", lastName = "Nueva", email = AuthApiFactory.CashierEmail, role = Roles.Cashier });

    response.StatusCode.Should().Be(HttpStatusCode.OK);
    var after = Factory.Users.Store["cashier-id"];
    after.Name.Should().Be("Carla");
    after.Password.Should().Be(before.Password);
    after.Salt.Should().Be(before.Salt);
    (await OAuthFlow.RefreshAsync(Client, tokens.RefreshToken!)).StatusCode.Should().Be(HttpStatusCode.OK, "nothing security relevant changed");
  }

  [Test]
  public async Task UpdateUser_WithANewPassword_ReplacesItAndEndsTheOpenSessions()
  {
    var tokens = await OAuthFlow.SignInAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword);

    var response = await UpdateUser(new { id = "cashier-id", name = "Carlos", email = AuthApiFactory.CashierEmail, password = "Brand-new-passw0rd", role = Roles.Cashier });

    response.StatusCode.Should().Be(HttpStatusCode.OK);
    (await OAuthFlow.LoginAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword, OAuthFlow.NewVerifier()))
      .Headers.Location.Should().BeNull("the old password no longer works");
    (await OAuthFlow.LoginAsync(Client, AuthApiFactory.CashierEmail, "Brand-new-passw0rd", OAuthFlow.NewVerifier()))
      .StatusCode.Should().Be(HttpStatusCode.Redirect);
    (await OAuthFlow.ErrorCodeAsync(await OAuthFlow.RefreshAsync(Client, tokens.RefreshToken!))).Should().Be("invalid_grant");
  }

  [Test]
  public async Task UpdateUser_ChangingTheRole_EndsTheOpenSessions()
  {
    var tokens = await OAuthFlow.SignInAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword);

    await UpdateUser(new { id = "cashier-id", name = "Carlos", email = AuthApiFactory.CashierEmail, role = Roles.Administrator });

    Factory.Users.Store["cashier-id"].Role.Should().Be(Roles.Administrator);
    (await OAuthFlow.ErrorCodeAsync(await OAuthFlow.RefreshAsync(Client, tokens.RefreshToken!))).Should().Be("invalid_grant");
  }

  [Test]
  public async Task UpdateUser_CannotSetSaltOrTokens()
  {
    await UpdateUser(new { id = "cashier-id", name = "Carlos", email = AuthApiFactory.CashierEmail, role = Roles.Cashier, salt = "AAAA", refreshToken = "stolen" });

    Factory.Users.Store["cashier-id"].Salt.Should().NotBe("AAAA");
    Factory.Users.Store["cashier-id"].RefreshToken.Should().BeEmpty();
  }

  [Test]
  public async Task UpdateUser_ForAnUnknownUser_IsNotFound()
  {
    (await UpdateUser(new { id = "ghost", name = "X", email = "x@pdv.test", role = Roles.Cashier })).StatusCode.Should().Be(HttpStatusCode.NotFound);
  }

  [Test]
  public async Task UpdateUser_WithTheEmailOfAnotherUser_IsAConflict()
  {
    var response = await UpdateUser(new { id = "cashier-id", name = "Carlos", email = AuthApiFactory.AdminEmail, role = Roles.Cashier });

    response.StatusCode.Should().Be(HttpStatusCode.Conflict);
  }

  [Test]
  public async Task UpdateUser_KeepingItsOwnEmail_IsNotAConflict()
  {
    var response = await UpdateUser(new { id = "cashier-id", name = "Carlos", email = AuthApiFactory.CashierEmail.ToUpperInvariant(), role = Roles.Cashier });

    response.StatusCode.Should().Be(HttpStatusCode.OK);
  }

  [Test]
  public async Task UpdateUser_CannotDemoteTheLastAdministrator()
  {
    var response = await UpdateUser(new { id = "admin-id", name = "Ada", email = AuthApiFactory.AdminEmail, role = Roles.Cashier });

    response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    Factory.Users.Store["admin-id"].Role.Should().Be(Roles.Administrator);
  }

  [Test]
  public async Task UpdateUser_CanDemoteAnAdministratorWhenAnotherOneExists()
  {
    Factory.Users.Store["cashier-id"].Role = Roles.Administrator;

    var response = await UpdateUser(new { id = "admin-id", name = "Ada", email = AuthApiFactory.AdminEmail, role = Roles.Cashier });

    response.StatusCode.Should().Be(HttpStatusCode.OK);
  }

  // ---- deleting ----

  [Test]
  public async Task DeleteUser_RemovesTheUserAndEndsTheirSessions()
  {
    var tokens = await OAuthFlow.SignInAsync(Client, AuthApiFactory.CashierEmail, AuthApiFactory.CashierPassword);

    var response = await SendAsync(HttpMethod.Delete, "/DeleteUser?id=cashier-id", AdminToken);

    response.StatusCode.Should().Be(HttpStatusCode.OK);
    Factory.Users.Store.Should().NotContainKey("cashier-id");
    Factory.Grants.Grants.Values.Should().NotContain(grant => grant.SubjectId == "cashier-id");
    (await OAuthFlow.ErrorCodeAsync(await OAuthFlow.RefreshAsync(Client, tokens.RefreshToken!))).Should().Be("invalid_grant");
  }

  [Test]
  public async Task DeleteUser_CannotRemoveTheLastAdministrator()
  {
    var response = await SendAsync(HttpMethod.Delete, "/DeleteUser?id=admin-id", AdminToken);

    response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    Factory.Users.Store.Should().ContainKey("admin-id");
  }

  [Test]
  public async Task DeleteUser_ForAnUnknownUser_IsNotFound()
  {
    (await SendAsync(HttpMethod.Delete, "/DeleteUser?id=ghost", AdminToken)).StatusCode.Should().Be(HttpStatusCode.NotFound);
  }
}