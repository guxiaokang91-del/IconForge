using System;
using System.Runtime.InteropServices;

namespace IconForge.ShellExt;

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("0000010c-0000-0000-C000-000000000046")]
public interface IPersist
{
    [PreserveSig]
    int GetClassID(out Guid pClassID);
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("0000010b-0000-0000-C000-000000000046")]
public interface IPersistFile : IPersist
{
    [PreserveSig]
    new int GetClassID(out Guid pClassID);

    [PreserveSig]
    int IsDirty();

    [PreserveSig]
    int Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);

    [PreserveSig]
    int Save([MarshalAs(UnmanagedType.LPWStr)] string? pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);

    [PreserveSig]
    int SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);

    [PreserveSig]
    int GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string? ppszFileName);
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("000214fa-0000-0000-c000-000000000046")]
public interface IExtractIconW
{
    [PreserveSig]
    int GetIconLocation(
        uint uFlags,
        IntPtr szIconFile,
        int cchMax,
        out int piIndex,
        out uint pwFlags);

    [PreserveSig]
    int Extract(
        [MarshalAs(UnmanagedType.LPWStr)] string pszFile,
        uint nIconIndex,
        out IntPtr phiconLarge,
        out IntPtr phiconSmall,
        uint nIconSize);
}

internal static class ShellConstants
{
    public const int S_OK = 0;
    public const int S_FALSE = 1;
    public const int E_NOTIMPL = unchecked((int)0x80004001);
    public const int E_FAIL = unchecked((int)0x80004005);

    public const uint GIL_SIMULATEDOC = 0x0001;
    public const uint GIL_PERINSTANCE = 0x0002;
    public const uint GIL_PERCLASS = 0x0004;
    public const uint GIL_NOTFILENAME = 0x0008;
    public const uint GIL_DONTCACHE = 0x0010;
    public const uint GIL_DEFAULTICON = 0x0020;

    public const uint CLSCTX_INPROC_SERVER = 1;
}
