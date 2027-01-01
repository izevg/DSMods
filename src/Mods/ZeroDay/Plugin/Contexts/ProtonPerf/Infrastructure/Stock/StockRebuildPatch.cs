using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ZeroDay.Domain.ProtonPerf;
using HarmonyLib;
using Hshop;
using Hshop.Game.Depth;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.ProtonPerf;

internal static class StockRebuildPatch
{
    private static readonly ConditionalWeakTable<StockBatcher.Batch, BatchState> States = new();

    internal sealed record TickRewrites(bool Pump, bool Cursor, bool Debounce);

    internal static TickRewrites? EffectiveTick { get; private set; }

    private sealed class BatchState
    {
        internal StaffPlacementBurst StaffBurst;
        internal StaffAgent? Staff { get; set; }
        internal bool StaffInterrupted { get; set; }
        internal StaffBatchStamp StaffStamp { get; set; }
    }

    [StructLayout(LayoutKind.Auto)]
    private readonly record struct StaffBatchStamp(
        ShelfSlot Slot,
        GameObject Root,
        LODGroup Group,
        int Version,
        int StockVersion,
        int Members,
        int Products,
        int Parts,
        bool Lod0,
        bool ForcedLod0
    );

    private static StaffBatchStamp StaffStamp(StockBatcher.Batch batch) =>
        new(
            batch.slot,
            batch.root,
            batch.group,
            batch.version,
            batch.stockVersion,
            batch.members.Count,
            batch.byProduct.Count,
            batch.parts.Count,
            batch.lod0,
            batch.forced0
        );

    internal delegate bool AffordPrefix(bool finish, ref bool __result);

    internal static ConfigEntry<float>? QuietSeconds { get; set; }

    internal static void DeclareTick(PatchPlan plan) =>
        plan.Patch(
            AccessTools.DeclaredMethod(typeof(StockBatcher), nameof(StockBatcher.Tick)),
            transpiler: new HarmonyMethod(typeof(StockRebuildPatch), nameof(Tick))
            {
                priority = Priority.Last,
            }
        );

    internal static void BatchCreated(StockBatcher.Batch __instance)
    {
        if (QuietSeconds?.Value > 0)
        {
            States.Add(__instance, new BatchState());
        }
    }

    internal static void BatchCollected(StockBatcher.Batch __instance, bool __runOriginal)
    {
        if (
            __runOriginal
            && States.TryGetValue(__instance, out BatchState state)
            && state.StaffBurst.HasPlacement
        )
        {
            // Collect establishes the current originals. Their geometry and materials
            // stay live throughout the burst, independent of the stale combined mesh.
            state.StaffStamp = StaffStamp(__instance);
        }
    }

    internal static void RecordStaffPlacement(StaffAgent staff, ShelfSlot slot, double now)
    {
        if (
            QuietSeconds?.Value > 0
            && StockBatcher.batches.TryGetValue(slot, out StockBatcher.Batch batch)
        )
        {
            BatchState state = States.GetValue(batch, static _ => new BatchState());
            state.Staff = staff;
            state.StaffStamp = StaffStamp(batch);
            state.StaffBurst.RecordPlacement(now);
        }
    }

    internal static void ReleaseStates() => States.Clear();

    internal static void BeforeForget(StockBatcher.Batch __instance, Product p)
    {
        if (
            States.TryGetValue(__instance, out BatchState state)
            && state.StaffBurst.HasPlacement
            && (p == null || __instance.byProduct.ContainsKey(p))
        )
        {
            state.StaffInterrupted = true;
        }
    }

    internal static void BatchSettled(StockBatcher.Batch __instance, bool __runOriginal)
    {
        if (__runOriginal)
        {
            States.Remove(__instance);
        }
    }

    internal static IEnumerable<CodeInstruction> Tick(IEnumerable<CodeInstruction> instructions) =>
        PatchInstructions.Rewrite(
            instructions,
            ProtonPerfModule.Admission,
            nameof(StockRebuildPatch) + "." + nameof(Tick),
            RewriteTick
        );

    private static List<CodeInstruction> RewriteTick(List<CodeInstruction> code)
    {
        bool pump = RewriteWhenVerified(code, ChargeCoverPump);
        bool cursor = RewriteWhenVerified(code, FixRefreshCursor);
        bool debounce = RewriteWhenVerified(code, DeferStaleRebuilds);
        EffectiveTick = new TickRewrites(pump, cursor, debounce);
        return code;
    }

    private static bool RewriteWhenVerified(
        List<CodeInstruction> body,
        System.Action<List<CodeInstruction>> rewrite
    )
    {
        List<CodeInstruction> trial = PatchInstructions.Copy(body);
        try
        {
            rewrite(trial);
        }
        catch (PatchAnchorException)
        {
            return false;
        }

        body.Clear();
        body.AddRange(trial);
        return true;
    }

    private static bool SliceActive =>
        StockBatcher.SwSlice.On && !StockBatcher.Loading && !StockBatcher.Hold;

    private static void ChargeCoverPump(List<CodeInstruction> code)
    {
        MethodInfo restart = AccessTools.DeclaredMethod(
            typeof(Stopwatch),
            nameof(Stopwatch.Restart)
        );
        MethodInfo pump = AccessTools.DeclaredMethod(typeof(StockCovers), nameof(StockCovers.Pump));
        MethodInfo now = AccessTools.DeclaredPropertyGetter(
            typeof(HsSlowLog),
            nameof(HsSlowLog.Now)
        );
        FieldInfo used = AccessTools.DeclaredField(typeof(StockBatcher), "budgetUsed");
        int index = PatchInstructions.RequireSingle(
            code,
            instruction => instruction.IsCall(restart),
            "StockBatcher.Tick budget clock restart"
        );
        IReadOnlyList<CodeInstruction> native = NativeTick();
        int start = PatchInstructions.RequireSingle(
            code,
            instruction => instruction.Calls(now),
            "StockBatcher.Tick pump timestamp"
        );
        int nativeStart = PatchInstructions.RequireSingle(
            native,
            (_, instruction) => instruction.Calls(now),
            "shipping pump timestamp"
        );
        int nativeRestart = PatchInstructions.RequireSingle(
            native,
            (_, instruction) => instruction.Calls(restart),
            "shipping budget clock restart"
        );
        PatchInstructions.Require(
            index - start == nativeRestart - nativeStart
                && code.Count(instruction => instruction.Calls(pump)) == 1
                && BudgetWritesMatch(code, native, used)
                && PatchInstructions.MatchesRegion(
                    code,
                    start,
                    native,
                    nativeStart,
                    index - start + 1
                ),
            "StockBatcher.Tick pump measurement and budget writes"
        );
        PatchInstructions.InsertBefore(code, index + 1, PatchInstructions.Call(ChargePump));
    }

    private static bool BudgetWritesMatch(
        List<CodeInstruction> code,
        IReadOnlyList<CodeInstruction> native,
        FieldInfo used
    )
    {
        int[] stores = BudgetStores(code, used);
        int[] pristine = BudgetStores(native, used);
        // The shipping writes are the zero reset and the clock accumulation.
        return stores.Length == 2
            && pristine.Length == 2
            && PatchInstructions.MatchesRegion(code, stores[0] - 1, native, pristine[0] - 1, 2)
            && PatchInstructions.MatchesRegion(code, stores[1] - 7, native, pristine[1] - 7, 8);
    }

    private static int[] BudgetStores(IReadOnlyList<CodeInstruction> body, FieldInfo used) =>
        Enumerable.Range(0, body.Count).Where(index => body[index].StoresField(used)).ToArray();

    private static void ChargePump()
    {
        StockBatcher.budgetUsed = StockPumpBudget.ChargePumpMs(
            StockBatcher.budgetUsed,
            StockBatcher.phasePump,
            SliceActive
        );
    }

    internal static bool Afford(bool finish, ref bool __result)
    {
        if (EffectiveTick is { Pump: false })
        {
            return true;
        }

        double clockElapsedMs = StockBatcher.clock?.Elapsed.TotalMilliseconds ?? 0d;
        double liveSpentMs = StockPumpBudget.ComputeLiveSpentMs(
            StockBatcher.budgetUsed,
            clockElapsedMs
        );
        if (!StockPumpBudget.BlocksStart(liveSpentMs, StockBatcher.Budget, SliceActive, finish))
        {
            return true;
        }

        StockBatcher.Unaffordable++;
        __result = false;
        return false;
    }

    private static void FixRefreshCursor(List<CodeInstruction> code)
    {
        FieldInfo cursor = AccessTools.DeclaredField(typeof(StockBatcher), "refreshCursor");
        MethodInfo removeAt = AccessTools.DeclaredMethod(
            typeof(List<StockBatcher.Batch>),
            nameof(List<StockBatcher.Batch>.RemoveAt)
        );
        int removal = PatchInstructions.RequireSingle(
            code,
            instruction => instruction.IsCall(removeAt),
            "StockBatcher.Tick refresh removal"
        );
        IReadOnlyList<CodeInstruction> native = NativeTick();
        int matching = PatchInstructions.RequireSingle(
            native,
            (_, instruction) => instruction.Calls(removeAt),
            "shipping refresh removal"
        );
        // Include the loop's list lookup, null-slot test and exact removal receiver.
        const int removalPrefix = 14;
        PatchInstructions.Require(
            PatchInstructions.MatchesRegion(
                code,
                removal - removalPrefix,
                native,
                matching - removalPrefix,
                removalPrefix + 1
            ),
            "StockBatcher.Tick refresh list and branch"
        );
        code.InsertRange(
            removal + 1,
            [
                new CodeInstruction(OpCodes.Ldsfld, cursor),
                PatchInstructions.Call(RefreshCursor.AfterRemoval),
                new CodeInstruction(OpCodes.Stsfld, cursor),
            ]
        );
    }

    private static IReadOnlyList<CodeInstruction> NativeTick() =>
        PatchInstructions.OriginalInstructions(
            AccessTools.DeclaredMethod(typeof(StockBatcher), nameof(StockBatcher.Tick))
        );

    private static void DeferStaleRebuilds(List<CodeInstruction> code)
    {
        MethodInfo show = AccessTools.DeclaredMethod(
            typeof(StockBatcher.Batch),
            nameof(StockBatcher.Batch.Show)
        );
        MethodInfo canSkip = AccessTools.DeclaredMethod(
            typeof(StockBatcher),
            nameof(StockBatcher.canSkipNext)
        );
        int showIndex = PatchInstructions.RequireSingle(
            code,
            instruction => instruction.IsCall(show),
            "StockBatcher.Tick slot visibility"
        );
        int skipIndex = PatchInstructions.RequireSingle(
            code,
            instruction => instruction.IsCall(canSkip),
            "StockBatcher.Tick slot loop"
        );
        CodeInstruction batch = code[showIndex - 2];
        CodeInstruction advance = code[skipIndex + 1];
        PatchInstructions.Require(
            batch.LoadsLocal()
                && (advance.opcode == OpCodes.Brfalse || advance.opcode == OpCodes.Brfalse_S)
                && advance.operand is not null
                && showIndex < skipIndex,
            "StockBatcher.Tick slot loop continuation"
        );
        // This continuation bypasses band, LOD0, shadow and ahead-of-view work for this batch.
        PatchInstructions.InsertBefore(
            code,
            showIndex + 1,
            new CodeInstruction(batch.opcode, batch.operand),
            PatchInstructions.Call(ShouldWaitWithOriginals),
            new CodeInstruction(OpCodes.Brtrue, advance.operand)
        );
    }

    internal static bool CanDebounce(StockBatcher.Batch batch) =>
        !batch.merged && IsDebounceEligible(batch);

    private static bool IsDebounceEligible(StockBatcher.Batch batch) =>
        batch.stale
        && batch.built
        && !batch.lookOnly
        && StockBatcher.SwSlice.On
        && batch.pend0 == null
        && !StockBatcher.Loading
        && !StockBatcher.Hold
        && batch.members.Count > 0
        && batch.ineligible == 0
        && batch.slot != null
        && !ReferenceEquals(batch.slot, StockBatcher.pinned);

    private static bool WaitForStaff(StockBatcher.Batch batch, BatchState state)
    {
        float quiet = QuietSeconds?.Value ?? 0f;
        StaffAgent? staff = state.Staff;
        if (
            state.StaffInterrupted
            || !IsDebounceEligible(batch)
            || !state.StaffStamp.Equals(StaffStamp(batch))
            || !StockBatcher.batches.TryGetValue(batch.slot, out StockBatcher.Batch owner)
            || !ReferenceEquals(batch, owner)
            || !state.StaffBurst.ShouldWait(
                Time.realtimeSinceStartupAsDouble,
                quiet,
                staff != null
                    && staff.isActiveAndEnabled
                    && ReferenceEquals(staff.slot, batch.slot)
                    && staff.CarryState.placing
            )
        )
        {
            state.StaffInterrupted = true;
            state.Staff = null;
            return false;
        }

        // Native Collect has refreshed membership. Show those exact originals before
        // bypassing any work that can rebuild or re-enable the old combined meshes.
        if (batch.merged)
        {
            batch.SetMerged(on: false);
        }

        return true;
    }

    private static bool ShouldWaitWithOriginals(StockBatcher.Batch batch)
    {
        if (!batch.stale || !States.TryGetValue(batch, out BatchState state))
        {
            return false;
        }

        // A staff burst keeps live originals visible. Ordinary debounce would
        // need a reliable appearance baseline, which mutable Unity meshes lack.
        return state.StaffBurst.HasPlacement && WaitForStaff(batch, state);
    }
}
