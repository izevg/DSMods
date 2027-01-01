using System;
using System.Collections.Generic;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using DojinshiShop.ZeroDay.Contexts.CounterTapestry.Application;
using Hshop;
using Hshop.Game;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.CounterTapestry;

internal sealed class TapestryCheckout(Register register)
{
    [ThreadStatic]
    private static TapestryCheckout? s_current;

    [ThreadStatic]
    private static Bagging? s_bagging;

    private readonly TapestryCheckout? _previous = s_current;
    private readonly CheckoutSession? _oldSession = register.Session;
    private readonly HashSet<Product> _staged = [];
    private readonly CheckoutRollColumns _columns = new();
    private readonly List<Drop> _drops = [];
    private CheckoutSession? _owner;
    private Product? _pendingProduct;
    private float _dropOffset;

    internal static void BeforeBegin(Register __instance, out TapestryCheckout? __state)
    {
        __state = CounterTapestryModule.CanPatch ? new(__instance) : null;
        if (__state is not null)
        {
            s_current = __state;
        }
    }

    internal static void AfterBegin(
        TapestryCheckout? __state,
        bool __result,
        Exception? __exception
    )
    {
        if (__state is null)
        {
            return;
        }

        s_current = __state._previous;
        if (
            !__result
            || __exception is not null
            || !ReferenceEquals(__state._owner, __state.RegisterSession)
        )
        {
            try
            {
                using var cleanup = new TeardownScope();
                __state.ScheduleRelease(cleanup);
                foreach (Drop drop in __state._drops)
                {
                    cleanup.Register(() => drop.Restore(__state.OwnerRegister, __state._owner));
                }
            }
            catch (AggregateException cleanup) when (__exception is not null)
            {
                __exception.Data[nameof(TapestryCheckout)] = cleanup;
            }
        }
    }

    private Register OwnerRegister => register;
    private CheckoutSession? RegisterSession => register.Session;

    internal static float BeginThickness(Product product, float incoming, int column)
    {
        if (!CounterTapestryModule.CanPatch || s_current is not { } checkout)
        {
            return incoming;
        }

        return checkout.Stage(product, incoming, column);
    }

    private float Stage(Product product, float incoming, int column)
    {
        _pendingProduct = product;
        _dropOffset = _columns.Offset(column);
        CheckoutSession? session = register.Session;
        if (
            session is null
            || ReferenceEquals(_oldSession, session)
            || (_owner is not null && !ReferenceEquals(session, _owner))
        )
        {
            return incoming;
        }

        _owner = session;
        bool staged = CounterTapestryVisual.TryApplyRolledVisual(product, register, session);
        if (staged)
        {
            _staged.Add(product);
        }

        return _columns.Stage(column, incoming, staged).Thickness;
    }

    internal static CounterMove? BeginDrop(
        GameObject go,
        Vector3 to,
        Quaternion rotation,
        float time,
        float delay,
        float lift
    )
    {
        TapestryCheckout? scope = s_current;
        Product? product = scope?._pendingProduct;
        float offset = scope?._dropOffset ?? 0f;
        if (
            scope is null
            || product == null
            || offset == 0f
            || !ReferenceEquals(product.gameObject, go)
        )
        {
            return CounterMove.Go(go, to, rotation, time, delay, lift);
        }

        Transform transform = go.transform;
        var drop = new Drop(
            product,
            go.GetComponent<CounterMove>(),
            (transform.position, transform.rotation),
            to,
            rotation,
            offset
        );
        scope._drops.Add(drop);
        CounterMove? move = CounterMove.Go(go, to, rotation, time, delay, lift);
        drop.Move = move;
        return move;
    }

    internal static void BeforeScan(Register __instance, CounterItem it, out Bagging? __state)
    {
        __state =
            CounterTapestryModule.CanPatch && __instance.Session is { } session
                ? new Bagging(__instance, session, it, s_bagging)
                : null;
        if (__state is not null)
        {
            s_bagging = __state;
        }
    }

    internal static void AfterScan(Bagging? __state)
    {
        if (__state is not null)
        {
            s_bagging = __state.Previous;
            __state.RollbackIncompleteAdvance();
        }
    }

    internal static void TrackRolledScan(CounterItem item)
    {
        if (s_bagging is { } scope && ReferenceEquals(scope.Item, item))
        {
            scope.Rolled = true;
        }
    }

    internal static void AdvanceBagHeight(Register register, float height)
    {
        if (s_bagging is { Rolled: true } scope && scope.Owns(register))
        {
            scope.Advance = new CheckoutBagAdvance(register.baggedHeight, height);
        }

        register.baggedHeight = height;
    }

    internal static void ConfirmBagMotion(CounterMove? move)
    {
        if (s_bagging is { Rolled: true } scope)
        {
            scope.Launched =
                move != null
                && scope.Item != null
                && ReferenceEquals(scope.Item.GetComponent<CounterMove>(), move)
                && scope.Destination is Vector3 target
                && move.to.Equals(target)
                && move.enabled
                && !move.started
                && move.t == 0f
                && move.dur.Equals(0.32f)
                && move.lift.Equals(0.12f)
                && move.delay == 0f;
        }
    }

    internal static void TrackBagTarget(Vector3 target)
    {
        if (s_bagging is { Rolled: true } scope)
        {
            scope.Destination = target;
        }
    }

    internal sealed class Bagging(
        Register register,
        CheckoutSession session,
        CounterItem item,
        Bagging? previous
    )
    {
        internal readonly CounterItem Item = item;
        internal readonly Bagging? Previous = previous;
        internal bool Rolled;
        internal bool Launched;
        internal Vector3? Destination;
        internal CheckoutBagAdvance? Advance;

        internal bool Owns(Register candidate) =>
            ReferenceEquals(register, candidate) && ReferenceEquals(register.Session, session);

        internal void RollbackIncompleteAdvance()
        {
            if (Advance?.Rollback(register.baggedHeight, Owns(register), Launched) is float prior)
            {
                register.baggedHeight = prior;
            }
        }
    }

    internal static void BeforeClear(Register __instance, out TapestryCheckout? __state)
    {
        __state = null;
        if (!CounterTapestryModule.CanPatch || __instance.Session is not { } session)
        {
            return;
        }

        var checkout = new TapestryCheckout(__instance) { _owner = session };
        foreach (CounterItem item in __instance.items)
        {
            if (item != null && CounterTapestryVisual.Owns(item.product, __instance, session))
            {
                checkout._staged.Add(item.product);
            }
        }

        __state = checkout;
    }

    internal static void AfterClear(Register __instance, TapestryCheckout? __state)
    {
        if (__state is not null && !ReferenceEquals(__instance.Session, __state._owner))
        {
            using var cleanup = new TeardownScope();
            __state.ScheduleRelease(cleanup);
        }
    }

    private void ScheduleRelease(TeardownScope cleanup)
    {
        if (_owner is not { } owner)
        {
            return;
        }

        foreach (Product product in _staged)
        {
            cleanup.Register(() =>
                CounterTapestryVisual.RestoreUnrolledVisual(product, register, owner)
            );
        }
    }

    private sealed class Drop(
        Product product,
        CounterMove? prior,
        (Vector3 Position, Quaternion Rotation) start,
        Vector3 target,
        Quaternion rotation,
        float height
    )
    {
        internal CounterMove? Move { get; set; }

        internal void Restore(Register register, CheckoutSession? owner)
        {
            if (product == null || !ReferenceEquals(register.Session, owner))
            {
                return;
            }

            Vector3 delta = Vector3.up * height;
            CounterMove? current = product.GetComponent<CounterMove>();
            bool ownsMove =
                current != null
                && ReferenceEquals(Move, current)
                && current.to.Equals(target)
                && current.r1.Equals(rotation)
                && !current.started;
            if (ownsMove)
            {
                current!.to = target - delta;
            }

            Transform transform = product.transform;
            if (
                (
                    current == null
                    || ownsMove
                    || (ReferenceEquals(current, prior) && !current.enabled)
                ) && (transform.position, transform.rotation).Equals(start)
            )
            {
                transform.position = start.Position - delta;
            }

            if (
                product.TryGetComponent(out CounterItem item)
                && ReferenceEquals(item.register, register)
                && ReferenceEquals(item.product, product)
                && item.restPos.Equals(target)
                && item.restRot.Equals(rotation)
            )
            {
                item.restPos = target - delta;
            }
        }
    }
}
