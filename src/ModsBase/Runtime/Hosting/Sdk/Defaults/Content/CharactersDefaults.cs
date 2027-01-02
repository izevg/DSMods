using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Content;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Content;

internal sealed class CharactersDefaults
    : ICharacterCatalog,
        IWardrobe,
        ICharacterMotion,
        IVrmDynamics
{
    private static readonly CharactersDefaults Instance = new();

    private CharactersDefaults() { }

    IContentRegistry<LookSpec> ICharacterCatalog.Looks => Unavailable.Registry<LookSpec>();
    IDecorators<LookInput, NamespacedId> ICharacterCatalog.Choose =>
        Unavailable.Decorators<LookInput, NamespacedId>();
    IQuery<Handle, NamespacedId> ICharacterCatalog.Inspect =>
        Unavailable.Query<Handle, NamespacedId>();

    IContentRegistry<OutfitSpec> IWardrobe.Outfits => Unavailable.Registry<OutfitSpec>();
    IQuery<Handle, NamespacedId> IWardrobe.Worn => Unavailable.Query<Handle, NamespacedId>();

    IContentRegistry<MotionSpec> ICharacterMotion.Motions => Unavailable.Registry<MotionSpec>();
    IQuery<Handle, Pose> ICharacterMotion.Pose => Unavailable.Query<Handle, Pose>();
    ILeaseBroker<Handle, NamespacedId> ICharacterMotion.Override =>
        Unavailable.Leases<NamespacedId>();

    IQuery<Handle, SpringView> IVrmDynamics.State => Unavailable.Query<Handle, SpringView>();
    IEventSource<Change> IVrmDynamics.Rebound => Unavailable.Events<Change>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<ICharacterCatalog>("charactercatalog", Instance);
        services.RegisterDefault<IWardrobe>("wardrobe", Instance);
        services.RegisterDefault<ICharacterMotion>("charactermotion", Instance);
        services.RegisterDefault<IVrmDynamics>("vrmdynamics", Instance);
    }
}
