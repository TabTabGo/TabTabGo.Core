using System.Linq.Expressions;
using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using IUnitOfWork = TabTabGo.Core.Data.IUnitOfWork;
using PatchRepository = TabTabGo.Core.Data.IGenericRepository<TabTabGo.Core.Test.Patch.PatchEntity, int>;
using TabTabGo.Core.Entities;
using TabTabGo.Core.Services;

namespace TabTabGo.Core.Test.Patch;

/// <summary>Related entity of <see cref="PatchEntity"/>.</summary>
public class PatchParent : Entity
{
    public int Id { get; set; }

    public string Name { get; set; } = "";
}

/// <summary>Entity the patch tests address.</summary>
public class PatchEntity : Entity
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public string? Description { get; set; }

    public string Tenant { get; set; } = "A";

    public int? ParentId { get; set; }

    public PatchParent? Parent { get; set; }

    public List<PatchParent> Others { get; set; } = new();

    [System.Text.Json.Serialization.JsonIgnore]
    public string HiddenStj { get; set; } = "";

    [Newtonsoft.Json.JsonIgnore]
    public string HiddenNewtonsoft { get; set; } = "";

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public string HiddenNotMapped { get; set; } = "";

    [System.Text.Json.Serialization.JsonPropertyName("alias_stj")]
    public string AliasStj { get; set; } = "";

    [Newtonsoft.Json.JsonProperty("alias_newtonsoft")]
    public string AliasNewtonsoft { get; set; } = "";
}

/// <summary>A proxy that answers every call with a default, unless the handler answers it.</summary>
public class Fake : DispatchProxy
{
    private Func<MethodInfo, object?[], (bool Handled, object? Result)> _handler = (_, _) => (false, null);

    public static T Create<T>(Func<MethodInfo, object?[], (bool Handled, object? Result)> handler) where T : class
    {
        var proxy = DispatchProxy.Create<T, Fake>();
        ((Fake)(object)proxy)._handler = handler;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var (handled, result) = _handler(targetMethod!, args ?? Array.Empty<object?>());
        if (handled)
        {
            return result;
        }

        var type = targetMethod!.ReturnType;
        if (type == typeof(void))
        {
            return null;
        }

        if (type == typeof(Task))
        {
            return Task.CompletedTask;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>))
        {
            var inner = type.GetGenericArguments()[0];
            var value = inner.IsValueType ? Activator.CreateInstance(inner) : null;
            return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(inner).Invoke(null, new[] { value });
        }

        return type.IsValueType ? Activator.CreateInstance(type) : null;
    }
}

/// <summary>What the fakes saw.</summary>
public sealed class PatchStore
{
    public PatchEntity Entity { get; set; } = new();

    public int Loads { get; set; }

    public int Saves { get; set; }
}

/// <summary>A service over fakes: the entity it loads, the loads and the saves are counted.</summary>
public class PatchService : BaseService<PatchEntity, int>
{
    protected PatchService(IUnitOfWork unitOfWork, PatchRepository repository, PatchStore store)
        : base(unitOfWork, repository, NullLogger<BaseService<PatchEntity, int>>.Instance)
    {
        Store = store;
    }

    public PatchStore Store { get; }

    /// <summary>Property names this service protects on top of the default rule (a tenant column, for example).</summary>
    public HashSet<string> ExtraProtected { get; } = new();

    protected override bool IsProtectedProperty(string propertyName) =>
        ExtraProtected.Contains(propertyName) || base.IsProtectedProperty(propertyName);

    public static PatchService Create(PatchEntity? entity = null)
    {
        var store = new PatchStore { Entity = entity ?? new PatchEntity { Id = 1, Name = "Name" } };
        var repository = Fake.Create<PatchRepository>((method, args) =>
        {
            if (method.Name == "GetByKeyAsync" || (method.Name == "FirstOrDefaultAsync" && !method.IsGenericMethod))
            {
                store.Loads++;
                return (true, Task.FromResult<PatchEntity?>(store.Entity));
            }

            if (method.Name == "UpdateAsync" && args.Length == 2 && args[0] is PatchEntity updated)
            {
                return (true, Task.FromResult<PatchEntity?>(updated));
            }

            return (false, null);
        });
        var unitOfWork = Fake.Create<IUnitOfWork>((method, _) =>
        {
            if (method.Name == "Repository")
            {
                return (true, repository);
            }

            if (method.Name == "SaveChangesAsync")
            {
                store.Saves++;
                return (true, Task.FromResult(1));
            }

            return (false, null);
        });
        return new PatchService(unitOfWork, repository, store);
    }

    public override Expression<Func<PatchEntity, bool>> GetKeyPredicate(int id) => e => e.Id == id;

    public override int GetKey(PatchEntity entity) => entity.Id;

    // the fake repository has no queryable to ask
    public override Task<bool> Exists(int id, CancellationToken cancellationToken = default) => Task.FromResult(true);
}
