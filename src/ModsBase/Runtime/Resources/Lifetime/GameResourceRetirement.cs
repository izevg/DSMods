using DojinshiShop.ModsBase.Domain.Resources;
using Hshop;
using UnityEngine;

namespace DojinshiShop.ModsBase.Runtime.Resources.Lifetime;

internal sealed class GameResourceRetirement : IResourceRetirement<Object>
{
    internal static IResourceRetirement<Object> Instance { get; } = new GameResourceRetirement();

    private GameResourceRetirement() { }

    public void Retire(Object resource) => HsRetire.Later(resource);
}
