using UnityEngine;

namespace DojinshiShop.ModsBase.Runtime.Rendering.Lod;

public sealed record MeshSourceIdentity(string Build, string AssetId, int Variant, string Node);

public sealed record MeshLodRequest(
    Mesh Source,
    bool ShadowProxy,
    bool VisualLod1,
    MeshSourceIdentity? ImmutableSource,
    string Description,
    IMeshLodSink Sink
);
