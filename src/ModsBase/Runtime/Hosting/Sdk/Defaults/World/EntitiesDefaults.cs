using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Domain.Sdk.World;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.World;

/// <summary>
/// Default fail-closed no-op provider for <see cref="IEntityIndex"/> (C01),
/// <see cref="IWorldEncounters"/> (C06), and <see cref="IItemCustody"/> (C12).
/// </summary>
/// <remarks>
/// v0.2.0 Implementation Contract: Replaced by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.EntityIndexAdapter</c> (lifecycle-indexed semantic scene
/// roles with zero frame scans), <c>EncounterAdapter</c> (owned NPC/prop/trigger/NavMesh encounter
/// groups), and <c>CustodyAdapter</c> (atomic item spawn, exchange, mount, eject, and loose-save
/// reconciliation conserving single physical item identity).
/// </remarks>
internal sealed class EntitiesDefaults : IEntityIndex, IWorldEncounters, IItemCustody
{
    private static readonly EntitiesDefaults Instance = new();

    private EntitiesDefaults() { }

    IQuery<EntityFilter, EntitySnapshot> IEntityIndex.Find =>
        Unavailable.Query<EntityFilter, EntitySnapshot>();
    IEventSource<EntityDelta> IEntityIndex.Changed => Unavailable.Events<EntityDelta>();

    IContentRegistry<EncounterSpec> IWorldEncounters.Encounters =>
        Unavailable.Registry<EncounterSpec>();
    ICommand<SpawnEncounter> IWorldEncounters.Spawn => Unavailable.Command<SpawnEncounter>();
    IEventSource<EncounterEvent> IWorldEncounters.Events => Unavailable.Events<EncounterEvent>();
    ICommand<Handle> IWorldEncounters.Despawn => Unavailable.Command<Handle>();

    ICommand<ItemTransfer> IItemCustody.Move => Unavailable.Command<ItemTransfer>();
    IEventSource<ItemTransition> IItemCustody.Changed => Unavailable.Events<ItemTransition>();
    IQuery<Handle, CustodyView> IItemCustody.Locate => Unavailable.Query<Handle, CustodyView>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<IEntityIndex>("entityindex", Instance);
        services.RegisterDefault<IWorldEncounters>("worldencounters", Instance);
        services.RegisterDefault<IItemCustody>("itemcustody", Instance);
    }
}
