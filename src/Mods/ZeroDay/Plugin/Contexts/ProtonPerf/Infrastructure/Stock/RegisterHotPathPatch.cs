using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Resources.Buffers;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using Hshop.UI.ViewModels;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.ProtonPerf;

internal static class RegisterHotPathPatch
{
    private static readonly Type ParticleRenderer = Type.GetType(
        "UnityEngine.ParticleSystemRenderer, UnityEngine.ParticleSystemModule",
        throwOnError: true
    )!;
    private static readonly CheckoutLine Unavailable = new() { scanned = true };
    private static Func<RegisterMode, CounterItem, bool>? s_nextPredicate;

    internal static void Install(PatchPlan installer)
    {
        Type mode = typeof(RegisterMode);
        LateTranspiler(
            installer,
            AccessTools.DeclaredPropertyGetter(mode, nameof(RegisterMode.NextItem)),
            NextItem
        );
        LateTranspiler(
            installer,
            AccessTools.DeclaredMethod(mode, nameof(RegisterMode.Signature)),
            Signature
        );
        LateTranspiler(
            installer,
            AccessTools.DeclaredMethod(mode, nameof(RegisterMode.BoundsOf)),
            BoundsOf
        );
        LateTranspiler(
            installer,
            AccessTools.DeclaredMethod(mode, nameof(RegisterMode.GoodAt)),
            GoodAt
        );
        LateTranspiler(
            installer,
            AccessTools.DeclaredMethod(mode, nameof(RegisterMode.Pick)),
            Pick
        );
        installer.Prefix(
            AccessTools.DeclaredMethod(typeof(Register), nameof(Register.Unseen)),
            Unseen
        );
        DeclareLineGuards(installer, mode);
        LateTranspiler(
            installer,
            AccessTools.DeclaredMethod(typeof(Register), nameof(Register.DrawGoods)),
            GuardDrawGoods
        );
    }

    private static void DeclareLineGuards(PatchPlan plan, Type mode)
    {
        foreach (MethodInfo method in AccessTools.GetDeclaredMethods(mode))
        {
            if (
                method.Name.StartsWith("<get_NextItem>b__", StringComparison.Ordinal)
                || method.Name.EndsWith("ISnapSource.Targets", StringComparison.Ordinal)
                || string.Equals(
                    method.Name,
                    nameof(RegisterMode.EndPress),
                    StringComparison.Ordinal
                )
            )
            {
                LateTranspiler(plan, method, GuardScannedLines);
            }
        }

        LateTranspiler(
            plan,
            AccessTools.DeclaredMethod(mode, nameof(RegisterMode.ScanOne)),
            GuardScanDetails
        );
    }

    private static void LateTranspiler(PatchPlan installer, MethodBase target, Delegate rewrite) =>
        installer.Patch(
            target,
            transpiler: new HarmonyMethod(rewrite.Method) { priority = Priority.Last }
        );

    private static List<CodeInstruction> NextItem(IEnumerable<CodeInstruction> instructions) =>
        PatchInstructions.Rewrite(
            instructions,
            ProtonPerfModule.Admission,
            nameof(NextItem),
            RewriteNextItem
        );

    private static List<CodeInstruction> RewriteNextItem(List<CodeInstruction> body)
    {
        MethodInfo original = AccessTools.DeclaredPropertyGetter(
            typeof(RegisterMode),
            nameof(RegisterMode.NextItem)
        );
        if (!PatchInstructions.MatchesOriginal(body, original))
        {
            return body;
        }

        int where = EnumerableCall(body, nameof(Enumerable.Where));
        int order = EnumerableCall(body, nameof(Enumerable.OrderByDescending));
        int first = EnumerableCall(body, nameof(Enumerable.FirstOrDefault));
        FieldInfo items = AccessTools.DeclaredField(typeof(Register), nameof(Register.items));
        if (
            where != 6
            || !body[2].LoadsField(items)
            || order <= where
            || first != order + 1
            || body[3].opcode != OpCodes.Ldarg_0
            || body[4].opcode != OpCodes.Ldftn
            || body[4].operand is not MethodInfo predicate
            || predicate.DeclaringType != typeof(RegisterMode)
            || body[5].opcode != OpCodes.Newobj
            || body[5].operand is not ConstructorInfo ctor
            || ctor.DeclaringType != typeof(Func<CounterItem, bool>)
        )
        {
            return body;
        }

        // Keep calling the original method entry so predicate detours remain live.
        s_nextPredicate ??=
            (Func<RegisterMode, CounterItem, bool>)
                predicate.CreateDelegate(typeof(Func<RegisterMode, CounterItem, bool>));
        body[1].ReplaceWithCall(ReadRegisterItems);
        MakeNop(body[2]);
        MakeNop(body[4]);
        MakeNop(body[5]);
        MakeNop(body[where]);
        body[order].ReplaceWithCall(FindNext);
        MakeNop(body[first]);
        return body;
    }

    private static int EnumerableCall(List<CodeInstruction> body, string name) =>
        PatchInstructions.RequireSingle(
            body,
            instruction =>
                instruction.operand is MethodInfo { DeclaringType: { } owner } method
                && owner == typeof(Enumerable)
                && string.Equals(method.Name, name, StringComparison.Ordinal),
            name
        );

    private static void MakeNop(CodeInstruction instruction)
    {
        instruction.opcode = OpCodes.Nop;
        instruction.operand = null;
    }

    private static List<CounterItem>? ReadRegisterItems(RegisterMode mode)
    {
        Register register = mode.Reg;
        return register != null ? register.items : null;
    }

    private static List<CodeInstruction> ReplaceNative(
        IEnumerable<CodeInstruction> instructions,
        MethodBase target,
        Delegate callback
    )
    {
        var body = new List<CodeInstruction>(instructions);
        return PatchInstructions.MatchesOriginal(body, target)
            ? [new(OpCodes.Ldarg_0), PatchInstructions.Call(callback), new(OpCodes.Ret)]
            : body;
    }

    private static CounterItem? FindNext(
        List<CounterItem>? items,
        RegisterMode mode,
        Func<CounterItem, float> order
    )
    {
        CounterItem? best = null;
        float bestY = float.NaN;
        if (items is null)
        {
            return null;
        }

        foreach (CounterItem item in items)
        {
            if (!s_nextPredicate!(mode, item))
            {
                continue;
            }

            float y = order(item);
            // OrderByDescending ranks NaN below all numbers and preserves equal-key order.
            if (best is null || y > bestY || (float.IsNaN(bestY) && !float.IsNaN(y)))
            {
                best = item;
                bestY = y;
            }
        }

        return best;
    }

    private static List<CodeInstruction> Signature(IEnumerable<CodeInstruction> instructions)
    {
        var body = new List<CodeInstruction>(instructions);
        return PatchInstructions.MatchesOriginal(
            body,
            AccessTools.DeclaredMethod(typeof(RegisterMode), nameof(RegisterMode.Signature))
        )
            ? RewriteSignature(PatchInstructions.Copy(body))
            : body;
    }

    private static List<CodeInstruction> RewriteSignature(List<CodeInstruction> code)
    {
        Func<IEnumerable<CheckoutLine>, Func<CheckoutLine, bool>, int> count = Enumerable.Count;
        int end = PatchInstructions.RequireSingle(
            code,
            instruction => instruction.IsCall(count.Method),
            "RegisterMode.Signature count"
        );
        FieldInfo lineField = AccessTools.DeclaredField(
            typeof(CheckoutSession),
            nameof(CheckoutSession.Lines)
        );
        int lines = PatchInstructions.RequireSingle(
            code,
            instruction => instruction.LoadsField(lineField),
            "RegisterMode.Signature lines"
        );
        PatchInstructions.Require(end - lines == 10, "RegisterMode.Signature predicate cache");
        PatchInstructions.RemoveRange(code, lines + 1, end - lines);
        code.Insert(lines + 1, PatchInstructions.Call(CountScanned));
        return code;
    }

    private static int CountScanned(List<CheckoutLine> lines)
    {
        int count = 0;
        for (int index = 0; index < lines.Count; index++)
        {
            if (lines[index].scanned)
            {
                count++;
            }
        }

        return count;
    }

    private static List<CodeInstruction> BoundsOf(IEnumerable<CodeInstruction> instructions) =>
        ReplaceNative(
            instructions,
            AccessTools.DeclaredMethod(typeof(RegisterMode), nameof(RegisterMode.BoundsOf)),
            ActiveBounds
        );

    private static Bounds? ActiveBounds(GameObject go) =>
        go != null ? RendererBounds(go, includeInactive: false) : null;

    private static List<CodeInstruction> GoodAt(IEnumerable<CodeInstruction> instructions) =>
        ReplaceNative(
            instructions,
            AccessTools.DeclaredMethod(typeof(RegisterMode), nameof(RegisterMode.GoodAt)),
            GoodBounds
        );

    private static Bounds GoodBounds(CounterItem item)
    {
        GameObject go = item.gameObject;
        return RegisterMode.BoundsOf(go)
            ?? RendererBounds(go, includeInactive: true)
            ?? new Bounds(item.restPos, new Vector3(0.2f, 0.04f, 0.2f));
    }

    private static Bounds? RendererBounds(GameObject go, bool includeInactive)
    {
        List<Renderer> renderers = RendererBufferPool.RentList();
        try
        {
            go.GetComponentsInChildren(includeInactive, renderers);
            Bounds? result = null;
            foreach (Renderer renderer in renderers)
            {
                if (
                    renderer == null
                    || (!includeInactive && !renderer.enabled)
                    || ParticleRenderer.IsInstanceOfType(renderer)
                )
                {
                    continue;
                }

                Bounds bounds = renderer.bounds;
                if (result is { } combined)
                {
                    combined.Encapsulate(bounds);
                    bounds = combined;
                }

                result = bounds;
            }

            return result;
        }
        finally
        {
            RendererBufferPool.ReturnList(renderers);
        }
    }

    private static bool Unseen(CounterItem it, ref string? __result)
    {
        GameObject go = it.gameObject;
        __result = !go.activeInHierarchy ? "not active" : LodIssue(it) ?? RendererVisibility(go);
        return false;
    }

    private static string? LodIssue(CounterItem it)
    {
        if (!it.TryGetComponent<LODGroup>(out var group))
        {
            return null;
        }

        if (!group.enabled)
        {
            return "its LODGroup off";
        }

        bool any = false;
        foreach (LOD lod in group.GetLODs())
        {
            if (lod.renderers is not { } renderers)
            {
                continue;
            }

            foreach (Renderer renderer in renderers)
            {
                if (renderer == null || ParticleRenderer.IsInstanceOfType(renderer))
                {
                    continue;
                }

                if (renderer.enabled)
                {
                    return null;
                }

                any = true;
            }
        }

        return any ? "a level of detail off" : null;
    }

    private static string? RendererVisibility(GameObject go)
    {
        List<Renderer> renderers = RendererBufferPool.RentList();
        try
        {
            go.GetComponentsInChildren(false, renderers);
            foreach (Renderer renderer in renderers)
            {
                if (renderer != null && renderer.enabled)
                {
                    return null;
                }
            }

            return renderers.Count == 0 ? "nothing to draw" : "renderers off";
        }
        finally
        {
            RendererBufferPool.ReturnList(renderers);
        }
    }

    private static List<CodeInstruction> Pick(IEnumerable<CodeInstruction> instructions)
    {
        return PatchInstructions.Rewrite(
            instructions,
            ProtonPerfModule.Admission,
            nameof(Pick),
            body =>
            {
                bool native = PatchInstructions.MatchesOriginal(
                    body,
                    AccessTools.DeclaredMethod(typeof(RegisterMode), nameof(RegisterMode.Pick))
                );
                GuardScannedReads(body);
                return native ? RewritePick(body) : body;
            }
        );
    }

    private static List<CodeInstruction> GuardScannedLines(
        IEnumerable<CodeInstruction> incoming,
        MethodBase original
    ) =>
        PatchInstructions.Rewrite(
            incoming,
            ProtonPerfModule.Admission,
            original,
            GuardScannedReads
        );

    private static List<CodeInstruction> GuardScannedReads(List<CodeInstruction> body)
    {
        FieldInfo scanned = AccessTools.DeclaredField(
            typeof(CheckoutLine),
            nameof(CheckoutLine.scanned)
        );
        MethodInfo lookup = AccessTools.DeclaredPropertyGetter(typeof(List<CheckoutLine>), "Item");
        int guarded = 0;
        for (int index = 1; index + 1 < body.Count; index++)
        {
            if (!body[index].Calls(lookup))
            {
                continue;
            }

            int field = SkipStackNeutral(body, index + 1);

            if (field < body.Count && body[field].LoadsField(scanned))
            {
                body[index].ReplaceWithCall(ScannedLineOrUnavailable);
                guarded++;
            }
        }

        PatchInstructions.Require(guarded > 0, "checkout scanned line lookup");
        return body;
    }

    private static int SkipStackNeutral(List<CodeInstruction> body, int index)
    {
        while (index < body.Count)
        {
            if (body[index].opcode == OpCodes.Nop)
            {
                index++;
            }
            else if (
                index + 1 < body.Count
                && body[index].opcode == OpCodes.Dup
                && body[index + 1].opcode == OpCodes.Pop
                && !IsBranchTarget(body, body[index + 1])
            )
            {
                index += 2;
            }
            else
            {
                break;
            }
        }

        return index;
    }

    private static bool IsBranchTarget(List<CodeInstruction> body, CodeInstruction target) =>
        body.Exists(instruction => PatchInstructions.BranchesTo(instruction, target));

    private static CheckoutLine ScannedLineOrUnavailable(List<CheckoutLine> lines, int line) =>
        GetLine(lines, line) ?? Unavailable;

    private static CheckoutLine? GetLine(List<CheckoutLine>? lines, int line) =>
        lines is not null && (uint)line < (uint)lines.Count ? lines[line] : null;

    private static List<CodeInstruction> GuardScanDetails(
        IEnumerable<CodeInstruction> incoming,
        ILGenerator generator
    ) =>
        PatchInstructions.Rewrite(
            incoming,
            ProtonPerfModule.Admission,
            nameof(GuardScanDetails),
            body =>
            {
                MethodInfo lookup = AccessTools.DeclaredPropertyGetter(
                    typeof(List<CheckoutLine>),
                    "Item"
                );
                int index = PatchInstructions.RequireSingle(
                    body,
                    code => code.Calls(lookup),
                    "RegisterMode.ScanOne receipt line"
                );
                MethodInfo scan = AccessTools.DeclaredMethod(typeof(RegisterMode), "ScanOne");
                IReadOnlyList<CodeInstruction> native = PatchInstructions.OriginalInstructions(
                    scan
                );
                PatchInstructions.Require(
                    scan.ReturnType == typeof(bool)
                        && index + 1 < body.Count
                        && body[index + 1].opcode == OpCodes.Stfld
                        && body[index + 1].operand is FieldInfo { FieldType: var fieldType }
                        && fieldType == typeof(CheckoutLine)
                        && PatchInstructions.MatchesRegion(body, 0, native, 0, index + 2),
                    "RegisterMode.ScanOne receipt line stack"
                );
                PatchInstructions.RequireStraightLine(body, index - 1, index + 1, scan.Name);
                body[index].ReplaceWithCall(GetLine);
                Label next = generator.DefineLabel();
                var continueInstruction = new CodeInstruction(OpCodes.Nop);
                PatchInstructions.AddLabel(continueInstruction, next);
                // The pending stfld has the closure below the line. Discard both on failure.
                PatchInstructions.InsertBefore(
                    body,
                    index + 1,
                    new(OpCodes.Dup),
                    new(OpCodes.Brtrue, next),
                    new(OpCodes.Pop),
                    new(OpCodes.Pop),
                    new(OpCodes.Ldc_I4_0),
                    new(OpCodes.Ret),
                    continueInstruction
                );
                return body;
            }
        );

    private static List<CodeInstruction> GuardDrawGoods(IEnumerable<CodeInstruction> incoming) =>
        PatchInstructions.Rewrite(
            incoming,
            ProtonPerfModule.Admission,
            nameof(GuardDrawGoods),
            body =>
            {
                MethodInfo unseen = AccessTools.DeclaredMethod(
                    typeof(Register),
                    nameof(Register.Unseen)
                );
                int index = PatchInstructions.RequireSingle(
                    body,
                    code => code.Calls(unseen),
                    "Register.DrawGoods repair decision"
                );
                body[index].ReplaceWithCall(NativeVisibilityIssue);
                return body;
            }
        );

    private static string? NativeVisibilityIssue(CounterItem item)
    {
        if (
            item.product == null
            || item.product.data is not { } data
            || data == null
            || string.IsNullOrEmpty(data.id)
            || data.prefab != null
            || ShopWorld.Extra.ContainsKey(data.id)
            || !IsNativeProduct(item, data)
        )
        {
            return null;
        }

        Renderer[] renderers = item.GetComponentsInChildren<Renderer>();
        foreach (Renderer renderer in renderers)
        {
            if (renderer != null && renderer.enabled)
            {
                return null;
            }
        }

        if (
            !renderers.All(CanRepairRenderer)
            || (item.TryGetComponent(out LODGroup group) && !CanRepairLods(group, renderers))
        )
        {
            return null;
        }

        return Register.Unseen(item);
    }

    private static bool IsNativeProduct(CounterItem item, ProductData data) =>
        item.TryGetComponent(out GameSpawned _)
        && ShopGame.Instance?.config?.productCatalog is { } catalog
        && catalog.products.Any(product => ReferenceEquals(product, data));

    private static bool CanRepairLods(LODGroup group, Renderer[] subtree) =>
        group.enabled
        && group
            .GetLODs()
            .All(lod =>
                lod.renderers is not null
                && lod.renderers.All(renderer =>
                    renderer == null
                    || Array.Exists(subtree, child => ReferenceEquals(child, renderer))
                )
            );

    private static bool CanRepairRenderer(Renderer renderer) =>
        renderer != null && !ParticleRenderer.IsInstanceOfType(renderer);

    private static List<CodeInstruction> RewritePick(List<CodeInstruction> code)
    {
        int array = PatchInstructions.RequireSingle(
            code,
            instruction =>
                instruction.opcode == OpCodes.Newarr && Equals(instruction.operand, typeof(string)),
            "RegisterMode.Pick prop array"
        );
        int start = array - 1;
        int end = code.Count - 1;
        MethodInfo step = AccessTools.DeclaredPropertyGetter(
            typeof(RegisterMode),
            nameof(RegisterMode.StepProp)
        );
        PatchInstructions.Require(
            start > 0
                && code[start].LoadsConstant(2)
                && code[array + 4].IsCall(step)
                && code[end].opcode == OpCodes.Ret
                && (code[end - 1].opcode == OpCodes.Blt || code[end - 1].opcode == OpCodes.Blt_S),
            "RegisterMode.Pick prop tail"
        );
        PatchInstructions.RemoveRange(code, array, end - array);
        code[start].opcode = OpCodes.Ldarg_0;
        code[start].operand = null;
        code.InsertRange(
            array,
            [
                new CodeInstruction(OpCodes.Ldloc_0),
                new CodeInstruction(OpCodes.Ldloc_1),
                new CodeInstruction(OpCodes.Ldarg_3),
                PatchInstructions.Call(PickProps),
            ]
        );
        return code;
    }

    private static void PickProps(RegisterMode mode, Ray ray, float distance, ref string? prop)
    {
        string? step = mode.StepProp;
        bool scan = mode.Panel == RegisterPanel.Scan;
        if (HitProp(mode, ray, step, distance, out float hit))
        {
            prop = step;
            distance = hit;
        }

        if (scan && HitProp(mode, ray, "scanner", distance, out _))
        {
            prop = "scanner";
        }
    }

    private static bool HitProp(
        RegisterMode mode,
        Ray ray,
        string? key,
        float distance,
        out float hit
    )
    {
        hit = float.MaxValue;
        return key is not null
            && RegisterMode.Hits(ray, mode.Prop(key), 0.025f, out hit)
            && hit < distance;
    }
}
