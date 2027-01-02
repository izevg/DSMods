using System;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Content;
using DojinshiShop.ModsBase.Domain.Sdk.Hosting;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using Xunit;

namespace DojinshiShop.ModsBase.Domain.Tests.Sdk;

public sealed class DefaultOperationTests
{
    [Fact]
    public void PortResultReportsReadyStateOnlyForReadyStatus()
    {
        var ready = new PortResult<int>(PortStatus.Ready, 42);
        var unavailable = new PortResult<int>(PortStatus.Unavailable, 0);

        Assert.True(ready.IsReady);
        Assert.Equal(42, ready.Value);
        Assert.False(unavailable.IsReady);
        Assert.Equal(PortStatus.Unavailable, unavailable.Status);
    }

    [Fact]
    public void TypedKeyStructsPreserveIdentityAndSystemDefaultSemantics()
    {
        var id = new NamespacedId("org.example", "custom-key");
        var systemService = default(ServiceKey<IProductCatalog>);
        var namedService = new ServiceKey<IProductCatalog>(id);
        var registryKey = new RegistryKey<int>(id);
        var pipelineKey = new PipelineKey<int, int>(id);
        var leaseKey = new LeaseKey<Handle, int>(id);

        Assert.True(systemService.IsSystem);
        Assert.False(namedService.IsSystem);
        Assert.Equal(id, namedService.Id);
        Assert.Equal(id, registryKey.Id);
        Assert.Equal(id, pipelineKey.Id);
        Assert.Equal(id, leaseKey.Channel);
    }

    [Fact]
    public void GoodsFormatCoversAllFourteenShippingProductFormats()
    {
        GoodsFormat[] values = Enum.GetValues<GoodsFormat>();

        Assert.Equal(14, values.Length);
        Assert.Equal(GoodsFormat.Doujin, values[0]);
        Assert.Equal(GoodsFormat.TcgSingle, values[^1]);
    }

    [Fact]
    public void ProductSpecCarriesFullCatalogueEconomicsAndMetadata()
    {
        var tag = new NamespacedId("game", "fantasy");
        var distributor = new NamespacedId("game", "dist-main");
        var presentation = new NamespacedId("game", "pres-1");
        var spec = new ProductSpec(
            new TextRef(new NamespacedId("game", "title"), "Book"),
            new TextRef(new NamespacedId("game", "circle"), "Circle"),
            GoodsFormat.Doujin,
            Heat: 3,
            PriceYen: 1200,
            WholesaleYen: 700,
            Tags: [tag],
            Quality: 4,
            Hype: 2,
            Limited: true,
            Distributor: distributor,
            Presentation: presentation
        );

        Assert.Equal(1200, spec.PriceYen);
        Assert.Equal(700, spec.WholesaleYen);
        Assert.Equal(4, spec.Quality);
        Assert.Equal(2, spec.Hype);
        Assert.True(spec.Limited);
        Assert.Equal(distributor, spec.Distributor);
        Assert.Equal([tag], spec.Tags);
    }
}
