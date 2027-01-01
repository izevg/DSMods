using BepInEx.Configuration;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;

namespace DojinshiShop.ModsBase.Runtime.Hosting;

public interface IModModule
{
    string Id { get; }

    string Description { get; }

    bool DefaultEnabled { get; }

    void Bind(IModConfig config);

    PatchPlan CreatePatchPlan();

    void Activate(TeardownScope scope);
}

public interface IModConfig
{
    ConfigEntry<T> Bind<T>(
        string section,
        string key,
        T defaultValue,
        ConfigDescription description
    );

    ConfigEntry<T> Bind<T>(string section, string key, T defaultValue, string description) =>
        Bind(section, key, defaultValue, new ConfigDescription(description));
}

public sealed class BepInExModConfig(ConfigFile config) : IModConfig
{
    public ConfigEntry<T> Bind<T>(
        string section,
        string key,
        T defaultValue,
        ConfigDescription description
    ) => config.Bind(section, key, defaultValue, description);
}
