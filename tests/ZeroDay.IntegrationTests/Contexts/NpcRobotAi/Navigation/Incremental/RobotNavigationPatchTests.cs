using System;
using System.Linq;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ZeroDay.Contexts.NpcRobotAi;
using HarmonyLib;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class RobotNavigationPatchTests
{
    [Fact]
    public void ObstacleAndDirtNotificationsInstallAndRollBackOnShippingMethods()
    {
        const string owner = "zeroday.tests.robot.navigation.notifications";
        PatchPlan production = new NpcRobotAiModule().CreatePatchPlan();
        var notifications = new PatchPlan();
        foreach (PatchPlan.PatchTarget entry in production.Capture())
        {
            if (
                entry.Postfix?.method.DeclaringType == typeof(RobotObstaclePatches)
                || entry.Prefix?.method.DeclaringType == typeof(RobotDirtPatches)
                || entry.Postfix?.method.DeclaringType == typeof(RobotDirtPatches)
            )
            {
                notifications.Patch(entry.Original, prefix: entry.Prefix, postfix: entry.Postfix);
            }
        }

        PatchStartupEntry[] snapshot;
        using (PatchLease lease = PatchInstaller.Install(owner, notifications, static _ => { }))
        {
            snapshot = lease.Snapshot.ToArray();
        }

        Assert.Equal(22, snapshot.Length);
        Assert.All(snapshot, entry => Assert.True(entry.Effective));
        Assert.All(
            snapshot,
            entry =>
                Assert.False(
                    Harmony
                        .GetPatchInfo(entry.Original)
                        ?.Owners.Contains(owner, StringComparer.Ordinal) == true
                )
        );
    }
}
