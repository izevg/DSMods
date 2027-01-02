using System;
using System.Collections.Generic;
using System.Reflection;
using DojinshiShop.ModsBase.Runtime.Patching;
using HarmonyLib;
using Hshop;
using Hshop.Build;
using Hshop.Game;

namespace DojinshiShop.ZeroDay.Contexts.VisualRendering;

internal static class FigureRestorationPatches
{
    internal static void Add(PatchPlan plan)
    {
        plan.Patch(
            AccessTools.DeclaredMethod(typeof(InspectMode), "Lift"),
            prefix: First(InspectStart),
            postfix: Hook(InspectCompleted),
            finalizer: Hook(InspectFailed)
        );
        plan.Patch(
            AccessTools.DeclaredMethod(typeof(InspectMode), nameof(InspectMode.End)),
            prefix: First(FigureRuntime.Restore),
            finalizer: Hook(InspectEnded)
        );
        plan.Patch(
            AccessTools.DeclaredMethod(typeof(Register), nameof(Register.Begin)),
            prefix: First(CheckoutStart),
            finalizer: Hook(CheckoutFailed)
        );
        plan.Patch(
            AccessTools.DeclaredMethod(typeof(Register), nameof(Register.Bag)),
            prefix: First(Bag)
        );
        plan.Patch(
            AccessTools.DeclaredMethod(
                typeof(Register),
                nameof(Register.Clear),
                [typeof(bool), typeof(bool)]
            ),
            prefix: First(FigureRuntime.Restore),
            finalizer: Hook(Clear)
        );
        Mutation(
            plan,
            AccessTools.DeclaredMethod(typeof(SlotPlacer), nameof(SlotPlacer.Detach)),
            Detach
        );
        Mutation(plan, AccessTools.DeclaredMethod(typeof(ShelfItem), "OnDisable"), ShelfDisabled);
        foreach (
            string method in new[]
            {
                nameof(Product.SetLook),
                nameof(Product.SetData),
                nameof(Product.Apply),
                "OnDisable",
            }
        )
        {
            Mutation(plan, AccessTools.DeclaredMethod(typeof(Product), method), ProductChanged);
        }

        AddCarryHooks(plan);
        RestoreBefore(plan, typeof(HsRenderBudget), nameof(HsRenderBudget.Stock));
        RestoreBefore(plan, typeof(HsRenderBudget), nameof(HsRenderBudget.Rebuild));
        RestoreBefore(plan, typeof(HsRenderBudget), nameof(HsRenderBudget.Restore));
        RestoreBefore(plan, typeof(StockBatcher), nameof(StockBatcher.Pin));
    }

    private static void AddCarryHooks(PatchPlan plan)
    {
        Mutation(
            plan,
            AccessTools.DeclaredMethod(
                typeof(PlayerHands),
                nameof(PlayerHands.Pickup),
                [typeof(Product)]
            ),
            ProductArgument
        );
        Mutation(
            plan,
            AccessTools.DeclaredMethod(
                typeof(PlayerHands),
                nameof(PlayerHands.Pickup),
                [typeof(Carryable)]
            ),
            CarryArgument
        );
        Mutation(
            plan,
            AccessTools.DeclaredMethod(typeof(PlayerHands), nameof(PlayerHands.AddToStack)),
            ProductArgument
        );
        Mutation(
            plan,
            AccessTools.DeclaredMethod(typeof(Carryable), nameof(Carryable.Pickup)),
            CarryInstance
        );
        Mutation(
            plan,
            AccessTools.DeclaredMethod(typeof(Carryable), nameof(Carryable.HoldAt)),
            CarryInstance
        );
    }

    private static void Mutation(PatchPlan plan, MethodInfo? original, Delegate hook) =>
        plan.Patch(original, prefix: First(hook), finalizer: Hook(MutationFinished));

    private static void RestoreBefore(
        PatchPlan plan,
        Type type,
        string method,
        Type[]? parameters = null
    ) =>
        plan.Patch(
            AccessTools.DeclaredMethod(type, method, parameters),
            prefix: First(WorldRenderScope.Restore)
        );

    private static HarmonyMethod First(Delegate hook) =>
        new(hook.Method) { priority = Priority.First };

    private static HarmonyMethod Hook(Delegate hook) => new(hook.Method);

    private static void InspectStart() => FigureRuntime.Inspection(active: true);

    private static void InspectCompleted(bool __result)
    {
        if (!__result)
            FigureRuntime.Inspection(active: false);
    }

    private static Exception? InspectFailed(Exception? __exception)
    {
        if (__exception is not null)
            FigureRuntime.Inspection(active: false);
        return __exception;
    }

    private static Exception? InspectEnded(Exception? __exception)
    {
        FigureRuntime.Inspection(active: false);
        return __exception;
    }

    private static void Detach(ShelfItem __0, out Product? __state) =>
        __state = FigureRuntime.BeginMutation(__0 == null ? null : __0.product);

    private static void ShelfDisabled(ShelfItem __instance, out Product? __state) =>
        __state = FigureRuntime.BeginMutation(__instance.product);

    private static void ProductChanged(Product __instance, out Product? __state) =>
        __state = FigureRuntime.BeginMutation(__instance, geometryChanged: true);

    private static void ProductArgument(Product __0, out Product? __state) =>
        __state = FigureRuntime.BeginMutation(__0);

    private static void CarryArgument(Carryable __0, out Product? __state) =>
        __state = BeginCarry(__0);

    private static void CarryInstance(Carryable __instance, out Product? __state) =>
        __state = BeginCarry(__instance);

    private static Product? BeginCarry(Carryable? carry)
    {
        FigureRuntime.Restore();
        return FigureRuntime.HasBindings && carry != null
            ? FigureRuntime.BeginMutation(carry.GetComponent<Product>())
            : null;
    }

    private static Exception? MutationFinished(Product? __state, Exception? __exception)
    {
        FigureRuntime.EndMutation(__state);
        return __exception;
    }

    private static void CheckoutStart(Register __instance, List<Product>? __1) =>
        FigureRuntime.Checkout(__instance, __1);

    private static Exception? CheckoutFailed(
        Register __instance,
        bool __result,
        Exception? __exception
    )
    {
        if (!__result || __exception is not null)
            FigureRuntime.ClearCheckout(__instance);
        return __exception;
    }

    private static void Bag(Register __instance)
    {
        var products = new List<Product>(__instance.items.Count);
        foreach (CounterItem item in __instance.items)
        {
            if (item != null && item.product != null)
                products.Add(item.product);
        }

        FigureRuntime.Checkout(__instance, products);
    }

    private static Exception? Clear(Register __instance, Exception? __exception)
    {
        if (__exception is null)
        {
            FigureRuntime.ClearCheckout(__instance);
        }

        return __exception;
    }
}
