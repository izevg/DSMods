using System.Runtime.InteropServices;

namespace DojinshiShop.ModsBase.Domain.Sdk;

public enum PortStatus
{
    Unavailable = 0,
    Ready = 1,
    Denied = 2,
    WrongPhase = 3,
    Conflict = 4,
    Invalid = 5,
    Stale = 6,
    Busy = 7,
    Faulted = 8,
    Missing = 9,
}

public enum GoodsFormat
{
    Doujin = 0,
    Manga = 1,
    Dvd = 2,
    Game = 3,
    Figure = 4,
    Dakimakura = 5,
    Tapestry = 6,
    FigureLoose = 7,
    Goods = 8,
    Magazine = 9,
    DakimakuraPack = 10,
    TcgPack = 11,
    TcgBox = 12,
    TcgSingle = 13,
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct PortResult<T>(PortStatus Status, T Value)
{
    public PortStatus Status { get; } = Status;

    public T Value { get; } = Value;

    public bool IsReady => Status == PortStatus.Ready;
}

public interface IQuery<TRequest, TResult>
{
    PortResult<TResult> Read(TRequest request);
}

public interface ICommand<TRequest>
{
    PortStatus Submit(TRequest request);
}
