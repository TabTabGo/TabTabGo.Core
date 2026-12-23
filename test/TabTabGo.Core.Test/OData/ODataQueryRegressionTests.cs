using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OData;
using Microsoft.AspNetCore.OData.Extensions;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OData.Edm;
using Microsoft.OData.ModelBuilder;
using Microsoft.OData.UriParser;

namespace TabTabGo.Core.Test.OData;

public enum RegressionStatus
{
    Draft = 0,
    Active = 1,
    Closed = 2
}

public class RegressionParent
{
    public int Id { get; set; }

    public string Name { get; set; } = "";
}

public class RegressionItem
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public RegressionStatus Status { get; set; }

    public RegressionStatus? Level { get; set; }

    public decimal Price { get; set; }

    public int? Count { get; set; }

    public RegressionParent? Parent { get; set; }
}

/// <summary>
/// Pins the OData query behaviour <c>BaseReadService</c> relies on (<c>Filter.ApplyTo</c>, <c>OrderBy.ApplyTo</c>, top/skip),
/// so a change of AspNetCore.OData within 8.x shows up as a failing test. Same settings as
/// <c>BaseReadService.GetOdataProperties</c>.
/// </summary>
public class ODataQueryRegressionTests
{
    private static readonly IEdmModel Model = BuildModel();

    private static readonly ODataQuerySettings Settings = new()
    {
        PageSize = 100,
        HandleNullPropagation = HandleNullPropagationOption.False,
        EnsureStableOrdering = false
    };

    private static readonly List<RegressionItem> Items = BuildItems();

    private static IEdmModel BuildModel()
    {
        var builder = new ODataConventionModelBuilder();
        builder.EntitySet<RegressionItem>("Items");
        builder.EntitySet<RegressionParent>("Parents");
        return builder.GetEdmModel();
    }

    private static List<RegressionItem> BuildItems()
    {
        var acme = new RegressionParent { Id = 1, Name = "Acme" };
        var beta = new RegressionParent { Id = 2, Name = "Beta" };
        return new List<RegressionItem>
        {
            new() { Id = 1, Name = "Alpha one", Status = RegressionStatus.Active, Level = null, Price = 10.50m, Count = 3, Parent = acme },
            new() { Id = 2, Name = "Alpha two", Status = RegressionStatus.Draft, Level = RegressionStatus.Active, Price = 10.505m, Count = null, Parent = beta },
            new() { Id = 3, Name = "Bravo", Status = RegressionStatus.Active, Level = RegressionStatus.Closed, Price = 99.99m, Count = 7, Parent = acme },
            new() { Id = 4, Name = "Charlie one", Status = RegressionStatus.Closed, Level = null, Price = 0m, Count = 0, Parent = beta },
            new() { Id = 5, Name = "Charlie two", Status = RegressionStatus.Active, Level = RegressionStatus.Draft, Price = 250m, Count = 12, Parent = new RegressionParent { Id = 3, Name = "Gamma" } },
        };
    }

    private static ODataQueryOptions<RegressionItem> Options(string queryString)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddControllers().AddOData();
        services.AddRouting();
        var provider = services.BuildServiceProvider();

        var httpContext = new DefaultHttpContext { RequestServices = provider };
        httpContext.Request.QueryString = new QueryString("?" + queryString);
        httpContext.Request.Path = "/Items";

        var feature = httpContext.ODataFeature();
        feature.Model = Model;
        feature.RoutePrefix = string.Empty;
        feature.Path = new ODataPath(new EntitySetSegment(Model.EntityContainer.FindEntitySet("Items")));
        feature.Services = provider;

        return new ODataQueryOptions<RegressionItem>(new ODataQueryContext(Model, typeof(RegressionItem), feature.Path), httpContext.Request);
    }

    // Mirrors BaseReadService: filter, then order by (case-insensitive resolver), then skip / top.
    private static int[] Run(string queryString)
    {
        var options = Options(queryString);
        IQueryable<RegressionItem> query = Items.AsQueryable();

        if (options.Filter != null)
        {
            query = (IQueryable<RegressionItem>)options.Filter.ApplyTo(query, Settings);
        }

        if (options.OrderBy != null)
        {
            var context = options.Context;
            var parser = new ODataQueryOptionParser(context.Model, context.ElementType, context.NavigationSource,
                new Dictionary<string, string> { { "$orderby", options.OrderBy.RawValue } })
            {
                Resolver = new ODataUriResolver { EnableCaseInsensitive = true }
            };
            var orderBy = new OrderByQueryOption(options.OrderBy.RawValue, context, parser);
            query = (IQueryable<RegressionItem>)orderBy.ApplyTo(query, Settings);
        }

        if (options.Skip != null)
        {
            query = query.Skip(options.Skip.Value);
        }

        if (options.Top != null)
        {
            query = query.Take(options.Top.Value);
        }

        return query.Select(i => i.Id).ToArray();
    }

    [Fact]
    public void Filter_StringEq() =>
        Assert.Equal(new[] { 3 }, Run("$filter=Name eq 'Bravo'"));

    [Fact]
    public void Filter_StringContains() =>
        Assert.Equal(new[] { 1, 2 }, Run("$filter=contains(Name,'Alpha')"));

    [Fact]
    public void Filter_EnumByQuotedName() =>
        Assert.Equal(new[] { 1, 3, 5 }, Run("$filter=Status eq 'Active'"));

    [Fact]
    public void Filter_NullableEnumEqNull() =>
        Assert.Equal(new[] { 1, 4 }, Run("$filter=Level eq null"));

    [Fact]
    public void Filter_NullableEnumNeNull() =>
        Assert.Equal(new[] { 2, 3, 5 }, Run("$filter=Level ne null"));

    [Fact]
    public void Filter_NullableEnumByQuotedName() =>
        Assert.Equal(new[] { 2 }, Run("$filter=Level eq 'Active'"));

    [Fact]
    public void Filter_NavigationPathWithSlash() =>
        Assert.Equal(new[] { 1, 3 }, Run("$filter=Parent/Name eq 'Acme'"));

    [Fact]
    public void Filter_DecimalComparison() =>
        Assert.Equal(new[] { 2, 3, 5 }, Run("$filter=Price gt 10.50"));

    [Fact]
    public void Filter_DecimalEquality() =>
        Assert.Equal(new[] { 1 }, Run("$filter=Price eq 10.50"));

    [Fact]
    public void Filter_NullableIntComparison() =>
        Assert.Equal(new[] { 3, 5 }, Run("$filter=Count gt 3"));

    [Fact]
    public void Filter_NullableIntEqNull() =>
        Assert.Equal(new[] { 2 }, Run("$filter=Count eq null"));

    [Fact]
    public void Filter_CombinedAndOr() =>
        Assert.Equal(new[] { 1, 3 }, Run("$filter=Status eq 'Active' and (Price lt 100 or Count gt 100) and Parent/Name eq 'Acme'"));

    [Fact]
    public void OrderBy_EnumDescThenNameAsc() =>
        Assert.Equal(new[] { 4, 1, 3, 5, 2 }, Run("$orderby=Status desc,Name asc"));

    [Fact]
    public void OrderBy_PriceDescThenName() =>
        Assert.Equal(new[] { 5, 3, 2, 1, 4 }, Run("$orderby=Price desc,Name asc"));

    [Fact]
    public void TopAndSkip_AfterOrderBy() =>
        Assert.Equal(new[] { 3, 2 }, Run("$orderby=Price desc&$skip=1&$top=2"));
}
