using System;
using DojinshiShop.ZeroDay.Domain.FloorPlan;
using Xunit;
using Bounds = (float X0, float Y0, float X1, float Y1);

namespace DojinshiShop.ZeroDay.Tests.FloorPlan;

public sealed class SafeAreaNormalizerTests
{
    private static readonly Bounds Landing = (5.35f, 5.60f, 6.40f, 6.92f);
    private static readonly Bounds Middle = (0.20f, 5.60f, 5.30f, 9.40f);
    private static readonly Bounds Front = (0.20f, 0.20f, 6.40f, 5.60f);
    private static readonly Bounds LandingKeepOut = (5.20f, 5.50f, 6.40f, 7.00f);
    private static readonly (float X, float Y) LandingAccess = (5.90f, 6.25f);

    private static readonly Bounds FrontDoor = (1.30f, 0.20f, 3.20f, 1.60f);
    private static readonly Bounds StreetDoor = (1.40f, -2.00f, 3.10f, -0.04f);
    private static readonly Bounds ShopFront = (0.20f, 0.20f, 6.40f, 0.90f);
    private static readonly (float X, float Y) FrontAccess = (2.30f, 0.75f);
    private static readonly (float X, float Y) StreetAccess = (2.30f, -1.00f);

    [Fact]
    public void LandingClosesTheSeamWithoutMovingItsOtherEdges()
    {
        Bounds expected = (5.30f, Landing.Y0, Landing.X1, Landing.Y1);

        var result = SafeAreaNormalizer.NormalizeLanding(
            Landing,
            Middle,
            Front,
            LandingKeepOut,
            LandingAccess
        );

        Assert.True(result.HasValue);
        Assert.Equal(expected, result.Value.Area);
        Assert.Equal(Middle.X1, result.Value.Area.X0);
        Assert.Equal(Front.Y1, result.Value.Area.Y0);
    }

    [Fact]
    public void LandingKeepOutClearsTheAdjoiningFloorAndStopsAtTheRamp()
    {
        const float rampStart = 6.90f;

        var result = SafeAreaNormalizer.NormalizeLanding(
            Landing,
            Middle,
            Front,
            LandingKeepOut,
            LandingAccess
        );

        Assert.True(result.HasValue);
        Bounds clear = result.Value.KeepOut;
        Assert.Equal((Middle.X1, Front.Y1, Landing.X1, rampStart), clear);
        Assert.Equal(0.60f, LandingAccess.X - clear.X0, precision: 2);
        Assert.Equal(0.65f, LandingAccess.Y - clear.Y0, precision: 2);
        Assert.Equal(0.50f, clear.X1 - LandingAccess.X, precision: 2);
        Assert.Equal(0.65f, clear.Y1 - LandingAccess.Y, precision: 2);
        AssertSubset(clear, LandingKeepOut);
    }

    [Fact]
    public void EntranceDoorsShareSymmetricBoundsAndKeepBothAccessPointsInside()
    {
        const float x0 = 1.50f;
        const float x1 = 3.10f;

        var result = SafeAreaNormalizer.NormalizeDoorways(
            FrontDoor,
            StreetDoor,
            FrontAccess,
            StreetAccess
        );

        Assert.True(result.HasValue);
        (Bounds front, Bounds street) = result.Value;
        Assert.Equal((x0, 0.20f, x1, 1.40f), front);
        Assert.Equal((x0, -2.00f, x1, -0.04f), street);
        Assert.Equal(FrontAccess.X, (front.X0 + front.X1) / 2, precision: 2);
        Assert.Equal(StreetAccess.X, (street.X0 + street.X1) / 2, precision: 2);
        Assert.InRange(FrontAccess.Y, MathF.BitIncrement(front.Y0), MathF.BitDecrement(front.Y1));
        Assert.InRange(
            StreetAccess.Y,
            MathF.BitIncrement(street.Y0),
            MathF.BitDecrement(street.Y1)
        );
        Assert.Equal(0.65f, front.Y1 - FrontAccess.Y, precision: 2);
        AssertSubset(front, FrontDoor);
        AssertSubset(street, StreetDoor);
    }

    [Fact]
    public void ShopFrontKeepOutRetainsTheGlassSpanAndTrimsInwardDepth()
    {
        Bounds expected = (ShopFront.X0, ShopFront.Y0, ShopFront.X1, 0.50f);

        Bounds result = SafeAreaNormalizer.NormalizeShopFront(ShopFront);

        Assert.Equal(expected, result);
        AssertSubset(result, ShopFront);
    }

    [Fact]
    public void AlreadyNormalizedBoundsSurviveAnotherPass()
    {
        var landing = SafeAreaNormalizer.NormalizeLanding(
            Landing,
            Middle,
            Front,
            LandingKeepOut,
            LandingAccess
        );
        var doorways = SafeAreaNormalizer.NormalizeDoorways(
            FrontDoor,
            StreetDoor,
            FrontAccess,
            StreetAccess
        );
        Bounds shopFront = SafeAreaNormalizer.NormalizeShopFront(ShopFront);
        Assert.True(landing.HasValue);
        Assert.True(doorways.HasValue);

        var reapplied = (
            Landing: SafeAreaNormalizer.NormalizeLanding(
                landing.Value.Area,
                Middle,
                Front,
                landing.Value.KeepOut,
                LandingAccess
            ),
            Doorways: SafeAreaNormalizer.NormalizeDoorways(
                doorways.Value.Front,
                doorways.Value.Street,
                FrontAccess,
                StreetAccess
            ),
            ShopFront: SafeAreaNormalizer.NormalizeShopFront(shopFront)
        );

        Assert.Equal((landing, doorways, shopFront), reapplied);
    }

    [Theory]
    [InlineData(5.40f, 5.50f)]
    [InlineData(5.20f, 5.70f)]
    public void CustomLandingKeepOutIsPreservedWhenTheCorrectionWouldExpandIt(float x0, float y0)
    {
        Bounds narrower = (x0, y0, LandingKeepOut.X1, LandingKeepOut.Y1);

        var result = SafeAreaNormalizer.NormalizeLanding(
            Landing,
            Middle,
            Front,
            narrower,
            LandingAccess
        );

        Assert.Null(result);
    }

    [Fact]
    public void CustomLandingBoundsArePreservedWhenTheyDifferFromTheKnownLanding()
    {
        Bounds customLanding = (Landing.X0, Landing.Y0, Landing.X1, 6.95f);

        var result = SafeAreaNormalizer.NormalizeLanding(
            customLanding,
            Middle,
            Front,
            LandingKeepOut,
            LandingAccess
        );

        Assert.Null(result);
    }

    [Fact]
    public void CustomLandingIsPreservedWhenTheFrontNoLongerMeetsTheNewEdge()
    {
        Bounds shorterFront = (Front.X0, Front.Y0, Front.X1, 5.55f);

        var result = SafeAreaNormalizer.NormalizeLanding(
            Landing,
            Middle,
            shorterFront,
            LandingKeepOut,
            LandingAccess
        );

        Assert.Null(result);
    }

    [Fact]
    public void CustomLandingIsPreservedWhenTheMiddleNoLongerMeetsTheNewEdge()
    {
        Bounds narrower = (Middle.X0, Middle.Y0, 5.20f, Middle.Y1);

        var result = SafeAreaNormalizer.NormalizeLanding(
            Landing,
            narrower,
            Front,
            LandingKeepOut,
            LandingAccess
        );

        Assert.Null(result);
    }

    [Theory]
    [InlineData(5.30f, 6.25f)]
    [InlineData(6.40f, 6.25f)]
    [InlineData(5.90f, 5.60f)]
    [InlineData(5.90f, 6.90f)]
    [InlineData(5.90f, 6.95f)]
    public void LandingIsPreservedWhenAccessWouldLandOnOrOutsideTheEdge(float x, float y)
    {
        var access = (x, y);

        var result = SafeAreaNormalizer.NormalizeLanding(
            Landing,
            Middle,
            Front,
            LandingKeepOut,
            access
        );

        Assert.Null(result);
    }

    [Fact]
    public void BothDoorwaysArePreservedWhenOnlyOneCanBeAlignedWithoutExpansion()
    {
        Bounds narrower = (StreetDoor.X0, StreetDoor.Y0, 3.00f, StreetDoor.Y1);

        var result = SafeAreaNormalizer.NormalizeDoorways(
            FrontDoor,
            narrower,
            FrontAccess,
            StreetAccess
        );

        Assert.Null(result);
    }

    [Theory]
    [InlineData(1.55f, 0.20f, 3.20f, 1.60f)]
    [InlineData(1.30f, 0.30f, 3.20f, 1.60f)]
    [InlineData(1.30f, 0.20f, 3.05f, 1.60f)]
    [InlineData(1.30f, 0.20f, 3.20f, 1.35f)]
    public void BothDoorwaysArePreservedWhenTheFrontKeepOutWouldExpand(
        float x0,
        float y0,
        float x1,
        float y1
    )
    {
        Bounds narrower = (x0, y0, x1, y1);

        var result = SafeAreaNormalizer.NormalizeDoorways(
            narrower,
            StreetDoor,
            FrontAccess,
            StreetAccess
        );

        Assert.Null(result);
    }

    [Theory]
    [InlineData(2.20f, 0.75f)]
    [InlineData(2.30f, 0.20f)]
    [InlineData(2.30f, 1.50f)]
    public void BothDoorwaysArePreservedWhenFrontAccessCannotBeCenteredInside(float x, float y)
    {
        var access = (x, y);

        var result = SafeAreaNormalizer.NormalizeDoorways(
            FrontDoor,
            StreetDoor,
            access,
            StreetAccess
        );

        Assert.Null(result);
    }

    [Theory]
    [InlineData(2.20f, -1.00f)]
    [InlineData(2.30f, -0.04f)]
    public void BothDoorwaysArePreservedWhenStreetAccessCannotBeCenteredInside(float x, float y)
    {
        var access = (x, y);

        var result = SafeAreaNormalizer.NormalizeDoorways(
            FrontDoor,
            StreetDoor,
            FrontAccess,
            access
        );

        Assert.Null(result);
    }

    [Theory]
    [InlineData(0.20f, 0.40f)]
    [InlineData(0.30f, 0.90f)]
    public void CustomGlassKeepOutIsPreservedWhenTheCorrectionWouldExpandIt(float y0, float y1)
    {
        Bounds shallower = (ShopFront.X0, y0, ShopFront.X1, y1);

        Bounds result = SafeAreaNormalizer.NormalizeShopFront(shallower);

        Assert.Equal(shallower, result);
    }

    private static void AssertSubset(Bounds inner, Bounds outer)
    {
        Assert.True(
            inner.X0 >= outer.X0
                && inner.Y0 >= outer.Y0
                && inner.X1 <= outer.X1
                && inner.Y1 <= outer.Y1
        );
        Assert.NotEqual(outer, inner);
    }
}
