using System.Linq.Expressions;
using Microsoft.AspNetCore.JsonPatch;
using Microsoft.AspNetCore.JsonPatch.Operations;

namespace TabTabGo.Core.Services;

public interface IBaseService<TEntity, TKey> :IBaseReadService<TEntity, TKey> where TEntity : class, IEntity
{
  
    #region Update Functions
    Task<TEntity> Update(TKey id, TEntity entity, CancellationToken cancellationToken = default);
    Task<TEntity> UpdateChanges(TKey id, TEntity entity, CancellationToken cancellationToken);
    Task<TEntity> Update(TKey id, JsonPatchDocument<TEntity> entity, CancellationToken cancellationToken = default);
    Task<TEntity> Update(TKey id, JsonObject entity, CancellationToken cancellationToken = default);
    void HandleJsonOperator(Operation operation, object affectedObject);

    /// <summary>
    /// Rejects a JSON Patch document that touches a protected property (key, audit fields, <c>IsEnabled</c>, related entities,
    /// properties hidden from serialization or the database mapping) or names too many extra-property keys. The default
    /// implementation accepts everything; <c>BaseService</c> enforces the rule.
    /// </summary>
    /// <param name="changes">The patch document</param>
    /// <exception cref="Exceptions.ApiException">A protected property is patched (400)</exception>
    void EnsurePatchable(JsonPatchDocument<TEntity> changes)
    {
    }

    /// <summary>
    /// Like <see cref="EnsurePatchable(JsonPatchDocument{TEntity})"/>, and also rejects a patch of a property the
    /// <paramref name="scope"/> is defined on. The default implementation applies the plain rule only.
    /// </summary>
    /// <param name="changes">The patch document</param>
    /// <param name="scope">The scope the caller reads and writes within; null means none</param>
    /// <exception cref="Exceptions.ApiException">A protected or scope-defining property is patched (400)</exception>
    void EnsurePatchable(JsonPatchDocument<TEntity> changes, Expression<Func<TEntity, bool>>? scope) => EnsurePatchable(changes);

    /// <summary>
    /// Merges a partial JSON object into an entity the way <see cref="Update(TKey, JsonObject, CancellationToken)"/> does: the
    /// entity's protected properties are skipped. The default implementation uses the default rules; <c>BaseService</c> uses its
    /// own <c>IsProtectedProperty</c>.
    /// </summary>
    /// <param name="changes">The partial entity</param>
    /// <param name="entity">The entity to change</param>
    void ApplyJson(JsonObject changes, TEntity entity) => Extensions.JsonExtensions.Populate(changes, entity, null);

    /// <summary>
    /// Checks the extra properties of an entity after a client patch was applied to it: key count, key length and value
    /// size. Call it before saving. The default implementation accepts everything.
    /// </summary>
    /// <param name="entity">The patched entity</param>
    /// <exception cref="Exceptions.ApiException">A limit is exceeded (400)</exception>
    void EnsureExtraPropertiesWithinLimits(TEntity entity)
    {
    }
    #endregion

    Task<TEntity> Create(TEntity? entity, CancellationToken cancellationToken = default);
    Task<TEntity> Delete(TKey id, CancellationToken cancellationToken = default);
    Task<bool> CanDelete(TKey id, CancellationToken cancellationToken = default);
    
   
    Task<bool> CanDelete(IEnumerable<TKey> ids, CancellationToken cancellationToken);
    Task<IEnumerable<TEntity>> Delete(IEnumerable<TKey> ids, CancellationToken cancellationToken);
}

