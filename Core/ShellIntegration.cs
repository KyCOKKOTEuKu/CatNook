using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace CatNook.Core;

/// <summary>
/// Пункт «Группа CatNook» в меню «Создать» рабочего стола и Проводника.
/// Регистрируется свой тип файла *.catnookgroup с ShellNew; созданный Проводником
/// пустой файл CatNook сразу превращает в группу. Всё пишется в HKCU — права администратора не нужны.
/// </summary>
public static class ShellIntegration
{
    public const string Extension = ".catnookgroup";
    const string ProgId = "CatNook.Group";
    public const string MenuText = "Группа CatNook";

    public static void Apply(bool enable)
    {
        try
        {
            using var classes = Registry.CurrentUser.CreateSubKey(@"Software\Classes");
            if (!enable)
            {
                classes.DeleteSubKeyTree(Extension, false);
                classes.DeleteSubKeyTree(ProgId, false);
                ResetNewMenuCache();
                NotifyShell();
                return;
            }

            var exe = Environment.ProcessPath ?? "";
            using (var ext = classes.CreateSubKey(Extension))
            {
                ext.SetValue("", ProgId);
                using (var shellNew = ext.CreateSubKey("ShellNew"))
                {
                    shellNew.SetValue("NullFile", "");
                }
                // Второе допустимое место — под ProgID внутри расширения (так регистрируют Office).
                using var nested = ext.CreateSubKey(ProgId + @"\ShellNew");
                nested.SetValue("NullFile", "");
            }
            using (var prog = classes.CreateSubKey(ProgId))
            {
                prog.SetValue("", MenuText); // этот текст и виден в меню «Создать»
                prog.SetValue("FriendlyTypeName", MenuText);
                using (var icon = prog.CreateSubKey("DefaultIcon")) icon.SetValue("", $"\"{exe}\",0");
                using (var cmd = prog.CreateSubKey(@"shell\open\command")) cmd.SetValue("", $"\"{exe}\" --new-group \"%1\"");
            }
            ResetNewMenuCache();
            NotifyShell();
        }
        catch (Exception ex) { App.Log(ex); }
    }

    /// <summary>
    /// Проводник кэширует список пунктов «Создать» в ветке Discardable (её можно удалять —
    /// она пересобирается сама). Без сброса новый тип может не появиться до перезагрузки.
    /// </summary>
    static void ResetNewMenuCache()
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\Discardable\PostSetup\ShellNew", false);
        }
        catch (Exception ex) { App.Log(ex); }
    }

    public static bool IsGroupFile(string path) =>
        path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHChangeNotify")]
    static extern void SHChangeNotifyPath(int wEventId, uint uFlags, string dwItem1, IntPtr dwItem2);

    /// <summary>
    /// Сообщить Проводнику, что файл удалён, и обновить папку: иначе на рабочем столе
    /// может остаться «призрак» значка, пока не нажмёшь F5.
    /// </summary>
    public static void NotifyDeleted(string path)
    {
        const int SHCNE_DELETE = 0x4, SHCNE_UPDATEDIR = 0x1000;
        const uint SHCNF_PATHW = 0x5, SHCNF_FLUSH = 0x1000;
        try
        {
            SHChangeNotifyPath(SHCNE_DELETE, SHCNF_PATHW | SHCNF_FLUSH, path, IntPtr.Zero);
            var dir = System.IO.Path.GetDirectoryName(path);
            if (dir != null) SHChangeNotifyPath(SHCNE_UPDATEDIR, SHCNF_PATHW | SHCNF_FLUSH, dir, IntPtr.Zero);
        }
        catch (Exception ex) { App.Log(ex); }
    }

    /// <summary>Сообщить Проводнику, что ассоциации файлов изменились (обновит меню «Создать»).</summary>
    static void NotifyShell() => SHChangeNotify(0x08000000 /*SHCNE_ASSOCCHANGED*/, 0, IntPtr.Zero, IntPtr.Zero);
}
