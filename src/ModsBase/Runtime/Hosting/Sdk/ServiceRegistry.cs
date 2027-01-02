using System;
using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Hosting;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk;

internal sealed class ServiceRegistry(Version apiVersion)
{
    private const string PlatformModId = "modsbase";

    private sealed record SystemEntry(
        NamespacedId Id,
        object Service,
        CapabilityAccess Access,
        PortStatus Status,
        bool TrustedOnly
    );

    private sealed record ExternalEntry(
        Type Contract,
        NamespacedId Id,
        Version Version,
        string Provider,
        object Service
    );

    private readonly object _gate = new();
    private readonly Dictionary<Type, SystemEntry> _system = [];
    private readonly Dictionary<(Type Contract, NamespacedId Id), ExternalEntry> _external = [];
    private bool _sealedSystem;

    internal void RegisterDefault<T>(string key, T service)
        where T : class =>
        RegisterSystemCore(
            typeof(T),
            new NamespacedId(PlatformModId, key),
            service,
            CapabilityAccess.None,
            PortStatus.Unavailable,
            trustedOnly: false
        );

    internal void RegisterActive<T>(
        string key,
        T service,
        CapabilityAccess access,
        bool trustedOnly
    )
        where T : class =>
        RegisterSystemCore(
            typeof(T),
            new NamespacedId(PlatformModId, key),
            service,
            access,
            PortStatus.Ready,
            trustedOnly
        );

    internal void SealSystem()
    {
        lock (_gate)
        {
            _sealedSystem = true;
        }
    }

    internal IServiceRegistry CreateScoped(
        string ownerModId,
        bool trusted,
        TeardownScope scope,
        Func<bool> isOpen
    ) => new ScopedServices(this, ownerModId, trusted, scope, isOpen);

    private void RegisterSystemCore(
        Type contract,
        NamespacedId id,
        object service,
        CapabilityAccess access,
        PortStatus status,
        bool trustedOnly
    )
    {
        lock (_gate)
        {
            if (_sealedSystem)
            {
                throw new InvalidOperationException(
                    "System service registrations are sealed after host startup."
                );
            }

            if (_system.ContainsKey(contract))
            {
                throw new InvalidOperationException(
                    $"System service '{contract.FullName}' is already registered."
                );
            }

            _system.Add(contract, new SystemEntry(id, service, access, status, trustedOnly));
        }
    }

    private CapabilityDescriptor DescribeCore<T>(ServiceKey<T> key, bool trusted)
        where T : class
    {
        lock (_gate)
        {
            if (key.IsSystem)
            {
                if (!_system.TryGetValue(typeof(T), out SystemEntry? entry))
                {
                    return new CapabilityDescriptor(
                        default,
                        apiVersion,
                        PlatformModId,
                        CapabilityAccess.None,
                        PortStatus.Missing
                    );
                }

                if (entry.TrustedOnly && !trusted)
                {
                    return new CapabilityDescriptor(
                        entry.Id,
                        apiVersion,
                        PlatformModId,
                        CapabilityAccess.None,
                        PortStatus.Denied
                    );
                }

                return new CapabilityDescriptor(
                    entry.Id,
                    apiVersion,
                    PlatformModId,
                    entry.Access,
                    entry.Status
                );
            }

            return _external.TryGetValue((typeof(T), key.Id), out ExternalEntry? ext)
                ? new CapabilityDescriptor(
                    ext.Id,
                    ext.Version,
                    ext.Provider,
                    CapabilityAccess.Read,
                    PortStatus.Ready
                )
                : new CapabilityDescriptor(
                    key.Id,
                    apiVersion,
                    string.Empty,
                    CapabilityAccess.None,
                    PortStatus.Missing
                );
        }
    }

    private bool TryGetCore<T>(ServiceKey<T> key, bool trusted, out T? service)
        where T : class
    {
        lock (_gate)
        {
            if (key.IsSystem)
            {
                if (_system.TryGetValue(typeof(T), out SystemEntry? entry))
                {
                    if (entry.TrustedOnly && !trusted)
                    {
                        service = null;
                        return false;
                    }

                    service = (T)entry.Service;
                    return true;
                }

                service = null;
                return false;
            }

            if (_external.TryGetValue((typeof(T), key.Id), out ExternalEntry? ext))
            {
                service = (T)ext.Service;
                return true;
            }

            service = null;
            return false;
        }
    }

    private PortStatus ProvideCore<T>(
        string ownerModId,
        ServiceKey<T> key,
        Version version,
        T service,
        TeardownScope scope
    )
        where T : class
    {
        if (key.IsSystem || version is null || service is null)
        {
            return PortStatus.Invalid;
        }

        if (!string.Equals(key.Id.ModId, ownerModId, StringComparison.Ordinal))
        {
            return PortStatus.Denied;
        }

        var composite = (typeof(T), key.Id);
        var entry = new ExternalEntry(typeof(T), key.Id, version, ownerModId, service);
        lock (_gate)
        {
            if (_external.ContainsKey(composite))
            {
                return PortStatus.Conflict;
            }

            _external.Add(composite, entry);
        }

        scope.Register(() => RemoveExternal(composite, entry));
        return PortStatus.Ready;
    }

    private void RemoveExternal((Type Contract, NamespacedId Id) key, ExternalEntry expected)
    {
        lock (_gate)
        {
            if (
                _external.TryGetValue(key, out ExternalEntry? current)
                && ReferenceEquals(current, expected)
            )
            {
                _external.Remove(key);
            }
        }
    }

    private sealed class ScopedServices(
        ServiceRegistry registry,
        string ownerModId,
        bool trusted,
        TeardownScope scope,
        Func<bool> isOpen
    ) : IServiceRegistry
    {
        public CapabilityDescriptor Describe<T>(ServiceKey<T> key)
            where T : class
        {
            EnsureOpen();
            return registry.DescribeCore(key, trusted);
        }

        public T Get<T>(ServiceKey<T> key)
            where T : class
        {
            EnsureOpen();
            if (registry.TryGetCore(key, trusted, out T? service) && service is not null)
            {
                return service;
            }

            throw new KeyNotFoundException(
                $"Service '{typeof(T).FullName}' ({key.Id}) is not available for '{ownerModId}'."
            );
        }

        public bool TryGet<T>(out T? service)
            where T : class
        {
            EnsureOpen();
            return registry.TryGetCore(default(ServiceKey<T>), trusted, out service);
        }

        public bool TryGet<T>(ServiceKey<T> key, out T? service)
            where T : class
        {
            EnsureOpen();
            return registry.TryGetCore(key, trusted, out service);
        }

        public PortStatus Provide<T>(ServiceKey<T> key, Version version, T service)
            where T : class =>
            !isOpen()
                ? PortStatus.WrongPhase
                : registry.ProvideCore(ownerModId, key, version, service, scope);

        private void EnsureOpen()
        {
            if (!isOpen())
            {
                throw new ObjectDisposedException(nameof(IServiceRegistry));
            }
        }
    }
}
