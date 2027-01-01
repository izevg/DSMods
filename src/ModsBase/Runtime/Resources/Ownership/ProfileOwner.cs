using System;
using DojinshiShop.ModsBase.Runtime.Resources.Lifetime;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using UnityEngine;
using UnityEngine.Rendering;

namespace DojinshiShop.ModsBase.Runtime.Resources.Ownership;

internal sealed class ProfileOwner : MonoBehaviour
{
    private Volume? _volume;
    private VolumeProfile? _owned;

    internal void Own(Volume source)
    {
        if (_owned != null)
        {
            throw new InvalidOperationException("This component already owns a volume profile.");
        }

        _volume = source;
        _owned = source.sharedProfile;
    }

    internal void OnDestroy()
    {
        VolumeProfile? profile = _owned;
        _owned = null;
        if (profile == null)
        {
            return;
        }

        if (_volume != null && ReferenceEquals(_volume.sharedProfile, profile))
        {
            _volume.sharedProfile = null;
        }
        _volume = null;
        using var scope = new TeardownScope();
        scope.Register(() => GameResourceRetirement.Instance.Retire(profile));
        var seen = new System.Collections.Generic.HashSet<VolumeComponent>(
            ComponentIdentity.Instance
        );
        foreach (VolumeComponent component in profile.components)
        {
            if (component != null && seen.Add(component))
            {
                scope.Register(() => GameResourceRetirement.Instance.Retire(component));
            }
        }
        profile.components.Clear();
    }

    private sealed class ComponentIdentity
        : System.Collections.Generic.IEqualityComparer<VolumeComponent>
    {
        internal static ComponentIdentity Instance { get; } = new();

        public bool Equals(VolumeComponent? x, VolumeComponent? y) => ReferenceEquals(x, y);

        public int GetHashCode(VolumeComponent obj) =>
            System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
    }
}
