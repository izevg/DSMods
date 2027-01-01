using System;
using System.Reflection;
using HarmonyLib.Public.Patching;
using MonoMod.Utils;

namespace DojinshiShop.ModsBase.TestKit.Harmony;

// Harmony still emits the patch wrappers against shipping IL. The CLR cannot JIT
// Unity engine calls, so the Proton test covers installing the runtime detours.
internal sealed class ManagedPatchCompilation : IDisposable
{
    private static int s_active;
    private static ManagedPatchCompilation? s_capture;
    private static bool s_registered;

    private readonly MethodBase? _target;
    private readonly ManagedPatchCompilation? _previous;
    private MethodBase? _wrapper;
    private bool _disposed;

    internal ManagedPatchCompilation(MethodBase? target = null)
    {
        RegisterResolver();
        _target = target;
        _previous = s_capture;
        if (_target is not null)
        {
            s_capture = this;
        }

        s_active++;
    }

    internal T GetWrapper<T>()
        where T : Delegate =>
        _wrapper is MethodInfo method
            ? method.CreateDelegate<T>()
            : throw new InvalidOperationException("Harmony did not emit the requested wrapper.");

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            s_active--;
            if (ReferenceEquals(s_capture, this))
            {
                s_capture = _previous;
            }
        }
    }

    // Register before any test asks Harmony to resolve and cache a method patcher.
    internal static void RegisterResolver()
    {
        if (!s_registered)
        {
            PatchManager.ResolvePatcher += Resolve;
            s_registered = true;
        }
    }

    private static void Resolve(object? sender, PatchManager.PatcherResolverEventArgs args)
    {
        if (args.MethodPatcher is ManagedMethodPatcher managed)
        {
            args.MethodPatcher = new CompileOnlyPatcher(managed);
        }
    }

    private sealed class CompileOnlyPatcher(ManagedMethodPatcher managed)
        : MethodPatcher(managed.Original)
    {
        public override DynamicMethodDefinition CopyOriginal() => managed.CopyOriginal();

        public override DynamicMethodDefinition? PrepareOriginal() =>
            s_active != 0 ? CopyOriginal() : managed.PrepareOriginal();

        public override MethodBase DetourTo(MethodBase replacement)
        {
            if (s_active == 0)
            {
                return managed.DetourTo(replacement);
            }

            for (
                ManagedPatchCompilation? capture = s_capture;
                capture is not null;
                capture = capture._previous
            )
            {
                if (Equals(capture._target, Original))
                {
                    capture._wrapper = replacement;
                }
            }

            return replacement;
        }
    }
}
