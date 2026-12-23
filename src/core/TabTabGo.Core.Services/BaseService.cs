using System.Linq.Expressions;
using Microsoft.Extensions.Logging;
using TabTabGo.Core.Entities;
using TabTabGo.Core.Extensions;
using Microsoft.AspNetCore.JsonPatch;
using Microsoft.AspNetCore.JsonPatch.Adapters;
using System.Reflection;
using System.Text.Json.Nodes;
using LinqKit;
using Newtonsoft.Json.Serialization;
using Microsoft.AspNetCore.JsonPatch.Operations;
using System.Net;

using TabTabGo.Core.Data;
using TabTabGo.Core.Exceptions;
using TabTabGo.Core.ViewModels;
// ReSharper disable All
namespace TabTabGo.Core.Services;

public abstract class BaseService<TEntity, TKey> : BaseReadService<TEntity, TKey>, IBaseService<TEntity, TKey>
    where TEntity : class, IEntity
{
    private const int MaxPatchOperations = 1000;

    protected readonly IUnitOfWork _unitOfWork;

    public new IGenericRepository<TEntity?, TKey> CurrentRepository =>
        (IGenericRepository<TEntity?, TKey>)base.CurrentRepository;

    public BaseService(IUnitOfWork unitOfWork, IGenericRepository<TEntity, TKey> repository,
        ILogger<BaseService<TEntity, TKey>> logger) : base(repository, logger)
    {
        _unitOfWork = unitOfWork;
    }
    
    public BaseService(IUnitOfWork unitOfWork,
        ILogger<BaseService<TEntity, TKey>> logger) : base(unitOfWork.Repository<TEntity,TKey>(), logger)
    {
        _unitOfWork = unitOfWork;
    }

    #region Create Methods

    /// <summary>
    /// Create Entity
    /// </summary>
    /// <param name="entity"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public virtual async Task<TEntity> Create(TEntity entity,
        CancellationToken cancellationToken = default)
    {
        if (!IsValidToCreate(entity, out string errorMessage))
            throw new ApiException($"Failed to create {entity.ToString()}. {errorMessage}.", errorNumber: 2001);
        await PreCreate(entity, cancellationToken);
        var newEntity = await CurrentRepository.InsertAsync(entity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken: cancellationToken);
        await LoadEntityAsync(GetKey(entity), cancellationToken);
        await PostCreate(CurrentEntity, cancellationToken);
        return CurrentEntity;
    }

    /// <summary>
    /// Validate passed entity before createed in DB
    /// </summary>
    /// <param name="entity"></param>
    /// <param name="validationErrorMessage"></param>
    /// <returns></returns>
    public virtual bool IsValidToCreate(TEntity entity, out string validationErrorMessage)
    {
        validationErrorMessage = string.Empty;
        return true;
    }

    /// <summary>
    /// Post Create methods
    /// </summary>
    /// <param name="entity"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    protected virtual Task PostCreate(TEntity entity,
        CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }

    protected virtual Task PreCreate(TEntity entity,
        CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }

    #endregion

    #region Delete Methods

    /// <summary>
    /// Delete an entity ( Disable entity)
    /// </summary>
    /// <param name="id"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public virtual async Task<TEntity> Delete(TKey id, CancellationToken cancellationToken = default)
    {
        await LoadEntityAsync(id, cancellationToken: cancellationToken);

        if (!IsValidToDelete(CurrentEntity, out string errorMessage))
            throw new Exception($"Can't delete {CurrentEntity.ToString()}. {errorMessage}");
        await PreDelete(this.CurrentEntity, cancellationToken);
        CurrentEntity.IsEnabled = false;
        await _unitOfWork.SaveChangesAsync(cancellationToken: cancellationToken);
        await PostDelete(this.CurrentEntity, cancellationToken);
        return CurrentEntity;
    }

    /// <summary>
    /// Validate if entity can be deleted 
    /// </summary>
    /// <param name="entity"></param>
    /// <param name="validationErrorMessage"></param>
    /// <returns></returns>
    public virtual bool IsValidToDelete(TEntity entity, out string validationErrorMessage)
    {
        validationErrorMessage = string.Empty;
        return true;
    }

    /// <summary>
    /// function executed after the delete eneityt is completed 
    /// </summary>
    /// <param name="entity"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    protected virtual Task PostDelete(TEntity entity,
        CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }

    protected virtual Task PreDelete(TEntity entity,
        CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }

    protected virtual Task PostDelete(IEnumerable<TEntity> entity,
        CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }

    protected virtual async Task PreDelete(IEnumerable<TEntity> entity,
        CancellationToken cancellationToken = default)
    {
    }

    /// <summary>
    /// Function used to check if can delete entity from client side 
    /// </summary>
    /// <param name="id"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public virtual async Task<bool> CanDelete(TKey id, CancellationToken cancellationToken = default)
    {
        await LoadEntityAsync(id, cancellationToken);
        return IsValidToDelete(CurrentEntity, out string errorMessage);
    }

    public virtual Task<Stream> ExportFile<TResult>(ExportConfiguration config, object oDataQueryOptions,
        Expression<Func<TEntity, bool>> fixCriteria = null,
        string[] includeProperties = null, CancellationToken cancellationToken = default)
        where TResult : class
    {
        throw new NotImplementedException();
    }

    public virtual async Task<bool> CanDelete(IEnumerable<TKey> ids, CancellationToken cancellationToken)
    {
        var entities = await CurrentRepository.GetAsync(filter: e => ids.Contains(GetKey(e)),
            cancellationToken: cancellationToken);
        var errors = new Dictionary<TKey, (bool CanDelete, string Error)>();
        string currentErrorMessage;
        bool canDelete = true;
        foreach (var entity in entities)
        {
            canDelete = IsValidToDelete(entity, out currentErrorMessage);
            errors.Add(GetKey(entity), (canDelete, currentErrorMessage));
        }

        return true;
    }

    public virtual async Task<IEnumerable<TEntity>> Delete(IEnumerable<TKey> ids, CancellationToken cancellationToken)
    {
        var entities = await CurrentRepository.GetAsync(filter: e => ids.Contains(GetKey(e)),
            cancellationToken: cancellationToken);
        var enumerable = entities as TEntity[] ?? entities.ToArray();
        await PreDelete(enumerable, cancellationToken);
        foreach (var entity in enumerable)
        {
            entity.IsEnabled = false;
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await PostDelete(enumerable, cancellationToken);
        return enumerable;
    }

    #endregion

    #region Update Methods

    /// <summary>
    ///  Update Entity 
    /// </summary>
    /// <param name="id"></param>
    /// <param name="entity"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public virtual async Task<TEntity> Update(TKey id, TEntity entity,
        CancellationToken cancellationToken = default)
    {
        var includeProperties = GetIncludedProperties(entity, IgnoredProperties);
        await LoadEntityAsync(id, cancellationToken, includeProperties);
        //AutoMapper.Mapper.Map<TEntity, TEntity>(entity, this.CurrentEntity);
        if (!IsValidToUpdate(entity, out string errorMessage))
            throw new ApiException($"Failed to Update {CurrentEntity.ToString()}. {errorMessage}", errorNumber: 4001);
        await PreUpdate(CurrentEntity, entity, cancellationToken);
        entity.CopyObject<TEntity>(CurrentEntity, "IsEnabled");
        //var updatedEntity = await CurrentRepository.UpdateAsync(entity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken: cancellationToken);
        await PostUpdate(CurrentEntity, cancellationToken);
        return CurrentEntity;
    }

    /// <summary>
    /// Update entity after process patch json on entity object
    /// </summary>
    /// <param name="id">entity identifier</param>
    /// <param name="entity">updated object</param>
    /// <param name="cancellationToken">cancellation token</param>
    /// <returns></returns>
    /// <exception cref="ApiException"></exception>
    public virtual async Task<TEntity> UpdateChanges(TKey id, TEntity entity, CancellationToken cancellationToken)
    {
        var includeProperties = GetIncludedProperties(entity, IgnoredProperties);
        if(CurrentEntity == null || !GetKeyPredicate(id).Invoke(CurrentEntity))
            await LoadEntityAsync(id, cancellationToken, includeProperties);
        
        if (!IsValidToUpdate(CurrentEntity, out string errorMessage))
            throw new ApiException($"Failed to Update {CurrentEntity.ToString()}. {errorMessage}.", errorNumber: 4002);
        await PreUpdate(CurrentEntity, entity, cancellationToken);
        
        var updatedEntity = await CurrentRepository.UpdateAsync(CurrentEntity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken: cancellationToken);
        await PostUpdate(updatedEntity, cancellationToken);
        return updatedEntity;
    }

    /// <summary>
    /// Update Entity property 
    /// </summary>
    /// <param name="id"></param>
    /// <param name="entity"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public virtual async Task<TEntity> Update(TKey id, JsonPatchDocument<TEntity> entity,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (entity.Operations.Count > MaxPatchOperations)
        {
            throw new ApiException($"The JSON Patch document has more than {MaxPatchOperations} operations.", statusCode: HttpStatusCode.BadRequest,
                code: "PATCH_TOO_MANY_OPERATIONS", errorNumber: 4008);
        }

        // only the exact operation names run: add, replace and remove
        foreach (var operation in entity.Operations)
        {
            var name = operation.op;
            if (string.Equals(name, "add", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "replace", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "remove", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (string.Equals(name, "test", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "copy", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "move", StringComparison.OrdinalIgnoreCase))
            {
                throw new ApiException($"The JSON Patch operation '{name.ToLowerInvariant()}' is not supported.", statusCode: HttpStatusCode.BadRequest,
                    code: "PATCH_OPERATION_NOT_SUPPORTED", errorNumber: 4007);
            }

            throw new ApiException("The JSON Patch document contains an unknown operation.", statusCode: HttpStatusCode.BadRequest,
                code: "INVALID_PATCH_DOCUMENT", errorNumber: 4006);
        }

        EnsurePatchable(entity);
        var includeProperties = GetIncludedProperties(entity, IgnoredProperties);
        await LoadEntityAsync(id, cancellationToken, includeProperties);

        if (!IsValidToUpdate(CurrentEntity, out string errorMessage))
            throw new ApiException($"Failed to Update {CurrentEntity.ToString()}. {errorMessage}.", errorNumber: 4002);
        await PreUpdate(CurrentEntity, entity, cancellationToken);
        // a failed test or an unknown operation is reported and skipped: Core refuses both before the apply
        Action<JsonPatchError> onError = error =>
        {
            if (error.Operation.OperationType != OperationType.Test &&
                error.Operation.OperationType != OperationType.Invalid)
            {
                HandleJsonOperator(error.Operation, error.AffectedObject);
            }
        };
        entity.ApplyTo(CurrentEntity, new ObjectAdapter(entity.ContractResolver, onError), onError);
        EnsureExtraPropertiesWithinLimits(CurrentEntity);
        var updatedEntity = await CurrentRepository.UpdateAsync(CurrentEntity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken: cancellationToken);
        await PostUpdate(updatedEntity, cancellationToken);
        return updatedEntity;
    }


    /// <summary>
    /// Update if pass json object 
    /// </summary>
    /// <param name="id"></param>
    /// <param name="entity"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public virtual async Task<TEntity> Update(TKey id, JsonObject entity,
        CancellationToken cancellationToken = default)
    {
        var includeProeprties = GetIncludedProperties(entity, IgnoredProperties);
        await LoadEntityAsync(id, cancellationToken, includeProeprties);
        if (!IsValidToUpdate(CurrentEntity, out string errorMessage))
            throw new ApiException($"Failed to Update {CurrentEntity.ToString()}. {errorMessage}.", errorNumber: 4002);
        await PreUpdate(CurrentEntity, entity, cancellationToken);
        entity.Populate<TEntity>(CurrentEntity, IsProtectedProperty);
        var updatedEntity = await CurrentRepository.UpdateAsync(CurrentEntity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken: cancellationToken);
        await PostUpdate(updatedEntity, cancellationToken);
        return updatedEntity;
    }

    /// <summary>
    /// Validate if can update entity 
    /// </summary>
    /// <param name="entity"></param>
    /// <param name="validationErrorMessage"></param>
    /// <returns></returns>
    public virtual bool IsValidToUpdate(TEntity? entity, out string validationErrorMessage)
    {
        validationErrorMessage = string.Empty;
        return true;
    }

    public virtual Task PostUpdate(TEntity entity,
        CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }

    public virtual Task PreUpdate(TEntity current, TEntity entity,
        CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }

    /// <summary>
    /// Action can do before update entity
    /// </summary>
    /// <param name="current">current unchanged entity</param>
    /// <param name="entity">updated json entity</param>
    /// <param name="cancellationToken">cancellation token</param>
    /// <returns></returns>
    public virtual Task PreUpdate(TEntity current, JsonObject entity,
        CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="current"></param>
    /// <param name="entity"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public virtual Task PreUpdate(TEntity current, JsonPatchDocument<TEntity> entity,
        CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }

    #endregion

    /// <summary>
    /// Handle Json Patch Operation for a path that is not a property of the entity: the value goes to
    /// <see cref="IEntity.ExtraProperties"/> of the entity the operation was applied to (add and replace assign the value,
    /// remove deletes it). A related entity is never written.
    /// </summary>
    /// <param name="op"></param>
    /// <param name="targetObj"></param>
    public virtual void HandleJsonOperator(Operation op, object? targetObj)
    {
        if (targetObj is not IEntity entityObj)
        {
            return;
        }

        var propPaths = op.path.Split('/');
        if (propPaths.Length < 2)
        {
            return;
        }

        var propPath = propPaths[1];
        if (targetObj.GetType().GetProperties().Any(p => p.PropertyType.IsPublic && p.Name.Equals(propPath, StringComparison.OrdinalIgnoreCase)))
        {
            // JsonPatch reported an error on a real property (a type mismatch, say): nothing is stored
            return;
        }

        if (op.OperationType is OperationType.Add or OperationType.Replace)
        {
            EntityPropertyGuard.EnsureExtraPropertyAllowed(entityObj.ExtraProperties, propPath, op.value);
        }

        switch (op.OperationType)
        {
            case OperationType.Add:
            case OperationType.Replace:
                // RFC 6902: add replaces an existing member
                entityObj.ExtraProperties[propPath] = op.value;
                break;
            case OperationType.Remove:
                entityObj.ExtraProperties.Remove(propPath);
                break;
        }
    }

    #region Patch protection

    /// <summary>Whether a client may not change the property; override to protect more (a tenant column, for example).</summary>
    /// <param name="propertyName">Property name as sent by the client</param>
    protected virtual bool IsProtectedProperty(string propertyName) => EntityPropertyGuard.IsProtected(typeof(TEntity), propertyName);

    /// <summary>Rejects a JSON Patch document that touches a protected property or names too many extra-property keys.</summary>
    /// <param name="changes">The patch document</param>
    public virtual void EnsurePatchable(JsonPatchDocument<TEntity> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        foreach (var operation in changes.Operations)
        {
            var value = operation.value;
            EnsurePathPatchable(operation.path, value, changes.ContractResolver);
            EnsurePathPatchable(operation.from, null, changes.ContractResolver);
        }

        EnsureExtraPropertyKeysWithinLimits(changes);
    }

    // A document may name at most MaxExtraProperties distinct extra-property keys: refused before the entity is loaded, so a
    // client cannot make the server apply hundreds of operations first. The bag the document produces is still checked after
    // the apply (EnsureExtraPropertiesWithinLimits), which also sees the keys the entity already holds.
    private static void EnsureExtraPropertyKeysWithinLimits(JsonPatchDocument<TEntity> changes)
    {
        var keys = new Dictionary<string, object>();
        foreach (var operation in changes.Operations)
        {
            if (operation.OperationType is OperationType.Add or OperationType.Replace
                && ExtraPropertyKey(operation.path, changes.ContractResolver) is { } key)
            {
                keys[key] = string.Empty;
            }
        }

        EntityPropertyGuard.EnsureWithinLimits(keys);
    }

    // The bag key an add / replace writes: the first segment of a path that is not a property of the entity (as
    // HandleJsonOperator takes it), or the second segment of /extraProperties/{key}. Null when it writes a real property.
    private static string? ExtraPropertyKey(string? path, IContractResolver? resolver)
    {
        var segments = path?.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments is not { Length: > 0 })
        {
            return null;
        }

        var names = ResolvedNames(segments[0], resolver);
        if (names.Count == 0)
        {
            return segments[0];
        }

        return names.Contains(nameof(IEntity.ExtraProperties)) && segments.Length > 1 ? segments[1] : null;
    }

    // The CLR property names a client name binds to: by the guard's own rule and by the document's contract resolver, the way
    // JsonPatch binds it. A name is treated as protected when either one is.
    private static HashSet<string> ResolvedNames(string clientName, IContractResolver? resolver)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (EntityPropertyGuard.ResolveProperty(typeof(TEntity), clientName)?.Name is { } own)
        {
            names.Add(own);
        }

        if ((resolver?.ResolveContract(typeof(TEntity)) as JsonObjectContract)?.Properties.GetClosestMatchProperty(clientName)?.UnderlyingName is { } bound)
        {
            names.Add(bound);
        }

        return names;
    }

    /// <summary>
    /// Whether a client may not change a property the scope is defined on. Override to return false to allow it (the
    /// caller then owns the risk of moving an entity between scopes).
    /// </summary>
    /// <param name="propertyName">CLR property name</param>
    /// <param name="scopeMembers">Members of the entity the scope refers to, with the foreign keys of the navigations among them</param>
    protected virtual bool IsScopeDefiningProperty(string propertyName, IReadOnlySet<string> scopeMembers) =>
        scopeMembers.Contains(propertyName);

    /// <summary>Like <see cref="EnsurePatchable(JsonPatchDocument{TEntity})"/>, and also rejects a property the scope is defined on.</summary>
    /// <param name="changes">The patch document</param>
    /// <param name="scope">The scope the caller reads and writes within; null means none</param>
    public virtual void EnsurePatchable(JsonPatchDocument<TEntity> changes, Expression<Func<TEntity, bool>>? scope)
    {
        EnsurePatchable(changes);
        var members = ScopeMemberFinder.Find(scope, typeof(TEntity));
        if (members.Count == 0)
        {
            return;
        }

        foreach (var operation in changes.Operations)
        {
            EnsureNotScopeDefining(operation.path, members, changes.ContractResolver);
            EnsureNotScopeDefining(operation.from, members, changes.ContractResolver);
        }
    }

    private void EnsureNotScopeDefining(string? pathOrName, IReadOnlySet<string> members, IContractResolver? resolver = null)
    {
        var first = pathOrName?.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Replace("~1", "/").Replace("~0", "~");
        if (first == null)
        {
            return;
        }

        var names = ResolvedNames(first, resolver);
        if (names.Count == 0)
        {
            names.Add(first);
        }

        foreach (var name in names)
        {
            if (IsScopeDefiningProperty(name, members))
            {
                throw Protected(name);
            }
        }
    }

    /// <summary>Merges a partial JSON object into an entity; the properties this service protects are skipped.</summary>
    /// <param name="changes">The partial entity</param>
    /// <param name="entity">The entity to change</param>
    public virtual void ApplyJson(JsonObject changes, TEntity entity) => changes.Populate(entity, IsProtectedProperty);

    /// <summary>Checks the extra properties of an entity after a patch was applied: key count, key length and value size.</summary>
    /// <param name="entity">The patched entity</param>
    public virtual void EnsureExtraPropertiesWithinLimits(TEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        EntityPropertyGuard.EnsureWithinLimits(entity.ExtraProperties);
    }

    // JSON pointer: segments are separated by '/', "~1" is a '/' and "~0" a '~' inside a segment
    private void EnsurePathPatchable(string? path, object? value, IContractResolver? resolver = null)
    {
        var segments = path?.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Replace("~1", "/").Replace("~0", "~")).ToArray();
        if (segments is not { Length: > 0 })
        {
            return;
        }

        EnsureNamePatchable(segments[0], resolver);
        if (segments[0].Equals(nameof(IEntity.ExtraProperties), StringComparison.OrdinalIgnoreCase)
            || ResolvedNames(segments[0], resolver).Contains(nameof(IEntity.ExtraProperties)))
        {
            // the bag is changed key by key, with the limits; replacing it as a whole would bypass them
            if (segments.Length == 1)
            {
                throw Protected(segments[0]);
            }

            if (value != null)
            {
                EntityPropertyGuard.EnsureExtraPropertyAllowed(new Dictionary<string, object>(), segments[1], value);
            }
        }
    }

    // the protection rule runs on the CLR property the client name binds to, never on the client's spelling
    private void EnsureNamePatchable(string clientName, IContractResolver? resolver = null)
    {
        var names = ResolvedNames(clientName, resolver);
        if (names.Count == 0)
        {
            names.Add(clientName);
        }

        foreach (var name in names)
        {
            if (IsProtectedProperty(name))
            {
                throw Protected(name);
            }
        }
    }

    private static ApiException Protected(string name) =>
        new($"The property '{name}' cannot be changed this way.", errorNumber: 4004, statusCode: System.Net.HttpStatusCode.BadRequest, code: "PROTECTED_PROPERTY");

    #endregion

    protected virtual string[] GetIncludedProperties(TEntity fromClient, params string[]? ignoredProperties)
    {
        var properties = new List<string>();
        var entityType = typeof(TEntity);

        var entityProps = entityType.GetProperties().Where(prop =>
            prop.PropertyType.IsArray
            || (prop.PropertyType.IsGenericType &&
                prop.PropertyType.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            || (prop.PropertyType.IsGenericType &&
                prop.PropertyType.GetGenericTypeDefinition() == typeof(ICollection<>))
            || (prop.PropertyType != typeof(string) && prop.PropertyType.IsClass &&
                prop.PropertyType.IsSubclassOf(typeof(Entity)))
        );
        if (ignoredProperties == null)
            ignoredProperties = new string[] { };

        foreach (var prop in entityProps)
        {
            var propValue = prop.GetValue(fromClient);
            if (propValue != null && !ignoredProperties.Contains(prop.Name))
            {
                properties.Add(prop.Name.FirstCharToUpper());
            }
        }

        return properties.ToArray();
    }

    protected virtual string[] GetIncludedProperties(JsonObject fromClient, params string[] ignoredProperties)
    {
        var properties = GetJsonObjectProps(fromClient, "", GetProperties(typeof(TEntity)), ignoredProperties);
        return properties.ToArray();
    }

    protected virtual string[] GetIncludedProperties(JsonPatchDocument<TEntity> fromClient,
        params string[] ignoredProperties)
    {
        var props = typeof(TEntity).GetProperties();
        var entityProps = props.Where(p => IsReferenceProperty(p.PropertyType)).Select(p => p.Name).ToList();
        return fromClient.Operations.SelectMany(o => GetPropertyPath(o.path, entityProps, ignoredProperties)).Distinct()
            .ToArray();
    }

    protected virtual string[] GetPropertyPath(string path, IList<string> entityProps,
        params string[]? ignoredProperties)
    {
        var propPath = string.Empty;
        var paths = new List<string>();
        var props = path.Split('/');

        for (int i = 1; i < props.Length; i++)
        {
            var prop = props[i];
            prop = prop.First().ToString().ToUpper() + prop.Substring(1);
            if (ignoredProperties != null && !ignoredProperties.Contains(prop) && !int.TryParse(prop, out int dummy) && entityProps.Contains(prop))
            {
                propPath += prop;
                paths.Add(propPath);
                if (i + 1 < props.Length)
                {
                    propPath += ".";
                }
            }
        }

        return paths.ToArray();
    }

    protected virtual IList<PropertyInfo> GetProperties(PropertyInfo parentProp)
    {
        var props = parentProp.PropertyType.GetProperties();
        return props.Where(p => IsReferenceProperty(p.PropertyType)).ToList();
    }

    protected virtual IList<PropertyInfo> GetProperties(Type parentType)
    {
        var props = parentType.GetProperties();
        return props.Where(p => IsReferenceProperty(p.PropertyType)).ToList();
    }

    protected virtual List<string> GetJsonObjectProps(JsonObject? fromClient, string parentPath,
        IList<PropertyInfo> entityProps, string[]? ignoredProperties = null)
    {
        var properties = new List<string>();
        if (fromClient == null) return properties;
        // should filter by entity type too
        var jObjProps = fromClient.ToList();
        KeyValuePair<string, JsonNode> jObjProp;
        string jPropName;
        string path;
        PropertyInfo? objPropInfo;
        foreach (var t in jObjProps)
        {
            jObjProp = t;
            jPropName = jObjProp.Key.First().ToString().ToUpper() + jObjProp.Key.Substring(1);
            path = string.IsNullOrEmpty(parentPath) ? jPropName : $"{parentPath}.{jPropName}";
            objPropInfo =
                entityProps.FirstOrDefault(p => p.Name.Equals(jPropName, StringComparison.OrdinalIgnoreCase));
            if (
                (jObjProp.Value is JsonObject || jObjProp.Value is JsonArray)
                && objPropInfo != null
                && ignoredProperties != null &&!ignoredProperties.Contains(jPropName))
            {
                if (jObjProp.Value is JsonObject)
                {
                    properties.Add(path);

                    properties.AddRange(GetJsonObjectProps(jObjProp.Value as JsonObject, path, GetProperties(objPropInfo),
                        ignoredProperties));
                }
                else if (jObjProp.Value is JsonArray)
                {
                    properties.Add(path);
                    var jArray = jObjProp.Value as JsonArray;

                    if (jArray != null)
                        foreach (var jToken in jArray)
                        {
                            if (jToken is JsonObject token)
                            {
                                properties.AddRange(
                                    GetJsonObjectProps(
                                        token, path,
                                        objPropInfo.PropertyType.IsConstructedGenericType
                                            ? GetProperties(objPropInfo.PropertyType.GenericTypeArguments.First())
                                            : new List<PropertyInfo>(),
                                        ignoredProperties)
                                );
                            }

                            //TODO handle case array in array
                        }
                }
            }
        }

        return properties;
    }

    protected virtual bool IsReferenceProperty(Type prop)
    {
        var ns = this.GetType().Namespace;
        if (ns == null) return false;
        var currentNamespace = ns.Split('.').First();
        if (prop.IsConstructedGenericType &&
            prop.GenericTypeArguments.Any(g => g.Namespace.StartsWith(currentNamespace)))
        {
            return true;
        }

        if (prop.Namespace == null || !prop.IsClass || (!prop.Namespace.StartsWith(currentNamespace))) return false;
        return true;
    }

    protected virtual bool IsPrimitive(Type type)
    {
        return type == typeof(string)
               || type == typeof(DateTime)
               || type == typeof(DateTime?)
               || type.IsPrimitive
               || (Nullable.GetUnderlyingType(type) != null && Nullable.GetUnderlyingType(type).IsPrimitive);
    }
}