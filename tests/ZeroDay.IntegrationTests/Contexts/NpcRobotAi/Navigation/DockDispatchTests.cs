using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.NpcRobotAi;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using HarmonyLib;
using Hshop.Game.Cleaning;
using Hshop.Game.Depth;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class DockDispatchTests
{
    private static readonly MethodInfo Move = AccessTools.DeclaredMethod(
        typeof(DepthGame),
        nameof(DepthGame.MoveFixture)
    );

    [Fact]
    public void MoveDispatchRejectsDockingUntilTheAssociatedRobotIsParked()
    {
        using var fixture = new DockJourney();

        string docking = fixture.MoveFixture();
        fixture.Robot.mode = RobotVac.Mode.Docked;
        string parked = fixture.MoveFixture();

        Assert.Equal(RobotDockGuard.DockBusyEn, docking);
        Assert.Equal("native move", parked);
    }

    [Fact]
    public void MoveDispatchPreservesTheProviderVetoForADockingRobot()
    {
        using var fixture = new DockJourney();
        fixture.InstallVeto();

        string result = fixture.MoveFixture();

        Assert.Equal("provider veto", result);
    }

    [Fact]
    public void MoveDispatchPreservesUnknownModesAndCosmeticSharedUnits()
    {
        using var fixture = new DockJourney();
        fixture.Robot.mode = (RobotVac.Mode)4771;

        string unknown = fixture.MoveFixture();
        fixture.Robot.mode = RobotVac.Mode.Docking;
        fixture.Dock.def.id = "custom-vacuum";
        string cosmetic = fixture.MoveFixture();

        Assert.Equal("native move", unknown);
        Assert.Equal("native move", cosmetic);
    }

    private static bool Veto(ref string __result)
    {
        __result = "provider veto";
        return false;
    }

    private static IEnumerable<CodeInstruction> ReplaceEngineMotion(
        IEnumerable<CodeInstruction> _
    ) => [new CodeInstruction(OpCodes.Ldstr, "native move"), new CodeInstruction(OpCodes.Ret)];

    private sealed class DockJourney : IDisposable
    {
        private readonly CleanSystem? _previous = CleanSystem.Instance;
        private readonly DepthGame _game = FakeUnityObject.CreateLive<DepthGame>();
        private readonly ManagedPatchCompilation _compiled = new(Move);
        private readonly ExactPatchScope _foreign = new("tests.dock.foreign");
        private readonly PatchLease? _local;

        internal RobotVac Robot { get; } = FakeUnityObject.CreateLive<RobotVac>();
        internal DepthFixture Dock { get; } = FakeUnityObject.CreateLive<DepthFixture>();

        internal DockJourney()
        {
            Dock.def = new FurnitureDef { id = "robot_vacuum", unit = "robot_vacuum" };
            Robot.dock = Dock;
            Robot.mode = RobotVac.Mode.Docking;
            var cleaner = FakeUnityObject.CreateLive<CleanSystem>();
            FakeUnityObject.SetField(
                cleaner,
                nameof(CleanSystem.robots),
                new List<RobotVac> { Robot }
            );
            FakeUnityObject.SetStaticProperty(
                typeof(CleanSystem),
                nameof(CleanSystem.Instance),
                cleaner
            );
            _foreign.Patch(
                Move,
                transpiler: new HarmonyMethod(
                    typeof(DockDispatchTests),
                    nameof(ReplaceEngineMotion)
                )
            );
            _local = IntersectionJourney.InstallLocal(new NpcRobotAiModule(), Move);
        }

        internal void InstallVeto() =>
            _foreign.Patch(
                Move,
                prefix: new HarmonyMethod(typeof(DockDispatchTests), nameof(Veto))
                {
                    priority = Priority.First,
                }
            );

        internal string MoveFixture() =>
            _compiled.GetWrapper<Func<DepthGame, DepthFixture, PlanPose, bool, string>>()(
                _game,
                Dock,
                default,
                true
            );

        public void Dispose()
        {
            _local?.Dispose();
            _foreign.Dispose();
            _compiled.Dispose();
            FakeUnityObject.SetStaticProperty(
                typeof(CleanSystem),
                nameof(CleanSystem.Instance),
                _previous
            );
        }
    }
}
