using System;
using System.Diagnostics.CodeAnalysis;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;

namespace DojinshiShop.ModsBase.Runtime.Isolation;

internal static class SaveDirectoryLease
{
    internal sealed record Binding(Func<string?> Read, Action<string?> Write);

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Preserve both failed assignment and rollback failures."
    )]
    internal static IDisposable Acquire(
        string path,
        Binding save,
        Binding profile,
        Action resetProfile
    )
    {
        var scope = new TeardownScope();
        try
        {
            Assign(scope, save, path);
            Assign(scope, profile, path);
            resetProfile();
            return scope;
        }
        catch (Exception error)
        {
            try
            {
                scope.Dispose();
            }
            catch (Exception cleanup)
            {
                throw new AggregateException("Save directory rollback failed.", error, cleanup);
            }

            throw;
        }
    }

    private static void Assign(TeardownScope scope, Binding binding, string path)
    {
        string? previous = binding.Read();
        scope.Register(() =>
        {
            if (string.Equals(binding.Read(), path, StringComparison.Ordinal))
            {
                binding.Write(previous);
            }
        });
        binding.Write(path);
        if (!string.Equals(binding.Read(), path, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The save path changed during isolation setup.");
        }
    }
}
