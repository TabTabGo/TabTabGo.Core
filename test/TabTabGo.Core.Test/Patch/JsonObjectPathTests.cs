using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using TabTabGo.Core.Api.Controllers;
using TabTabGo.Core.Extensions;
using TabTabGo.Core.Models;
using TabTabGo.Core.Services;

namespace TabTabGo.Core.Test.Patch;

// V8-T7: the JSON-object update path ignores protected properties
public class JsonObjectPathTests
{
    public sealed class Request;

    private sealed class JsonController(IBaseService<PatchEntity, int> service, IValidationService<PatchEntity, Request> validator)
        : EntityControllerBase<PatchEntity, int, PatchEntity, Request, PatchEntity>(NullLogger.Instance, service, null, validator)
    {
        public Task<IActionResult> Patch(JsonObject changes) => PatchEntityByJson(1, changes);

        public Task<IActionResult> PatchDocument(Microsoft.AspNetCore.JsonPatch.JsonPatchDocument<PatchEntity> changes) => PatchEntity(1, changes);
    }

    // a service that does not derive from BaseService: it gets the default rule of the default interface method
    private sealed class PlainService(PatchStore store) : IBaseService<PatchEntity, int>
    {
        public Task<IEnumerable<PatchEntity>> GetList(System.Linq.Expressions.Expression<Func<PatchEntity?, bool>> query, string[]? includeProperties = null, TabTabGo.Core.Enums.QueryFlags? flags = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TabTabGo.Core.Models.PageList<PatchEntity>> GetPageList(System.Linq.Expressions.Expression<Func<PatchEntity?, bool>> query, Func<IQueryable<PatchEntity>, IOrderedQueryable<PatchEntity>>? orderBy = null, int page = 0, int pageSize = 25, string[]? includeProperties = null, TabTabGo.Core.Enums.QueryFlags? flags = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TabTabGo.Core.Models.PageList<PatchEntity>> GetPageList(object oDataQueryOptions, System.Linq.Expressions.Expression<Func<PatchEntity, bool>>? fixCriteria = null, string[]? includeProperties = null, TabTabGo.Core.Enums.QueryFlags? flags = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PatchEntity?> GetByKey(int id, DateTimeOffset? lastUpdatedDate = null, string[]? includeProperties = null, System.Linq.Expressions.Expression<Func<PatchEntity, bool>>? fixCriteria = null, CancellationToken cancellationToken = default) => Task.FromResult<PatchEntity?>(store.Entity);
        public Task<TabTabGo.Core.Models.PageList<object>> GetViewModels(object oDataQueryOptions, System.Linq.Expressions.Expression<Func<PatchEntity, bool>>? fixCriteria = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TabTabGo.Core.Models.PageList<TResult>> GetViewModels<TResult>(object oDataQueryOptions, Func<PatchEntity, TResult> mapper, System.Linq.Expressions.Expression<Func<PatchEntity, bool>>? fixCriteria = null, string[]? includeProperties = null, CancellationToken cancellationToken = default) where TResult : class => throw new NotSupportedException();
        public Task<TResult?> GetViewModelByKey<TResult>(int id, Func<PatchEntity, TResult> mapper, DateTimeOffset? lastUpdatedDate = null, string[]? includeProperties = null, System.Linq.Expressions.Expression<Func<PatchEntity, bool>>? fixCriteria = null, CancellationToken cancellationToken = default) where TResult : class => throw new NotSupportedException();
        public Task<bool> Exists(int id, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<Stream> ExportFile<TResult>(TabTabGo.Core.ViewModels.ExportConfiguration config, object oDataQueryOptions, System.Linq.Expressions.Expression<Func<PatchEntity, bool>>? fixCriteria = null, string[]? includeProperties = null, CancellationToken cancellationToken = default) where TResult : class => throw new NotSupportedException();
        public System.Linq.Expressions.Expression<Func<PatchEntity, bool>> GetKeyPredicate(int id) => e => e.Id == id;
        public int GetKey(PatchEntity entity) => entity.Id;
        public Task<PatchEntity> Update(int id, PatchEntity entity, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PatchEntity> UpdateChanges(int id, PatchEntity entity, CancellationToken cancellationToken)
        {
            store.Saves++;
            return Task.FromResult(entity);
        }

        public Task<PatchEntity> Update(int id, Microsoft.AspNetCore.JsonPatch.JsonPatchDocument<PatchEntity> entity, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PatchEntity> Update(int id, JsonObject entity, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void HandleJsonOperator(Microsoft.AspNetCore.JsonPatch.Operations.Operation operation, object affectedObject) { }
        public Task<PatchEntity> Create(PatchEntity? entity, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PatchEntity> Delete(int id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> CanDelete(int id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> CanDelete(IEnumerable<int> ids, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IEnumerable<PatchEntity>> Delete(IEnumerable<int> ids, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private static IValidationService<PatchEntity, Request> AlwaysValid() =>
        Fake.Create<IValidationService<PatchEntity, Request>>((_, _) => (true, Task.FromResult(new ValidationResult { IsValid = true })));

    private static (PatchService Service, PatchEntity Entity, PatchParent Parent) Setup()
    {
        var parent = new PatchParent { Id = 2, Name = "parent" };
        var entity = new PatchEntity
        {
            Id = 1, Name = "Name", CreatedBy = "creator", UpdatedBy = "updater", IsEnabled = true, Parent = parent,
            CreatedDate = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero), HiddenNotMapped = "kept",
        };
        return (PatchService.Create(entity), entity, parent);
    }

    private static JsonObject Body() => new()
    {
        ["Id"] = 5,
        ["CreatedBy"] = "someone",
        ["UpdatedBy"] = "someone",
        ["CreatedDate"] = "2030-01-01T00:00:00+00:00",
        ["IsEnabled"] = false,
        ["Parent"] = new JsonObject { ["Id"] = 9, ["Name"] = "other" },
        ["HiddenNotMapped"] = "changed",
        ["Name"] = "renamed",
    };

    private static void AssertProtectedUnchanged(PatchEntity entity, PatchParent parent)
    {
        Assert.Equal(1, entity.Id);
        Assert.Equal("creator", entity.CreatedBy);
        Assert.Equal("updater", entity.UpdatedBy);
        Assert.Equal(new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero), entity.CreatedDate);
        Assert.True(entity.IsEnabled);
        Assert.Same(parent, entity.Parent);
        Assert.Equal(2, parent.Id);
        Assert.Equal("kept", entity.HiddenNotMapped);
    }

    [Fact]
    public async Task Update_JsonObject_ProtectedProperties_AreIgnored_AndTheRestUpdates()
    {
        var (service, entity, parent) = Setup();

        await service.Update(1, Body());

        AssertProtectedUnchanged(entity, parent);
        Assert.Equal("renamed", entity.Name);
        Assert.Equal(1, service.Store.Saves);
    }

    [Fact]
    public async Task PatchEntityByJson_ProtectedProperties_AreIgnored_AndTheRestUpdates()
    {
        var (service, entity, parent) = Setup();

        var result = await new JsonController(service, AlwaysValid()).Patch(Body());

        Assert.IsType<OkObjectResult>(result);
        AssertProtectedUnchanged(entity, parent);
        Assert.Equal("renamed", entity.Name);
        Assert.Equal(1, service.Store.Saves);
    }

    // the two-argument overload is unchanged: it copies every writable property
    [Fact]
    public void Populate_WithoutAProtectionRule_StillCopiesEverything()
    {
        var entity = new PatchEntity { Id = 1, IsEnabled = true };

        Body().Populate(entity);

        Assert.Equal(5, entity.Id);
        Assert.False(entity.IsEnabled);
        Assert.Equal("someone", entity.CreatedBy);
    }

    [Fact]
    public void Populate_WithARule_SkipsWhatTheRuleProtects_AndNothingElse()
    {
        var entity = new PatchEntity { Id = 1, Name = "keep" };

        Body().Populate(entity, name => name == nameof(PatchEntity.Name));

        Assert.Equal("keep", entity.Name);
        Assert.Equal(5, entity.Id);
        Assert.False(entity.IsEnabled);
    }

    private static JsonObject OwnBody() => new() { ["Description"] = "changed", ["Name"] = "renamed" };

    // V8-T8: a service's own IsProtectedProperty is honoured on every path
    [Fact]
    public async Task Update_JsonObject_HonoursAServicesOwnProtectedProperty()
    {
        var (service, entity, _) = Setup();
        entity.Description = "orig";
        service.ExtraProtected.Add(nameof(PatchEntity.Description));

        await service.Update(1, OwnBody());

        Assert.Equal("orig", entity.Description);
        Assert.Equal("renamed", entity.Name);
    }

    [Fact]
    public async Task PatchEntityByJson_HonoursAServicesOwnProtectedProperty()
    {
        var (service, entity, _) = Setup();
        entity.Description = "orig";
        service.ExtraProtected.Add(nameof(PatchEntity.Description));

        var result = await new JsonController(service, AlwaysValid()).Patch(OwnBody());

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal("orig", entity.Description);
        Assert.Equal("renamed", entity.Name);
    }

    [Fact]
    public async Task PatchEntity_RefusesAServicesOwnProtectedProperty_InTheV8BodyShape()
    {
        var (service, entity, _) = Setup();
        service.ExtraProtected.Add(nameof(PatchEntity.Description));
        var patch = new Microsoft.AspNetCore.JsonPatch.JsonPatchDocument<PatchEntity>();
        patch.Replace(e => e.Description, "changed");

        var result = await new JsonController(service, AlwaysValid()).PatchDocument(patch);

        var response = Assert.IsAssignableFrom<ObjectResult>(result);
        Assert.Equal(400, response.StatusCode);
        using var body = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(response.Value));
        Assert.Equal("PROTECTED_PROPERTY", body.RootElement.GetProperty("Code").GetString());
        Assert.Equal(new[] { "Code", "Message" }, body.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n));
        Assert.Null(entity.Description);
    }

    [Fact]
    public async Task PatchEntityByJson_ForAServiceNotDerivedFromBaseService_GetsTheDefaultRule()
    {
        var store = new PatchStore { Entity = new PatchEntity { Id = 1, IsEnabled = true, CreatedBy = "creator" } };

        var result = await new JsonController(new PlainService(store), AlwaysValid()).Patch(Body());

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal(1, store.Entity.Id);
        Assert.True(store.Entity.IsEnabled);
        Assert.Equal("creator", store.Entity.CreatedBy);
        Assert.Equal("renamed", store.Entity.Name);
    }
}
