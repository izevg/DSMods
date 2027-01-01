using System;
using System.Collections.Generic;
using DojinshiShop.ModsBase.Runtime.Patching;

namespace DojinshiShop.ModsBase.Runtime.Hosting;

public interface IModHost : IDisposable
{
    IReadOnlyList<PatchStartupEntry> PatchSnapshot { get; }

    IReadOnlyList<string> ActiveModuleIds { get; }

    int FailedModuleCount { get; }

    void Register(IModConfig config, IReadOnlyList<IModModule> modules);
}
