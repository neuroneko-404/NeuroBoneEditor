using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;

namespace NeuroBoneEditor.Core.Helpers;

/// <summary>
/// Makes the code of the plugin ready to run, in the background. .NET otherwise does that when something is used for the first time,
/// and then the game stood still for a quarter of a second when the window was opened.
/// </summary>
public sealed class WarmUp : IDisposable
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    private readonly Thread _thread;
    private volatile bool _stop;

    /// <param name="done">Gets how many methods are ready, and how long that took in ms.</param>
    /// <param name="assemblies">What to make ready, the most important first.</param>
    public WarmUp(Action<int, double> done, params Assembly[] assemblies)
    {
        // Below everything the game does.
        _thread = new Thread(() => Run(done, assemblies)) { IsBackground = true, Priority = ThreadPriority.Lowest, Name = "Neuro warm-up" };
        _thread.Start();
    }

    /// <summary>Goes through all methods one by one, on its own thread. Stops at once when the plugin is unloaded.</summary>
    private void Run(Action<int, double> done, Assembly[] assemblies)
    {
        var started = Stopwatch.GetTimestamp();
        var count = 0;
        foreach (var assembly in assemblies)
        foreach (var type in TypesOf(assembly))
        {
            // What is generic is only known when it is used.
            if (type.ContainsGenericParameters)
                continue;

            foreach (var method in type.GetMethods(All).Cast<MethodBase>().Concat(type.GetConstructors(All)))
            {
                // The plugin must be able to unload right away.
                if (_stop)
                    return;
                if (method.IsAbstract || method.ContainsGenericParameters || (method.Attributes & MethodAttributes.PinvokeImpl) != 0
                 || (method.MethodImplementationFlags & (MethodImplAttributes.InternalCall | MethodImplAttributes.Runtime)) != 0)
                    continue;

                try
                {
                    RuntimeHelpers.PrepareMethod(method.MethodHandle);
                    count++;
                }
                catch (Exception)
                {
                    // It uses something that is not there. Then it is made ready when it is used, as always.
                }
            }
        }

        done(count, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    private static IEnumerable<Type> TypesOf(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.OfType<Type>();
        }
    }

    public void Dispose()
    {
        _stop = true;
        _thread.Join(2000);
    }
}
