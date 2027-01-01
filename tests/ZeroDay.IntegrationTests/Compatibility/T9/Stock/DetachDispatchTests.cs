using System;
using System.Collections.Generic;
using System.Reflection;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.VisibilityUi;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class DetachDispatchTests
{
    private static readonly MethodInfo Detach = AccessTools.DeclaredMethod(
        typeof(SlotPlacer),
        nameof(SlotPlacer.Detach)
    );
    private static DetachScene? s_scene;

    [Fact]
    public void ManagedDetachFinalizerRecoversTheCapturedProductWhenCompactThrows()
    {
        using var holder = new DetachScene("throw");

        var error = Assert.Throws<InvalidOperationException>(holder.Run);

        Assert.Equal("compact interrupted", error.Message);
        holder.AssertReconciled();
    }

    [Fact]
    public void ManagedDetachRestoresTheCapturedRendererAfterAProductSwap()
    {
        using var holder = new DetachScene("swap");

        holder.Run();

        holder.AssertReconciled();
        Assert.NotSame(holder.Member.p, holder.Item.product);
    }

    [Theory]
    [InlineData("veto")]
    [InlineData("null")]
    [InlineData("alternate")]
    public void AProviderVetoWithoutTransitionKeepsTheHiddenNativeMember(string mode)
    {
        using var holder = new DetachScene(mode);

        holder.Run();

        Assert.False(holder.RendererIsVisible);
        Assert.Same(holder.Member, Assert.Single(holder.Batch.members));
        Assert.Same(holder.Member, Assert.Single(holder.Batch.byProduct).Value);
        Assert.DoesNotContain(holder.Batch, StockBatcher.dirty);
    }

    private static bool Veto(ref ShelfItem? it)
    {
        it = s_scene!.Mode switch
        {
            "null" => null,
            "alternate" => FakeUnityObject.CreateLive<ShelfItem>(),
            _ => it,
        };
        return false;
    }

    private static void Compact(ShelfSlot _, float __, ShelfItem item)
    {
        DetachScene current = s_scene!;
        item.product = current.NewProduct;
        if (string.Equals(current.Mode, "throw", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("compact interrupted");
        }
    }

    private static bool NotPacked(ShelfSlot _) => false;

    private static bool IsPlaying() => true;

    private static void Destroy(UnityEngine.Object item) => FakeUnityObject.MarkDestroyed(item);

    private static IEnumerable<CodeInstruction> ShimDetach(IEnumerable<CodeInstruction> incoming)
    {
        MethodInfo compact = AccessTools.DeclaredMethod(
            typeof(SlotPlacer),
            nameof(SlotPlacer.Compact)
        );
        MethodInfo packed = AccessTools.DeclaredMethod(
            typeof(SlotPlacer),
            nameof(SlotPlacer.IsPacked)
        );
        MethodInfo play = AccessTools.DeclaredPropertyGetter(
            typeof(Application),
            nameof(Application.isPlaying)
        );
        MethodInfo destroy = AccessTools.DeclaredMethod(
            typeof(UnityEngine.Object),
            nameof(UnityEngine.Object.Destroy),
            [typeof(UnityEngine.Object)]
        );
        MethodInfo destroyImmediately = AccessTools.DeclaredMethod(
            typeof(UnityEngine.Object),
            nameof(UnityEngine.Object.DestroyImmediate),
            [typeof(UnityEngine.Object)]
        );
        foreach (CodeInstruction instruction in CounterRuntimeHarness.ReplaceUnityCalls(incoming))
        {
            if (instruction.Calls(compact))
            {
                instruction.ReplaceWithCall(Compact);
            }
            else if (instruction.Calls(packed))
            {
                instruction.ReplaceWithCall(NotPacked);
            }
            else if (instruction.Calls(play))
            {
                instruction.ReplaceWithCall(IsPlaying);
            }
            else if (instruction.Calls(destroy) || instruction.Calls(destroyImmediately))
            {
                instruction.ReplaceWithCall(Destroy);
            }

            yield return instruction;
        }
    }

    private sealed class DetachScene : IDisposable
    {
        private readonly CounterRuntimeHarness _unity = new();
        private readonly ExactPatchScope _seams = new("tests.detach.unity");
        private readonly ExactPatchScope _dispatchSeams = new("tests.detach.dispatch");
        private readonly ManagedPatchCompilation _compile;
        private readonly PatchLease _local;
        private readonly MeshRenderer _renderer = FakeUnityObject.CreateLive<MeshRenderer>();
        private readonly ShelfSlot _slot;

        internal string Mode { get; }
        internal ShelfItem Item { get; }
        internal Product NewProduct { get; } = FakeUnityObject.CreateLive<Product>();
        internal StockBatcher.Member Member { get; }
        internal StockBatcher.Batch Batch { get; }
        internal bool RendererIsVisible => _unity.RendererEnabled(_renderer);

        internal DetachScene(string mode)
        {
            Mode = mode;
            s_scene = this;
            var (fixture, parent) = _unity.CreateGameObject();
            var (product, child) = _unity.CreateGameObject();
            _unity.SetParent(child, parent);
            _slot = _unity.AddComponent<ShelfSlot>(fixture);
            Item = _unity.AddComponent<ShelfItem>(product);
            Item.slot = _slot;
            Item.product = _unity.AddComponent<Product>(product);
            _unity.AddRenderer(product, _renderer, default, enabled: false, active: true);
            Member = new StockBatcher.Member
            {
                p = Item.product,
                t = child,
                rs = [_renderer],
                was = [true],
                hidden = true,
            };
            Batch = new StockBatcher.Batch { slot = _slot };
            Batch.members.Add(Member);
            Batch.byProduct.Add(Member.p, Member);
            StockBatcher.batches.Add(_slot, Batch);
            InstallCallbackSeams();
            _compile = new ManagedPatchCompilation(Detach);
            _dispatchSeams.Patch(
                Detach,
                transpiler: new HarmonyMethod(typeof(DetachDispatchTests), nameof(ShimDetach)),
                prefix: mode is "veto" or "null" or "alternate"
                    ? new HarmonyMethod(typeof(DetachDispatchTests), nameof(Veto))
                    {
                        priority = Priority.Last,
                    }
                    : null
            );
            _local = VisibilityPatchFixture.Install(Detach);
        }

        private void InstallCallbackSeams()
        {
            Type callback = typeof(ScreenPatches.Detach);
            foreach (
                string method in new[]
                {
                    nameof(ScreenPatches.Detach.Before),
                    "FindMember",
                    "Reconcile",
                    "ShowOwnedRenderers",
                }
            )
            {
                _seams.Patch(
                    AccessTools.DeclaredMethod(callback, method),
                    transpiler: new HarmonyMethod(
                        typeof(CounterRuntimeHarness),
                        nameof(CounterRuntimeHarness.ReplaceUnityCalls)
                    )
                );
            }
        }

        internal void Run() => _compile.GetWrapper<Action<ShelfItem>>()(Item);

        internal void AssertReconciled()
        {
            Assert.Null(Item.slot);
            Assert.True(RendererIsVisible);
            Assert.Empty(Batch.members);
            Assert.Empty(Batch.byProduct);
            Assert.Contains(Batch, StockBatcher.dirty);
        }

        public void Dispose()
        {
            _local.Dispose();
            _dispatchSeams.Dispose();
            _compile.Dispose();
            _seams.Dispose();
            StockBatcher.dirty.Remove(Batch);
            StockBatcher.batches.Remove(_slot);
            s_scene = null;
            _unity.Dispose();
        }
    }
}
