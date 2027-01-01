using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.ProtonPerf;
using HarmonyLib;
using Hshop.UI;
using Hshop.UI.ViewModels;
using UnityEngine.UIElements;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

internal static class SyntheticScreenJourney
{
    private sealed class ForeignScreen(HsUIRoot ui) : HsScreen(ui, (UiScreen)4771, "foreign")
    {
        internal int HideCount { get; private set; }

        public override void Build() { }

        public override void OnHidden() => HideCount++;
    }

    internal static (
        int Id,
        HsScreen Expected,
        HsScreen Actual,
        int HideCount,
        bool Reopened,
        int Subscribers
    ) Run()
    {
        HsUIRoot ui = FakeUnityObject.CreateLive<HsUIRoot>();
        FakeUnityObject.SetField(ui, "screens", new Dictionary<UiScreen, HsScreen>());
        ConstructorInfo constructor = AccessTools.DeclaredConstructor(
            typeof(HsScreen),
            [typeof(HsUIRoot), typeof(UiScreen), typeof(string)]
        );
        using var native = new ExactPatchScope("tests.customitems.synthetic.screen");
        native.Patch(
            constructor,
            transpiler: new HarmonyMethod(
                typeof(SyntheticScreenJourney),
                nameof(DetachConstructorLayout)
            )
            {
                priority = Priority.Last,
            }
        );
        using PatchLease? lifecycle = IntersectionJourney.InstallLocal(
            new ProtonPerfModule(),
            constructor
        );
        try
        {
            return RunScreen(ui);
        }
        finally
        {
            UiLifecyclePatches.ReleaseRoot(ui);
        }
    }

    private static (int, HsScreen, HsScreen, int, bool, int) RunScreen(HsUIRoot ui)
    {
        var screen = new ForeignScreen(ui);
        // The locked build's provider registers extra screens through the root's screen map.
        ui.screens.Add(screen.Id, screen);
        Assert.Same(screen, ui.GetScreen(screen.Id));
        Assert.Equal(1, Subscribers(ui));

        MethodInfo hide = AccessTools.DeclaredMethod(typeof(HsScreen), nameof(HsScreen.HideNow));
        MethodInfo open = AccessTools.DeclaredMethod(typeof(HsScreen), nameof(HsScreen.Open));
        using var hideCompilation = new ManagedPatchCompilation(hide);
        using var openCompilation = new ManagedPatchCompilation(open);
        using var uiSeams = new ExactPatchScope("tests.customitems.synthetic.display");
        uiSeams.Patch(
            hide,
            transpiler: new HarmonyMethod(typeof(SyntheticScreenJourney), nameof(StubDisplay))
        );
        uiSeams.Patch(
            open,
            transpiler: new HarmonyMethod(
                typeof(SyntheticScreenJourney),
                nameof(StubOpenPresentation)
            )
        );
        using var visibility = VisibilityPatchFixture.Install(hide);

        openCompilation.GetWrapper<Action<HsScreen>>()(screen);
        hideCompilation.GetWrapper<Action<HsScreen>>()(screen);
        UiLifecyclePatches.ReleaseRoot(ui);
        int subscribersAfterTeardown = Subscribers(ui);
        openCompilation.GetWrapper<Action<HsScreen>>()(screen);

        return (
            (int)screen.Id,
            screen,
            ui.GetScreen(screen.Id),
            screen.HideCount,
            screen.IsOpen,
            subscribersAfterTeardown
        );
    }

    private static int Subscribers(HsUIRoot root) =>
        (AccessTools.DeclaredField(typeof(HsUIRoot), "ScreenChanged").GetValue(root) as Delegate)
            ?.GetInvocationList()
            .Length ?? 0;

    private static IEnumerable<CodeInstruction> DetachConstructorLayout(
        IEnumerable<CodeInstruction> incoming
    )
    {
        List<CodeInstruction> body = incoming.ToList();
        FieldInfo identity = AccessTools.DeclaredField(typeof(HsScreen), nameof(HsScreen.Id));
        int assigned = body.FindIndex(code => code.StoresField(identity));
        MethodInfo track = AccessTools.DeclaredMethod(
            typeof(UiLifecyclePatches),
            nameof(UiLifecyclePatches.SubscribeScreenChanged)
        );
        int subscribe = body.FindIndex(code => code.Calls(track));
        bool local = subscribe >= 0;
        if (!local)
        {
            subscribe = body.FindIndex(code =>
                code.Calls(AccessTools.DeclaredMethod(typeof(HsUIRoot), "add_ScreenChanged"))
            );
        }

        int length = local ? 6 : 5;
        Assert.True(assigned > 0 && subscribe > assigned);
        return
        [
            .. body.Take(assigned + 1),
            new(OpCodes.Ldarg_0),
            PatchInstructions.Call(AssignRoot),
            .. body.Skip(subscribe + 1 - length)
                .Take(length)
                .Select(code => new CodeInstruction(code.opcode, code.operand)),
            new(OpCodes.Ret),
        ];
    }

    private static void AssignRoot(HsScreen screen) =>
        AccessTools
            .DeclaredField(typeof(HsScreen), "<Root>k__BackingField")
            .SetValue(screen, VisualElementFixture.CreateDetachedVisualElement());

    private static IEnumerable<CodeInstruction> StubOpenPresentation(
        IEnumerable<CodeInstruction> incoming
    )
    {
        List<CodeInstruction> body = incoming.ToList();
        MethodInfo isOpen = AccessTools.DeclaredPropertySetter(
            typeof(HsScreen),
            nameof(HsScreen.IsOpen)
        );
        int index = body.FindIndex(code => code.Calls(isOpen));
        Assert.True(index >= 2);
        return body.Take(index + 1).Append(new CodeInstruction(OpCodes.Ret));
    }

    private static IEnumerable<CodeInstruction> StubDisplay(IEnumerable<CodeInstruction> incoming)
    {
        MethodInfo style = AccessTools.DeclaredPropertyGetter(
            typeof(VisualElement),
            nameof(VisualElement.style)
        );
        MethodInfo display = AccessTools.PropertySetter(typeof(IStyle), nameof(IStyle.display));
        foreach (CodeInstruction code in incoming)
        {
            if (code.Calls(style))
            {
                yield return new CodeInstruction(OpCodes.Pop);
                yield return new CodeInstruction(OpCodes.Ldnull);
            }
            else if (code.Calls(display))
            {
                yield return new CodeInstruction(OpCodes.Pop);
                yield return new CodeInstruction(OpCodes.Pop);
            }
            else
            {
                yield return code;
            }
        }
    }
}
