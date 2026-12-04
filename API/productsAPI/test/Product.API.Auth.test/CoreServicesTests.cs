using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Products.API.Auth;

namespace Product.API.Auth.Test;

[TestFixture]
public class AuthSettingsTests
{
  private const string ValidKey = "a-valid-signing-key-with-32-chars!!";

  [Test]
  public void Constructor_WithoutKeyOutsideDevelopment_RefusesToStart()
  {
    var create = () => new AuthSettings(new AuthOptions(), allowEphemeralKey: false);

    create.Should().Throw<InvalidOperationException>().WithMessage("*Auth:SigningKey is required*");
  }

  [Test]
  public void Constructor_WithAShortKey_RefusesToStart()
  {
    var create = () => new AuthSettings(new AuthOptions { SigningKey = "too-short" }, allowEphemeralKey: true);

    create.Should().Throw<InvalidOperationException>().WithMessage("*at least 32 characters*");
  }

  [Test]
  public void Constructor_WithoutKeyInDevelopment_UsesATemporaryKey()
  {
    var settings = new AuthSettings(new AuthOptions(), allowEphemeralKey: true);

    settings.IsEphemeralKey.Should().BeTrue();
    settings.SigningKey.KeySize.Should().BeGreaterOrEqualTo(256);
  }

  [Test]
  public void Constructor_WithAConfiguredKey_IsNotTemporary()
  {
    new AuthSettings(new AuthOptions { SigningKey = ValidKey }, allowEphemeralKey: false).IsEphemeralKey.Should().BeFalse();
  }

  [TestCase(nameof(AuthOptions.AccessTokenMinutes))]
  [TestCase(nameof(AuthOptions.AuthorizationCodeSeconds))]
  [TestCase(nameof(AuthOptions.RefreshTokenIdleHours))]
  [TestCase(nameof(AuthOptions.RefreshTokenAbsoluteHours))]
  [TestCase(nameof(AuthOptions.MaxFailedLogins))]
  [TestCase(nameof(AuthOptions.LockoutMinutes))]
  public void Constructor_WithANonPositiveLifetime_RefusesToStart(string property)
  {
    var options = new AuthOptions { SigningKey = ValidKey };
    typeof(AuthOptions).GetProperty(property)!.SetValue(options, 0);

    var create = () => new AuthSettings(options, allowEphemeralKey: false);

    create.Should().Throw<InvalidOperationException>().WithMessage($"*{property}*");
  }
}

[TestFixture]
public class OAuthClientTests
{
  private static OAuthClient PublicClient() => new("pdv-ui", new ClientOptions
  {
    RedirectUris = new[] { "com.electron.pdv:/oauth2redirect" },
    Scopes = new[] { "api", "extra" },
    GrantTypes = new[] { GrantTypes.AuthorizationCode, GrantTypes.RefreshToken },
  });

  [Test]
  public void ResolveScope_DefaultsToEveryScopeOfTheClient()
  {
    PublicClient().ResolveScope(null).Should().Be("api extra");
    PublicClient().ResolveScope("  ").Should().Be("api extra");
  }

  [Test]
  public void ResolveScope_AllowsASubsetAndIgnoresDuplicates()
  {
    PublicClient().ResolveScope("extra extra").Should().Be("extra");
  }

  [Test]
  public void ResolveScope_RejectsAnythingTheClientDoesNotOwn()
  {
    PublicClient().ResolveScope("api certificate:read").Should().BeNull();
  }

  [TestCase("com.electron.pdv:/oauth2redirect", true)]
  [TestCase("com.electron.pdv:/oauth2redirect/", false)]
  [TestCase("com.electron.pdv:/oauth2redirect?x=1", false)]
  [TestCase("com.electron.pdv:/oauth2redirect.evil", false)]
  [TestCase("COM.ELECTRON.PDV:/oauth2redirect", false)]
  [TestCase("", false)]
  public void AllowsRedirectUri_RequiresAnExactMatch(string redirectUri, bool expected)
  {
    PublicClient().AllowsRedirectUri(redirectUri).Should().Be(expected);
  }

  [Test]
  public void SecretMatches_OnlyForTheConfiguredSecret()
  {
    var client = new OAuthClient("svc", new ClientOptions { Secret = "s3cret", GrantTypes = new[] { GrantTypes.ClientCredentials } });

    client.IsConfidential.Should().BeTrue();
    client.SecretMatches("s3cret").Should().BeTrue();
    client.SecretMatches("S3cret").Should().BeFalse();
    client.SecretMatches("").Should().BeFalse();
    client.SecretMatches(null).Should().BeFalse();
    PublicClient().SecretMatches("anything").Should().BeFalse();
  }
}

[TestFixture]
public class ClientRegistryTests
{
  private static ClientRegistry Registry(Dictionary<string, ClientOptions> clients) =>
    new(new AuthSettings(new AuthOptions { SigningKey = "a-valid-signing-key-with-32-chars!!", Clients = clients }, false),
        NullLogger<ClientRegistry>.Instance);

  [Test]
  public void ServiceClientsWithoutASecretStayDisabled()
  {
    var registry = Registry(new Dictionary<string, ClientOptions>
    {
      ["no-secret"] = new() { GrantTypes = new[] { GrantTypes.ClientCredentials }, Scopes = new[] { "x" } },
      ["with-secret"] = new() { Secret = "s", GrantTypes = new[] { GrantTypes.ClientCredentials }, Scopes = new[] { "x" } },
    });

    registry.Find("no-secret").Should().BeNull();
    registry.Find("with-secret").Should().NotBeNull();
  }

  [Test]
  public void ClientsWithUnknownGrantTypesAreIgnored()
  {
    Registry(new Dictionary<string, ClientOptions> { ["odd"] = new() { GrantTypes = new[] { "password" } } })
      .Find("odd").Should().BeNull();
  }

  [Test]
  public void Find_IgnoresCaseAndUnknownIds()
  {
    var registry = Registry(new Dictionary<string, ClientOptions> { ["pdv-ui"] = new() { GrantTypes = new[] { GrantTypes.AuthorizationCode } } });

    registry.Find("PDV-UI").Should().NotBeNull();
    registry.Find("nobody").Should().BeNull();
    registry.Find(null).Should().BeNull();
  }
}

[TestFixture]
public class LoginThrottleTests
{
  private static LoginThrottle Throttle(int maxFailures = 3) =>
    new(new MemoryCache(new MemoryCacheOptions()),
        new AuthSettings(new AuthOptions { SigningKey = "a-valid-signing-key-with-32-chars!!", MaxFailedLogins = maxFailures }, false));

  [Test]
  public void LocksTheUsernameAfterTooManyFailures()
  {
    var throttle = Throttle();

    for (var attempt = 0; attempt < 2; attempt++)
    {
      throttle.RecordFailure("ana@pdv.test");
      throttle.IsLocked("ana@pdv.test").Should().BeFalse();
    }

    throttle.RecordFailure("ana@pdv.test");

    throttle.IsLocked("ana@pdv.test").Should().BeTrue();
  }

  [Test]
  public void TheLockoutIsPerUsernameAndIgnoresCase()
  {
    var throttle = Throttle(maxFailures: 1);

    throttle.RecordFailure("Ana@PDV.test ");

    throttle.IsLocked("ana@pdv.test").Should().BeTrue();
    throttle.IsLocked("luis@pdv.test").Should().BeFalse();
  }

  [Test]
  public void ASuccessfulLoginClearsTheFailures()
  {
    var throttle = Throttle(maxFailures: 1);
    throttle.RecordFailure("ana@pdv.test");

    throttle.Reset("ana@pdv.test");

    throttle.IsLocked("ana@pdv.test").Should().BeFalse();
  }
}