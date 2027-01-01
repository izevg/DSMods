using System;
using System.Collections;
using System.Collections.Generic;
using DojinshiShop.ModsBase.Runtime.Verification;
using Xunit;

namespace DojinshiShop.ModsBase.IntegrationTests.Verification;

public sealed class EnumeratorStackTests
{
    [Fact]
    public void CancellationUnwindsChildrenBeforeTheirParents()
    {
        var events = new List<string>();
        using var frames = new EnumeratorStack();
        frames.Start(() => Trace("parent", events, Trace("child", events, null)));
        Assert.True(frames.Step(static () => { }));

        frames.Dispose();

        Assert.Equal(new[] { "child", "parent" }, events);
    }

    private static IEnumerator Trace(string label, List<string> events, IEnumerator? child)
    {
        try
        {
            yield return child;
        }
        finally
        {
            events.Add(label);
        }
    }
}
