using System.Collections.Concurrent;

namespace Product.API.Auth.Test.Fakes;

/// <summary>
/// Behaves like the Mongo repository: callers get copies, so a handler that forgets to persist a change is caught.
/// </summary>
public class InMemoryUserRepository : IUserRepository
{
  public ConcurrentDictionary<string, User> Store { get; } = new();

  public Task<IEnumerable<User>> GetUsers(CancellationToken cancellationToken) =>
    Task.FromResult<IEnumerable<User>>(Store.Values.Select(Clone).ToList());

  public Task<User> GetUserById(string id, CancellationToken cancellationToken) =>
    Task.FromResult(Store.TryGetValue(id, out var user) ? Clone(user) : null!);

  public Task<User?> GetUserByEmail(string email, CancellationToken cancellationToken)
  {
    var user = Store.Values.FirstOrDefault(candidate => string.Equals(candidate.Email, email.Trim(), StringComparison.OrdinalIgnoreCase));

    return Task.FromResult(user is null ? null : Clone(user));
  }

  public Task<User> SaveUser(User user, CancellationToken cancellationToken)
  {
    user.Id = Guid.NewGuid().ToString();
    Store[user.Id] = Clone(user);

    return Task.FromResult(user);
  }

  public Task<User> UpdateUser(User user, CancellationToken cancellationToken)
  {
    Store[user.Id] = Clone(user);

    return Task.FromResult(user);
  }

  public Task<bool> DeleteUser(string id, CancellationToken cancellationToken) =>
    Task.FromResult(Store.TryRemove(id, out _));

  public static User Clone(User user) => new()
  {
    Id = user.Id,
    Name = user.Name,
    LastName = user.LastName,
    Email = user.Email,
    Password = user.Password,
    Role = user.Role,
    Token = user.Token,
    RefreshToken = user.RefreshToken,
    RefreshTokenExpiryTime = user.RefreshTokenExpiryTime,
    TokenExpiryTime = user.TokenExpiryTime,
    Salt = user.Salt,
  };
}

public class InMemoryGrantRepository : IGrantRepository
{
  public ConcurrentDictionary<string, PersistedGrant> Grants { get; } = new();

  public Task Store(PersistedGrant grant, CancellationToken cancellationToken)
  {
    foreach (var expired in Grants.Values.Where(candidate => candidate.ExpiresAt < DateTime.UtcNow))
      Grants.TryRemove(expired.Id, out _);

    Grants[grant.Id] = grant;

    return Task.CompletedTask;
  }

  // TryRemove is atomic, like findOneAndDelete: only one concurrent caller gets the grant.
  public Task<PersistedGrant?> Consume(string type, string id, CancellationToken cancellationToken)
  {
    if (!Grants.TryGetValue(id, out var grant) || grant.Type != type || !Grants.TryRemove(id, out grant))
      return Task.FromResult<PersistedGrant?>(null);

    return Task.FromResult<PersistedGrant?>(grant.ExpiresAt > DateTime.UtcNow ? grant : null);
  }

  public Task RemoveBySubject(string subjectId, CancellationToken cancellationToken)
  {
    foreach (var grant in Grants.Values.Where(candidate => candidate.SubjectId == subjectId))
      Grants.TryRemove(grant.Id, out _);

    return Task.CompletedTask;
  }
}