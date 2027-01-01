using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.CounterTapestry;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class RolledColliderTests
{
    private static readonly Bounds Flat = new(
        new Vector3(0f, 0.34f, -0.005f),
        new Vector3(0.51f, 0.68f, 0.01f)
    );
    private static readonly Bounds Roll = new(
        new Vector3(0f, 0.022f, -0.022f),
        new Vector3(0.51f, 0.044f, 0.044f)
    );
    private static Bounds s_collider;
    private static bool s_failSize;

    [Fact]
    public void ParentColliderRestoresIndependentlyOfTheReparentedRollRenderer()
    {
        using var journey = new ColliderJourney();
        journey.StageRoll();
        Transform foreignParent = journey.ReparentRoll();

        journey.Release();

        Assert.Equal(Flat, s_collider);
        Assert.True(journey.OriginalEnabled);
        Assert.True(journey.RolledObjectActive);
        Assert.Same(foreignParent, journey.RolledParent);
    }

    [Fact]
    public void FirstColliderWriteRollsBackWhenTheSizeSetterFails()
    {
        using var journey = new ColliderJourney();
        s_failSize = true;

        var fault = Assert.Throws<InvalidOperationException>(journey.StageRoll);

        Assert.Equal("box size write", fault.Message);
        Assert.Equal(Roll.center, s_collider.center);
        Assert.Equal(Flat.size, s_collider.size);
        journey.Release();
        Assert.Equal(Flat, s_collider);
    }

    [Fact]
    public void ScaledB2ProductDeclinesBeforeAcquiringAnyVisualOrCollider()
    {
        using var scene = new CounterRuntimeHarness();
        Product product = scene.AddComponent<Product>(scene.CreateGameObject().Go);
        product.format = ProductFormat.Tapestry;
        product.frontUV = new Vector4(0, 0, 1, 1);
        using var seams = new ExactPatchScope("tests.tapestry.scaled-model");
        var stage = AccessTools.DeclaredMethod(
            typeof(CounterTapestryVisual),
            nameof(CounterTapestryVisual.TryApplyRolledVisual)
        );
        seams.Patch(
            stage,
            transpiler: new HarmonyMethod(typeof(RolledColliderTests), nameof(ReplaceScale))
        );
        var register = (Register)RuntimeHelpers.GetUninitializedObject(typeof(Register));

        bool staged = CounterTapestryVisual.TryApplyRolledVisual(
            product,
            register,
            new CheckoutSession()
        );

        Assert.False(staged);
    }

    private static Vector3 Center(BoxCollider _) => s_collider.center;

    private static Vector3 Size(BoxCollider _) => s_collider.size;

    private static void SetCenter(BoxCollider _, Vector3 value) => s_collider.center = value;

    private static void SetSize(BoxCollider _, Vector3 value)
    {
        if (s_failSize)
        {
            s_failSize = false;
            throw new InvalidOperationException("box size write");
        }

        s_collider.size = value;
    }

    private static Vector3 Scale(Transform _) => Vector3.one * 2f;

    private static IEnumerable<CodeInstruction> ReplaceScale(IEnumerable<CodeInstruction> input) =>
        CounterRuntimeHarness.ReplaceUnityCalls(ReplaceScaleCall(input));

    private static IEnumerable<CodeInstruction> ReplaceScaleCall(IEnumerable<CodeInstruction> input)
    {
        MethodInfo scale = AccessTools.DeclaredPropertyGetter(
            typeof(Transform),
            nameof(Transform.lossyScale)
        );
        foreach (CodeInstruction instruction in input)
        {
            if (instruction.Calls(scale))
                instruction.ReplaceWithCall(Scale);
            yield return instruction;
        }
    }

    private static IEnumerable<CodeInstruction> ReplaceCollider(
        IEnumerable<CodeInstruction> input
    ) => CounterRuntimeHarness.ReplaceUnityCalls(ReplaceColliderCalls(input));

    private static IEnumerable<CodeInstruction> ReplaceColliderCalls(
        IEnumerable<CodeInstruction> input
    )
    {
        foreach (CodeInstruction instruction in input)
        {
            if (
                instruction.operand is MethodInfo method
                && method.DeclaringType == typeof(BoxCollider)
            )
            {
                string? replacement = method.Name switch
                {
                    "get_center" => nameof(Center),
                    "get_size" => nameof(Size),
                    "set_center" => nameof(SetCenter),
                    "set_size" => nameof(SetSize),
                    _ => null,
                };
                if (replacement is not null)
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.DeclaredMethod(
                        typeof(RolledColliderTests),
                        replacement
                    );
                }
            }

            yield return instruction;
        }
    }

    private sealed class ColliderJourney : IDisposable
    {
        private readonly CounterRuntimeHarness _scene = new();
        private readonly ExactPatchScope _seams = new("tests.tapestry.collider");
        private readonly GameObject _rolledObject;
        private readonly MeshRenderer _rolled;
        private readonly Transform _rolledTransform;
        private readonly MeshRenderer _original;
        private readonly RolledTapestryState _state;
        private readonly Action<RolledTapestryState, Bounds> _bindCollider;

        internal ColliderJourney()
        {
            s_collider = Flat;
            s_failSize = false;
            var (go, transform) = _scene.CreateGameObject();
            Product product = _scene.AddComponent<Product>(go);
            var box = _scene.AddComponent<BoxCollider>(go);
            _original = FakeUnityObject.CreateLive<MeshRenderer>();
            _scene.AddRenderer(go, _original, Flat, enabled: true, active: true);
            (_rolledObject, _rolledTransform) = _scene.CreateGameObject();
            _scene.SetParent(_rolledTransform, transform);
            _rolled = FakeUnityObject.CreateLive<MeshRenderer>();
            _scene.AddRenderer(_rolledObject, _rolled, Roll, enabled: true, active: true);
            try
            {
                _bindCollider = ConfigureSeams();
                _state = new RolledTapestryState(product, [_original], box);
            }
            catch
            {
                _seams.Dispose();
                _scene.Dispose();
                throw;
            }
        }

        internal bool OriginalEnabled => _scene.RendererEnabled(_original);
        internal bool RolledObjectActive => _scene.IsActive(_rolledObject);
        internal Transform? RolledParent => _scene.ParentOf(_rolledTransform);

        private Action<RolledTapestryState, Bounds> ConfigureSeams()
        {
            Type state = typeof(RolledTapestryState);
            var unity = new HarmonyMethod(
                typeof(CounterRuntimeHarness),
                nameof(CounterRuntimeHarness.ReplaceUnityCalls)
            );
            var collider = new HarmonyMethod(typeof(RolledColliderTests), nameof(ReplaceCollider));
            _seams.Patch(
                AccessTools.DeclaredConstructor(
                    state,
                    [typeof(Product), typeof(Renderer[]), typeof(BoxCollider)]
                ),
                transpiler: unity
            );
            _seams.Patch(
                AccessTools.DeclaredMethod(state, nameof(RolledTapestryState.UseRolledGeometry)),
                transpiler: unity
            );
            _seams.Patch(AccessTools.DeclaredMethod(state, "RestoreRenderer"), transpiler: unity);
            MethodInfo bind = AccessTools.DeclaredMethod(state, "BindCollider");
            MethodInfo restore = state
                .GetNestedTypes(BindingFlags.NonPublic)
                .SelectMany(static type =>
                    type.GetMethods(
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public
                    )
                )
                .Single(static method =>
                    method.Name.StartsWith("<BindCollider>b__", StringComparison.Ordinal)
                );
            _seams.Patch(restore, transpiler: collider);
            _seams.Patch(bind, transpiler: collider);
            return bind.CreateDelegate<Action<RolledTapestryState, Bounds>>();
        }

        internal void StageRoll()
        {
            _bindCollider(_state, Roll);
            _state.UseRolledGeometry(_rolled);
        }

        internal Transform ReparentRoll()
        {
            Transform parent = _scene.CreateGameObject().Transform;
            _scene.SetParent(_rolledTransform, parent);
            return parent;
        }

        internal void Release() => _state.Dispose();

        public void Dispose()
        {
            _state.Dispose();
            _seams.Dispose();
            _scene.Dispose();
        }
    }
}
