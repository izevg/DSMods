using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.Content;

[StructLayout(LayoutKind.Auto)]
public readonly record struct LookSpec(
    NamespacedId Archetype,
    Asset Body,
    NamespacedId Outfit,
    NamespacedId Motion
)
{
    public NamespacedId Archetype { get; } = Archetype;
    public Asset Body { get; } = Body;
    public NamespacedId Outfit { get; } = Outfit;
    public NamespacedId Motion { get; } = Motion;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct LookInput(NamespacedId Role, IReadOnlyList<NamespacedId> Eligible)
{
    public NamespacedId Role { get; } = Role;
    public IReadOnlyList<NamespacedId> Eligible { get; } = SnapshotList.Copy(Eligible);
}

public interface ICharacterCatalog
{
    IContentRegistry<LookSpec> Looks { get; }
    IDecorators<LookInput, NamespacedId> Choose { get; }
    IQuery<Handle, NamespacedId> Inspect { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct OutfitSpec(
    Asset Garment,
    NamespacedId Fabric,
    IReadOnlyList<Asset> Accessories,
    Asset? Hair,
    Asset? Makeup
)
{
    public Asset Garment { get; } = Garment;
    public NamespacedId Fabric { get; } = Fabric;
    public IReadOnlyList<Asset> Accessories { get; } = SnapshotList.Copy(Accessories);
    public Asset? Hair { get; } = Hair;
    public Asset? Makeup { get; } = Makeup;
}

public interface IWardrobe
{
    IContentRegistry<OutfitSpec> Outfits { get; }
    IQuery<Handle, NamespacedId> Worn { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct MotionSpec(Asset Clips, NamespacedId Rig, float PlaybackRate)
{
    public Asset Clips { get; } = Clips;
    public NamespacedId Rig { get; } = Rig;
    public float PlaybackRate { get; } = PlaybackRate;
}

public interface ICharacterMotion
{
    IContentRegistry<MotionSpec> Motions { get; }
    IQuery<Handle, Pose> Pose { get; }
    ILeaseBroker<Handle, NamespacedId> Override { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct SpringView(int BoneCount, bool Held)
{
    public int BoneCount { get; } = BoneCount;
    public bool Held { get; } = Held;
}

public interface IVrmDynamics
{
    IQuery<Handle, SpringView> State { get; }
    IEventSource<Change> Rebound { get; }
}
