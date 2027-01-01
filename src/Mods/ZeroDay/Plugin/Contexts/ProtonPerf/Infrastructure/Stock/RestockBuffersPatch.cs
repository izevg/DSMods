using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.Runtime.Patching;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using Hshop.Game.Depth;

namespace DojinshiShop.ZeroDay.Contexts.ProtonPerf;

internal static class RestockBuffersPatch
{
    internal sealed class Buffers
    {
        internal readonly Dictionary<string, ShelfSlot> Slots = new(StringComparer.Ordinal);
        internal readonly List<SlotStock> Rows = [];
        internal readonly List<DepthGame.RowStock> ReusableRows = [];
        internal Buffers? Previous;
        internal int ReservedRows;
    }

    [ThreadStatic]
    private static Buffers? s_active;

    [ThreadStatic]
    private static Buffers? s_spare;

    internal static MethodInfo Target()
    {
        return AccessTools.DeclaredMethod(
            typeof(DepthGame),
            nameof(DepthGame.NextRestock),
            [
                typeof(StockBox).MakeByRefType(),
                typeof(ShelfSlot).MakeByRefType(),
                typeof(string),
                typeof(string),
                typeof(Func<ShelfSlot, bool>),
                typeof(Func<StockBox, bool>),
            ]
        );
    }

    internal static void Acquire(out Buffers __state)
    {
        __state = s_spare ?? new Buffers();
        s_spare = null;
        __state.Previous = s_active;
        s_active = __state;
    }

    internal static void Release(Buffers? __state)
    {
        if (__state is null)
        {
            return;
        }

        // The planner returns slot and product IDs, so none of its tasks hold these rows.
        for (int index = 0; index < __state.ReservedRows; index++)
        {
            ClearRow(__state.ReusableRows[index]);
        }

        __state.Slots.Clear();
        __state.Rows.Clear();
        __state.ReservedRows = 0;
        s_active = __state.Previous;
        __state.Previous = null;
        s_spare = __state;
    }

    internal static IEnumerable<CodeInstruction> NextRestock(
        IEnumerable<CodeInstruction> instructions
    ) =>
        PatchInstructions.Rewrite(
            instructions,
            ProtonPerfModule.Admission,
            nameof(RestockBuffersPatch) + "." + nameof(NextRestock),
            RewriteNextRestock
        );

    private static List<CodeInstruction> RewriteNextRestock(List<CodeInstruction> code)
    {
        ReplaceConstructor<Dictionary<string, ShelfSlot>>(code, GetSlots);
        ReplaceConstructor<List<SlotStock>>(code, GetRows);
        ReplaceConstructor<DepthGame.RowStock>(code, ReserveRow);
        return code;
    }

    private static void ReplaceConstructor<T>(List<CodeInstruction> code, Func<T> factory)
    {
        ConstructorInfo constructor = AccessTools.DeclaredConstructor(typeof(T), []);
        int index = PatchInstructions.RequireSingle(
            code,
            instruction =>
                instruction.opcode == OpCodes.Newobj && Equals(instruction.operand, constructor),
            $"DepthGame.NextRestock {typeof(T).Name} constructor"
        );
        code[index].ReplaceWithCall(factory);
    }

    private static Dictionary<string, ShelfSlot> GetSlots() => s_active!.Slots;

    private static List<SlotStock> GetRows() => s_active!.Rows;

    private static DepthGame.RowStock ReserveRow()
    {
        Buffers buffers = s_active!;
        int index = buffers.ReservedRows;
        if (index == buffers.ReusableRows.Count)
        {
            buffers.ReusableRows.Add(new DepthGame.RowStock());
        }

        buffers.ReservedRows++;
        return buffers.ReusableRows[index];
    }

    private static void ClearRow(DepthGame.RowStock row)
    {
        row.k = null;
        row.slot = null;
        row.productId = null;
        row.lines = null;
        row.lineCounts = null;
        row.formats = null;
        row.locked = null;
    }
}
