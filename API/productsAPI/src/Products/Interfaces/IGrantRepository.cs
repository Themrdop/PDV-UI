using Products.Models;

namespace Products.Interfaces
{
  public interface IGrantRepository
  {
    Task Store(PersistedGrant grant, CancellationToken cancellationToken);

    /// <summary>
    /// Atomically removes and returns the grant. Returns null when it is unknown, of another type or expired,
    /// which makes every grant single use even under concurrent requests.
    /// </summary>
    Task<PersistedGrant?> Consume(string type, string id, CancellationToken cancellationToken);

    Task RemoveBySubject(string subjectId, CancellationToken cancellationToken);
  }
}