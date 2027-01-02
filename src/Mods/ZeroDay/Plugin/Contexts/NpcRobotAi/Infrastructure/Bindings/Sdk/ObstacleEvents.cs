using System.Runtime.InteropServices;
using System.Threading;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Hosting;

namespace DojinshiShop.ZeroDay.Contexts.NpcRobotAi;

[StructLayout(LayoutKind.Auto)]
public readonly record struct ObstacleRevision(long Revision, bool Recollect)
{
    public long Revision { get; } = Revision;

    public bool Recollect { get; } = Recollect;
}

internal static class ObstacleEvents
{
    private static IModContext? s_context;
    private static long s_revision;
    private static int s_dirtyState;
    private static long s_observedCount;
    private static long s_recollectCount;

    internal static long ObservedCount => Volatile.Read(ref s_observedCount);

    internal static long RecollectCount => Volatile.Read(ref s_recollectCount);

    internal static void Connect(IModContext context)
    {
        s_context = context;
        Volatile.Write(ref s_dirtyState, 0);
        Volatile.Write(ref s_observedCount, 0);
        Volatile.Write(ref s_recollectCount, 0);
        context.Events.Subscribe<ObstacleRevision>(EventPriority.Monitor, OnObserved);
        context.OnTeardown(() =>
        {
            if (ReferenceEquals(s_context, context))
            {
                s_context = null;
                Volatile.Write(ref s_dirtyState, 0);
            }
        });
    }

    internal static void MarkClean() => Volatile.Write(ref s_dirtyState, 0);

    internal static void NotifyDirty(bool recollect)
    {
        IModContext? context = s_context;
        if (context is null)
        {
            return;
        }

        int target = recollect ? 2 : 1;
        while (true)
        {
            int current = Volatile.Read(ref s_dirtyState);
            if (current >= target)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref s_dirtyState, target, current) == current)
            {
                break;
            }
        }

        long next = Interlocked.Increment(ref s_revision);
        context.Events.Publish(new ObstacleRevision(next, recollect));
    }

    private static EventDecision OnObserved(in ObstacleRevision value, in EventOutcome current)
    {
        Interlocked.Increment(ref s_observedCount);
        if (value.Recollect)
        {
            Interlocked.Increment(ref s_recollectCount);
        }

        return default;
    }
}
