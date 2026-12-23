using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TabTabGo.Core.Data;
using TabTabGo.Core.Services;
using TabTabGo.Core.TestKit;

namespace TabTabGo.Core.Api.Tests;

/// <summary>
/// A PATCH applies every operation of the document in order, whichever JsonPatch version the host resolves (the previous version and the
/// current floor run the same assertions; spec rev 9, §0.4.4). The minimal-API routes and the MVC controller are both covered.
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

    private static readonly string[] NonExactOperations =
    {
        "{\"op\":\"7\",\"path\":\"/k1\",\"value\":1}",
        "{\"op\":\"-1\",\"path\":\"/k1\",\"value\":1}",
        "{\"op\":\"0\",\"path\":\"/k1\",\"value\":1}",
        "{\"op\":\"test, replace\",\"path\":\"/k1\",\"value\":1}",
        "{\"op\":\" add\",\"path\":\"/k1\",\"value\":1}",
        "{\"op\":\"\",\"path\":\"/k1\",\"value\":1}",
        "{\"op\":null,\"path\":\"/k1\",\"value\":1}",
        "{\"path\":\"/k1\",\"value\":1}",
        "{\"op\":\"bogus\",\"path\":\"/k1\",\"value\":1}",
    };

    private static string Replace(int count) => Doc(Enumerable.Range(0, count).Select(i => "{\"op\":\"replace\",\"path\":\"/name\",\"value\":\"n" + i + "\"}").ToArray());

    private static Task<TestApp> StartSpy(string mode, LoadSpy spy) =>
        Start(mode, services => services.AddScoped<IBaseService<Product, int>>(sp =>
            new SpyProductService(spy, sp.GetRequiredService<IUnitOfWork>(), sp.GetRequiredService<ILogger<BaseService<Product, int>>>())));

    private static async Task<(HttpStatusCode Status, string? Code, int Number, string? Message)> Refusal(HttpResponseMessage response)
    {
        var body = await Body(response);
        return (response.StatusCode, body.GetProperty("code").GetString(), body.GetProperty("number").GetInt32(), body.GetProperty("message").GetString());
    }

    // T-8: a test is refused whatever it compares, with the same answer
    [Theory]
    [InlineData("minimal")]
    [InlineData("controller")]
    public async Task Patch_TestOperation_IsRefusedBeforeLoad(string mode)
    {
        var spy = new LoadSpy();
        await using var app = await StartSpy(mode, spy);
        var name = (await Stored(app, 2)).Name;

        foreach (var path in new[] { "/name", "/extraProperties/a", "/k0" })
        {
            var holds = await Send(app, mode, 2, Doc(Add("/k1", 1), "{\"op\":\"test\",\"path\":\"" + path + "\",\"value\":" + JsonSerializer.Serialize(name) + "}"));
            var fails = await Send(app, mode, 2, Doc(Add("/k1", 1), "{\"op\":\"test\",\"path\":\"" + path + "\",\"value\":\"other\"}"));

            var held = await Refusal(holds);
            Assert.Equal((HttpStatusCode.BadRequest, "PATCH_OPERATION_NOT_SUPPORTED", 4007), (held.Status, held.Code, held.Number));
            Assert.Equal(held, await Refusal(fails));
            Assert.DoesNotContain(name, held.Message);
        }

        Assert.Equal(0, spy.Loads);
        Assert.Empty((await Stored(app, 2)).ExtraProperties);
    }

    // T-9
    [Theory]
    [InlineData("minimal")]
    [InlineData("controller")]
    public async Task Patch_Move_IsRefusedBeforeLoad(string mode)
    {
        var spy = new LoadSpy();
        await using var app = await StartSpy(mode, spy);
        var before = await Stored(app, 2);

        foreach (var move in new[]
                 {
                     "{\"op\":\"move\",\"from\":\"/name\",\"path\":\"/description\"}",
                     "{\"op\":\"move\",\"from\":\"/description\",\"path\":\"/k0\"}",
                     "{\"op\":\"move\",\"from\":\"/extraProperties/a\",\"path\":\"/description\"}",
                 })
        {
            var refusal = await Refusal(await Send(app, mode, 2, Doc(Add("/k1", 1), move)));

            Assert.Equal((HttpStatusCode.BadRequest, "PATCH_OPERATION_NOT_SUPPORTED", 4007), (refusal.Status, refusal.Code, refusal.Number));
        }

        Assert.Equal(0, spy.Loads);
        var stored = await Stored(app, 2);
        Assert.Equal(before.Description, stored.Description);
        Assert.Empty(stored.ExtraProperties);
    }

    // T-10: only the exact operation names run; anything else is refused before anything is applied
    [Theory]
    [InlineData("minimal")]
    [InlineData("controller")]
    public async Task Patch_UnknownOperationName_IsRefusedBeforeLoad(string mode)
    {
        var spy = new LoadSpy();
        await using var app = await StartSpy(mode, spy);

        foreach (var operation in NonExactOperations)
        {
            var refusal = await Refusal(await Send(app, mode, 2, Doc(Add("/k0", 0), operation, Add("/k2", 2))));

            Assert.Equal((HttpStatusCode.BadRequest, "INVALID_PATCH_DOCUMENT", 4006), (refusal.Status, refusal.Code, refusal.Number));
        }

        Assert.Equal(0, spy.Loads);
        Assert.Empty((await Stored(app, 2)).ExtraProperties);
    }

    [Theory]
    [InlineData("minimal")]
    [InlineData("controller")]
    public async Task Patch_OperationNamesAreMatchedIgnoringCase(string mode)
    {
        await using var app = await Start(mode);

        var response = await Send(app, mode, 2, Doc(
            "{\"op\":\"ADD\",\"path\":\"/k0\",\"value\":1}",
            "{\"op\":\"Replace\",\"path\":\"/name\",\"value\":\"cased\"}"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stored = await Stored(app, 2);
        Assert.Equal("cased", stored.Name);
        Assert.True(stored.ExtraProperties.ContainsKey("k0"));
    }

    // T-20: at most 1,000 operations
    [Theory]
    [InlineData("minimal")]
    [InlineData("controller")]
    public async Task Patch_MoreThanAThousandOperations_IsRefusedBeforeLoad(string mode)
    {
        var spy = new LoadSpy();
        await using var app = await StartSpy(mode, spy);

        var refusal = await Refusal(await Send(app, mode, 2, Replace(1001)));
        var loadsAfterRefusal = spy.Loads;
        var accepted = await Send(app, mode, 2, Replace(1000));

        Assert.Equal((HttpStatusCode.BadRequest, "PATCH_TOO_MANY_OPERATIONS", 4008), (refusal.Status, refusal.Code, refusal.Number));
        Assert.Equal(0, loadsAfterRefusal);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal("n999", (await Stored(app, 2)).Name);
    }

    // T-18: the rule is at the routes, so a service without BaseService's patch checks gets it too
    [Theory]
    [InlineData("minimal")]
    [InlineData("controller")]
    public async Task Patch_OperationTypeRule_HoldsForAServiceNotDerivedFromBaseService(string mode)
    {
        await using var app = await Start(mode, services => services.AddScoped<IBaseService<Product, int>>(sp =>
            NoPatchChecksService.Create(new TestProductService(sp.GetRequiredService<IUnitOfWork>(), sp.GetRequiredService<ILogger<BaseService<Product, int>>>()))));

        foreach (var (operation, code, number) in new[]
                 {
                     ("{\"op\":\"test\",\"path\":\"/name\",\"value\":\"x\"}", "PATCH_OPERATION_NOT_SUPPORTED", 4007),
                     ("{\"op\":\"copy\",\"from\":\"/name\",\"path\":\"/description\"}", "PATCH_OPERATION_NOT_SUPPORTED", 4007),
                     ("{\"op\":\"move\",\"from\":\"/name\",\"path\":\"/description\"}", "PATCH_OPERATION_NOT_SUPPORTED", 4007),
                 }.Concat(NonExactOperations.Select(o => (o, "INVALID_PATCH_DOCUMENT", 4006))))
        {
            var refusal = await Refusal(await Send(app, mode, 2, Doc(Add("/k0", 0), operation)));

            Assert.Equal((HttpStatusCode.BadRequest, code, number), (refusal.Status, refusal.Code, refusal.Number));
        }

        var tooMany = await Refusal(await Send(app, mode, 2, Replace(1001)));
        Assert.Equal((HttpStatusCode.BadRequest, "PATCH_TOO_MANY_OPERATIONS", 4008), (tooMany.Status, tooMany.Code, tooMany.Number));

        Assert.Empty((await Stored(app, 2)).ExtraProperties);
    }

    // T-19: what the TabTabGo frontend sends still applies
    [Theory]
    [InlineData("minimal")]
    [InlineData("controller")]
    public async Task Patch_AddReplaceRemove_StillApply(string mode)
    {
        await using var app = await Start(mode);
        await using (var context = app.Db.CreateContext())
        {
            (await context.Products.FindAsync(new object[] { 2 }, Ct))!.ExtraProperties["gone"] = 1;
            await context.SaveChangesAsync(Ct);
        }

        var response = await Send(app, mode, 2, Doc(
            "{\"op\":\"replace\",\"path\":\"/name\",\"value\":\"renamed\"}",
            Add("/k0", 0),
            "{\"op\":\"remove\",\"path\":\"/gone\"}",
            "{\"op\":\"remove\",\"path\":\"/description\"}"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stored = await Stored(app, 2);
        Assert.Equal("renamed", stored.Name);
        Assert.Null(stored.Description);
        Assert.Equal(new[] { "k0" }, stored.ExtraProperties.Keys);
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

    // T-21 (routes): an unknown path lands in the addressed entity's own bag only
    [Theory]
    [InlineData("minimal")]
    [InlineData("controller")]
    public async Task Patch_UnknownPath_WritesOnlyTheTargetsBag(string mode)
    {
        await using var app = await Start(mode);

        var response = await Send(app, mode, 2, Doc(Add("/k0", 0)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new[] { "k0" }, (await Stored(app, 2)).ExtraProperties.Keys);
        await using var fresh = app.Db.CreateContext();
        Assert.All(fresh.Categories.ToList(), c => Assert.Empty(c.ExtraProperties));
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

    // an IBaseService that is not a BaseService: every call goes to the inner service except the patch checks, which do nothing
    private class NoPatchChecksService : DispatchProxy
    {
        private IBaseService<Product, int> _inner = null!;

        public static IBaseService<Product, int> Create(IBaseService<Product, int> inner)
        {
            var proxy = Create<IBaseService<Product, int>, NoPatchChecksService>();
            ((NoPatchChecksService)(object)proxy)._inner = inner;
            return proxy;
        }

        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IBaseService<Product, int>.EnsurePatchable))
            {
                return null;
            }

            try
            {
                return targetMethod.Invoke(_inner, args);
            }
            catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }
    }
}
