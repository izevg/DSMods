using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Domain.Geometry.Simplification;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Runtime.Rendering.Lod;
using DojinshiShop.ModsBase.TestKit.Fixtures;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.VisualRendering;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using Mono.Cecil;
using MonoMod.Utils;
using UnityEngine;
using UnityEngine.Rendering;
using Xunit;
using CecilCode = Mono.Cecil.Cil.OpCodes;
using Object = UnityEngine.Object;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class FigureRollbackTests
{
    private static Mesh? s_mesh;
    private static ShadowCastingMode s_mode;
    private static bool s_proxyEnabled;
    private static bool s_released;
    private static string s_objectName = "";
    private static int s_subMeshCount = 1;
    private static Material[] s_sharedMaterials = [];

    private sealed class StubLodRuntime : IAsyncMeshLodRuntime
    {
        internal List<long> CancelledTickets { get; } = [];
        internal List<MeshLodRequest> Submitted { get; } = [];
        public bool HasActiveReadback { get; set; }

        public PortResult<long> TrySubmit(MeshLodRequest request)
        {
            Submitted.Add(request);
            return new(PortStatus.Ready, Submitted.Count);
        }

        public void Pump(int frame) { }

        public void Cancel(long ticket) => CancelledTickets.Add(ticket);

        public void Dispose() { }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void RollbackRestoresOnlyPropertiesThatStillHoldOurWrites(
        bool foreignMesh,
        bool foreignMode
    )
    {
        var original = FakeUnityObject.CreateLive<Mesh>();
        var reduced = FakeUnityObject.CreateLive<Mesh>();
        var replaced = FakeUnityObject.CreateLive<Mesh>();
        FigureBinding binding = Bind(original, reduced);
        s_mesh = foreignMesh ? replaced : reduced;
        s_mode = foreignMode ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.Off;
        s_proxyEnabled = true;
        Action<FigureBinding> restore = CompileRestore();

        restore(binding);
        restore(binding);

        Assert.Same(foreignMesh ? replaced : original, s_mesh);
        Assert.Equal(foreignMode ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On, s_mode);
        Assert.False(s_proxyEnabled);
        s_mesh = null;
    }

    [Fact]
    public void DestroyedMeshAndStaleCompletionEvictAssetAndCancelRuntimeTicket()
    {
        using var runtime = new StubLodRuntime();
        FieldInfo assetsField = AccessTools.DeclaredField(typeof(FigureRuntime), "s_assets");
        FieldInfo ticketsField = AccessTools.DeclaredField(typeof(FigureRuntime), "s_tickets");
        FieldInfo generationField = AccessTools.DeclaredField(
            typeof(FigureRuntime),
            "s_generation"
        );
        MethodInfo expire = CompileRuntimeAdapter(
            AccessTools.DeclaredMethod(typeof(FigureRuntime), "Expire"),
            []
        );
        var assets = (System.Collections.IDictionary)assetsField.GetValue(null)!;
        var tickets = (System.Collections.IDictionary)ticketsField.GetValue(null)!;
        try
        {
            FigureRuntime.UseRuntimeForTest(runtime);
            int generation = (int)generationField.GetValue(null)!;

            var staleMesh = FakeUnityObject.CreateLive<Mesh>();
            object staleAsset = CreateAsset(staleMesh, ticket: 11);
            assets.Add(staleMesh, staleAsset);
            tickets.Add(11L, staleAsset);
            Type sinkType = typeof(FigureRuntime).GetNestedType("LodSink", BindingFlags.NonPublic)!;
            var sink = (IMeshLodSink)Activator.CreateInstance(sinkType, [generation])!;

            sink.Completed(11L, PortStatus.Stale);
            Assert.False(assets.Contains(staleMesh));
            Assert.False(tickets.Contains(11L));
            Assert.Contains(11L, runtime.CancelledTickets);

            var destroyedMesh = FakeUnityObject.CreateLive<Mesh>();
            object destroyedAsset = CreateAsset(destroyedMesh, ticket: 12);
            assets.Add(destroyedMesh, destroyedAsset);
            tickets.Add(12L, destroyedAsset);
            FakeUnityObject.MarkDestroyed(destroyedMesh);
            Assert.True(IsUnityNull(destroyedMesh));

            expire.Invoke(null, [100]);
            Assert.False(assets.Contains(destroyedMesh));
            Assert.False(tickets.Contains(12L));
            Assert.Contains(12L, runtime.CancelledTickets);
        }
        finally
        {
            FigureRuntime.UseRuntimeForTest(null);
            CompileReset()();
        }
    }

    [Fact]
    public void RevokingCustomItemsOptInImmediatelyRestoresLod0AndUnbindsFigure()
    {
        const string productId = "custom.fig.test";
        var original = FakeUnityObject.CreateLive<Mesh>();
        var reduced = FakeUnityObject.CreateLive<Mesh>();
        var shelf = FakeUnityObject.CreateLive<ShelfItem>();
        var product = FakeUnityObject.CreateLive<Product>();
        var data = FakeUnityObject.CreateLive<ProductData>();
        var prefab = FakeUnityObject.CreateLive<GameObject>();
        data.id = productId;
        data.prefab = prefab;
        product.data = data;
        shelf.product = product;

        FigureBinding binding = Bind(original, reduced);
        FakeUnityObject.SetField(binding, "<Shelf>k__BackingField", shelf);
        FakeUnityObject.SetField(binding, "<Product>k__BackingField", product);
        s_mesh = reduced;
        s_mode = ShadowCastingMode.Off;
        s_proxyEnabled = true;
        s_released = false;
        s_objectName = "custom_figure";

        var bindings =
            (Dictionary<ShelfItem, FigureBinding>)
                AccessTools.DeclaredField(typeof(FigureRuntime), "s_bindings").GetValue(null)!;
        try
        {
            ShopWorld.Extra[productId] = data;
            FigureProviderCheck.SetVerifiedForTest(true);
            bindings[shelf] = binding;

            Func<FigureBinding, string, bool> isAllowed = CompileIsAllowed();
            Assert.True(isAllowed(binding, productId));
            Assert.False(isAllowed(binding, ""));

            Action<Camera, string, bool, bool> visitShelves = CompileVisitShelves();
            visitShelves(FakeUnityObject.CreateLive<Camera>(), "", true, true);

            Assert.False(FigureRuntime.HasBindings);
            Assert.True(s_released);
            Assert.Same(original, s_mesh);
            Assert.Equal(ShadowCastingMode.On, s_mode);
            Assert.False(s_proxyEnabled);
        }
        finally
        {
            ShopWorld.Extra.Remove(productId);
            FigureProviderCheck.Reset();
            bindings.Clear();
            s_mesh = null;
        }
    }

    [Fact]
    public void MutatingLayoutOnReadyLodRevokesAndEvictsAssetBeforeSwap()
    {
        using var runtime = new StubLodRuntime();
        FieldInfo assetsField = AccessTools.DeclaredField(typeof(FigureRuntime), "s_assets");
        FieldInfo ticketsField = AccessTools.DeclaredField(typeof(FigureRuntime), "s_tickets");
        MethodInfo expire = CompileRuntimeAdapter(
            AccessTools.DeclaredMethod(typeof(FigureRuntime), "Expire"),
            []
        );
        var assets = (System.Collections.IDictionary)assetsField.GetValue(null)!;
        var tickets = (System.Collections.IDictionary)ticketsField.GetValue(null)!;

        try
        {
            FigureRuntime.UseRuntimeForTest(runtime);
            bool layoutIntact = true;
            var source = FakeUnityObject.CreateLive<Mesh>();
            object asset = CreateAsset(source, ticket: 42, matchesLayout: _ => layoutIntact);
            FakeUnityObject.SetField(asset, "Complete", true);
            FakeUnityObject.SetField(asset, "Proxy", FakeUnityObject.CreateLive<Mesh>());
            assets.Add(source, asset);
            tickets.Add(42L, asset);

            MethodInfo usable = asset
                .GetType()
                .GetMethod("Usable", BindingFlags.Instance | BindingFlags.NonPublic)!;
            Assert.True((bool)usable.Invoke(asset, [10])!);

            layoutIntact = false;
            Assert.True((bool)usable.Invoke(asset, [10])!);
            Assert.False((bool)usable.Invoke(asset, [11])!);
            Assert.True(
                (bool)AccessTools.DeclaredField(asset.GetType(), "Revoked").GetValue(asset)!
            );

            expire.Invoke(null, [11]);
            Assert.False(assets.Contains(source));
            Assert.False(tickets.Contains(42L));
            Assert.Contains(42L, runtime.CancelledTickets);
        }
        finally
        {
            FigureRuntime.UseRuntimeForTest(null);
            CompileReset()();
        }
    }

    [Fact]
    public void DisableWhenLodIsInactiveAllocatesZeroBytesWithConnectedRuntime()
    {
        using var runtime = new StubLodRuntime();
        try
        {
            CompileReset()();
            FigureRuntime.UseRuntimeForTest(runtime);
            FigureRuntime.Disable();

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1_000; i++)
            {
                FigureRuntime.Disable();
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0L, allocated);
        }
        finally
        {
            FigureRuntime.UseRuntimeForTest(null);
            CompileReset()();
        }
    }

    [Fact]
    public void ZeroAcceptedMeshCompletionEvictsAssetAndGrowingMaterialsExpiresBindingWithoutThrowing()
    {
        using var runtime = new StubLodRuntime();
        FieldInfo assetsField = AccessTools.DeclaredField(typeof(FigureRuntime), "s_assets");
        FieldInfo ticketsField = AccessTools.DeclaredField(typeof(FigureRuntime), "s_tickets");
        FieldInfo generationField = AccessTools.DeclaredField(
            typeof(FigureRuntime),
            "s_generation"
        );
        var assets = (System.Collections.IDictionary)assetsField.GetValue(null)!;
        var tickets = (System.Collections.IDictionary)ticketsField.GetValue(null)!;
        try
        {
            FigureRuntime.UseRuntimeForTest(runtime);
            int generation = (int)generationField.GetValue(null)!;
            var source = FakeUnityObject.CreateLive<Mesh>();
            object emptyAsset = CreateAsset(source, ticket: 77);
            assets.Add(source, emptyAsset);
            tickets.Add(77L, emptyAsset);
            Type sinkType = typeof(FigureRuntime).GetNestedType("LodSink", BindingFlags.NonPublic)!;
            var sink = (IMeshLodSink)Activator.CreateInstance(sinkType, [generation])!;

            sink.Completed(77L, PortStatus.Stale);
            Assert.False(assets.Contains(source));
            Assert.False(tickets.Contains(77L));

            // Non-reducible valid mesh completes Ready with zero meshes and stays cached until layout mutates.
            bool layoutIntact = true;
            var nonReducibleSource = FakeUnityObject.CreateLive<Mesh>();
            object nonReducibleAsset = CreateAsset(
                nonReducibleSource,
                ticket: 78,
                matchesLayout: _ => layoutIntact
            );
            assets.Add(nonReducibleSource, nonReducibleAsset);
            tickets.Add(78L, nonReducibleAsset);
            sink.Completed(78L, PortStatus.Ready);
            Assert.True(assets.Contains(nonReducibleSource));
            Assert.True(
                (bool)
                    AccessTools
                        .DeclaredField(nonReducibleAsset.GetType(), "Complete")
                        .GetValue(nonReducibleAsset)!
            );

            MethodInfo usable = nonReducibleAsset
                .GetType()
                .GetMethod("Usable", BindingFlags.Instance | BindingFlags.NonPublic)!;
            Assert.True((bool)usable.Invoke(nonReducibleAsset, [10])!);
            layoutIntact = false;
            Assert.False((bool)usable.Invoke(nonReducibleAsset, [11])!);
            MethodInfo expire = CompileRuntimeAdapter(
                AccessTools.DeclaredMethod(typeof(FigureRuntime), "Expire"),
                []
            );
            expire.Invoke(null, [11]);
            Assert.False(assets.Contains(nonReducibleSource));

            // Growing mesh subMeshCount and sharedMaterials from 1 to 2 must not throw and must expire binding.
            Material mat0 = FakeUnityObject.CreateLive<Material>();
            Material mat1 = FakeUnityObject.CreateLive<Material>();
            FigureBinding binding = Bind(source, FakeUnityObject.CreateLive<Mesh>());
            FakeUnityObject.SetField(binding, "_materials", new List<Material>());
            FakeUnityObject.SetField(binding, "_authoredMaterials", new[] { mat0 });
            FakeUnityObject.SetField(binding, "_materialStamps", new[] { 123 });
            s_subMeshCount = 2;
            s_sharedMaterials = [mat0, mat1];

            Func<FigureBinding, bool> materialsMatch = CompileMaterialsMatch();
            Assert.False(materialsMatch(binding));
            Assert.True(binding.MaterialsLengthChanged);
        }
        finally
        {
            s_sharedMaterials = [];
            s_subMeshCount = 1;
            FigureRuntime.UseRuntimeForTest(null);
            CompileReset()();
        }
    }

    [Fact]
    public void FigureProviderCheckApprovesOnlyExactVerifiedVersionAndHashPairs()
    {
        Assert.True(FigureProviderCheck.TryGetApprovedHash(new Version(1, 14, 1), out string? h14));
        Assert.Equal("36A443F439435DF060AF20403EEDB4ADE8DA192FF28F2F7BD67424F90FF5FF49", h14);
        Assert.True(FigureProviderCheck.TryGetApprovedHash(new Version(1, 15, 0), out string? h15));
        Assert.Equal("5B6D25BB511963C970B0EE5835F9FADC139DA7AF966AEBFB3C091E4072B3936C", h15);
        Assert.False(FigureProviderCheck.TryGetApprovedHash(new Version(1, 15, 1), out _));
        Assert.False(FigureProviderCheck.TryGetApprovedHash(new Version(1, 16, 0), out _));
        Assert.False(FigureProviderCheck.TryGetApprovedHash(null, out _));

        using var folder = new TemporaryDirectory();
        string wrongFile = Path.Combine(folder.Path, "CustomItems.dll");
        File.WriteAllBytes(wrongFile, [1, 2, 3, 4]);
        Assert.False(FigureProviderCheck.MatchesApprovedProvider(new Version(1, 15, 0), wrongFile));
        Assert.False(FigureProviderCheck.MatchesApprovedProvider(new Version(1, 14, 1), wrongFile));
        Assert.False(FigureProviderCheck.MatchesApprovedProvider(new Version(1, 15, 1), wrongFile));
        Assert.False(
            FigureProviderCheck.MatchesApprovedProvider(
                new Version(1, 15, 0),
                Path.Combine(folder.Path, "missing.dll")
            )
        );
    }

    private static bool IsUnityNull(Object value) => value == null;

    private static object CreateAsset(
        Mesh source,
        long ticket,
        Func<Mesh, bool>? matchesLayout = null
    )
    {
        Type assetType = typeof(FigureRuntime).GetNestedType("Asset", BindingFlags.NonPublic)!;
        return Activator.CreateInstance(
            assetType,
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
            null,
            [source, ticket, matchesLayout],
            null
        )!;
    }

    private static Action CompileReset()
    {
        var compiled = new Dictionary<MethodInfo, MethodInfo>();
        return CompileRuntimeAdapter(
                AccessTools.DeclaredMethod(typeof(FigureRuntime), nameof(FigureRuntime.Reset), []),
                compiled
            )
            .CreateDelegate<Action>();
    }

    private static Func<FigureBinding, string, bool> CompileIsAllowed()
    {
        var compiled = new Dictionary<MethodInfo, MethodInfo>();
        return CompileRuntimeAdapter(
                AccessTools.DeclaredMethod(typeof(FigureRuntime), nameof(FigureRuntime.IsAllowed)),
                compiled
            )
            .CreateDelegate<Func<FigureBinding, string, bool>>();
    }

    private static Action<Camera, string, bool, bool> CompileVisitShelves()
    {
        var compiled = new Dictionary<MethodInfo, MethodInfo>();
        return CompileRuntimeAdapter(
                AccessTools.DeclaredMethod(typeof(FigureRuntime), "VisitShelves"),
                compiled
            )
            .CreateDelegate<Action<Camera, string, bool, bool>>();
    }

    private static MethodInfo CompileRuntimeAdapter(
        MethodInfo method,
        Dictionary<MethodInfo, MethodInfo> compiled
    )
    {
        if (compiled.TryGetValue(method, out MethodInfo? existing))
        {
            return existing;
        }

        using var code = new DynamicMethodDefinition(method);
        foreach (var instruction in code.Definition.Body.Instructions)
        {
            if (
                instruction.Operand is MethodReference call
                && RuntimeReplacement(call, compiled) is { } stub
            )
            {
                instruction.OpCode = CecilCode.Call;
                instruction.Operand = code.Module.ImportReference(stub);
            }
        }

        MethodInfo generated = code.Generate();
        compiled.Add(method, generated);
        return generated;
    }

    private static MethodInfo? RuntimeReplacement(
        MethodReference call,
        Dictionary<MethodInfo, MethodInfo> compiled
    )
    {
        string? stub = (call.DeclaringType.Name, call.Name) switch
        {
            (nameof(Object), "Destroy") => nameof(IgnoreDestroy),
            (nameof(Time), "get_frameCount") => nameof(FrameNumber),
            (nameof(Application), "get_buildGUID") => nameof(EmptyString),
            (nameof(Object), "get_name") => nameof(ObjectName),
            (nameof(Mesh), "get_vertexBufferTarget") => nameof(VertexTarget),
            (nameof(Mesh), "get_indexBufferTarget") => nameof(IndexTarget),
            (nameof(FigureRuntime), "DiscoverShelves") => nameof(SkipDiscover),
            (nameof(FigureBinding), nameof(FigureBinding.Release)) => nameof(ReleaseBinding),
            _ => null,
        };
        if (stub is not null)
        {
            return AccessTools.DeclaredMethod(typeof(FigureRollbackTests), stub);
        }

        if (
            string.Equals(call.DeclaringType.Name, nameof(FigureRuntime), StringComparison.Ordinal)
            && call.Name
                is "IsAllowed"
                    or "IsBuiltIn"
                    or "IsProviderAsset"
                    or "Expire"
                    or "EvictAsset"
                    or "Release"
                    or "HasOwner"
                    or "Fail"
                    or "Reset"
        )
        {
            MethodInfo target = string.Equals(call.Name, "Reset", StringComparison.Ordinal)
                ? AccessTools.DeclaredMethod(
                    typeof(FigureRuntime),
                    "Reset",
                    call.Parameters.Count == 1 ? [typeof(bool)] : []
                )
                : AccessTools.DeclaredMethod(typeof(FigureRuntime), call.Name);
            return CompileRuntimeAdapter(target, compiled);
        }

        return null;
    }

    private static void IgnoreDestroy(Object _) { }

    private static int FrameNumber() => 10;

    private static string EmptyString() => "";

    private static string ObjectName(Object _) => s_objectName;

    private static GraphicsBuffer.Target VertexTarget(Mesh _) => GraphicsBuffer.Target.Vertex;

    private static GraphicsBuffer.Target IndexTarget(Mesh _) => GraphicsBuffer.Target.Index;

    private static void SkipDiscover(string _) { }

    private static void ReleaseBinding(FigureBinding binding)
    {
        s_released = true;
        CompileRestore()(binding);
    }

    private static FigureBinding Bind(Mesh original, Mesh reduced)
    {
        var binding = (FigureBinding)RuntimeHelpers.GetUninitializedObject(typeof(FigureBinding));
        FakeUnityObject.SetField(binding, "<Original>k__BackingField", original);
        FakeUnityObject.SetField(
            binding,
            "<Filter>k__BackingField",
            FakeUnityObject.CreateLive<MeshFilter>()
        );
        FakeUnityObject.SetField(
            binding,
            "<Renderer>k__BackingField",
            FakeUnityObject.CreateLive<MeshRenderer>()
        );
        FakeUnityObject.SetField(binding, "_proxy", FakeUnityObject.CreateLive<MeshRenderer>());
        FakeUnityObject.SetField(binding, "_originalShadow", ShadowCastingMode.On);
        FakeUnityObject.SetField(binding, "_installed", reduced);
        return binding;
    }

    private static Func<FigureBinding, bool> CompileMaterialsMatch()
    {
        MethodInfo method = AccessTools.DeclaredMethod(typeof(FigureBinding), "MaterialsMatch");
        using var code = new DynamicMethodDefinition(method);
        foreach (var instruction in code.Definition.Body.Instructions)
        {
            if (instruction.Operand is MethodReference call)
            {
                string? stub = call.Name switch
                {
                    "GetSharedMaterials" => nameof(CopySharedMaterials),
                    "get_subMeshCount" => nameof(GetSubMeshCount),
                    "HasPropertyBlock" => nameof(NoPropertyBlock),
                    _ => null,
                };
                if (stub is not null)
                {
                    instruction.OpCode = CecilCode.Call;
                    instruction.Operand = code.Module.ImportReference(
                        AccessTools.DeclaredMethod(typeof(FigureRollbackTests), stub)
                    );
                }
            }
        }

        return code.Generate().CreateDelegate<Func<FigureBinding, bool>>();
    }

    private static void CopySharedMaterials(Renderer _, List<Material> target)
    {
        target.Clear();
        target.AddRange(s_sharedMaterials);
    }

    private static int GetSubMeshCount(Mesh _) => s_subMeshCount;

    private static bool NoPropertyBlock(Renderer _) => false;

    private static Action<FigureBinding> CompileRestore()
    {
        MethodInfo original = AccessTools.DeclaredMethod(
            typeof(FigureBinding),
            nameof(FigureBinding.Restore)
        );
        using var code = new DynamicMethodDefinition(original);
        foreach (var instruction in code.Definition.Body.Instructions)
        {
            if (instruction.Operand is MethodReference call && Replacement(call.Name) is { } stub)
            {
                instruction.OpCode = CecilCode.Call;
                instruction.Operand = code.Module.ImportReference(stub);
            }
        }

        return code.Generate().CreateDelegate<Action<FigureBinding>>();
    }

    private static MethodInfo? Replacement(string name)
    {
        string? routine = name switch
        {
            "op_Equality" => nameof(Same),
            "op_Inequality" => nameof(Different),
            "get_sharedMesh" => nameof(GetMesh),
            "set_sharedMesh" => nameof(SetMesh),
            "get_shadowCastingMode" => nameof(GetMode),
            "set_shadowCastingMode" => nameof(SetMode),
            "set_enabled" => nameof(SetEnabled),
            _ => null,
        };
        return routine is null
            ? null
            : AccessTools.DeclaredMethod(typeof(FigureRollbackTests), routine);
    }

    private static bool Same(Object? a, Object? b) => ReferenceEquals(a, b);

    private static bool Different(Object? a, Object? b) => !ReferenceEquals(a, b);

    private static Mesh? GetMesh(MeshFilter _) => s_mesh;

    private static void SetMesh(MeshFilter _, Mesh? mesh) => s_mesh = mesh;

    private static ShadowCastingMode GetMode(Renderer _) => s_mode;

    private static void SetMode(Renderer _, ShadowCastingMode mode) => s_mode = mode;

    private static void SetEnabled(Renderer _, bool enabled) => s_proxyEnabled = enabled;
}
