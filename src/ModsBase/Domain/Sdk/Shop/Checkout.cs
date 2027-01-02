using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;

namespace DojinshiShop.ModsBase.Domain.Sdk.Shop;

[StructLayout(LayoutKind.Auto)]
public readonly record struct SessionView(
    Handle Register,
    long Revision,
    NamespacedId Step,
    IReadOnlyList<Item> Basket
)
{
    public Handle Register { get; } = Register;
    public long Revision { get; } = Revision;
    public NamespacedId Step { get; } = Step;
    public IReadOnlyList<Item> Basket { get; } = SnapshotList.Copy(Basket);
}

/// <summary>
/// Queries active checkout register sessions and emits checkout begin, scan, and clear lifecycle events.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Observes checkout sessions and basket scans without installing
/// overlapping Harmony patches on <c>Register.Begin</c>, <c>Register.ScanOne</c>, and <c>Register.Clear</c>.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.CheckoutAdapter</c>. Owns a single gateway per checkout
/// lifecycle signature, snapshots basket items immutably per session revision, and guarantees
/// finalizer-safe cleanup on exceptional exit.</para>
/// </remarks>
public interface ICheckout
{
    /// <summary>Queries the active checkout session snapshot for a register handle.</summary>
    IQuery<Handle, SessionView> Session { get; }

    /// <summary>Cancellable event emitted before a checkout session begins.</summary>
    IEventSource<Intent> Beginning { get; }

    /// <summary>Cancellable event emitted before an item is scanned at the register.</summary>
    IEventSource<Intent> Scanning { get; }

    /// <summary>Emitted after a checkout item scan completes.</summary>
    IEventSource<Change> Scanned { get; }

    /// <summary>Emitted after a checkout session clears.</summary>
    IEventSource<Change> Cleared { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct LayoutInput(
    Revision Session,
    Area Surface,
    IReadOnlyList<Area> Occupied,
    Area Goods
)
{
    public Revision Session { get; } = Session;
    public Area Surface { get; } = Surface;
    public IReadOnlyList<Area> Occupied { get; } = SnapshotList.Copy(Occupied);
    public Area Goods { get; } = Goods;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct LayoutPlan(Pose Target, int Stack, float Duration)
{
    public Pose Target { get; } = Target;
    public int Stack { get; } = Stack;
    public float Duration { get; } = Duration;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct CounterRequest(float WidthMeters, NamespacedId Profile)
{
    public float WidthMeters { get; } = WidthMeters;
    public NamespacedId Profile { get; } = Profile;
}

/// <summary>
/// Checkout motion phase evaluated by <see cref="ICounterLayout.Orient"/> (B01).
/// </summary>
public enum CheckoutPosePhase
{
    /// <summary>Initial item placement onto the counter surface.</summary>
    Place = 0,

    /// <summary>Presentation or reveal orientation before scanning.</summary>
    Reveal = 1,

    /// <summary>Counter reflow adjustment after neighboring items move.</summary>
    Reflow = 2,

    /// <summary>Motion endpoint transitioning an item into the customer's bag.</summary>
    Bag = 3,
}

/// <summary>
/// Full 3D pose carrying world or local position and quaternion rotation (B01).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct Pose3(Vector3 Position, Quaternion Rotation)
{
    public Vector3 Position { get; } = Position;
    public Quaternion Rotation { get; } = Rotation;
}

/// <summary>
/// Context passed to <see cref="ICounterLayout.Orient"/> for full-3D checkout item orientation (B01).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct LinePose(
    Revision Session,
    int LineIndex,
    NamespacedId Product,
    GoodsFormat Format,
    Vector3 Dimensions,
    Vector3 LocalCenter,
    CheckoutPosePhase Phase,
    Pose3 Target
)
{
    public Revision Session { get; } = Session;
    public int LineIndex { get; } = LineIndex;
    public NamespacedId Product { get; } = Product;
    public GoodsFormat Format { get; } = Format;
    public Vector3 Dimensions { get; } = Dimensions;
    public Vector3 LocalCenter { get; } = LocalCenter;
    public CheckoutPosePhase Phase { get; } = Phase;
    public Pose3 Target { get; } = Target;
}

/// <summary>
/// Composes checkout counter placement, bagging, geometry leases, and full-3D item orientation.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces conflicting Harmony postfixes on <c>Register.Begin</c>,
/// <c>Register.ScanOne</c>, and <c>CounterMove</c> (such as front-cover scanning vs. multi-row
/// counter layout mods).</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.CheckoutAdapter</c>. Composes <see cref="Orient"/>
/// (<see cref="LinePose"/> -&gt; <see cref="Pose3"/>) once per line before footprint validation,
/// writes rest pose, transform, and <c>CounterMove</c> endpoints atomically via the single checkout
/// owner, and reapplies cleanly on each new plan without ever accumulating height offsets.</para>
/// </remarks>
public interface ICounterLayout
{
    /// <summary>Decorates counter surface placement plans.</summary>
    IDecorators<LayoutInput, LayoutPlan> Place { get; }

    /// <summary>Decorates checkout bagging placement plans.</summary>
    IDecorators<LayoutInput, LayoutPlan> Bag { get; }

    /// <summary>Leases counter geometry profile dimensions.</summary>
    ILeaseBroker<Handle, CounterRequest> Geometry { get; }

    /// <summary>Decorates full-3D checkout item orientation and motion endpoints across phases (B01).</summary>
    IDecorators<LinePose, Pose3> Orient { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct Tender(Handle Session, NamespacedId Method, int DueYen, int PaidYen)
{
    public Handle Session { get; } = Session;
    public NamespacedId Method { get; } = Method;
    public int DueYen { get; } = DueYen;
    public int PaidYen { get; } = PaidYen;
}

/// <summary>
/// Currency denomination row category inside the register cash till (B02).
/// </summary>
public enum CurrencyKind
{
    /// <summary>Paper banknote denominations.</summary>
    Note = 0,

    /// <summary>Coin denominations.</summary>
    Coin = 1,
}

/// <summary>
/// Snapshot of a cash till denomination row and its fixed native slot poses (B02).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct TillRow(
    CurrencyKind Kind,
    IReadOnlyList<int> Denominations,
    IReadOnlyList<Pose> SlotPoses
)
{
    public CurrencyKind Kind { get; } = Kind;
    public IReadOnlyList<int> Denominations { get; } = SnapshotList.Copy(Denominations);
    public IReadOnlyList<Pose> SlotPoses { get; } = SnapshotList.Copy(SlotPoses);
}

/// <summary>
/// Permuted denomination ordering returned by <see cref="IPayments.Arrange"/> (B02).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct TillOrder(IReadOnlyList<int> Denominations)
{
    public IReadOnlyList<int> Denominations { get; } = SnapshotList.Copy(Denominations);
}

/// <summary>
/// Queries payment balances, decorates change calculation and till denomination layout, and emits payment events.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces private static <c>Register.TillSpots</c> reflection for
/// cash-tray reordering and supports custom payment/change rules.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.TillAdapter</c>. Binds static <c>Register.TillSpots</c>
/// once before <c>EnsureTill</c>, validates that <see cref="Arrange"/> returns a strict bijection
/// within each note/coin row while preserving decorative slots, caches per layout, and restores
/// only owned denomination values on teardown.</para>
/// </remarks>
public interface IPayments
{
    /// <summary>Queries yen due for an active checkout session handle.</summary>
    IQuery<Handle, int> Due { get; }

    /// <summary>Decorates change-due yen calculation for a tender.</summary>
    IDecorators<Tender, int> ChangeDue { get; }

    /// <summary>Cancellable event emitted before a payment commits.</summary>
    IEventSource<Intent> Paying { get; }

    /// <summary>Emitted after a payment settles.</summary>
    IEventSource<Change> Paid { get; }

    /// <summary>Decorates cash till denomination ordering within note and coin rows (B02).</summary>
    IDecorators<TillRow, TillOrder> Arrange { get; }
}
