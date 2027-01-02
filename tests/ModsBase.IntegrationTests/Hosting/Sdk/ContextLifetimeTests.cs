using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Hosting;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Domain.Sdk.Shop;
using DojinshiShop.ModsBase.Runtime.Hosting;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Leases;
using DojinshiShop.ModsBase.Runtime.Rendering.Lod;
using DojinshiShop.ModsBase.TestKit.Fixtures;
using DojinshiShop.ModsBase.TestKit.Unity;
using Xunit;

namespace DojinshiShop.ModsBase.IntegrationTests.Hosting.Sdk;

public sealed class ContextLifetimeTests
{
    private readonly record struct TestSignal(int Value);

    private interface ICustomQuote
    {
        int GetYen();
    }

    private sealed class CustomQuote : ICustomQuote
    {
        public int GetYen() => 500;
    }

    [Fact]
    public void UntrustedContextIsDeniedTrustedUnityAdaptersWhileTrustedContextReceivesThem()
    {
        Assert.Null(
            ModsBaseHost.VerifyLiveTrustedPlugin(
                "org.untrusted.mod",
                typeof(ContextLifetimeTests).Assembly
            )
        );

        using var log = new ManualLogSource("trusted-gate");
        using var cache = new TemporaryDirectory();
        using var kernel = new SdkKernel(log, new Version(0, 1, 1), cache.Path);

        using (
            ModContext untrusted = kernel.CreateContext(
                "org.untrusted.mod",
                string.Empty,
                loadIndex: 0,
                trusted: false
            )
        )
        {
            Assert.False(untrusted.Services.TryGet(out IResourceSlots? _));
            Assert.False(untrusted.Services.TryGet(out IShadowSlot? _));
            Assert.False(untrusted.Services.TryGet(out IAsyncMeshLodRuntime? _));
            Assert.Equal(
                PortStatus.Denied,
                untrusted.Services.Describe(default(ServiceKey<IResourceSlots>)).Status
            );
            Assert.Equal(
                PortStatus.Denied,
                untrusted.Services.Describe(default(ServiceKey<IShadowSlot>)).Status
            );
            Assert.Equal(
                PortStatus.Denied,
                untrusted.Services.Describe(default(ServiceKey<IAsyncMeshLodRuntime>)).Status
            );
            Assert.Throws<KeyNotFoundException>(() =>
                untrusted.Services.Get(default(ServiceKey<IResourceSlots>))
            );
            Assert.True(untrusted.Services.TryGet(out IPricing? pricing));
            Assert.NotNull(pricing);
        }

        using (
            ModContext trusted = kernel.CreateContext(
                "org.trusted.adapter",
                string.Empty,
                loadIndex: 0,
                trusted: true
            )
        )
        {
            Assert.True(trusted.Services.TryGet(out IResourceSlots? slots));
            Assert.True(trusted.Services.TryGet(out IShadowSlot? shadow));
            Assert.True(trusted.Services.TryGet(out IAsyncMeshLodRuntime? lod));
            Assert.NotNull(slots);
            Assert.NotNull(shadow);
            Assert.NotNull(lod);
            Assert.Equal(
                PortStatus.Ready,
                trusted.Services.Describe(default(ServiceKey<IResourceSlots>)).Status
            );
        }
    }

    [Fact]
    public void ContextTeardownUnwindsInReverseOrderCleansServicesAndRefusesPostDisposeUse()
    {
        using var log = new ManualLogSource("context-lifetime");
        using var cache = new TemporaryDirectory();
        using var kernel = new SdkKernel(log, new Version(0, 1, 1), cache.Path);
        var order = new List<string>();
        int received = 0;
        var serviceKey = new ServiceKey<ICustomQuote>(new NamespacedId("org.alpha", "quote"));

        ModContext context = kernel.CreateContext(
            "org.alpha",
            "mod-a",
            loadIndex: 0,
            trusted: false,
            ownerAssembly: typeof(ContextLifetimeTests).Assembly
        );
        using (context)
        {
            context.OnTeardown(() => order.Add("first"));
            context.OnTeardown(() => order.Add("second"));
            Assert.Equal(
                PortStatus.Ready,
                context.Services.Provide(serviceKey, new Version(1, 0, 0), new CustomQuote())
            );
            Assert.Equal(
                PortStatus.Denied,
                context.Services.Provide(
                    new ServiceKey<ICustomQuote>(new NamespacedId("org.other", "quote")),
                    new Version(1, 0, 0),
                    new CustomQuote()
                )
            );
            Assert.True(context.Services.TryGet(serviceKey, out ICustomQuote? provided));
            Assert.Equal(500, provided!.GetYen());

            var catalog = context.Registries.Define(
                new RegistryKey<int>(new NamespacedId("org.alpha", "items"))
            );
            catalog.Register(new NamespacedId("org.alpha", "one"), 1);
            context.PublishRegistries();

            context.Events.Subscribe<TestSignal>(
                EventPriority.Normal,
                (in TestSignal _, in EventOutcome _) =>
                {
                    received++;
                    return default;
                }
            );
            context.Events.Publish(new TestSignal(1));
            Assert.Equal(1, received);
        }

        Assert.Equal(["second", "first"], order);
        Assert.Throws<ObjectDisposedException>(() => context.Events.Publish(new TestSignal(2)));
        Assert.Throws<ObjectDisposedException>(() => context.Services.TryGet(out IPricing? _));

        using ModContext observer = kernel.CreateContext(
            "org.observer",
            string.Empty,
            loadIndex: 0,
            trusted: false
        );
        Assert.False(observer.Services.TryGet(serviceKey, out ICustomQuote? _));
        Assert.Equal(
            0,
            observer
                .Registries.Read(new RegistryKey<int>(new NamespacedId("org.alpha", "items")))
                .Count
        );
    }

    [Fact]
    public void VerifyPluginInfoTrustsSelectedAssemblyDuringAwakeAndPostAwakeAndRejectsSpoofs()
    {
        Assembly trustedAssembly = typeof(ModsBaseHost).Assembly;
        Assembly foreignAssembly = typeof(ContextLifetimeTests).Assembly;
        const string guid = "com.example.trusted";

        BaseUnityPlugin liveInstance = FakeUnityObject.CreateLive<ModsBasePlugin>();
        PluginInfo awakeInfo = CreatePluginInfo(guid, trustedAssembly.Location, instance: null);
        Assert.Same(
            trustedAssembly,
            ModsBaseHost.VerifyPluginInfo(awakeInfo, guid, trustedAssembly, liveInstance)
        );
        Assert.Null(ModsBaseHost.VerifyPluginInfo(awakeInfo, guid, foreignAssembly, liveInstance));
        Assert.Null(ModsBaseHost.VerifyPluginInfo(awakeInfo, "com.example.other", trustedAssembly));

        BaseUnityPlugin destroyedPlugin = FakeUnityObject.CreateDestroyed<ModsBasePlugin>();
        Assert.NotNull(destroyedPlugin);
        Assert.True(IsUnityNull(destroyedPlugin));
        Assert.Null(
            ModsBaseHost.VerifyPluginInfo(awakeInfo, guid, trustedAssembly, destroyedPlugin)
        );

        PluginInfo postAwakeInfo = CreatePluginInfo(
            guid,
            trustedAssembly.Location,
            instance: liveInstance
        );
        Assert.Same(
            trustedAssembly,
            ModsBaseHost.VerifyPluginInfo(postAwakeInfo, guid, trustedAssembly, liveInstance)
        );
        Assert.Null(
            ModsBaseHost.VerifyPluginInfo(postAwakeInfo, guid, foreignAssembly, liveInstance)
        );

        PluginInfo destroyedInfo = CreatePluginInfo(
            guid,
            trustedAssembly.Location,
            instance: destroyedPlugin
        );
        Assert.Null(
            ModsBaseHost.VerifyPluginInfo(destroyedInfo, guid, trustedAssembly, liveInstance)
        );
    }

    [Fact]
    public void RootSdkHostPublishesDefinedRegistriesWithZeroModules()
    {
        using var log = new ManualLogSource("root-registries");
        using var cache = new TemporaryDirectory();
        using var kernel = new SdkKernel(log, new Version(0, 1, 1), cache.Path);

        var key = new RegistryKey<string>(new NamespacedId("org.root.mod", "items"));
        var entryId = new NamespacedId("org.root.mod", "alpha");
        var lateId = new NamespacedId("org.root.mod", "beta");

        using var rootHost = new ModuleRegistry(
            "org.root.mod",
            log,
            static () => { },
            static () => { },
            kernel,
            ownsKernel: false,
            trusted: false
        );
        using var peerHost = new ModuleRegistry(
            "org.peer.mod",
            log,
            static () => { },
            static () => { },
            kernel,
            ownsKernel: false,
            trusted: false
        );

        ISdkHost sdkRoot = Assert.IsAssignableFrom<ISdkHost>(rootHost);
        ISdkHost sdkPeer = Assert.IsAssignableFrom<ISdkHost>(peerHost);

        IContentRegistry<string> staged = sdkRoot.Context.Registries.Define(key);
        Assert.Equal(PortStatus.Ready, staged.Register(entryId, "A"));
        Assert.False(staged.IsFrozen);

        var config = new BepInExModConfig(
            new ConfigFile(Path.Combine(cache.Path, "root.cfg"), saveOnInit: false)
        );
        sdkRoot.Register(config, []);

        Assert.True(staged.IsFrozen);
        Assert.Equal(1, staged.Count);
        Assert.Equal(PortStatus.WrongPhase, staged.Register(lateId, "B"));
        Assert.Throws<InvalidOperationException>(() =>
            sdkRoot.Context.Registries.Define(
                new RegistryKey<string>(new NamespacedId("org.root.mod", "late-cat"))
            )
        );

        IRegistry<NamespacedId, string> rootRead = sdkRoot.Context.Registries.Read(key);
        Assert.True(rootRead.IsFrozen);
        Assert.Equal(1, rootRead.Count);
        Assert.True(rootRead.TryGet(entryId, out string rootVal));
        Assert.Equal("A", rootVal);

        IRegistry<NamespacedId, string> peerRead = sdkPeer.Context.Registries.Read(key);
        Assert.True(peerRead.IsFrozen);
        Assert.Equal(1, peerRead.Count);
        Assert.True(peerRead.TryGet(entryId, out string peerVal));
        Assert.Equal("A", peerVal);
    }

    [Fact]
    public void RootSdkHostRollsBackConflictingRegistriesOnRegister()
    {
        using var log = new ManualLogSource("root-registries-rollback");
        using var cache = new TemporaryDirectory();
        using var kernel = new SdkKernel(log, new Version(0, 1, 1), cache.Path);
        var config = new BepInExModConfig(
            new ConfigFile(Path.Combine(cache.Path, "rollback.cfg"), saveOnInit: false)
        );

        bool disconnected = false;
        using var conflictingHost = new ModuleRegistry(
            "org.conflict.mod",
            log,
            () => disconnected = true,
            static () => { },
            kernel,
            ownsKernel: false,
            trusted: false
        );
        using var peerHost = new ModuleRegistry(
            "org.peer.mod",
            log,
            static () => { },
            static () => { },
            kernel,
            ownsKernel: false,
            trusted: false
        );

        var conflictKey = new RegistryKey<int>(new NamespacedId("org.conflict.mod", "dup"));
        var dupId = new NamespacedId("org.conflict.mod", "same");
        IContentRegistry<int> dupCatalog = conflictingHost.Context.Registries.Define(conflictKey);
        Assert.Equal(PortStatus.Ready, dupCatalog.Register(dupId, 1));
        Assert.Equal(PortStatus.Conflict, dupCatalog.Register(dupId, 2));

        Assert.Throws<InvalidOperationException>(() => conflictingHost.Register(config, []));
        Assert.True(disconnected);
        Assert.Equal(0, peerHost.Context.Registries.Read(conflictKey).Count);
        Assert.Equal(PortStatus.Stale, dupCatalog.Register(dupId, 3));
    }

    private static bool IsUnityNull(UnityEngine.Object value) => value == null;

    private static PluginInfo CreatePluginInfo(
        string guid,
        string location,
        BaseUnityPlugin? instance
    )
    {
        var info = (PluginInfo)RuntimeHelpers.GetUninitializedObject(typeof(PluginInfo));
        SetAutoProperty(
            info,
            nameof(PluginInfo.Metadata),
            new BepInPlugin(guid, "Trusted", "1.0.0")
        );
        SetAutoProperty(info, nameof(PluginInfo.Location), location);
        SetAutoProperty(info, nameof(PluginInfo.Instance), instance);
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
}
