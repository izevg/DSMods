using System;
using System.Collections.Generic;
using DojinshiShop.ModsBase.Runtime.Resources.Binding;
using DojinshiShop.ModsBase.Runtime.Resources.Lifetime;
using DojinshiShop.ModsBase.Runtime.Resources.Ownership;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using DojinshiShop.ZeroDay.Domain.CounterTapestry;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.CounterTapestry;

internal sealed class RolledTapestryMeshCache
{
    private const int Capacity = 64;
    private readonly Dictionary<(int U0, int V0, int U1, int V1), Entry> _meshes = [];
    private int _retained;

    internal (Mesh Mesh, Action? Release) Acquire((int U0, int V0, int U1, int V1) uv)
    {
        if (_meshes.TryGetValue(uv, out Entry? entry) && !UnityObjectGuard.IsLive(entry.Mesh))
        {
            Remove(uv, entry);
            entry = null;
        }

        if (entry is null)
        {
            entry = new Entry(uv, _retained < Capacity);
            _meshes.Add(uv, entry);
            if (entry.Retained)
            {
                _retained++;
            }
        }

        if (entry.Retained)
        {
            return (entry.Mesh, null);
        }

        // Beyond capacity, identical rolls still share a mesh for as long as either uses it.
        entry.Users++;
        return (entry.Mesh, () => Return(uv, entry));
    }

    internal void Clear()
    {
        using var retirement = new TeardownScope();
        foreach (Entry entry in _meshes.Values)
        {
            retirement.Register(entry.Dispose);
        }
        _meshes.Clear();
        _retained = 0;
    }

    private void Return((int U0, int V0, int U1, int V1) uv, Entry entry)
    {
        if (
            --entry.Users == 0
            && _meshes.TryGetValue(uv, out Entry? current)
            && ReferenceEquals(entry, current)
        )
        {
            Remove(uv, entry);
        }
    }

    private void Remove((int U0, int V0, int U1, int V1) uv, Entry entry)
    {
        _meshes.Remove(uv);
        if (entry.Retained)
        {
            _retained--;
        }
        entry.Dispose();
    }

    private sealed class Entry : IDisposable
    {
        private readonly RenderResourceOwner _resources = new(GameResourceRetirement.Instance);

        internal Entry((int U0, int V0, int U1, int V1) uv, bool retained)
        {
            Mesh = _resources.Own(
                ProceduralMeshBinding.Upload(
                    RolledTapestryMeshBuilder.Build(uv),
                    GameResourceRetirement.Instance
                )
            );
            Retained = retained;
        }

        internal Mesh Mesh { get; }
        internal bool Retained { get; }
        internal int Users { get; set; }

        public void Dispose() => _resources.Dispose();
    }
}
