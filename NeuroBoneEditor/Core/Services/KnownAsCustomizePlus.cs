using System.Reflection;
using System.Reflection.Emit;

namespace NeuroBoneEditor.Core.Services;

/// <summary>
/// Lets other plugins see that the bone changes of Customize+ come from here.
/// Slappy &amp; Grabby puts the face back to the game's own before every expression, so it has to run before us.
/// It takes care of that by itself, but finds Customize+ only by looking for code from an assembly named
/// "CustomizePlus" among the callers. So the game's own render function is called through one small method in an
/// assembly with that name. The method does nothing but pass the call on.
/// </summary>
internal static class KnownAsCustomizePlus
{
    /// <summary>The name other plugins look for.</summary>
    private const string AssemblyName = "CustomizePlus";

    /// <summary>Wraps a render function, so that its caller carries the name. Without luck the function itself comes back.</summary>
    public static Func<nint, nint, nint, int, nint> Wrap(Func<nint, nint, nint, int, nint> render)
    {
        try
        {
            // Collectible, so it goes away together with the plugin.
            var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(AssemblyName), AssemblyBuilderAccess.RunAndCollect);
            var type = assembly.DefineDynamicModule(AssemblyName)
                .DefineType("NeuroBoneEditorRender", TypeAttributes.Public | TypeAttributes.Sealed);

            var function = typeof(Func<nint, nint, nint, int, nint>);
            var field = type.DefineField("Render", function, FieldAttributes.Public);
            var method = type.DefineMethod("Call", MethodAttributes.Public, typeof(nint),
                [typeof(nint), typeof(nint), typeof(nint), typeof(int)]);

            // Never inlined or turned into a jump: then the method would be missing among the callers.
            method.SetImplementationFlags(MethodImplAttributes.NoInlining | MethodImplAttributes.NoOptimization);

            // return this.Render(a1, a2, a3, a4);
            var code = method.GetILGenerator();
            code.Emit(OpCodes.Ldarg_0);
            code.Emit(OpCodes.Ldfld, field);
            code.Emit(OpCodes.Ldarg_1);
            code.Emit(OpCodes.Ldarg_2);
            code.Emit(OpCodes.Ldarg_3);
            code.Emit(OpCodes.Ldarg_S, (byte)4);
            code.Emit(OpCodes.Callvirt, function.GetMethod("Invoke")!);
            code.Emit(OpCodes.Ret);

            var made = type.CreateType();
            var caller = Activator.CreateInstance(made)!;
            made.GetField("Render")!.SetValue(caller, render);
            return made.GetMethod("Call")!.CreateDelegate<Func<nint, nint, nint, int, nint>>(caller);
        }
        catch (Exception)
        {
            // Only the order with other plugins gets lost; the bones themselves work the same.
            return render;
        }
    }
}
