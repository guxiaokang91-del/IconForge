using System;
using System.Runtime.InteropServices;

namespace IconForge.ShellExt;

[ComVisible(true)]
[Guid(ClsidString)]
[ClassInterface(ClassInterfaceType.None)]
public sealed class CustomIconHandler : IPersistFile, IExtractIconW
{
    public const string ClsidString = "8F4E9A21-6C3B-4D7E-9B12-5A8F0C4E7D11";
    public static readonly Guid HandlerClsid = new(ClsidString);

    private string? _currentFile;
    private string? _resolvedCustomIcon;
    private IExtractIconW? _proxyExtractIcon;

    public int GetClassID(out Guid pClassID)
    {
        pClassID = HandlerClsid;
        return ShellConstants.S_OK;
    }

    public int IsDirty() => ShellConstants.S_FALSE;

    public int Load(string pszFileName, uint dwMode)
    {
        try
        {
            ReleaseProxy();
            _currentFile = pszFileName;
            _resolvedCustomIcon = IconMappingStore.ResolveCustomIcon(pszFileName);

            // If no custom icon is set for this file, check if this extension is proxying an original IconHandler
            if (_resolvedCustomIcon == null && !string.IsNullOrEmpty(pszFileName))
            {
                Guid? originalClsid = IconMappingStore.ResolveProxyHandler(pszFileName);
                if (originalClsid.HasValue && originalClsid.Value != HandlerClsid)
                {
                    TryLoadProxy(originalClsid.Value, pszFileName, dwMode);
                }
            }

            return ShellConstants.S_OK;
        }
        catch
        {
            return ShellConstants.S_OK;
        }
    }

    public int Save(string? pszFileName, bool fRemember) => ShellConstants.E_NOTIMPL;

    public int SaveCompleted(string pszFileName) => ShellConstants.S_OK;

    public int GetCurFile(out string? ppszFileName)
    {
        ppszFileName = _currentFile;
        return ShellConstants.S_OK;
    }

    public int GetIconLocation(
        uint uFlags,
        IntPtr szIconFile,
        int cchMax,
        out int piIndex,
        out uint pwFlags)
    {
        piIndex = 0;
        pwFlags = 0;

        try
        {
            // 1. Custom icon matched!
            if (!string.IsNullOrEmpty(_resolvedCustomIcon))
            {
                if (szIconFile != IntPtr.Zero && cchMax > 1)
                {
                    string path = _resolvedCustomIcon;
                    if (path.Length >= cchMax)
                        path = path[..(cchMax - 1)];

                    char[] chars = path.ToCharArray();
                    Marshal.Copy(chars, 0, szIconFile, chars.Length);
                    Marshal.WriteInt16(szIconFile, chars.Length * 2, 0);
                }

                piIndex = 0;
                pwFlags = ShellConstants.GIL_PERINSTANCE | ShellConstants.GIL_DONTCACHE;
                return ShellConstants.S_OK;
            }

            // 2. Delegate to proxied original IconHandler (e.g., Office / Cloud / special types)
            if (_proxyExtractIcon != null)
            {
                return _proxyExtractIcon.GetIconLocation(uFlags, szIconFile, cchMax, out piIndex, out pwFlags);
            }

            // 3. Fallback to the file class's original DefaultIcon so non-customized files keep their exact icon
            if (!string.IsNullOrEmpty(_currentFile))
            {
                var def = IconMappingStore.ResolveDefaultIconFromRegistry(_currentFile);
                if (def.HasValue)
                {
                    WritePathToBuffer(def.Value.Path, szIconFile, cchMax);
                    piIndex = def.Value.Index;
                    pwFlags = ShellConstants.GIL_PERINSTANCE;
                    return ShellConstants.S_OK;
                }
            }

            // 4. Final fallback: tell Explorer to use default document icon
            return ShellConstants.S_FALSE;
        }
        catch
        {
            return ShellConstants.S_FALSE;
        }
    }

    public int Extract(
        string pszFile,
        uint nIconIndex,
        out IntPtr phiconLarge,
        out IntPtr phiconSmall,
        uint nIconSize)
    {
        phiconLarge = IntPtr.Zero;
        phiconSmall = IntPtr.Zero;

        try
        {
            // If we have a custom icon, return S_FALSE so Explorer extracts directly from our .ico path at exact DPI
            if (!string.IsNullOrEmpty(_resolvedCustomIcon))
            {
                return ShellConstants.S_FALSE;
            }

            // Otherwise delegate to proxy if present
            if (_proxyExtractIcon != null)
            {
                return _proxyExtractIcon.Extract(pszFile, nIconIndex, out phiconLarge, out phiconSmall, nIconSize);
            }

            return ShellConstants.S_FALSE;
        }
        catch
        {
            return ShellConstants.S_FALSE;
        }
    }

    private void TryLoadProxy(Guid clsid, string filePath, uint dwMode)
    {
        try
        {
            Guid iidUnknown = new("00000000-0000-0000-C000-000000000046");
            int hr = CoCreateInstance(ref clsid, IntPtr.Zero, ShellConstants.CLSCTX_INPROC_SERVER, ref iidUnknown, out IntPtr pUnk);
            if (hr != 0 || pUnk == IntPtr.Zero)
                return;

            try
            {
                object obj = Marshal.GetObjectForIUnknown(pUnk);
                if (obj is IPersistFile persistFile && obj is IExtractIconW extractIcon)
                {
                    if (persistFile.Load(filePath, dwMode) == ShellConstants.S_OK)
                    {
                        _proxyExtractIcon = extractIcon;
                    }
                    else
                    {
                        Marshal.ReleaseComObject(obj);
                    }
                }
                else
                {
                    Marshal.ReleaseComObject(obj);
                }
            }
            finally
            {
                Marshal.Release(pUnk);
            }
        }
        catch
        {
            _proxyExtractIcon = null;
        }
    }

    private static void WritePathToBuffer(string path, IntPtr szIconFile, int cchMax)
    {
        if (szIconFile == IntPtr.Zero || cchMax <= 1)
            return;

        if (path.Length >= cchMax)
            path = path[..(cchMax - 1)];

        char[] chars = path.ToCharArray();
        Marshal.Copy(chars, 0, szIconFile, chars.Length);
        Marshal.WriteInt16(szIconFile, chars.Length * 2, 0);
    }

    private void ReleaseProxy()
    {
        if (_proxyExtractIcon != null)
        {
            try { Marshal.ReleaseComObject(_proxyExtractIcon); } catch { }
            _proxyExtractIcon = null;
        }
    }

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(
        ref Guid rclsid,
        IntPtr pUnkOuter,
        uint dwClsContext,
        ref Guid riid,
        out IntPtr ppv);
}
