using System;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine.UIElements;

namespace DojinshiShop.ModsBase.TestKit.Unity;

internal static class VisualElementFixture
{
    private static readonly ConditionalWeakTable<VisualElement, VisualElement[]> TestChildren =
        new();

    internal static void Install(HarmonyLib.Harmony harmony)
    {
        harmony.Patch(
            AccessTools.PropertyGetter(typeof(VisualElement), nameof(VisualElement.hierarchy)),
            prefix: new HarmonyMethod(
                typeof(VisualElementFixture),
                nameof(GetVisualElementHierarchy)
            )
        );
        harmony.Patch(
            AccessTools.PropertyGetter(
                typeof(VisualElement.Hierarchy),
                nameof(VisualElement.Hierarchy.childCount)
            ),
            prefix: new HarmonyMethod(typeof(VisualElementFixture), nameof(GetHierarchyChildCount))
        );
        harmony.Patch(
            AccessTools.PropertyGetter(typeof(VisualElement.Hierarchy), "Item"),
            prefix: new HarmonyMethod(typeof(VisualElementFixture), nameof(GetHierarchyChild))
        );
    }

    [SuppressMessage(
        "Usage",
        "CA1816",
        Justification = "The detached fixture is uninitialized and never acquires an engine resource."
    )]
    internal static VisualElement CreateDetachedVisualElement(params VisualElement[] children)
    {
        var element = (VisualElement)RuntimeHelpers.GetUninitializedObject(typeof(VisualElement));
        GC.SuppressFinalize(element);
        TestChildren.Add(element, children);
        return element;
    }

    private static readonly FieldInfo HierarchyOwnerField =
        typeof(VisualElement.Hierarchy).GetField(
            "m_Owner",
            BindingFlags.Instance | BindingFlags.NonPublic
        ) ?? throw new MissingFieldException(nameof(VisualElement.Hierarchy), "m_Owner");

    private static bool GetVisualElementHierarchy(
        VisualElement __instance,
        ref VisualElement.Hierarchy __result
    )
    {
        if (TestChildren.TryGetValue(__instance, out _))
        {
            object boxed = default(VisualElement.Hierarchy);
            HierarchyOwnerField.SetValue(boxed, __instance);
            __result = (VisualElement.Hierarchy)boxed;
            return false;
        }

        return true;
    }

    private static bool GetHierarchyChildCount(
        ref VisualElement.Hierarchy __instance,
        ref int __result
    )
    {
        if (
            HierarchyOwnerField.GetValue(__instance) is VisualElement owner
            && TestChildren.TryGetValue(owner, out VisualElement[]? children)
        )
        {
            __result = children.Length;
            return false;
        }

        return true;
    }

    private static bool GetHierarchyChild(
        ref VisualElement.Hierarchy __instance,
        int key,
        ref VisualElement __result
    )
    {
        if (
            HierarchyOwnerField.GetValue(__instance) is VisualElement owner
            && TestChildren.TryGetValue(owner, out VisualElement[]? children)
        )
        {
            __result = children[key];
            return false;
        }

        return true;
    }
}
