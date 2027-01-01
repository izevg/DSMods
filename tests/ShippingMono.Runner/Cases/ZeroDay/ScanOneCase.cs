using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Serialization;
using DojinshiShop.ModsBase.Runtime.Patching;
using HarmonyLib;
using Hshop.Game;
using Hshop.UI.ViewModels;
using UnityObject = UnityEngine.Object;

internal static class ScanOneCase
{
    private static Register s_register;
    private static int s_scanCalls;
    private static readonly List<LocText> Feedback = [];

    internal static void Run(string protonOwner)
    {
        MethodInfo scan = AccessTools.DeclaredMethod(
            typeof(RegisterMode),
            "ScanOne",
            [typeof(CounterItem)]
        );
        Program.Require(
            Harmony.GetPatchInfo(scan).Transpilers.Single().owner == protonOwner,
            "ScanOne has the production guard before adding test doubles"
        );
        var plan = new PatchPlan();
        plan.Patch(
            scan,
            transpiler: new HarmonyMethod(typeof(ScanOneCase), nameof(ReplaceGameCalls))
            {
                priority = Priority.Last,
                after = [protonOwner],
            }
        );
        using PatchLease lease = PatchInstaller.Install("shipping.runner.scan-one", plan, _ => { });

        var session = new CheckoutSession();
        session.Lines.Add(
            new CheckoutLine
            {
                title = "Test receipt line",
                productId = "receipt",
                scanned = true,
            }
        );
        s_register = Uninitialized<Register>();
        AccessTools
            .DeclaredField(typeof(Register), "<Session>k__BackingField")
            .SetValue(s_register, session);
        var mode = Uninitialized<RegisterMode>();
        AccessTools
            .DeclaredField(typeof(RegisterMode), "scanRun")
            .SetValue(mode, new List<CounterItem>());
        var item = Uninitialized<CounterItem>();
        var invoke =
            (Func<CounterItem, bool>)scan.CreateDelegate(typeof(Func<CounterItem, bool>), mode);

        item.line = 0;
        Program.Require(invoke(item), "ScanOne succeeds for an existing receipt line");
        Program.Require(
            Feedback.Single().En.Contains("Test receipt line"),
            "valid line reached the receipt feedback"
        );

        item.line = session.Lines.Count;
        Program.Require(!invoke(item), "ScanOne returns false for a line past the end");
        item.line = -1;
        Program.Require(!invoke(item), "ScanOne returns false for a negative line index");
        item.line = 0;
        session.Lines[0] = null;
        Program.Require(!invoke(item), "ScanOne returns false for an empty receipt line");
        Program.Require(
            s_scanCalls == 4 && Feedback.Count == 1,
            "all attempts scanned and only the valid line emitted feedback"
        );
    }

    private static T Uninitialized<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));

    private static IEnumerable<CodeInstruction> ReplaceGameCalls(
        IEnumerable<CodeInstruction> instructions
    )
    {
        // Run the shipping method and production guard with managed substitutes for the game calls.
        var calls = new Dictionary<MethodInfo, string>
        {
            [AccessTools.DeclaredMethod(typeof(UnityObject), "op_Equality")] = nameof(ObjectEquals),
            [AccessTools.DeclaredPropertyGetter(typeof(RegisterMode), "Reg")] = nameof(GetRegister),
            [
                AccessTools.DeclaredMethod(
                    typeof(Register),
                    nameof(Register.Scan),
                    [typeof(CounterItem)]
                )
            ] = nameof(Scan),
            [AccessTools.DeclaredMethod(typeof(ShopGame), nameof(ShopGame.TitleJa))] = nameof(
                Title
            ),
            [AccessTools.DeclaredMethod(typeof(RegisterMode), "Say")] = nameof(Say),
        };
        foreach (CodeInstruction instruction in instructions)
        {
            if (
                instruction.operand is MethodInfo method
                && calls.TryGetValue(method, out string stub)
            )
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = AccessTools.DeclaredMethod(typeof(ScanOneCase), stub);
            }
            yield return instruction;
        }
    }

    private static bool ObjectEquals(UnityObject left, UnityObject right) =>
        ReferenceEquals(left, right);

    private static Register GetRegister(RegisterMode _) => s_register;

    private static int Scan(Register _, CounterItem item)
    {
        s_scanCalls++;
        return 100;
    }

    private static string Title(ShopGame _, string id) => id;

    private static void Say(RegisterMode _, LocText text, bool correction, float seconds) =>
        Feedback.Add(text);
}
