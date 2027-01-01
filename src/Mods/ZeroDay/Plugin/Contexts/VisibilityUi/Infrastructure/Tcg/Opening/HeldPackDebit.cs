using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Hshop;
using Hshop.Game;
using Hshop.Tcg;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.VisibilityUi;

internal enum HeldPlacement
{
    Retained,
    Advanced,
}

internal sealed class HeldPackDebit(PlayerHands hands, Product pack)
{
    private static readonly ConditionalWeakTable<PlayerHands, HeldPackDebit> Unresolved = new();
    private static readonly ConditionalWeakTable<Product, HeldPackDebit> UnresolvedPacks = new();

    private readonly Carryable _carryable = hands.Held;
    private readonly Carryable[] _stack = hands.Stack.ToArray();
    private readonly ProductData _data = pack.data;
    private readonly Texture2D _cover = pack.data.cover;
    private readonly Texture2D _skin = pack.data.skin;
    private readonly GameObject _prefab = pack.data.prefab;
    private readonly string _id = pack.data.id;
    private readonly string _title = pack.data.title;
    private ExceptionDispatchInfo? _placementError;

    internal static bool CanReserve(
        PlayerHands hands,
        Product? pack,
        ProductData data,
        string setId
    )
    {
        if (
            pack == null
            || !ReferenceEquals(pack.data, data)
            || Unresolved.TryGetValue(hands, out _)
            || UnresolvedPacks.TryGetValue(pack, out _)
        )
        {
            return false;
        }

        return HasCanonicalArt(data, setId);
    }

    private static bool HasCanonicalArt(ProductData data, string setId)
    {
        TcgLibrary library = TcgLibrary.Load();
        if (
            library == null
            || library.packPrefab == null
            || data.format != ProductFormat.TcgPack
            || data.packaging != GoodsPack.PillowHolo
        )
        {
            return false;
        }

        Texture2D front = library.PackFront(setId);
        Texture2D skin = library.PackSkin(setId);
        Texture2D cover = front != null ? front : skin;
        return cover != null
            && ReferenceEquals(data.cover, cover)
            && ReferenceEquals(data.skin, skin)
            && ReferenceEquals(data.prefab, library.packPrefab);
    }

    internal bool IsHeldBy(PlayerHands candidate) =>
        ReferenceEquals(hands, candidate)
        && _carryable != null
        && _carryable.IsHeld
        && ReferenceEquals(hands.Held, _carryable)
        && StackMatches(0)
        && PackUnchanged;

    private bool PackUnchanged =>
        pack != null
        && _carryable != null
        && ReferenceEquals(OpeningGameCalls.Current.ProductOf(_carryable), pack)
        && ReferenceEquals(pack.data, _data)
        && string.Equals(_data.id, _id, StringComparison.Ordinal)
        && ReferenceEquals(_data, ShopWorld.Extra.GetValueOrDefault(_id))
        && ReferenceEquals(_data, TcgGame.Data(_id))
        && ReferenceEquals(_cover, _data.cover)
        && ReferenceEquals(_skin, _data.skin)
        && ReferenceEquals(_prefab, _data.prefab)
        && _data.format == ProductFormat.TcgPack
        && _data.packaging == GoodsPack.PillowHolo;

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Placement exceptions are rethrown after checking stock ownership."
    )]
    internal HeldPlacement Place()
    {
        if (!IsHeldBy(hands) || _stack.Any(carry => carry == null || !carry.IsHeld))
        {
            return HeldPlacement.Retained;
        }

        var pose = new HeldPose(_carryable);
        Carryable? placed = null;
        try
        {
            placed = OpeningGameCalls.Current.PlacePack(hands);
        }
        catch (Exception error)
        {
            _placementError = ExceptionDispatchInfo.Capture(error);
        }

        OpeningGameCalls.HeldGeometry? current =
            _carryable != null ? OpeningGameCalls.Current.ReadGeometry(_carryable) : null;
        if (_carryable != null && current is not null && CanRestorePartial(pose, current))
        {
            pose.Restore(_carryable);
            _placementError?.Throw();
            return HeldPlacement.Retained;
        }

        if (current is null || (_placementError is null && !ReferenceEquals(placed, _carryable)))
        {
            Quarantine();
            throw new InvalidOperationException(
                "The TCG pack placement could not prove ownership of the stock debit.",
                _placementError?.SourceException
            );
        }

        return HeldPlacement.Advanced;
    }

    internal bool ProvesAdvance(PlayerHands? current, string setId) =>
        ReferenceEquals(current, hands)
        && _carryable != null
        && IsExactAdvance(OpeningGameCalls.Current.ReadGeometry(_carryable))
        && HasCanonicalArt(_data, setId);

    internal void Quarantine()
    {
        _ = Unresolved.GetValue(hands, _ => this);
        _ = UnresolvedPacks.GetValue(pack, _ => this);
    }

    private bool CanRestorePartial(HeldPose pose, OpeningGameCalls.HeldGeometry current) =>
        PackUnchanged
        && ReferenceEquals(hands.Held, _carryable)
        && StackMatches(0)
        && (current.Parent == null || ReferenceEquals(current.Parent, pose.Geometry.Parent));

    private bool IsExactAdvance(OpeningGameCalls.HeldGeometry current) =>
        PackUnchanged
        && !_carryable.IsHeld
        && _carryable.shelved
        && current.Parent == null
        && current.Position.Equals(Vector3.zero)
        && current.Rotation.Equals(Quaternion.identity)
        && ReferenceEquals(hands.Held, _stack.FirstOrDefault())
        && _stack.All(carry => carry != null && carry.IsHeld)
        && StackMatches(_stack.Length == 0 ? 0 : 1);

    private bool StackMatches(int offset)
    {
        if (hands.Stack.Count != _stack.Length - offset)
        {
            return false;
        }

        for (int i = 0; i < hands.Stack.Count; i++)
        {
            if (!ReferenceEquals(hands.Stack[i], _stack[i + offset]))
            {
                return false;
            }
        }

        return true;
    }

    internal void Finish(ShopGame game)
    {
        OpeningGameCalls.Current.Consume(_carryable, game, _id, _title);
        _placementError?.Throw();
    }

    private sealed class HeldPose(Carryable carry)
    {
        internal OpeningGameCalls.HeldGeometry Geometry { get; } =
            OpeningGameCalls.Current.ReadGeometry(carry);
        private readonly Transform _savedParent = carry.savedParent;
        private readonly Transform[] _savedTransforms = carry.savedTransforms;
        private readonly int[] _savedLayers = carry.savedLayers;
        private readonly Quaternion _pickupRotation = carry.PickupRotation;
        private readonly float _pickupYaw = carry.PickupYaw;
        private readonly Vector3 _holdPosition = carry.holdPos;
        private readonly Quaternion _holdRotation = carry.holdRot;
        private readonly float _holdProgress = carry.lerp;
        private readonly bool _shelved = carry.shelved;

        internal void Restore(Carryable carry)
        {
            if (!carry.IsHeld)
            {
                OpeningGameCalls.Current.GrabPack(carry, Geometry.Parent);
                carry.savedParent = _savedParent;
                carry.savedTransforms = _savedTransforms;
                carry.savedLayers = _savedLayers;
                carry.PickupRotation = _pickupRotation;
                carry.PickupYaw = _pickupYaw;
                carry.shelved = _shelved;
            }

            OpeningGameCalls.Current.RestoreGeometry(carry, Geometry);
            carry.holdPos = _holdPosition;
            carry.holdRot = _holdRotation;
            carry.lerp = _holdProgress;
        }
    }
}
