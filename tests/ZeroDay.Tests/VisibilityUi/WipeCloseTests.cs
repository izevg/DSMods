using System;
using DojinshiShop.ZeroDay.Domain.VisibilityUi;
using Xunit;

namespace DojinshiShop.ZeroDay.Tests.VisibilityUi;

public sealed class WipeCloseTests
{
    public class Dialogue;

    public sealed class DerivedDialogue : Dialogue;

    public sealed class Gallery;

    public sealed class DayReport;

    [Theory]
    [InlineData(typeof(Dialogue), true, true)]
    [InlineData(typeof(DerivedDialogue), true, true)]
    [InlineData(typeof(Gallery), true, true)]
    [InlineData(typeof(Dialogue), false, false)]
    [InlineData(typeof(Gallery), false, false)]
    [InlineData(typeof(DayReport), true, false)]
    public void RunsCleanupOnlyForAnOpenDialogueOrGallery(
        Type screenType,
        bool isOpen,
        bool expectedCleanup
    )
    {
        object? screen = Activator.CreateInstance(screenType);

        bool cleanup = WipeClose.ShouldClose<Dialogue, Gallery>(isOpen, screen);

        Assert.Equal(expectedCleanup, cleanup);
    }
}
