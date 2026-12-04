using MongoDB.Driver;
using Products.Interfaces;
using Products.Models;

namespace Products.DataAccess
{
  public class GrantRepository : IGrantRepository
  {
    private readonly IMongoCollection<PersistedGrant> Grants;

    public GrantRepository(DataBaseImplementation mongo)
    {
      Grants = mongo.database.GetCollection<PersistedGrant>("PersistedGrants");
    }

    public async Task Store(PersistedGrant grant, CancellationToken cancellationToken)
    {
      // Expired grants are dead weight, so they are dropped on write instead of requiring a TTL index.
      await Grants.DeleteManyAsync(Builders<PersistedGrant>.Filter.Lt(g => g.ExpiresAt, DateTime.UtcNow), cancellationToken);

      await Grants.InsertOneAsync(grant, null, cancellationToken);
    }

    public async Task<PersistedGrant?> Consume(string type, string id, CancellationToken cancellationToken)
    {
      var filter = Builders<PersistedGrant>.Filter.And(
        Builders<PersistedGrant>.Filter.Eq(g => g.Id, id),
        Builders<PersistedGrant>.Filter.Eq(g => g.Type, type));

      // Delete and read in one atomic operation: only one concurrent caller can ever receive the grant.
      var grant = await Grants.FindOneAndDeleteAsync(filter, null, cancellationToken);

      return grant is not null && grant.ExpiresAt > DateTime.UtcNow ? grant : null;
    }

    public async Task RemoveBySubject(string subjectId, CancellationToken cancellationToken)
    {
      await Grants.DeleteManyAsync(Builders<PersistedGrant>.Filter.Eq(g => g.SubjectId, subjectId), cancellationToken);
    }
  }
}