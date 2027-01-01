using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ZeroDay.Contexts.NpcRobotAi.Application;
using HarmonyLib;
using Hshop.Game;
using Hshop.Game.Depth;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.NpcRobotAi;

internal static class StaffCarryReturn
{
    [ThreadStatic]
    private static HashSet<StaffAgent>? s_settling;

    [ThreadStatic]
    private static Transfer? s_transfer;

    private static readonly ConditionalWeakTable<StaffAgent, UnresolvedReturn> Unresolved = new();

    private sealed record UnresolvedReturn(RestockTask Task, string ProductId, int Copies);

    internal static void Declare(PatchPlan plan) =>
        plan.Transpile(
            AccessTools.DeclaredMethod(typeof(DepthGame), nameof(DepthGame.ReturnToStorage)),
            TrackStorageSpawn
        );

    private static List<CodeInstruction> TrackStorageSpawn(
        IEnumerable<CodeInstruction> instructions
    ) =>
        PatchInstructions.Rewrite(
            instructions,
            NpcRobotAiModule.Admission,
            nameof(TrackStorageSpawn),
            RewriteStorageSpawn
        );

    private static List<CodeInstruction> RewriteStorageSpawn(List<CodeInstruction> body)
    {
        MethodInfo spawn = AccessTools.DeclaredMethod(
            typeof(ShopWorld),
            nameof(ShopWorld.SpawnBox)
        );
        int count = 0;
        foreach (CodeInstruction instruction in body)
        {
            if (instruction.Calls(spawn))
            {
                instruction.ReplaceWithCall(SpawnTracked);
                count++;
            }
        }

        PatchInstructions.Require(count == 2, "rack and floor staff storage destinations");
        return body;
    }

    private static StockBox? SpawnTracked(
        ShopWorld world,
        BoxContents contents,
        Vector3 position,
        Quaternion rotation
    )
    {
        Transfer? transfer = s_transfer;
        if (transfer?.CanSpawn(world, contents) != true)
        {
            return world.SpawnBox(contents, position, rotation);
        }

        transfer.Contents = contents;
        transfer.Destination = world.SpawnBox(contents, position, rotation);
        return transfer.Destination;
    }

    internal static bool Settle(StaffAgent staff)
    {
        if (Unresolved.TryGetValue(staff, out UnresolvedReturn blocked))
        {
            if (
                StaffRestockPolicy.KeepsTaskQuarantined(
                    blocked.Copies,
                    ReferenceEquals(staff.task, blocked.Task)
                )
            )
            {
                return false;
            }

            Unresolved.Remove(staff);
        }

        if (staff.carrying <= 0)
        {
            return true;
        }

        if (staff.d == null || staff.task?.productId is not { Length: > 0 } productId)
        {
            return false;
        }

        HashSet<StaffAgent> settling = s_settling ??= [];
        if (!settling.Add(staff))
        {
            return false;
        }

        try
        {
            return Return(staff, productId);
        }
        finally
        {
            settling.Remove(staff);
        }
    }

    private static bool Return(StaffAgent staff, string id)
    {
        StockBox? source = staff.fromBox;
        int carried = staff.carrying;
        if (
            source != null
            && Matches(source, id)
            && source.Opened
            && !source.IsHeld
            && (source.transform.position - staff.fromPos).sqrMagnitude < 0.25f
            && StaffRestockPolicy.CanRestoreToSource(source.contents.count, carried)
        )
        {
            source.contents.count += carried;
            Complete(staff, carried);
            source.RefreshVisual();
            return true;
        }

        return ReturnToStorage(staff, id, carried);
    }

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Recovery reconciles proven storage credit and rethrows the original error."
    )]
    private static bool ReturnToStorage(StaffAgent staff, string id, int carried)
    {
        Vector3 near = staff.hasFrom ? staff.fromPos : staff.transform.position;
        Transfer? previous = s_transfer;
        var transfer = new Transfer(staff.d.g?.world, id, carried);
        s_transfer = transfer;
        StockBox? returned = null;
        try
        {
            returned = staff.d.ReturnToStorage(id, carried, near);
        }
        catch (Exception)
        {
            Unresolved.Add(staff, new UnresolvedReturn(staff.task, id, Copies: 0));
            throw;
        }
        finally
        {
            s_transfer = previous;
            ReconcileTransfer(staff, id, transfer, returned);
        }

        return staff.carrying == 0 && !Unresolved.TryGetValue(staff, out _);
    }

    private static void ReconcileTransfer(
        StaffAgent staff,
        string id,
        Transfer transfer,
        StockBox? returned
    )
    {
        int credited = transfer.ConfirmCredit(returned);
        if (credited == 0 && transfer.UnknownDestinationGainedStock(returned))
        {
            Unresolved.Remove(staff);
            Unresolved.Add(staff, new UnresolvedReturn(staff.task, id, staff.carrying));
            Complete(staff, staff.carrying);
            return;
        }

        Complete(staff, credited);
    }

    private sealed class Transfer(ShopWorld? world, string id, int carried)
    {
        private readonly Dictionary<StockBox, (BoxContents Contents, int Count)> _before = Snapshot(
            id
        );

        internal BoxContents? Contents { get; set; }
        internal StockBox? Destination { get; set; }

        internal bool CanSpawn(ShopWorld candidate, BoxContents contents) =>
            Contents is null
            && ReferenceEquals(world, candidate)
            && contents.count == carried
            && string.Equals(id, contents.productId, StringComparison.Ordinal);

        internal bool UnknownDestinationGainedStock(StockBox? returned)
        {
            if (Contents is null || Destination != null || returned != null)
            {
                return false;
            }

            foreach (StockBox box in StockBox.Live)
            {
                if (
                    box != null
                    && Matches(box, id)
                    && _before.TryGetValue(box, out var prior)
                    && box.contents.count > prior.Count
                )
                {
                    return true;
                }
            }

            return false;
        }

        internal int ConfirmCredit(StockBox? returned)
        {
            StockBox? candidate = Destination != null ? Destination : returned;
            if (
                candidate != null
                && Matches(candidate, id)
                && _before.TryGetValue(candidate, out var before)
            )
            {
                return ReferenceEquals(candidate.contents, before.Contents)
                    ? StaffRestockPolicy.ConfirmCredit(
                        before.Count,
                        candidate.contents.count,
                        carried
                    )
                    : 0;
            }

            StockBox? owned = FindExactSpawn();
            return owned != null && owned.contents.count is > 0 && owned.contents.count <= carried
                ? owned.contents.count
                : 0;
        }

        private StockBox? FindExactSpawn()
        {
            if (Contents is null)
            {
                return null;
            }

            StockBox? candidate = null;
            for (int i = 0; i < StockBox.Live.Count; i++)
            {
                StockBox box = StockBox.Live[i];
                if (box != null && ReferenceEquals(Contents, box.contents) && Matches(box, id))
                {
                    if (candidate != null)
                    {
                        return null;
                    }

                    candidate = box;
                }
            }

            return candidate;
        }

        private static Dictionary<StockBox, (BoxContents Contents, int Count)> Snapshot(string id)
        {
            var counts = new Dictionary<StockBox, (BoxContents, int)>();
            for (int i = 0; i < StockBox.Live.Count; i++)
            {
                StockBox box = StockBox.Live[i];
                if (box != null && Matches(box, id))
                {
                    counts.TryAdd(box, (box.contents, box.contents.count));
                }
            }

            return counts;
        }
    }

    private static bool Matches(StockBox box, string id) =>
        box.contents != null && string.Equals(box.ProductId, id, StringComparison.Ordinal);

    private static void Complete(StaffAgent staff, int credited)
    {
        staff.carrying = StaffRestockPolicy.RemainingInHands(staff.carrying, credited);
        if (staff.carrying == 0)
        {
            staff.fromBox = null;
            staff.hasFrom = false;
        }
    }
}
