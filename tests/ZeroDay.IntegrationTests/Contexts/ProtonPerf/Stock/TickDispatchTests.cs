using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.ProtonPerf;
using HarmonyLib;
using Hshop;
using Hshop.UI.ViewModels;
using Unity.Profiling;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class TickDispatchTests
{
    [Fact]
    public void ShippingTickChargesOneMeasuredPumpAndCanStartWorkOnTheNextFrame()
    {
        using var journey = new TickJourney();

        var (busy, quiet) = journey.PlayTwoFrames();

        Assert.Equal((1, 12d, false), busy);
        Assert.Equal((1, 0d, true), quiet);
    }

    [Fact]
    public void ShippingTickLeavesTheProviderMeasurementUnchargedUntilItsAnchorReturns()
    {
        using var journey = new TickJourney();

        var (foreign, recovered) = journey.PlayProviderRemoval();

        Assert.Equal((1, 15d, 0d), foreign);
        Assert.Equal((1, 12d, 12d), recovered);
    }

    [Fact]
    public void ShippingTickPreservesAnIncomingPumpChargeExactlyOnce()
    {
        using var journey = new TickJourney();

        var (foreign, recovered) = journey.PlayProviderRemoval(nameof(ExistingCharge));

        Assert.Equal((1, 12d, 12d), foreign);
        Assert.Equal((1, 12d, 12d), recovered);
    }

    [Fact]
    public void ShippingTickDoesNotSkipTheBatchShiftedIntoARemovedSlot()
    {
        using var journey = new TickJourney();

        var (expected, removed, remaining) = journey.RemoveDestroyedSlots();

        Assert.Equal(expected, removed);
        Assert.Empty(remaining);
    }

    [Fact]
    public void ShippingSettleLeavesAnOrdinaryBatchForTheNativeScheduler()
    {
        MethodInfo settle = AccessTools.DeclaredMethod(
            typeof(StockBatcher.Batch),
            nameof(StockBatcher.Batch.Settle)
        );
        using var compiled = new ManagedPatchCompilation(settle);
        using PatchLease? local = IntersectionJourney.InstallLocal(new ProtonPerfModule(), settle);
        Assert.NotNull(local);
        var batch = new StockBatcher.Batch { stale = true, built = true };
        var wait = AccessTools
            .DeclaredMethod(typeof(StockRebuildPatch), "ShouldWaitWithOriginals")
            .CreateDelegate<Func<StockBatcher.Batch, bool>>();

        compiled.GetWrapper<Action<StockBatcher.Batch>>()(batch);
        Assert.False(batch.stale);
        batch.stale = true;

        Assert.False(wait(batch));
    }

    private static readonly List<StockBatcher.Batch> Removed = [];
    private static int s_frame;
    private static double s_pumpMs;
    private static int s_pumps;

    private static bool Playing() => true;

    private static int Frame() => s_frame;

    private static readonly Camera CameraStub = FakeUnityObject.CreateLive<Camera>();
    private static readonly Transform CameraTransform = FakeUnityObject.CreateLive<Transform>();

    private static Camera MainCamera() => CameraStub;

    private static Transform TransformOf(Component _) => CameraTransform;

    private static Vector3 Position(Transform _) => Vector3.zero;

    private static float FieldOfView(Camera _) => 55f;

    private static float LodBias() => 1f;

    private static bool Pump()
    {
        s_pumps++;
        return false;
    }

    private static double Since(long _) => s_pumpMs;

    private static void Restart(Stopwatch clock) => clock.Reset();

    private static ProfilerMarker.AutoScope Profile(ref ProfilerMarker _) => default;

    private static void EndProfile(ref ProfilerMarker.AutoScope _) { }

    private static void Flush() { }

    private static void ObserveRemoval(StockBatcher.Batch batch) => Removed.Add(batch);

    private static IEnumerable<CodeInstruction> TickSeams(IEnumerable<CodeInstruction> incoming)
    {
        bool profileDispose = false;
        foreach (CodeInstruction instruction in incoming)
        {
            if (
                instruction.opcode == OpCodes.Constrained
                && Equals(instruction.operand, typeof(ProfilerMarker.AutoScope))
            )
            {
                instruction.opcode = OpCodes.Nop;
                instruction.operand = null;
                profileDispose = true;
                yield return instruction;
                continue;
            }

            if (
                instruction.Calls(
                    AccessTools.DeclaredMethod(
                        typeof(StockBatcher.Batch),
                        nameof(StockBatcher.Batch.Dispose)
                    )
                )
            )
            {
                var observe = new CodeInstruction(OpCodes.Dup);
                observe.MoveLabelsFrom(instruction);
                yield return observe;
                yield return PatchInstructions.Call(ObserveRemoval);
            }

            string? replacement =
                profileDispose ? nameof(EndProfile)
                : instruction.operand is MethodInfo method ? ResolveSeam(method)
                : null;
            profileDispose = false;
            if (replacement is not null)
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = AccessTools.DeclaredMethod(
                    typeof(TickDispatchTests),
                    replacement
                );
            }

            yield return instruction;
        }
    }

    private static string? ResolveSeam(MethodInfo method) =>
        (method.DeclaringType?.Name, method.Name) switch
        {
            (nameof(Application), "get_isPlaying") => nameof(Playing),
            (nameof(Time), "get_frameCount") => nameof(Frame),
            (nameof(Camera), "get_main") => nameof(MainCamera),
            (nameof(Camera), "get_fieldOfView") => nameof(FieldOfView),
            (nameof(Component), "get_transform") => nameof(TransformOf),
            (nameof(Transform), "get_position") => nameof(Position),
            (nameof(QualitySettings), "get_lodBias") => nameof(LodBias),
            (nameof(StockCovers), nameof(StockCovers.Pump)) => nameof(Pump),
            (nameof(HsSlowLog), nameof(HsSlowLog.Since)) => nameof(Since),
            (nameof(Stopwatch), nameof(Stopwatch.Restart)) => nameof(Restart),
            (nameof(ProfilerMarker), nameof(ProfilerMarker.Auto)) => nameof(Profile),
            (nameof(ProfilerMarker.AutoScope), nameof(IDisposable.Dispose)) => nameof(EndProfile),
            (nameof(HsMeshTrail), nameof(HsMeshTrail.Flush)) => nameof(Flush),
            _ => null,
        };

    private static List<CodeInstruction> ExtraMeasurement(IEnumerable<CodeInstruction> incoming)
    {
        var body = incoming.ToList();
        FieldInfo field = AccessTools.DeclaredField(
            typeof(StockBatcher),
            nameof(StockBatcher.phasePump)
        );
        int store = body.FindLastIndex(instruction => instruction.StoresField(field));
        PatchInstructions.InsertBefore(
            body,
            store,
            new CodeInstruction(OpCodes.Ldc_R8, 3d),
            new CodeInstruction(OpCodes.Add)
        );
        return body;
    }

    private static List<CodeInstruction> ExistingCharge(IEnumerable<CodeInstruction> incoming)
    {
        var body = incoming.ToList();
        FieldInfo budget = AccessTools.DeclaredField(
            typeof(StockBatcher),
            nameof(StockBatcher.budgetUsed)
        );
        FieldInfo pump = AccessTools.DeclaredField(
            typeof(StockBatcher),
            nameof(StockBatcher.phasePump)
        );
        int store = body.FindLastIndex(instruction => instruction.StoresField(budget));
        PatchInstructions.InsertBefore(body, store, new(OpCodes.Ldsfld, pump), new(OpCodes.Add));
        return body;
    }

    [SuppressMessage(
        "Usage",
        "CA2213",
        Justification = "The aggregate teardown scope registers each exact hook and compiler scope before use."
    )]
    private sealed class TickJourney : IDisposable
    {
        private static readonly MethodInfo Tick = AccessTools.DeclaredMethod(
            typeof(StockBatcher),
            nameof(StockBatcher.Tick)
        );
        private static readonly MethodInfo Afford = AccessTools.DeclaredMethod(
            typeof(StockBatcher),
            nameof(StockBatcher.Afford)
        );
        private readonly TeardownScope _scope = new();
        private readonly ManagedPatchCompilation _tick = new(Tick);
        private readonly ManagedPatchCompilation _afford = new(Afford);
        private readonly ExactPatchScope _seams = new("tests.tick.native");
        private readonly ExactPatchScope _provider = new("tests.tick.provider");

        internal TickJourney()
        {
            _scope.Register(_tick.Dispose);
            _scope.Register(_afford.Dispose);
            _scope.Register(_seams.Dispose);
            _scope.Register(_provider.Dispose);
            try
            {
                ConfigureStock();
                PatchLease? hooks = IntersectionJourney.InstallLocal(
                    new ProtonPerfModule(),
                    Tick,
                    Afford
                );
                Assert.NotNull(hooks);
                _scope.Register(hooks.Dispose);
                _seams.Patch(
                    Tick,
                    transpiler: new HarmonyMethod(typeof(TickDispatchTests), nameof(TickSeams))
                    {
                        priority = Priority.Last,
                        after = [PatchInstaller.GetOwner(ZeroDayPlugin.Guid, "ProtonPerf")],
                    }
                );
            }
            catch
            {
                _scope.Dispose();
                throw;
            }
        }

        private void ConfigureStock()
        {
            foreach (
                FieldInfo field in typeof(StockBatcher).GetFields(
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic
                )
            )
            {
                if (field.IsInitOnly || field.IsLiteral || !field.FieldType.IsValueType)
                {
                    continue;
                }

                object? before = field.GetValue(null);
                _scope.Register(() => field.SetValue(null, before));
            }

            bool slicing = StockBatcher.SwSlice.On;
            _scope.Register(() => StockBatcher.SwSlice.On = slicing);
            StockBatcher.SwSlice.On = true;
            StockBatcher.enabled = true;
            StockBatcher.Loading = false;
            StockBatcher.hold = false;
            Assert.Empty(StockBatcher.list);
            Assert.Empty(StockBatcher.dirty);
            SpreadNewFrame();
        }

        private static void SpreadNewFrame() => s_frame = StockBatcher.lastTickFrame + 1;

        private (int Pumps, double Phase, double Budget) TickAt(double ms)
        {
            s_pumpMs = ms;
            s_pumps = 0;
            _tick.GetWrapper<Action>()();
            s_frame++;
            return (s_pumps, StockBatcher.phasePump, StockBatcher.budgetUsed);
        }

        internal ((int, double, bool) Busy, (int, double, bool) Quiet) PlayTwoFrames()
        {
            Func<double, bool, bool> afford = _afford.GetWrapper<Func<double, bool, bool>>();
            var busy = TickAt(12d);
            bool busyStart = afford(6d, false);
            var quiet = TickAt(0d);
            return (
                (busy.Pumps, busy.Budget, busyStart),
                (quiet.Pumps, quiet.Budget, afford(6d, false))
            );
        }

        internal (
            (int, double, double) Foreign,
            (int, double, double) Recovered
        ) PlayProviderRemoval(string edit = nameof(ExtraMeasurement))
        {
            _provider.Patch(Tick, transpiler: new HarmonyMethod(typeof(TickDispatchTests), edit));
            var foreign = TickAt(12d);
            _provider.Dispose();
            return (foreign, TickAt(12d));
        }

        internal (
            StockBatcher.Batch[] Expected,
            StockBatcher.Batch[] Removed,
            StockBatcher.Batch[] Remaining
        ) RemoveDestroyedSlots()
        {
            int cursor = StockBatcher.refreshCursor;
            _scope.Register(() => StockBatcher.refreshCursor = cursor);
            _scope.Register(StockBatcher.list.Clear);
            _scope.Register(Removed.Clear);
            StockBatcher.refreshCursor = -1;
            StockBatcher.Batch[] expected = Enumerable
                .Range(0, 3)
                .Select(static _ => new StockBatcher.Batch
                {
                    slot = FakeUnityObject.CreateDestroyed<ShelfSlot>(),
                })
                .ToArray();
            StockBatcher.list.AddRange(expected);

            _ = TickAt(0d);

            return (expected, Removed.ToArray(), StockBatcher.list.ToArray());
        }

        public void Dispose() => _scope.Dispose();
    }
}
