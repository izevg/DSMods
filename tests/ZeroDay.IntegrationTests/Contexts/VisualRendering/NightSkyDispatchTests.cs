using System;
using System.IO;
using System.Reflection;
using BepInEx.Configuration;
using DojinshiShop.ModsBase.TestKit.Fixtures;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.VisualRendering;
using HarmonyLib;
using Hshop;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Utils;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class NightSkyDispatchTests
{
    private const int Exposure = 1;
    private const int Hdri = 2;
    private static float s_exposure;
    private static float s_hdri;
    private static Texture? s_texture;

    [Fact]
    public void NightCorrectionConsumesTheShippingSkyPropertiesAndRestoresTheClonedMaterial()
    {
        using var folder = new TemporaryDirectory();
        var config = new ConfigFile(Path.Combine(folder.Path, "sky.cfg"), false);
        ConfigEntry<bool>? saved = VisualRenderingModule.DarkenSky;
        VisualRenderingModule.DarkenSky = config.Bind("VisualRendering", "DarkenNightSky", true);
        Material sky = FakeUnityObject.CreateLive<Material>();
        s_texture = FakeUnityObject.CreateLive<Texture2D>();

        var shippingApply = Compile<Action<Material, HsDaylight.Palette, float>>(
            typeof(HsDaylight),
            nameof(HsDaylight.ApplySky)
        );
        var darken = Compile<Action<Material, Material?, float>>(
            typeof(NightSkyPatch),
            nameof(NightSkyPatch.ApplySky)
        );
        var restore = Compile<Action>(typeof(NightSkyPatch), nameof(NightSkyPatch.Restore));
        try
        {
            var palette = new HsDaylight.Palette { hdri = 0.8f };
            shippingApply(sky, palette, 15f);
            Assert.Equal((1f, 0.8f), (s_exposure, s_hdri));
            darken(sky, sky, 1230f);
            Assert.Equal((1f, 0.8f), (s_exposure, s_hdri));
            darken(sky, null, 1230f);
            Assert.Equal(0.16f, s_exposure, precision: 5);
            Assert.Equal(0.08f, s_hdri, precision: 5);

            restore();

            Assert.Equal((1f, 0.8f), (s_exposure, s_hdri));
        }
        finally
        {
            restore();
            s_texture = null;
            VisualRenderingModule.DarkenSky = saved;
        }
    }

    private static T Compile<T>(Type type, string method)
        where T : Delegate =>
        PatchedMethodCompiler.Compile<T>(AccessTools.DeclaredMethod(type, method), StubMaterialApi);

    private static void StubMaterialApi(DynamicMethodDefinition definition)
    {
        foreach (Instruction instruction in definition.Definition.Body.Instructions)
        {
            if (instruction.Operand is FieldReference { DeclaringType.Name: "Properties" } field)
            {
                instruction.OpCode = OpCodes.Ldc_I4;
                instruction.Operand = field.Name switch
                {
                    "Exposure" => Exposure,
                    "Hdri" => Hdri,
                    "MainTexture" => 3,
                    _ => throw new InvalidOperationException(field.Name),
                };
            }
            else if (
                instruction.Operand is MethodReference
                {
                    DeclaringType.Name: nameof(Material)
                } method
            )
            {
                MethodInfo replacement = AccessTools.DeclaredMethod(
                    typeof(NightSkyDispatchTests),
                    Stub(method)
                );
                instruction.OpCode = OpCodes.Call;
                instruction.Operand = definition.Module.ImportReference(replacement);
            }
        }
    }

    private static string Stub(MethodReference method) =>
        method.Name switch
        {
            nameof(Material.SetColor) => nameof(SetColor),
            nameof(Material.SetFloat) => method.Parameters[0].ParameterType.Name is nameof(String)
                ? nameof(SetNamedFloat)
                : nameof(SetFloat),
            nameof(Material.GetFloat) => nameof(GetFloat),
            nameof(Material.GetTexture) => method.Parameters[0].ParameterType.Name is nameof(String)
                ? nameof(GetNamedTexture)
                : nameof(GetTexture),
            nameof(Material.HasProperty) => nameof(HasProperty),
            _ => throw new InvalidOperationException(method.Name),
        };

    private static void SetColor(Material material, string name, Color color)
    {
        _ = material;
        _ = name;
        _ = color;
    }

    private static void SetNamedFloat(Material material, string name, float value)
    {
        int id = name switch
        {
            "_Exposure" => Exposure,
            "_HdriAmount" => Hdri,
            _ => 0,
        };
        SetFloat(material, id, value);
    }

    private static void SetFloat(Material _, int id, float value)
    {
        if (id == Exposure)
        {
            s_exposure = value;
        }
        else if (id == Hdri)
        {
            s_hdri = value;
        }
    }

    private static float GetFloat(Material _, int id) => id == Exposure ? s_exposure : s_hdri;

    private static bool HasProperty(Material _, int id) => id is Exposure or Hdri;

    private static Texture? GetNamedTexture(Material _, string name) =>
        name is "_MainTex" ? s_texture : null;

    private static Texture? GetTexture(Material _, int id) => id == 3 ? s_texture : null;
}
