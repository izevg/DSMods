using System.Collections.Generic;
using DojinshiShop.ModsBase.Runtime.Hosting;
using DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;
using DojinshiShop.ZeroDay.Contexts.CounterTapestry;
using DojinshiShop.ZeroDay.Contexts.FloorPlan;
using DojinshiShop.ZeroDay.Contexts.NpcRobotAi;
using DojinshiShop.ZeroDay.Contexts.ProtonPerf;
using DojinshiShop.ZeroDay.Contexts.VisibilityUi;
using DojinshiShop.ZeroDay.Contexts.VisualRendering;

namespace DojinshiShop.ZeroDay;

internal static class ZeroDayModules
{
    internal static IReadOnlyList<IModModule> Create() =>
        [
            new CounterGoodsLayoutModule(),
            new CounterTapestryModule(),
            new FloorPlanModule(),
            new NpcRobotAiModule(),
            new ProtonPerfModule(),
            new VisibilityUiModule(),
            new VisualRenderingModule(),
        ];
}
