using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DojinshiShop.ModsBase.Runtime.Verification.World;
using Hshop;
using Hshop.Game;
using Hshop.Game.Cleaning;
using Hshop.Game.Depth;
using Hshop.Tcg;
using UnityEngine;
using GameFloorPlan = Hshop.Game.Depth.FloorPlan;

namespace DojinshiShop.ZeroDay.Verification;

internal static class FloorPlanChecks
{
    internal static void VerifyFloorPlanNormalization(DepthGame depth)
    {
        FloorPlanData defaults = GameFloorPlan.Defaults();
        AssertFloorPlanData(defaults, "Defaults()");

        string json = JsonUtility.ToJson(defaults);
        GameFloorPlan parsed = GameFloorPlan.Parse(json);
        AssertFloorPlanData(parsed.data, "Parse(json)");

        GameFloorPlan reparsed = GameFloorPlan.Parse(JsonUtility.ToJson(parsed.data));
        AssertFloorPlanData(reparsed.data, "Parse(second pass)");

        VerificationAssert.That(
            depth.plan != null && depth.plan.data != null,
            "Live depth.plan missing."
        );
        AssertFloorPlanData(depth.plan!.data!, "live depth.plan");
    }

    private static void AssertFloorPlanData(FloorPlanData data, string label)
    {
        PlanArea? landing = data.areas.Find(static a =>
            a is { name: "2F landing", level: "2F", place: false }
        );
        VerificationAssert.That(landing != null, $"{label}: missing 2F landing area.");
        VerificationAssert.That(
            Mathf.Abs(landing!.x0 - 5.30f) < 0.002f && landing.minStage == 2,
            $"{label}: 2F landing area mismatch x0={landing.x0:F3}, minStage={landing.minStage}."
        );

        PlanKeepOut? keepOut = data.keepOuts.Find(static k =>
            k is { name: "2F landing", level: "2F" }
        );
        VerificationAssert.That(keepOut != null, $"{label}: missing 2F landing keep-out.");
        VerificationAssert.That(
            keepOut!.door
                && !keepOut.walls
                && keepOut.minStage == 1
                && Mathf.Abs(keepOut.x0 - 5.30f) < 0.002f
                && Mathf.Abs(keepOut.y0 - 5.60f) < 0.002f
                && Mathf.Abs(keepOut.x1 - 6.40f) < 0.002f
                && Mathf.Abs(keepOut.y1 - 6.90f) < 0.002f,
            $"{label}: 2F landing keep-out mismatch ({keepOut.x0:F2},{keepOut.y0:F2},{keepOut.x1:F2},{keepOut.y1:F2})."
        );

        AssertDoorAndGlassKeepOuts(data, keepOut, label);
    }

    private static void AssertDoorAndGlassKeepOuts(
        FloorPlanData data,
        PlanKeepOut landingKeepOut,
        string label
    )
    {
        PlanKeepOut? front = data.keepOuts.Find(static k =>
            k is { name: "front door", level: "1F" }
        );
        PlanKeepOut? street = data.keepOuts.Find(static k =>
            k is { name: "street door", level: "1F" }
        );
        PlanKeepOut? glass = data.keepOuts.Find(static k =>
            k is { name: "shop front", level: "1F" }
        );
        VerificationAssert.That(
            front != null
                && front.door
                && Mathf.Abs(front.x0 - 1.50f) < 0.002f
                && Mathf.Abs(front.x1 - 3.10f) < 0.002f,
            $"{label}: front door keep-out mismatch."
        );
        VerificationAssert.That(
            street != null
                && street.door
                && Mathf.Abs(street.x0 - 1.50f) < 0.002f
                && Mathf.Abs(street.x1 - 3.10f) < 0.002f,
            $"{label}: street door keep-out mismatch."
        );
        VerificationAssert.That(
            glass != null && Mathf.Abs(glass.y1 - 0.50f) < 0.002f,
            $"{label}: shop front glass keep-out mismatch."
        );

        PlanPoint? access = data.access.Find(static p =>
            p is { name: "landing", level: "2F", entrance: true }
        );
        VerificationAssert.That(
            access != null && landingKeepOut.Rect.Contains(access.x, access.y),
            $"{label}: landing access point missing or outside keep-out."
        );
    }
}
