using System.Collections.Generic;
using System.Numerics;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.World;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.World;

internal sealed class MaintenanceDefaults : ICleaning, IRobotVacuums, IUpkeep
{
    private static readonly MaintenanceDefaults Instance = new();

    private MaintenanceDefaults() { }

    IQuery<Cell, float> ICleaning.Dirt => Unavailable.Query<Cell, float>();
    IDecorators<DirtInput, float> ICleaning.Deposit => Unavailable.Decorators<DirtInput, float>();
    IEventSource<Change> ICleaning.Changed => Unavailable.Events<Change>();
    ICommand<Cell> ICleaning.Mop => Unavailable.Command<Cell>();

    IQuery<Handle, RobotView> IRobotVacuums.State => Unavailable.Query<Handle, RobotView>();
    IDecorators<RobotView, Vector3> IRobotVacuums.Target =>
        Unavailable.Decorators<RobotView, Vector3>();
    IDecorators<RouteRequest, IReadOnlyList<Vector3>> IRobotVacuums.Path =>
        Unavailable.Decorators<RouteRequest, IReadOnlyList<Vector3>>();
    IEventSource<Change> IRobotVacuums.Docked => Unavailable.Events<Change>();

    IQuery<WorldKey, int> IUpkeep.Cost => Unavailable.Query<WorldKey, int>();
    IDecorators<UpkeepInput, int> IUpkeep.Fee => Unavailable.Decorators<UpkeepInput, int>();
    IEventSource<Change> IUpkeep.Cleared => Unavailable.Events<Change>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<ICleaning>("cleaning", Instance);
        services.RegisterDefault<IRobotVacuums>("robotvacuums", Instance);
        services.RegisterDefault<IUpkeep>("upkeep", Instance);
    }
}
