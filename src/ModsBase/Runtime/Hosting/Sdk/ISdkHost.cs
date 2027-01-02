using DojinshiShop.ModsBase.Domain.Sdk.Hosting;

namespace DojinshiShop.ModsBase.Runtime.Hosting;

public interface ISdkHost : IModHost
{
    IModContext Context { get; }
}

public interface ISdkModule
{
    void Connect(IModContext context);
}
