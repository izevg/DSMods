using System;
using System.Collections;
using System.Collections.Generic;
using DojinshiShop.ModsBase.Runtime.Verification;
using Xunit;

namespace DojinshiShop.ModsBase.IntegrationTests.Verification;

public sealed class VerificationRegistryTests
{
    [Fact]
    public void ASecondSuiteRegistersThroughTheSamePathAndSealsInProfileOrder()
    {
        var registry = new VerificationRegistry();
        var first = new TestSuite("example.first", "FirstCheck");
        var second = new TestSuite("example.second", "SecondCheck");
        registry.Register(second);
        registry.Register(first);

        var sealedEntries = registry.Seal([Pin(first, "FirstCheck"), Pin(second, "SecondCheck")]);

        Assert.Collection(
            sealedEntries,
            entry => Assert.Same(first, entry.Suite),
            entry => Assert.Same(second, entry.Suite)
        );
        Assert.Throws<InvalidOperationException>(() =>
            registry.Register(new TestSuite("example.late", "LateCheck"))
        );
        Assert.Throws<InvalidOperationException>(() => registry.Seal([]));
    }

    [Fact]
    public void DuplicateSuiteGuidIsRejectedBeforeSealing()
    {
        var registry = new VerificationRegistry();
        registry.Register(new TestSuite("example.first", "One"));

        Assert.Throws<InvalidOperationException>(() =>
            registry.Register(new TestSuite("EXAMPLE.FIRST", "Two"))
        );
    }

    [Fact]
    public void DuplicateCheckIdsAreRejectedBeforeSealing()
    {
        var registry = new VerificationRegistry();
        var suite = new TestSuite("example.first", "One", "One");

        Assert.Throws<InvalidOperationException>(() => registry.Register(suite));
    }

    private static ProbeProfile.Suite Pin(TestSuite suite, string checkId) =>
        new() { modGuid = suite.ModGuid, checkIds = [checkId] };

    private sealed class TestSuite : IModVerificationSuite
    {
        internal TestSuite(string modGuid, params string[] checkIds)
        {
            ModGuid = modGuid;
            Checks = Array.ConvertAll(checkIds, id => new VerificationCheck(id, Run));
        }

        public string ModGuid { get; }
        public IReadOnlyList<VerificationCheck> Checks { get; }

        public VerificationCatalog CaptureCatalog() => new([], [], 0, 0, "", 0);

        private static IEnumerator Run()
        {
            yield break;
        }
    }
}
