using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.TestKit.Fixtures;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;
using DojinshiShop.ZeroDay.Contexts.CounterTapestry;
using DojinshiShop.ZeroDay.Contexts.VisualRendering;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using UnityEngine;
using Xunit;
using OpCodes = System.Reflection.Emit.OpCodes;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class ScanFromTheFrontCompatibilityTests
{
    private const string ScanFromTheFrontGuid = "hj.doujinshopsimulator.scanfromthefront";

    private static readonly MethodInfo BeginTarget = AccessTools.DeclaredMethod(
        typeof(Register),
        nameof(Register.Begin),
        [typeof(CustomerAgent), typeof(List<Product>)]
    );
    private static readonly MethodInfo ScanTarget = AccessTools.DeclaredMethod(
        typeof(Register),
        nameof(Register.ScanOne),
        [typeof(CounterItem), typeof(bool)]
    );
    private static readonly MethodInfo ClearTarget = AccessTools.DeclaredMethod(
        typeof(Register),
        nameof(Register.Clear),
        [typeof(bool), typeof(bool)]
    );

    // Exact managed representation of Quaternion.Euler(0f, 180f, 0f) without invoking native Unity ECalls.
    private static readonly Quaternion Flip = new(0f, 1f, 0f, 0f);
    private static readonly Quaternion Yaw = new(0f, 1f, 0f, 0f);

    private static ScanFromTheFrontStub? s_foreign;

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ScanFromTheFrontYieldsCheckoutPoseOwnershipWithoutClobberAndKeepsWideningActive(
        bool foreignFirst,
        bool faceCashier
    )
    {
        using var journey = new CheckoutCompatibilityJourney(
            installScanFromTheFront: true,
            foreignFirst,
            faceCashier
        );

        Assert.True(CounterGoodsLayoutModule.ShouldYieldCheckoutPoseOwnership());
        Assert.True(journey.Begin());
        Assert.False(CounterRuntimeHarness.HasRegisterState(journey.Register));
        Assert.Contains(ScanFromTheFrontGuid, Harmony.GetPatchInfo(BeginTarget).Owners);
        Assert.Contains(ScanFromTheFrontGuid, Harmony.GetPatchInfo(ScanTarget).Owners);

        // Verify ScanFromTheFront poses survive intact with exactly one lift offset and flip.
        foreach (CounterItem item in journey.Register.items)
        {
            float expectedLift = ProductFormats.Size(item.product.Format).z;
            (Vector3 nativeRestPos, Quaternion nativeRestRot) = journey.NativeBeginPose(item.line);
            Quaternion expectedRot = nativeRestRot * Flip;
            if (faceCashier)
            {
                expectedRot = Yaw * expectedRot;
            }

            Vector3 expectedPos = nativeRestPos + Vector3.up * expectedLift;
            Assert.Equal(expectedPos, item.restPos);
            Assert.Equal(expectedRot, item.restRot);
            Assert.Equal(expectedPos, journey.MotionOf(item.line).to);
            Assert.Equal(expectedRot, journey.MotionOf(item.line).r1);
        }

        // Normal priced item: single native bag launch + single ScanFromTheFront lift offset.
        journey.ClearMoveLog();
        float bagHeightBeforeFirst = journey.Register.baggedHeight;
        int firstPrice = journey.ScanLine(0);
        Assert.Equal(500, firstPrice);
        Assert.True(journey.Register.Session.Lines[0].scanned);
        Assert.False(CounterRuntimeHarness.HasRegisterState(journey.Register));
        CounterRuntimeHarness.MoveGoCall firstBagLaunch = Assert.Single(journey.BagLaunchesFor(0));
        float firstLift = ProductFormats.Size(ProductFormat.Manga).z;
        Assert.Equal(firstBagLaunch.To + Vector3.up * firstLift, journey.MotionOf(0).to);
        Assert.True(journey.Register.baggedHeight > bagHeightBeforeFirst);

        // Failed scan (-1) on already-scanned line: no second launch, destination untouched.
        Vector3 destinationBeforeFailed = journey.MotionOf(0).to;
        journey.ClearMoveLog();
        Assert.Equal(-1, journey.ScanLine(0));
        Assert.Empty(journey.BagLaunchesFor(0));
        Assert.Equal(destinationBeforeFailed, journey.MotionOf(0).to);

        // Zero-price item (0): valid scan, single bag launch + single lift offset.
        journey.ClearMoveLog();
        int secondPrice = journey.ScanLine(1);
        Assert.Equal(0, secondPrice);
        Assert.True(journey.Register.Session.Lines[1].scanned);
        CounterRuntimeHarness.MoveGoCall secondBagLaunch = Assert.Single(journey.BagLaunchesFor(1));
        float secondLift = ProductFormats.Size(ProductFormat.Doujin).z;
        Assert.Equal(secondBagLaunch.To + Vector3.up * secondLift, journey.MotionOf(1).to);

        // Clear resets checkout cleanly without disturbing ScanFromTheFront or Wave 4 widening.
        journey.Clear();
        Assert.Null(journey.Register.Session);
        Assert.Empty(journey.Register.items);
        Assert.False(CounterRuntimeHarness.HasRegisterState(journey.Register));
        Assert.True(journey.VerifyWideningActiveWhileYielded());
    }

    [Fact]
    public void CounterTapestryAndVisualRenderingWithoutScanFromTheFrontKeepFullLayoutOwnership()
    {
        using var journey = new CheckoutCompatibilityJourney(
            installScanFromTheFront: false,
            foreignFirst: false,
            faceCashier: false
        );

        Assert.False(CounterGoodsLayoutModule.ShouldYieldCheckoutPoseOwnership());
        Assert.True(journey.Begin());
        Assert.True(CounterRuntimeHarness.HasRegisterState(journey.Register));

        journey.Clear();
        Assert.False(CounterRuntimeHarness.HasRegisterState(journey.Register));
    }

    [Fact]
    public void ScanFromTheFrontOnScanOneAloneYieldsAndRemovingItRestoresOwnershipOnNextSession()
    {
        using var journey = new CheckoutCompatibilityJourney(
            installScanFromTheFront: false,
            foreignFirst: false,
            faceCashier: false
        );

        using (var scanOnly = new ExactPatchScope(ScanFromTheFrontGuid))
        {
            scanOnly.Patch(
                ScanTarget,
                postfix: new HarmonyMethod(
                    typeof(ScanFromTheFrontCompatibilityTests),
                    nameof(ForeignScanOnePostfix)
                )
            );
            Assert.True(CounterGoodsLayoutModule.ShouldYieldCheckoutPoseOwnership());
            Assert.True(journey.Begin());
            Assert.False(CounterRuntimeHarness.HasRegisterState(journey.Register));
            journey.Clear();
        }

        Assert.False(CounterGoodsLayoutModule.ShouldYieldCheckoutPoseOwnership());
        Assert.True(journey.Begin());
        Assert.True(CounterRuntimeHarness.HasRegisterState(journey.Register));
        journey.Clear();
    }

    [Fact]
    public void ScanFromTheFrontConfigHelperDetectsExplicitDisableWithoutFalsePositives()
    {
        Assert.False(CounterGoodsLayoutModule.IsConfigDisabled(null));

        using var folder = new TemporaryDirectory();
        var config = new ConfigFile(Path.Combine(folder.Path, "sftf.cfg"), saveOnInit: false);
        Assert.False(CounterGoodsLayoutModule.IsConfigDisabled(config));

        ConfigEntry<bool> enabled = config.Bind("General", "Enabled", false);
        Assert.True(CounterGoodsLayoutModule.IsConfigDisabled(config));

        enabled.Value = true;
        Assert.False(CounterGoodsLayoutModule.IsConfigDisabled(config));
    }

    private sealed class ScanFromTheFrontStub(CounterRuntimeHarness scene, bool faceCashier)
    {
        private readonly HashSet<CounterItem> _flipped = [];

        internal void OnBegin(Register register, bool result)
        {
            if (!result)
            {
                return;
            }

            foreach (CounterItem item in register.items)
            {
                if (item == null || item.product == null)
                {
                    continue;
                }

                Vector3 lift = Vector3.up * ProductFormats.Size(item.product.Format).z;
                item.restRot *= Flip;
                item.restPos += lift;
                GameObject go = UnitySceneFixture.StubComponentGetGameObject(item.product);
                (Vector3 pos, Quaternion rot) = scene.PoseOf(go);
                pos += lift;
                rot *= Flip;
                if (faceCashier)
                {
                    item.restRot = Yaw * item.restRot;
                    rot = Yaw * rot;
                }

                scene.SetPose(go, pos, rot);
                CounterMove? move = scene.GetComponent<CounterMove>(go);
                if (move != null)
                {
                    move.to = item.restPos;
                    move.r1 = item.restRot;
                }

                _flipped.Add(item);
            }
        }

        internal void OnScanOne(CounterItem? it, int result)
        {
            if (result < 0 || it == null || it.product == null || !_flipped.Contains(it))
            {
                return;
            }

            GameObject go = UnitySceneFixture.StubComponentGetGameObject(it.product);
            CounterMove? move = scene.GetComponent<CounterMove>(go);
            if (move != null)
            {
                move.to += Vector3.up * ProductFormats.Size(it.product.Format).z;
            }
        }
    }

    private static void ForeignBeginPostfix(Register __instance, bool __result) =>
        s_foreign?.OnBegin(__instance, __result);

    private static void ForeignScanOnePostfix(CounterItem? it, int __result) =>
        s_foreign?.OnScanOne(it, __result);

    private static bool InvokeLayoutBegin(Register? register)
    {
        CounterRuntimeHarness.InvokeBegin(register!);
        return false;
    }

    private static bool InvokeLayoutClear(Register? register)
    {
        CounterRuntimeHarness.InvokeClear(register!);
        return false;
    }

    private static bool InvokeLayoutStopAtScan(
        GameObject gameObject,
        Register register,
        CounterItem item
    )
    {
        CounterRuntimeHarness.InvokeStopAtScan(gameObject, register, item);
        return false;
    }

    private static bool InvokeLayoutScan(Register register, CounterItem item)
    {
        CounterRuntimeHarness.InvokeScan(register, item);
        return false;
    }

    private static bool StopNative(GameObject go)
    {
        CounterRuntimeHarness.InvokeCounterMoveStop(go);
        return false;
    }

    private static bool GoNative(
        GameObject go,
        Vector3 to,
        Quaternion rot,
        float time,
        float delay,
        float lift,
        ref CounterMove? __result
    )
    {
        __result = CounterRuntimeHarness.StubCounterMoveGo(go, to, rot, time, delay, lift);
        return false;
    }

    private static bool NoTapestryRoll(ref bool __result)
    {
        __result = false;
        return false;
    }

    private static bool SkipRestoreRoll() => false;

    private static string CustomerLine(
        CustomerAgent _,
        string __,
        string ___,
        int ____,
        string _____
    ) => "checkout";

    private static void Silence(ShopGame _, CustomerAgent __, string ___, float ____) { }

    private static void Beep(ShopGame _, Register __) { }

    private static Quaternion Lying(Register _) => Quaternion.identity;

    private static int PriceOf(GameState _, string id) =>
        string.Equals(id, "priced-manga", StringComparison.Ordinal) ? 500 : 0;

    private static int MarketPriceOf(GameState _, string __) => 0;

    private static string ProductName(UnityEngine.Object _) => "product";

    private static Vector3 OnCounter(Register _, float x, float y, float z) => new(x, y + 0.9f, z);

    private static CatalogueItem CatalogueEntry(GameState _, string id) => new() { id = id };

    private static string Title(CatalogueItem _) => "Book";

    private static void Tame(CounterItem _) { }

    private static void DrawGoods(Register _, string __) { }

    private static void DeferredDestroy(UnityEngine.Object _) { }

    private static CashDrawer? ReadDrawer(Register _) => null;

    private static void LowerHand(Register _) { }

    private static IEnumerable<CodeInstruction> ShimName(IEnumerable<CodeInstruction> incoming)
    {
        MethodInfo name = AccessTools.DeclaredPropertyGetter(
            typeof(UnityEngine.Object),
            nameof(UnityEngine.Object.name)
        );
        foreach (CodeInstruction instruction in incoming)
        {
            if (instruction.Calls(name))
            {
                instruction.ReplaceWithCall(ProductName);
            }

            yield return instruction;
        }
    }

    private static IEnumerable<CodeInstruction> ShimBegin(IEnumerable<CodeInstruction> incoming)
    {
        MethodInfo draw = AccessTools.DeclaredMethod(typeof(Register), nameof(Register.DrawGoods));
        MethodInfo lying = AccessTools.DeclaredPropertyGetter(
            typeof(Register),
            nameof(Register.Lying)
        );
        MethodInfo tame = AccessTools.DeclaredMethod(
            typeof(Register),
            nameof(Register.TameOnCounter)
        );
        MethodInfo market = AccessTools.DeclaredMethod(
            typeof(GameState),
            nameof(GameState.MarketPrice)
        );
        MethodInfo price = AccessTools.DeclaredMethod(typeof(GameState), nameof(GameState.Price));
        MethodInfo catalogue = AccessTools.DeclaredMethod(
            typeof(GameState),
            nameof(GameState.Item)
        );
        MethodInfo title = AccessTools.DeclaredPropertyGetter(
            typeof(CatalogueItem),
            nameof(CatalogueItem.Title)
        );
        MethodInfo onCounter = AccessTools.DeclaredMethod(
            typeof(Register),
            nameof(Register.OnCounter)
        );
        MethodInfo say = AccessTools.DeclaredMethod(
            typeof(ShopGame),
            nameof(ShopGame.Say),
            [typeof(CustomerAgent), typeof(string), typeof(float)]
        );
        MethodInfo line = AccessTools.DeclaredMethod(
            typeof(CustomerAgent),
            nameof(CustomerAgent.Line),
            [typeof(string), typeof(string), typeof(int), typeof(string)]
        );
        MethodInfo go = AccessTools.DeclaredMethod(typeof(CounterMove), nameof(CounterMove.Go));
        foreach (CodeInstruction instruction in ShimName(incoming))
        {
            if (instruction.Calls(go))
            {
                yield return instruction;
                continue;
            }

            CodeInstruction rewritten = CounterRuntimeHarness
                .ReplaceUnityCalls([instruction])
                .Single();
            if (rewritten.Calls(draw))
                rewritten.ReplaceWithCall(DrawGoods);
            else if (rewritten.Calls(lying))
                rewritten.ReplaceWithCall(Lying);
            else if (rewritten.Calls(tame))
                rewritten.ReplaceWithCall(Tame);
            else if (rewritten.Calls(market))
                rewritten.ReplaceWithCall(MarketPriceOf);
            else if (rewritten.Calls(price))
                rewritten.ReplaceWithCall(PriceOf);
            else if (rewritten.Calls(catalogue))
                rewritten.ReplaceWithCall(CatalogueEntry);
            else if (rewritten.Calls(title))
                rewritten.ReplaceWithCall(Title);
            else if (rewritten.Calls(onCounter))
                rewritten.ReplaceWithCall(OnCounter);
            else if (rewritten.Calls(say))
                rewritten.ReplaceWithCall(Silence);
            else if (rewritten.Calls(line))
                rewritten.ReplaceWithCall(CustomerLine);

            yield return rewritten;
        }
    }

    private static IEnumerable<CodeInstruction> ShimScan(IEnumerable<CodeInstruction> incoming)
    {
        MethodInfo beep = AccessTools.DeclaredMethod(
            typeof(ShopGame),
            nameof(ShopGame.Beep),
            [typeof(Register)]
        );
        foreach (CodeInstruction instruction in CounterRuntimeHarness.ReplaceUnityCalls(incoming))
        {
            if (instruction.Calls(beep))
            {
                instruction.ReplaceWithCall(Beep);
            }

            yield return instruction;
        }
    }

    private static IEnumerable<CodeInstruction> ShimClear(IEnumerable<CodeInstruction> incoming)
    {
        foreach (CodeInstruction instruction in CounterRuntimeHarness.ReplaceUnityCalls(incoming))
        {
            if (instruction.operand is MethodInfo method)
            {
                string? replacement = (method.DeclaringType?.Name, method.Name) switch
                {
                    (nameof(CounterMove), nameof(CounterMove.Stop)) => nameof(
                        CounterRuntimeHarness.InvokeCounterMoveStop
                    ),
                    (nameof(GameUtil), nameof(GameUtil.Kill)) => nameof(DeferredDestroy),
                    (nameof(UnityEngine.Object), nameof(UnityEngine.Object.DestroyImmediate)) =>
                        nameof(DeferredDestroy),
                    (nameof(Register), "get_Drawer") => nameof(ReadDrawer),
                    (nameof(Register), nameof(Register.LowerHand)) => nameof(LowerHand),
                    _ => null,
                };
                if (replacement is not null)
                {
                    Type owner =
                        method.DeclaringType == typeof(CounterMove)
                            ? typeof(CounterRuntimeHarness)
                            : typeof(ScanFromTheFrontCompatibilityTests);
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.DeclaredMethod(owner, replacement);
                }
            }

            yield return instruction;
        }
    }

    private sealed class CheckoutCompatibilityJourney : IDisposable
    {
        private readonly CounterRuntimeHarness _scene = new() { TrackMoveGenerations = true };
        private readonly ExactPatchScope _adapters = new("tests.sftf.adapters");
        private readonly ExactPatchScope _native = new("tests.sftf.native");
        private readonly ExactPatchScope? _foreign;
        private readonly ManagedPatchCompilation _beginCompiled;
        private readonly ManagedPatchCompilation _scanCompiled;
        private readonly ManagedPatchCompilation _clearCompiled;
        private readonly PatchLease? _layout;
        private readonly PatchLease? _tapestry;
        private readonly PatchLease? _visual;
        private readonly List<Product> _products = [];
        private readonly List<GameObject> _objects = [];
        private readonly Dictionary<int, (Vector3 Pos, Quaternion Rot)> _nativeBeginPoses = [];
        private readonly CustomerAgent _customer = FakeUnityObject.CreateLive<CustomerAgent>();

        internal Register Register { get; } =
            (Register)RuntimeHelpers.GetUninitializedObject(typeof(Register));

        internal CheckoutCompatibilityJourney(
            bool installScanFromTheFront,
            bool foreignFirst,
            bool faceCashier
        )
        {
            ConfigureRegisterAndProducts();
            InstallAdapterSeams();
            s_foreign = installScanFromTheFront
                ? new ScanFromTheFrontStub(_scene, faceCashier)
                : null;
            _beginCompiled = new ManagedPatchCompilation(BeginTarget);
            _scanCompiled = new ManagedPatchCompilation(ScanTarget);
            _clearCompiled = new ManagedPatchCompilation(ClearTarget);

            if (installScanFromTheFront && foreignFirst)
            {
                _foreign = InstallForeign();
            }

            _layout = IntersectionJourney.InstallLocal(
                new CounterGoodsLayoutModule(),
                BeginTarget,
                ScanTarget,
                ClearTarget
            );
            _tapestry = IntersectionJourney.InstallLocal(
                new CounterTapestryModule(),
                BeginTarget,
                ScanTarget,
                ClearTarget
            );
            _visual = IntersectionJourney.InstallLocal(
                new VisualRenderingModule(),
                BeginTarget,
                ClearTarget
            );

            if (installScanFromTheFront && !foreignFirst)
            {
                _foreign = InstallForeign();
            }

            _native.Patch(
                BeginTarget,
                transpiler: new HarmonyMethod(
                    typeof(ScanFromTheFrontCompatibilityTests),
                    nameof(ShimBegin)
                )
                {
                    priority = Priority.Last,
                }
            );
            _native.Patch(
                ScanTarget,
                transpiler: new HarmonyMethod(
                    typeof(ScanFromTheFrontCompatibilityTests),
                    nameof(ShimScan)
                )
                {
                    priority = Priority.Last,
                }
            );
            _native.Patch(
                ClearTarget,
                transpiler: new HarmonyMethod(
                    typeof(ScanFromTheFrontCompatibilityTests),
                    nameof(ShimClear)
                )
                {
                    priority = Priority.Last,
                }
            );
        }

        private static ExactPatchScope InstallForeign()
        {
            var scope = new ExactPatchScope(ScanFromTheFrontGuid);
            scope.Patch(
                BeginTarget,
                postfix: new HarmonyMethod(
                    typeof(ScanFromTheFrontCompatibilityTests),
                    nameof(ForeignBeginPostfix)
                )
            );
            scope.Patch(
                ScanTarget,
                postfix: new HarmonyMethod(
                    typeof(ScanFromTheFrontCompatibilityTests),
                    nameof(ForeignScanOnePostfix)
                )
            );
            return scope;
        }

        private void ConfigureRegisterAndProducts()
        {
            var game = FakeUnityObject.CreateLive<ShopGame>();
            game.state = new GameState { catalogue = new Catalogue() };
            FakeUnityObject.SetField(Register, nameof(Register.game), game);
            Register.mat = FakeUnityObject.CreateLive<Station>();
            FakeUnityObject.SetField(Register, nameof(Register.items), new List<CounterItem>());
            FakeUnityObject.SetField(Register, nameof(Register.ChangeHistory), new List<int>());
            FakeUnityObject.SetField(Register, nameof(Register.tenderPile), new List<GameObject>());
            FakeUnityObject.SetField(Register, nameof(Register.changePile), new List<GameObject>());
            AddProduct("priced-manga", ProductFormat.Manga);
            AddProduct("free-doujin", ProductFormat.Doujin);
        }

        private void AddProduct(string id, ProductFormat format)
        {
            (GameObject go, _) = _scene.CreateGameObject();
            Product product = _scene.AddComponent<Product>(go);
            product.format = format;
            product.data = FakeUnityObject.CreateLive<ProductData>();
            product.data.id = id;
            product.data.format = format;
            _scene.AddRenderer(
                go,
                FakeUnityObject.CreateLive<MeshRenderer>(),
                new Bounds(Vector3.zero, CounterIntegrationFixtures.CheckoutSize(format)),
                enabled: true,
                active: true
            );
            _products.Add(product);
            _objects.Add(go);
        }

        private void InstallAdapterSeams()
        {
            var unity = new HarmonyMethod(
                typeof(CounterRuntimeHarness),
                nameof(CounterRuntimeHarness.ReplaceUnityCalls)
            );
            InstallCheckoutAdapterSeams(unity);
            InstallTapestryAdapterSeams(unity);
            _scene.AllowMove = call =>
            {
                int index = _objects.IndexOf(call.Target);
                if (index >= 0 && call.Duration == 0.22f && !_nativeBeginPoses.ContainsKey(index))
                {
                    _nativeBeginPoses[index] = (call.To, call.Rot);
                }

                return true;
            };
        }

        private void InstallCheckoutAdapterSeams(HarmonyMethod unity)
        {
            Type beginClosure = AccessTools.Inner(typeof(Register), "<>c__DisplayClass108_0");
            var names = new HarmonyMethod(
                typeof(ScanFromTheFrontCompatibilityTests),
                nameof(ShimName)
            );
            _adapters.Patch(
                AccessTools.DeclaredMethod(beginClosure, "<Begin>b__0"),
                transpiler: names
            );
            _adapters.Patch(
                AccessTools.DeclaredMethod(beginClosure, "<Begin>b__2"),
                transpiler: names
            );
            _adapters.Patch(
                AccessTools.DeclaredMethod(typeof(CounterMove), nameof(CounterMove.Go)),
                prefix: new HarmonyMethod(
                    typeof(ScanFromTheFrontCompatibilityTests),
                    nameof(GoNative)
                )
            );
            _adapters.Patch(
                AccessTools.DeclaredMethod(typeof(CounterMove), nameof(CounterMove.Stop)),
                prefix: new HarmonyMethod(
                    typeof(ScanFromTheFrontCompatibilityTests),
                    nameof(StopNative)
                )
            );
            _adapters.Patch(
                AccessTools.DeclaredMethod(
                    typeof(CounterMoveAdapter),
                    nameof(CounterMoveAdapter.CaptureMove)
                ),
                transpiler: unity
            );
            _adapters.Patch(
                AccessTools.DeclaredMethod(
                    typeof(CounterMoveAdapter),
                    nameof(CounterMoveAdapter.CaptureMotion)
                ),
                transpiler: unity
            );
            _adapters.Patch(
                AccessTools.DeclaredMethod(typeof(CounterGoodsLayoutModule), "GoAtScan"),
                transpiler: unity
            );
            _adapters.Patch(
                AccessTools.DeclaredMethod(typeof(RegisterGoods), nameof(RegisterGoods.Begin)),
                prefix: new HarmonyMethod(
                    typeof(ScanFromTheFrontCompatibilityTests),
                    nameof(InvokeLayoutBegin)
                )
            );
            _adapters.Patch(
                AccessTools.DeclaredMethod(typeof(RegisterGoods), nameof(RegisterGoods.Clear)),
                prefix: new HarmonyMethod(
                    typeof(ScanFromTheFrontCompatibilityTests),
                    nameof(InvokeLayoutClear)
                )
            );
            _adapters.Patch(
                AccessTools.DeclaredMethod(typeof(RegisterGoods), nameof(RegisterGoods.StopAtScan)),
                prefix: new HarmonyMethod(
                    typeof(ScanFromTheFrontCompatibilityTests),
                    nameof(InvokeLayoutStopAtScan)
                )
            );
            _adapters.Patch(
                AccessTools.DeclaredMethod(typeof(RegisterGoods), nameof(RegisterGoods.Scan)),
                prefix: new HarmonyMethod(
                    typeof(ScanFromTheFrontCompatibilityTests),
                    nameof(InvokeLayoutScan)
                )
            );
        }

        private void InstallTapestryAdapterSeams(HarmonyMethod unity)
        {
            _adapters.Patch(
                AccessTools.DeclaredMethod(
                    typeof(CounterTapestryVisual),
                    nameof(CounterTapestryVisual.TryApplyRolledVisual)
                ),
                prefix: new HarmonyMethod(
                    typeof(ScanFromTheFrontCompatibilityTests),
                    nameof(NoTapestryRoll)
                )
            );
            _adapters.Patch(
                AccessTools.DeclaredMethod(
                    typeof(CounterTapestryVisual),
                    nameof(CounterTapestryVisual.IsStaged)
                ),
                prefix: new HarmonyMethod(
                    typeof(ScanFromTheFrontCompatibilityTests),
                    nameof(NoTapestryRoll)
                )
            );
            _adapters.Patch(
                AccessTools.DeclaredMethod(
                    typeof(CounterTapestryVisual),
                    nameof(CounterTapestryVisual.RestoreUnrolledVisual)
                ),
                prefix: new HarmonyMethod(
                    typeof(ScanFromTheFrontCompatibilityTests),
                    nameof(SkipRestoreRoll)
                )
            );
            _adapters.Patch(
                AccessTools.DeclaredMethod(
                    typeof(TapestryCheckout),
                    nameof(TapestryCheckout.ConfirmBagMotion)
                ),
                transpiler: unity
            );
        }

        internal bool Begin()
        {
            _nativeBeginPoses.Clear();
            return _beginCompiled.GetWrapper<Func<Register, CustomerAgent, List<Product>, bool>>()(
                Register,
                _customer,
                _products
            );
        }

        internal int ScanLine(int line) =>
            _scanCompiled.GetWrapper<Func<Register, CounterItem, bool, int>>()(
                Register,
                Register.items.Single(item => item.line == line),
                true
            );

        internal void Clear() =>
            _clearCompiled.GetWrapper<Action<Register, bool, bool>>()(Register, true, false);

        internal (Vector3 Pos, Quaternion Rot) NativeBeginPose(int index) =>
            _nativeBeginPoses[index];

        internal CounterMove MotionOf(int index) =>
            _scene.GetComponent<CounterMove>(_objects[index])!;

        internal void ClearMoveLog() => _scene.MoveGoCalls.Clear();

        internal IEnumerable<CounterRuntimeHarness.MoveGoCall> BagLaunchesFor(int index) =>
            _scene.MoveGoCalls.Where(call =>
                ReferenceEquals(call.Target, _objects[index]) && call.Duration == 0.32f
            );

        internal bool VerifyWideningActiveWhileYielded()
        {
            using var folder = new TemporaryDirectory();
            var config = new ConfigFile(Path.Combine(folder.Path, "counter.cfg"), false);
            ConfigEntry<bool>? saved = RegisterCounterWidth.Enabled;
            RegisterCounterWidth.Enabled = config.Bind(
                "CounterGoodsLayout",
                "WidenRegisterCounter",
                true
            );
            var afterApply = CounterRuntimeHarness.GetCompiled<Action<Transform, Station, bool>>(
                typeof(RegisterCounterWidth),
                nameof(RegisterCounterWidth.AfterApply),
                [typeof(Transform), typeof(Station), typeof(bool)]
            );
            var restoreAll = CounterRuntimeHarness.GetCompiled<Action>(
                typeof(RegisterCounterWidth),
                nameof(RegisterCounterWidth.RestoreAll),
                []
            );
            try
            {
                (GameObject unitGo, Transform unit) = _scene.CreateGameObject();
                _scene.SetName(unit, "FX_RegisterCounter");
                _scene.SetScene(unitGo, 77);
                (GameObject bodyGo, Transform body) = _scene.CreateGameObject();
                _scene.SetName(body, "FX_RegisterCounter_Body");
                _scene.SetParent(body, unit);
                Mesh originalMesh = _scene.RegisterMesh(CreateTabletopMesh());
                MeshFilter filter = _scene.AddComponent<MeshFilter>(bodyGo);
                MeshCollider collider = _scene.AddComponent<MeshCollider>(bodyGo);
                _scene.SetFilterMesh(filter, originalMesh);
                _scene.SetColliderMesh(collider, originalMesh);
                (GameObject posGo, Transform pos) = _scene.CreateGameObject();
                _scene.SetName(pos, "FX_RegisterCounter_POS.001");
                _scene.SetParent(pos, unit);
                (GameObject matGo, Transform matTransform) = _scene.CreateGameObject(
                    new Vector3(0.225f, 0.9535f, -0.195f)
                );
                _scene.SetName(matTransform, "FX_RegisterCounter_counter_mat");
                _scene.SetParent(matTransform, unit);
                Station mat = _scene.AddComponent<Station>(matGo);
                mat.stationId = "counter_mat";

                afterApply(unit, mat, true);
                Mesh? widened = _scene.GetFilterMesh(filter);
                bool widenedApplied =
                    widened != null
                    && !ReferenceEquals(widened, originalMesh)
                    && MathF.Abs(CounterRuntimeHarness.StubGetPosition(pos).x - 0.145f) < 0.001f;
                restoreAll();
                return widenedApplied
                    && ReferenceEquals(originalMesh, _scene.GetFilterMesh(filter));
            }
            finally
            {
                restoreAll();
                RegisterCounterWidth.Enabled = saved;
            }
        }

        private static CounterRuntimeHarness.StubMeshData CreateTabletopMesh()
        {
            Vector3[] vertices =
            [
                new(-0.82f, -0.33f, 0.95f),
                new(0.82f, -0.33f, 0.95f),
                new(0.82f, 0.31f, 0.95f),
                new(-0.82f, 0.31f, 0.95f),
                new(-0.82f, 0.31f, 0.92f),
                new(0.82f, 0.31f, 0.92f),
                new(0.82f, -0.33f, 0.92f),
                new(-0.82f, -0.33f, 0.92f),
                new(-0.80f, -0.30f, 0f),
                new(0.80f, -0.30f, 0f),
                new(0.80f, -0.30f, 0.92f),
                new(-0.80f, -0.30f, 0.92f),
                new(0.19f, -0.305f, 0.185f),
                new(0.61f, -0.305f, 0.185f),
                new(0.61f, -0.305f, 0.779f),
                new(0.19f, -0.305f, 0.779f),
                new(-0.61f, -0.305f, 0.185f),
                new(-0.19f, -0.305f, 0.185f),
                new(-0.19f, -0.305f, 0.779f),
                new(-0.61f, -0.305f, 0.779f),
                new(-0.45f, 0.05f, 0.72f),
                new(-0.05f, 0.05f, 0.72f),
                new(-0.05f, 0.28f, 0.88f),
                new(-0.45f, 0.28f, 0.88f),
            ];
            Vector3[] normals =
            [
                Vector3.forward,
                Vector3.forward,
                Vector3.forward,
                Vector3.forward,
                Vector3.back,
                Vector3.back,
                Vector3.back,
                Vector3.back,
                Vector3.down,
                Vector3.down,
                Vector3.down,
                Vector3.down,
                Vector3.down,
                Vector3.down,
                Vector3.down,
                Vector3.down,
                Vector3.down,
                Vector3.down,
                Vector3.down,
                Vector3.down,
                Vector3.up,
                Vector3.up,
                Vector3.up,
                Vector3.up,
            ];
            var data = new CounterRuntimeHarness.StubMeshData
            {
                Name = "FX_RegisterCounter_Body",
                IsReadable = true,
                Vertices = vertices,
                Normals = normals,
                SubMeshCount = 5,
                Bounds = new Bounds(
                    new Vector3(0f, 0.475f, 0.475f),
                    new Vector3(1.64f, 0.95f, 0.95f)
                ),
            };
            data.Uvs[0] = Enumerable
                .Repeat(new Vector4(0.5f, 0.5f, 0f, 0f), vertices.Length)
                .ToArray();
            data.Triangles[0] = [0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7];
            data.Triangles[1] = [8, 9, 10, 8, 10, 11];
            data.Triangles[2] = [12, 13, 14, 12, 14, 15];
            data.Triangles[3] = [16, 17, 18, 16, 18, 19];
            data.Triangles[4] = [20, 21, 22, 20, 22, 23];
            return data;
        }

        public void Dispose()
        {
            s_foreign = null;
            _foreign?.Dispose();
            _native.Dispose();
            _visual?.Dispose();
            _tapestry?.Dispose();
            _layout?.Dispose();
            _clearCompiled.Dispose();
            _scanCompiled.Dispose();
            _beginCompiled.Dispose();
            _adapters.Dispose();
            _scene.Dispose();
        }
    }
}
