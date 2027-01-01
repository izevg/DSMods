using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using DojinshiShop.ModsBase.Runtime.Resources.Lifetime;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;

namespace DojinshiShop.ModsBase.Runtime.UI;

public interface IUiLifecycle
{
    IDisposable Register(
        object owner,
        string modGuid,
        string screen,
        long epoch,
        Action<TeardownScope> subscribe
    );

    void EvictDead();
}

public sealed class ScreenRegistry : IUiLifecycle, IDisposable
{
    private readonly Dictionary<ScreenKey, Registration> _registrations = [];
    private bool _closed;

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Subscription failure rolls back the subscriptions already acquired."
    )]
    [SuppressMessage(
        "Globalization",
        "CA1308",
        Justification = "Plugin GUID keys normalize to lower-invariant."
    )]
    public IDisposable Register(
        object owner,
        string modGuid,
        string screen,
        long epoch,
        Action<TeardownScope> subscribe
    )
    {
        if (_closed)
        {
            throw new ObjectDisposedException(nameof(ScreenRegistry));
        }
        if (owner is null || !IsLive(owner))
        {
            throw new ArgumentException("A live screen owner is required.", nameof(owner));
        }
        if (string.IsNullOrWhiteSpace(modGuid) || string.IsNullOrWhiteSpace(screen))
        {
            throw new InvalidOperationException("A mod GUID and screen key are required.");
        }

        var key = new ScreenKey(modGuid.ToLowerInvariant(), screen, epoch);
        EvictDead();
        if (_registrations.ContainsKey(key))
        {
            throw new InvalidOperationException(
                $"Screen '{modGuid}/{screen}' already has a live registration at epoch {epoch}."
            );
        }

        var registration = new Registration(this, key, owner);
        _registrations.Add(key, registration);
        try
        {
            subscribe(registration.Scope);
            return registration;
        }
        catch (Exception primary)
        {
            try
            {
                registration.Dispose();
            }
            catch (Exception cleanup)
            {
                throw new AggregateException(primary, cleanup);
            }

            throw;
        }
    }

    public void EvictDead() =>
        DisposeRegistrations(
            _registrations.Values.Where(static registration => !registration.IsOwnerLive)
        );

    public void Dispose()
    {
        if (!_closed)
        {
            _closed = true;
            DisposeRegistrations(_registrations.Values);
        }
    }

    private static void DisposeRegistrations(IEnumerable<Registration> registrations)
    {
        using var cleanup = new TeardownScope();
        foreach (Registration registration in registrations)
        {
            cleanup.Register(registration.Dispose);
        }
    }

    private static bool IsLive(object owner) =>
        owner is not UnityEngine.Object instance || UnityObjectGuard.IsLive(instance);

    private sealed record ScreenKey(string ModGuid, string Screen, long Epoch);

    private sealed class Registration(ScreenRegistry registry, ScreenKey key, object owner)
        : IDisposable
    {
        private readonly WeakReference<object> _owner = new(owner);
        private bool _closed;

        internal bool IsOwnerLive => _owner.TryGetTarget(out object target) && IsLive(target);

        internal TeardownScope Scope { get; } = new();

        public void Dispose()
        {
            if (!_closed)
            {
                _closed = true;
                try
                {
                    Scope.Dispose();
                }
                finally
                {
                    registry._registrations.Remove(key);
                }
            }
        }
    }
}
