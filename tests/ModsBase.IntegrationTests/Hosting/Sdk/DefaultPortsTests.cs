using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Content;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Hosting;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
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

    [Fact]
    public void AllEightyTwoDomainSdkPortsResolveToImmutableUnavailableDefaultsWithoutSideEffects()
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

        Assert.Equal(82, portTypes.Length);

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

        Assert.Equal(272, totalProperties);
        Assert.Empty(System.IO.Directory.GetFileSystemEntries(cache.Path));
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
