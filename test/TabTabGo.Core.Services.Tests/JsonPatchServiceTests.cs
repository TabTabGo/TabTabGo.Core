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

    private async Task<TabTabGo.Core.Exceptions.ApiException> Refused(JsonPatchDocument<Product> patch, int id = 999) =>
        await Assert.ThrowsAsync<TabTabGo.Core.Exceptions.ApiException>(() => Service.Update(id, patch, Ct));

    // T-8: a test is refused whatever it compares, with the same answer; an id that does not exist would be a 404 if the entity were loaded first
    [Fact]
    public async Task Update_JsonPatch_TestOperation_IsRefusedBeforeLoad()
    {
        var holds = await Refused(Document(("add", "/k0", 0), ("test", "/name", "Product 01")));
        var fails = await Refused(Document(("add", "/k0", 0), ("test", "/name", "other")));

        Assert.Equal(HttpStatusCode.BadRequest, holds.HttpStatusCode);
        Assert.Equal("PATCH_OPERATION_NOT_SUPPORTED", holds.ErrorCode);
        Assert.Equal(4007, holds.ErrorNumber);
        Assert.Equal((holds.HttpStatusCode, holds.ErrorCode, holds.ErrorNumber, holds.Message), (fails.HttpStatusCode, fails.ErrorCode, fails.ErrorNumber, fails.Message));
        Assert.DoesNotContain("Product 01", holds.Message);
        Assert.Empty(await Bag(6));
    }

    // T-9
    [Fact]
    public async Task Update_JsonPatch_Move_IsRefusedBeforeLoad()
    {
        var patch = new JsonPatchDocument<Product>();
        patch.Operations.Add(new Operation<Product>("move", "/description", "/name"));

        var ex = await Refused(patch);

        Assert.Equal("PATCH_OPERATION_NOT_SUPPORTED", ex.ErrorCode);
        Assert.Equal(4007, ex.ErrorNumber);
    }

    // T-10
    [Fact]
    public async Task Update_JsonPatch_UnknownOperationName_IsRefusedBeforeLoad()
    {
        var ex = await Refused(Document(("add", "/k0", 0), ("bogus", "/k1", 1), ("add", "/k2", 2)));

        Assert.Equal(HttpStatusCode.BadRequest, ex.HttpStatusCode);
        Assert.Equal("INVALID_PATCH_DOCUMENT", ex.ErrorCode);
        Assert.Equal(4006, ex.ErrorNumber);
        Assert.Empty(await Bag(6));
    }

    // T-15
    [Fact]
    public async Task Update_JsonPatch_Copy_IsRefusedBeforeLoad()
    {
        var patch = Document(("add", "/k0", 0));
        patch.Operations.Add(new Operation<Product>("copy", "/description", "/name"));

        var ex = await Refused(patch);

        Assert.Equal(HttpStatusCode.BadRequest, ex.HttpStatusCode);
        Assert.Equal("PATCH_OPERATION_NOT_SUPPORTED", ex.ErrorCode);
        Assert.Equal(4007, ex.ErrorNumber);
    }

    // T-10 (extended): only the exact operation names run
    [Fact]
    public async Task Update_JsonPatch_NonExactOperationNames_AreRefusedBeforeLoad()
    {
        var operations = new[] { "7", "-1", "0", "test, replace", " add", "", null, "bogus" }
            .Select(op => new Operation<Product> { op = op!, path = "/k1", value = 1 })
            .Append(new Operation<Product> { path = "/k1", value = 1 });

        foreach (var operation in operations)
        {
            var patch = Document(("add", "/k0", 0));
            patch.Operations.Add(operation);

            var ex = await Refused(patch);

            Assert.Equal("INVALID_PATCH_DOCUMENT", ex.ErrorCode);
            Assert.Equal(4006, ex.ErrorNumber);
        }

        Assert.Empty(await Bag(6));
    }

    [Fact]
    public async Task Update_JsonPatch_OperationNamesAreMatchedIgnoringCase()
    {
        var patch = new JsonPatchDocument<Product>();
        patch.Operations.Add(new Operation<Product> { op = "ADD", path = "/k0", value = 1 });
        patch.Operations.Add(new Operation<Product> { op = "Replace", path = "/name", value = "cased" });

        await Service.Update(6, patch, Ct);

        await using var fresh = Db.CreateContext();
        var stored = (await fresh.Products.FindAsync(new object[] { 6 }, Ct))!;
        Assert.Equal("cased", stored.Name);
        Assert.True(stored.ExtraProperties.ContainsKey("k0"));
    }

    // T-20: at most 1,000 operations; an id that does not exist would be a 404 if the entity were loaded first
    [Fact]
    public async Task Update_JsonPatch_MoreThanAThousandOperations_IsRefusedBeforeLoad()
    {
        var ex = await Refused(Document(Enumerable.Range(0, 1001).Select(i => ("replace", "/name", (object?)("n" + i))).ToArray()));

        Assert.Equal(HttpStatusCode.BadRequest, ex.HttpStatusCode);
        Assert.Equal("PATCH_TOO_MANY_OPERATIONS", ex.ErrorCode);
        Assert.Equal(4008, ex.ErrorNumber);

        var updated = await Service.Update(6, Document(Enumerable.Range(0, 1000).Select(i => ("replace", "/name", (object?)("n" + i))).ToArray()), Ct);
        Assert.Equal("n999", updated.Name);
    }

    // T-19
    [Fact]
    public async Task Update_JsonPatch_AddReplaceRemove_StillApply()
    {
        await Service.Update(6, Document(("replace", "/name", "renamed"), ("add", "/k0", 0), ("remove", "/description", null)), Ct);

        await using var fresh = Db.CreateContext();
        var stored = (await fresh.Products.FindAsync(new object[] { 6 }, Ct))!;
        Assert.Equal("renamed", stored.Name);
        Assert.Null(stored.Description);
        Assert.Equal(new[] { "k0" }, stored.ExtraProperties.Keys);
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
