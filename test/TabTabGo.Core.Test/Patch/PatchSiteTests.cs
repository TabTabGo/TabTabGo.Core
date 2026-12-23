using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.JsonPatch;
using Microsoft.AspNetCore.JsonPatch.Operations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using TabTabGo.Core.Api.Controllers;
using TabTabGo.Core.Exceptions;

namespace TabTabGo.Core.Test.Patch;

public class PatchSiteTests
{
    private sealed class Request;

    private sealed class PatchController(PatchService service)
        : EntityControllerBase<PatchEntity, int, PatchEntity, Request, PatchEntity>(NullLogger.Instance, service, null, null)
    {
        public Task<IActionResult> Patch(JsonPatchDocument<PatchEntity> changes) => PatchEntity(1, changes);
    }

    private static JsonPatchDocument<PatchEntity> Doc(params (string? Op, string Path, object? Value)[] operations)
    {
        var patch = new JsonPatchDocument<PatchEntity>();
        foreach (var (op, path, value) in operations)
        {
            patch.Operations.Add(new Operation<PatchEntity> { op = op!, path = path, value = value });
        }

        return patch;
    }

    private static JsonPatchDocument<PatchEntity> Many(int count) =>
        Doc(Enumerable.Range(0, count).Select(i => ((string?)"replace", "/name", (object?)("n" + i))).ToArray());

    private static IEnumerable<(string Name, JsonPatchDocument<PatchEntity> Patch, string Code, int Number)> Refusals()
    {
        yield return ("test", Doc(("test", "/name", "x")), "PATCH_OPERATION_NOT_SUPPORTED", 4007);
        yield return ("copy", Doc(("add", "/k0", 1), ("copy", "/name", null)), "PATCH_OPERATION_NOT_SUPPORTED", 4007);
        yield return ("move", Doc(("move", "/name", null)), "PATCH_OPERATION_NOT_SUPPORTED", 4007);
        foreach (var op in new[] { "7", "-1", "0", "test, replace", " add", "", null, "bogus" })
        {
            yield return ("op " + (op ?? "null"), Doc(("add", "/k0", 1), (op, "/k1", 1)), "INVALID_PATCH_DOCUMENT", 4006);
        }

        var missing = Doc(("add", "/k0", 1));
        missing.Operations.Add(new Operation<PatchEntity> { path = "/k1", value = 1 });
        yield return ("missing op", missing, "INVALID_PATCH_DOCUMENT", 4006);
        yield return ("1001", Many(1001), "PATCH_TOO_MANY_OPERATIONS", 4008);
        yield return ("protected", Doc(("add", "/k0", 1), ("replace", "/isEnabled", false)), "PROTECTED_PROPERTY", 4004);
        yield return ("whole bag", Doc(("replace", "/extraProperties", null)), "PROTECTED_PROPERTY", 4004);
        yield return ("101 keys", Doc(Enumerable.Range(0, 101).Select(i => ((string?)"add", "/k" + i, (object?)i)).ToArray()), "EXTRA_PROPERTIES_LIMIT", 5001);
    }

    public static IEnumerable<object[]> RefusalNames() => Refusals().Select(r => new object[] { r.Name });

    // V8-T3: the controller refuses before it reads anything, in the v8 body shape
    [Theory]
    [MemberData(nameof(RefusalNames))]
    public async Task Controller_Patch_IsRefusedBeforeTheEntityIsLoaded(string name)
    {
        var (_, patch, code, number) = Refusals().Single(r => r.Name == name);
        var service = PatchService.Create();
        var controller = new PatchController(service);

        var result = await controller.Patch(patch);

        var response = Assert.IsAssignableFrom<ObjectResult>(result);
        Assert.Equal(400, response.StatusCode);
        using var body = JsonDocument.Parse(JsonSerializer.Serialize(response.Value));
        Assert.Equal(code, body.RootElement.GetProperty("Code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(body.RootElement.GetProperty("Message").GetString()));
        Assert.Equal(new[] { "Code", "Message" }, body.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n));
        Assert.Equal(0, service.Store.Loads);
        Assert.Equal(0, service.Store.Saves);
        _ = number;
    }

    [Fact]
    public async Task Controller_Patch_AddReplaceRemove_StillApply()
    {
        var service = PatchService.Create();
        var controller = new PatchController(service);

        var result = await controller.Patch(Doc(("replace", "/name", "renamed"), ("ADD", "/color", "red"), ("remove", "/description", null), ("add", "/color", "blue")));

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal("renamed", service.Store.Entity.Name);
        Assert.Equal("blue", service.Store.Entity.ExtraProperties["color"]);
        Assert.Equal(1, service.Store.Saves);
        Assert.Equal(1, service.Store.Loads);
    }

    [Fact]
    public async Task Controller_Patch_ThousandReplaces_AreAccepted()
    {
        var service = PatchService.Create();

        var result = await new PatchController(service).Patch(Many(1000));

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal("n999", service.Store.Entity.Name);
    }

    [Fact]
    public async Task Controller_Patch_ABagThatGrowsPastTheLimit_IsRefusedAfterTheApply_AndNotSaved()
    {
        var entity = new PatchEntity { Id = 1 };
        for (var i = 0; i < 98; i++)
        {
            entity.ExtraProperties["old" + i] = i;
        }

        var service = PatchService.Create(entity);

        var result = await new PatchController(service).Patch(Doc(("add", "/a", 1), ("add", "/b", 2), ("add", "/c", 3)));

        Assert.Equal(400, Assert.IsAssignableFrom<ObjectResult>(result).StatusCode);
        Assert.Equal(0, service.Store.Saves);
    }

    // V8-T4: BaseService.Update(id, patch)
    [Theory]
    [MemberData(nameof(RefusalNames))]
    public async Task Update_JsonPatch_IsRefusedBeforeTheEntityIsLoaded(string name)
    {
        var (_, patch, code, number) = Refusals().Single(r => r.Name == name);
        var service = PatchService.Create();

        var ex = await Assert.ThrowsAsync<ApiException>(() => service.Update(1, patch));

        Assert.Equal(code, ex.ErrorCode);
        Assert.Equal(number, ex.ErrorNumber);
        Assert.Equal(HttpStatusCode.BadRequest, ex.HttpStatusCode);
        Assert.Equal(0, service.Store.Loads);
        Assert.Equal(0, service.Store.Saves);
    }

    [Fact]
    public async Task Update_JsonPatch_UnknownPaths_AreStoredAndSaved()
    {
        var service = PatchService.Create();

        await service.Update(1, Doc(Enumerable.Range(0, 5).Select(i => ((string?)"add", "/k" + i, (object?)i)).ToArray()));

        Assert.Equal(5, service.Store.Entity.ExtraProperties.Count);
        Assert.Equal(1, service.Store.Saves);
    }

    [Fact]
    public async Task Update_JsonPatch_ABagThatGrowsPastTheLimit_IsRefusedAfterTheApply_AndNotSaved()
    {
        var entity = new PatchEntity { Id = 1 };
        for (var i = 0; i < 98; i++)
        {
            entity.ExtraProperties["old" + i] = i;
        }

        var service = PatchService.Create(entity);

        var ex = await Assert.ThrowsAsync<ApiException>(() => service.Update(1, Doc(("add", "/a", 1), ("add", "/b", 2), ("add", "/c", 3))));

        Assert.Equal("EXTRA_PROPERTIES_LIMIT", ex.ErrorCode);
        Assert.Equal(0, service.Store.Saves);
    }

    // V8-T6: MapEntityRoutes cannot start on 8.x (known issue), so its PATCH route is read as text
    [Fact]
    public void MinimalApi_PatchRoute_RunsTheChecksInOrder()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "TabTabGo.Core.sln")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        var text = File.ReadAllText(Path.Combine(root!.FullName, "src", "core", "TabTabGo.Core.Api", "Controllers", "MinimalBaseApi.cs"));
        var start = text.IndexOf("app.MapPatch(", StringComparison.Ordinal);
        var end = text.IndexOf("#endregion", start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        var route = text[start..end];

        var steps = new[] { "MaxPatchOperations", "PATCH_OPERATION_NOT_SUPPORTED", "EnsurePatchable(", ".GetByKey(", "EnsureExtraPropertiesWithinLimits(", "UpdateChanges(" };
        var positions = steps.Select(s => route.IndexOf(s, StringComparison.Ordinal)).ToArray();
        Assert.All(positions, p => Assert.True(p >= 0));
        Assert.Equal(positions.OrderBy(p => p), positions);
    }
}
