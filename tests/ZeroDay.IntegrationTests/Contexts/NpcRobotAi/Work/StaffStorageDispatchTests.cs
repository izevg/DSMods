using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.NpcRobotAi;
using HarmonyLib;
using Hshop.Game;
using Hshop.Game.Depth;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class StaffStorageDispatchTests
{
    private const string Id = "staff-return-copy";
    private static readonly MethodInfo Return = AccessTools.DeclaredMethod(
        typeof(DepthGame),
        nameof(DepthGame.ReturnToStorage)
    );
    private static readonly MethodInfo Spawn = AccessTools.DeclaredMethod(
        typeof(ShopWorld),
        nameof(ShopWorld.SpawnBox)
    );
    private static StorageJourney? s_current;

    [Fact]
    public void VetoWithUnrelatedStockPreservesEveryCarriedCopy()
    {
        using var journey = new StorageJourney();
        journey.Veto();

        Assert.False(StaffCarryReturn.Settle(journey.Staff));

        Assert.Equal(3, journey.Staff.carrying);
        Assert.Equal(3, journey.Unrelated.contents.count);
        Assert.Equal(7, journey.Destination.contents.count);
    }

    [Fact]
    public void AThrowAfterAProvenPartialExistingBoxCreditKeepsTheBalanceAndPreventsRetry()
    {
        using var journey = new StorageJourney();
        journey.ThrowAfterTransfer();

        var error = Assert.Throws<InvalidOperationException>(() =>
            StaffCarryReturn.Settle(journey.Staff)
        );

        Assert.Equal("storage callback", error.Message);
        Assert.Equal(2, journey.Staff.carrying);
        Assert.Equal(8, journey.Destination.contents.count);
        Assert.Equal(10, journey.Staff.carrying + journey.Destination.contents.count);
        Assert.False(StaffCarryReturn.Settle(journey.Staff));
        Assert.Equal(8, journey.Destination.contents.count);
    }

    [Fact]
    public void AThrowBeforeTheDestinationReturnsQuarantinesAnUnattributedBalance()
    {
        using var journey = new StorageJourney();
        journey.ThrowBeforeReturning();

        var error = Assert.Throws<InvalidOperationException>(() =>
            StaffCarryReturn.Settle(journey.Staff)
        );

        Assert.Equal("storage callback", error.Message);
        Assert.Equal(0, journey.Staff.carrying);
        Assert.Equal(8, journey.Destination.contents.count);
        Assert.False(StaffCarryReturn.Settle(journey.Staff));
        Assert.Equal(8, journey.Destination.contents.count);
    }

    private static void CreditAndInterrupt()
    {
        s_current!.Destination.contents.count++;
        Interrupt();
    }

    private static bool VetoWithOtherBox(ref StockBox? __result)
    {
        StockBox.Live.Add(s_current!.Unrelated);
        __result = null;
        return false;
    }

    private static bool CreditOneCopy(ref StockBox __result)
    {
        StockBox destination = s_current!.Destination;
        destination.contents.count++;
        __result = destination;
        return false;
    }

    private static void Interrupt() => throw new InvalidOperationException("storage callback");

    private static ShopWorld GetWorld() => s_current!.World;

    private static BoxContents Contents(string id, int count) =>
        new()
        {
            productId = id,
            count = count,
            opened = true,
        };

    private static Quaternion Facing() => Quaternion.identity;

    private static IEnumerable<CodeInstruction> KeepNativeStorageCall(
        IEnumerable<CodeInstruction> incoming
    )
    {
        MethodInfo? routed = AccessTools.DeclaredMethod(typeof(StaffCarryReturn), "SpawnTracked");
        CodeInstruction call = incoming.First(instruction =>
            instruction.Calls(Spawn) || instruction.Calls(routed)
        );
        return
        [
            PatchInstructions.Call(GetWorld),
            new(OpCodes.Ldarg_1),
            new(OpCodes.Ldarg_2),
            PatchInstructions.Call(Contents),
            new(OpCodes.Ldarg_3),
            PatchInstructions.Call(Facing),
            new(call.opcode, call.operand),
            new(OpCodes.Ret),
        ];
    }

    private sealed class StorageJourney : IDisposable
    {
        private readonly ExactPatchScope _native = new("tests.staff.storage-native");
        private readonly ExactPatchScope _provider = new("tests.staff.storage-provider");
        private readonly PatchLease? _local;

        internal ShopWorld World { get; } =
            (ShopWorld)
                System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(
                    typeof(ShopWorld)
                );
        internal StaffAgent Staff { get; } = FakeUnityObject.CreateLive<StaffAgent>();
        internal StockBox Destination { get; } = FakeUnityObject.CreateLive<StockBox>();
        internal StockBox Unrelated { get; } = FakeUnityObject.CreateLive<StockBox>();

        internal StorageJourney()
        {
            s_current = this;
            var shop = FakeUnityObject.CreateLive<ShopGame>();
            shop.world = World;
            Staff.d = FakeUnityObject.CreateLive<DepthGame>();
            Staff.d.g = shop;
            Staff.task = new RestockTask { productId = Id, qty = 3 };
            Staff.carrying = 3;
            Staff.hasFrom = true;
            Destination.contents = Contents(Id, 7);
            Unrelated.contents = Contents(Id, 3);
            StockBox.Live.Add(Destination);
            _native.Patch(
                Return,
                transpiler: new HarmonyMethod(
                    typeof(StaffStorageDispatchTests),
                    nameof(KeepNativeStorageCall)
                )
                {
                    priority = Priority.Last,
                }
            );
            _local = IntersectionJourney.InstallLocal(new NpcRobotAiModule(), Return);
        }

        internal void Veto() =>
            _provider.Patch(
                Return,
                prefix: new HarmonyMethod(
                    typeof(StaffStorageDispatchTests),
                    nameof(VetoWithOtherBox)
                )
            );

        internal void ThrowAfterTransfer()
        {
            _provider.Patch(
                Spawn,
                prefix: new HarmonyMethod(typeof(StaffStorageDispatchTests), nameof(CreditOneCopy))
            );
            _provider.Patch(
                Return,
                postfix: new HarmonyMethod(typeof(StaffStorageDispatchTests), nameof(Interrupt))
            );
        }

        internal void ThrowBeforeReturning() =>
            _provider.Patch(
                Spawn,
                prefix: new HarmonyMethod(
                    typeof(StaffStorageDispatchTests),
                    nameof(CreditAndInterrupt)
                )
            );

        public void Dispose()
        {
            _provider.Dispose();
            _native.Dispose();
            _local?.Dispose();
            StockBox.Live.Remove(Destination);
            StockBox.Live.Remove(Unrelated);
            s_current = null;
        }
    }
}
