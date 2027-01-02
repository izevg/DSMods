using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Content;
using DojinshiShop.ModsBase.Domain.Sdk.Engine;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Extras;
using DojinshiShop.ModsBase.Domain.Sdk.Hosting;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Presentation;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Domain.Sdk.Shop;
using DojinshiShop.ModsBase.Domain.Sdk.World;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk;
using DojinshiShop.ModsBase.TestKit.Fixtures;
using Xunit;

namespace DojinshiShop.ModsBase.IntegrationTests.Hosting.Sdk;

public sealed class DefaultPortsTests
{
    private static readonly string[] PortNamespaces =
    [
        "DojinshiShop.ModsBase.Domain.Sdk.Content",
        "DojinshiShop.ModsBase.Domain.Sdk.Extras",
        "DojinshiShop.ModsBase.Domain.Sdk.Shop",
        "DojinshiShop.ModsBase.Domain.Sdk.World",
        "DojinshiShop.ModsBase.Domain.Sdk.Presentation",
        "DojinshiShop.ModsBase.Domain.Sdk.Engine",
    ];

    private static readonly Type[] ExpectedNewPorts =
    [
        typeof(IEntityIndex),
        typeof(ISurfaceStyles),
        typeof(IMediaPlayback),
        typeof(IShelfSigns),
        typeof(IInputFocus),
        typeof(IWorldEncounters),
        typeof(IContentPacks),
        typeof(IItemEditor),
        typeof(ILiveCatalog),
        typeof(IStorefront),
        typeof(ISalesHistory),
        typeof(IItemCustody),
    ];

    [Fact]
    public void AllNinetyFourDomainSdkPortsResolveToImmutableUnavailableDefaultsWithoutSideEffects()
    {
        Type[] portTypes = typeof(IProductCatalog)
            .Assembly.GetExportedTypes()
            .Where(static t =>
                t.IsInterface
                && t.Namespace is not null
                && PortNamespaces.Contains(t.Namespace, StringComparer.Ordinal)
            )
            .OrderBy(static t => t.FullName, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(94, portTypes.Length);
        foreach (Type added in ExpectedNewPorts)
        {
            Assert.Contains(added, portTypes);
        }

        Assert.Contains(typeof(ICardCollection), portTypes);
        Assert.DoesNotContain(
            portTypes,
            static t => string.Equals(t.Name, "ICardInventory", StringComparison.Ordinal)
        );

        using var log = new ManualLogSource("default-ports");
        using var cache = new TemporaryDirectory();
        using var kernel = new SdkKernel(log, new Version(0, 1, 1), cache.Path);
        using ModContext context = kernel.CreateContext(
            "org.example.defaults",
            string.Empty,
            loadIndex: 0,
            trusted: false
        );

        int totalProperties = 0;
        foreach (Type portType in portTypes)
        {
            object port = VerifyPortResolvedAndUnavailable(context.Services, portType);
            foreach (PropertyInfo prop in portType.GetProperties())
            {
                totalProperties++;
                object member = prop.GetValue(port)!;
                Assert.NotNull(member);
                Assert.Same(member, prop.GetValue(port));
                VerifyNoOpMember(prop.PropertyType, member);
            }
        }

        Assert.Equal(356, totalProperties);
        Assert.Empty(System.IO.Directory.GetFileSystemEntries(cache.Path));
    }

    [Fact]
    public void TypedSettingsAndKeyedLeaseDefaultsReturnUnavailableWithoutThrowing()
    {
        using var log = new ManualLogSource("default-ports-extended");
        using var cache = new TemporaryDirectory();
        using var kernel = new SdkKernel(log, new Version(0, 1, 1), cache.Path);
        using ModContext context = kernel.CreateContext(
            "org.example.extended",
            string.Empty,
            loadIndex: 0,
            trusted: false
        );

        ISettings settings = context.Services.Get(default(ServiceKey<ISettings>));
        var intKey = new SettingKey<int>(
            new NamespacedId("org.example", "volume"),
            new NamespacedId("modsbase", "global"),
            DefaultValue: 75,
            LegacyAlias: "Audio/Volume",
            RestartOnly: false
        );

        PortResult<int> read = settings.Read(intKey);
        Assert.Equal(PortStatus.Unavailable, read.Status);
        Assert.Equal(75, read.Value);
        Assert.Equal(PortStatus.Unavailable, settings.Write(intKey, 50));

        ISurfaceStyles surfaces = context.Services.Get(default(ServiceKey<ISurfaceStyles>));
        PortResult<ILease?> surfaceLease = surfaces.Apply.TryAcquire(
            new SurfaceSlot(new Handle(1, 1, 1), 0, new NamespacedId("game", "screen")),
            default
        );
        Assert.Equal(PortStatus.Unavailable, surfaceLease.Status);
        Assert.Null(surfaceLease.Value);

        IShelfSigns signs = context.Services.Get(default(ServiceKey<IShelfSigns>));
        PortResult<ILease?> signLease = signs.Preview.TryAcquire(
            new SignAnchor(new Handle(1, 2, 1), 0, 0),
            default
        );
        Assert.Equal(PortStatus.Unavailable, signLease.Status);
        Assert.Null(signLease.Value);

        ICounterLayout counter = context.Services.Get(default(ServiceKey<ICounterLayout>));
        Assert.Equal(
            PortStatus.Unavailable,
            counter.Orient.Add(EventPriority.Normal, static (pose, next) => next(pose))
        );
    }

    private static object VerifyPortResolvedAndUnavailable(IServiceRegistry services, Type portType)
    {
        object key = Activator.CreateInstance(typeof(ServiceKey<>).MakeGenericType(portType))!;
        var descriptor = (CapabilityDescriptor)
            typeof(IServiceRegistry)
                .GetMethod(nameof(IServiceRegistry.Describe))!
                .MakeGenericMethod(portType)
                .Invoke(services, [key])!;
        Assert.Equal(PortStatus.Unavailable, descriptor.Status);
        Assert.Equal(CapabilityAccess.None, descriptor.Access);
        Assert.Equal("modsbase", descriptor.Provider);
        Assert.Equal(
            "modsbase:" + ToAsciiLower(portType.Name.Substring(1)),
            descriptor.Id.ToString()
        );

        return typeof(IServiceRegistry)
            .GetMethod(nameof(IServiceRegistry.Get))!
            .MakeGenericMethod(portType)
            .Invoke(services, [key])!;
    }

    private static void VerifyNoOpMember(Type memberType, object member)
    {
        Type def = memberType.GetGenericTypeDefinition();
        if (def == typeof(IContentRegistry<>))
        {
            VerifyEmptyRegistry(memberType, member);
        }
        else if (def == typeof(IQuery<,>))
        {
            object result = memberType
                .GetMethod("Read")!
                .Invoke(member, [DefaultArg(memberType.GetGenericArguments()[0])])!;
            Assert.Equal(
                PortStatus.Unavailable,
                result.GetType().GetProperty("Status")!.GetValue(result)
            );
        }
        else if (def == typeof(ICommand<>))
        {
            object status = memberType
                .GetMethod("Submit")!
                .Invoke(member, [DefaultArg(memberType.GetGenericArguments()[0])])!;
            Assert.Equal(PortStatus.Unavailable, status);
        }
        else if (def == typeof(IEventSource<>))
        {
            var sub = (EventSubscription)
                memberType.GetMethod("Subscribe")!.Invoke(member, [EventPriority.Normal, null])!;
            Assert.False(sub.IsActive);
            sub.Dispose();
        }
        else if (def == typeof(IDecorators<,>))
        {
            object status = memberType
                .GetMethod("Add")!
                .Invoke(member, [EventPriority.Normal, null])!;
            Assert.Equal(PortStatus.Unavailable, status);
        }
        else if (def == typeof(ILeaseBroker<,>))
        {
            object result = memberType
                .GetMethod("TryAcquire")!
                .Invoke(
                    member,
                    [
                        DefaultArg(memberType.GetGenericArguments()[0]),
                        DefaultArg(memberType.GetGenericArguments()[1]),
                    ]
                )!;
            Assert.Equal(
                PortStatus.Unavailable,
                result.GetType().GetProperty("Status")!.GetValue(result)
            );
            Assert.Null(result.GetType().GetProperty("Value")!.GetValue(result));
        }
        else
        {
            Assert.Fail($"Unexpected SDK port member type '{memberType}'.");
        }
    }

    private static void VerifyEmptyRegistry(Type memberType, object member)
    {
        Type entryType = memberType.GetGenericArguments()[0];
        Type baseReg = typeof(IRegistry<,>).MakeGenericType(typeof(NamespacedId), entryType);
        Assert.Equal(0, (int)baseReg.GetProperty("Count")!.GetValue(member)!);
        Assert.True((bool)baseReg.GetProperty("IsFrozen")!.GetValue(member)!);
        Assert.Empty((IEnumerable)baseReg.GetProperty("Ids")!.GetValue(member)!);
        object status = memberType
            .GetMethod("Register")!
            .Invoke(member, [new NamespacedId("org.test", "item"), DefaultArg(entryType)])!;
        Assert.Equal(PortStatus.Unavailable, status);
    }

    private static object? DefaultArg(Type type) =>
        type.IsValueType ? Activator.CreateInstance(type) : null;

    private static string ToAsciiLower(string text)
    {
        char[] chars = text.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (chars[i] is >= 'A' and <= 'Z')
            {
                chars[i] = (char)(chars[i] + ('a' - 'A'));
            }
        }

        return new string(chars);
    }
}
