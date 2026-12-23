using System.Reflection;
using System.Runtime.InteropServices;

namespace VaultTube.Core.Mpv;

/// <summary>Raw bindings for the parts of libmpv (client API and render API) that VaultTube uses.</summary>
internal static class LibMpv
{
    private const string Lib = "mpv";

    // mpv_format
    public const int FormatNone = 0;
    public const int FormatString = 1;
    public const int FormatFlag = 3;
    public const int FormatInt64 = 4;
    public const int FormatDouble = 5;

    // mpv_event_id
    public const int EventNone = 0;
    public const int EventShutdown = 1;
    public const int EventLogMessage = 2;
    public const int EventStartFile = 6;
    public const int EventEndFile = 7;
    public const int EventFileLoaded = 8;
    public const int EventPropertyChange = 22;

    // mpv_end_file_reason
    public const int EndEof = 0;
    public const int EndStop = 2;
    public const int EndQuit = 3;
    public const int EndError = 4;
    public const int EndRedirect = 5;

    // mpv_render_param_type
    public const int RenderApiType = 1;
    public const int RenderOpenGlInitParams = 2;
    public const int RenderOpenGlFbo = 3;
    public const int RenderFlipY = 4;
    public const int RenderSoftwareSize = 17;
    public const int RenderSoftwareFormat = 18;
    public const int RenderSoftwareStride = 19;
    public const int RenderSoftwarePointer = 20;

    [StructLayout(LayoutKind.Sequential)]
    public struct Event
    {
        public int EventId;
        public int Error;
        public ulong ReplyUserdata;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct LogMessageData
    {
        public IntPtr Prefix;
        public IntPtr Level;
        public IntPtr Text;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventProperty
    {
        public IntPtr Name;
        public int Format;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EndFileData
    {
        public int Reason;
        public int Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RenderParam
    {
        public int Type;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct OpenGlInitParams
    {
        public IntPtr GetProcAddress;
        public IntPtr GetProcAddressCtx;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct OpenGlFbo
    {
        public int Fbo;
        public int W;
        public int H;
        public int InternalFormat;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate IntPtr GetProcAddressFn(IntPtr ctx, [MarshalAs(UnmanagedType.LPStr)] string name);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void UpdateFn(IntPtr ctx);

    static LibMpv()
    {
        NativeLibrary.SetDllImportResolver(typeof(LibMpv).Assembly, Resolve);
    }

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? path)
    {
        if (name != Lib) return IntPtr.Zero;

        string[] candidates;
        if (OperatingSystem.IsWindows())
            candidates = ["libmpv-2.dll", "mpv-2.dll", "libmpv.dll", "mpv-1.dll"];
        else if (OperatingSystem.IsMacOS())
            candidates = ["libmpv.2.dylib", "libmpv.dylib", "/opt/homebrew/lib/libmpv.dylib"];
        else
            candidates = ["libmpv.so.2", "libmpv.so.1", "libmpv.so"];

        // A copy bundled in the tools folder wins over the system one.
        foreach (var candidate in candidates)
        {
            var bundled = Path.Combine(AppContext.BaseDirectory, "tools", candidate);
            if (File.Exists(bundled) && NativeLibrary.TryLoad(bundled, out var bundledHandle))
                return bundledHandle;
        }

        foreach (var candidate in candidates)
        {
            if (NativeLibrary.TryLoad(candidate, assembly, path, out var handle))
                return handle;
        }

        return IntPtr.Zero;
    }

    /// <summary>True when libmpv can be loaded on this computer.</summary>
    public static bool IsAvailable()
    {
        try
        {
            _ = mpv_client_api_version();
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return false;
        }
    }

    // libmpv needs the "C" numeric locale or mpv_initialize fails with "Non-C locale detected".
    // "libc" alone only resolves where the development package is installed (Fedora, for one, lacks libc.so),
    // so the real library name is tried first.
    [DllImport("libc.so.6", EntryPoint = "setlocale")]
    private static extern IntPtr setlocaleGlibc(int category, [MarshalAs(UnmanagedType.LPStr)] string locale);

    [DllImport("libc", EntryPoint = "setlocale")]
    private static extern IntPtr setlocaleGeneric(int category, [MarshalAs(UnmanagedType.LPStr)] string locale);

    [DllImport(Lib)]
    public static extern int mpv_request_log_messages(IntPtr ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string minLevel);

    public static void ForceCNumericLocale()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()) return;

        const int LC_NUMERIC = 1; // Linux (glibc) value; macOS uses 4
        var category = OperatingSystem.IsMacOS() ? 4 : LC_NUMERIC;

        try
        {
            if (OperatingSystem.IsLinux())
            {
                setlocaleGlibc(category, "C");
                return;
            }
        }
        catch (Exception)
        {
            // Not glibc (or libc.so.6 isn't reachable): try the generic name.
        }

        try
        {
            setlocaleGeneric(category, "C");
        }
        catch (Exception)
        {
            // If libc can't be reached, libmpv will report the problem itself.
        }
    }

    [DllImport(Lib)] public static extern uint mpv_client_api_version();
    [DllImport(Lib)] public static extern IntPtr mpv_create();
    [DllImport(Lib)] public static extern int mpv_initialize(IntPtr ctx);
    [DllImport(Lib)] public static extern void mpv_terminate_destroy(IntPtr ctx);
    [DllImport(Lib)] public static extern void mpv_wakeup(IntPtr ctx);
    [DllImport(Lib)] public static extern IntPtr mpv_error_string(int error);

    [DllImport(Lib)]
    public static extern int mpv_set_option_string(IntPtr ctx,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string data);

    [DllImport(Lib)]
    public static extern int mpv_set_property_string(IntPtr ctx,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string data);

    [DllImport(Lib)]
    public static extern IntPtr mpv_get_property_string(IntPtr ctx,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(Lib)] public static extern void mpv_free(IntPtr data);

    [DllImport(Lib)]
    public static extern int mpv_command(IntPtr ctx, IntPtr args);

    [DllImport(Lib)]
    public static extern int mpv_observe_property(IntPtr ctx, ulong replyUserdata,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int format);

    [DllImport(Lib)] public static extern IntPtr mpv_wait_event(IntPtr ctx, double timeout);

    [DllImport(Lib)]
    public static extern int mpv_render_context_create(out IntPtr res, IntPtr mpv, IntPtr parameters);

    [DllImport(Lib)]
    public static extern int mpv_render_context_render(IntPtr ctx, IntPtr parameters);

    [DllImport(Lib)] public static extern ulong mpv_render_context_update(IntPtr ctx);
    [DllImport(Lib)] public static extern void mpv_render_context_free(IntPtr ctx);

    [DllImport(Lib)]
    public static extern void mpv_render_context_set_update_callback(IntPtr ctx, UpdateFn? callback, IntPtr callbackCtx);

    public static string ErrorText(int error)
    {
        try
        {
            return Marshal.PtrToStringUTF8(mpv_error_string(error)) ?? "error " + error;
        }
        catch (Exception)
        {
            return "error " + error;
        }
    }

    /// <summary>Runs an mpv command such as ["loadfile", url, "replace"]. Returns mpv's error code (0 = success).</summary>
    public static int Command(IntPtr ctx, params string[] args)
    {
        var array = Marshal.AllocHGlobal(IntPtr.Size * (args.Length + 1));
        var strings = new IntPtr[args.Length];
        try
        {
            for (var i = 0; i < args.Length; i++)
            {
                strings[i] = Marshal.StringToCoTaskMemUTF8(args[i]);
                Marshal.WriteIntPtr(array, i * IntPtr.Size, strings[i]);
            }

            Marshal.WriteIntPtr(array, args.Length * IntPtr.Size, IntPtr.Zero);
            return mpv_command(ctx, array);
        }
        finally
        {
            foreach (var s in strings)
                if (s != IntPtr.Zero) Marshal.FreeCoTaskMem(s);
            Marshal.FreeHGlobal(array);
        }
    }
}
