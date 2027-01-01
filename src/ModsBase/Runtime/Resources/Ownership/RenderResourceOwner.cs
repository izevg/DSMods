using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Domain.Resources;
using DojinshiShop.ModsBase.Runtime.Resources.Lifetime;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DojinshiShop.ModsBase.Runtime.Resources.Ownership;

public sealed class RenderResourceOwner(IResourceRetirement<Object> retirement) : IDisposable
{
    private static readonly ConditionalWeakTable<Object, RenderResourceOwner> Ownership = new();
    private readonly TeardownScope _scope = new();

    public T Own<T>(T asset, Action<T>? clearBinding = null)
        where T : Object
    {
        if (asset is not (Mesh or Material or Texture2D) || !UnityObjectGuard.IsLive(asset))
        {
            throw new ArgumentException(
                "A live Mesh, Material or Texture2D is required.",
                nameof(asset)
            );
        }

        if (Ownership.TryGetValue(asset, out RenderResourceOwner owner))
        {
            if (!ReferenceEquals(owner, this))
            {
                throw new InvalidOperationException("The render asset has another owner.");
            }

            return asset;
        }

        Ownership.Add(asset, this);
        try
        {
            _scope.Register(() =>
            {
                if (UnityObjectGuard.IsLive(asset))
                {
                    retirement.Retire(asset);
                }
            });
            if (clearBinding is not null)
            {
                _scope.Register(() => clearBinding(asset));
            }
        }
        catch
        {
            Ownership.Remove(asset);
            throw;
        }

        return asset;
    }

    [SuppressMessage(
        "Design",
        "CA1065",
        Justification = "Binding and retirement failures must remain observable."
    )]
    public void Dispose() => _scope.Dispose();
}
