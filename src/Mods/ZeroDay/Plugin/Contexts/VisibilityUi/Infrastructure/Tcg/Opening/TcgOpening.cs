using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ZeroDay.Contexts.VisibilityUi.Application;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using Hshop.Tcg;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.VisibilityUi;

internal static class TcgOpening
{
    [ThreadStatic]
    private static TcgOpeningTransaction<OpeningCall>? s_opening;

    internal static OpeningCall? Current => s_opening?.Current;

    internal static bool CanStart =>
        VisibilityUiModule.CanPatch && Current is null && OpeningGameCalls.Current.Active == null;

    internal static bool IsShippedSet(string? setId) =>
        setId is not null && Array.IndexOf(TcgSet.Shipped, setId) >= 0;

    internal static bool IsNativePack(ProductData? data) =>
        data != null
        && data.format == ProductFormat.TcgPack
        && TcgCatalogue.IsPack(data.id)
        && IsShippedSet(TcgCatalogue.SetOf(data.id))
        && ReferenceEquals(data, TcgGame.Data(data.id));

    internal static Func<bool>? SelectRoute(
        TcgGame owner,
        string? setId,
        string source,
        bool native,
        PlayerHands? hands = null,
        Product? pack = null
    )
    {
        TcgSet? set = string.IsNullOrEmpty(setId) ? null : TcgSet.Load(setId);
        return native || set is null ? () => TryOpen(owner, setId, set, source, hands, pack) : null;
    }

    private static bool TryOpen(
        TcgGame owner,
        string? setId,
        TcgSet? set,
        string source,
        PlayerHands? hands,
        Product? pack
    )
    {
        if (
            setId is null
            || set is null
            || !string.Equals(set.id, setId, StringComparison.Ordinal)
            || !CanStart
            || owner.game == null
            || owner.collection is not { } collection
        )
        {
            return false;
        }

        ProductData? data = TcgGame.Data(TcgCatalogue.PackId(set));
        if (
            !IsNativePack(data)
            || !ReferenceEquals(ShopWorld.Extra.GetValueOrDefault(data!.id), data)
        )
        {
            return false;
        }

        if (
            hands is null
                ? collection.Promo(setId) <= 0
                : !HeldPackDebit.CanReserve(hands, pack, data!, setId)
        )
        {
            return false;
        }

        var call = new OpeningCall(owner, collection, set, source, hands, pack);
        var transaction = s_opening ??= new TcgOpeningTransaction<OpeningCall>();
        return transaction.Run(call, () => Dispatch(owner, setId, source, call), call.RestoreUi);
    }

    private static bool Dispatch(TcgGame owner, string setId, string source, OpeningCall call)
    {
        try
        {
            return OpeningGameCalls.Current.Start(owner, setId, source) && call.Committed;
        }
        catch (OpeningRejected error) when (ReferenceEquals(error.Call, call))
        {
            return false;
        }
    }

    internal static void InsertRoute(
        List<CodeInstruction> body,
        int index,
        ILGenerator generator,
        Delegate select,
        params CodeInstruction[] arguments
    )
    {
        Label native = generator.DefineLabel();
        var pop = new CodeInstruction(OpCodes.Pop);
        PatchInstructions.AddLabel(pop, native);
        PatchInstructions.InsertBefore(
            body,
            index,
            [
                .. arguments,
                PatchInstructions.Call(select),
                new(OpCodes.Dup),
                new(OpCodes.Brfalse, native),
                new(
                    OpCodes.Callvirt,
                    AccessTools.Method(typeof(Func<bool>), nameof(Func<bool>.Invoke))
                ),
                new(OpCodes.Ret),
                pop,
            ]
        );
    }
}

[SuppressMessage(
    "Design",
    "CA1032",
    Justification = "A rejection identifies the opening call that may handle it."
)]
[SuppressMessage(
    "Design",
    "CA1064",
    Justification = "The rejection is consumed inside its owning call."
)]
internal sealed class OpeningRejected(OpeningCall call) : Exception
{
    internal OpeningCall Call { get; } = call;
}
