using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class MonoGameFixture
{
    internal const string CoreModule = "UnityEngine.CoreModule.dll";
    internal const string ImguiModule = "UnityEngine.IMGUIModule.dll";

    internal static void Prepare(string refs, string root)
    {
        // Pinning originals can run game type initializers. Construct inert profiler markers
        // because Unity's implementation requires its native player and a newer Mono span ABI.
        string managed = Path.Combine(refs, "Managed");
        using var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(managed);
        var reader = new ReaderParameters { AssemblyResolver = resolver };
        using var module = ModuleDefinition.ReadModule(Path.Combine(managed, CoreModule), reader);
        TypeDefinition marker = module.GetType("Unity.Profiling.ProfilerMarker");
        MethodDefinition constructor = marker.Methods.Single(method =>
            method.IsConstructor
            && method.Parameters.Count == 1
            && method.Parameters[0].ParameterType.MetadataType == MetadataType.String
        );
        constructor.Body = new MethodBody(constructor);
        ILProcessor il = constructor.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Initobj, marker);
        il.Emit(OpCodes.Ret);

        // Game initializers also read the release flag and compute shader IDs and rotations.
        ReturnInt(module, "UnityEngine.Debug", "get_isDebugBuild", 0);
        ReturnInt(module, "UnityEngine.Shader", "PropertyToID", 0);
        // Card-art compilation reads the system memory size while applying its rewrite.
        ReturnInt(module, "UnityEngine.SystemInfo", "GetPhysicalMemoryMB", 32 * 1024);
        TypeDefinition quaternion = module.GetType("UnityEngine.Quaternion");
        il = ReplaceBody(
            quaternion.Methods.Single(method => method.Name == "Internal_FromEulerRad")
        );
        il.Emit(
            OpCodes.Ldsfld,
            quaternion.Fields.Single(field => field.Name == "identityQuaternion")
        );
        il.Emit(OpCodes.Ret);
        module.Write(Path.Combine(root, CoreModule));

        // HsPadNav creates an event during type initialization.
        using var imgui = ModuleDefinition.ReadModule(Path.Combine(managed, ImguiModule), reader);
        il = ReplaceBody(
            imgui
                .GetType("UnityEngine.Event")
                .Methods.Single(method => method.Name == "Internal_Create")
        );
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Conv_I);
        il.Emit(OpCodes.Ret);
        imgui.Write(Path.Combine(root, ImguiModule));
    }

    private static void ReturnInt(ModuleDefinition module, string type, string name, int value)
    {
        ILProcessor il = ReplaceBody(
            module.GetType(type).Methods.Single(method => method.Name == name)
        );
        il.Emit(OpCodes.Ldc_I4, value);
        il.Emit(OpCodes.Ret);
    }

    private static ILProcessor ReplaceBody(MethodDefinition method)
    {
        method.ImplAttributes &= ~MethodImplAttributes.InternalCall;
        method.Body = new MethodBody(method);
        return method.Body.GetILProcessor();
    }
}
