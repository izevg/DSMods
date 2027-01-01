using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.NpcRobotAi;
using DojinshiShop.ZeroDay.Contexts.VisibilityUi;
using HarmonyLib;
using Hshop.Game;
using Hshop.Game.Cleaning;
using Hshop.Game.Depth;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class CleanAttachDispatchTests
{
    private static readonly MethodInfo AttachMethod = AccessTools.DeclaredMethod(
        typeof(CleanSystem),
        nameof(CleanSystem.Attach)
    );
    private static readonly List<string> Operations = [];

    [Fact]
    public void LoadPolicyBeforeNavigationReadsTheSessionBeforeWarming()
    {
        using var journey = new AttachJourney(visibilityFirst: true);
        journey.Attach();

        Assert.Equal(["load", "warm"], Operations);
    }

    [Fact]
    public void NavigationBeforeLoadPolicyReadsTheSessionBeforeWarming()
    {
        using var journey = new AttachJourney(visibilityFirst: false);
        journey.Attach();

        Assert.Equal(["load", "warm"], Operations);
    }

    [Fact]
    public void RemovingVisibilityPreservesTheNavigationPostfixAndNativeLoadDecision()
    {
        using var journey = new AttachJourney(visibilityFirst: true);
        journey.Visibility.Dispose();

        journey.Attach();

        Assert.Equal(["warm"], Operations);
    }

    [Fact]
    public void RemovingNavigationPreservesTheSessionLoadDecision()
    {
        using var journey = new AttachJourney(visibilityFirst: false);
        journey.Navigation.Dispose();

        journey.Attach();

        Assert.Equal(["load"], Operations);
    }

    private static void AttachObjects(CleanSystem system, ShopGame shop, DepthGame depth)
    {
        system.g = shop;
        system.d = depth;
        system.root = FakeUnityObject.CreateLive<Transform>();
        FakeUnityObject.SetField(
            system,
            nameof(CleanSystem.grids),
            new Dictionary<string, DirtGrid>(StringComparer.Ordinal)
        );
        CleanSystem.Instance = system;
    }

    private static CleanState? ReadSave(CleanSystem _)
    {
        Operations.Add("load");
        return null;
    }

    private static bool Warm(CleanSystem clean)
    {
        Assert.Same(clean, CleanSystem.Instance);
        Assert.NotNull(clean.root);
        Assert.NotNull(clean.grids);
        Operations.Add("warm");
        return false;
    }

    private static IEnumerable<CodeInstruction> KeepLoadDecision(
        IEnumerable<CodeInstruction> instructions
    )
    {
        var body = instructions.ToList();
        MethodInfo save = AccessTools.DeclaredMethod(typeof(CleanSystem), "ReadSave");
        MethodInfo policy = AccessTools.DeclaredMethod(
            typeof(LoadPatches.Detect),
            nameof(LoadPatches.Detect.WasLoaded)
        );
        FieldInfo shop = AccessTools.DeclaredField(typeof(CleanSystem), nameof(CleanSystem.g));
        FieldInfo log = AccessTools.DeclaredField(typeof(ShopGame), nameof(ShopGame.log));
        int start =
            body.FindIndex(instruction => instruction.LoadsField(log) || instruction.Calls(policy))
            - 2;
        int end = body.FindIndex(instruction => instruction.Calls(save));
        Assert.True(start >= 0 && body[start + 1].LoadsField(shop) && end > start);
        body[end].ReplaceWithCall(ReadSave);
        CodeInstruction join = body[end + 1];
        join.opcode = OpCodes.Pop;
        join.operand = null;
        return
        [
            new(OpCodes.Ldarg_0),
            new(OpCodes.Ldarg_1),
            new(OpCodes.Ldarg_2),
            PatchInstructions.Call(AttachObjects),
            .. body.Skip(start).Take(end - start + 2),
            new(OpCodes.Ret),
        ];
    }

    private sealed class AttachJourney : IDisposable
    {
        private readonly CleanSystem? _previous = CleanSystem.Instance;
        private readonly ShopGame _shop = FakeUnityObject.CreateLive<ShopGame>();
        private readonly CleanSystem _system = FakeUnityObject.CreateLive<CleanSystem>();
        private readonly DepthGame _depth = FakeUnityObject.CreateLive<DepthGame>();
        private readonly ExactPatchScope _engine = new("tests.attach.warm-seam");
        private readonly ExactPatchScope _native = new("tests.attach.world-seam");
        private readonly ManagedPatchCompilation _compiled;

        internal PatchLease Visibility { get; }
        internal PatchLease Navigation { get; }

        internal AttachJourney(bool visibilityFirst)
        {
            FakeUnityObject.SetField(_shop, nameof(ShopGame.log), new List<(float, string)>());
            LoadPatches.Init.Before(_shop, new SaveData());
            _engine.Patch(
                AccessTools.DeclaredMethod(
                    typeof(RobotFloorMap),
                    nameof(RobotFloorMap.WarmAllFloors)
                ),
                prefix: new HarmonyMethod(typeof(CleanAttachDispatchTests), nameof(Warm))
            );
            _compiled = new ManagedPatchCompilation(AttachMethod);
            if (visibilityFirst)
            {
                Visibility = IntersectionJourney.InstallLocal(
                    new VisibilityUiModule(),
                    AttachMethod
                )!;
                Navigation = IntersectionJourney.InstallLocal(
                    new NpcRobotAiModule(),
                    AttachMethod
                )!;
            }
            else
            {
                Navigation = IntersectionJourney.InstallLocal(
                    new NpcRobotAiModule(),
                    AttachMethod
                )!;
                Visibility = IntersectionJourney.InstallLocal(
                    new VisibilityUiModule(),
                    AttachMethod
                )!;
            }

            _native.Patch(
                AttachMethod,
                transpiler: new HarmonyMethod(
                    typeof(CleanAttachDispatchTests),
                    nameof(KeepLoadDecision)
                )
                {
                    priority = Priority.Last,
                }
            );
        }

        internal void Attach() =>
            _compiled.GetWrapper<Action<CleanSystem, ShopGame, DepthGame>>()(
                _system,
                _shop,
                _depth
            );

        public void Dispose()
        {
            _native.Dispose();
            Navigation.Dispose();
            Visibility.Dispose();
            _compiled.Dispose();
            _engine.Dispose();
            LoadPatches.Destroy.After(_shop);
            CleanSystem.Instance = _previous;
            Operations.Clear();
        }
    }
}
