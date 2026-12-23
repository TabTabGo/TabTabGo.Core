using System.Net;
using System.Text;
using TabTabGo.Core.TestKit;

namespace TabTabGo.Core.Api.Tests;

[CollectionDefinition("NonParallel", DisableParallelization = true)]
public sealed class NonParallelCollection;

/// <summary>Allocation is measured process-wide, so this test must not run beside others.</summary>
[Collection("NonParallel")]
public class JsonPatchAllocationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Patch_ManyCopies_AreRefused()
    {
        await using var app = await TestApp.StartAsync(withMapper: false, entityAsRequest: true);
        var operations = new List<string> { "{\"op\":\"add\",\"path\":\"/extraProperties/a\",\"value\":{\"x\":1}}" };
        operations.AddRange(Enumerable.Range(0, 30).Select(i => "{\"op\":\"copy\",\"from\":\"/extraProperties/a\",\"path\":\"/extraProperties/a/y" + i + "\"}"));
        var body = new StringContent("[" + string.Join(",", operations) + "]", Encoding.UTF8, "application/json-patch+json");
        var before = GC.GetTotalAllocatedBytes();

        var response = await app.Client.SendAsync(app.Request(HttpMethod.Patch, "/products/2", body), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(GC.GetTotalAllocatedBytes() - before < 50_000_000);
        await using var fresh = app.Db.CreateContext();
        Assert.Empty((await fresh.Products.FindAsync(new object[] { 2 }, Ct))!.ExtraProperties);
    }
}
