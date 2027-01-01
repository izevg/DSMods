using System;
using System.Collections;
using System.Collections.Generic;
using Hshop;
using Hshop.Game;
using Hshop.Tcg;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.VisibilityUi;

internal class OpeningGameCalls
{
    internal sealed record HeldGeometry(
        Transform? Parent,
        Vector3 LocalPosition,
        Quaternion LocalRotation,
        Vector3 Position,
        Quaternion Rotation
    );

    [ThreadStatic]
    private static OpeningGameCalls? s_override;

    private static readonly OpeningGameCalls Shipping = new();

    internal static OpeningGameCalls Current => s_override ?? Shipping;

    internal virtual TcgPackOpening? Active => TcgPackOpening.Active;

    internal virtual CursorLockMode CursorMode
    {
        get => Cursor.lockState;
        set => Cursor.lockState = value;
    }

    internal virtual bool CursorVisible
    {
        get => Cursor.visible;
        set => Cursor.visible = value;
    }

    internal virtual bool Start(TcgGame owner, string setId, string source) =>
        owner.StartOpening(setId, source);

    internal virtual void SetModal(ShopGame shop, bool modal) => shop.SetModal(modal);

    internal virtual TcgPackOpening? Begin(
        TcgSet set,
        List<TcgPull> pulls,
        Camera cam,
        ProductData data,
        Action<List<TcgPull>> onDone
    ) => TcgPackOpening.Begin(set, pulls, cam, data, onDone);

    internal virtual bool Wait(MonoBehaviour owner, IEnumerator wait) =>
        owner.StartCoroutine(wait) is not null;

    internal virtual void Finish(TcgPackOpening opening) => opening.Finish(keep: false);

    internal virtual Product? HeldProduct(PlayerHands hands) => hands.HeldProduct;

    internal virtual Product? ProductOf(Carryable carryable) => carryable.GetComponent<Product>();

    internal virtual Carryable? PlacePack(PlayerHands hands) =>
        hands.PlaceHeldAt(Vector3.zero, Quaternion.identity, null);

    internal virtual void GrabPack(Carryable carryable, Transform? parent) =>
        carryable.Grab(parent);

    internal virtual HeldGeometry ReadGeometry(Carryable carryable)
    {
        Transform transform = carryable.transform;
        return new HeldGeometry(
            transform.parent,
            transform.localPosition,
            transform.localRotation,
            transform.position,
            transform.rotation
        );
    }

    internal virtual void RestoreGeometry(Carryable carryable, HeldGeometry geometry)
    {
        Transform transform = carryable.transform;
        if (!ReferenceEquals(transform.parent, geometry.Parent))
        {
            transform.SetParent(geometry.Parent, worldPositionStays: false);
        }

        transform.localPosition = geometry.LocalPosition;
        transform.localRotation = geometry.LocalRotation;
    }

    internal virtual void Consume(Carryable carryable, ShopGame game, string id, string title)
    {
        UnityEngine.Object.Destroy(carryable.gameObject);
        game.Log($"TCG: opened a {title} from stock (¥{game.state.Price(id):N0} at the till)");
    }

    internal static IDisposable UseForTest(OpeningGameCalls calls)
    {
        var restore = new Restore(s_override);
        s_override = calls;
        return restore;
    }

    private sealed class Restore(OpeningGameCalls? previous) : IDisposable
    {
        public void Dispose() => s_override = previous;
    }
}
