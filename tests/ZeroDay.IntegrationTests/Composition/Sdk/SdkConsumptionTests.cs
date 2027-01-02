using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using DojinshiShop.ModsBase.Domain.Geometry.Simplification;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Hosting;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Hosting;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Leases;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Rendering.Lod;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using DojinshiShop.ModsBase.TestKit.Fixtures;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;
using DojinshiShop.ZeroDay.Contexts.NpcRobotAi;
using DojinshiShop.ZeroDay.Contexts.ProtonPerf;
using DojinshiShop.ZeroDay.Contexts.VisualRendering;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using DojinshiShop.ZeroDay.Domain.VisualRendering;
using HarmonyLib;
using Hshop.Game.Depth;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests.Composition.Sdk;

[Collection("StaticGameState")]
public sealed class SdkConsumptionTests
{
    internal sealed class VisualConfigSnapshot : IDisposable
    {
        private static readonly string[] PropertyNames =
        [
            "SmoothShadows",
            "DarkenSky",
            "IndoorBudget",
            "PortalCulling",
            "BehindCameraSmallShadowCulling",
            "FigureShadowProxy",
            "FigureVisualLod1",
            "CustomItemsStaticFigures",
        ];

        private readonly (PropertyInfo Property, object? Value)[] _saved;

        internal VisualConfigSnapshot()
        {
            _saved = new (PropertyInfo, object?)[PropertyNames.Length];
            for (int i = 0; i < PropertyNames.Length; i++)
            {
                PropertyInfo property = typeof(VisualRenderingModule).GetProperty(
                    PropertyNames[i],
                    BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public
                )!;
                _saved[i] = (property, property.GetValue(null));
            }
        }

        public void Dispose()
        {
            for (int i = 0; i < _saved.Length; i++)
            {
                _saved[i].Property.SetValue(null, _saved[i].Value);
            }
        }
    }

    [Fact]
    public void ConnectedZeroDayModulesConsumeEventBusPipelineRegistryAndLeaseBrokerCleanly()
    {
        using var visualSnapshot = new VisualConfigSnapshot();
        using TeardownScope hooks = PreserveOtherHooks();
        using var folder = new TemporaryDirectory();
        using var compilation = new ManagedPatchCompilation();
        using var log = new ManualLogSource("sdk-consumption");
        var config = new ConfigFile(Path.Combine(folder.Path, "zd.cfg"), saveOnInit: false);

        using (
            var registry = new ModuleRegistry(
                ZeroDayPlugin.Guid,
                log,
                static () => { },
                static () => { }
            )
        )
        {
            registry.Register(new BepInExModConfig(config), ZeroDayModules.Create());
            Assert.Equal(0, registry.FailedModuleCount);

            ObstacleEvents.NotifyDirty(recollect: false);
            ObstacleEvents.NotifyDirty(recollect: false);
            ObstacleEvents.NotifyDirty(recollect: true);
            ObstacleEvents.NotifyDirty(recollect: true);
            ObstacleEvents.NotifyDirty(recollect: false);
            Assert.Equal(2, ObstacleEvents.ObservedCount);
            Assert.Equal(1, ObstacleEvents.RecollectCount);
            ObstacleEvents.MarkClean();
            ObstacleEvents.NotifyDirty(recollect: false);
            Assert.Equal(3, ObstacleEvents.ObservedCount);

            AssertShadowBudgetNoChangeReleasesSlot(registry.Context);

            Assert.Equal(
                RenderBudgetPolicy.IndoorShadowDistance(50f, 0f),
                ShadowBudgetAdapter.EvaluateIndoorDistance(50f, 0f)
            );
            Assert.Equal(
                RenderBudgetPolicy.IndoorShadowDistance(50f, 0.75f),
                ShadowBudgetAdapter.EvaluateIndoorDistance(50f, 0.75f)
            );

            IRegistry<NamespacedId, FigureLodKind> frozenKinds = registry.Context.Registries.Read(
                ShadowBudgetAdapter.LodKindsCatalog
            );
            Assert.True(frozenKinds.IsFrozen);
            Assert.Equal(2, frozenKinds.Count);
            var resolved = new List<FigureLodKind>(2);
            ShadowBudgetAdapter.ResolveKinds(proxy: true, visual: true, resolved);
            Assert.Equal([FigureLodKind.ShadowProxy, FigureLodKind.VisualLod1], resolved);
            AssertResolveKindsZeroAlloc(resolved);

            var unit = FakeUnityObject.CreateLive<Transform>();
            var filter = FakeUnityObject.CreateLive<MeshFilter>();
            Assert.True(CounterClaim.TryAcquire(unit, filter, out CounterClaim.ClaimLease? first));
            Assert.NotNull(first);
            Assert.False(
                CounterClaim.TryAcquire(unit, filter, out CounterClaim.ClaimLease? second)
            );
            using (second)
            {
                Assert.Null(second);
            }
            first!.Dispose();
            Assert.True(CounterClaim.TryAcquire(unit, filter, out CounterClaim.ClaimLease? third));
            third!.Dispose();
        }
    }

    private static void AssertResolveKindsZeroAlloc(List<FigureLodKind> buffer)
    {
        RunResolveKindsLoop(buffer, 10_000);
        long before = GC.GetAllocatedBytesForCurrentThread();
        RunResolveKindsLoop(buffer, 10_000);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
        Assert.Equal([FigureLodKind.ShadowProxy, FigureLodKind.VisualLod1], buffer);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunResolveKindsLoop(List<FigureLodKind> buffer, int iterations)
    {
        for (int i = 0; i < iterations; i++)
        {
            ShadowBudgetAdapter.ResolveKinds(proxy: true, visual: true, buffer);
        }
    }

    private static void AssertShadowBudgetNoChangeReleasesSlot(IModContext context)
    {
        var urp = FakeUnityObject.CreateLive<UniversalRenderPipelineAsset>();
        Assert.False(
            ShadowBudgetAdapter.TryBeginShadowDistance(
                urp,
                authored: 50f,
                secondsInside: 0f,
                out float unchangedWritten,
                out Handle unchangedHandle,
                out long unchangedGen
            )
        );
        Assert.Equal(50f, unchangedWritten);
        Assert.Equal(default, unchangedHandle);
        Assert.Equal(0L, unchangedGen);
        Assert.True(
            ShadowBudgetAdapter.TryBeginShadowDistance(
                urp,
                authored: 50f,
                secondsInside: 2f,
                out float reducedWritten,
                out Handle reducedHandle,
                out long reducedGen
            )
        );
        Assert.True(reducedWritten < 50f);
        Assert.True(reducedGen > 0);
        Assert.True(context.Services.TryGet(out IShadowSlot? shadowSlot));
        Assert.True(shadowSlot!.End(reducedHandle, reducedGen, reducedWritten).ShouldRestore);

        RunNoChangeShadowLoop(urp, 10_000);
        long before = GC.GetAllocatedBytesForCurrentThread();
        RunNoChangeShadowLoop(urp, 10_000);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunNoChangeShadowLoop(UniversalRenderPipelineAsset urp, int iterations)
    {
        for (int i = 0; i < iterations; i++)
        {
            _ = ShadowBudgetAdapter.TryBeginShadowDistance(
                urp,
                authored: 50f,
                secondsInside: 0f,
                out _,
                out _,
                out _
            );
        }
    }

    [Fact]
    public void DisabledVisualRenderingModuleDoesNotPublishSdkRegistries()
    {
        using var visualSnapshot = new VisualConfigSnapshot();
        using TeardownScope hooks = PreserveOtherHooks();
        using var folder = new TemporaryDirectory();
        string path = Path.Combine(folder.Path, "disabled.cfg");
        File.WriteAllText(
            path,
            """
            [Modules]
            CounterGoodsLayout = false
            CounterTapestry = false
            FloorPlanSafeAreas = false
            NpcRobotAi = false
            ProtonPerf = false
            VisibilityUi = false
            VisualRendering = false
            """
        );
        var config = new ConfigFile(path, saveOnInit: false);
        using var log = new ManualLogSource("sdk-disabled");
        using var registry = new ModuleRegistry(
            ZeroDayPlugin.Guid,
            log,
            static () => { },
            static () => { }
        );

        registry.Register(new BepInExModConfig(config), ZeroDayModules.Create());

        Assert.Empty(registry.ActiveModuleIds);
        IRegistry<NamespacedId, FigureLodKind> kinds = registry.Context.Registries.Read(
            ShadowBudgetAdapter.LodKindsCatalog
        );
        Assert.Equal(0, kinds.Count);
    }

    [Fact]
    public void UntrustedHostConnectionDeniesTrustedUnityAdaptersAndModuleFailureRollsBackSdk()
    {
        using var log = new ManualLogSource("sdk-untrusted-host");
        using var cache = new TemporaryDirectory();
        using var baseHost = ModsBaseHost.PublishForTest(log, cache.Path);

        Assert.True(
            ModsBaseHost.TryConnect(
                "org.untrusted.client",
                "0.1.0",
                "0.2.0",
                out IModHost host,
                out string reason
            ),
            reason
        );
        using (host)
        {
            ISdkHost sdk = Assert.IsAssignableFrom<ISdkHost>(host);
            Assert.False(sdk.Context.Services.TryGet(out IResourceSlots? _));
            Assert.False(sdk.Context.Services.TryGet(out IShadowSlot? _));
            Assert.False(sdk.Context.Services.TryGet(out IAsyncMeshLodRuntime? _));
            Assert.Throws<InvalidOperationException>(() =>
                sdk.Context.Events.Publish(new ObstacleRevision(99, Recollect: false))
            );

            var config = new ConfigFile(Path.Combine(cache.Path, "untrusted.cfg"), false);
            host.Register(
                new BepInExModConfig(config),
                [new PassingModule(), new ThrowingSdkModule()]
            );
            Assert.Equal(["Passing"], host.ActiveModuleIds);
            Assert.Equal(1, host.FailedModuleCount);
            Assert.Equal(
                0,
                sdk.Context.Registries.Read(
                    new RegistryKey<int>(new NamespacedId("org.untrusted.client", "aborted"))
                ).Count
            );
        }
    }

    [Fact]
    public void AwakeTrustAllowsZeroDayAssemblyAndDeniesForeignAssemblyModuleUnderSameGuid()
    {
        using var visualSnapshot = new VisualConfigSnapshot();
        using TeardownScope hooks = PreserveOtherHooks();
        using var folder = new TemporaryDirectory();
        using var compilation = new ManagedPatchCompilation();
        using var log = new ManualLogSource("sdk-awake-trust");

        Assembly zeroDayAssembly = typeof(ZeroDayPlugin).Assembly;
        PluginInfo awakeInfo = CreateAwakePluginInfo(ZeroDayPlugin.Guid, zeroDayAssembly.Location);
        using var baseHost = ModsBaseHost.PublishForTest(
            log,
            folder.Path,
            (guid, asm, plug) => ModsBaseHost.VerifyPluginInfo(awakeInfo, guid, asm, plug)
        );

        ZeroDayPlugin plugin = FakeUnityObject.CreateLive<ZeroDayPlugin>();
        Assert.True(
            ZeroDayStartup.TryConnectFromPlugin(plugin, out IModHost host, out string reason),
            reason
        );
        using (host)
        {
            ISdkHost sdk = Assert.IsAssignableFrom<ISdkHost>(host);
            Assert.True(sdk.Context.Services.TryGet(out IResourceSlots? _));
            Assert.True(sdk.Context.Services.TryGet(out IShadowSlot? _));
            Assert.True(sdk.Context.Services.TryGet(out IAsyncMeshLodRuntime? _));

            var probe = new ForeignAssemblyProbeModule();
            var config = new ConfigFile(Path.Combine(folder.Path, "awake.cfg"), saveOnInit: false);
            var modules = new List<IModModule>(ZeroDayModules.Create()) { probe };

            host.Register(new BepInExModConfig(config), modules);

            Assert.Equal(0, host.FailedModuleCount);
            Assert.True(probe.Connected);
            Assert.False(probe.GotResourceSlots);
            Assert.False(probe.GotShadowSlot);
            Assert.False(probe.GotMeshLodRuntime);
            Assert.Equal(PortStatus.Denied, probe.ResourceSlotsStatus);
        }
    }

    [Fact]
    public void ForeignCallerHoldingPluginReferenceAndDestroyedPluginAreDeniedOnRootContext()
    {
        using var folder = new TemporaryDirectory();
        using var log = new ManualLogSource("sdk-caller-bound");
        Assembly zeroDayAssembly = typeof(ZeroDayPlugin).Assembly;
        PluginInfo awakeInfo = CreateAwakePluginInfo(ZeroDayPlugin.Guid, zeroDayAssembly.Location);
        using var baseHost = ModsBaseHost.PublishForTest(
            log,
            folder.Path,
            (guid, asm, plug) => ModsBaseHost.VerifyPluginInfo(awakeInfo, guid, asm, plug)
        );

        // Foreign assembly calling TryConnect while holding a live ZeroDayPlugin must be denied.
        ZeroDayPlugin livePlugin = FakeUnityObject.CreateLive<ZeroDayPlugin>();
        Assert.True(
            ModsBaseHost.TryConnect(
                livePlugin,
                ZeroDayPlugin.Guid,
                PluginVersion.MinSdk,
                ZeroDayStartup.MaxSdk,
                out IModHost foreignHost,
                out string reason1
            ),
            reason1
        );
        using (foreignHost)
        {
            ISdkHost sdk = Assert.IsAssignableFrom<ISdkHost>(foreignHost);
            Assert.False(sdk.Context.Services.TryGet(out IResourceSlots? _));
            Assert.False(sdk.Context.Services.TryGet(out IShadowSlot? _));
            Assert.False(sdk.Context.Services.TryGet(out IAsyncMeshLodRuntime? _));
            Assert.Throws<InvalidOperationException>(() =>
                sdk.Context.Events.Publish(new ObstacleRevision(1, Recollect: false))
            );
        }

        // Destroyed Unity wrapper passed even from ZeroDay's own assembly must be denied.
        ZeroDayPlugin destroyedPlugin = FakeUnityObject.CreateDestroyed<ZeroDayPlugin>();
        Assert.True(
            ZeroDayStartup.TryConnectFromPlugin(
                destroyedPlugin,
                out IModHost destroyedHost,
                out string reason2
            ),
            reason2
        );
        using (destroyedHost)
        {
            ISdkHost sdk = Assert.IsAssignableFrom<ISdkHost>(destroyedHost);
            Assert.False(sdk.Context.Services.TryGet(out IResourceSlots? _));
            Assert.False(sdk.Context.Services.TryGet(out IShadowSlot? _));
            Assert.False(sdk.Context.Services.TryGet(out IAsyncMeshLodRuntime? _));
        }
    }

    [Fact]
    public void ReentrantDisposeDuringConnectRollsBackInFlightLeaseAndStopsFurtherModules()
    {
        using var folder = new TemporaryDirectory();
        using var log = new ManualLogSource("sdk-reentrant-dispose");
        using var baseHost = ModsBaseHost.PublishForTest(log, folder.Path);

        Assert.True(
            ModsBaseHost.TryConnect(
                "org.reentrant.mod",
                PluginVersion.MinSdk,
                ZeroDayStartup.MaxSdk,
                out IModHost host,
                out string reason
            ),
            reason
        );

        int cleanedUp = 0;
        int siblingActivated = 0;
        var selfDisposing = new ReentrantDisposingModule(host, () => cleanedUp++);
        var sibling = new SiblingRecordingModule(() => siblingActivated++);
        var config = new ConfigFile(Path.Combine(folder.Path, "reentrant.cfg"), saveOnInit: false);

        host.Register(new BepInExModConfig(config), [selfDisposing, sibling]);

        Assert.Empty(host.ActiveModuleIds);
        Assert.Equal(0, host.FailedModuleCount);
        Assert.Equal(1, cleanedUp);
        Assert.Equal(0, siblingActivated);
        PatchInstaller.RequireAvailable(
            PatchInstaller.GetOwner("org.reentrant.mod", selfDisposing.Id)
        );
        host.Dispose();
        Assert.Equal(1, cleanedUp);
    }

    [Fact]
    public void ReentrantDisposeDuringBindOrCreatePatchPlanSkipsSubsequentCallbacks()
    {
        using var folder = new TemporaryDirectory();
        using var log = new ManualLogSource("sdk-reentrant-setup");
        using var baseHost = ModsBaseHost.PublishForTest(log, folder.Path);

        Assert.True(
            ModsBaseHost.TryConnect(
                "org.reentrant.bind",
                PluginVersion.MinSdk,
                ZeroDayStartup.MaxSdk,
                out IModHost bindHost,
                out string reason1
            ),
            reason1
        );
        using (bindHost)
        {
            var disposeInBind = new SetupDisposeModule(bindHost, disposeInBind: true);
            var bindCfg = new ConfigFile(Path.Combine(folder.Path, "bind.cfg"), saveOnInit: false);
            bindHost.Register(new BepInExModConfig(bindCfg), [disposeInBind]);
            Assert.Empty(bindHost.ActiveModuleIds);
            Assert.False(disposeInBind.CreatePatchPlanCalled);
            Assert.False(disposeInBind.ConnectCalled);
            Assert.False(disposeInBind.ActivateCalled);
        }

        Assert.True(
            ModsBaseHost.TryConnect(
                "org.reentrant.plan",
                PluginVersion.MinSdk,
                ZeroDayStartup.MaxSdk,
                out IModHost planHost,
                out string reason2
            ),
            reason2
        );
        using (planHost)
        {
            var disposeInPlan = new SetupDisposeModule(planHost, disposeInBind: false);
            var planCfg = new ConfigFile(Path.Combine(folder.Path, "plan.cfg"), saveOnInit: false);
            planHost.Register(new BepInExModConfig(planCfg), [disposeInPlan]);
            Assert.Empty(planHost.ActiveModuleIds);
            Assert.True(disposeInPlan.CreatePatchPlanCalled);
            Assert.False(disposeInPlan.ConnectCalled);
            Assert.False(disposeInPlan.ActivateCalled);
        }
    }

    private sealed class SetupDisposeModule(IModHost host, bool disposeInBind)
        : IModModule,
            ISdkModule
    {
        public string Id => disposeInBind ? "DisposeInBind" : "DisposeInPlan";
        public string Description => "Disposes host during Bind or CreatePatchPlan.";
        public bool DefaultEnabled => true;
        internal bool CreatePatchPlanCalled { get; private set; }
        internal bool ConnectCalled { get; private set; }
        internal bool ActivateCalled { get; private set; }

        public void Bind(IModConfig config)
        {
            if (disposeInBind)
            {
                host.Dispose();
            }
        }

        public PatchPlan CreatePatchPlan()
        {
            CreatePatchPlanCalled = true;
            if (!disposeInBind)
            {
                host.Dispose();
            }

            return new PatchPlan();
        }

        public void Connect(IModContext context) => ConnectCalled = true;

        public void Activate(TeardownScope scope) => ActivateCalled = true;
    }

    [Fact]
    public void ReferenceOverlayRefreshClearsDirtyLatchInsideFrameOrForceGuard()
    {
        using var visualSnapshot = new VisualConfigSnapshot();
        using TeardownScope hooks = PreserveOtherHooks();
        using var folder = new TemporaryDirectory();
        using var compilation = new ManagedPatchCompilation();
        using var log = new ManualLogSource("sdk-reference-overlay");
        var config = new ConfigFile(Path.Combine(folder.Path, "ref.cfg"), saveOnInit: false);

        using var registry = new ModuleRegistry(
            ZeroDayPlugin.Guid,
            log,
            static () => { },
            static () => { }
        );
        registry.Register(new BepInExModConfig(config), ZeroDayModules.Create());

        var grid = new RobotFloorGrid(0f, 0f, 4, 4, 0.25f);
        var depth = FakeUnityObject.CreateLive<DepthGame>();
        var publication = new RobotObstacleIndex.Publication();

        ObstacleEvents.NotifyDirty(recollect: true);
        ObstacleEvents.NotifyDirty(recollect: false);
        Assert.Equal(1, ObstacleEvents.ObservedCount);
        Assert.Equal(1, ObstacleEvents.RecollectCount);

        publication.RefreshReference(grid, depth, "1F", frame: 10, force: false);
        ObstacleEvents.NotifyDirty(recollect: false);
        Assert.Equal(2, ObstacleEvents.ObservedCount);

        // Same frame without force does not refresh and must not clear dirty state.
        publication.RefreshReference(grid, depth, "1F", frame: 10, force: false);
        ObstacleEvents.NotifyDirty(recollect: false);
        Assert.Equal(2, ObstacleEvents.ObservedCount);

        // Forced refresh clears dirty state so subsequent notifications publish again.
        publication.RefreshReference(grid, depth, "1F", frame: 10, force: true);
        ObstacleEvents.NotifyDirty(recollect: false);
        Assert.Equal(3, ObstacleEvents.ObservedCount);
    }

    private sealed class ReentrantDisposingModule(IModHost host, Action onCleanup)
        : IModModule,
            ISdkModule
    {
        public string Id => "AlphaReentrant";
        public string Description => "Disposes host during Connect.";
        public bool DefaultEnabled => true;

        public void Bind(IModConfig config) { }

        public PatchPlan CreatePatchPlan()
        {
            var plan = new PatchPlan();
            plan.Patch(
                AccessTools.DeclaredMethod(typeof(ReentrantDisposingModule), nameof(TargetBody)),
                postfix: new HarmonyMethod(typeof(ReentrantDisposingModule), nameof(PostfixNoop))
            );
            return plan;
        }

        public void Connect(IModContext context)
        {
            context.OnTeardown(onCleanup);
            host.Dispose();
        }

        public void Activate(TeardownScope scope) { }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int TargetBody() => 1;

        private static void PostfixNoop() { }
    }

    private sealed class SiblingRecordingModule(Action onActivate) : IModModule
    {
        public string Id => "BetaSibling";
        public string Description => "Must not install after re-entrant dispose.";
        public bool DefaultEnabled => true;

        public void Bind(IModConfig config) { }

        public PatchPlan CreatePatchPlan() => new();

        public void Activate(TeardownScope scope) => onActivate();
    }

    private static PluginInfo CreateAwakePluginInfo(string guid, string location)
    {
        var info = (PluginInfo)RuntimeHelpers.GetUninitializedObject(typeof(PluginInfo));
        SetAutoProperty(
            info,
            nameof(PluginInfo.Metadata),
            new BepInPlugin(guid, "ZeroDay", "0.1.1")
        );
        SetAutoProperty(info, nameof(PluginInfo.Location), location);
        SetAutoProperty(info, nameof(PluginInfo.Instance), null);
        return info;
    }

    private static void SetAutoProperty(object target, string propertyName, object? value)
    {
        PropertyInfo? prop = target
            .GetType()
            .GetProperty(
                propertyName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
            );
        if (prop?.SetMethod is not null)
        {
            prop.SetValue(target, value);
            return;
        }

        FieldInfo field = target
            .GetType()
            .GetField(
                $"<{propertyName}>k__BackingField",
                BindingFlags.Instance | BindingFlags.NonPublic
            )!;
        field.SetValue(target, value);
    }

    private sealed class ForeignAssemblyProbeModule : IModModule, ISdkModule
    {
        public string Id => "ForeignProbe";
        public string Description => "Probe from test assembly under trusted GUID.";
        public bool DefaultEnabled => true;
        internal bool Connected { get; private set; }
        internal bool GotResourceSlots { get; private set; }
        internal bool GotShadowSlot { get; private set; }
        internal bool GotMeshLodRuntime { get; private set; }
        internal PortStatus ResourceSlotsStatus { get; private set; }

        public void Bind(IModConfig config) { }

        public PatchPlan CreatePatchPlan() => new();

        public void Connect(IModContext context)
        {
            Connected = true;
            GotResourceSlots = context.Services.TryGet(out IResourceSlots? _);
            GotShadowSlot = context.Services.TryGet(out IShadowSlot? _);
            GotMeshLodRuntime = context.Services.TryGet(out IAsyncMeshLodRuntime? _);
            ResourceSlotsStatus = context
                .Services.Describe(default(ServiceKey<IResourceSlots>))
                .Status;
        }

        public void Activate(TeardownScope scope) { }
    }

    private sealed class PassingModule : IModModule
    {
        public string Id => "Passing";
        public string Description => "Legacy module.";
        public bool DefaultEnabled => true;

        public void Bind(IModConfig config) { }

        public PatchPlan CreatePatchPlan() => new();

        public void Activate(TeardownScope scope) { }
    }

    private sealed class ThrowingSdkModule : IModModule, ISdkModule
    {
        public string Id => "Throwing";
        public string Description => "Failing SDK module.";
        public bool DefaultEnabled => true;

        public void Bind(IModConfig config) { }

        public PatchPlan CreatePatchPlan() => new();

        public void Connect(IModContext context)
        {
            var cat = context.Registries.Define(
                new RegistryKey<int>(new NamespacedId("org.untrusted.client", "aborted"))
            );
            cat.Register(new NamespacedId("org.untrusted.client", "bad"), 1);
            throw new InvalidOperationException("Simulated Connect failure.");
        }

        public void Activate(TeardownScope scope) { }
    }

    private static TeardownScope PreserveOtherHooks()
    {
        var cleanup = new TeardownScope();
        Func<int> memory = CardArtPatch.ReadSystemMemoryMiB;
        ConfigEntry<float>? idle = CardArtPatch.ConfiguredIdleSeconds;
        ConfigEntry<float>? quiet = StockRebuildPatch.QuietSeconds;
        ConfigEntry<bool>? widened = RegisterCounterWidth.Enabled;
        CardArtPatch.ReadSystemMemoryMiB = static () => 32 * 1024;
        cleanup.Register(() => CardArtPatch.ReadSystemMemoryMiB = memory);
        cleanup.Register(() => CardArtPatch.ConfiguredIdleSeconds = idle);
        cleanup.Register(() => StockRebuildPatch.QuietSeconds = quiet);
        cleanup.Register(() => RegisterCounterWidth.Enabled = widened);
        return cleanup;
    }
}
