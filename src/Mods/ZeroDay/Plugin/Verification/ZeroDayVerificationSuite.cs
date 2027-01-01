using System;
using System.Collections;
using System.Collections.Generic;
using DojinshiShop.ModsBase.Runtime.Hosting;
using DojinshiShop.ModsBase.Runtime.Verification;
using Hshop.Game;
using Hshop.Game.Depth;

namespace DojinshiShop.ZeroDay.Verification;

internal sealed class ZeroDayVerificationSuite : IModVerificationSuite
{
    private readonly IModHost _host;
    private readonly string[] _modules;
    private readonly LifetimeRegressionChecks _lifetime = new();

    internal ZeroDayVerificationSuite(IModHost host, string[] modules)
    {
        _host = host;
        _modules = modules;
        Checks = Array.AsReadOnly<VerificationCheck>(
            [
                new(
                    "TcgPromoAndHeldPack",
                    () => Sync(() => PromoPackChecks.VerifyTcgPromoAndHeldPack(Shop()))
                ),
                new(
                    "PaidMopDelivery",
                    () => Sync(() => MopDeliveryChecks.VerifyPaidMopDelivery(Shop(), Depth()))
                ),
                new(
                    "LoadedPriceySinglesLimit",
                    () => SinglesLimitChecks.VerifyLoadedPriceySinglesLimit(Shop())
                ),
                new(
                    "StaffRestockConservation",
                    () => StaffRestockChecks.VerifyStaffRestockConservation(Shop(), Depth())
                ),
                new(
                    "FloorPlanNormalization",
                    () => Sync(() => FloorPlanChecks.VerifyFloorPlanNormalization(Depth()))
                ),
                new(
                    "StockBatcherCursorAfterRemoval",
                    () => Sync(StockCursorChecks.VerifyStockBatcherCursorAfterRemoval)
                ),
                new(
                    "RobotDockMoveAndRestore",
                    () =>
                        Sync(() =>
                            RobotRegressionChecks.VerifyRobotDockMoveAndRestore(Shop(), Depth())
                        )
                ),
                new(
                    "RobotStationaryAvoidance",
                    () => RobotRegressionChecks.VerifyRobotStationaryAvoidance(Shop(), Depth())
                ),
                new("TcgRootLifetimeAcrossTitleCycles", VerifyTcgLifetime),
                new("UiScreenAndDepthUiLifecycle", () => Sync(_lifetime.AssertUiLifecycle)),
                new("CounterTapestryRollAndRestore", VerifyStandaloneTapestry),
                new("CounterGoodsLayout", () => CounterGoodsLayoutChecks.Verify(Shop())),
            ]
        );
    }

    public string ModGuid => ZeroDayPlugin.Guid;

    public IReadOnlyList<VerificationCheck> Checks { get; }

    public VerificationCatalog CaptureCatalog() =>
        RegistrationCatalog.Capture(
            ModGuid,
            _modules,
            _host.ActiveModuleIds,
            _host.FailedModuleCount
        );

    private IEnumerator VerifyTcgLifetime()
    {
        yield return _lifetime.RunCycles();
        _lifetime.AssertTcgLifetime();
    }

    private IEnumerator VerifyStandaloneTapestry()
    {
        VerificationCatalog before = CaptureCatalog();
        yield return TapestryCounterChecks.VerifyStandalone(Shop());
        VerificationCatalog after = CaptureCatalog();
        VerificationAssert.That(
            string.Equals(
                before.RegistrationSha256,
                after.RegistrationSha256,
                StringComparison.Ordinal
            )
                && before.FailedModules == after.FailedModules
                && before.Registrations == after.Registrations,
            "Roll-only verification changed production patch registrations."
        );
    }

    private static IEnumerator Sync(Action action)
    {
        action();
        yield break;
    }

    private static ShopGame Shop()
    {
        var shop = ShopGame.Instance;
        return shop != null && shop.state != null && !shop.Booting
            ? shop
            : throw new InvalidOperationException("Current shop is unavailable.");
    }

    private static DepthGame Depth()
    {
        var depth = DepthGame.Instance;
        return depth != null && depth.attached
            ? depth
            : throw new InvalidOperationException("Current depth scene is unavailable.");
    }
}

internal static class VerificationAssert
{
    internal static void That(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
