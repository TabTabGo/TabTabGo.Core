using Microsoft.AspNetCore.JsonPatch;
using Microsoft.AspNetCore.JsonPatch.Operations;
using Newtonsoft.Json.Serialization;
using TabTabGo.Core.Exceptions;

namespace TabTabGo.Core.Test.Patch;

public class EnsurePatchableTests
{
    private static readonly PatchService Service = PatchService.Create();

    private static JsonPatchDocument<PatchEntity> Document(IContractResolver? resolver, IEnumerable<(string Op, string Path, string? From)> operations) =>
        new(operations.Select(o => new Operation<PatchEntity>(o.Op, o.Path, o.From, 1)).ToList(), resolver ?? new DefaultContractResolver());

    private static JsonPatchDocument<PatchEntity> Doc(params (string Op, string Path)[] operations) =>
        Document(null, operations.Select(o => (o.Op, o.Path, (string?)null)));

    private static JsonPatchDocument<PatchEntity> Snake(params (string Op, string Path)[] operations) =>
        Document(new DefaultContractResolver { NamingStrategy = new SnakeCaseNamingStrategy() }, operations.Select(o => (o.Op, o.Path, (string?)null)));

    private static ApiException Refused(Action action) => Assert.Throws<ApiException>(action);

    [Theory]
    [InlineData("/id")]
    [InlineData("/ID")]
    [InlineData("/createdBy")]
    [InlineData("/updatedDate")]
    [InlineData("/isEnabled")]
    [InlineData("/parent")]
    [InlineData("/parent/name")]
    [InlineData("/others/0/name")]
    [InlineData("/hiddenStj")]
    [InlineData("/hiddenNotMapped")]
    public void EnsurePatchable_ProtectedPath_IsRefused(string path)
    {
        var ex = Refused(() => Service.EnsurePatchable(Doc(("replace", path))));

        Assert.Equal("PROTECTED_PROPERTY", ex.ErrorCode);
        Assert.Equal(4004, ex.ErrorNumber);
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, ex.HttpStatusCode);
    }

    [Fact]
    public void EnsurePatchable_ProtectedFrom_IsRefused()
    {
        var patch = Document(null, new[] { ("move", "/description", (string?)"/id") });

        Assert.Equal("PROTECTED_PROPERTY", Refused(() => Service.EnsurePatchable(patch)).ErrorCode);
    }

    [Fact]
    public void EnsurePatchable_PlainProperties_AreAllowed() =>
        Service.EnsurePatchable(Doc(("replace", "/name"), ("add", "/description"), ("remove", "/tenant"), ("add", "/someKey")));

    [Fact]
    public void EnsurePatchable_TheWholeBag_IsRefused_ButKeysInsideItAreAllowed()
    {
        Assert.Equal("PROTECTED_PROPERTY", Refused(() => Service.EnsurePatchable(Doc(("replace", "/extraProperties")))).ErrorCode);
        Service.EnsurePatchable(Doc(("add", "/extraProperties/ok")));
    }

    [Fact]
    public void EnsurePatchable_ABigValueInTheBag_IsRefused()
    {
        var patch = new JsonPatchDocument<PatchEntity>();
        patch.Operations.Add(new Operation<PatchEntity>("add", "/extraProperties/big", null, new string('x', 20_000)));

        Assert.Equal("EXTRA_PROPERTIES_LIMIT", Refused(() => Service.EnsurePatchable(patch)).ErrorCode);
    }

    // R9-2: a document may name at most 100 distinct extra-property keys
    [Fact]
    public void EnsurePatchable_CountsDistinctKeys()
    {
        static IEnumerable<(string, string)> Keys(int count, string op = "add", string prefix = "/k") =>
            Enumerable.Range(0, count).Select(i => (op, prefix + i));

        Service.EnsurePatchable(Doc(Enumerable.Range(0, 150).Select(i => ("add", "/k" + i % 2)).ToArray()));
        Service.EnsurePatchable(Doc(Keys(100).ToArray()));
        Assert.Equal("EXTRA_PROPERTIES_LIMIT", Refused(() => Service.EnsurePatchable(Doc(Keys(101).ToArray()))).ErrorCode);
        Assert.Equal("EXTRA_PROPERTIES_LIMIT", Refused(() => Service.EnsurePatchable(Doc(Keys(101, "replace").ToArray()))).ErrorCode);
        Assert.Equal("EXTRA_PROPERTIES_LIMIT", Refused(() => Service.EnsurePatchable(Doc(Keys(101, "add", "/extraProperties/k").ToArray()))).ErrorCode);
        Service.EnsurePatchable(Doc(Keys(100, "add", "/extraProperties/k").ToArray()));

        // remove and test are not counted; a path that resolves to a property is not a key
        Service.EnsurePatchable(Doc(Keys(150, "remove").ToArray()));
        Service.EnsurePatchable(Doc(Keys(150, "test").ToArray()));
        Service.EnsurePatchable(Doc(Keys(100).Concat(new[] { ("replace", "/name"), ("replace", "/NAME"), ("replace", "/alias_stj"), ("replace", "/alias_newtonsoft") }).ToArray()));
    }

    // R9-10: protection follows the names the document's naming strategy binds
    [Fact]
    public void EnsurePatchable_RespectsTheDocumentsNamingStrategy()
    {
        foreach (var path in new[] { "/created_by", "/is_enabled", "/hidden_not_mapped", "/extra_properties" })
        {
            Assert.Equal("PROTECTED_PROPERTY", Refused(() => Service.EnsurePatchable(Snake(("replace", path)))).ErrorCode);
        }

        Service.EnsurePatchable(Snake(("replace", "/name"), ("add", "/unknown_key")));

        // a name the resolver binds to a property is not an extra-property key
        Service.EnsurePatchable(Snake(Enumerable.Range(0, 100).Select(i => ("add", "/k" + i)).Append(("replace", "/parent_id")).ToArray()));
    }

    [Fact]
    public void EnsurePatchable_WithAScope_RefusesTheMembersTheScopeIsDefinedOn()
    {
        var ex = Refused(() => Service.EnsurePatchable(Doc(("replace", "/tenant")), e => e.Tenant == "A"));
        Assert.Equal("PROTECTED_PROPERTY", ex.ErrorCode);

        Assert.Equal("PROTECTED_PROPERTY", Refused(() => Service.EnsurePatchable(Snake(("replace", "/parent_id")), e => e.Parent!.Name == "x")).ErrorCode);
        Service.EnsurePatchable(Doc(("replace", "/name")), e => e.Tenant == "A");
        Service.EnsurePatchable(Doc(("replace", "/tenant")), null);
        Service.EnsurePatchable(Doc(("replace", "/tenant")));
    }

    [Fact]
    public void EnsureExtraPropertiesWithinLimits_ChecksTheBagOfTheEntity()
    {
        var entity = new PatchEntity();
        Service.EnsureExtraPropertiesWithinLimits(entity);

        for (var i = 0; i < 101; i++)
        {
            entity.ExtraProperties["k" + i] = i;
        }

        Assert.Equal("EXTRA_PROPERTIES_LIMIT", Refused(() => Service.EnsureExtraPropertiesWithinLimits(entity)).ErrorCode);
    }
}
