using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.Hosting;

/// <summary>
/// Preview contract for the managed v2 plugin lifecycle; not invoked by the v0.1.1 BepInEx host.
/// </summary>
public interface IModPlugin
{
    void Bootstrap(IModContext context);

    void RegisterContent(IRegistryHub registries);

    void RegisterHooksAndPipelines(IModContext context);

    void Setup(IModContext context);

    void SceneAttach(IWorldContext world);

    void SceneDetach(IWorldContext world);

    void Teardown();
}
