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

    private sealed class JsonController(PatchService service, IValidationService<PatchEntity, Request> validator)
        : EntityControllerBase<PatchEntity, int, PatchEntity, Request, PatchEntity>(NullLogger.Instance, service, null, validator)
    {
        public Task<IActionResult> Patch(JsonObject changes) => PatchEntityByJson(1, changes);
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
}
