using System.Reflection;
using System.Runtime.InteropServices;
using SharpFont;

internal static class FreeTypeLibrary
{
    /* freetype isn't thread safe, keep it on one thread only */
    private static readonly Lazy<Library> Shared = new(Create, LazyThreadSafetyMode.ExecutionAndPublication);

    public static Library Instance => Shared.Value;
    public static string? ExtraSearchPath { get; set; }
    private static bool _resolverSet;

    private static Library Create()
    {
        try
        {
            EnsureResolver();
            return new Library();
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        { throw new InvalidOperationException(MissingAdvice(), e); }
    }

    private static void EnsureResolver()
    {
        if (_resolverSet) return;
        _resolverSet = true;
        try { NativeLibrary.SetDllImportResolver(typeof(Library).Assembly, Resolve); }
        catch (InvalidOperationException) { /* someone beat us to it, and so be it. */ }
    }

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!name.Contains("freetype", StringComparison.OrdinalIgnoreCase)) return IntPtr.Zero;

        var handle = TryLoad(Candidates(), SearchFolders());
        if (handle != IntPtr.Zero) return handle;

        /* Not bundled. Linux, do your thing. */
        if (!OperatingSystem.IsWindows())
            foreach (var file in Candidates())
                if (NativeLibrary.TryLoad(file, out handle)) return handle;

        return IntPtr.Zero; /* .NET take the wheel */
    }

    internal static string[] Candidates() => OperatingSystem.IsWindows() ? new[] { "freetype6.dll" } : new[] { "libfreetype.so.6", "libfreetype.so" };

    internal static List<string> SearchFolders()
    {
        var folders = new List<string>();
        if (ExtraSearchPath != null) folders.Add(ExtraSearchPath);
        if (Environment.GetEnvironmentVariable("STRATOSPHERE_NATIVES") is { Length: > 0 } env) folders.Add(env);
        folders.Add(AppContext.BaseDirectory);
        folders.Add(Path.Combine(AppContext.BaseDirectory, "runtimes", OperatingSystem.IsWindows() ? "win-x64" : "linux-x64", "native"));
        return folders;
    }

    internal static IntPtr TryLoad(IEnumerable<string> files, IEnumerable<string> folders)
    {
        foreach (var folder in folders)
            foreach (var file in files)
            {
                var path = Path.Combine(folder, file);
                if (File.Exists(path) && NativeLibrary.TryLoad(path, out var handle)) return handle;
            }
        return IntPtr.Zero;
    }

    internal static string MissingAdvice()
    {
        if (OperatingSystem.IsWindows())
            return "FreeType could not be loaded due to a missing `freetype6.dll`. It must also be the Space Wizards build of FreeType, not stock. "
            + "Build it with `natives/build.sh freetype win-x64 <stage>` and put runtimes/win-x64/native/freetype6.dll next to the executable, or point STRATOSPHERE_NATIVES at the directory holding it. "
            + "Also, this is entirely Microsoft's fault. Blame them.";

        if (OperatingSystem.IsLinux() || OperatingSystem.IsFreeBSD())
        {
            string returnString = "FreeType could not be loaded because libfreetype.so.6 wasn't found. Install it from your package manager "
            + "(Arch: `freetype2`, Debian-based: `libfreetype6`, Fedora: `freetype`).";

            if (OperatingSystem.IsFreeBSD())
                returnString += "\nLook. I have no idea how Stratosphere ended up running on a FreeBSD system, but your operating system reports itself being FreeBSD. "
                + "Congratulations. That is... Incredibly impressive. I didn't think it would reach systems like this. "
                + "However, this also means I have absolutely no clue if this thing works on FreeBSD, so good luck. Try installing FreeType.";

            return returnString;
        }

        return "FreeType could not be loaded, and nothing has been set up for your platform. Sincerely, how did you make it here? Unless you're a mac user. That might do it. "
        + "Create an issue on our repository stating your platform.";
    }
}
