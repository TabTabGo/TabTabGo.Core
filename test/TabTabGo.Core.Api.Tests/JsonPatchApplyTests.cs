using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TabTabGo.Core.Data;
using TabTabGo.Core.Services;
using TabTabGo.Core.TestKit;

namespace TabTabGo.Core.Api.Tests;

/// <summary>
/// A PATCH applies every operation of the document in order, whichever JsonPatch version the host resolves (10.0.14 and 10.0.16
/// run the same assertions; spec rev 9, §0.4.4). The minimal-API routes and the MVC controller are both covered.
/// </summary>
public class JsonPatchApplyTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<TestApp> Start(string mode, Action<IServiceCollection>? services = null) =>
        mode == "controller"
            ? TestApp.StartAsync("controller", services: services)
            : TestApp.StartAsync(withMapper: false, entityAsRequest: true, services: services);

    private static string Url(string mode, int id) => (mode == "controller" ? "/api/products/" : "/products/") + id;

    private static StringContent Patch(string json) => new(json, Encoding.UTF8, "application/json-patch+json");

    private static StringContent PatchAsJson(string mode, string json) =>
        new(json, Encoding.UTF8, mode == "controller" ? "application/json" : "application/json-patch+json");

    private static string Add(string path, object value) =>
        "{\"op\":\"add\",\"path\":\"" + path + "\",\"value\":" + JsonSerializer.Serialize(value) + "}";

    private static string Doc(params string[] operations) => "[" + string.Join(",", operations) + "]";

    private static string Keys(int count, string prefix = "k") =>
        Doc(Enumerable.Range(0, count).Select(i => Add("/" + prefix + i, i)).ToArray());

    private static Task<HttpResponseMessage> Send(TestApp app, string mode, int id, string json, string? tenant = null) =>
        app.Client.SendAsync(app.Request(HttpMethod.Patch, Url(mode, id), PatchAsJson(mode, json), tenant: tenant), Ct);

    private static async Task<JsonElement> Body(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement;

    private static async Task<Product> Stored(TestApp app, int id)
    {
        await using var fresh = app.Db.CreateContext();
        return (await fresh.Products.FindAsync(new object[] { id }, Ct))!;
    }

    private static async Task SeedBag(TestApp app, int id, int count)
    {
        await using var context = app.Db.CreateContext();
        var product = (await context.Products.FindAsync(new object[] { id }, Ct))!;
        for (var i = 0; i < count; i++)
        {
            product.ExtraProperties["old" + i] = i;
        }

        await context.SaveChangesAsync(Ct);
    }

    // T-1
    [Theory]
    [InlineData("minimal")]
    [InlineData("controller")]
    public async Task Patch_FiveUnknownPaths_StoresAllFive(string mode)
    {
        await using var app = await Start(mode);

        var response = await Send(app, mode, 2, Keys(5));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var bag = (await Stored(app, 2)).ExtraProperties;
        Assert.Equal(5, bag.Count);
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(i.ToString(), bag["k" + i]?.ToString());
        }
    }

    // T-2
    [Theory]
    [InlineData("minimal")]
    [InlineData("controller")]
    public async Task Patch_TooManyUnknownPaths_Is400_AndNothingIsPersisted(string mode)
    {
        await using var app = await Start(mode);

        var response = await Send(app, mode, 2, Keys(101));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await Body(response);
        Assert.Equal("EXTRA_PROPERTIES_LIMIT", body.GetProperty("code").GetString());
        Assert.Equal(5001, body.GetProperty("number").GetInt32());
        Assert.Empty((await Stored(app, 2)).ExtraProperties);
    }

    // T-3
    [Fact]
    public async Task Patch_ThreeHundredUnknownPaths_IsRefusedBeforeTheEntityIsLoaded()
    {
        var spy = new LoadSpy();
        await using var app = await Start("minimal", services => services.AddSingleton(spy)
            .AddScoped<IBaseService<Product, int>>(sp => new SpyProductService(spy, sp.GetRequiredService<IUnitOfWork>(),
                sp.GetRequiredService<ILogger<BaseService<Product, int>>>())));

        var response = await Send(app, "minimal", 2, Keys(300));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("EXTRA_PROPERTIES_LIMIT", (await Body(response)).GetProperty("code").GetString());
        Assert.Equal(0, spy.Loads);
        Assert.Empty((await Stored(app, 2)).ExtraProperties);
    }

    // T-4
    [Theory]
    [InlineData("minimal")]
    [InlineData("controller")]
    public async Task Patch_UnknownPathsOnTopOfAnExistingBag_AreCappedByTheRealBag(string mode)
    {
        await using var app = await Start(mode);
        await SeedBag(app, 2, 98);

        var fits = await Send(app, mode, 2, Keys(2, "fit"));
        await SeedBag(app, 4, 98);
        var over = await Send(app, mode, 4, Keys(3, "over"));

        Assert.Equal(HttpStatusCode.OK, fits.StatusCode);
        Assert.Equal(100, (await Stored(app, 2)).ExtraProperties.Count);
        Assert.Equal(HttpStatusCode.BadRequest, over.StatusCode);
        Assert.Equal("EXTRA_PROPERTIES_LIMIT", (await Body(over)).GetProperty("code").GetString());
        Assert.Equal(98, (await Stored(app, 4)).ExtraProperties.Count);
    }

    // T-5
    [Theory]
    [InlineData("minimal")]
    [InlineData("controller")]
    public async Task Patch_MixedKnownAndUnknownOperations_AreAppliedInDocumentOrder(string mode)
    {
        await using var app = await Start(mode);

        var response = await Send(app, mode, 2, Doc(
            "{\"op\":\"replace\",\"path\":\"/name\",\"value\":\"a\"}",
            Add("/k0", 0),
            "{\"op\":\"replace\",\"path\":\"/name\",\"value\":\"b\"}",
            Add("/k1", 1)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stored = await Stored(app, 2);
        Assert.Equal("b", stored.Name);
        Assert.Equal(new[] { "k0", "k1" }, stored.ExtraProperties.Keys.OrderBy(k => k));
    }

    // T-6
    [Theory]
    [InlineData("minimal")]
    [InlineData("controller")]
    public async Task Patch_AddThenRemoveSameUnknownKey_LeavesNoKey(string mode)
    {
        await using var app = await Start(mode);

        var response = await Send(app, mode, 2, Doc(Add("/k0", 1), "{\"op\":\"remove\",\"path\":\"/k0\"}"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await Stored(app, 2)).ExtraProperties);
    }

    [Theory]
    [InlineData("minimal")]
    [InlineData("controller")]
    public async Task Patch_RemoveThenAdd_LeavesTheKey(string mode)
    {
        await using var app = await Start(mode);

        var response = await Send(app, mode, 2, Doc("{\"op\":\"remove\",\"path\":\"/k0\"}", Add("/k0", 1)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("1", (await Stored(app, 2)).ExtraProperties["k0"]?.ToString());
    }

    [Theory]
    [InlineData("minimal")]
    [InlineData("controller")]
    public async Task Patch_ReplaceUnknownPath_SetsTheKey(string mode)
    {
        await using var app = await Start(mode);

        var response = await Send(app, mode, 2, Doc("{\"op\":\"replace\",\"path\":\"/k0\",\"value\":7}"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("7", (await Stored(app, 2)).ExtraProperties["k0"]?.ToString());
    }

    [Theory]
    [InlineData("minimal")]
    [InlineData("controller")]
    public async Task Patch_RemoveAbsentUnknownKey_Is200(string mode)
    {
        await using var app = await Start(mode);

        var response = await Send(app, mode, 2, Doc("{\"op\":\"remove\",\"path\":\"/nothing\"}"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await Stored(app, 2)).ExtraProperties);
    }

    // T-8: a failed test fails the whole document
    [Theory]
    [InlineData("minimal")]
    [InlineData("controller")]
    public async Task Patch_FailedTestOperation_Is409_NothingPersisted(string mode)
    {
        await using var app = await Start(mode);
        var before = await Stored(app, 2);

        var response = await Send(app, mode, 2, Doc(
            "{\"op\":\"replace\",\"path\":\"/description\",\"value\":\"before\"}",
            "{\"op\":\"test\",\"path\":\"/name\",\"value\":\"not the name\"}",
            "{\"op\":\"replace\",\"path\":\"/price\",\"value\":12345}",
            Add("/k0", 0)));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await Body(response);
        Assert.Equal("PATCH_TEST_FAILED", body.GetProperty("code").GetString());
        Assert.Equal(4005, body.GetProperty("number").GetInt32());
        var message = body.GetProperty("message").GetString()!;
        Assert.Contains("/name", message);
        Assert.DoesNotContain(before.Name, message);
        var stored = await Stored(app, 2);
        Assert.Equal(before.Description, stored.Description);
        Assert.Equal(before.Price, stored.Price);
        Assert.Empty(stored.ExtraProperties);
    }

    // T-16
    [Theory]
    [InlineData("minimal")]
    [InlineData("controller")]
    public async Task Patch_PassingTest_AppliesTheRest(string mode)
    {
        await using var app = await Start(mode);
        var name = (await Stored(app, 2)).Name;

        var response = await Send(app, mode, 2, Doc(
            "{\"op\":\"test\",\"path\":\"/name\",\"value\":" + JsonSerializer.Serialize(name) + "}",
            "{\"op\":\"replace\",\"path\":\"/name\",\"value\":\"renamed\"}"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("renamed", (await Stored(app, 2)).Name);
    }

    // T-17: a test on a path that is not an entity property cannot pass
    [Fact]
    public async Task Patch_TestOnTopLevelExtraPropertyPath_Is409()
    {
        await using var app = await Start("minimal");

        var response = await Send(app, "minimal", 2, Doc(Add("/k0", 1), "{\"op\":\"test\",\"path\":\"/k0\",\"value\":1}"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("PATCH_TEST_FAILED", (await Body(response)).GetProperty("code").GetString());
        Assert.Empty((await Stored(app, 2)).ExtraProperties);
    }

    // T-9 (characterisation, Q34): move to an unknown path writes nothing to the bag; the source is still cleared
    [Fact]
    public async Task Patch_MoveToUnknownPath_WritesNothingToTheBag()
    {
        await using var app = await Start("minimal");
        await using (var context = app.Db.CreateContext())
        {
            (await context.Products.FindAsync(new object[] { 2 }, Ct))!.Description = "moved text";
            await context.SaveChangesAsync(Ct);
        }

        var response = await Send(app, "minimal", 2, Doc("{\"op\":\"move\",\"from\":\"/description\",\"path\":\"/moved\"}"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stored = await Stored(app, 2);
        Assert.Empty(stored.ExtraProperties);
        Assert.Null(stored.Description);
    }

    // T-10: an unknown operation name fails the whole document
    [Theory]
    [InlineData("minimal")]
    [InlineData("controller")]
    public async Task Patch_UnknownOperationName_Is400_NothingPersisted(string mode)
    {
        await using var app = await Start(mode);

        var response = await Send(app, mode, 2, Doc(
            Add("/k0", 0),
            "{\"op\":\"bogus\",\"path\":\"/k1\",\"value\":1}",
            Add("/k2", 2)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await Body(response);
        Assert.Equal("INVALID_PATCH_DOCUMENT", body.GetProperty("code").GetString());
        Assert.Equal(4006, body.GetProperty("number").GetInt32());
        Assert.Empty((await Stored(app, 2)).ExtraProperties);
    }

    // T-15: copy is refused before the entity is loaded
    [Theory]
    [InlineData("minimal")]
    [InlineData("controller")]
    public async Task Patch_Copy_IsRefusedBeforeLoad(string mode)
    {
        var spy = new LoadSpy();
        await using var app = await Start(mode, services => services
            .AddScoped<IBaseService<Product, int>>(sp => new SpyProductService(spy, sp.GetRequiredService<IUnitOfWork>(),
                sp.GetRequiredService<ILogger<BaseService<Product, int>>>())));

        foreach (var copy in new[]
                 {
                     "{\"op\":\"copy\",\"from\":\"/name\",\"path\":\"/description\"}",
                     "{\"op\":\"copy\",\"from\":\"/name\",\"path\":\"/k0\"}",
                     "{\"op\":\"copy\",\"from\":\"/extraProperties/a\",\"path\":\"/extraProperties/a/b\"}",
                 })
        {
            var response = await Send(app, mode, 2, Doc(Add("/k1", 1), copy));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var body = await Body(response);
            Assert.Equal("PATCH_OPERATION_NOT_SUPPORTED", body.GetProperty("code").GetString());
            Assert.Equal(4007, body.GetProperty("number").GetInt32());
        }

        Assert.Equal(0, spy.Loads);
        Assert.Empty((await Stored(app, 2)).ExtraProperties);
    }

    [Fact]
    public async Task Patch_ManyCopies_AreRefusedWithBoundedAllocation()
    {
        await using var app = await Start("minimal");
        var operations = new List<string> { "{\"op\":\"add\",\"path\":\"/extraProperties/a\",\"value\":{\"x\":1}}" };
        operations.AddRange(Enumerable.Range(0, 30).Select(i => "{\"op\":\"copy\",\"from\":\"/extraProperties/a\",\"path\":\"/extraProperties/a/y" + i + "\"}"));
        var before = GC.GetTotalAllocatedBytes();

        var response = await Send(app, "minimal", 2, Doc(operations.ToArray()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(GC.GetTotalAllocatedBytes() - before < 50_000_000);
        Assert.Empty((await Stored(app, 2)).ExtraProperties);
    }

    // T-11
    [Theory]
    [InlineData("minimal")]
    [InlineData("controller")]
    public async Task Patch_ProtectedPropertyAmongUnknownPaths_Is400_NothingApplied(string mode)
    {
        await using var app = await Start(mode);

        var response = await Send(app, mode, 2, Doc(Add("/k0", 0), "{\"op\":\"replace\",\"path\":\"/id\",\"value\":99}"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("PROTECTED_PROPERTY", (await Body(response)).GetProperty("code").GetString());
        Assert.Empty((await Stored(app, 2)).ExtraProperties);
    }

    [Theory]
    [InlineData("minimal")]
    [InlineData("controller")]
    public async Task Patch_ScopeDefiningPropertyAmongUnknownPaths_Is400_NothingApplied(string mode)
    {
        await using var app = mode == "controller"
            ? await TestApp.StartAsync("controller")
            : await TestApp.StartAsync(withMapper: false, entityAsRequest: true, entityOptions: o => o.GetFixCriteria = p => p.Tenant == "A");

        var response = await Send(app, mode, 2, Doc(Add("/k0", 0), "{\"op\":\"replace\",\"path\":\"/tenant\",\"value\":\"B\"}"), tenant: "A");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("PROTECTED_PROPERTY", (await Body(response)).GetProperty("code").GetString());
        var stored = await Stored(app, 2);
        Assert.Empty(stored.ExtraProperties);
        Assert.Equal("A", stored.Tenant);
    }

    private sealed class LoadSpy
    {
        public int Loads;
    }

    private sealed class SpyProductService(LoadSpy spy, IUnitOfWork unitOfWork, ILogger<BaseService<Product, int>> logger)
        : TestProductService(unitOfWork, logger)
    {
        public override Task<Product?> GetByKey(int id, DateTimeOffset? lastUpdatedDate = null, string[]? includeProperties = null,
            System.Linq.Expressions.Expression<Func<Product, bool>>? fixCriteria = null, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref spy.Loads);
            return base.GetByKey(id, lastUpdatedDate, includeProperties, fixCriteria, cancellationToken);
        }
    }
}
