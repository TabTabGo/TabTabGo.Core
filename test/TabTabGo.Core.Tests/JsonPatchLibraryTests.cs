using System.Reflection;
using Microsoft.AspNetCore.JsonPatch;
using Microsoft.AspNetCore.JsonPatch.Adapters;
using Microsoft.AspNetCore.JsonPatch.Operations;

namespace TabTabGo.Core.Tests;

/// <summary>
/// The JsonPatch behaviour Core relies on (spec rev 9, §0.4.4): every operation runs, an error goes to the callback and the loop
/// continues. Fails on a JsonPatch update that changes the adapter overload or <c>ObjectAdapter</c>.
/// </summary>
public class JsonPatchLibraryTests
{
    public sealed class Plain
    {
        public string Name { get; set; } = "";
    }

    // T-12
    [Fact]
    public void JsonPatchLibrary_AdapterOverload_ReportsEveryErrorAndContinues()
    {
        var patch = new JsonPatchDocument<Plain>();
        patch.Operations.Add(new Operation<Plain>("add", "/k0", null, 0));
        patch.Operations.Add(new Operation<Plain>("add", "/k1", null, 1));
        patch.Operations.Add(new Operation<Plain>("add", "/k2", null, 2));
        patch.Operations.Add(new Operation<Plain>("replace", "/name", null, "after"));
        var errors = new List<string>();
        Action<JsonPatchError> onError = error => errors.Add(error.Operation.path);
        var target = new Plain();

        patch.ApplyTo(target, new ObjectAdapter(patch.ContractResolver, onError), onError);

        Assert.Equal(new[] { "/k0", "/k1", "/k2" }, errors);
        Assert.Equal("after", target.Name);
    }

    // T-14: each leg of the matrix runs the package it claims
    [Fact]
    public void JsonPatchMatrix_LoadedPackageMatchesTheLeg()
    {
        var expected = typeof(JsonPatchLibraryTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == "TtgJsonPatchVersion").Value;
        var loaded = typeof(JsonPatchDocument).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

        Assert.False(string.IsNullOrEmpty(expected));
        Assert.StartsWith(expected + "+", loaded + "+");
    }
}
