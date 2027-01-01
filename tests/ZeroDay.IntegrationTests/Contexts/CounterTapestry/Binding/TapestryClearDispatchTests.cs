using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;
using DojinshiShop.ZeroDay.Contexts.CounterTapestry;
using DojinshiShop.ZeroDay.Contexts.CounterTapestry.Application;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class TapestryClearDispatchTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NativeSoldClearReleasesItsLeaseAfterTheCoverChanges(bool layout)
    {
        using var journey = new ClearJourney(layout);
        journey.Product.data.cover = FakeUnityObject.CreateLive<Texture2D>();
        Assert.False(
            CounterTapestryVisual.IsStaged(journey.Product, journey.Owner, journey.Owner.Session)
        );
        Assert.True(
            CounterTapestryVisual.Owns(journey.Product, journey.Owner, journey.Owner.Session)
        );

        journey.Close(journey.Owner);

        Assert.Equal(1, journey.Releases);
        Assert.Null(journey.Owner.Session);
        Assert.Empty(journey.Owner.items);
    }

    [Fact]
    public void NestedRegisterClearCannotReleaseTheOuterSessionsRoll()
    {
        using var journey = new ClearJourney(layout: true);
        Register nested = journey.MakeRegister();
        Assert.False(CounterTapestryVisual.IsStaged(journey.Product, nested, nested.Session));

        journey.Close(nested);

        Assert.Equal(0, journey.Releases);
        Assert.Null(nested.Session);
        Assert.True(
            CounterTapestryVisual.Owns(journey.Product, journey.Owner, journey.Owner.Session)
        );
    }

    private static readonly MethodInfo Target = AccessTools.DeclaredMethod(
        typeof(Register),
        nameof(Register.Clear),
        [typeof(bool), typeof(bool)]
    );

    private static void DeferredDestroy(UnityEngine.Object _) { }

    private static CashDrawer? ReadDrawer(Register _) => null;

    private static void Hand(Register _) { }

    private static IEnumerable<CodeInstruction> ClearEngineCalls(
        IEnumerable<CodeInstruction> incoming
    )
    {
        foreach (CodeInstruction instruction in CounterRuntimeHarness.ReplaceUnityCalls(incoming))
        {
            if (instruction.operand is MethodInfo method)
            {
                string? replacement = (method.DeclaringType?.Name, method.Name) switch
                {
                    (nameof(CounterMove), nameof(CounterMove.Stop)) => nameof(
                        CounterRuntimeHarness.InvokeCounterMoveStop
                    ),
                    (nameof(GameUtil), nameof(GameUtil.Kill)) => nameof(DeferredDestroy),
                    (nameof(UnityEngine.Object), nameof(UnityEngine.Object.DestroyImmediate)) =>
                        nameof(DeferredDestroy),
                    (nameof(Register), "get_Drawer") => nameof(ReadDrawer),
                    (nameof(Register), nameof(Register.LowerHand)) => nameof(Hand),
                    _ => null,
                };
                if (replacement is not null)
                {
                    Type owner =
                        method.DeclaringType == typeof(CounterMove)
                            ? typeof(CounterRuntimeHarness)
                            : typeof(TapestryClearDispatchTests);
                    instruction.opcode = System.Reflection.Emit.OpCodes.Call;
                    instruction.operand = AccessTools.DeclaredMethod(owner, replacement);
                }
            }

            yield return instruction;
        }
    }

    [SuppressMessage(
        "Usage",
        "CA2213",
        Justification = "The aggregate teardown scope owns the scene fixture from acquisition."
    )]
    private sealed class ClearJourney : IDisposable
    {
        private readonly TeardownScope _scope = new();
        private readonly CountingPort _port = new();
        private readonly Action<Register, bool, bool> _clear;
        private readonly CounterRuntimeHarness _scene;
        private readonly CheckoutSession _session;
        private readonly GameObject _object;

        internal Product Product { get; }
        internal Register Owner { get; }
        internal int Releases => _port.Releases;

        internal ClearJourney(bool layout)
        {
            try
            {
                _scene = new CounterRuntimeHarness();
                _scope.Register(_scene.Dispose);
                _object = _scene.CreateGameObject().Go;
                Product = _scene.AddComponent<Product>(_object);
                Product.data = FakeUnityObject.CreateLive<ProductData>();
                Product.data.format = Product.format = ProductFormat.Tapestry;
                Product.data.cover = FakeUnityObject.CreateLive<Texture2D>();
                Product.frontUV = new Vector4(0, 0, 1, 1);
                Owner = MakeRegister();
                _session = Owner.Session;
                StageVisual();
                _clear = Install(layout);
            }
            catch
            {
                _scope.Dispose();
                throw;
            }
        }

        private void StageVisual()
        {
            var lease = new TapestryLease(_port, (0, 0, 1, 1));
            _scope.Register(lease.Dispose);
            _scope.Register(() =>
                CounterTapestryVisual.RestoreUnrolledVisual(Product, Owner, _session)
            );
            Type visual = typeof(CounterTapestryVisual);
            Type state = AccessTools.Inner(visual, "StagedRoll");
            object staged = Activator.CreateInstance(
                state,
                Owner,
                _session,
                Product.data,
                Product.data.cover,
                Product.data.skin,
                Product.frontUV,
                lease,
                (Func<bool>)(static () => true)
            )!;
            object table = AccessTools.DeclaredField(visual, "Rolls").GetValue(null)!;
            object epoch = AccessTools.DeclaredField(visual, "s_epoch").GetValue(null)!;
            AccessTools
                .DeclaredMethod(table.GetType(), "Add")
                .Invoke(table, [Product, epoch, staged]);
        }

        [SuppressMessage(
            "Reliability",
            "CA2000",
            Justification = "Both patch scopes are registered immediately with the aggregate teardown."
        )]
        private Action<Register, bool, bool> Install(bool layout)
        {
            var compiled = new ManagedPatchCompilation(Target);
            _scope.Register(compiled.Dispose);
            var native = new ExactPatchScope("tests.tapestry.clear-engine");
            _scope.Register(native.Dispose);
            native.Patch(
                Target,
                transpiler: new HarmonyMethod(
                    typeof(TapestryClearDispatchTests),
                    nameof(ClearEngineCalls)
                )
            );
            PatchLease? roll = IntersectionJourney.InstallLocal(
                new CounterTapestryModule(),
                Target
            );
            Assert.NotNull(roll);
            _scope.Register(roll.Dispose);
            if (layout)
            {
                PatchLease? goods = IntersectionJourney.InstallLocal(
                    new CounterGoodsLayoutModule(),
                    Target
                );
                Assert.NotNull(goods);
                _scope.Register(goods.Dispose);
            }
            return compiled.GetWrapper<Action<Register, bool, bool>>();
        }

        internal Register MakeRegister()
        {
            var register = (Register)RuntimeHelpers.GetUninitializedObject(typeof(Register));
            var item = _scene.AddComponent<CounterItem>(_object);
            item.product = Product;
            item.register = register;
            FakeUnityObject.SetField(
                register,
                nameof(Register.items),
                new List<CounterItem> { item }
            );
            FakeUnityObject.SetField(register, "<Session>k__BackingField", new CheckoutSession());
            FakeUnityObject.SetField(register, nameof(Register.ChangeHistory), new List<int>());
            FakeUnityObject.SetField(register, nameof(Register.tenderPile), new List<GameObject>());
            FakeUnityObject.SetField(register, nameof(Register.changePile), new List<GameObject>());
            return register;
        }

        internal void Close(Register register) => _clear(register, true, false);

        public void Dispose() => _scope.Dispose();
    }

    private sealed class CountingPort : ITapestryRenderPort
    {
        internal int Releases { get; private set; }

        public IDisposable Bind((int U0, int V0, int U1, int V1) frontUv)
        {
            Assert.Equal((0, 0, 10_000, 10_000), frontUv);
            return new Binding(this);
        }

        private sealed class Binding(CountingPort owner) : IDisposable
        {
            public void Dispose() => owner.Releases++;
        }
    }
}
