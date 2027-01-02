using DojinshiShop.ModsBase.Runtime.Rendering.Lod;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ModsBase.IntegrationTests.Resources.Lod;

public sealed class FigureReadbackTests
{
    [Fact]
    public void CancelBeforeAnySubmitInvokesReleaseCallbackImmediately()
    {
        var layout = new FigureMeshLayout(
            vertexCount: 3,
            channels:
            [
                new(0, 0, 48, 3, false),
                new(0, 12, 48, 3, false),
                new(0, 24, 48, 4, false),
                new(0, 40, 48, 2, false),
            ],
            slots: [new(0, 3, 0, 0, 3)],
            streams: 1,
            logicalBytes: [144, 6],
            wide: false,
            bounds: new Bounds(Vector3.zero, Vector3.one),
            signature: [1, 2]
        );
        var readback = new FigureReadback(ticket: 7, layout);
        bool released = false;

        readback.Cancel(() => released = true);

        Assert.Equal(7, readback.Ticket);
        Assert.False(readback.Submitted);
        Assert.False(readback.Failed);
        Assert.True(released);
    }
}
