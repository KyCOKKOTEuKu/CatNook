using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using CatNook.Native;

namespace CatNook.Core;

/// <summary>Значок в трее на чистом Win32 (без WinForms — меньше памяти).</summary>
public sealed class TrayIcon : IDisposable
{
    const int WM_TRAY = 0x8001; // WM_APP + 1
    const int WM_LBUTTONUP = 0x0202, WM_LBUTTONDBLCLK = 0x0203, WM_RBUTTONUP = 0x0205;

    readonly App _app;
    readonly HwndSource _src;
    readonly uint _taskbarCreated;
    readonly IntPtr _hIcon;

    public TrayIcon(App app)
    {
        _app = app;
        _src = new HwndSource(new HwndSourceParameters("CatNookTray") { Width = 0, Height = 0, WindowStyle = 0 });
        _src.AddHook(WndProc);
        _taskbarCreated = NativeMethods.RegisterWindowMessage("TaskbarCreated");

        int size = NativeMethods.GetSystemMetrics(49 /*SM_CXSMICON*/);
        if (size <= 0) size = 16;
        _hIcon = NookIcons.CreateAppHIcon(size);
        Add();
    }

    NativeMethods.NOTIFYICONDATA Data() => new()
    {
        cbSize = Marshal.SizeOf<NativeMethods.NOTIFYICONDATA>(),
        hWnd = _src.Handle,
        uID = 1,
        uFlags = NativeMethods.NIF_MESSAGE | NativeMethods.NIF_ICON | NativeMethods.NIF_TIP,
        uCallbackMessage = WM_TRAY,
        hIcon = _hIcon,
        szTip = "CatNook",
        szInfo = "",
        szInfoTitle = "",
    };

    void Add()
    {
        var d = Data();
        NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_ADD, ref d);
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_TRAY)
        {
            int m = (int)((long)lParam & 0xFFFF);
            if (m == WM_RBUTTONUP || m == WM_LBUTTONUP) ShowMenu();
            else if (m == WM_LBUTTONDBLCLK) _app.ShowSettings();
            handled = true;
        }
        else if (_taskbarCreated != 0 && msg == (int)_taskbarCreated)
        {
            Add(); // Проводник перезапустился — вернуть значок.
        }
        return IntPtr.Zero;
    }

    void ShowMenu()
    {
        var cm = new ContextMenu { Placement = PlacementMode.MousePoint };
        cm.Items.Add(Item("Новая группа", _app.CreateNookAtCenter));
        cm.Items.Add(Item("Свернуть все группы", _app.CollapseAll));
        cm.Items.Add(Item("Настройки…", _app.ShowSettings));
        cm.Items.Add(Item("Папка групп", _app.OpenNooksFolder));
        cm.Items.Add(new Separator());
        cm.Items.Add(Item("Выход", _app.ExitApp));
        cm.Opened += (_, _) =>
        {
            // Чтобы меню закрывалось по щелчку мимо — его окно должно стать активным.
            if (PresentationSource.FromVisual(cm) is HwndSource s) NativeMethods.SetForegroundWindow(s.Handle);
        };
        cm.IsOpen = true;
    }

    static MenuItem Item(string header, Action act)
    {
        var m = new MenuItem { Header = header };
        m.Click += (_, _) => act();
        return m;
    }

    public void Dispose()
    {
        var d = Data();
        NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_DELETE, ref d);
        NativeMethods.DestroyIcon(_hIcon);
        _src.Dispose();
    }
}
