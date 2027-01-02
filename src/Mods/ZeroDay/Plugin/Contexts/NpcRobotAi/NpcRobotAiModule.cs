using System;
using DojinshiShop.ModsBase.Domain.Sdk.Hosting;
using DojinshiShop.ModsBase.Runtime.Hosting;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;

namespace DojinshiShop.ZeroDay.Contexts.NpcRobotAi;

public sealed class NpcRobotAiModule : IModModule, ISdkModule
{
    internal static PatchAdmission? Admission { get; private set; }

    internal static bool IndexedObstacleOverlay { get; } =
        !ReferenceMode("DOJINSHI_ROBOT_REFERENCE_OVERLAY");

    internal static bool CooperativeDirtRouting { get; } =
        !ReferenceMode("DOJINSHI_ROBOT_REFERENCE_ROUTING");

    internal static bool CanPatch => Admission?.IsOpen != false;

    public string Id => "NpcRobotAi";

    public string Description => "Robot vacuum navigation, staff restocking and customer queues.";

    public bool DefaultEnabled => true;

    public void Bind(IModConfig config) { }

    private static bool ReferenceMode(string variable) =>
        string.Equals(Environment.GetEnvironmentVariable(variable), "1", StringComparison.Ordinal);

    public PatchPlan CreatePatchPlan()
    {
        var plan = new PatchPlan(static admission => Admission = admission);
        RobotVacPatches.Declare(plan);
        RobotDockPatches.Declare(plan);
        RobotObstaclePatches.Declare(plan);
        RobotDirtPatches.Declare(plan);
        StaffPatches.Declare(plan);
        StaffCarryReturn.Declare(plan);
        QueuePatches.Declare(plan);
        return plan;
    }

    public void Connect(IModContext context) => ObstacleEvents.Connect(context);

    public void Activate(TeardownScope scope) => scope.Register(RobotFloorMap.InvalidateAll);
}
