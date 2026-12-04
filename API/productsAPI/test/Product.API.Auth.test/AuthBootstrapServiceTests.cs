using Microsoft.Extensions.Logging.Abstractions;
using Product.API.Auth.Test.Fakes;
using Products.API.Auth;

namespace Product.API.Auth.Test;

[TestFixture]
public class AuthBootstrapServiceTests
{
  private InMemoryUserRepository users = null!;

  [SetUp]
  public void SetUp() => users = new InMemoryUserRepository();

  private async Task RunAsync(BootstrapAdminOptions? bootstrap = null)
  {
    var settings = new AuthSettings(new AuthOptions { SigningKey = "a-valid-signing-key-with-32-chars!!", Bootstrap = bootstrap ?? new() }, false);
    var service = new AuthBootstrapService(users, settings, NullLogger<AuthBootstrapService>.Instance);

    await service.StartAsync(CancellationToken.None);
    await service.ExecuteTask!;
  }

  [Test]
  public async Task AccountsWithPlaintextPasswordsAreMigratedToHashes()
  {
    users.Store["1"] = new User { Id = "1", Email = "old@pdv.test", Password = "legacy-plaintext", Role = Roles.Administrator };

    await RunAsync();

    var migrated = users.Store["1"];
    migrated.Password.Should().NotBe("legacy-plaintext");
    migrated.Salt.Should().NotBeEmpty();
    PasswordHasher.Verify("legacy-plaintext", migrated.Password, migrated.Salt).Should().BeTrue("the existing password keeps working");
    migrated.Role.Should().Be(Roles.Administrator);
  }

  [Test]
  public async Task AccountsWithoutARoleBecomeCashiers()
  {
    users.Store["1"] = new User { Id = "1", Email = "old@pdv.test", Password = "legacy-plaintext", Role = "" };

    await RunAsync();

    users.Store["1"].Role.Should().Be(Roles.Cashier);
  }

  [Test]
  public async Task AlreadyHashedAccountsAreLeftUntouched()
  {
    var (hash, salt) = PasswordHasher.Hash("Already-hashed-1");
    users.Store["1"] = new User { Id = "1", Email = "ok@pdv.test", Password = hash, Salt = salt, Role = Roles.Cashier };

    await RunAsync();

    users.Store["1"].Password.Should().Be(hash);
    users.Store["1"].Salt.Should().Be(salt);
  }

  [Test]
  public async Task TheBootstrapAdministratorIsCreatedWhenNoneExists()
  {
    await RunAsync(new BootstrapAdminOptions { Email = "owner@pdv.test", Password = "Owner-passw0rd", Name = "Dueño" });

    var admin = users.Store.Values.Should().ContainSingle().Subject;
    admin.Role.Should().Be(Roles.Administrator);
    admin.Email.Should().Be("owner@pdv.test");
    PasswordHasher.Verify("Owner-passw0rd", admin.Password, admin.Salt).Should().BeTrue();
  }

  [Test]
  public async Task TheBootstrapAdministratorIsNotCreatedAgainOnceAnAdministratorExists()
  {
    var bootstrap = new BootstrapAdminOptions { Email = "owner@pdv.test", Password = "Owner-passw0rd" };
    await RunAsync(bootstrap);

    var created = users.Store.Values.Single();
    users.Store.TryRemove(created.Id, out _);
    users.Store["other"] = new User { Id = "other", Email = "boss@pdv.test", Role = Roles.Administrator, Password = created.Password, Salt = created.Salt };

    await RunAsync(bootstrap);

    users.Store.Should().ContainSingle().Which.Key.Should().Be("other");
  }

  [Test]
  public async Task AWeakBootstrapPasswordIsIgnored()
  {
    await RunAsync(new BootstrapAdminOptions { Email = "owner@pdv.test", Password = "short" });

    users.Store.Should().BeEmpty();
  }

  [Test]
  public async Task TheBootstrapAdministratorDoesNotTakeOverAnExistingAccount()
  {
    var (hash, salt) = PasswordHasher.Hash("Some-passw0rd");
    users.Store["1"] = new User { Id = "1", Email = "owner@pdv.test", Password = hash, Salt = salt, Role = Roles.Cashier };

    await RunAsync(new BootstrapAdminOptions { Email = "OWNER@pdv.test", Password = "Owner-passw0rd" });

    users.Store.Should().ContainSingle().Which.Value.Role.Should().Be(Roles.Cashier);
  }
}