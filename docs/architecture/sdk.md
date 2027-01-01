# ModsBase SDK example

The shop preview plugin below uses ModsBase for registration, mesh binding and Harmony patches. Reference the two ModsBase assemblies declared in your package dependency, the locked game references and the shipping BepInEx and Harmony assemblies. The 0.1 SDK accepts ModsBase versions in `[0.1.0, 0.2.0)`.

## Bootstrap

Declare the BepInEx dependency and connect to ModsBase in `Awake()`. `PreviewModule` implements `IModModule` and supplies the activation code and patch plan.

```csharp
[BepInPlugin(PluginGuid, "Shop Preview", "0.1.0")]
[BepInDependency("com.dojinshishop.modsbase", "0.1.0")]
public sealed class ShopPreviewPlugin : BaseUnityPlugin
{
    public const string PluginGuid = "org.example.shoppreview";
    private TeardownScope? _lifetime;

    private void Awake()
    {
        if (!ModsBaseHost.TryConnect(PluginGuid, "0.1.0", "0.2.0", out var host, out var reason))
        {
            Logger.LogError(reason);
            return;
        }

        var scope = new TeardownScope();
        scope.Register(host.Dispose);
        try
        {
            host.Register(new BepInExModConfig(Config), [new PreviewModule()]);
            _lifetime = scope;
        }
        catch
        {
            scope.Dispose();
            throw;
        }
    }

    private void OnDestroy()
    {
        _lifetime?.Dispose();
        _lifetime = null;
    }
}
```

## Bind a preview mesh and screen

Construct `MeshGeometryData` from pure `System.Numerics` arrays. The positions, normals and UVs have the same length. Supply in-range triangle indices for the cloth and trim submeshes and bounds that contain every vertex.

Within `PreviewModule.Activate(TeardownScope scope)`, register each cleanup as soon as you acquire its resource. The following method takes the screen, renderer target and resource-retirement adapter from the plugin's Unity layer. `subscribe` attaches the preview callbacks and registers their exact removals with the screen's scope.

```csharp
static void AttachPreview(
    TeardownScope scope,
    object screenOwner,
    long epoch,
    Action<TeardownScope> subscribe,
    IResourceRetirement<UnityEngine.Object> retirement,
    MeshGeometryData geometry,
    MeshBindingTarget target)
{
    var screens = new ScreenRegistry();
    scope.Register(screens.Dispose);
    var binding = new ProceduralMeshBinding(retirement);
    scope.Register(binding.Dispose);
    binding.Swap(geometry, target);

    var registration = screens.Register(
        screenOwner, ShopPreviewPlugin.PluginGuid, "ShopPreview", epoch, subscribe);
    scope.Register(registration.Dispose);
}
```

Call Unity-facing code on the main thread. `ProceduralMeshBinding` stages the new mesh before replacing the old binding. Create one binding per preview owner, and dispose the screen registration when that owner closes. `ScreenRegistry` rejects duplicate live registrations for the same GUID, screen and epoch.

## Declare the Harmony patch plan

In `CreatePatchPlan`, resolve the exact game overload and add a static callback. This example takes the resolved refresh method and a postfix as arguments. The module can skip the optional integration if another owner already patches the target.

```csharp
static PatchPlan PreviewPlan(MethodInfo refresh, Action afterRefresh)
{
    var plan = new PatchPlan();
    if (!PatchInspector.HasForeignPatches(refresh, ShopPreviewPlugin.PluginGuid))
    {
        plan.Postfix(refresh, afterRefresh);
    }
    return plan;
}
```

ModsBase installs and rolls back the plan under the module's owner ID. Use `PatchInspector` at startup or at a lifecycle boundary. The shipping plugin uses these APIs for bootstrap and tapestry mesh binding. [ZeroDay bootstrap](../../src/Mods/ZeroDay/Plugin/Composition/ZeroDayStartup.cs) · [Tapestry mesh binding](../../src/Mods/ZeroDay/Plugin/Contexts/CounterTapestry/Infrastructure/RolledTapestryState.cs)
