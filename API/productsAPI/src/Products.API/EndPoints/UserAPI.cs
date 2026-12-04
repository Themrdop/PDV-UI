using System.Net.Mail;
using Products.API.Auth;

public class UserAPI{

    public const int MinPasswordLength = 8;
    public const int MaxPasswordLength = 128;

    public class UserRequest
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string LastName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        /// <summary>Required to create a user. When updating, leave it empty to keep the current password.</summary>
        public string? Password { get; set; }
        /// <summary>Administrador or Dependiente. Defaults to Dependiente when empty.</summary>
        public string Role { get; set; } = string.Empty;
    }

    /// <summary>The public view of a user: password, salt and tokens never leave the server.</summary>
    public record UserResponse(string Id, string Name, string LastName, string Email, string Role)
    {
        internal static UserResponse From(User user) => new(user.Id, user.Name, user.LastName, user.Email, user.Role);
    }

    internal static async Task<IResult> GetUsers(IUserRepository userRepository, 
                                                 ILogger<User> logger, 
                                                 CancellationToken cancellationToken)
    {
        try
        {
            var response = (await userRepository.GetUsers(cancellationToken)).ToList();
            logger?.LogInformation("Se consultaron {count} usuarios", response.Count);
            
            return Results.Ok(response.Select(UserResponse.From).ToList());
        }
        catch (Exception ex)
        {
            logger?.LogError("Error consultando usuarios, exception: {ex}", ex);
            
            return Results.Problem(ex.Message);
        }
    }
    internal static async Task<IResult> GetUserById(string id, 
                                                    IUserRepository userRepository, 
                                                    ILogger<User> logger, 
                                                    CancellationToken cancellationToken)
    {
        try
        {
            if(string.IsNullOrWhiteSpace(id))
                return Results.BadRequest();

            var response = await userRepository.GetUserById(id, cancellationToken);
            logger?.LogInformation("Se consulto el usuario: {user}", id);
            
            return response is null ? Results.NotFound() : Results.Ok(UserResponse.From(response));
        }
        catch (Exception ex)
        {
            logger?.LogError("Error consultando usuario, exception: {ex}", ex);
            
            return Results.Problem(ex.Message);
        }
    }

    internal static async Task<IResult> SaveUser(UserRequest user, 
                                                 IUserRepository userRepository, 
                                                 ILogger<User> logger, 
                                                 CancellationToken cancellationToken)
    {
        try
        {
            if(user is null)
                return Results.BadRequest();

            var error = Validate(user, passwordRequired: true);
            if(error is not null)
                return Results.Problem(detail: error, statusCode: StatusCodes.Status400BadRequest);

            if(await userRepository.GetUserByEmail(user.Email, cancellationToken) is not null)
                return Results.Problem(detail: "Ya existe un usuario con ese correo.", statusCode: StatusCodes.Status409Conflict);

            var (hash, salt) = PasswordHasher.Hash(user.Password!);

            var response = await userRepository.SaveUser(new User
            {
                Name = user.Name.Trim(),
                LastName = (user.LastName ?? string.Empty).Trim(),
                Email = user.Email.Trim(),
                Role = NormalizeRole(user.Role),
                Password = hash,
                Salt = salt,
            }, cancellationToken);
            logger?.LogInformation("Se guardo el usuario: {user}", response.Id);
            
            return Results.Ok(UserResponse.From(response));
        }
        catch (Exception ex)
        {
            logger?.LogError("Error guardando usuario, exception: {ex}", ex);
            
            return Results.Problem(ex.Message);
        }
    }

    internal static async Task<IResult> UpdateUser(UserRequest user, 
                                                   IUserRepository userRepository, 
                                                   IGrantRepository grantRepository, 
                                                   ILogger<User> logger, 
                                                   CancellationToken cancellationToken)
    {
        try
        {
            if(user is null || string.IsNullOrWhiteSpace(user.Id))
                return Results.BadRequest();

            var error = Validate(user, passwordRequired: false);
            if(error is not null)
                return Results.Problem(detail: error, statusCode: StatusCodes.Status400BadRequest);

            var existing = await userRepository.GetUserById(user.Id, cancellationToken);
            if(existing is null)
                return Results.NotFound();

            var sameEmail = await userRepository.GetUserByEmail(user.Email, cancellationToken);
            if(sameEmail is not null && sameEmail.Id != existing.Id)
                return Results.Problem(detail: "Ya existe un usuario con ese correo.", statusCode: StatusCodes.Status409Conflict);

            var role = NormalizeRole(user.Role);
            var roleChanged = existing.Role != role;

            if(roleChanged && existing.Role == Roles.Administrator && await IsLastAdministrator(existing, userRepository, cancellationToken))
                return Results.Problem(detail: "No se puede quitar el rol al ultimo administrador.", statusCode: StatusCodes.Status409Conflict);

            // Only these fields can be changed from the outside; salt and tokens are managed by the server.
            existing.Name = user.Name.Trim();
            existing.LastName = (user.LastName ?? string.Empty).Trim();
            existing.Email = user.Email.Trim();
            existing.Role = role;

            var passwordChanged = !string.IsNullOrEmpty(user.Password);
            if(passwordChanged)
                (existing.Password, existing.Salt) = PasswordHasher.Hash(user.Password!);

            var response = await userRepository.UpdateUser(existing, cancellationToken);

            // New password or role: sessions issued with the old ones must not be renewable.
            if(passwordChanged || roleChanged)
                await grantRepository.RemoveBySubject(existing.Id, cancellationToken);

            logger?.LogInformation("Se actualizo el usuario: {user}", response.Id);
            
            return Results.Ok(UserResponse.From(response));
        }
        catch (Exception ex)
        {
            logger?.LogError("Error actualizando usuario, exception: {ex}", ex);
            
            return Results.Problem(ex.Message);
        }
    }

    internal static async Task<IResult> DeleteUser(string id, 
                                                   IUserRepository userRepository, 
                                                   IGrantRepository grantRepository, 
                                                   ILogger<User> logger, 
                                                   CancellationToken cancellationToken)
    {
        try
        {
            if(string.IsNullOrWhiteSpace(id))
                return Results.BadRequest();

            var existing = await userRepository.GetUserById(id, cancellationToken);
            if(existing is null)
                return Results.NotFound();

            if(existing.Role == Roles.Administrator && await IsLastAdministrator(existing, userRepository, cancellationToken))
                return Results.Problem(detail: "No se puede eliminar al ultimo administrador.", statusCode: StatusCodes.Status409Conflict);

            var response = await userRepository.DeleteUser(id, cancellationToken);
            await grantRepository.RemoveBySubject(id, cancellationToken);
            logger?.LogInformation("Se elimino el usuario: {user}", id);
            
            return Results.Ok(response);
        }
        catch (Exception ex)
        {
            logger?.LogError("Error eliminando usuario, exception: {ex}", ex);
            
            return Results.Problem(ex.Message);
        }
    }

    private static string NormalizeRole(string? role) => string.IsNullOrWhiteSpace(role) ? Roles.Cashier : role.Trim();

    private static string? Validate(UserRequest user, bool passwordRequired)
    {
        if(string.IsNullOrWhiteSpace(user.Name))
            return "El nombre es requerido.";

        var email = user.Email?.Trim() ?? string.Empty;
        if(email.Length > 254 || !MailAddress.TryCreate(email, out var address) || address.Address != email)
            return "El correo no es válido.";

        if(!Roles.IsValid(NormalizeRole(user.Role)))
            return "El rol no es válido.";

        if(passwordRequired || !string.IsNullOrEmpty(user.Password))
        {
            var length = user.Password?.Length ?? 0;
            if(length < MinPasswordLength || length > MaxPasswordLength)
                return $"La contraseña debe tener entre {MinPasswordLength} y {MaxPasswordLength} caracteres.";
        }

        return null;
    }

    // Without at least one administrator nobody could manage users anymore.
    private static async Task<bool> IsLastAdministrator(User administrator, IUserRepository userRepository, CancellationToken cancellationToken)
    {
        var users = await userRepository.GetUsers(cancellationToken);

        return !users.Any(user => user.Role == Roles.Administrator && user.Id != administrator.Id);
    }
}