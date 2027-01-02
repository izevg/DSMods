using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;
using DojinshiShop.ZeroDay.Contexts.ProtonPerf;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using HarmonyLib;
using Hshop.Game;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Utils;
using UnityEngine;
using NumMatrix = System.Numerics.Matrix4x4;
using NumQuat = System.Numerics.Quaternion;
using NumVec3 = System.Numerics.Vector3;
using Station = Hshop.Station;

namespace DojinshiShop.ZeroDay.IntegrationTests;

/// <summary>
/// Executes the verbatim compiled IL of shipping CounterMove and runtime
/// CounterMovePath / CounterProductGeometry / RegisterGoods methods against an
/// in-memory Unity component and transform table so .NET 8 tests verify the
/// real production bytecode.
/// </summary>
internal sealed partial class CounterRuntimeHarness : UnitySceneFixture
{
    [StructLayout(LayoutKind.Auto)]
    internal readonly record struct MoveGoCall(
        GameObject Target,
        Vector3 To,
        Quaternion Rot,
        float Duration,
        float Delay,
        float Lift
    );

    [ThreadStatic]
    private static CounterRuntimeHarness? s_current;

    private static readonly Dictionary<MethodInfo, MethodInfo> CompiledMethods = [];

    private static readonly object CompileLock = new();

    private readonly CounterRuntimeHarness? _previous;

    internal Func<GameObject, Bounds?>? RegisterBoundsOverride { get; set; }

    internal static IEnumerable<HarmonyLib.CodeInstruction> ReplaceUnityCalls(
        IEnumerable<HarmonyLib.CodeInstruction> incoming
    )
    {
        foreach (HarmonyLib.CodeInstruction instruction in incoming)
        {
            if (instruction.operand is MethodInfo { DeclaringType.FullName: { } owner } method)
            {
                MethodInfo? replacement =
                    ResolveDirectStub(owner, method.Name, method.GetParameters().Length)
                    ?? ResolveHotPathStub(owner, method.Name, method.GetParameters().Length);
                if (
                    method.IsGenericMethod
                    && method.Name is nameof(Component.GetComponentsInChildren)
                    && method.GetParameters().Length == 0
                )
                {
                    replacement = Stub(nameof(StubGetComponentsInChildren))
                        .MakeGenericMethod(method.GetGenericArguments());
                }
                else if (
                    method.IsGenericMethod
                    && string.Equals(owner, typeof(Component).FullName, StringComparison.Ordinal)
                    && string.Equals(
                        method.Name,
                        nameof(Component.TryGetComponent),
                        StringComparison.Ordinal
                    )
                )
                {
                    replacement = Stub(nameof(StubComponentTryGetComponent))
                        .MakeGenericMethod(method.GetGenericArguments());
                }
                else if (method.IsGenericMethod)
                {
                    replacement ??= StubGenericGameObjectCall(owner, method);
                }

                if (replacement is not null)
                {
                    instruction.opcode = System.Reflection.Emit.OpCodes.Call;
                    instruction.operand = replacement;
                }
            }

            yield return instruction;
        }
    }

    private static MethodInfo? StubGenericGameObjectCall(string owner, MethodInfo method)
    {
        string? name = (owner, method.Name) switch
        {
            ("UnityEngine.Component", nameof(Component.GetComponent)) => nameof(StubComponentGet),
            ("UnityEngine.GameObject", nameof(GameObject.GetComponent)) => nameof(
                StubGameObjectGetComponent
            ),
            ("UnityEngine.GameObject", nameof(GameObject.AddComponent)) => nameof(
                StubGameObjectAddComponent
            ),
            _ => null,
        };
        return name is null ? null : Stub(name).MakeGenericMethod(method.GetGenericArguments());
    }

    private readonly Dictionary<Transform, Vector3> _localScales = [];

    private int _underpassFrame;

    internal int Frame { get; set; }

    internal int RackSpotChecks { get; private set; }

    internal bool ValidateLaunches { get; set; }

    internal bool NormalizeWrittenRotations { get; set; }

    internal bool TrackMoveGenerations { get; set; }

    internal List<MoveGoCall> MoveGoCalls { get; } = [];

    internal Predicate<MoveGoCall>? AllowMove { get; set; }

    internal Action<MoveGoCall>? AfterMoveGo { get; set; }

    internal Vector3 RegisterOrigin { get; set; } = Vector3.zero;

    internal Vector3 RegisterRight { get; set; } = Vector3.right;

    internal Vector3 RegisterToClerk { get; set; } = Vector3.forward;

    internal float RegisterTopY { get; set; }

    internal CounterZoneBounds? RegisterStandFootprint { get; set; }

    internal CounterSurface? RegisterSurface { get; set; }

    internal CounterRuntimeHarness()
    {
        _previous = s_current;
        s_current = this;
    }

    public override void Dispose()
    {
        s_current = _previous;
        base.Dispose();
    }

    internal void StepFrame(float dt, Action? afterFirstUnderpass = null)
    {
        int underpassFrame = ++_underpassFrame;
        foreach (GameObject go in GameObjects)
        {
            if (!IsActive(go))
            {
                continue;
            }

            CounterMove? move = GetComponent<CounterMove>(go);
            if (move is not null && IsEnabled(move))
            {
                StepCounterMove(go, move, dt);
            }

            CounterUnderpassMove? underpass = GetComponent<CounterUnderpassMove>(go);
            if (underpass is not null && IsEnabled(underpass))
            {
                InvokeUnderpassFrame(underpass, underpassFrame, dt);
                afterFirstUnderpass?.Invoke();
                afterFirstUnderpass = null;
            }
        }

        foreach (GameObject go in GameObjects)
        {
            if (!IsActive(go))
            {
                continue;
            }

            CounterMovePath? path = GetComponent<CounterMovePath>(go);
            if (path is not null && IsEnabled(path))
            {
                InvokeLateUpdate(path);
            }
        }
    }

    private void StepCounterMove(GameObject go, CounterMove move, float dt)
    {
        if (ValidateLaunches && !BeforeMoveUpdate(move))
        {
            return;
        }

        if (move.delay > 0f)
        {
            move.delay -= dt;
            return;
        }

        if (!move.started)
        {
            move.started = true;
            (move.from, move.r0) = PoseOf(go);
        }

        move.t += dt / move.dur;
        float num = Mathf.Clamp01(move.t);
        float inv = 1f - num;
        float eased = 1f - inv * inv * inv;
        Vector3 position =
            Vector3.LerpUnclamped(move.from, move.to, eased)
            + Vector3.up * (move.lift * 4f * num * (1f - num));
        Quaternion rotation = SlerpQuat(move.r0, move.r1, eased);
        SetPose(go, position, rotation);
        if (num >= 1f)
        {
            SetEnabled(move, false);
        }
    }

    private static bool BeforeMoveUpdate(CounterMove move) =>
        GetCompiled<Func<CounterMove, bool>>(
            typeof(CounterMovePatches),
            nameof(CounterMovePatches.BeforeMoveUpdate),
            [typeof(CounterMove)]
        )(move);

    internal static void InvokeLateUpdate(CounterMovePath path) =>
        GetCompiled<Action<CounterMovePath>>(
            typeof(CounterMovePath),
            nameof(CounterMovePath.LateUpdate),
            []
        )(path);

    private static void InvokeUnderpassFrame(CounterUnderpassMove move, int frame, float dt) =>
        GetCompiled<Action<CounterUnderpassMove, int, float>>(
            typeof(CounterUnderpassMove),
            nameof(CounterUnderpassMove.AdvanceFrame),
            [typeof(int), typeof(float)]
        )(move, frame, dt);

    internal static void InvokeCounterMoveStop(GameObject? go) =>
        GetCompiled<Action<GameObject?>>(
            typeof(CounterMove),
            nameof(CounterMove.Stop),
            [typeof(GameObject)]
        )(go);

    internal static void InvokeBegin(Register? register) =>
        GetCompiled<Action<Register?>>(
            typeof(RegisterGoods),
            nameof(RegisterGoods.Begin),
            [typeof(Register)]
        )(register);

    internal static void InvokeStopAtScan(
        GameObject product,
        Register register,
        CounterItem item
    ) =>
        GetCompiled<Action<GameObject, Register, CounterItem>>(
            typeof(RegisterGoods),
            nameof(RegisterGoods.StopAtScan),
            [typeof(GameObject), typeof(Register), typeof(CounterItem)]
        )(product, register, item);

    internal static void InvokeScan(Register? register, CounterItem? item) =>
        GetCompiled<Action<Register?, CounterItem?>>(
            typeof(RegisterGoods),
            nameof(RegisterGoods.Scan),
            [typeof(Register), typeof(CounterItem)]
        )(register, item);

    internal static void InvokeCancelPaths(Register? register) =>
        GetCompiled<Action<Register?>>(
            typeof(RegisterGoods),
            nameof(RegisterGoods.CancelPaths),
            [typeof(Register)]
        )(register);

    internal static void InvokeClear(Register? register) =>
        GetCompiled<Action<Register?>>(
            typeof(RegisterGoods),
            nameof(RegisterGoods.Clear),
            [typeof(Register)]
        )(register);

    internal static void SeedRegisterState(
        Register register,
        IEnumerable<CounterMovePath> trackedPaths
    )
    {
        FieldInfo statesField =
            typeof(RegisterGoods).GetField("States", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(typeof(RegisterGoods).FullName, "States");
        object statesTable =
            statesField.GetValue(null)
            ?? throw new InvalidOperationException("RegisterGoods.States is null.");
        Type stateType =
            typeof(RegisterGoods).GetNestedType("RegisterState", BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("RegisterGoods.RegisterState not found.");
        object state =
            Activator.CreateInstance(
                stateType,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                binder: null,
                args: [new BaggingZonePacker(CounterZoneBounds.Bagging)],
                culture: null
            ) ?? throw new InvalidOperationException("Failed to create RegisterState.");

        PropertyInfo activePathsProp =
            stateType.GetProperty("ActivePaths", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingMemberException(stateType.FullName, "ActivePaths");
        var activePaths = (HashSet<CounterMovePath>)activePathsProp.GetValue(state)!;
        foreach (CounterMovePath path in trackedPaths)
        {
            activePaths.Add(path);
        }

        MethodInfo removeMethod = statesTable.GetType().GetMethod("Remove", [typeof(Register)])!;
        MethodInfo addMethod = statesTable
            .GetType()
            .GetMethod("Add", [typeof(Register), stateType])!;
        removeMethod.Invoke(statesTable, [register]);
        addMethod.Invoke(statesTable, [register, state]);
    }

    internal static List<CounterPlacement> ReadDelayedOrigins(
        Register register,
        CounterItem item,
        CounterPlacement origin,
        CounterPlacement target
    )
    {
        SeedRegisterState(register, []);
        object table = AccessTools.DeclaredField(typeof(RegisterGoods), "States").GetValue(null)!;
        var parameters = new object?[] { register, null };
        _ = AccessTools.DeclaredMethod(table.GetType(), "TryGetValue").Invoke(table, parameters);
        object state = parameters[1]!;
        Type type = state.GetType();
        Type activeMotion = AccessTools.Inner(typeof(RegisterGoods), "ActiveMotion");
        object motion = Activator.CreateInstance(
            activeMotion,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            binder: null,
            args: [item, CounterFlightPlanner.RestingBox(target), origin, target, true],
            culture: null
        )!;
        var active = (System.Collections.IDictionary)
            AccessTools.DeclaredProperty(type, "ActiveMotions").GetValue(state)!;
        active.Add(item.line, motion);
        var scanned =
            (Dictionary<int, CounterPlacement>)
                AccessTools.DeclaredProperty(type, "Scanned").GetValue(state)!;
        scanned.Add(item.line, target);
        var result = new List<CounterPlacement>();
        MethodInfo collect = CompileMethod(
            AccessTools.DeclaredMethod(typeof(RegisterGoods), "AddDelayedOriginObstacles")
        );
        _ = collect.Invoke(null, [state, item.line + 1, null, result]);
        return result;
    }

    internal static bool HasRegisterState(Register register)
    {
        FieldInfo statesField =
            typeof(RegisterGoods).GetField("States", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(typeof(RegisterGoods).FullName, "States");
        object statesTable = statesField.GetValue(null)!;
        MethodInfo tryGet = statesTable.GetType().GetMethod("TryGetValue")!;
        object?[] args = [register, null];
        return (bool)tryGet.Invoke(statesTable, args)!;
    }

    internal static int LastScanEvaluations(Register register)
    {
        FieldInfo statesField =
            typeof(RegisterGoods).GetField("States", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(typeof(RegisterGoods).FullName, "States");
        object statesTable = statesField.GetValue(null)!;
        MethodInfo tryGet = statesTable.GetType().GetMethod("TryGetValue")!;
        object?[] args = [register, null];
        if (!(bool)tryGet.Invoke(statesTable, args)! || args[1] is not { } stateObj)
        {
            return 0;
        }

        PropertyInfo prop = stateObj
            .GetType()
            .GetProperty("LastScanEvaluations", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (int)prop.GetValue(stateObj)!;
    }

    internal static int TrackedPathCount(Register register)
    {
        FieldInfo statesField =
            typeof(RegisterGoods).GetField("States", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(typeof(RegisterGoods).FullName, "States");
        object statesTable = statesField.GetValue(null)!;
        MethodInfo tryGet = statesTable.GetType().GetMethod("TryGetValue")!;
        object?[] args = [register, null];
        if (!(bool)tryGet.Invoke(statesTable, args)! || args[1] is not { } stateObj)
        {
            return 0;
        }

        PropertyInfo activePathsProp = stateObj
            .GetType()
            .GetProperty("ActivePaths", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return ((HashSet<CounterMovePath>)activePathsProp.GetValue(stateObj)!).Count;
    }

    internal static TDelegate GetCompiled<TDelegate>(Type owner, string name, Type[] parameters)
        where TDelegate : Delegate
    {
        MethodInfo source =
            AccessTools.DeclaredMethod(owner, name, parameters)
            ?? throw new MissingMethodException(owner.FullName, name);
        MethodInfo compiled = CompileMethod(source);
        return (TDelegate)compiled.CreateDelegate(typeof(TDelegate));
    }

    private static MethodInfo CompileMethod(MethodInfo source)
    {
        lock (CompileLock)
        {
            if (CompiledMethods.TryGetValue(source, out MethodInfo? cached))
            {
                return cached;
            }

            using var dmd = new DynamicMethodDefinition(source);
            foreach (Instruction instruction in dmd.Definition.Body.Instructions)
            {
                if (instruction.Operand is not MethodReference target)
                {
                    continue;
                }

                MethodInfo? replacement =
                    instruction.OpCode == OpCodes.Ldftn
                        ? ResolveLdftnReplacement(target)
                        : ResolveReplacement(target);
                if (replacement is not null)
                {
                    instruction.Operand = dmd.Module.ImportReference(replacement);
                    if (
                        instruction.OpCode == OpCodes.Callvirt
                        || instruction.OpCode == OpCodes.Newobj
                    )
                    {
                        instruction.OpCode = OpCodes.Call;
                    }
                }
            }

            MethodInfo generated = dmd.Generate();
            CompiledMethods[source] = generated;
            return generated;
        }
    }

    private static MethodInfo? ResolveLdftnReplacement(MethodReference target) =>
        string.Equals(
            target.DeclaringType.FullName,
            "DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.CounterProductGeometry",
            StringComparison.Ordinal
        )
        && string.Equals(target.Name, nameof(CounterProductGeometry.Read), StringComparison.Ordinal)
            ? Stub(nameof(StubReadGeometry))
            : null;

    private static CounterProductGeometry StubReadGeometry(CounterItem item) =>
        GetCompiled<Func<CounterItem, CounterProductGeometry>>(
            typeof(CounterProductGeometry),
            nameof(CounterProductGeometry.Read),
            [typeof(CounterItem)]
        )(item);

    private static MethodInfo? ResolveReplacement(MethodReference target)
    {
        string typeName = target.DeclaringType.FullName;
        string name = target.Name;

        MethodInfo? direct =
            ResolveDirectStub(typeName, name, target.Parameters.Count)
            ?? ResolveHotPathStub(typeName, name, target.Parameters.Count)
            ?? ResolveWideningStub(target, typeName, name);
        if (direct is not null)
        {
            return direct;
        }

        MethodInfo? generic = ResolveGenericStub(target, typeName, name);
        if (generic is not null)
        {
            return generic;
        }

        if (
            typeName
            is "DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.RegisterGoods"
                or "DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.CounterSceneReader"
                or "DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.CounterBoundsProjection"
                or "DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.CounterMoveAdapter"
                or "DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.CounterMovePath"
                or "DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.CounterUnderpassMove"
                or "DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.CounterProductGeometry"
                or "DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.RegisterCounterWidth"
                or "DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.RegisterCounterWidth/PositionChange"
                or "DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.RegisterCounterWidth/PendingSlotRestore"
                or "DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.RegisterCounterWidth/AppliedUnit"
                or "DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.RegisterCounterMeshAdapter"
                or "DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.RegisterCounterMeshAdapter/CacheKey"
                or "DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.RegisterCounterMeshAdapter/MeshLease"
                or "DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.RegisterCounterMeshAdapter/CachedMesh"
                or "DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.RegisterPeripheralLayout"
                or "DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.RegisterPeripheralLayout/PlannedMove"
                or "DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.RegisterPeripheralLayout/PartFootprint"
                or "DojinshiShop.ZeroDay.Contexts.ProtonPerf.RegisterHotPathPatch"
                or "DojinshiShop.ZeroDay.Contexts.ProtonPerf.StockRebuildPatch"
                or "DojinshiShop.ZeroDay.Contexts.NpcRobotAi.StaffRestock"
                or "DojinshiShop.ZeroDay.Contexts.NpcRobotAi.RobotFloorOverlay"
                or "DojinshiShop.ZeroDay.Contexts.NpcRobotAi.RobotFloorStaticBuilder"
                or "DojinshiShop.ZeroDay.Contexts.NpcRobotAi.RobotClearance"
                or "Hshop.Game.StockBox"
                or "Hshop.Game.Depth.StorageRack"
                or "Hshop.Game.Depth.StorageSystem"
                or "Hshop.Game.CounterMove"
        )
        {
            MethodInfo? resolved = ResolveManagedMethod(target);
            if (resolved is not null)
            {
                return CompileMethod(resolved);
            }
        }

        return null;
    }

    private static MethodInfo? ResolveDirectStub(string typeName, string name, int paramCount) =>
        (typeName, name, paramCount) switch
        {
            ("UnityEngine.Behaviour", "get_enabled", 0) => Stub(nameof(StubGetEnabled)),
            ("UnityEngine.Behaviour", "set_enabled", 1) => Stub(nameof(StubSetEnabled)),
            ("UnityEngine.Component", "get_gameObject", 0) => Stub(
                nameof(StubComponentGetGameObject)
            ),
            ("UnityEngine.Component", "get_transform", 0) => Stub(
                nameof(StubComponentGetTransform)
            ),
            ("UnityEngine.GameObject", nameof(GameObject.SetActive), 1) => Stub(
                nameof(StubSetActive)
            ),
            ("UnityEngine.Transform", nameof(Transform.SetPositionAndRotation), 2) => Stub(
                nameof(SetCounterPose)
            ),
            ("UnityEngine.Transform", "get_position", 0) => Stub(nameof(StubGetPosition)),
            ("UnityEngine.Transform", "get_rotation", 0) => Stub(nameof(StubGetRotation)),
            ("UnityEngine.Transform", "get_lossyScale", 0) => Stub(nameof(StubGetLossyScale)),
            ("UnityEngine.Transform", "get_localScale", 0) => Stub(nameof(StubGetLocalScale)),
            ("UnityEngine.Transform", "get_worldToLocalMatrix", 0) => Stub(
                nameof(StubGetWorldToLocalMatrix)
            ),
            ("UnityEngine.Quaternion", nameof(Quaternion.AngleAxis), 2) => Stub(
                nameof(StubAngleAxis)
            ),
            ("UnityEngine.Quaternion", nameof(Quaternion.LookRotation), 2) => Stub(
                nameof(StubLookRotation)
            ),
            ("UnityEngine.Quaternion", nameof(Quaternion.Euler), 3) => Stub(nameof(StubEuler)),
            ("UnityEngine.Quaternion", nameof(Quaternion.Inverse), 1) => Stub(nameof(StubInverse)),
            ("Hshop.Game.Register", nameof(Register.OnCounter), 3) => Stub(nameof(StubOnCounter)),
            ("Hshop.Game.Register", "get_Right", 0) => Stub(nameof(StubRegisterRight)),
            ("Hshop.Game.Register", "get_ToClerk", 0) => Stub(nameof(StubRegisterToClerk)),
            ("Hshop.Game.Register", "get_TopY", 0) => Stub(nameof(StubRegisterTopY)),
            ("Hshop.Game.Register", "get_GoodsSpot", 0) => Stub(nameof(StubRegisterGoodsSpot)),
            ("Hshop.Game.Register", "get_BaggingSpot", 0) => Stub(nameof(StubRegisterBaggingSpot)),
            ("Hshop.Game.RegisterLayout", "get_Current", 0) => Stub(nameof(StubRegisterLayout)),
            (
                "DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.CounterSceneReader",
                nameof(CounterSceneReader.Read),
                1
            ) => Stub(nameof(StubSceneReaderRead)),
            ("Hshop.Game.CounterMove", nameof(CounterMove.Go), 6) => Stub(
                nameof(StubCounterMoveGo)
            ),
            _ => null,
        };

    private static MethodInfo? ResolveHotPathStub(string typeName, string name, int paramCount) =>
        (typeName, name, paramCount) switch
        {
            ("UnityEngine.GameObject", "get_activeInHierarchy", 0) => Stub(nameof(StubIsActive)),
            ("UnityEngine.GameObject", "get_layer", 0) => Stub(nameof(StubLayer)),
            ("UnityEngine.Object", "get_name", 0) => Stub(nameof(StubObjectGetName)),
            ("UnityEngine.Object", nameof(UnityEngine.Object.GetInstanceID), 0) => Stub(
                nameof(StubId)
            ),
            ("UnityEngine.Transform", "get_parent", 0) => Stub(nameof(StubParent)),
            ("UnityEngine.Transform", nameof(Transform.Find), 1) => Stub(
                nameof(StubFindDirectChild)
            ),
            ("UnityEngine.Transform", "set_localScale", 1) => Stub(nameof(StubSetLocalScale)),
            ("UnityEngine.Transform", "get_localPosition", 0) => Stub(nameof(StubGetPosition)),
            ("UnityEngine.Transform", "set_localPosition", 1) => Stub(nameof(StubSetPosition)),
            ("UnityEngine.Transform", nameof(Transform.InverseTransformDirection), 1)
            or ("UnityEngine.Transform", nameof(Transform.InverseTransformVector), 1) => Stub(
                nameof(StubInverseVector)
            ),
            ("Hshop.Station", "get_Forward", 0) => Stub(nameof(StubStationForward)),
            ("UnityEngine.Physics", nameof(Physics.SyncTransforms), 0) => Stub(
                nameof(StubSyncTransforms)
            ),
            ("UnityEngine.Transform", "get_childCount", 0) => Stub(nameof(StubChildCount)),
            ("UnityEngine.Transform", nameof(Transform.GetChild), 1) => Stub(nameof(StubGetChild)),
            ("UnityEngine.Transform", nameof(Transform.SetParent), 2) => Stub(
                nameof(StubSetParent)
            ),
            ("UnityEngine.Transform", nameof(Transform.IsChildOf), 1) => Stub(
                nameof(StubIsChildOf)
            ),
            ("UnityEngine.GameObject", "get_transform", 0) => Stub(
                nameof(StubGameObjectGetTransform)
            ),
            ("UnityEngine.Behaviour", "get_isActiveAndEnabled", 0) => Stub(
                nameof(StubActiveBehaviour)
            ),
            ("Hshop.Game.RegisterMode", "BoundsOf", 1) => Stub(nameof(StubRegisterBounds)),
            ("UnityEngine.BoxCollider", "get_center", 0) => Stub(nameof(StubBoxCenter)),
            ("UnityEngine.BoxCollider", "get_size", 0) => Stub(nameof(StubBoxSize)),
            ("UnityEngine.Collider", "get_enabled", 0) => Stub(nameof(StubColliderEnabled)),
            ("UnityEngine.Collider", "get_bounds", 0) => Stub(nameof(StubColliderBounds)),
            ("UnityEngine.Collider", "get_isTrigger", 0) => Stub(nameof(StubColliderTrigger)),
            ("UnityEngine.Transform", "get_localToWorldMatrix", 0) => Stub(
                nameof(StubTransformMatrix)
            ),
            ("UnityEngine.Renderer", "get_localToWorldMatrix", 0) => Stub(
                nameof(StubRendererMatrix)
            ),
            ("UnityEngine.Renderer", "get_enabled", 0) => Stub(nameof(StubRendererEnabled)),
            ("UnityEngine.Renderer", "set_enabled", 1) => Stub(nameof(StubSetRendererEnabled)),
            ("UnityEngine.Renderer", "get_bounds" or "get_localBounds", 0) => Stub(
                nameof(StubWideningRendererBounds)
            ),
            ("UnityEngine.LODGroup", "get_enabled", 0) => Stub(nameof(StubLodEnabled)),
            ("UnityEngine.LODGroup", nameof(LODGroup.GetLODs), 0) => Stub(nameof(StubGetLods)),
            ("UnityEngine.Time", "get_frameCount", 0) => Stub(nameof(StubFrameCount)),
            ("UnityEngine.Time", "get_time", 0) => Stub(nameof(StubTime)),
            ("UnityEngine.Time", "get_realtimeSinceStartupAsDouble", 0) => Stub(
                nameof(StubRealtime)
            ),
            ("UnityEngine.Transform", "set_position", 1) => Stub(nameof(StubSetPosition)),
            ("UnityEngine.Transform", "get_forward", 0) => Stub(nameof(StubForward)),
            ("UnityEngine.Transform", nameof(Transform.InverseTransformPoint), 1) => Stub(
                nameof(StubInversePoint)
            ),
            ("UnityEngine.Bounds", nameof(Bounds.Contains), 1) => Stub(nameof(StubBoundsContains)),
            _ => null,
        };

    private static MethodInfo? ResolveGenericStub(
        MethodReference target,
        string typeName,
        string name
    )
    {
        if (target is not GenericInstanceMethod generic || generic.GenericArguments.Count != 1)
        {
            return null;
        }

        string? stub = (typeName, name, target.Parameters.Count) switch
        {
            ("UnityEngine.Component", nameof(Component.TryGetComponent), _) => nameof(
                StubComponentTryGetComponent
            ),
            ("UnityEngine.Component", nameof(Component.GetComponent), 0) => nameof(
                StubComponentGet
            ),
            ("UnityEngine.Component", nameof(Component.GetComponentInParent), 0) => nameof(
                StubComponentGetInParent
            ),
            ("UnityEngine.GameObject", nameof(GameObject.TryGetComponent), _) => nameof(
                StubGameObjectTryGetComponent
            ),
            ("UnityEngine.GameObject", nameof(GameObject.GetComponent), _) => nameof(
                StubGameObjectGetComponent
            ),
            ("UnityEngine.GameObject", nameof(GameObject.GetComponentsInChildren), 2) => nameof(
                StubGameObjectGetComponentsInChildrenList
            ),
            ("UnityEngine.GameObject", nameof(GameObject.AddComponent), _) => nameof(
                StubGameObjectAddComponent
            ),
            ("UnityEngine.Component", nameof(Component.GetComponentsInChildren), 2) => nameof(
                StubGetComponentsInChildrenList
            ),
            ("UnityEngine.Component", nameof(Component.GetComponents), 1) => nameof(StubComponents),
            ("UnityEngine.Component", nameof(Component.GetComponentsInChildren), _) => nameof(
                StubGetComponentsInChildren
            ),
            _ => null,
        };
        return stub is null
            ? null
            : Stub(stub).MakeGenericMethod(ResolveClrType(generic.GenericArguments[0]));
    }

    private static MethodInfo Stub(string name) =>
        typeof(CounterRuntimeHarness).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)
        ?? FindBinding(name)
        ?? throw new MissingMethodException(typeof(CounterRuntimeHarness).FullName, name);

    private static MethodInfo? ResolveManagedMethod(MethodReference reference)
    {
        Type declaringType = ResolveClrType(reference.DeclaringType);
        Type[] paramTypes = new Type[reference.Parameters.Count];
        for (int i = 0; i < paramTypes.Length; i++)
        {
            paramTypes[i] = ResolveClrType(reference.Parameters[i].ParameterType);
        }

        return AccessTools.DeclaredMethod(declaringType, reference.Name, paramTypes);
    }

    private static Type ResolveClrType(TypeReference reference)
    {
        if (reference is ByReferenceType byRef)
        {
            return ResolveClrType(byRef.ElementType).MakeByRefType();
        }

        if (reference is ArrayType arrayType)
        {
            return ResolveClrType(arrayType.ElementType).MakeArrayType();
        }

        if (reference is GenericInstanceType generic)
        {
            Type open = ResolveClrType(generic.ElementType);
            Type[] args = new Type[generic.GenericArguments.Count];
            for (int i = 0; i < args.Length; i++)
            {
                args[i] = ResolveClrType(generic.GenericArguments[i]);
            }

            return open.MakeGenericType(args);
        }

        string fullName = reference.FullName.Replace('/', '+');
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type? found = assembly.GetType(fullName, throwOnError: false);
            if (found is not null)
            {
                return found;
            }
        }

        throw new TypeLoadException($"Could not resolve CLR type '{fullName}'.");
    }

    private static CounterRuntimeHarness Current =>
        s_current
        ?? throw new InvalidOperationException("No active CounterRuntimeHarness on this thread.");

    private static RegisterLayout StubRegisterLayout() => RegisterLayout.CounterView;

    private static Func<GameObject, Bounds?>? s_stubRegisterBounds;

    private static Bounds? StubRegisterBounds(GameObject go) =>
        (
            Current.RegisterBoundsOverride
            ?? (
                s_stubRegisterBounds ??= GetCompiled<Func<GameObject, Bounds?>>(
                    typeof(RegisterHotPathPatch),
                    "ActiveBounds",
                    [typeof(GameObject)]
                )
            )
        )(go);

    private static int StubFrameCount() => Current.Frame;

    internal Vector3 LocalScale(Transform part) =>
        _localScales.GetValueOrDefault(part, Vector3.one);

    private static Vector3 StubGetLocalScale(Transform part) => Current.LocalScale(part);

    private static void StubSetLocalScale(Transform part, Vector3 scale) =>
        Current._localScales[part] = scale;

    private static Transform? StubFindDirectChild(Transform root, string name)
    {
        for (int i = 0; i < StubChildCount(root); i++)
        {
            Transform child = StubGetChild(root, i);
            if (string.Equals(StubName(child), name, StringComparison.Ordinal))
            {
                return child;
            }
        }

        return null;
    }

    private static Vector3 StubInverseVector(Transform part, Vector3 value) =>
        StubInverse(StubGetRotation(part)) * value;

    private static Vector3 StubStationForward(Station mat) =>
        StubForward(StubComponentGetTransform(mat));

    private static void StubSyncTransforms() => Current.SyncTransformsCount++;

    private static double StubRealtime() => Current.Frame / 60d;

    private static float StubTime() => Current.Frame / 60f;

    private static Vector3 StubInversePoint(Transform transform, Vector3 position)
    {
        Current.RackSpotChecks++;
        return InverseTransformPoint(transform, position);
    }

    private static CounterSurface StubSceneReaderRead(Register _)
    {
        if (Current.RegisterSurface is { } custom)
        {
            return custom;
        }

        CounterPropObstacle[] obstacles = Current.RegisterStandFootprint is { } s
            ?
            [
                new CounterPropObstacle(
                    "RegisterBagStand",
                    s.MinX,
                    s.MaxX,
                    s.MinY,
                    s.MaxY,
                    0f,
                    0.2f
                ),
            ]
            : [];
        return new CounterSurface(
            new CounterZoneBounds(
                CounterZoneBounds.Unscanned.MinX,
                CounterZoneBounds.Bagging.MaxX,
                CounterZoneBounds.Unscanned.MinY,
                CounterZoneBounds.Bagging.MaxY
            ),
            obstacles,
            useSoftAnchors: true
        );
    }

    private static Vector3 StubOnCounter(Register _, float x, float y, float up) =>
        Current.RegisterOrigin
        + Current.RegisterRight * x
        + Current.RegisterToClerk * y
        + Vector3.up * up;

    private static Vector3 StubRegisterRight(Register _) => Current.RegisterRight;

    private static Vector3 StubRegisterToClerk(Register _) => Current.RegisterToClerk;

    private static void SetCounterPose(Transform transform, Vector3 position, Quaternion rotation)
    {
        if (Current.NormalizeWrittenRotations)
        {
            NumQuat normalized = NumQuat.Normalize(
                new(rotation.x, rotation.y, rotation.z, rotation.w)
            );
            rotation = new Quaternion(normalized.X, normalized.Y, normalized.Z, normalized.W);
        }

        StubSetPositionAndRotation(transform, position, rotation);
    }

    private static float StubRegisterTopY(Register _) => Current.RegisterTopY;

    private static Vector3 StubRegisterGoodsSpot(Register _) =>
        Current.RegisterOrigin + Vector3.up * Current.RegisterTopY;

    private static Vector3 StubRegisterBaggingSpot(Register register) =>
        StubRegisterGoodsSpot(register) + Current.RegisterRight * 0.5f;

    internal static CounterMove? StubCounterMoveGo(
        GameObject? go,
        Vector3 to,
        Quaternion rot,
        float time,
        float delay,
        float lift
    )
    {
        if (go is null)
        {
            return null;
        }

        var call = new MoveGoCall(go, to, rot, time, delay, lift);
        if (Current.AllowMove?.Invoke(call) == false)
        {
            return null;
        }

        Current.MoveGoCalls.Add(call);
        CounterMove move =
            StubGameObjectGetComponent<CounterMove>(go) ?? Current.AddComponent<CounterMove>(go);
        move.to = to;
        move.r1 = rot;
        move.dur = Mathf.Max(0.01f, time);
        move.delay = delay;
        move.lift = lift;
        move.t = 0f;
        move.started = false;
        Current.SetEnabled(move, true);
        if (Current.TrackMoveGenerations)
        {
            CounterMovePatches.AfterGo(move, __runOriginal: true);
        }

        Current.AfterMoveGo?.Invoke(call);
        return move;
    }
}
