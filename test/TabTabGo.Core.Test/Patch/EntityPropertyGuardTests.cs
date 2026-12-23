using Newtonsoft.Json.Linq;
using TabTabGo.Core.Exceptions;
using TabTabGo.Core.Extensions;

namespace TabTabGo.Core.Test.Patch;

public class EntityPropertyGuardTests
{
    [Theory]
    [InlineData("Id")]
    [InlineData("PatchEntityId")]
    [InlineData("CreatedBy")]
    [InlineData("CreatedDate")]
    [InlineData("UpdatedBy")]
    [InlineData("UpdatedDate")]
    [InlineData("IsEnabled")]
    [InlineData("Parent")]
    [InlineData("Others")]
    [InlineData("HiddenStj")]
    [InlineData("HiddenNewtonsoft")]
    [InlineData("HiddenNotMapped")]
    [InlineData("isenabled")]
    public void IsProtected_ProtectedNames_AreProtected(string name) =>
        Assert.True(EntityPropertyGuard.IsProtected(typeof(PatchEntity), name));

    [Theory]
    [InlineData("Name")]
    [InlineData("Description")]
    [InlineData("Tenant")]
    [InlineData("ExtraProperties")]
    [InlineData("")]
    public void IsProtected_OtherNames_AreNot(string name) =>
        Assert.False(EntityPropertyGuard.IsProtected(typeof(PatchEntity), name));

    [Theory]
    [InlineData("name", "Name")]
    [InlineData("NAME", "Name")]
    [InlineData("alias_stj", "AliasStj")]
    [InlineData("alias_newtonsoft", "AliasNewtonsoft")]
    public void ResolveProperty_BindsTheWayTheSerializersDo(string clientName, string property) =>
        Assert.Equal(property, EntityPropertyGuard.ResolveProperty(typeof(PatchEntity), clientName)?.Name);

    [Fact]
    public void ResolveProperty_UnknownName_IsNull() =>
        Assert.Null(EntityPropertyGuard.ResolveProperty(typeof(PatchEntity), "nothing"));

    [Fact]
    public void EnsureExtraPropertyAllowed_KeyLength_IsBounded()
    {
        var bag = new Dictionary<string, object>();

        EntityPropertyGuard.EnsureExtraPropertyAllowed(bag, new string('k', EntityPropertyGuard.MaxExtraPropertyKeyLength), 1);
        var ex = Assert.Throws<ApiException>(() =>
            EntityPropertyGuard.EnsureExtraPropertyAllowed(bag, new string('k', EntityPropertyGuard.MaxExtraPropertyKeyLength + 1), 1));

        Assert.Equal("EXTRA_PROPERTIES_LIMIT", ex.ErrorCode);
        Assert.Equal(5001, ex.ErrorNumber);
        Assert.Throws<ApiException>(() => EntityPropertyGuard.EnsureExtraPropertyAllowed(bag, "", 1));
    }

    [Fact]
    public void EnsureExtraPropertyAllowed_Count_IsBounded_ButAnExistingKeyMayBeReplaced()
    {
        var bag = Enumerable.Range(0, EntityPropertyGuard.MaxExtraProperties).ToDictionary(i => "k" + i, i => (object)i);

        EntityPropertyGuard.EnsureExtraPropertyAllowed(bag, "k5", 1);
        Assert.Throws<ApiException>(() => EntityPropertyGuard.EnsureExtraPropertyAllowed(bag, "extra", 1));
    }

    [Fact]
    public void EnsureExtraPropertyAllowed_ValueSize_IsBounded_ForTextAndForJsonValues()
    {
        var bag = new Dictionary<string, object>();
        var limit = EntityPropertyGuard.MaxExtraPropertyValueLength;

        EntityPropertyGuard.EnsureExtraPropertyAllowed(bag, "k", new string('x', limit));
        Assert.Throws<ApiException>(() => EntityPropertyGuard.EnsureExtraPropertyAllowed(bag, "k", new string('x', limit + 1)));
        EntityPropertyGuard.EnsureExtraPropertyAllowed(bag, "k", new JValue(new string('x', limit - 2)));
        Assert.Throws<ApiException>(() => EntityPropertyGuard.EnsureExtraPropertyAllowed(bag, "k", new JValue(new string('x', limit))));
        Assert.Throws<ApiException>(() => EntityPropertyGuard.EnsureExtraPropertyAllowed(bag, "k",
            new JObject { ["a"] = new JArray(Enumerable.Range(0, limit).Select(i => (object)i).ToArray()) }));
    }

    [Fact]
    public void EnsureWithinLimits_ChecksTheWholeBag()
    {
        var fine = Enumerable.Range(0, EntityPropertyGuard.MaxExtraProperties).ToDictionary(i => "k" + i, i => (object)i);
        EntityPropertyGuard.EnsureWithinLimits(fine);

        fine["more"] = 1;
        Assert.Throws<ApiException>(() => EntityPropertyGuard.EnsureWithinLimits(fine));
        Assert.Throws<ApiException>(() => EntityPropertyGuard.EnsureWithinLimits(new Dictionary<string, object> { ["k"] = new string('x', 20_000) }));
    }
}
