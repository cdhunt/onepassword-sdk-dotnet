using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace OnePassword.Desktop;

// Sends one message, and returns the response. The tests replace it.
internal interface ITransport
{
    byte[] Send(byte[] message);
}

// Calls the library that the desktop app installs. It has two functions, which onepassword-sdk-go uses in the same way:
//   int32_t op_sdk_ipc_send_message(const uint8_t* msg, size_t len, uint8_t** out, size_t* out_len, size_t* out_cap);
//   void op_sdk_ipc_free_response(uint8_t* buf, size_t len, size_t cap);
internal sealed class DesktopTransport : ITransport
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SendMessage(byte[] message, UIntPtr length, out IntPtr response, out UIntPtr responseLength, out UIntPtr capacity);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void FreeResponse(IntPtr response, UIntPtr length, UIntPtr capacity);

    // The library stays loaded until the process ends, so load it only once
    private static readonly Lazy<DesktopTransport> Shared = new(() => new DesktopTransport(FindLibrary()), System.Threading.LazyThreadSafetyMode.PublicationOnly);

    private readonly SendMessage send;
    private readonly FreeResponse free;

    private DesktopTransport(string path)
    {
        var library = NativeMethods.Load(path);
        send = Marshal.GetDelegateForFunctionPointer<SendMessage>(NativeMethods.GetFunction(library, "op_sdk_ipc_send_message"));
        free = Marshal.GetDelegateForFunctionPointer<FreeResponse>(NativeMethods.GetFunction(library, "op_sdk_ipc_free_response"));
    }

    public static DesktopTransport Instance => Shared.Value;

    public byte[] Send(byte[] message)
    {
        var code = send(message, (UIntPtr)message.Length, out var response, out var length, out var capacity);
        if (code != 0) throw new DesktopAppException(GetErrorMessage(code, RuntimeInformation.IsOSPlatform(OSPlatform.OSX)), code);
        try
        {
            var result = new byte[checked((int)length)];
            if (result.Length > 0) Marshal.Copy(response, result, 0, result.Length);
            return result;
        }
        finally { free(response, length, capacity); }
    }

    internal static string GetErrorMessage(int code, bool isMac)
    {
        const string advice = "Check that the app is running and unlocked, and that Settings > Developer > Integrate with other apps is on.";
        if (code == (isMac ? -3 : -2)) return "Cannot connect to the 1Password app. " + advice;
        if (code == (isMac ? -7 : -5)) return "The 1Password app closed the connection. " + advice;
        return $"The library of the 1Password app failed with code {code}.";
    }

    private static string FindLibrary() => GetLibraryPaths().FirstOrDefault(File.Exists)
        ?? throw new DesktopAppException("The 1Password desktop app was not found. Install version 8 of the app.");

    // The same paths as in onepassword-sdk-go. All are absolute, so no other directory can provide the library.
    private static IEnumerable<string> GetLibraryPaths()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            const string name = "op_sdk_ipc_client.dll";
            var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "1Password");
            yield return Path.Combine(local, name);
            yield return Path.Combine(@"C:\Program Files\1Password\app\8", name);
            yield return Path.Combine(@"C:\Program Files (x86)\1Password\app\8", name);
            yield return Path.Combine(local, @"app\8", name);
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            const string path = "Applications/1Password.app/Contents/Frameworks/libop_sdk_ipc_client.dylib";
            yield return "/" + path;
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), path);
        }
        else
        {
            foreach (var directory in new[] { "/usr/bin/1password", "/opt/1Password", "/snap/bin/1password" })
                yield return directory + "/libop_sdk_ipc_client.so";
        }
    }
}

// .NET Standard 2.0 does not have the class NativeLibrary.
internal static class NativeMethods
{
    private const int Now = 2;
    private const uint SearchLibraryDirectoryAndSystem = 0x100 | 0x800;

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr LoadLibraryExW(string path, IntPtr reserved, uint flags);

    [DllImport("kernel32", CharSet = CharSet.Ansi, ExactSpelling = true, BestFitMapping = false)]
    private static extern IntPtr GetProcAddress(IntPtr library, string name);

    [DllImport("libdl.so.2", EntryPoint = "dlopen")]
    private static extern IntPtr LinuxOpen(string path, int flags);

    [DllImport("libdl.so.2", EntryPoint = "dlsym")]
    private static extern IntPtr LinuxSymbol(IntPtr library, string name);

    [DllImport("libSystem.dylib", EntryPoint = "dlopen")]
    private static extern IntPtr MacOpen(string path, int flags);

    [DllImport("libSystem.dylib", EntryPoint = "dlsym")]
    private static extern IntPtr MacSymbol(IntPtr library, string name);

    private static bool IsWindows => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

    private static bool IsMac => RuntimeInformation.IsOSPlatform(OSPlatform.OSX);

    public static IntPtr Load(string path)
    {
        var library = IsWindows ? LoadLibraryExW(path, IntPtr.Zero, SearchLibraryDirectoryAndSystem)
            : IsMac ? MacOpen(path, Now) : LinuxOpen(path, Now);
        if (library != IntPtr.Zero) return library;
        var reason = IsWindows ? " " + new Win32Exception(Marshal.GetLastWin32Error()).Message : "";
        throw new DesktopAppException($"Cannot load the library of the 1Password app, '{path}'.{reason}");
    }

    public static IntPtr GetFunction(IntPtr library, string name)
    {
        var function = IsWindows ? GetProcAddress(library, name) : IsMac ? MacSymbol(library, name) : LinuxSymbol(library, name);
        return function != IntPtr.Zero ? function
            : throw new DesktopAppException($"The library of the 1Password app does not have the function {name}. Update the app.");
    }
}
