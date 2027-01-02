using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.Content;

[StructLayout(LayoutKind.Auto)]
public readonly record struct FurnitureSpec(
    TextRef Title,
    Asset Model,
    Area Footprint,
    int PriceYen,
    NamespacedId Category
)
{
    public TextRef Title { get; } = Title;
    public Asset Model { get; } = Model;
    public Area Footprint { get; } = Footprint;
    public int PriceYen { get; } = PriceYen;
    public NamespacedId Category { get; } = Category;
}

public interface IFurnitureCatalog
{
    IContentRegistry<FurnitureSpec> Furniture { get; }
    IQuery<WorldKey, IReadOnlyList<NamespacedId>> Offers { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct FixtureView(
    NamespacedId Furniture,
    Pose Pose,
    NamespacedId Room,
    long Revision
)
{
    public NamespacedId Furniture { get; } = Furniture;
    public Pose Pose { get; } = Pose;
    public NamespacedId Room { get; } = Room;
    public long Revision { get; } = Revision;
}

public interface IFixtures
{
    IQuery<Handle, FixtureView> At { get; }
    IEventSource<Intent> Changing { get; }
    IEventSource<Change> Changed { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct FinishSpec(
    TextRef Name,
    Asset Surface,
    NamespacedId Room,
    int PriceYen
)
{
    public TextRef Name { get; } = Name;
    public Asset Surface { get; } = Surface;
    public NamespacedId Room { get; } = Room;
    public int PriceYen { get; } = PriceYen;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct FinishPick(Handle Room, NamespacedId Finish)
{
    public Handle Room { get; } = Room;
    public NamespacedId Finish { get; } = Finish;
}

public interface IDecorCatalog
{
    IContentRegistry<FinishSpec> Finishes { get; }
    ICommand<FinishPick> Select { get; }
    IQuery<WorldKey, IReadOnlyList<NamespacedId>> Rooms { get; }
}
