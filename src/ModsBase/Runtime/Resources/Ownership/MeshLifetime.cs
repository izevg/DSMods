using System.Diagnostics.CodeAnalysis;
using DojinshiShop.ModsBase.Runtime.Resources.Buffers;
using DojinshiShop.ModsBase.Runtime.Resources.Lifetime;
using UnityEngine;

namespace DojinshiShop.ModsBase.Runtime.Resources.Ownership;

[SuppressMessage(
    "Design",
    "CA1001",
    Justification = "Unity owns the component and invokes OnDestroy to release its assets."
)]
internal sealed class MeshLifetime : MonoBehaviour
{
    private readonly RenderResourceOwner _assets = new(GameResourceRetirement.Instance);

    internal Mesh CreateMesh() => _assets.Own(new Mesh(), ClearBinding);

    internal void OnDestroy() => _assets.Dispose();

    private void ClearBinding(Mesh mesh)
    {
        if (!UnityObjectGuard.IsLive(this))
        {
            return;
        }

        using BufferLease<MeshFilter> lease = ComponentBufferPool<MeshFilter>.Rent();
        GetComponentsInChildren(includeInactive: true, lease.Items);
        foreach (MeshFilter candidate in lease.Items)
        {
            if (candidate != null && ReferenceEquals(candidate.sharedMesh, mesh))
            {
                candidate.sharedMesh = null;
            }
        }
    }
}
