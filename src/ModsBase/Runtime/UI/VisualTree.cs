using System;
using UnityEngine.UIElements;

namespace DojinshiShop.ModsBase.Runtime.UI;

internal static class VisualTree
{
    internal static void Visit(VisualElement? element, Action<VisualElement> visit)
    {
        if (element == null)
        {
            return;
        }

        visit(element);
        int childCount = element.hierarchy.childCount;
        for (int i = 0; i < childCount; i++)
        {
            Visit(element.hierarchy[i], visit);
        }
    }
}
