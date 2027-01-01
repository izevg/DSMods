using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Hshop;
using Hshop.Game;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;

internal static class CounterMovePatches
{
    internal static void AfterGo(CounterMove? __result, bool __runOriginal)
    {
        if (__runOriginal && __result != null)
        {
            CounterMoveAdapter.RecordGo(__result);
        }
    }

    internal static bool BeforeMoveUpdate(CounterMove __instance)
    {
        if (
            __instance.delay > 0f
            || __instance.started
            || !CounterMoveAdapter.TakeDelayedLaunch(__instance, out var register, out var origin)
        )
        {
            return true;
        }

        if (
            origin.Equals(CounterMoveAdapter.ActualPose(__instance.transform))
            && RegisterGoods.PermitDelayedLaunch(register)
        )
        {
            return true;
        }

        RegisterGoods.Clear(register);
        return false;
    }
}
