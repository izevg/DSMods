using System;
using System.Collections.Generic;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.ProtonPerf;
using Hshop.Game.Depth;
using Hshop.UI;
using Hshop.UI.ViewModels.Depth;
using UnityEngine.UIElements;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class DepthUiLifecycleTests
{
    [Fact]
    public void ReleaseRootInvalidatesOnlyMatchingDepthInstallation()
    {
        bool savedInstalled = DepthHub.Installed;
        try
        {
            DepthGame depth = FakeUnityObject.CreateLive<DepthGame>();
            HsUIRoot rootA = FakeUnityObject.CreateLive<HsUIRoot>();
            HsUIRoot rootB = FakeUnityObject.CreateLive<HsUIRoot>();

            depth.installedNav = rootA;
            using IDisposable _ = UnityRuntimeStubs.UseDepthInstance(depth);
            FakeUnityObject.SetStaticProperty(typeof(DepthHub), nameof(DepthHub.Installed), true);

            UiLifecyclePatches.ReleaseRoot(rootB);
            Assert.Same(rootA, depth.installedNav);
            Assert.True(DepthHub.Installed);

            UiLifecyclePatches.ReleaseRoot(rootA);
            Assert.Null(depth.installedNav);
            Assert.False(DepthHub.Installed);
        }
        finally
        {
            FakeUnityObject.SetStaticProperty(
                typeof(DepthHub),
                nameof(DepthHub.Installed),
                savedInstalled
            );
        }
    }

    [Fact]
    public void ReleaseZoomSubtreeRemovesOutgoingKeysAndPreservesUnrelatedEntries()
    {
        var savedKeeps = new Dictionary<VisualElement, float>(HsUiScale.keeps);
        var savedZoomed = new List<WeakReference<VisualElement>>(HsUiScale.zoomed);
        try
        {
            HsUiScale.keeps.Clear();
            HsUiScale.zoomed.Clear();

            VisualElement outgoingChild = VisualElementFixture.CreateDetachedVisualElement();
            VisualElement outgoingParent = VisualElementFixture.CreateDetachedVisualElement(
                outgoingChild
            );
            VisualElement unrelated = VisualElementFixture.CreateDetachedVisualElement();

            HsUiScale.keeps[outgoingParent] = 1f;
            HsUiScale.keeps[outgoingChild] = 1f;
            HsUiScale.keeps[unrelated] = 1.25f;
            HsUiScale.zoomed.Add(new WeakReference<VisualElement>(outgoingParent));
            HsUiScale.zoomed.Add(new WeakReference<VisualElement>(outgoingChild));
            HsUiScale.zoomed.Add(new WeakReference<VisualElement>(unrelated));

            UiLifecyclePatches.ReleaseZoomSubtree(outgoingParent);

            Assert.False(HsUiScale.keeps.ContainsKey(outgoingParent));
            Assert.False(HsUiScale.keeps.ContainsKey(outgoingChild));
            Assert.True(HsUiScale.keeps.TryGetValue(unrelated, out float keptScale));
            Assert.Equal(1.25f, keptScale);
            Assert.Single(HsUiScale.zoomed);
            Assert.True(HsUiScale.zoomed[0].TryGetTarget(out VisualElement? target));
            Assert.Same(unrelated, target);
        }
        finally
        {
            HsUiScale.keeps.Clear();
            foreach (KeyValuePair<VisualElement, float> kv in savedKeeps)
            {
                HsUiScale.keeps[kv.Key] = kv.Value;
            }

            HsUiScale.zoomed.Clear();
            HsUiScale.zoomed.AddRange(savedZoomed);
        }
    }
}
