using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection.Emit;
using BepInEx.Configuration;
using DojinshiShop.ModsBase.Runtime.Hosting;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using DojinshiShop.ModsBase.TestKit.Fixtures;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ZeroDay.Contexts.FloorPlan;
using HarmonyLib;
using Hshop.Game.Depth;
using UnityEngine;
using Xunit;
using GameFloorPlan = Hshop.Game.Depth.FloorPlan;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class FloorPlanIntegrationTests
{
    private static FloorPlanData? s_deserialized;

    [Fact]
    public void InstalledDefaultsNormalizesLandingDoorwaysAndShopFront()
    {
        using PatchLease floor = InstallFloorPlan();

        FloorPlanData data = GameFloorPlan.Defaults();

        AssertNormalized(data);
    }

    [Fact]
    public void InstalledParseNormalizesDeserializedFloorData()
    {
        FloorPlanData incoming = GameFloorPlan.Defaults();
        using var deserializer = StubDeserialization(incoming);
        using PatchLease floor = InstallFloorPlan();

        GameFloorPlan plan = GameFloorPlan.Parse("fixture floor plan");

        Assert.Same(incoming, plan.data);
        AssertNormalized(plan.data);
    }

    [Fact]
    public void InstalledParseLeavesAlreadyNormalizedAreasAndKeepOutsIdentical()
    {
        FloorPlanData incoming = GameFloorPlan.Defaults();
        using var deserializer = StubDeserialization(incoming);
        using PatchLease floor = InstallFloorPlan();
        GameFloorPlan first = GameFloorPlan.Parse("fixture floor plan");
        var areas = first
            .data.areas.Select(static a => (a.x0, a.y0, a.x1, a.y1, a.place))
            .ToArray();
        var keepOuts = first
            .data.keepOuts.Select(static k => (k.x0, k.y0, k.x1, k.y1, k.door, k.walls))
            .ToArray();

        GameFloorPlan second = GameFloorPlan.Parse("fixture floor plan");

        Assert.Equal(
            areas,
            second.data.areas.Select(static a => (a.x0, a.y0, a.x1, a.y1, a.place))
        );
        Assert.Equal(
            keepOuts,
            second.data.keepOuts.Select(static k => (k.x0, k.y0, k.x1, k.y1, k.door, k.walls))
        );
    }

    private static PatchLease InstallFloorPlan()
    {
        using var temp = new TemporaryDirectory();
        var module = new FloorPlanModule();
        var config = new ConfigFile(Path.Combine(temp.Path, "floor-plan.cfg"), saveOnInit: false)
        {
            SaveOnConfigSet = false,
        };
        module.Bind(new BepInExModConfig(config));
        return PatchInstaller.Install(
            PatchInstaller.GetOwner(ZeroDayPlugin.Guid, module.Id),
            module.CreatePatchPlan(),
            module.Activate
        );
    }

    [SuppressMessage(
        "Reliability",
        "CA2000",
        Justification = "The returned teardown scope owns the exact fixture patch and its state."
    )]
    private static TeardownScope StubDeserialization(FloorPlanData data)
    {
        s_deserialized = data;
        var scope = new TeardownScope();
        scope.Register(static () => s_deserialized = null);
        try
        {
            var patch = new ExactPatchScope("tests.floorplan.json");
            scope.Register(patch.Dispose);
            patch.Patch(
                AccessTools.DeclaredMethod(typeof(GameFloorPlan), nameof(GameFloorPlan.Parse)),
                transpiler: new HarmonyMethod(
                    typeof(FloorPlanIntegrationTests),
                    nameof(ReplaceJson)
                )
            );
            return scope;
        }
        catch
        {
            scope.Dispose();
            throw;
        }
    }

    private static IEnumerable<CodeInstruction> ReplaceJson(
        IEnumerable<CodeInstruction> instructions
    )
    {
        Func<string, FloorPlanData> original = JsonUtility.FromJson<FloorPlanData>;
        return instructions.Select(instruction =>
            instruction.Calls(original.Method)
                ? new CodeInstruction(instruction)
                {
                    opcode = OpCodes.Call,
                    operand = AccessTools.DeclaredMethod(
                        typeof(FloorPlanIntegrationTests),
                        nameof(Deserialize)
                    ),
                }
                : instruction
        );
    }

    private static FloorPlanData Deserialize(string content) =>
        string.Equals(content, "fixture floor plan", StringComparison.Ordinal)
        && s_deserialized is { } data
            ? data
            : throw new InvalidOperationException("Unexpected floor plan fixture input.");

    private static void AssertNormalized(FloorPlanData data)
    {
        PlanArea landing = Assert.Single(
            data.areas,
            static a => a is { name: "2F landing", level: "2F", place: false }
        );
        Assert.Equal(5.30f, landing.x0, precision: 3);
        Assert.Equal(5.60f, landing.y0, precision: 3);
        Assert.Equal(6.40f, landing.x1, precision: 3);
        Assert.Equal(6.92f, landing.y1, precision: 3);
        Assert.Equal(2, landing.minStage);

        PlanKeepOut landingKeepOut = Assert.Single(
            data.keepOuts,
            static k => k is { name: "2F landing", level: "2F" }
        );
        Assert.True(landingKeepOut.door);
        Assert.False(landingKeepOut.walls);
        Assert.Equal(1, landingKeepOut.minStage);
        Assert.Equal(5.30f, landingKeepOut.x0, precision: 3);
        Assert.Equal(5.60f, landingKeepOut.y0, precision: 3);
        Assert.Equal(6.40f, landingKeepOut.x1, precision: 3);
        Assert.Equal(6.90f, landingKeepOut.y1, precision: 3);

        PlanKeepOut frontDoor = Assert.Single(
            data.keepOuts,
            static k => k is { name: "front door", level: "1F" }
        );
        Assert.True(frontDoor.door);
        Assert.Equal(1.50f, frontDoor.x0, precision: 3);
        Assert.Equal(3.10f, frontDoor.x1, precision: 3);

        PlanKeepOut streetDoor = Assert.Single(
            data.keepOuts,
            static k => k is { name: "street door", level: "1F" }
        );
        Assert.True(streetDoor.door);
        Assert.Equal(1.50f, streetDoor.x0, precision: 3);
        Assert.Equal(3.10f, streetDoor.x1, precision: 3);

        PlanKeepOut shopFront = Assert.Single(
            data.keepOuts,
            static k => k is { name: "shop front", level: "1F" }
        );
        Assert.True(shopFront.walls);
        Assert.False(shopFront.door);
        Assert.Equal(0.50f, shopFront.y1, precision: 3);

        PlanPoint landingAccess = Assert.Single(
            data.access,
            static p => p is { name: "landing", level: "2F", entrance: true }
        );
        Assert.Equal(5.90f, landingAccess.x, precision: 3);
        Assert.Equal(6.25f, landingAccess.y, precision: 3);
        Assert.True(landingKeepOut.Rect.Contains(landingAccess.x, landingAccess.y));

        PlanPoint frontAccess = Assert.Single(
            data.access,
            static p => p is { name: "front door", level: "1F", entrance: true }
        );
        Assert.True(frontDoor.Rect.Contains(frontAccess.x, frontAccess.y));

        PlanPoint streetAccess = Assert.Single(
            data.access,
            static p => p is { name: "street", level: "1F", entrance: true }
        );
        Assert.True(streetDoor.Rect.Contains(streetAccess.x, streetAccess.y));
    }
}
