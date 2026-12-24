using System.Runtime.InteropServices;
using System.Diagnostics.CodeAnalysis;

namespace Linkora.Local.Services;

// Freedesktop Secret Service: GNOME Keyring, KDE Wallet, and other compatible providers.
// A locked/missing keyring never falls back to a plaintext token file.
[SuppressMessage("Security", "CA2101:Specify marshaling for P/Invoke string arguments", Justification = "libsecret uses UTF-8; every native string parameter is explicitly LPUTF8Str.")]
internal static class LinuxCredentialStore
{
    private const string Library = "libsecret-1.so.0";
    private static IntPtr Schema() => secret_schema_new("top.linkora.Connect", 0, "account", 0, IntPtr.Zero);

    public static string? Read()
    {
        var schema = Schema();
        try
        {
            var value = secret_password_lookup_sync(schema, IntPtr.Zero, out var error, "account", "desktop", IntPtr.Zero);
            Check(error);
            if (value == IntPtr.Zero) return null;
            try { return Marshal.PtrToStringUTF8(value); }
            finally { secret_password_free(value); }
        }
        finally { secret_schema_unref(schema); }
    }

    public static void Save(string token)
    {
        var schema = Schema();
        try
        {
            var success = secret_password_store_sync(schema, null, "Linkora Connect", token, IntPtr.Zero, out var error, "account", "desktop", IntPtr.Zero);
            Check(error);
            if (!success) throw new InvalidOperationException("Unlock your desktop keyring to save this sign-in.");
        }
        finally { secret_schema_unref(schema); }
    }

    public static void Delete()
    {
        var schema = Schema();
        try { secret_password_clear_sync(schema, IntPtr.Zero, out var error, "account", "desktop", IntPtr.Zero); Check(error); }
        finally { secret_schema_unref(schema); }
    }

    private static void Check(IntPtr error)
    {
        if (error == IntPtr.Zero) return;
        g_error_free(error);
        throw new InvalidOperationException("Your desktop keyring is unavailable or locked. Unlock it and try again.");
    }

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr secret_schema_new([MarshalAs(UnmanagedType.LPUTF8Str)] string name, int flags, [MarshalAs(UnmanagedType.LPUTF8Str)] string attribute, int type, IntPtr end);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern void secret_schema_unref(IntPtr schema);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr secret_password_lookup_sync(IntPtr schema, IntPtr cancellable, out IntPtr error, [MarshalAs(UnmanagedType.LPUTF8Str)] string attribute, [MarshalAs(UnmanagedType.LPUTF8Str)] string value, IntPtr end);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool secret_password_store_sync(IntPtr schema, [MarshalAs(UnmanagedType.LPUTF8Str)] string? collection, [MarshalAs(UnmanagedType.LPUTF8Str)] string label, [MarshalAs(UnmanagedType.LPUTF8Str)] string password, IntPtr cancellable, out IntPtr error, [MarshalAs(UnmanagedType.LPUTF8Str)] string attribute, [MarshalAs(UnmanagedType.LPUTF8Str)] string value, IntPtr end);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool secret_password_clear_sync(IntPtr schema, IntPtr cancellable, out IntPtr error, [MarshalAs(UnmanagedType.LPUTF8Str)] string attribute, [MarshalAs(UnmanagedType.LPUTF8Str)] string value, IntPtr end);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern void secret_password_free(IntPtr password);
    [DllImport("libglib-2.0.so.0", CallingConvention = CallingConvention.Cdecl)] private static extern void g_error_free(IntPtr error);
}
