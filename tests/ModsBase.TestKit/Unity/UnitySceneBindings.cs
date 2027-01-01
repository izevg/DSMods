using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using NumMatrix = System.Numerics.Matrix4x4;
using NumQuat = System.Numerics.Quaternion;
using NumVec3 = System.Numerics.Vector3;

namespace DojinshiShop.ModsBase.TestKit.Unity;

internal partial class UnitySceneFixture
{
    internal static MethodInfo? FindBinding(string name) =>
        typeof(UnitySceneFixture).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic);

    internal static Vector3 InverseTransformPoint(Transform transform, Vector3 position)
    {
        var pose = Current._poses[transform];
        return StubInverse(pose.Rotation) * (position - pose.Position);
    }

    internal static bool StubIsActive(GameObject go) => Current.IsActive(go);

    internal static int StubLayer(GameObject _) => 0;

    internal static int StubId(UnityEngine.Object instance) =>
        System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(instance);

    internal static Transform StubGameObjectGetTransform(GameObject go) => Current._transforms[go];

    internal static bool StubActiveBehaviour(Behaviour behaviour) =>
        Current.IsEnabled(behaviour) && Current.IsActive(Current._owners[behaviour]);

    internal static bool StubRendererEnabled(Renderer renderer) =>
        Current._renderers[renderer].Enabled;

    internal static void StubSetRendererEnabled(Renderer renderer, bool enabled) =>
        Current._renderers[renderer] = (enabled, Current._renderers[renderer].Bounds);

    internal static Vector3 StubBoxCenter(BoxCollider box) => Current._boxes[box].center;

    internal static Vector3 StubBoxSize(BoxCollider box) => Current._boxes[box].size;

    internal static bool StubColliderEnabled(Collider collider) =>
        collider is BoxCollider box && Current._boxes.ContainsKey(box);

    internal static bool StubColliderTrigger(Collider collider) =>
        Current._triggers.Contains(collider);

    internal static Bounds StubColliderBounds(Collider collider)
    {
        Bounds bounds = Current._boxes[(BoxCollider)collider];
        return new Bounds(
            bounds.center + StubGetPosition(StubComponentGetTransform(collider)),
            bounds.size
        );
    }

    internal static string StubName(UnityEngine.Object owner) => Current._names[(Transform)owner];

    internal static Transform? StubParent(Transform source) =>
        Current._parents.GetValueOrDefault(source);

    internal static int StubChildCount(Transform source) => Current._children[source].Count;

    internal static Transform StubGetChild(Transform source, int index) =>
        Current._children[source][index];

    internal static void StubSetParent(Transform child, Transform? parent, bool _) =>
        Current.SetParent(child, parent);

    internal static bool StubIsChildOf(Transform source, Transform parent)
    {
        for (Transform? cursor = source; cursor is not null; cursor = StubParent(cursor))
        {
            if (ReferenceEquals(cursor, parent))
            {
                return true;
            }
        }

        return false;
    }

    internal static Matrix4x4 StubTransformMatrix(Transform transform) =>
        UnityMatrix(PoseMatrix(transform));

    internal static Matrix4x4 StubRendererMatrix(Renderer renderer) =>
        UnityMatrix(PoseMatrix(Current._transforms[Current._owners[renderer]]));

    private static NumMatrix PoseMatrix(Transform transform)
    {
        (Vector3 p, Quaternion q) = Current._poses[transform];
        return NumMatrix.CreateFromQuaternion(new NumQuat(q.x, q.y, q.z, q.w))
            * NumMatrix.CreateTranslation(p.x, p.y, p.z);
    }

    private static Matrix4x4 UnityMatrix(NumMatrix matrix) =>
        new(
            new Vector4(matrix.M11, matrix.M12, matrix.M13, matrix.M14),
            new Vector4(matrix.M21, matrix.M22, matrix.M23, matrix.M24),
            new Vector4(matrix.M31, matrix.M32, matrix.M33, matrix.M34),
            new Vector4(matrix.M41, matrix.M42, matrix.M43, matrix.M44)
        );

    internal static Bounds StubRendererBounds(Renderer renderer) =>
        Current._renderers[renderer].Bounds;

    internal static bool StubLodEnabled(LODGroup lod) => Current._lods[lod].Enabled;

    internal static LOD[] StubGetLods(LODGroup lod) => Current._lods[lod].Levels;

    internal static void StubSetPosition(Transform transform, Vector3 position) =>
        Current._poses[transform] = (position, Current._poses[transform].Rotation);

    internal static Vector3 StubForward(Transform transform) =>
        Current._poses[transform].Rotation * Vector3.forward;

    internal static bool StubBoundsContains(ref Bounds bounds, Vector3 position)
    {
        Vector3 min = bounds.min;
        Vector3 max = bounds.max;
        return position.x >= min.x
            && position.x <= max.x
            && position.y >= min.y
            && position.y <= max.y
            && position.z >= min.z
            && position.z <= max.z;
    }

    internal static void StubGameObjectGetComponentsInChildrenList<T>(
        GameObject owner,
        bool includeInactive,
        List<T> results
    )
    {
        results.Clear();
        foreach (Component component in Current._components[owner])
        {
            if (component is T match)
            {
                results.Add(match);
            }
        }

        if (
            includeInactive
            && Current._inactiveRenderers.TryGetValue(owner, out Renderer[]? inactive)
        )
        {
            foreach (Renderer renderer in inactive)
            {
                if (renderer is T match)
                {
                    results.Add(match);
                }
            }
        }
    }

    internal static bool StubGetEnabled(Behaviour behaviour) => Current.IsEnabled(behaviour);

    internal static void StubSetEnabled(Behaviour behaviour, bool value) =>
        Current.SetEnabled(behaviour, value);

    internal static GameObject StubComponentGetGameObject(Component component) =>
        Current._owners[component];

    internal static Transform StubComponentGetTransform(Component component) =>
        Current._transforms[Current._owners[component]];

    internal static void StubSetActive(GameObject go, bool active) => Current.SetActive(go, active);

    internal static void StubSetPositionAndRotation(
        Transform transform,
        Vector3 position,
        Quaternion rotation
    ) => Current._poses[transform] = (position, rotation);

    internal static Vector3 StubGetPosition(Transform transform) =>
        Current._poses[transform].Position;

    internal static Quaternion StubGetRotation(Transform transform) =>
        Current._poses[transform].Rotation;

    internal static Vector3 StubGetLossyScale(Transform _) => Vector3.one;

    internal static Matrix4x4 StubGetWorldToLocalMatrix(Transform transform)
    {
        NumMatrix.Invert(PoseMatrix(transform), out NumMatrix inverse);
        return UnityMatrix(inverse);
    }

    internal static T[] StubGetComponentsInChildren<T>(Component owner)
    {
        var results = new List<T>();
        StubGetComponentsInChildrenList(owner, false, results);
        return results.ToArray();
    }

    internal static void StubComponents<T>(Component owner, List<T> results)
    {
        results.Clear();
        AddComponents(Current._owners[owner], results);
    }

    private static void AddComponents<T>(GameObject go, List<T> results)
    {
        foreach (Component component in Current._components[go])
        {
            if (component is T selected)
            {
                results.Add(selected);
            }
        }
    }

    internal static void StubGetComponentsInChildrenList<T>(
        Component owner,
        bool includeInactive,
        List<T> results
    )
    {
        results.Clear();
        GameObject go = Current._owners[owner];
        AddDescendantComponents(go, includeInactive, results);
    }

    private static void AddDescendantComponents<T>(
        GameObject go,
        bool includeInactive,
        List<T> results
    )
    {
        AddComponents(go, results);

        if (includeInactive && Current._inactiveRenderers.TryGetValue(go, out Renderer[]? inactive))
        {
            foreach (Renderer renderer in inactive)
            {
                if (renderer is T selected)
                {
                    results.Add(selected);
                }
            }
        }

        foreach (Transform child in Current._children[Current._transforms[go]])
        {
            GameObject childObject = Current._owners[child];
            if (includeInactive || Current.IsActive(childObject))
            {
                AddDescendantComponents(childObject, includeInactive, results);
            }
        }
    }

    internal static Quaternion StubAngleAxis(float angle, Vector3 axis) =>
        ToUnity(
            NumQuat.CreateFromAxisAngle(
                NumVec3.Normalize(new NumVec3(axis.x, axis.y, axis.z)),
                angle * (MathF.PI / 180f)
            )
        );

    internal static Quaternion StubLookRotation(Vector3 forward, Vector3 up)
    {
        NumVec3 z = NumVec3.Normalize(new NumVec3(forward.x, forward.y, forward.z));
        NumVec3 x = NumVec3.Normalize(NumVec3.Cross(new NumVec3(up.x, up.y, up.z), z));
        NumVec3 y = NumVec3.Cross(z, x);
        var matrix = new System.Numerics.Matrix4x4(
            x.X,
            x.Y,
            x.Z,
            0f,
            y.X,
            y.Y,
            y.Z,
            0f,
            z.X,
            z.Y,
            z.Z,
            0f,
            0f,
            0f,
            0f,
            1f
        );
        return ToUnity(NumQuat.CreateFromRotationMatrix(matrix));
    }

    internal static Quaternion StubEuler(float x, float y, float z)
    {
        const float degToRad = MathF.PI / 180f;
        NumQuat qy = NumQuat.CreateFromAxisAngle(NumVec3.UnitY, y * degToRad);
        NumQuat qx = NumQuat.CreateFromAxisAngle(NumVec3.UnitX, x * degToRad);
        NumQuat qz = NumQuat.CreateFromAxisAngle(NumVec3.UnitZ, z * degToRad);
        return ToUnity(qy * qx * qz);
    }

    internal static Quaternion StubInverse(Quaternion rotation) =>
        ToUnity(NumQuat.Inverse(ToNum(rotation)));

    internal static Quaternion SlerpQuat(Quaternion a, Quaternion b, float t) =>
        ToUnity(NumQuat.Slerp(ToNum(a), ToNum(b), t));

    private static NumQuat ToNum(Quaternion q) => new(q.x, q.y, q.z, q.w);

    private static Quaternion ToUnity(NumQuat q) => new(q.X, q.Y, q.Z, q.W);

    internal static T? StubGameObjectGetComponent<T>(GameObject go)
        where T : Component => Current.GetComponent<T>(go);

    internal static T? StubComponentGet<T>(Component source)
        where T : Component => StubGameObjectGetComponent<T>(Current._owners[source]);

    internal static T? StubComponentGetInParent<T>(Component source)
        where T : Component
    {
        for (
            Transform? cursor = StubComponentGetTransform(source);
            cursor is not null;
            cursor = StubParent(cursor)
        )
        {
            if (StubComponentGet<T>(cursor) is { } match)
            {
                return match;
            }
        }

        return null;
    }

    internal static T StubGameObjectAddComponent<T>(GameObject go)
        where T : Component => Current.AddComponent<T>(go);

    internal static bool StubGameObjectTryGetComponent<T>(GameObject go, out T? component)
        where T : Component
    {
        component = StubGameObjectGetComponent<T>(go);
        return component is not null;
    }

    internal static bool StubComponentTryGetComponent<T>(Component source, out T? component)
        where T : Component =>
        StubGameObjectTryGetComponent(Current._owners[source], out component);
}
