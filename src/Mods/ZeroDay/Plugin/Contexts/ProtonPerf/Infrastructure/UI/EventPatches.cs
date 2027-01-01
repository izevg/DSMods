using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.Runtime.Patching;
using HarmonyLib;
using Hshop.Tcg;
using Hshop.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace DojinshiShop.ZeroDay.Contexts.ProtonPerf;

internal static class EventPatches
{
    private static AccessTools.FieldRef<object, VisualElement?>? s_watched;

    internal static void BeforeBinderShow()
    {
        TcgBinder binder = TcgBinder.inst;
        if (binder != null && binder.game != null)
        {
            binder.game.Changed -= binder.Rebuild;
        }
    }

    internal static void BeforeUiTeardown(HsUIRoot __instance)
    {
        UiLifecyclePatches.ReleaseRoot(__instance);

        if (__instance.Wipe is EyeWipe wipe)
        {
            Application.focusChanged -= wipe.OnFocus;
        }

        if (__instance.Hud is HudView hud && hud.bound is { } model)
        {
            model.ToastRaised -= hud.OnToast;
            hud.bound = null;
        }
    }

    internal static IEnumerable<CodeInstruction> FitScreen(
        IEnumerable<CodeInstruction> instructions
    ) =>
        PatchInstructions.Rewrite(
            instructions,
            ProtonPerfModule.Admission,
            nameof(EventPatches) + "." + nameof(FitScreen),
            RewriteFitScreen
        );

    private static List<CodeInstruction> RewriteFitScreen(List<CodeInstruction> code)
    {
        int attach = PatchInstructions.RequireSingle(
            code,
            static instruction =>
                instruction.opcode == OpCodes.Ldftn
                && instruction.operand is MethodInfo method
                && method.Name.StartsWith("<FitScreen>b__", StringComparison.Ordinal),
            "HsUiScale.FitScreen attach callback"
        );
        MethodInfo callback = (MethodInfo)code[attach].operand;
        Type closure = callback.DeclaringType!;
        MethodInfo geometry =
            AccessTools
                .GetDeclaredMethods(closure)
                .Find(static method =>
                    method.Name.StartsWith("<FitScreen>g__OnGeom|", StringComparison.Ordinal)
                )
            ?? throw new MissingMethodException(closure.Name, "FitScreen.OnGeom");
        s_watched = AccessTools.FieldRefAccess<VisualElement?>(closure, "watched");
        int exit = PatchInstructions.RequireSingle(
            code,
            static instruction => instruction.opcode == OpCodes.Ret,
            "HsUiScale.FitScreen return"
        );
        CodeInstruction target = code[attach - 1];
        PatchInstructions.Require(target.LoadsLocal(), "FitScreen closure local");
        PatchInstructions.InsertBefore(
            code,
            exit,
            new CodeInstruction(OpCodes.Ldarg_0),
            new CodeInstruction(target.opcode, target.operand),
            new CodeInstruction(OpCodes.Ldftn, geometry),
            new CodeInstruction(
                OpCodes.Newobj,
                AccessTools.DeclaredConstructor(
                    typeof(EventCallback<GeometryChangedEvent>),
                    [typeof(object), typeof(IntPtr)]
                )
            ),
            PatchInstructions.Call(RegisterDetach)
        );
        return code;
    }

    private static void RegisterDetach(
        VisualElement root,
        EventCallback<GeometryChangedEvent> geometry
    )
    {
        root.RegisterCallback<DetachFromPanelEvent>(evt =>
        {
            if (ReferenceEquals(evt.target, root))
            {
                ref VisualElement? watched = ref s_watched!(geometry.Target);
                watched?.UnregisterCallback(geometry);
                watched = null;
            }
        });
    }
}
