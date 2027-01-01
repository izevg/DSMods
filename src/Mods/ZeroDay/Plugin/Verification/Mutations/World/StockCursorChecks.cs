using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DojinshiShop.ModsBase.Runtime.Verification.World;
using Hshop;
using Hshop.Game;
using Hshop.Game.Cleaning;
using Hshop.Game.Depth;
using Hshop.Tcg;
using UnityEngine;
using GameFloorPlan = Hshop.Game.Depth.FloorPlan;

namespace DojinshiShop.ZeroDay.Verification;

internal static class StockCursorChecks
{
    internal static void VerifyStockBatcherCursorAfterRemoval()
    {
        var savedList = new List<StockBatcher.Batch>(StockBatcher.list);
        var savedBatches = new Dictionary<ShelfSlot, StockBatcher.Batch>(StockBatcher.batches);
        var savedDirty = new HashSet<StockBatcher.Batch>(StockBatcher.dirty);
        var savedAwake = new List<StockBatcher.Batch>(StockBatcher.awake);
        var savedHeap = new List<(double at, int stamp, StockBatcher.Batch b)>(StockBatcher.heap);
        var savedPending = new List<StockBatcher.Batch>(StockBatcher.pending0);
        int savedRefresh = StockBatcher.refreshCursor;
        int savedCheck = StockBatcher.checkCursor;
        int savedLastTickFrame = StockBatcher.lastTickFrame;
        bool savedHold = StockBatcher.Hold;
        bool savedLoading = StockBatcher.Loading;
        var tempHosts = new List<GameObject>(42);
        try
        {
            StockBatcher.Hold = false;
            StockBatcher.Loading = false;
            StockBatcher.dirty.Clear();
            StockBatcher.batches.Clear();
            StockBatcher.awake.Clear();
            StockBatcher.heap.Clear();
            StockBatcher.pending0.Clear();

            RunDeadBeforeLiveCursorCase(tempHosts);
            RunLastAndOnlyRemovalCases(tempHosts);
        }
        finally
        {
            StockBatcher.awake.Clear();
            StockBatcher.awake.AddRange(savedAwake);
            StockBatcher.heap.Clear();
            StockBatcher.heap.AddRange(savedHeap);
            StockBatcher.pending0.Clear();
            StockBatcher.pending0.AddRange(savedPending);
            StockBatcher.lastTickFrame = savedLastTickFrame;
            RestoreStockBatcherState(
                savedList,
                savedBatches,
                savedDirty,
                savedRefresh,
                savedCheck,
                savedHold,
                savedLoading,
                tempHosts
            );
        }
    }

    private static void RunDeadBeforeLiveCursorCase(List<GameObject> tempHosts)
    {
        StockBatcher.Batch dead = CreateDeadBatch("HsVerifyDead0");
        StockBatcher.Batch shiftedLive = CreateLiveBatch(tempHosts, "HsVerifyShifted");
        var fillers = new StockBatcher.Batch[39];
        for (int i = 0; i < fillers.Length; i++)
        {
            fillers[i] = CreateLiveBatch(tempHosts, $"HsVerifyFiller_{i}");
        }

        StockBatcher.list.Clear();
        StockBatcher.batches.Clear();
        StockBatcher.dirty.Clear();
        StockBatcher.list.Add(dead);
        StockBatcher.list.Add(shiftedLive);
        for (int i = 0; i < fillers.Length; i++)
        {
            StockBatcher.list.Add(fillers[i]);
        }

        StockBatcher.refreshCursor = StockBatcher.list.Count - 1;
        StockBatcher.checkCursor = 0;
        StockBatcher.lastTickFrame = -1;
        StockBatcher.Tick();

        VerificationAssert.That(
            StockBatcher.list.Count == 40,
            $"Dead batch was not removed (count={StockBatcher.list.Count})."
        );
        VerificationAssert.That(
            shiftedLive.boxKnown,
            "Shifted live batch after dead slot removal was skipped by refreshCursor."
        );
    }

    private static void RunLastAndOnlyRemovalCases(List<GameObject> tempHosts)
    {
        StockBatcher.Batch lastSurvivor = CreateLiveBatch(tempHosts, "HsVerifyLastSurvivor");
        StockBatcher.Batch deadLast = CreateDeadBatch("HsVerifyDeadLast");
        StockBatcher.list.Clear();
        StockBatcher.batches.Clear();
        StockBatcher.dirty.Clear();
        StockBatcher.list.Add(lastSurvivor);
        StockBatcher.list.Add(deadLast);
        StockBatcher.refreshCursor = 0;
        StockBatcher.lastTickFrame = -1;
        StockBatcher.Tick();
        VerificationAssert.That(
            StockBatcher.list.Count == 1 && lastSurvivor.boxKnown,
            "Removal of last slot failed to service remaining batch."
        );

        StockBatcher.Batch deadOnly = CreateDeadBatch("HsVerifyDeadOnly");
        StockBatcher.list.Clear();
        StockBatcher.batches.Clear();
        StockBatcher.dirty.Clear();
        StockBatcher.list.Add(deadOnly);
        StockBatcher.refreshCursor = 0;
        StockBatcher.lastTickFrame = -1;
        StockBatcher.Tick();
        VerificationAssert.That(StockBatcher.list.Count == 0, "Only dead slot was not removed.");
    }

    private static void RestoreStockBatcherState(
        List<StockBatcher.Batch> savedList,
        Dictionary<ShelfSlot, StockBatcher.Batch> savedBatches,
        HashSet<StockBatcher.Batch> savedDirty,
        int savedRefresh,
        int savedCheck,
        bool savedHold,
        bool savedLoading,
        List<GameObject> tempHosts
    )
    {
        StockBatcher.list.Clear();
        StockBatcher.list.AddRange(savedList);
        StockBatcher.batches.Clear();
        foreach (KeyValuePair<ShelfSlot, StockBatcher.Batch> kv in savedBatches)
        {
            StockBatcher.batches[kv.Key] = kv.Value;
        }

        StockBatcher.dirty.Clear();
        foreach (StockBatcher.Batch b in savedDirty)
        {
            StockBatcher.dirty.Add(b);
        }

        StockBatcher.refreshCursor = savedRefresh;
        StockBatcher.checkCursor = savedCheck;
        StockBatcher.Hold = savedHold;
        StockBatcher.Loading = savedLoading;
        for (int i = 0; i < tempHosts.Count; i++)
        {
            if (tempHosts[i] != null)
            {
                UnityEngine.Object.Destroy(tempHosts[i]);
            }
        }
    }

    private static StockBatcher.Batch CreateDeadBatch(string name)
    {
        var go = new GameObject(name);
        ShelfSlot slot = go.AddComponent<ShelfSlot>();
        UnityEngine.Object.DestroyImmediate(go);
        return new StockBatcher.Batch { slot = slot, active = true };
    }

    private static StockBatcher.Batch CreateLiveBatch(List<GameObject> hosts, string name)
    {
        var go = new GameObject(name);
        hosts.Add(go);
        ShelfSlot slot = go.AddComponent<ShelfSlot>();
        var batch = new StockBatcher.Batch
        {
            slot = slot,
            active = true,
            built = true,
            stale = false,
            lookOnly = true,
            inAwake = true,
            boxKnown = false,
            local = new Bounds(Vector3.zero, Vector3.one * 0.2f),
        };
        batch.members.Add(default);
        return batch;
    }
}
