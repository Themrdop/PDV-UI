using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;
using Product.API.Auth.Test.Fakes;
using Products.API.Auth;

namespace Product.API.Auth.Test;

/// <summary>
/// The real API pipeline (CORS, JWT bearer, policies, OAuth endpoints) with in-memory users/grants and mocked domain repositories.
/// </summary>
public class AuthApiFactory : WebApplicationFactory<Program>
{
  public const string SigningKey = "integration-test-signing-key-0123456789";
  public const string RedirectUri = "com.electron.pdv:/oauth2redirect";
  public const string ElectronicBillSecret = "electronic-bill-test-secret";

  public const string AdminEmail = "admin@pdv.test";
  public const string AdminPassword = "Admin#Passw0rd";
  public const string CashierEmail = "cajero@pdv.test";
  public const string CashierPassword = "Cajero#Passw0rd";

  // Hashing is deliberately slow, so the fixtures are hashed once per test run.
  private static readonly Lazy<(string Hash, string Salt)> AdminHash = new(() => PasswordHasher.Hash(AdminPassword));
  private static readonly Lazy<(string Hash, string Salt)> CashierHash = new(() => PasswordHasher.Hash(CashierPassword));

  public InMemoryUserRepository Users { get; } = new();
  public InMemoryGrantRepository Grants { get; } = new();
  public Mock<IProductsRepository> Products { get; } = new();
  public Mock<ICommerceInformationRepository> Commerce { get; } = new();
  public Mock<IBillRepository> Bills { get; } = new();

  public AuthApiFactory()
  {
    SeedUsers();

    Commerce.Setup(repository => repository.GetCommerceInformation(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CommerceInformation { name = "Comercio de prueba" });
    Commerce.Setup(repository => repository.GetCertificate(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new byte[] { 1, 2, 3 });
  }

  /// <summary>
  /// Back to the initial users and no grants; users keep their ids so cached access tokens stay valid.
  /// </summary>
  public void ResetState()
  {
    Users.Store.Clear();
    SeedUsers();
    Grants.Grants.Clear();
    Products.Invocations.Clear();
    Commerce.Invocations.Clear();
    Bills.Invocations.Clear();
  }

  private void SeedUsers()
  {
    Users.Store["admin-id"] = new User { Id = "admin-id", Name = "Ada", LastName = "Admin", Email = AdminEmail, Role = Roles.Administrator, Password = AdminHash.Value.Hash, Salt = AdminHash.Value.Salt };
    Users.Store["cashier-id"] = new User { Id = "cashier-id", Name = "Carlos", LastName = "Cajero", Email = CashierEmail, Role = Roles.Cashier, Password = CashierHash.Value.Hash, Salt = CashierHash.Value.Salt };
  }

  protected override void ConfigureWebHost(IWebHostBuilder builder)
  {
    builder.UseEnvironment("Development");

    builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
      ["Auth:SigningKey"] = SigningKey,
      ["Auth:Clients:electronicbill:Secret"] = ElectronicBillSecret,
    }));

    builder.ConfigureTestServices(services =>
    {
      Replace<IUserRepository>(services, Users);
      Replace<IGrantRepository>(services, Grants);
      Replace(services, Products.Object);
      Replace(services, Commerce.Object);
      Replace(services, Bills.Object);
    });
  }

  public HttpClient CreateApiClient() => CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

  private static void Replace<T>(IServiceCollection services, T instance) where T : class
  {
    services.RemoveAll<T>();
    services.AddSingleton(instance);
  }
}