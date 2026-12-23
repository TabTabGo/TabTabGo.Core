using System.Net;
using Microsoft.AspNetCore.JsonPatch;
using Microsoft.AspNetCore.JsonPatch.Operations;
using TabTabGo.Core.TestKit;

namespace TabTabGo.Core.Services.Tests;

/// <summary>
/// <c>BaseService.Update(id, JsonPatchDocument)</c> applies every operation in order, whichever JsonPatch version the host
/// resolves, and refuses a document that names more than 100 extra-property keys before the entity is loaded (spec rev 9, §0.4.4).
/// </summary>
public class JsonPatchServiceTests : ServiceTestBase
{
    private static JsonPatchDocument<Product> Document(params (string Op, string Path, object? Value)[] operations)
    {
        var patch = new JsonPatchDocument<Product>();
        foreach (var (op, path, value) in operations)
        {
            patch.Operations.Add(new Operation<Product>(op, path, null, value));
        }

        return patch;
    }

    private static JsonPatchDocument<Product> Keys(int count, string prefix = "k") =>
        Document(Enumerable.Range(0, count).Select(i => ("add", "/" + prefix + i, (object?)i)).ToArray());

    private async Task<IDictionary<string, object?>> Bag(int id)
    {
        await using var fresh = Db.CreateContext();
        return (await fresh.Products.FindAsync(new object[] { id }, Ct))!.ExtraProperties;
    }

    // T-1
    [Fact]
    public async Task Update_JsonPatch_FiveUnknownPaths_StoresAllFive()
    {
        await Service.Update(6, Keys(5), Ct);

        var bag = await Bag(6);
        Assert.Equal(5, bag.Count);
        Assert.Equal("3", bag["k3"]?.ToString());
    }

    // T-2
    [Fact]
    public async Task Update_JsonPatch_TooManyUnknownPaths_IsRefused_AndNothingIsPersisted()
    {
        var ex = await Assert.ThrowsAsync<TabTabGo.Core.Exceptions.ApiException>(() => Service.Update(6, Keys(101), Ct));

        Assert.Equal("EXTRA_PROPERTIES_LIMIT", ex.ErrorCode);
        Assert.Equal(5001, ex.ErrorNumber);
        Assert.Empty(await Bag(6));
    }

    // T-3: an id that does not exist would be a 404 if the entity were loaded first
    [Fact]
    public async Task Update_JsonPatch_ThreeHundredUnknownPaths_IsRefusedBeforeLoad()
    {
        var ex = await Assert.ThrowsAsync<TabTabGo.Core.Exceptions.ApiException>(() => Service.Update(999, Keys(300), Ct));

        Assert.Equal("EXTRA_PROPERTIES_LIMIT", ex.ErrorCode);
        Assert.Equal(HttpStatusCode.BadRequest, ex.HttpStatusCode);
    }

    // T-4
    [Fact]
    public async Task Update_JsonPatch_UnknownPathsOnTopOfAnExistingBag_AreCappedByTheRealBag()
    {
        await SeedBag(6, 98);
        await SeedBag(7, 98);

        await Service.Update(6, Keys(2, "fit"), Ct);
        var ex = await Assert.ThrowsAsync<TabTabGo.Core.Exceptions.ApiException>(() => Service.Update(7, Keys(3, "over"), Ct));

        Assert.Equal(100, (await Bag(6)).Count);
        Assert.Equal("EXTRA_PROPERTIES_LIMIT", ex.ErrorCode);
        Assert.Equal(98, (await Bag(7)).Count);
    }

    // T-5
    [Fact]
    public async Task Update_JsonPatch_MixedKnownAndUnknownOperations_AreAppliedInDocumentOrder()
    {
        await Service.Update(6, Document(("replace", "/name", "a"), ("add", "/k0", 0), ("replace", "/name", "b"), ("add", "/k1", 1)), Ct);

        await using var fresh = Db.CreateContext();
        var stored = (await fresh.Products.FindAsync(new object[] { 6 }, Ct))!;
        Assert.Equal("b", stored.Name);
        Assert.Equal(new[] { "k0", "k1" }, stored.ExtraProperties.Keys.OrderBy(k => k));
    }

    // T-6
    [Fact]
    public async Task Update_JsonPatch_AddThenRemoveSameUnknownKey_LeavesNoKey()
    {
        await Service.Update(6, Document(("add", "/k0", 1), ("remove", "/k0", null)), Ct);

        Assert.Empty(await Bag(6));
    }

    [Fact]
    public async Task Update_JsonPatch_RemoveThenAdd_LeavesTheKey()
    {
        await Service.Update(6, Document(("remove", "/k0", null), ("add", "/k0", 1)), Ct);

        Assert.Equal("1", (await Bag(6))["k0"]?.ToString());
    }

    [Fact]
    public async Task Update_JsonPatch_ReplaceUnknownPath_SetsTheKey()
    {
        await Service.Update(6, Document(("replace", "/k0", 7)), Ct);

        Assert.Equal("7", (await Bag(6))["k0"]?.ToString());
    }

    [Fact]
    public async Task Update_JsonPatch_RemoveAbsentUnknownKey_DoesNotFail()
    {
        await Service.Update(6, Document(("remove", "/nothing", null)), Ct);

        Assert.Empty(await Bag(6));
    }

    // T-8
    [Fact]
    public async Task Update_JsonPatch_FailedTestOperation_Is409_NothingPersisted()
    {
        var ex = await Assert.ThrowsAsync<TabTabGo.Core.Exceptions.ApiException>(() => Service.Update(6,
            Document(("replace", "/description", "before"), ("test", "/name", "not the name"), ("add", "/k0", 0)), Ct));

        Assert.Equal(HttpStatusCode.Conflict, ex.HttpStatusCode);
        Assert.Equal("PATCH_TEST_FAILED", ex.ErrorCode);
        Assert.Equal(4005, ex.ErrorNumber);
        Assert.Contains("/name", ex.Message);
        await using var fresh = Db.CreateContext();
        var stored = (await fresh.Products.FindAsync(new object[] { 6 }, Ct))!;
        Assert.NotEqual("before", stored.Description);
        Assert.Empty(stored.ExtraProperties);
    }

    // T-10
    [Fact]
    public async Task Update_JsonPatch_UnknownOperationName_Is400_NothingPersisted()
    {
        var ex = await Assert.ThrowsAsync<TabTabGo.Core.Exceptions.ApiException>(() => Service.Update(6,
            Document(("add", "/k0", 0), ("bogus", "/k1", 1), ("add", "/k2", 2)), Ct));

        Assert.Equal(HttpStatusCode.BadRequest, ex.HttpStatusCode);
        Assert.Equal("INVALID_PATCH_DOCUMENT", ex.ErrorCode);
        Assert.Equal(4006, ex.ErrorNumber);
        Assert.Empty(await Bag(6));
    }

    // T-15: an id that does not exist would be a 404 if the entity were loaded first
    [Fact]
    public async Task Update_JsonPatch_Copy_IsRefusedBeforeLoad()
    {
        var ex = await Assert.ThrowsAsync<TabTabGo.Core.Exceptions.ApiException>(() => Service.Update(999,
            Document(("add", "/k0", 0), ("copy", "/description", null)), Ct));

        Assert.Equal(HttpStatusCode.BadRequest, ex.HttpStatusCode);
        Assert.Equal("PATCH_OPERATION_NOT_SUPPORTED", ex.ErrorCode);
        Assert.Equal(4007, ex.ErrorNumber);
    }

    // T-16
    [Fact]
    public async Task Update_JsonPatch_PassingTest_AppliesTheRest()
    {
        string name;
        await using (var before = Db.CreateContext())
        {
            name = (await before.Products.FindAsync(new object[] { 6 }, Ct))!.Name;
        }

        await Service.Update(6, Document(("test", "/name", name), ("replace", "/name", "renamed")), Ct);

        await using var fresh = Db.CreateContext();
        Assert.Equal("renamed", (await fresh.Products.FindAsync(new object[] { 6 }, Ct))!.Name);
    }

    private async Task SeedBag(int id, int count)
    {
        await using var context = Db.CreateContext();
        var product = (await context.Products.FindAsync(new object[] { id }, Ct))!;
        for (var i = 0; i < count; i++)
        {
            product.ExtraProperties["old" + i] = i;
        }

        await context.SaveChangesAsync(Ct);
    }
}
