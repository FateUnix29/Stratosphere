using System.Reflection;
using System.Runtime.InteropServices;

namespace Stratosphere.Box3D;


/// <summary>
/// Finds the native Box3D library and checks to make sure it's the same one the bindings are generated against. Just a little verification step.
/// Call <see cref="Load"/> once before touching ANYTHING in <see cref="Box3DNative"/>, kindly!
/// </summary>
public static class Box3DLibrary
{
    private static bool _resolverSet;
    private static readonly object Lock = new();

    /// <summary>
    /// Besides next to the binary and the NuGet layout, where to look for the thing. Obeys STRATOSPHERE_NATIVES.
    /// </summary>
    public static string? ExtraSearchPath { get; set; }
    public static string RuntimeIdentifier =>
        OperatingSystem.IsWindows() ? "win-x64" :
        OperatingSystem.IsLinux() ? "linux-x64" :
        throw new PlatformNotSupportedException("WHAT IS THIS PLATFORM YOU'RE ON??? Only win-x64 and linux-x64 have Box3D builds so far.");

    public static unsafe void Load()
    {
        lock (Lock)
        {
            if (!_resolverSet)
            {
                NativeLibrary.SetDllImportResolver(typeof(Box3DLibrary).Assembly, Resolve);
                _resolverSet = true;
            }
        }

        if (!Box3DNative.b3IsDoublePrecision())
            throw new InvalidOperationException("Box3D was built without BOX3D_DOUBLE_PRECISION, but the bindings are for double precision. Build it again with natives/build.sh.");

        int manifold = Box3DNative.b3GetMaxManifoldPoints();
        if (manifold != Box3DNative.B3_MAX_MANIFOLD_POINTS)
            throw new InvalidOperationException($"Box3D was built with... Uh... B3_MAX_MANIFOLD_POINTS = {manifold}? And our bindings want {Box3DNative.B3_MAX_MANIFOLD_POINTS}. Regenerate the bindings.");

        var problems = Box3DLayout.Check();
        if (problems.Count > 0)
            throw new InvalidOperationException("The Box3D bindings disagree with C layout:\n" + string.Join("\n", problems));
    }

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (name != Box3DNative.LibraryName) return IntPtr.Zero;
        string file = OperatingSystem.IsWindows() ? "box3d.dll" : "libbox3d.so";
        var folders = new List<string>();
        if (ExtraSearchPath != null) folders.Add(ExtraSearchPath);
        if (Environment.GetEnvironmentVariable("STRATOSPHERE_NATIVES") is { Length: > 0 } env) folders.Add(env);
        folders.Add(AppContext.BaseDirectory);
        folders.Add(Path.Combine(AppContext.BaseDirectory, "runtimes", RuntimeIdentifier, "native"));

        foreach (var folder in folders)
        {
            var path = Path.Combine(folder, file);
            if (File.Exists(path) && NativeLibrary.TryLoad(path, out var handle)) return handle;
        }

        return IntPtr.Zero; /* installed systemwide? */
    }
}
