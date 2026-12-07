using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace CatNook.Native;

/// <summary>
/// Положение значка на рабочем столе (через представление рабочего стола в Проводнике:
/// ShellWindows → IShellBrowser → IFolderView). Нужно, чтобы группа из меню
/// «Создать» появлялась ровно там, где пользователь щёлкнул.
/// </summary>
internal static class DesktopIcons
{
    [ComImport, Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")]
    class ShellWindowsClass { }

    // Дуальный интерфейс: важен порядок методов (слоты vtable). Неиспользуемые — заглушки.
    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    interface IShellWindows
    {
        int Count { get; }
        void Item();
        void _NewEnum();
        void Register();
        void RegisterPending();
        void Revoke();
        void OnNavigate();
        void OnActivated();
        [return: MarshalAs(UnmanagedType.IDispatch)]
        object FindWindowSW([In, MarshalAs(UnmanagedType.Struct)] ref object pvarLoc,
                            [In, MarshalAs(UnmanagedType.Struct)] ref object pvarLocRoot,
                            int swClass, out int pHwnd, int swfwOptions);
    }

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IServiceProvider
    {
        [PreserveSig]
        int QueryService(ref Guid guidService, ref Guid riid, out IntPtr ppvObject);
    }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellBrowser
    {
        void GetWindow();
        void ContextSensitiveHelp();
        void InsertMenusSB();
        void SetMenuSB();
        void RemoveMenusSB();
        void SetStatusTextSB();
        void EnableModelessSB();
        void TranslateAcceleratorSB();
        void BrowseObject();
        void GetViewStateStream();
        void GetControlWindow();
        void SendControlMsg();
        [PreserveSig] int QueryActiveShellView(out IntPtr ppshv);
    }

    [ComImport, Guid("CDE725B0-CCC9-4519-917E-325D72FAB4CE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFolderView
    {
        void GetCurrentViewMode();
        void SetCurrentViewMode();
        void GetFolder();
        [PreserveSig] int Item(int iItemIndex, out IntPtr ppidl);
        [PreserveSig] int ItemCount(uint uFlags, out int pcItems);
        void Items();
        void GetSelectionMarkedItem();
        void GetFocusedItem();
        [PreserveSig] int GetItemPosition(IntPtr pidl, out NativeMethods.POINT ppt);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHGetNameFromIDList(IntPtr pidl, uint sigdnName, out IntPtr ppszName);

    [DllImport("user32.dll")]
    static extern bool ClientToScreen(IntPtr hWnd, ref NativeMethods.POINT lpPoint);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? title);

    /// <summary>SysListView32 рабочего стола: живёт под Progman или под одним из WorkerW.</summary>
    static IntPtr FindDesktopListView()
    {
        var progman = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Progman", null);
        var defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        var worker = IntPtr.Zero;
        while (defView == IntPtr.Zero && (worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null)) != IntPtr.Zero)
            defView = FindWindowEx(worker, IntPtr.Zero, "SHELLDLL_DefView", null);
        return defView == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
    }

    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    /// <summary>Идёт ли сейчас переименование значка на рабочем столе (открыто поле ввода имени).</summary>
    public static bool IsRenaming()
    {
        var lv = FindDesktopListView();
        if (lv == IntPtr.Zero) return false;
        const int LVM_GETEDITCONTROL = 0x1018;
        return SendMessage(lv, LVM_GETEDITCONTROL, IntPtr.Zero, IntPtr.Zero) != IntPtr.Zero
            || FindWindowEx(lv, IntPtr.Zero, "Edit", null) != IntPtr.Zero;
    }

    [DllImport("user32.dll")]
    static extern bool GetCursorPos(out NativeMethods.POINT lpPoint);

    const int SWC_DESKTOP = 8, SWFO_NEEDDISPATCH = 1, SVGIO_ALLVIEW = 2;
    const uint SIGDN_FILESYSPATH = 0x80058000;
    static readonly Guid SID_STopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
    static readonly Guid IID_IShellBrowser = new("000214E2-0000-0000-C000-000000000046");

    /// <summary>Левый верхний угол значка файла на рабочем столе, в экранных пикселях; null — не нашли.</summary>
    public static Point? GetItemScreenPosition(string filePath)
    {
        object? windows = null, disp = null, browser = null, view = null;
        try
        {
            windows = new ShellWindowsClass();
            object loc = 0 /*CSIDL_DESKTOP*/;
            object root = null!; // VT_EMPTY
            disp = ((IShellWindows)windows).FindWindowSW(ref loc, ref root, SWC_DESKTOP, out _, SWFO_NEEDDISPATCH);
            if (disp is not IServiceProvider sp) return null;

            Guid sid = SID_STopLevelBrowser, iid = IID_IShellBrowser;
            if (sp.QueryService(ref sid, ref iid, out var pBrowser) != 0 || pBrowser == IntPtr.Zero) return null;
            browser = Marshal.GetObjectForIUnknown(pBrowser);
            Marshal.Release(pBrowser);

            if (((IShellBrowser)browser).QueryActiveShellView(out var pView) != 0 || pView == IntPtr.Zero) return null;
            view = Marshal.GetObjectForIUnknown(pView);
            Marshal.Release(pView);

            var fv = (IFolderView)view;
            // Координаты GetItemPosition — в клиентской области списка значков рабочего стола.
            var viewHwnd = FindDesktopListView();
            if (fv.ItemCount(SVGIO_ALLVIEW, out int count) != 0) return null;

            for (int i = 0; i < count; i++)
            {
                if (fv.Item(i, out var pidl) != 0 || pidl == IntPtr.Zero) continue;
                try
                {
                    // У рабочего стола дочерний PIDL одновременно абсолютный — получаем полный путь.
                    if (SHGetNameFromIDList(pidl, SIGDN_FILESYSPATH, out var pName) != 0) continue;
                    var name = Marshal.PtrToStringUni(pName);
                    Marshal.FreeCoTaskMem(pName);
                    if (!string.Equals(Path.GetFullPath(name ?? ""), Path.GetFullPath(filePath), StringComparison.OrdinalIgnoreCase)) continue;

                    if (fv.GetItemPosition(pidl, out var pt) != 0) return null;
                    if (viewHwnd != IntPtr.Zero) ClientToScreen(viewHwnd, ref pt);
                    return new Point(pt.X, pt.Y);
                }
                finally { Marshal.FreeCoTaskMem(pidl); }
            }
            return null;
        }
        catch (Exception ex)
        {
            CatNook.App.Log(ex);
            return null;
        }
        finally
        {
            foreach (var o in new[] { view, browser, disp, windows })
                if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o);
        }
    }

    public static Point CursorScreenPosition()
    {
        GetCursorPos(out var p);
        return new Point(p.X, p.Y);
    }
}
