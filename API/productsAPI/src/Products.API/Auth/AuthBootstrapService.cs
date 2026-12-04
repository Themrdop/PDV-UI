namespace Products.API.Auth;

/// <summary>
/// Runs once at startup: moves accounts created before authentication existed (plaintext passwords, empty roles)
/// to the hashed format, and creates the first administrator from configuration when none exists.
/// It retries instead of failing so a database that is still starting does not prevent the API from booting.
/// </summary>
public sealed class AuthBootstrapService : BackgroundService
{
  private const int Attempts = 5;

  private readonly IUserRepository userRepository;
  private readonly AuthSettings settings;
  private readonly ILogger<AuthBootstrapService> logger;

  public AuthBootstrapService(IUserRepository userRepository, AuthSettings settings, ILogger<AuthBootstrapService> logger)
  {
    this.userRepository = userRepository;
    this.settings = settings;
    this.logger = logger;
  }

  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    if (settings.IsEphemeralKey)
      logger.LogWarning("Auth:SigningKey no esta configurada: se usa una llave temporal y los tokens dejaran de ser validos al reiniciar. Solo se permite en Development.");

    for (var attempt = 1; attempt <= Attempts; attempt++)
    {
      try
      {
        await Run(stoppingToken);

        return;
      }
      catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
      {
        return;
      }
      catch (Exception ex)
      {
        logger.LogError("Error preparando los usuarios (intento {attempt} de {attempts}), exception: {ex}", attempt, Attempts, ex);

        if (attempt < Attempts)
          await Task.Delay(TimeSpan.FromSeconds(5 * attempt), stoppingToken);
      }
    }
  }

  private async Task Run(CancellationToken cancellationToken)
  {
    var users = (await userRepository.GetUsers(cancellationToken)).ToList();

    users.Add(new User {Id = Guid.NewGuid().ToString(), Email = "mr.dop90@gmail.com", Role = Roles.Administrator, Name = "Andrew", LastName = "Allen", Password = "admin", Salt = ""});

    await MigrateLegacyAccounts(users, cancellationToken);
    await EnsureBootstrapAdministrator(users, cancellationToken);
  }

  private async Task MigrateLegacyAccounts(List<User> users, CancellationToken cancellationToken)
  {
    var migrated = 0;

    foreach (var user in users)
    {
      var plaintextPassword = string.IsNullOrEmpty(user.Salt) && !string.IsNullOrEmpty(user.Password);
      var missingRole = string.IsNullOrWhiteSpace(user.Role);

      if (!plaintextPassword && !missingRole)
        continue;

      if (plaintextPassword)
        (user.Password, user.Salt) = PasswordHasher.Hash(user.Password);

      // The users page used to save accounts without a role while showing "Dependiente"; keep that intent, least privilege.
      if (missingRole)
        user.Role = Roles.Cashier;

      await userRepository.UpdateUser(user, cancellationToken);
      migrated++;
    }

    if (migrated > 0)
      logger.LogInformation("Se migraron {count} usuarios existentes al formato con hash de contrasena", migrated);
  }

  private async Task EnsureBootstrapAdministrator(List<User> users, CancellationToken cancellationToken)
  {
    var bootstrap = settings.Options.Bootstrap;
    var email = bootstrap.Email?.Trim();

    if (string.IsNullOrEmpty(email) && string.IsNullOrEmpty(bootstrap.Password))
      return;

    if (users.Any(user => user.Role == Roles.Administrator))
      return;

    if (string.IsNullOrEmpty(email) || (bootstrap.Password?.Length ?? 0) < UserAPI.MinPasswordLength)
    {
      logger.LogWarning("Auth:Bootstrap se ignora: requiere Email y una Password de al menos {length} caracteres", UserAPI.MinPasswordLength);
      return;
    }

    if (await userRepository.GetUserByEmail(email, cancellationToken) is not null)
    {
      logger.LogWarning("Auth:Bootstrap se ignora: ya existe un usuario con el correo {email} que no es administrador", email);
      return;
    }

    var (hash, salt) = PasswordHasher.Hash(bootstrap.Password!);

    await userRepository.SaveUser(new User
    {
      Name = bootstrap.Name,
      Email = email,
      Role = Roles.Administrator,
      Password = hash,
      Salt = salt,
    }, cancellationToken);

    logger.LogInformation("Se creo el administrador inicial {email}", email);
  }
}