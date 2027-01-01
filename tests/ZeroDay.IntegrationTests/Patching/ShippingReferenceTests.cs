using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using Hshop.Game;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

public sealed class ShippingReferenceTests
{
    [Fact]
    public void PublicizedCompilationAccessesThePrivateFieldOnTheLockedUnmodifiedGameAssembly()
    {
        var mode = (RegisterMode)RuntimeHelpers.GetUninitializedObject(typeof(RegisterMode));
        var register = (Register)RuntimeHelpers.GetUninitializedObject(typeof(Register));
        Assembly shipping = typeof(RegisterMode).Assembly;
        string output = Path.Combine(AppContext.BaseDirectory, "Hshop.Game.dll");
        JsonElement locked = ReadLockedGameAssembly();

        mode.till = register;

        Assert.Same(register, mode.till);
        Assert.True(
            typeof(RegisterMode)
                .GetField("till", BindingFlags.NonPublic | BindingFlags.Instance)
                ?.IsPrivate
        );
        Assert.Equal(output, shipping.Location);
        Assert.Equal(locked.GetProperty("mvid").GetGuid(), shipping.ManifestModule.ModuleVersionId);
        using FileStream binary = File.OpenRead(output);
        Assert.Equal(
            locked.GetProperty("sha256").GetString(),
            Convert.ToHexString(SHA256.HashData(binary)),
            ignoreCase: true
        );
    }

    private static JsonElement ReadLockedGameAssembly()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string path = Path.Combine(dir.FullName, "build", "shipping-refs.lock.json");
            if (File.Exists(path))
            {
                using var document = JsonDocument.Parse(File.ReadAllText(path));
                return document
                    .RootElement.GetProperty("files")
                    .EnumerateArray()
                    .Single(entry =>
                        string.Equals(
                            entry.GetProperty("path").GetString(),
                            "Managed/Hshop.Game.dll",
                            StringComparison.Ordinal
                        )
                    )
                    .Clone();
            }
        }

        throw new FileNotFoundException(
            "Could not locate the shipping-reference lock from the test output."
        );
    }
}
