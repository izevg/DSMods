using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Runtime.Resources.Binding;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using HarmonyLib;
using UnityEngine;

namespace DojinshiShop.ZeroDay.IntegrationTests;

internal sealed class MeshBindingLodFixture : IDisposable
{
    private static readonly ConditionalWeakTable<Mesh, MeshBindingLodFixture> Meshes = new();
    private static readonly ConditionalWeakTable<LODGroup, MeshBindingLodFixture> Groups = new();
    private static readonly ConditionalWeakTable<MeshFilter, MeshBindingLodFixture> Filters = new();
    private static readonly ConditionalWeakTable<Renderer, MeshBindingLodFixture> Renderers = new();
    private static readonly ConditionalWeakTable<
        MaterialPropertyBlock,
        MaterialPropertyBlock
    > ReadBlocks = new();
    private static readonly Dictionary<(Type, string), string> NativeCalls = new()
    {
        [(typeof(Mesh), "get_subMeshCount")] = nameof(SubMeshCount),
        [(typeof(MeshFilter), "get_sharedMesh")] = nameof(GetMesh),
        [(typeof(MeshFilter), "set_sharedMesh")] = nameof(SetMesh),
        [(typeof(Renderer), "get_sharedMaterials")] = nameof(GetMaterials),
        [(typeof(Renderer), "set_sharedMaterials")] = nameof(SetMaterials),
        [(typeof(Renderer), nameof(Renderer.SetPropertyBlock))] = nameof(SetPropertyBlock),
        [(typeof(Renderer), nameof(Renderer.GetPropertyBlock))] = nameof(GetPropertyBlock),
        [(typeof(MaterialPropertyBlock), "get_isEmpty")] = nameof(IsEmpty),
        [(typeof(LODGroup), nameof(LODGroup.GetLODs))] = nameof(GetLods),
        [(typeof(LODGroup), nameof(LODGroup.SetLODs))] = nameof(SetLods),
    };

    private readonly ExactPatchScope _patches = new("tests.modsbase.mesh-binding-lod");
    private Mesh? _mesh;
    private Material[] _materials = [];
    private readonly Dictionary<int, MaterialPropertyBlock?> _blocks = [];
    private int SubMeshes { get; }

    internal MeshBindingLodFixture(int subMeshes = 1, bool exclusive = false)
    {
        SubMeshes = subMeshes;
        MeshFilter filter = FakeUnityObject.CreateLive<MeshFilter>();
        MeshRenderer renderer = FakeUnityObject.CreateLive<MeshRenderer>();
        LODGroup group = FakeUnityObject.CreateLive<LODGroup>();
        Meshes.Add(StagedMesh, this);
        Filters.Add(filter, this);
        Renderers.Add(renderer, this);
        Groups.Add(group, this);
        Target = new MeshBindingTarget(
            filter,
            renderer,
            Enumerable
                .Range(0, subMeshes)
                .Select(static _ => FakeUnityObject.CreateLive<Material>())
                .ToArray()
        )
        {
            LodGroup = group,
            OwnsRendererPropertyBlocks = exclusive,
        };
        InstallNativeSeams();
    }

    internal Mesh? BoundMesh => _mesh;
    internal Mesh StagedMesh { get; } = FakeUnityObject.CreateLive<Mesh>();
    internal MeshBindingTarget Target { get; }
    internal LOD[] Lods { get; set; } = [];
    internal Material[] InitialMaterials
    {
        set => _materials = value;
    }

    [SuppressMessage(
        "Usage",
        "CA1816",
        Justification = "This uninitialized managed fixture never acquired a native Unity handle."
    )]
    internal static MaterialPropertyBlock CreateBlock()
    {
        var block = (MaterialPropertyBlock)
            RuntimeHelpers.GetUninitializedObject(typeof(MaterialPropertyBlock));
        GC.SuppressFinalize(block);
        return block;
    }

    internal MaterialPropertyBlock? GetSlot(int slot) => _blocks.GetValueOrDefault(slot);

    internal static MaterialPropertyBlock CreateNonEmptyBlock()
    {
        MaterialPropertyBlock block = CreateBlock();
        ReadBlocks.Add(block, block);
        return block;
    }

    internal void SetSlot(int slot, MaterialPropertyBlock block) => _blocks[slot] = block;

    public void Dispose() => _patches.Dispose();

    private void InstallNativeSeams()
    {
        Type target = typeof(MeshBindingTarget);
        Type frame = AccessTools.Inner(target, "Frame");
        var transpiler = new HarmonyMethod(
            typeof(MeshBindingLodFixture),
            nameof(ReplaceNativeCalls)
        );
        _patches.Patch(AccessTools.DeclaredMethod(target, "Apply"), transpiler: transpiler);
        _patches.Patch(AccessTools.DeclaredConstructor(frame, [target]), transpiler: transpiler);
        _patches.Patch(AccessTools.DeclaredMethod(frame, "Apply"), transpiler: transpiler);
        _patches.Patch(AccessTools.DeclaredMethod(frame, "RestoreIfOwned"), transpiler: transpiler);
        _patches.Patch(
            AccessTools.DeclaredMethod(frame, "RestoreMaterials"),
            transpiler: transpiler
        );
        _patches.Patch(
            AccessTools.DeclaredMethod(frame, "RestoreOwnedMaterialSlots"),
            transpiler: transpiler
        );
        _patches.Patch(AccessTools.DeclaredMethod(frame, "IsSlotEmpty"), transpiler: transpiler);
    }

    private static IEnumerable<CodeInstruction> ReplaceNativeCalls(
        IEnumerable<CodeInstruction> instructions
    )
    {
        foreach (CodeInstruction instruction in instructions)
        {
            if (
                instruction.opcode == OpCodes.Newobj
                && instruction.operand is ConstructorInfo constructor
                && constructor.DeclaringType == typeof(MaterialPropertyBlock)
            )
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = AccessTools.DeclaredMethod(
                    typeof(MeshBindingLodFixture),
                    nameof(CreateBlock)
                );
            }

            if (
                instruction.operand is MethodInfo { DeclaringType: { } owner } method
                && NativeCalls.TryGetValue((owner, method.Name), out string? stub)
            )
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = AccessTools.DeclaredMethod(
                    typeof(MeshBindingLodFixture),
                    stub
                );
            }

            yield return instruction;
        }
    }

    private static int SubMeshCount(Mesh mesh) => Meshes.GetValue(mesh, Missing).SubMeshes;

    private static Mesh? GetMesh(MeshFilter filter) => Filters.GetValue(filter, Missing)._mesh;

    private static void SetMesh(MeshFilter filter, Mesh? mesh) =>
        Filters.GetValue(filter, Missing)._mesh = mesh;

    private static Material[] GetMaterials(Renderer renderer) =>
        Renderers.GetValue(renderer, Missing)._materials;

    private static void SetMaterials(Renderer renderer, Material[] materials) =>
        Renderers.GetValue(renderer, Missing)._materials = materials;

    private static void SetPropertyBlock(
        Renderer renderer,
        MaterialPropertyBlock? block,
        int slot
    ) =>
        Renderers.GetValue(renderer, Missing)._blocks[slot] =
            block is not null && ReadBlocks.TryGetValue(block, out var original) ? original : block;

    private static void GetPropertyBlock(Renderer renderer, MaterialPropertyBlock block, int slot)
    {
        ReadBlocks.Remove(block);
        if (Renderers.GetValue(renderer, Missing).GetSlot(slot) is { } value)
        {
            ReadBlocks.Add(block, value);
        }
    }

    private static bool IsEmpty(MaterialPropertyBlock block) =>
        !ReadBlocks.TryGetValue(block, out _);

    private static LOD[] GetLods(LODGroup group) =>
        (LOD[])Groups.GetValue(group, Missing).Lods.Clone();

    private static void SetLods(LODGroup group, LOD[] lods) =>
        Groups.GetValue(group, Missing).Lods = (LOD[])lods.Clone();

    private static MeshBindingLodFixture Missing(UnityEngine.Object asset) =>
        throw new InvalidOperationException($"Unexpected {asset.GetType().Name}.");
}
