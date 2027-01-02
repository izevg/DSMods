using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;

namespace DojinshiShop.ModsBase.Domain.Sdk.World;

[StructLayout(LayoutKind.Auto)]
public readonly record struct SaveView(NamespacedId Slot, long Generation, int Schema)
{
    public NamespacedId Slot { get; } = Slot;
    public long Generation { get; } = Generation;
    public int Schema { get; } = Schema;
}

public interface ISaveLifecycle
{
    IQuery<WorldKey, SaveView> Slot { get; }
    IEventSource<Change> Capturing { get; }
    IEventSource<Change> Committed { get; }
    IEventSource<Change> Loaded { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct SaveBlockData(NamespacedId Key, int Schema, BinaryBlock Payload)
{
    public NamespacedId Key { get; } = Key;
    public int Schema { get; } = Schema;
    public BinaryBlock Payload { get; } = Payload;
}

public interface IModSaveStore
{
    IQuery<NamespacedId, SaveBlockData> Read { get; }
    ICommand<SaveBlockData> Stage { get; }
    IDecorators<SaveBlockData, BinaryBlock> Serialize { get; }
    IDecorators<SaveBlockData, SaveBlockData> Migrate { get; }
}

public interface IWorldLifecycle
{
    IQuery<WorldKey, bool> Active { get; }
    IEventSource<Change> Attached { get; }
    IEventSource<Change> Detached { get; }
}
