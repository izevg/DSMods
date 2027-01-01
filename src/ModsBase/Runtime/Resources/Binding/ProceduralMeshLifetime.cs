using System.Diagnostics.CodeAnalysis;
using DojinshiShop.ModsBase.Runtime.Resources.Lifetime;
using UnityEngine;

namespace DojinshiShop.ModsBase.Runtime.Resources.Binding;

[SuppressMessage(
    "Design",
    "CA1001",
    Justification = "Unity invokes OnDestroy to retire the owned mesh when its visual dies."
)]
internal sealed class ProceduralMeshLifetime : MonoBehaviour
{
    internal ProceduralMeshBinding Binding { get; } = new(GameResourceRetirement.Instance);

    internal void OnDestroy() => Binding.Dispose();
}
