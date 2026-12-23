using Microsoft.AspNetCore.JsonPatch.Operations;

namespace TabTabGo.Core.Test.Patch;

public class HandleJsonOperatorTests
{
    private static Operation Op(string op, string path, object? value = null) => new(op, path, null, value);

    // V8-T5: a patch writes only to the entity it addresses
    [Fact]
    public void HandleJsonOperator_NeverWritesOutsideTheTarget()
    {
        var service = PatchService.Create();
        var entity = new PatchEntity { Parent = new PatchParent { Id = 2 }, Others = { new PatchParent { Id = 3 } } };

        foreach (var path in new[] { "/parent", "/parent/zz", "/parent/name/x", "/others/0/zz" })
        {
            service.HandleJsonOperator(Op("add", path, 1), entity);
        }

        Assert.Empty(entity.Parent!.ExtraProperties);
        Assert.Empty(entity.Others[0].ExtraProperties);
        Assert.Empty(entity.ExtraProperties);
    }

    [Fact]
    public void HandleJsonOperator_UnknownKey_LandsOnTheTarget_AndARepeatedAddReplaces()
    {
        var service = PatchService.Create();
        var entity = new PatchEntity();

        service.HandleJsonOperator(Op("add", "/color", "red"), entity);
        service.HandleJsonOperator(Op("add", "/color", "blue"), entity);
        service.HandleJsonOperator(Op("replace", "/size", 3), entity);
        service.HandleJsonOperator(Op("remove", "/size"), entity);
        service.HandleJsonOperator(Op("remove", "/absent"), entity);

        Assert.Equal("blue", entity.ExtraProperties["color"]);
        Assert.False(entity.ExtraProperties.ContainsKey("size"));
    }
}
