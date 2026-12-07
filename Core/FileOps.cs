using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows;
using CatNook.Native;

namespace CatNook.Core;

/// <summary>Работа с файлами групп. Всё идёт через оболочку Windows (корзина, отмена, прогресс).</summary>
public static class FileOps
{
    public static string UserDesktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    public static string PublicDesktop => Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);

    public static bool SamePath(string? a, string? b) =>
        a != null && b != null &&
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
                      Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
                      StringComparison.OrdinalIgnoreCase);

    public static bool IsOnDesktop(string path)
    {
        var dir = Path.GetDirectoryName(path);
        return SamePath(dir, UserDesktop) || SamePath(dir, PublicDesktop);
    }

    public static bool IsShortcut(string path)
    {
        var ext = Path.GetExtension(path);
        return ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || ext.Equals(".url", StringComparison.OrdinalIgnoreCase);
    }

    static bool IsSameOrInside(string candidateParent, string folder)
    {
        var p = Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidateParent));
        var f = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        return f.Equals(p, StringComparison.OrdinalIgnoreCase) ||
               f.StartsWith(p + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    public static bool Exists(string p) => File.Exists(p) || Directory.Exists(p);

    /// <summary>Что произойдёт при сбросе: для правильного курсора.</summary>
    public static DragDropEffects PredictEffect(string[] paths, string folder, DragDropKeyStates keys)
    {
        var valid = paths.Where(p => Exists(p) && !SamePath(Path.GetDirectoryName(p), folder) && !IsSameOrInside(p, folder)).ToList();
        if (valid.Count == 0) return DragDropEffects.None;
        if (keys.HasFlag(DragDropKeyStates.ControlKey)) return DragDropEffects.Copy;
        if (keys.HasFlag(DragDropKeyStates.ShiftKey) || valid.All(IsOnDesktop)) return DragDropEffects.Move;
        if (valid.All(IsShortcut)) return DragDropEffects.Copy;
        return DragDropEffects.Link;
    }

    /// <summary>
    /// Добавить в группу.
    /// С рабочего стола — перемещаем (он очищается). Из других мест — создаём ярлык.
    /// Shift — всегда переместить, Ctrl — скопировать.
    /// </summary>
    public static void AddToNook(string[] paths, string folder, DragDropKeyStates keys, IntPtr owner)
    {
        bool ctrl = keys.HasFlag(DragDropKeyStates.ControlKey);
        bool shift = keys.HasFlag(DragDropKeyStates.ShiftKey);
        var move = new List<string>();
        var copy = new List<string>();
        var link = new List<string>();

        foreach (var raw in paths)
        {
            var p = raw.Length > 3 ? Path.TrimEndingDirectorySeparator(raw) : raw;
            if (!Exists(p)) continue;
            if (SamePath(Path.GetDirectoryName(p), folder) || IsSameOrInside(p, folder)) continue;

            if (ctrl) copy.Add(p);
            else if (shift || IsOnDesktop(p)) move.Add(p);
            else if (IsShortcut(p)) copy.Add(p);
            else link.Add(p);
        }

        Directory.CreateDirectory(folder);
        if (move.Count > 0) Shell(NativeMethods.FO_MOVE, move, folder, owner);
        if (copy.Count > 0) Shell(NativeMethods.FO_COPY, copy, folder, owner);
        foreach (var p in link)
        {
            try { CreateShortcut(p, folder); }
            catch (Exception ex) { MessageBox.Show($"Не удалось создать ярлык для\n{p}\n\n{ex.Message}", "CatNook"); }
        }
    }

    public static void MoveTo(IEnumerable<string> paths, string targetDir, IntPtr owner)
    {
        var list = paths.Where(Exists).ToList();
        if (list.Count > 0) Shell(NativeMethods.FO_MOVE, list, targetDir, owner);
    }

    /// <summary>Переместить папку точно по пути <paramref name="target"/> (в т.ч. на другой диск).</summary>
    public static bool MoveExact(string source, string target, IntPtr owner)
    {
        var op = new NativeMethods.SHFILEOPSTRUCT
        {
            hwnd = owner,
            wFunc = NativeMethods.FO_MOVE,
            pFrom = source + "\0",
            pTo = target + "\0",
            fFlags = (ushort)(NativeMethods.FOF_ALLOWUNDO | NativeMethods.FOF_NOCONFIRMMKDIR),
        };
        int rc = NativeMethods.SHFileOperation(ref op);
        return rc == 0 && !op.fAnyOperationsAborted && Directory.Exists(target) && !Directory.Exists(source);
    }

    /// <summary>В корзину (Windows сама спросит подтверждение, если оно включено).</summary>
    public static void Recycle(IEnumerable<string> paths, IntPtr owner)
    {
        var list = paths.Where(Exists).ToList();
        if (list.Count > 0) Shell(NativeMethods.FO_DELETE, list, null, owner);
    }

    static void Shell(uint func, List<string> from, string? to, IntPtr owner)
    {
        var op = new NativeMethods.SHFILEOPSTRUCT
        {
            hwnd = owner,
            wFunc = func,
            pFrom = string.Join("\0", from) + "\0",
            pTo = to == null ? null : to + "\0",
            fFlags = (ushort)(NativeMethods.FOF_ALLOWUNDO | NativeMethods.FOF_NOCONFIRMMKDIR |
                              (func == NativeMethods.FO_DELETE ? 0 : NativeMethods.FOF_RENAMEONCOLLISION)),
        };
        NativeMethods.SHFileOperation(ref op);
    }

    public static string UniquePath(string dir, string fileName)
    {
        var candidate = Path.Combine(dir, fileName);
        if (!Exists(candidate)) return candidate;
        var name = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        for (int i = 2; ; i++)
        {
            candidate = Path.Combine(dir, $"{name} ({i}){ext}");
            if (!Exists(candidate)) return candidate;
        }
    }

    public static void CreateShortcut(string target, string folder)
    {
        var name = Path.GetFileName(target);
        if (string.IsNullOrEmpty(name)) name = $"Диск {char.ToUpperInvariant(target[0])}";
        var lnkPath = UniquePath(folder, name + ".lnk");

        var link = (NativeMethods.IShellLinkW)new NativeMethods.CShellLink();
        try
        {
            link.SetPath(target);
            var wd = Directory.Exists(target) ? target : Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(wd)) link.SetWorkingDirectory(wd);
            ((IPersistFile)link).Save(lnkPath, true);
        }
        finally
        {
            Marshal.ReleaseComObject(link);
        }
    }

    public static string SanitizeName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        return string.IsNullOrWhiteSpace(clean) ? "Группа" : clean;
    }
}
