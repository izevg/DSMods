using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using HarmonyLib;
using Hshop.Game.Cleaning;
using Hshop.Game.Depth;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class CleaningOrderContractTests
{
    private static readonly MethodInfo Delivery = AccessTools.DeclaredMethod(
        typeof(CleanSystem),
        nameof(CleanSystem.DeliverMops)
    );

    [Fact]
    public void ShippingDeliveryConsumesOneBoxAndLeavesTheOtherPaidOrderQueued()
    {
        CleanSystem clean = WithPaidMops();
        FixtureRecord undelivered = clean.d.data.fixtures[0];
        using var engine = new ExactPatchScope("tests.cleaning.mop-engine");
        engine.Patch(
            Delivery,
            transpiler: new HarmonyMethod(
                typeof(CleaningOrderContractTests),
                nameof(ReplaceMopEngineCalls)
            )
        );
        using PatchLease installed = VisibilityPatchFixture.Install(Delivery);

        clean.DeliverMops();

        Assert.True(clean.mop != null);
        Assert.Same(undelivered, Assert.Single(clean.d.data.fixtures));
    }

    [Fact]
    public void ShippingDeliveryKeepsPaidOrdersWhileTheExistingMopIsLive()
    {
        CleanSystem clean = WithPaidMops();
        Mop mop = FakeUnityObject.CreateLive<Mop>();
        clean.mop = mop;
        FixtureRecord[] orders = clean.d.data.fixtures.ToArray();
        using PatchLease installed = VisibilityPatchFixture.Install(Delivery);

        clean.DeliverMops();

        Assert.Same(mop, clean.mop);
        Assert.Equal(orders, clean.d.data.fixtures);
    }

    [Fact]
    public void ShippingRefusalBlocksADuplicateMopWhileItsFirstOrderIsBoxed()
    {
        CleanSystem clean = WithPaidMops();
        var mop = new FurnitureDef { id = "mop" };
        using PatchLease installed = VisibilityPatchFixture.Install(
            AccessTools.DeclaredMethod(typeof(CleanSystem), nameof(CleanSystem.Refuse))
        );

        var refusal = clean.Refuse(mop);

        Assert.NotNull(refusal);
    }

    private static CleanSystem WithPaidMops()
    {
        CleanSystem clean = FakeUnityObject.CreateLive<CleanSystem>();
        clean.cfg = FakeUnityObject.CreateLive<CleanConfig>();
        clean.root = FakeUnityObject.CreateLive<Transform>();
        clean.state = new CleanState();
        clean.d = FakeUnityObject.CreateLive<DepthGame>();
        clean.d.data = new DepthData();
        clean.d.data.fixtures.AddRange(
            [
                new()
                {
                    id = "fx_mop_1",
                    defId = "mop",
                    status = FixtureStatus.Boxed,
                },
                new()
                {
                    id = "fx_mop_2",
                    defId = "mop",
                    status = FixtureStatus.Boxed,
                },
            ]
        );
        return clean;
    }

    private static IEnumerable<CodeInstruction> ReplaceMopEngineCalls(
        IEnumerable<CodeInstruction> source
    ) =>
        source.Select(instruction =>
        {
            string? stub = instruction.operand is MethodInfo method
                ? (method.DeclaringType, method.Name) switch
                {
                    ({ } owner, nameof(Mop.Build)) when owner == typeof(Mop) => nameof(BuildMop),
                    ({ } owner, "get_MopParent") when owner == typeof(CleanSystem) => nameof(
                        MopParent
                    ),
                    ({ } owner, "HomeMop") when owner == typeof(CleanSystem) => nameof(PlaceMop),
                    _ => null,
                }
                : null;
            return stub is null
                ? instruction
                : new CodeInstruction(instruction)
                {
                    opcode = OpCodes.Call,
                    operand = AccessTools.DeclaredMethod(typeof(CleaningOrderContractTests), stub),
                };
        });

    private static Mop BuildMop(CleanConfig config, Transform parent) =>
        config is not null && parent != null
            ? FakeUnityObject.CreateLive<Mop>()
            : throw new InvalidOperationException("Mop construction requires a parent and config.");

    private static Transform MopParent(CleanSystem clean) => clean.root;

    private static void PlaceMop(CleanSystem clean)
    {
        if (clean.mop == null)
        {
            throw new InvalidOperationException("A placed mop must be live.");
        }
    }
}
