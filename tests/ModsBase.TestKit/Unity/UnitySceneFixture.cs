using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using NumMatrix = System.Numerics.Matrix4x4;
using NumQuat = System.Numerics.Quaternion;
using NumVec3 = System.Numerics.Vector3;

namespace DojinshiShop.ModsBase.TestKit.Unity;

internal partial class UnitySceneFixture : IDisposable
{
    [ThreadStatic]
    private static UnitySceneFixture? s_current;

    private readonly UnitySceneFixture? _previous;

    internal UnitySceneFixture()
    {
        _previous = s_current;
        s_current = this;
    }

    public virtual void Dispose() => s_current = _previous;

    private static UnitySceneFixture Current =>
        s_current
        ?? throw new InvalidOperationException("No active Unity scene fixture on this thread.");

    protected Dictionary<GameObject, List<Component>>.KeyCollection GameObjects => _components.Keys;

    private readonly Dictionary<GameObject, List<Component>> _components = [];

    private readonly Dictionary<Component, GameObject> _owners = [];

    private readonly Dictionary<GameObject, Transform> _transforms = [];

    private readonly Dictionary<Transform, (Vector3 Position, Quaternion Rotation)> _poses = [];

    private readonly Dictionary<Transform, Transform> _parents = [];

    private readonly Dictionary<Transform, List<Transform>> _children = [];

    private readonly Dictionary<Transform, string> _names = [];

    private readonly Dictionary<Behaviour, bool> _enabled = [];

    private readonly Dictionary<GameObject, bool> _active = [];

    private readonly Dictionary<Renderer, (bool Enabled, Bounds Bounds)> _renderers = [];

    private readonly Dictionary<LODGroup, (bool Enabled, LOD[] Levels)> _lods = [];

    private readonly Dictionary<BoxCollider, Bounds> _boxes = [];

    private readonly HashSet<Collider> _triggers = [];

    private readonly Dictionary<GameObject, Renderer[]> _inactiveRenderers = [];

    internal void SetRendererBounds(Renderer renderer, Bounds bounds)
    {
        var previous = _renderers[renderer];
        _renderers[renderer] = (previous.Enabled, bounds);
    }

    internal Transform? ParentOf(Transform child) => _parents.GetValueOrDefault(child);

    internal void SetParent(Transform child, Transform? parent)
    {
        if (_parents.Remove(child, out Transform? original))
        {
            _children[original].Remove(child);
        }

        if (parent is not null)
        {
            _parents.Add(child, parent);
            _children[parent].Add(child);
        }
    }

    internal void SetName(Transform transform, string name) => _names[transform] = name;

    internal void AddRenderer(
        GameObject go,
        Renderer renderer,
        Bounds bounds,
        bool enabled,
        bool active
    )
    {
        _renderers[renderer] = (enabled, bounds);
        _owners[renderer] = go;
        if (active)
        {
            _components[go].Add(renderer);
        }
        else
        {
            _inactiveRenderers[go] = [renderer];
        }
    }

    internal void ConfigureLod(LODGroup lod, bool enabled, params LOD[] levels) =>
        _lods[lod] = (enabled, levels);

    internal bool LodEnabled(LODGroup group) => _lods[group].Enabled;

    internal (GameObject Go, Transform Transform) CreateGameObject(
        Vector3 position = default,
        Quaternion rotation = default,
        bool active = true
    )
    {
        if (rotation.Equals(default(Quaternion)))
        {
            rotation = Quaternion.identity;
        }

        GameObject go = FakeUnityObject.CreateLive<GameObject>();
        Transform transform = FakeUnityObject.CreateLive<Transform>();
        _components[go] = [transform];
        _owners[transform] = go;
        _transforms[go] = transform;
        _poses[transform] = (position, rotation);
        _children[transform] = [];
        _names[transform] = "component";
        _active[go] = active;
        return (go, transform);
    }

    internal T AddComponent<T>(GameObject go, bool enabled = true)
        where T : Component
    {
        T component = FakeUnityObject.CreateLive<T>();
        _components[go].Add(component);
        _owners[component] = go;
        if (component is Behaviour behaviour)
        {
            _enabled[behaviour] = enabled;
        }

        return component;
    }

    internal void AddBox(GameObject go, Bounds bounds, bool isTrigger = false)
    {
        var box = AddComponent<BoxCollider>(go);
        _boxes.Add(box, bounds);
        if (isTrigger)
        {
            _triggers.Add(box);
        }
    }

    internal void RemoveComponent(GameObject go, Component component)
    {
        _components[go].Remove(component);
        _owners.Remove(component);
        FakeUnityObject.MarkDestroyed(component);
    }

    internal T? GetComponent<T>(GameObject go)
        where T : Component
    {
        if (!_components.TryGetValue(go, out List<Component>? list))
        {
            return null;
        }

        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] is T match)
            {
                return match;
            }
        }

        return null;
    }

    internal void SetActive(GameObject go, bool active) => _active[go] = active;

    internal bool IsActive(GameObject go) => _active.TryGetValue(go, out bool active) && active;

    internal bool IsEnabled(Behaviour behaviour) =>
        _enabled.TryGetValue(behaviour, out bool enabled) && enabled;

    internal void SetEnabled(Behaviour behaviour, bool enabled) => _enabled[behaviour] = enabled;

    internal (Vector3 Position, Quaternion Rotation) PoseOf(GameObject go) =>
        _poses[_transforms[go]];

    internal void SetPose(GameObject go, Vector3 position, Quaternion rotation) =>
        _poses[_transforms[go]] = (position, rotation);

    internal bool RendererEnabled(Renderer renderer) => _renderers[renderer].Enabled;
}
