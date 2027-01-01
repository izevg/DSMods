using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Domain.Resources;
using DojinshiShop.ModsBase.Runtime.Resources.Binding;
using DojinshiShop.ModsBase.Runtime.Resources.Lifetime;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.CounterTapestry;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using UnityEngine;

namespace DojinshiShop.ZeroDay.IntegrationTests;

internal sealed class TapestryVisualFixture : IDisposable
{
    internal static readonly Bounds ShippingBox = new(
        new Vector3(0f, 0.367f, -0.007f),
        new Vector3(0.555f, 0.734f, 0.014f)
    );

    [ThreadStatic]
    private static TapestryVisualFixture? s_current;

    private static TapestryVisualFixture Current => s_current!;

    private readonly CounterRuntimeHarness _scene = new();
    private readonly ExactPatchScope _native = new("tests.tapestry.visual.native");
    private readonly Register _register = (Register)
        RuntimeHelpers.GetUninitializedObject(typeof(Register));
    private readonly CheckoutSession _session = new();
    private readonly BoxCollider _box;
    private readonly LODGroup? _group;
    private readonly Dictionary<MeshFilter, Mesh?> _meshes = [];
    private readonly Dictionary<Renderer, Material[]> _materials = [];
    private readonly Dictionary<(Renderer, int), int> _slots = [];
    private readonly Dictionary<MaterialPropertyBlock, int> _blocks = [];
    private readonly Dictionary<BoxCollider, Bounds> _colliders = [];
    private readonly Dictionary<Mesh, Bounds> _meshBounds = [];
    private readonly List<(GameObject Go, Transform Transform)> _rolls = [];
    private readonly List<ProceduralMeshBinding> _bindings = [];
    private readonly List<UnityEngine.Object> _retired = [];
    private Shader? _shader = FakeUnityObject.CreateLive<Shader>();
    private Texture2D? _artwork;

    internal TapestryVisualFixture(bool withLod, bool childCollider, bool trigger = false)
    {
        s_current = this;
        try
        {
            (Product, OriginalPole, _box) = AddTapestry(
                new Vector4(0f, 0f, 1f, 1f),
                childCollider,
                trigger
            );
            OriginalCover = (MeshRenderer)Product.coverRenderer;
            if (withLod)
            {
                GameObject go = UnitySceneFixture.StubComponentGetGameObject(Product);
                _group = _scene.AddComponent<LODGroup>(go);
                _scene.ConfigureLod(
                    _group,
                    enabled: true,
                    new LOD(0.018f, [OriginalCover, OriginalPole])
                );
            }

            InstallNativeSeams();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal Product Product { get; }
    internal CounterRuntimeHarness Scene => _scene;
    internal Vector3 ProductLossyScale { get; set; } = Vector3.one;
    internal Material Cover { get; } = FakeUnityObject.CreateLive<Material>();
    internal Material Pole { get; } = FakeUnityObject.CreateLive<Material>();
    internal MeshRenderer OriginalCover { get; }
    internal MeshRenderer OriginalPole { get; }
    internal Bounds Collider => _colliders[_box];
    internal Bounds LodBounds { get; private set; } = ShippingBox;
    internal bool HasRoll => RollOf(Product) != null;
    internal MeshRenderer RolledRenderer => _scene.GetComponent<MeshRenderer>(RollOf(Product)!)!;
    internal LOD[] Lods => _group is null ? [] : StubGetLods(_group);
    internal IReadOnlyList<UnityEngine.Object> Retired => _retired;

    internal Product AddTapestry(Vector4 uv) => AddTapestry(uv, false, false).Product;

    internal GameObject? RollOf(Product product)
    {
        Transform root = UnitySceneFixture.StubComponentGetTransform(product);
        return _rolls.Find(roll => ReferenceEquals(_scene.ParentOf(roll.Transform), root)).Go;
    }

    internal Mesh? RolledMesh(Product product) =>
        RollOf(product) is { } roll ? GetMesh(_scene.GetComponent<MeshFilter>(roll)!) : null;

    internal bool Enabled(Renderer renderer) => _scene.RendererEnabled(renderer);

    internal Material MaterialAt(Renderer renderer, int slot) => _materials[renderer][slot];

    internal int? CoverBlockAt(Renderer renderer, int slot) =>
        _slots.TryGetValue((renderer, slot), out int value) ? value : null;

    internal void SetCoverBlock(int slot, int slice) => _slots[(OriginalCover, slot)] = slice;

    internal void RemoveShader() => _shader = null;

    internal void UseDirectArtwork(bool skin)
    {
        _artwork = Product.data.skin;
        if (!skin)
        {
            Product.data.cover = _artwork;
            Product.data.skin = null;
        }

        Product.coverRenderer = null;
        Product.coverSlot = -1;
        Product.coverBase = null;
    }

    internal bool Stage(Product? product = null) =>
        CounterTapestryVisual.TryApplyRolledVisual(product ?? Product, _register, _session);

    internal bool IsStaged() => CounterTapestryVisual.IsStaged(Product, _register, _session);

    internal void Restore(Product? product = null) =>
        CounterTapestryVisual.RestoreUnrolledVisual(product ?? Product, _register, _session);

    public void Dispose()
    {
        foreach (ProceduralMeshBinding binding in _bindings)
        {
            binding.Dispose();
        }
        _native.Dispose();
        _scene.Dispose();
        s_current = null;
    }

    private (Product Product, MeshRenderer Pole, BoxCollider Box) AddTapestry(
        Vector4 uv,
        bool childCollider,
        bool trigger
    )
    {
        var (go, root) = _scene.CreateGameObject();
        Product product = _scene.AddComponent<Product>(go);
        product.data = FakeUnityObject.CreateLive<ProductData>();
        product.data.format = ProductFormat.Tapestry;
        product.data.skin = FakeUnityObject.CreateLive<Texture2D>();
        product.frontUV = uv;
        product.coverRenderer = AddOriginal(root, [Pole, Cover]);
        MeshRenderer pole = AddOriginal(root, [Pole]);
        product.coverSlot = 1;
        product.coverBase = Cover;
        GameObject colliderObject = childCollider ? CreateChild(root) : go;
        _scene.AddBox(colliderObject, ShippingBox, trigger);
        var box = _scene.GetComponent<BoxCollider>(colliderObject)!;
        _colliders.Add(box, ShippingBox);
        return (product, pole, box);
    }

    private GameObject CreateChild(Transform root)
    {
        var (go, child) = _scene.CreateGameObject();
        _scene.SetParent(child, root);
        return go;
    }

    private MeshRenderer AddOriginal(Transform root, Material[] materials)
    {
        GameObject go = CreateChild(root);
        MeshFilter filter = _scene.AddComponent<MeshFilter>(go);
        _meshes[filter] = FakeUnityObject.CreateLive<Mesh>();
        var renderer = FakeUnityObject.CreateLive<MeshRenderer>();
        _scene.AddRenderer(go, renderer, ShippingBox, enabled: true, active: true);
        _materials[renderer] = materials;
        return renderer;
    }

    private void InstallNativeSeams()
    {
        const BindingFlags declared =
            BindingFlags.DeclaredOnly
            | BindingFlags.Instance
            | BindingFlags.Static
            | BindingFlags.Public
            | BindingFlags.NonPublic;
        Type visual = typeof(CounterTapestryVisual);
        Type state = typeof(RolledTapestryState);
        Type binding = typeof(MeshBindingTarget);
        Type[] types =
        [
            visual,
            AccessTools.Inner(visual, "RollBinding"),
            state,
            binding,
            AccessTools.Inner(binding, "Frame"),
        ];
        var shim = new HarmonyMethod(typeof(TapestryVisualFixture), nameof(ReplaceNativeCalls));
        foreach (
            MethodBase method in types.SelectMany(type =>
                type.GetMethods(declared).Cast<MethodBase>().Concat(type.GetConstructors(declared))
            )
        )
        {
            if (method.GetMethodBody() is not null)
            {
                _native.Patch(method, transpiler: shim);
            }
        }

        foreach (
            MethodInfo method in state
                .GetNestedTypes(declared)
                .SelectMany(type => type.GetMethods(declared))
                .Where(static method => method.Name.StartsWith('<'))
        )
        {
            _native.Patch(method, transpiler: shim);
        }

        _native.Patch(
            AccessTools.DeclaredMethod(typeof(ProceduralMeshBinding), "Upload"),
            prefix: new HarmonyMethod(typeof(TapestryVisualFixture), nameof(StageMesh))
        );
        _native.Patch(
            AccessTools.DeclaredMethod(
                typeof(GameResourceRetirement),
                nameof(GameResourceRetirement.Retire)
            ),
            prefix: new HarmonyMethod(typeof(TapestryVisualFixture), nameof(Retire))
        );
    }

    private static IEnumerable<CodeInstruction> ReplaceNativeCalls(
        IEnumerable<CodeInstruction> input
    )
    {
        foreach (CodeInstruction instruction in input)
        {
            if (instruction.operand is MethodBase { DeclaringType: { } owner } method)
            {
                MethodInfo? replacement = null;
                if (method is MethodInfo { IsGenericMethod: true } generic)
                {
                    Type argument = generic.GetGenericArguments()[0];
                    replacement = (owner, method.Name, method.GetParameters().Length) switch
                    {
                        (Type type, nameof(Component.GetComponentsInChildren), 1)
                            when type == typeof(Component) => AccessTools
                            .DeclaredMethod(typeof(TapestryVisualFixture), nameof(Components))
                            .MakeGenericMethod(argument),
                        (Type type, nameof(GameObject.AddComponent), 0)
                            when type == typeof(GameObject) && argument == typeof(MeshRenderer) =>
                            AccessTools.DeclaredMethod(
                                typeof(TapestryVisualFixture),
                                nameof(AddRenderer)
                            ),
                        (Type type, nameof(GameObject.AddComponent), 0)
                            when type == typeof(GameObject)
                                && argument == typeof(ProceduralMeshLifetime) =>
                            AccessTools.DeclaredMethod(
                                typeof(TapestryVisualFixture),
                                nameof(AddLifetime)
                            ),
                        _ => null,
                    };
                }
                else if (
                    NativeCalls.TryGetValue(
                        (owner, method.Name, method.GetParameters().Length),
                        out string? stub
                    )
                )
                {
                    replacement = AccessTools.DeclaredMethod(typeof(TapestryVisualFixture), stub);
                }

                if (replacement is not null)
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = replacement;
                }
            }

            foreach (
                CodeInstruction mapped in CounterRuntimeHarness.ReplaceUnityCalls([instruction])
            )
            {
                yield return mapped;
            }
        }
    }

    private static readonly Dictionary<(Type, string, int), string> NativeCalls = new()
    {
        [(typeof(GameObject), ".ctor", 1)] = nameof(CreateRoll),
        [(typeof(GameObject), "set_layer", 1)] = nameof(SetLayer),
        [(typeof(UnityEngine.Object), nameof(UnityEngine.Object.Destroy), 1)] = nameof(Destroy),
        [(typeof(Product), nameof(Product.ConfigureRenderer), 2)] = nameof(ConfigureRenderer),
        [(typeof(MeshFilter), "get_sharedMesh", 0)] = nameof(GetMesh),
        [(typeof(MeshFilter), "set_sharedMesh", 1)] = nameof(SetMesh),
        [(typeof(Mesh), "get_bounds", 0)] = nameof(MeshBounds),
        [(typeof(Mesh), "get_subMeshCount", 0)] = nameof(SubMeshes),
        [(typeof(Renderer), "get_sharedMaterials", 0)] = nameof(Materials),
        [(typeof(Renderer), "set_sharedMaterials", 1)] = nameof(SetMaterials),
        [(typeof(Material), "get_name", 0)] = nameof(MaterialName),
        [(typeof(UnityEngine.Object), "get_name", 0)] = nameof(ObjectName),
        [(typeof(Material), "get_shader", 0)] = nameof(ShaderOf),
        [(typeof(Material), "get_mainTexture", 0)] = nameof(TextureOf),
        [(typeof(Material), nameof(Material.HasProperty), 1)] = nameof(HasProperty),
        [(typeof(MaterialPropertyBlock), ".ctor", 0)] = nameof(CreateBlock),
        [(typeof(MaterialPropertyBlock), "get_isEmpty", 0)] = nameof(EmptyBlock),
        [(typeof(Renderer), nameof(Renderer.GetPropertyBlock), 1)] = nameof(ReadRendererBlock),
        [(typeof(Renderer), nameof(Renderer.GetPropertyBlock), 2)] = nameof(ReadBlock),
        [(typeof(Renderer), nameof(Renderer.SetPropertyBlock), 2)] = nameof(WriteBlock),
        [(typeof(BoxCollider), "get_center", 0)] = nameof(BoxCenter),
        [(typeof(BoxCollider), "get_size", 0)] = nameof(BoxSize),
        [(typeof(BoxCollider), "set_center", 1)] = nameof(SetBoxCenter),
        [(typeof(BoxCollider), "set_size", 1)] = nameof(SetBoxSize),
        [(typeof(Transform), "get_lossyScale", 0)] = nameof(LossyScale),
        [(typeof(Transform), "get_localScale", 0)] = nameof(LocalScale),
        [(typeof(Transform), "get_localRotation", 0)] = nameof(LocalRotation),
        [(typeof(LODGroup), "get_size", 0)] = nameof(LodSize),
        [(typeof(LODGroup), "set_size", 1)] = nameof(SetLodSize),
        [(typeof(LODGroup), "get_localReferencePoint", 0)] = nameof(LodCenter),
        [(typeof(LODGroup), "set_localReferencePoint", 1)] = nameof(SetLodCenter),
        [(typeof(LODGroup), nameof(LODGroup.SetLODs), 1)] = nameof(SetLods),
        [(typeof(LODGroup), nameof(LODGroup.RecalculateBounds), 0)] = nameof(RecalculateLods),
    };

    private static T[] Components<T>(Component root, bool includeInactive)
    {
        var components = new List<T>();
        UnitySceneFixture.StubGetComponentsInChildrenList(root, includeInactive, components);
        return [.. components];
    }

    private static GameObject CreateRoll(string name)
    {
        var (go, transform) = Current._scene.CreateGameObject();
        Current._scene.SetName(transform, name);
        Current._rolls.Add((go, transform));
        return go;
    }

    private static void SetLayer(GameObject _, int __) { }

    private static MeshRenderer AddRenderer(GameObject go)
    {
        var renderer = FakeUnityObject.CreateLive<MeshRenderer>();
        Current._scene.AddRenderer(go, renderer, default, enabled: true, active: true);
        return renderer;
    }

    private static ProceduralMeshLifetime AddLifetime(GameObject go)
    {
        var lifetime = Current._scene.AddComponent<ProceduralMeshLifetime>(go);
        var binding = new ProceduralMeshBinding(GameResourceRetirement.Instance);
        FakeUnityObject.SetField(lifetime, "<Binding>k__BackingField", binding);
        Current._bindings.Add(binding);
        return lifetime;
    }

    private static void ConfigureRenderer(Renderer _, bool __) { }

    private static void Destroy(UnityEngine.Object instance) =>
        FakeUnityObject.MarkDestroyed(instance);

    private static Mesh? GetMesh(MeshFilter filter) => Current._meshes.GetValueOrDefault(filter);

    private static void SetMesh(MeshFilter filter, Mesh? mesh) => Current._meshes[filter] = mesh;

    private static Bounds MeshBounds(Mesh mesh) => Current._meshBounds[mesh];

    private static int SubMeshes(Mesh _) => 2;

    private static bool StageMesh(MeshGeometryData data, ref Mesh __result)
    {
        var (min, max) = data.Bounds;
        __result = FakeUnityObject.CreateLive<Mesh>();
        Current._meshBounds.Add(
            __result,
            new Bounds(ToUnity((min + max) / 2f), ToUnity(max - min))
        );
        return false;
    }

    private static bool Retire(UnityEngine.Object resource)
    {
        Current._retired.Add(resource);
        FakeUnityObject.MarkDestroyed(resource);
        return false;
    }

    private static Vector3 ToUnity(System.Numerics.Vector3 value) => new(value.X, value.Y, value.Z);

    private static Material[] Materials(Renderer renderer) =>
        Current._materials.GetValueOrDefault(renderer, []);

    private static void SetMaterials(Renderer renderer, Material[] materials) =>
        Current._materials[renderer] = materials;

    private static string ObjectName(UnityEngine.Object obj) =>
        obj is Material material ? MaterialName(material) : UnitySceneFixture.StubName(obj);

    private static string MaterialName(Material material) =>
        ReferenceEquals(material, Current.Cover) ? "Test artwork" : "PROD_Rod";

    private static Shader? ShaderOf(Material material) =>
        ReferenceEquals(material, Current.Cover)
            ? Current._shader
            : FakeUnityObject.CreateLive<Shader>();

    private static Texture2D? TextureOf(Material material) =>
        ReferenceEquals(material, Current.Cover) ? Current._artwork : null;

    private static bool HasProperty(Material material, string property) =>
        ReferenceEquals(material, Current.Cover) && property is "_BaseColor" or "_BaseMap";

    private static MaterialPropertyBlock CreateBlock() => MeshBindingLodFixture.CreateBlock();

    private static bool EmptyBlock(MaterialPropertyBlock block) =>
        !Current._blocks.ContainsKey(block);

    private static void ReadRendererBlock(Renderer renderer, MaterialPropertyBlock block) =>
        ReadBlock(renderer, block, -1);

    private static void ReadBlock(Renderer renderer, MaterialPropertyBlock block, int slot)
    {
        Current._blocks.Remove(block);
        if (Current._slots.TryGetValue((renderer, slot), out int slice))
        {
            Current._blocks[block] = slice;
        }
    }

    private static void WriteBlock(Renderer renderer, MaterialPropertyBlock? block, int slot)
    {
        var key = (renderer, slot);
        if (block is not null && Current._blocks.TryGetValue(block, out int slice))
        {
            Current._slots[key] = slice;
        }
        else
        {
            Current._slots.Remove(key);
        }
    }

    private static Vector3 BoxCenter(BoxCollider box) => Current._colliders[box].center;

    private static Vector3 BoxSize(BoxCollider box) => Current._colliders[box].size;

    private static void SetBoxCenter(BoxCollider box, Vector3 value) =>
        Current._colliders[box] = new Bounds(value, BoxSize(box));

    private static void SetBoxSize(BoxCollider box, Vector3 value) =>
        Current._colliders[box] = new Bounds(BoxCenter(box), value);

    private static Vector3 LocalScale(Transform _) => Vector3.one;

    private static Vector3 LossyScale(Transform _) => Current.ProductLossyScale;

    private static Quaternion LocalRotation(Transform _) => Quaternion.identity;

    private static LOD[] StubGetLods(LODGroup group) => UnitySceneFixture.StubGetLods(group);

    private static void SetLods(LODGroup group, LOD[] lods)
    {
        Current._scene.ConfigureLod(group, enabled: true, lods);
        // Unity 6 can recompute both bounds properties when replacing the slots.
        Current.LodBounds = new Bounds(Vector3.zero, Vector3.one);
    }

    private static float LodSize(LODGroup _) => Current.LodBounds.size.x;

    private static void SetLodSize(LODGroup _, float value) =>
        Current.LodBounds = new Bounds(Current.LodBounds.center, Vector3.one * value);

    private static Vector3 LodCenter(LODGroup _) => Current.LodBounds.center;

    private static void SetLodCenter(LODGroup _, Vector3 value) =>
        Current.LodBounds = new Bounds(value, Current.LodBounds.size);

    private static void RecalculateLods(LODGroup _) =>
        Current.LodBounds = MeshBounds(Current.RolledMesh(Current.Product)!);
}
