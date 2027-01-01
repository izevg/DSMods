using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.ProtonPerf;
using DojinshiShop.ZeroDay.Contexts.VisibilityUi;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using Hshop.Tcg;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class TcgInitDispatchTests
{
    private static readonly MethodInfo Init = AccessTools.DeclaredMethod(
        typeof(TcgGame),
        nameof(TcgGame.OnGameInit)
    );
    private static readonly List<TcgGame> ParentWrites = [];
    private static TcgGame? s_substitution;

    [Theory]
    [InlineData("proton")]
    [InlineData("proton-first")]
    [InlineData("visibility-first")]
    [InlineData("visibility")]
    public void ReinitializationParentsOnlyTheCompletedNewInstance(string order)
    {
        using var journey = new InitJourney(order);

        TcgGame first = journey.Run();
        TcgGame second = journey.Run();

        Assert.NotSame(first, second);
        Assert.Equal(order is "visibility" ? [] : new[] { first, second }, ParentWrites);
        Assert.Equal(order is "proton" ? 17 : 0, first.priceySoldToday);
        Assert.Equal(order is "proton" ? 17 : 0, second.priceySoldToday);
    }

    [Theory]
    [InlineData("proton")]
    [InlineData("proton-first")]
    [InlineData("visibility-first")]
    [InlineData("visibility")]
    public void VetoLeavesThePreviousShopSingletonUntouched(string order)
    {
        using var journey = new InitJourney(order, veto: true);

        TcgGame current = journey.Run();

        Assert.Same(journey.Previous, current);
        Assert.Empty(ParentWrites);
        Assert.Equal(17, current.priceySoldToday);
    }

    [Theory]
    [InlineData("proton")]
    [InlineData("proton-first")]
    [InlineData("visibility-first")]
    [InlineData("visibility")]
    public void SubstituteFromForeignPostfixDoesNotAcquireAParentWrite(string order)
    {
        using var journey = new InitJourney(order);
        journey.Substitute();

        TcgGame current = journey.Run();

        Assert.Same(s_substitution, current);
        Assert.Empty(ParentWrites);
        Assert.Equal(17, current.priceySoldToday);
    }

    private static bool VetoInit() => false;

    private static void SubstituteInstance() => TcgGame.Instance = s_substitution;

    private static bool RecordParent(TcgGame tcg)
    {
        ParentWrites.Add(tcg);
        return false;
    }

    private static GameObject CreateObject(string _) => FakeUnityObject.CreateLive<GameObject>();

    private static TcgGame CreateComponent(GameObject _) => FakeUnityObject.CreateLive<TcgGame>();

    private static void Complete(TcgGame created, ShopGame shop)
    {
        created.game = shop;
        created.collection = new TcgCollection();
        created.priceySoldToday = 17;
        TcgGame.Instance = created;
    }

    private static IEnumerable<CodeInstruction> ReplaceNativeInit(IEnumerable<CodeInstruction> code)
    {
        List<CodeInstruction> body = code.ToList();
        MethodInfo add = AccessTools.DeclaredMethod(
            typeof(GameObject),
            nameof(GameObject.AddComponent),
            Type.EmptyTypes,
            [typeof(TcgGame)]
        );
        int index = body.FindIndex(instruction => instruction.Calls(add));
        Assert.True(index > 0);
        int create = body.FindIndex(instruction =>
            instruction.opcode == OpCodes.Newobj
            && instruction.operand is ConstructorInfo ctor
            && ctor.DeclaringType == typeof(GameObject)
        );
        Assert.InRange(create, 0, index - 1);
        body[create].ReplaceWithCall(CreateObject);
        body[index].ReplaceWithCall(CreateComponent);
        int afterCapture = index + 1;
        while (
            body[afterCapture].opcode == OpCodes.Dup
            && body[afterCapture + 1].operand is MethodInfo { Name: "TrackCreated" }
        )
        {
            afterCapture += 2;
        }
        return body.Take(afterCapture)
            .Concat(
                [
                    new CodeInstruction(OpCodes.Ldarg_0),
                    PatchInstructions.Call(Complete),
                    body.Last(instruction => instruction.opcode == OpCodes.Ret),
                ]
            );
    }

    private sealed class InitJourney : IDisposable
    {
        private readonly TcgGame? _prior = TcgGame.Instance;
        private readonly Dictionary<string, TcgSet> _cache = new(
            TcgSet.cache,
            StringComparer.Ordinal
        );
        private readonly ShopGame _shop = FakeUnityObject.CreateLive<ShopGame>();
        private readonly ExactPatchScope _parent = new("tests.tcg.init-parent");
        private readonly ManagedPatchCompilation _compiled;
        private readonly ExactPatchScope _foreign = new("tests.tcg.init-foreign");
        private readonly Stack<PatchLease> _locals = new();

        internal TcgGame Previous { get; } = FakeUnityObject.CreateLive<TcgGame>();

        internal InitJourney(string order, bool veto = false)
        {
            _shop.state = new GameState
            {
                catalogue = new Catalogue(),
                clock = new GameClock(),
                sales = [],
            };
            Previous.game = _shop;
            Previous.collection = new TcgCollection();
            Previous.priceySoldToday = 17;
            TcgGame.Instance = Previous;
            foreach (string set in TcgSet.Shipped)
            {
                TcgSet.cache[set] = null!;
            }

            _parent.Patch(
                AccessTools.DeclaredMethod(typeof(CardArtPatch), nameof(CardArtPatch.ParentToShop)),
                prefix: new HarmonyMethod(typeof(TcgInitDispatchTests), nameof(RecordParent))
            );
            _compiled = new ManagedPatchCompilation(Init);
            Install(order);
            if (veto)
            {
                _foreign.Patch(
                    Init,
                    prefix: new HarmonyMethod(typeof(TcgInitDispatchTests), nameof(VetoInit))
                    {
                        priority = Priority.First,
                    }
                );
            }
            else
            {
                _foreign.Patch(
                    Init,
                    transpiler: new HarmonyMethod(
                        typeof(TcgInitDispatchTests),
                        nameof(ReplaceNativeInit)
                    )
                    {
                        priority = Priority.Last,
                    }
                );
            }
        }

        private void Install(string order)
        {
            var visibility = new VisibilityUiModule();
            var proton = new ProtonPerfModule();
            if (order is "visibility" or "visibility-first")
            {
                _locals.Push(IntersectionJourney.InstallLocal(visibility, Init)!);
            }

            if (order is not "visibility")
            {
                _locals.Push(IntersectionJourney.InstallLocal(proton, Init)!);
            }

            if (order is "proton-first")
            {
                _locals.Push(IntersectionJourney.InstallLocal(visibility, Init)!);
            }
        }

        internal TcgGame Run()
        {
            _compiled.GetWrapper<Action<ShopGame, SaveData?>>()(_shop, null);
            return TcgGame.Instance;
        }

        internal void Substitute()
        {
            s_substitution = FakeUnityObject.CreateLive<TcgGame>();
            s_substitution.game = _shop;
            s_substitution.collection = new TcgCollection();
            s_substitution.priceySoldToday = 17;
            _foreign.Patch(
                Init,
                postfix: new HarmonyMethod(typeof(TcgInitDispatchTests), nameof(SubstituteInstance))
                {
                    priority = Priority.First,
                }
            );
        }

        public void Dispose()
        {
            _foreign.Dispose();
            while (_locals.TryPop(out PatchLease? lease))
            {
                lease.Dispose();
            }

            _compiled.Dispose();
            _parent.Dispose();
            PromoDisplayPatches.Deactivate();
            TcgGame.Instance = _prior;
            TcgSet.cache.Clear();
            foreach (var item in _cache)
            {
                TcgSet.cache.Add(item.Key, item.Value);
            }

            ParentWrites.Clear();
            s_substitution = null;
        }
    }
}
