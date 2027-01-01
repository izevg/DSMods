using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Metrics;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.ProtonPerf;
using HarmonyLib;
using Hshop.Game;
using Hshop.UI.ViewModels;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class RegisterHotPathIntegrationTests
{
    private delegate void Pick(
        RegisterMode mode,
        Vector2 point,
        out CounterItem? item,
        out string? prop
    );

    [Fact]
    public void ForeignNextItemBodyRetainsItsPredicateAndSkipsAnInvalidLine()
    {
        CounterItem valid = Item(0, 1f);
        RegisterMode mode = Checkout([Item(100, 5f), valid], [new()]);
        MethodInfo target = AccessTools.DeclaredPropertyGetter(
            typeof(RegisterMode),
            nameof(RegisterMode.NextItem)
        );
        MethodInfo predicate = Assert.Single(
            AccessTools.GetDeclaredMethods(typeof(RegisterMode)),
            method =>
                method.Name.StartsWith("<get_NextItem>b__", StringComparison.Ordinal)
                && method.ReturnType == typeof(bool)
        );
        using var edit = new ExactPatchScope("tests.register.predicate.foreign");
        edit.Patch(
            predicate,
            transpiler: new HarmonyMethod(
                typeof(RegisterHotPathIntegrationTests),
                nameof(PadScannedLoad)
            )
        );
        using var hooks = new ExactPatchScope("tests.register.predicate");
        hooks.Patch(
            predicate,
            transpiler: new HarmonyMethod(typeof(RegisterHotPathPatch), "GuardScannedLines")
        );
        using var compiled = new ManagedPatchCompilation(target);
        using var foreign = new ExactPatchScope("tests.register.next.foreign");
        foreign.Patch(
            target,
            transpiler: new HarmonyMethod(typeof(RegisterHotPathIntegrationTests), nameof(AddNop))
        );
        using var local = IntersectionJourney.InstallLocal(new ProtonPerfModule(), target);

        CounterItem? picked = compiled.GetWrapper<Func<RegisterMode, CounterItem?>>()(mode);

        Assert.Same(valid, picked);
    }

    [Fact]
    public void ReleasingAnInvalidPressedLineDoesNotAttemptToScanOrMoveIt()
    {
        CounterItem invalid = Item(8, 1f);
        RegisterMode mode = Checkout([invalid], [new()]);
        mode.pressItem = invalid;
        MethodInfo end = AccessTools.DeclaredMethod(
            typeof(RegisterMode),
            nameof(RegisterMode.EndPress)
        );
        using var compiled = new ManagedPatchCompilation(end);
        using var local = IntersectionJourney.InstallLocal(new ProtonPerfModule(), end);

        bool scanned = compiled.GetWrapper<Func<RegisterMode, bool, Vector2, bool>>()(
            mode,
            true,
            default
        );

        Assert.False(scanned);
        Assert.Null(mode.pressItem);
        Assert.False(mode.till.Session.Lines[0].scanned);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void JoinedPickLookupSkipsInvalidLinesAndSelectsWithForeignBounds(bool foreignFirst)
    {
        using var scene = new CounterRuntimeHarness();
        CounterItem invalid = scene.AddComponent<CounterItem>(scene.CreateGameObject().Go);
        invalid.line = 90;
        CounterItem valid = scene.AddComponent<CounterItem>(scene.CreateGameObject().Go);
        RegisterMode mode = Checkout([invalid, valid], [new()]);
        mode.cam = FakeUnityObject.CreateLive<Camera>();
        MethodInfo target = AccessTools.DeclaredMethod(
            typeof(RegisterMode),
            nameof(RegisterMode.Pick)
        );
        using var hooks = new ExactPatchScope("tests.register.pick-bounds");
        InstallBoundsRoute(hooks);
        MethodInfo bounds = AccessTools.DeclaredMethod(
            typeof(RegisterMode),
            nameof(RegisterMode.BoundsOf)
        );
        using var boundsCompilation = new ManagedPatchCompilation(bounds);
        using var provider = new ExactPatchScope("tests.register.foreign-bounds");
        provider.Patch(
            bounds,
            prefix: new HarmonyMethod(
                typeof(RegisterHotPathIntegrationTests),
                nameof(ProvideBounds)
            )
        );
        using var compiled = new ManagedPatchCompilation(target);
        using var foreign = new ExactPatchScope("tests.register.pick.foreign");
        if (foreignFirst)
        {
            InstallPickSeams(target, foreign);
        }

        using var local = IntersectionJourney.InstallLocal(new ProtonPerfModule(), target);
        if (!foreignFirst)
        {
            InstallPickSeams(target, foreign);
        }

        scene.RegisterBoundsOverride = boundsCompilation.GetWrapper<Func<GameObject, Bounds?>>();
        compiled.GetWrapper<Pick>()(mode, default, out CounterItem? item, out string? prop);
        Assert.Same(valid, item);
        Assert.Null(prop);
    }

    private static void InstallBoundsRoute(ExactPatchScope scope)
    {
        scope.Patch(
            AccessTools.DeclaredMethod(typeof(RegisterMode), nameof(RegisterMode.GoodAt)),
            transpiler: new HarmonyMethod(typeof(RegisterHotPathPatch), "GoodAt")
        );
        scope.Patch(
            AccessTools.DeclaredMethod(typeof(RegisterHotPathPatch), "GoodBounds"),
            transpiler: new HarmonyMethod(
                typeof(CounterRuntimeHarness),
                nameof(CounterRuntimeHarness.ReplaceUnityCalls)
            )
        );
    }

    private static void InstallPickSeams(MethodInfo target, ExactPatchScope scope) =>
        scope.Patch(
            target,
            transpiler: new HarmonyMethod(
                typeof(RegisterHotPathIntegrationTests),
                nameof(PickSeams)
            )
        );

    private static bool ProvideBounds(ref Bounds? __result)
    {
        __result = new Bounds(Vector3.right * 6f, Vector3.one);
        return false;
    }

    private static Ray Cast(Camera _, Vector3 __) => new(Vector3.zero, Vector3.right);

    private static RegisterPanel Scanning(RegisterMode _) => RegisterPanel.Scan;

    private static bool TestIntersection(Ray _, Bounds? bounds, float __, out float distance)
    {
        distance = 6f;
        return bounds?.center.x == 6f;
    }

    private static List<CodeInstruction> PadScannedLoad(IEnumerable<CodeInstruction> incoming)
    {
        var body = incoming.ToList();
        FieldInfo scanned = AccessTools.DeclaredField(
            typeof(CheckoutLine),
            nameof(CheckoutLine.scanned)
        );
        int load = body.FindIndex(instruction => instruction.LoadsField(scanned));
        Assert.True(load > 0);
        PatchInstructions.InsertBefore(
            body,
            load,
            new CodeInstruction(OpCodes.Dup),
            new(OpCodes.Pop)
        );
        return body;
    }

    private static IEnumerable<CodeInstruction> AddNop(IEnumerable<CodeInstruction> incoming) =>
        incoming.Prepend(new CodeInstruction(OpCodes.Nop));

    private static IEnumerable<CodeInstruction> PickSeams(
        IEnumerable<CodeInstruction> incoming,
        ILGenerator generator
    )
    {
        MethodInfo ray = AccessTools.DeclaredMethod(
            typeof(Camera),
            nameof(Camera.ScreenPointToRay),
            [typeof(Vector3)]
        );
        MethodInfo panel = AccessTools.DeclaredPropertyGetter(
            typeof(RegisterMode),
            nameof(RegisterMode.Panel)
        );
        MethodInfo hit = AccessTools.DeclaredMethod(
            typeof(RegisterMode),
            nameof(RegisterMode.Hits),
            [typeof(Ray), typeof(Bounds?), typeof(float), typeof(float).MakeByRefType()]
        );
        MethodInfo line = AccessTools.DeclaredPropertyGetter(typeof(List<CheckoutLine>), "Item");
        foreach (CodeInstruction instruction in incoming)
        {
            if (instruction.Calls(ray))
            {
                instruction.ReplaceWithCall(Cast);
            }
            else if (instruction.Calls(panel))
            {
                instruction.ReplaceWithCall(Scanning);
            }
            else if (instruction.Calls(hit))
            {
                instruction.ReplaceWithCall(TestIntersection);
            }
            else if (instruction.Calls(line))
            {
                Label join = generator.DefineLabel();
                PatchInstructions.AddLabel(instruction, join);
                yield return new CodeInstruction(OpCodes.Br, join);
            }

            yield return instruction;
        }
    }

    [Fact]
    public void NextItemPrefersTheFirstHighestEligibleProduct()
    {
        CounterItem first = Item(0, 5f);
        var mode = Checkout(
            [first, Item(1, 5f), Item(2, 20f), Item(3, 30f), null!, Item(-1, 40f), Item(4, 50f)],
            [new(), new(), new(), new() { scanned = true }]
        );
        mode.scanRun.Add(mode.till.items[2]);
        MethodInfo target = AccessTools.DeclaredPropertyGetter(
            typeof(RegisterMode),
            nameof(RegisterMode.NextItem)
        );
        MethodInfo predicate = NextPredicate();
        using var local = IntersectionJourney.InstallLocal(
            new ProtonPerfModule(),
            target,
            predicate
        );

        Assert.Same(first, mode.NextItem);
    }

    [Fact]
    public void RewrittenNextItemDoesNotAllocateAfterWarmup()
    {
        CounterItem item = Item(0, 5f);
        RegisterMode mode = Checkout([item], [new()]);
        MethodInfo target = AccessTools.DeclaredPropertyGetter(
            typeof(RegisterMode),
            nameof(RegisterMode.NextItem)
        );
        using var compiled = new ManagedPatchCompilation(target);
        using var local = IntersectionJourney.InstallLocal(
            new ProtonPerfModule(),
            target,
            NextPredicate()
        );
        var getter = compiled.GetWrapper<Func<RegisterMode, CounterItem?>>();
        CounterItem? selected = null;

        long allocated = AllocationMeasurements.MeasureWarmedMinimum(() => selected = getter(mode));

        Assert.Same(item, selected);
        Assert.Equal(0L, allocated);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NextItemReturnsNullWhenTheCheckoutHasNoRegisterOrSession(bool hasRegister)
    {
        var mode = FakeUnityObject.CreateLive<RegisterMode>();
        mode.g = FakeUnityObject.CreateLive<ShopGame>();
        mode.till = hasRegister
            ? (Register)RuntimeHelpers.GetUninitializedObject(typeof(Register))
            : null!;
        MethodInfo target = AccessTools.DeclaredPropertyGetter(
            typeof(RegisterMode),
            nameof(RegisterMode.NextItem)
        );
        using var compiled = new ManagedPatchCompilation(target);
        using var local = IntersectionJourney.InstallLocal(
            new ProtonPerfModule(),
            target,
            NextPredicate()
        );

        Assert.Null(compiled.GetWrapper<Func<RegisterMode, CounterItem?>>()(mode));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RewrittenGetterRunsTheCurrentPredicateInEitherInstallOrder(bool providerFirst)
    {
        MethodInfo target = AccessTools.DeclaredPropertyGetter(
            typeof(RegisterMode),
            nameof(RegisterMode.NextItem)
        );
        MethodInfo predicate = NextPredicate();
        using var foreign = new ExactPatchScope("tests.register.next-veto");
        if (providerFirst)
        {
            foreign.Patch(
                predicate,
                prefix: new HarmonyMethod(
                    typeof(RegisterHotPathIntegrationTests),
                    nameof(RejectItem)
                )
            );
        }

        using var local = IntersectionJourney.InstallLocal(
            new ProtonPerfModule(),
            target,
            predicate
        );
        CounterItem item = Item(0, 5f);
        RegisterMode mode = Checkout([item], [new()]);
        if (!providerFirst)
        {
            Assert.Same(item, mode.NextItem);
            foreign.Patch(
                predicate,
                prefix: new HarmonyMethod(
                    typeof(RegisterHotPathIntegrationTests),
                    nameof(RejectItem)
                )
            );
        }

        Assert.Null(mode.NextItem);
        foreign.Dispose();
        Assert.Same(item, mode.NextItem);
    }

    private static MethodInfo NextPredicate() =>
        Assert.Single(
            AccessTools.GetDeclaredMethods(typeof(RegisterMode)),
            method =>
                method.Name.StartsWith("<get_NextItem>b__", StringComparison.Ordinal)
                && method.ReturnType == typeof(bool)
        );

    private static bool RejectItem(ref bool __result)
    {
        __result = false;
        return false;
    }

    [Fact]
    public void SignatureScannedCounterUsesTheCurrentLinesWithoutAllocating()
    {
        List<CheckoutLine> lines = [new() { scanned = true }, new(), new() { scanned = true }];
        MethodInfo method = AccessTools.DeclaredMethod(
            typeof(RegisterHotPathPatch),
            "CountScanned"
        );
        var count = method.CreateDelegate<Func<List<CheckoutLine>, int>>();
        int scanned = 0;

        long allocated = AllocationMeasurements.MeasureWarmedMinimum(() => scanned = count(lines));

        Assert.Equal(2, scanned);
        Assert.Equal(0L, allocated);
    }

    [Fact]
    public void NextItemObservesTheNextMatchingLineAfterEachCommittedScan()
    {
        CounterItem first = Item(0, 1f);
        CounterItem second = Item(1, 1f);
        var firstLine = new CheckoutLine { productId = "same" };
        var secondLine = new CheckoutLine { productId = "same" };
        RegisterMode mode = Checkout([first, second], [firstLine, secondLine]);
        MethodInfo target = AccessTools.DeclaredPropertyGetter(
            typeof(RegisterMode),
            nameof(RegisterMode.NextItem)
        );
        using var compiled = new ManagedPatchCompilation(target);
        using var local = IntersectionJourney.InstallLocal(
            new ProtonPerfModule(),
            target,
            NextPredicate()
        );
        var next = compiled.GetWrapper<Func<RegisterMode, CounterItem?>>();

        Assert.Same(first, next(mode));
        firstLine.scanned = true;
        Assert.Same(second, next(mode));
        secondLine.scanned = true;

        Assert.Null(next(mode));
    }

    private static RegisterMode Checkout(List<CounterItem> items, List<CheckoutLine> lines)
    {
        var mode = FakeUnityObject.CreateLive<RegisterMode>();
        var register = (Register)RuntimeHelpers.GetUninitializedObject(typeof(Register));
        var session = new CheckoutSession();
        session.Lines.AddRange(lines);
        typeof(Register).GetProperty(nameof(Register.Session))!.SetValue(register, session);
        FakeUnityObject.SetField(mode, "scanRun", new List<CounterItem>());
        FakeUnityObject.SetField(register, nameof(Register.items), items);
        mode.g = FakeUnityObject.CreateLive<ShopGame>();
        mode.till = register;
        return mode;
    }

    private static CounterItem Item(int line, float height)
    {
        var item = FakeUnityObject.CreateLive<CounterItem>();
        item.line = line;
        item.restPos = new Vector3(0f, height, 0f);
        return item;
    }
}
