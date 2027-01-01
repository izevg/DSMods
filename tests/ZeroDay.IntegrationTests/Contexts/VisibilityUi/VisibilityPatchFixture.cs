using System;
using System.Linq;
using System.Reflection;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ZeroDay.Contexts.VisibilityUi;

namespace DojinshiShop.ZeroDay.IntegrationTests;

internal static class VisibilityPatchFixture
{
    internal static PatchLease Install(params MethodBase[] originals)
    {
        var module = new VisibilityUiModule();
        PatchPlan production = module.CreatePatchPlan();
        var selected = new PatchPlan(production.BindAdmission);
        foreach (
            PatchPlan.PatchTarget target in production
                .Capture()
                .Where(target => originals.Contains(target.Original))
        )
        {
            selected.Patch(
                target.Original,
                target.Prefix,
                target.Postfix,
                target.Transpiler,
                target.Finalizer
            );
        }
        return PatchInstaller.Install(
            PatchInstaller.GetOwner(ZeroDayPlugin.Guid, module.Id),
            selected,
            module.Activate
        );
    }
}
