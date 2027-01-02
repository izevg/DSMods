using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using DojinshiShop.ModsBase.TestKit.Fixtures;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.VisualRendering;
using DojinshiShop.ZeroDay.Domain.VisualRendering.FigureLod;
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
    public void DetachingFigureBeforeReadbackDispatchDoesNotLeaveInflightMarkerOnDisk()
    {
        using var cache = new TemporaryDirectory();
        string marker = Path.Combine(cache.Path, "readback.inflight");
        using var workers = new FigureWorkers(cache.Path);
        FieldInfo workersField = AccessTools.DeclaredField(typeof(FigureRuntime), "s_workers");
        FieldInfo ticketsField = AccessTools.DeclaredField(typeof(FigureRuntime), "s_tickets");
        FieldInfo generationField = AccessTools.DeclaredField(
            typeof(FigureRuntime),
            "s_generation"
        );
        FieldInfo failedField = AccessTools.DeclaredField(typeof(FigureRuntime), "s_failed");
        FieldInfo inputTicketField = AccessTools.DeclaredField(
            typeof(FigureRuntime),
            "s_inputTicket"
        );
        try
        {
            int generation = (int)generationField.GetValue(null)!;
            var job = new FigureJob(
                generation,
                1,
                FigureJobStep.Prepare,
                [FigureLodKind.VisualLod1],
                [],
                [],
                3,
                false,
                default,
                default,
                [],
                null,
                null,
                "detached figure",
                null
            );
            Assert.True(workers.TrySubmit(job));
            FigureResult? result = WaitResult(workers);
            Assert.NotNull(result);
            Assert.Equal(FigureNotice.RequestReadback, result!.Notice);
            Assert.False(File.Exists(marker));

            workersField.SetValue(null, workers);
            inputTicketField.SetValue(null, 1);
            Type assetType = typeof(FigureRuntime).GetNestedType("Asset", BindingFlags.NonPublic)!;
            object asset = RuntimeHelpers.GetUninitializedObject(assetType);
            FakeUnityObject.SetField(
                asset,
                "<Source>k__BackingField",
                FakeUnityObject.CreateLive<Mesh>()
            );
            FakeUnityObject.SetField(asset, "<Job>k__BackingField", job);
            object tickets = ticketsField.GetValue(null)!;
            tickets.GetType().GetMethod("Add")!.Invoke(tickets, [1, asset]);

            CompileAccept()(result);
            Assert.False(File.Exists(marker));
            Assert.False((bool)failedField.GetValue(null)!);
            Assert.Equal(0, (int)inputTicketField.GetValue(null)!);
            Assert.Same(workers, workersField.GetValue(null));

            failedField.SetValue(null, true);
            CompileReset()();
            Assert.False((bool)failedField.GetValue(null)!);

            using var abortWorkers = new FigureWorkers(cache.Path);
            Assert.True(abortWorkers.TryMarkReadback("abort before submit"));
            Assert.True(File.Exists(marker));
            Assert.True(abortWorkers.ClearReadbackMarker());
            Assert.False(File.Exists(marker));
        }
        finally
        {
            failedField.SetValue(null, false);
            CompileReset()();
        }
    }

    [Fact]
    public void DestroyedMeshIsImmediatelyEvictedOnCancelBeforeReadbackAndByExpire()
    {
        using var cache = new TemporaryDirectory();
        using var workers = new FigureWorkers(cache.Path);
        FieldInfo workersField = AccessTools.DeclaredField(typeof(FigureRuntime), "s_workers");
        FieldInfo assetsField = AccessTools.DeclaredField(typeof(FigureRuntime), "s_assets");
        FieldInfo ticketsField = AccessTools.DeclaredField(typeof(FigureRuntime), "s_tickets");
        FieldInfo inputTicketField = AccessTools.DeclaredField(
            typeof(FigureRuntime),
            "s_inputTicket"
        );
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
            workersField.SetValue(null, workers);
            int generation = (int)generationField.GetValue(null)!;

            // Case 1: Mesh destroyed before RequestReadback -> CancelPendingAsset must evict from s_assets.
            var cancelMesh = FakeUnityObject.CreateLive<Mesh>();
            object cancelAsset = CreatePendingAsset(cancelMesh, generation, ticket: 11);
            assets.Add(cancelMesh, cancelAsset);
            tickets.Add(11, cancelAsset);
            inputTicketField.SetValue(null, 11);
            FakeUnityObject.MarkDestroyed(cancelMesh);
            Assert.True(IsUnityNull(cancelMesh));

            CompileAccept()(new FigureResult(generation, 11, FigureNotice.RequestReadback));
            Assert.False(assets.Contains(cancelMesh));
            Assert.False(tickets.Contains(11));
            Assert.Equal(0, (int)inputTicketField.GetValue(null)!);

            // Case 2: Incomplete destroyed Mesh entry still in s_assets -> Expire must evict it cleanly.
            var staleMesh = FakeUnityObject.CreateLive<Mesh>();
            object staleAsset = CreatePendingAsset(staleMesh, generation, ticket: 12);
            assets.Add(staleMesh, staleAsset);
            tickets.Add(12, staleAsset);
            inputTicketField.SetValue(null, 12);
            FakeUnityObject.MarkDestroyed(staleMesh);
            Assert.True(IsUnityNull(staleMesh));

            expire.Invoke(null, [100]);
            Assert.False(assets.Contains(staleMesh));
            Assert.False(tickets.Contains(12));
            Assert.Equal(0, (int)inputTicketField.GetValue(null)!);
        }
        finally
        {
            CompileReset()();
        }
    }

    private static bool IsUnityNull(Object value) => value == null;

    private static object CreatePendingAsset(Mesh source, int generation, int ticket)
    {
        Type assetType = typeof(FigureRuntime).GetNestedType("Asset", BindingFlags.NonPublic)!;
        object asset = RuntimeHelpers.GetUninitializedObject(assetType);
        var job = new FigureJob(
            generation,
            ticket,
            FigureJobStep.Prepare,
            [FigureLodKind.VisualLod1],
            [],
            [],
            3,
            false,
            default,
            default,
            [],
            null,
            null,
            "destroyed mesh",
            null
        );
        FakeUnityObject.SetField(asset, "<Source>k__BackingField", source);
        FakeUnityObject.SetField(asset, "<Job>k__BackingField", job);
        return asset;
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
        FieldInfo validProvider = AccessTools.DeclaredField(
            typeof(FigureRuntime),
            "s_validProvider"
        );
        try
        {
            ShopWorld.Extra[productId] = data;
            validProvider.SetValue(null, true);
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
            validProvider.SetValue(null, false);
            bindings.Clear();
            s_mesh = null;
        }
    }

    private static FigureResult? WaitResult(FigureWorkers workers)
    {
        for (int i = 0; i < 200; i++)
        {
            if (workers.TryReceive(out FigureResult? result) && result is not null)
            {
                return result;
            }

            Thread.Sleep(10);
        }

        return null;
    }

    private static Action<FigureResult> CompileAccept()
    {
        var compiled = new Dictionary<MethodInfo, MethodInfo>();
        return CompileRuntimeAdapter(
                AccessTools.DeclaredMethod(typeof(FigureRuntime), "Accept"),
                compiled
            )
            .CreateDelegate<Action<FigureResult>>();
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
                    or "StartReadback"
                    or "CancelPendingAsset"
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
