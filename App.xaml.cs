using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using CatNook.Core;
using CatNook.Views;
using Microsoft.Win32;

namespace CatNook;

public partial class App : Application
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    Mutex? _mutex;
    TrayIcon? _tray;
    SettingsWindow? _settingsWindow;
    readonly List<NookWindow> _windows = new();

    public AppSettings Settings { get; private set; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Contains("--selftest")) { SelfTest(); return; }
        if (e.Args.Length == 2 && e.Args[0] == "--export-icon")
        {
            // Служебное: сгенерировать значок приложения (используется при сборке).
            NookIcons.WriteIco(e.Args[1], 16, 20, 24, 32, 40, 48, 64, 96, 128, 256);
            Shutdown();
            return;
        }

        _mutex = new Mutex(true, @"Local\CatNook.SingleInstance", out bool first);
        if (!first) { Shutdown(); return; }

        DispatcherUnhandledException += (_, a) => { Log(a.Exception); a.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log(a.ExceptionObject as Exception);

        Settings = SettingsStore.Load();
        // Запоминаем все известные папки хранения (в т.ч. папки уже существующих групп).
        if (Settings.StorageChosen) RegisterRoot(Settings.NooksRoot);
        foreach (var n in Settings.Nooks)
            if (Path.GetDirectoryName(n.FolderPath) is { Length: > 0 } parent) RegisterRoot(parent);
        Save(); // сохранить миграцию настроек и записать паспорта групп
        ApplyTheme();
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        // Первый запуск: пользователь сам выбирает, где хранить группы.
        if (!Settings.StorageChosen)
        {
            if (new WelcomeWindow(this).ShowDialog() != true) { Shutdown(); return; }
            Settings.StorageChosen = true;
            Save();
        }

        Directory.CreateDirectory(Settings.NooksRoot);
        // Находим группы по паспортам во всех известных папках хранения.
        if (RestoreGroups().Count > 0) Save();
        if (Settings.Nooks.Count == 0)
        {
            var wa = SystemParameters.WorkArea;
            AddNookConfig("Мои файлы", wa.Right - 76 - 40, wa.Top + 40);
            Save();
        }

        foreach (var cfg in Settings.Nooks.ToList()) ShowNook(cfg);
        _tray = new TrayIcon(this);
        _started = true;

        // Меню «Создать → Группа CatNook» и превращение созданных файлов в группы.
        ShellIntegration.Apply(Settings.ShellNewMenu);
        _shellNewApplied = Settings.ShellNewMenu;
        StartDesktopWatcher();
        foreach (var f in SafeGroupFiles()) ScheduleGroupFile(f);
    }

    // ------------------------------------------------------------------ «Создать → Группа CatNook»

    FileSystemWatcher? _desktopWatcher;
    readonly HashSet<string> _pendingGroupFiles = new(StringComparer.OrdinalIgnoreCase);

    static IEnumerable<string> SafeGroupFiles()
    {
        try { return Directory.GetFiles(FileOps.UserDesktop, "*" + ShellIntegration.Extension); }
        catch { return Array.Empty<string>(); }
    }

    void StartDesktopWatcher()
    {
        try
        {
            _desktopWatcher = new FileSystemWatcher(FileOps.UserDesktop, "*" + ShellIntegration.Extension)
            {
                NotifyFilter = NotifyFilters.FileName,
                IncludeSubdirectories = false,
            };
            _desktopWatcher.Created += (_, e) => Dispatcher.BeginInvoke(() => ScheduleGroupFile(e.FullPath));
            _desktopWatcher.Renamed += (_, e) => Dispatcher.BeginInvoke(() => ScheduleGroupFile(e.FullPath));
            _desktopWatcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) { Log(ex); }
    }

    /// <summary>
    /// Проводник создаёт файл и сразу открывает поле для его имени. Ждём, пока пользователь
    /// допишет имя (поле закроется), и только тогда превращаем файл в группу с этим именем.
    /// </summary>
    void ScheduleGroupFile(string path)
    {
        if (!_pendingGroupFiles.Add(path)) return;
        var started = DateTime.UtcNow;
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        timer.Tick += (_, _) =>
        {
            if (!File.Exists(path)) { timer.Stop(); _pendingGroupFiles.Remove(path); return; } // переименован/удалён
            if (Native.DesktopIcons.IsRenaming() && DateTime.UtcNow - started < TimeSpan.FromMinutes(5)) return;
            timer.Stop();
            _pendingGroupFiles.Remove(path);
            ConvertGroupFile(path);
        };
        timer.Start();
    }

    void ConvertGroupFile(string path)
    {
        if (!File.Exists(path)) return;
        double s = Native.NativeMethods.Scale;
        // Где Проводник поставил новый «файл» — там и группа; не нашли — у курсора.
        var px = Native.DesktopIcons.GetItemScreenPosition(path);
        var pt = px ?? Native.DesktopIcons.CursorScreenPosition();
        double x = pt.X / s, y = pt.Y / s;
        if (px == null) { x -= 38; y -= 20; }

        // Имя, которое пользователь ввёл в Проводнике; стандартное — спросим уже у себя.
        var name = FileOps.SanitizeName(Path.GetFileNameWithoutExtension(path)).Trim();
        bool isDefault = name.Length == 0 || name.StartsWith(ShellIntegration.MenuText, StringComparison.CurrentCultureIgnoreCase);

        try { File.Delete(path); }
        catch (Exception ex) { Log(ex); return; } // файл занят — попробуем при следующем событии
        ShellIntegration.NotifyDeleted(path);
        // Проводник иногда ещё дорисовывает переименование — повторим чуть позже.
        var again = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        again.Tick += (_, _) => { again.Stop(); ShellIntegration.NotifyDeleted(path); };
        again.Start();

        CreateNook(x, y, isDefault ? null : name);
    }

    bool _started;

    void RegisterRoot(string root)
    {
        try { root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)); }
        catch { return; }
        if (!Settings.KnownRoots.Any(r => FileOps.SamePath(r, root))) Settings.KnownRoots.Add(root);
    }

    /// <summary>
    /// Ищет группы по паспортам (.catnook.json) в текущей и во всех ранее выбранных папках хранения.
    /// Неизвестные группы добавляются, у известных исправляется путь, если их папка переехала.
    /// </summary>
    List<NookConfig> RestoreGroups()
    {
        var added = new List<NookConfig>();
        var roots = new List<string> { Settings.NooksRoot };
        roots.AddRange(Settings.KnownRoots.Where(r => !FileOps.SamePath(r, Settings.NooksRoot)));

        foreach (var root in roots)
        {
            foreach (var found in NookStore.Scan(root))
            {
                var known = Settings.Nooks.FirstOrDefault(n => n.Id == found.Id);
                if (known != null)
                {
                    if (!Directory.Exists(known.FolderPath)) known.FolderPath = found.FolderPath;
                    continue;
                }
                if (Settings.Nooks.Any(n => FileOps.SamePath(n.FolderPath, found.FolderPath))) continue;
                Settings.Nooks.Add(found);
                added.Add(found);
            }
        }
        return added;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_commitTimer is { IsEnabled: true }) CommitSettings(); // не потерять последние изменения
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _tray?.Dispose();
        _tray = null;
        try { _mutex?.ReleaseMutex(); } catch { }
        base.OnExit(e);
    }

    void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (Settings.Theme == AppTheme.System && e.Category == UserPreferenceCategory.General)
            Dispatcher.BeginInvoke(ApplyTheme);
    }

    public void ApplyTheme()
    {
        ThemeManager.Apply(Settings);
        // Fluent-оформление стандартных элементов (меню, кнопки, настройки) под ту же тему.
        // Ставим только при реальной смене: повторная установка пересобирает шаблоны всех
        // элементов, и ползунок в настройках «теряет» мышь посреди перетаскивания.
        var mode = ThemeManager.IsDark ? ThemeMode.Dark : ThemeMode.Light;
        if (ThemeMode != mode) ThemeMode = mode;
    }

    public void Save()
    {
        try { SettingsStore.Save(Settings); }
        catch (Exception ex) { Log(ex); }
        // Паспорт в папке каждой группы — вторая, независимая копия сведений о группе.
        foreach (var n in Settings.Nooks) NookStore.WriteMarker(n);
    }

    public void ApplySettings(bool iconSizeChanged)
    {
        ApplyTheme();
        if (iconSizeChanged) ShellIcons.Clear();
        foreach (var w in _windows) w.ApplySettings(iconSizeChanged);

        // Запись на диск и в реестр — не на каждый шаг ползунка, а когда пользователь остановился.
        _commitTimer ??= CreateCommitTimer();
        _commitTimer.Stop();
        _commitTimer.Start();
    }

    System.Windows.Threading.DispatcherTimer? _commitTimer;

    System.Windows.Threading.DispatcherTimer CreateCommitTimer()
    {
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        t.Tick += (_, _) => CommitSettings();
        return t;
    }

    void CommitSettings()
    {
        if (_commitTimer is { IsEnabled: true }) _commitTimer.Stop();
        else if (_commitTimer == null) return;
        SetAutostart(Settings.StartWithWindows);
        if (_shellNewApplied != Settings.ShellNewMenu)
        {
            ShellIntegration.Apply(Settings.ShellNewMenu);
            _shellNewApplied = Settings.ShellNewMenu;
        }
        Save();
    }

    bool? _shellNewApplied;

    public IEnumerable<NookWindow> SelectedTiles => _windows.Where(w => w.IsTileSelected);

    public void ClearTileSelection()
    {
        foreach (var w in _windows) w.IsTileSelected = false;
    }

    /// <summary>Стоит ли в этой точке значок другой группы (для выравнивания по сетке).</summary>
    public bool IsCellTaken(NookWindow self, double x, double y) =>
        _windows.Any(w => w != self && Math.Abs(w.Config.X - x) < 2 && Math.Abs(w.Config.Y - y) < 2);

    // ------------------------------------------------------------------ группы

    NookWindow ShowNook(NookConfig cfg)
    {
        var w = new NookWindow(this, cfg);
        _windows.Add(w);
        w.Show();
        return w;
    }

    NookConfig AddNookConfig(string name, double x, double y)
    {
        var cfg = new NookConfig
        {
            Name = name,
            FolderPath = UniqueFolder(name),
            X = x,
            Y = y,
        };
        Directory.CreateDirectory(cfg.FolderPath);
        Settings.Nooks.Add(cfg);
        return cfg;
    }

    string UniqueFolder(string name, string? except = null)
    {
        var baseName = FileOps.SanitizeName(name);
        var candidate = Path.Combine(Settings.NooksRoot, baseName);
        for (int i = 2; (Directory.Exists(candidate) || File.Exists(candidate)) && !FileOps.SamePath(candidate, except); i++)
            candidate = Path.Combine(Settings.NooksRoot, $"{baseName} ({i})");
        return candidate;
    }

    public void CreateNook(double x, double y, string? givenName = null)
    {
        var baseName = string.IsNullOrWhiteSpace(givenName) ? "Новая группа" : givenName;
        var name = baseName;
        for (int i = 2; Settings.Nooks.Any(n => n.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase)); i++)
            name = $"{baseName} {i}";
        var cfg = AddNookConfig(name, x, y);
        Save();
        var w = ShowNook(cfg);
        if (givenName == null) w.BeginRename();
    }

    public void CreateNookAtCenter()
    {
        var wa = SystemParameters.WorkArea;
        CreateNook(wa.Left + wa.Width / 2 - 38, wa.Top + wa.Height / 2 - 43);
    }

    public void RenameNook(NookWindow w, string newName)
    {
        var cfg = w.Config;
        if (newName == cfg.Name) return;
        var target = UniqueFolder(newName, cfg.FolderPath);
        if (!FileOps.SamePath(target, cfg.FolderPath))
        {
            w.StopWatching();
            try
            {
                if (Directory.Exists(cfg.FolderPath)) Directory.Move(cfg.FolderPath, target);
                else Directory.CreateDirectory(target);
                cfg.FolderPath = target;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Не удалось переименовать папку группы (возможно, какой-то файл из неё открыт).\n\n{ex.Message}",
                    "CatNook", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            w.StartWatching();
        }
        cfg.Name = newName;
        w.RefreshVisuals();
        w.Reload();
        Save();
    }

    public void DeleteNook(NookWindow w)
    {
        var cfg = w.Config;
        var answer = MessageBox.Show(
            $"Удалить группу «{cfg.Name}»?\n\nВсё её содержимое будет перемещено обратно на рабочий стол.",
            "CatNook", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        w.StopWatching();
        var hwnd = new WindowInteropHelper(w).Handle;
        try
        {
            if (Directory.Exists(cfg.FolderPath))
            {
                // Служебный «паспорт» группы на рабочий стол не переносим — просто удаляем.
                var marker = Path.Combine(cfg.FolderPath, NookStore.MarkerName);
                if (File.Exists(marker))
                {
                    File.SetAttributes(marker, FileAttributes.Normal);
                    File.Delete(marker);
                }
                var entries = Directory.GetFileSystemEntries(cfg.FolderPath);
                if (entries.Length > 0) FileOps.MoveTo(entries, FileOps.UserDesktop, hwnd);
                if (!Directory.EnumerateFileSystemEntries(cfg.FolderPath).Any()) Directory.Delete(cfg.FolderPath);
            }
        }
        catch (Exception ex) { Log(ex); }

        Settings.Nooks.Remove(cfg);
        _windows.Remove(w);
        w.Close();
        Save();
    }

    public void CollapseAll()
    {
        foreach (var w in _windows) w.Collapse();
    }

    public void OpenNooksFolder()
    {
        Directory.CreateDirectory(Settings.NooksRoot);
        Process.Start("explorer.exe", $"\"{Settings.NooksRoot}\"");
    }

    /// <summary>
    /// Сменить папку хранения. По желанию переносит существующие группы туда же
    /// (работает и между дисками); иначе старые группы остаются на месте,
    /// а в новой папке создаются только новые.
    /// </summary>
    /// <returns>true — папка принята (или уже была такой).</returns>
    public bool ChangeStorageRoot(string newRoot, Window owner)
    {
        string full;
        try { full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(newRoot)); }
        catch { return false; }
        if (FileOps.SamePath(full, Settings.NooksRoot))
        {
            try { Directory.CreateDirectory(full); }
            catch { return false; }
            RegisterRoot(full);
            RestoreAndShow(owner);
            Save();
            return true;
        }

        // Нельзя выбрать папку внутри группы — группа начнёт содержать саму себя.
        foreach (var n in Settings.Nooks)
        {
            if (FileOps.SamePath(full, n.FolderPath) ||
                full.StartsWith(Path.TrimEndingDirectorySeparator(n.FolderPath) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(owner, $"Нельзя хранить группы внутри папки группы «{n.Name}». Выберите другую папку.",
                    "CatNook", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
        }

        try { Directory.CreateDirectory(full); }
        catch (Exception ex)
        {
            MessageBox.Show(owner, $"Не удалось открыть или создать папку.\n\n{ex.Message}", "CatNook",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        // Группы, которые уже лежат прямо в новой папке, переносить не нужно.
        var existing = Settings.Nooks
            .Where(n => Directory.Exists(n.FolderPath) && !FileOps.SamePath(Path.GetDirectoryName(n.FolderPath), full))
            .ToList();
        var move = MessageBoxResult.No;
        if (existing.Count > 0)
        {
            move = MessageBox.Show(owner,
                $"Перенести существующие группы ({existing.Count}) вместе с их файлами в новую папку?\n\n" +
                "«Да» — перенести.\n«Нет» — оставить их на старом месте, в новой папке будут только новые группы.",
                "CatNook", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (move == MessageBoxResult.Cancel) return false;
        }

        Settings.StorageRoot = FileOps.SamePath(full, SettingsStore.DefaultNooksRoot) ? "" : full;
        RegisterRoot(full);

        if (move == MessageBoxResult.Yes)
        {
            var failed = new List<string>();
            var hwnd = new WindowInteropHelper(owner).Handle;
            foreach (var cfg in existing)
            {
                // При первом запуске окон групп ещё нет — переносим только папки.
                var w = _windows.FirstOrDefault(x => ReferenceEquals(x.Config, cfg));
                w?.CollapseInstant();
                w?.StopWatching();
                var target = UniqueFolder(cfg.Name);
                if (FileOps.MoveExact(cfg.FolderPath, target, hwnd)) cfg.FolderPath = target;
                else failed.Add(cfg.Name);
                w?.StartWatching();
                w?.Reload();
            }
            if (failed.Count > 0)
                MessageBox.Show(owner,
                    "Не удалось полностью перенести группы:\n" + string.Join("\n", failed) +
                    "\n\nОни остались на старом месте (возможно, какой-то файл был открыт).",
                    "CatNook", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        RestoreAndShow(owner);
        Save();
        return true;
    }

    /// <summary>Ручной поиск групп (кнопка в настройках), при желании — в дополнительной папке.</summary>
    public void RescanGroups(Window owner, string? extraRoot)
    {
        if (extraRoot != null) RegisterRoot(extraRoot);
        int before = Settings.Nooks.Count;
        RestoreAndShow(owner);
        if (Settings.Nooks.Count == before)
            MessageBox.Show(owner, "Новых групп не найдено — все группы уже на месте.", "CatNook",
                MessageBoxButton.OK, MessageBoxImage.Information);
        Save();
    }

    /// <summary>Восстановить группы, найденные в папках хранения, и показать их.</summary>
    void RestoreAndShow(Window owner)
    {
        var restored = RestoreGroups();
        if (_started)
            foreach (var cfg in restored) ShowNook(cfg);
        if (restored.Count > 0)
            MessageBox.Show(owner,
                "Найдены и восстановлены группы:\n" + string.Join("\n", restored.Select(r => "• " + r.Name)),
                "CatNook", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    public void ShowSettings()
    {
        if (_settingsWindow != null)
        {
            _settingsWindow.Activate();
            return;
        }
        _settingsWindow = new SettingsWindow(this);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    public void ExitApp()
    {
        Save();
        foreach (var w in _windows.ToList()) w.Close();
        _windows.Clear();
        _tray?.Dispose();
        _tray = null;
        Shutdown();
    }

    // ------------------------------------------------------------------ служебное

    static void SetAutostart(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
            if (enable && Environment.ProcessPath is { } exe) key.SetValue("CatNook", $"\"{exe}\"");
            else if (key.GetValue("CatNook") != null) key.DeleteValue("CatNook", false);
        }
        catch (Exception ex) { Log(ex); }
    }

    /// <summary>
    /// Диагностика: создаёт и показывает все окна на мгновение, ничего не сохраняя.
    /// Результат — в %APPDATA%\CatNook\selftest.txt. Запуск: CatNook.exe --selftest
    /// </summary>
    void SelfTest()
    {
        var report = new System.Text.StringBuilder();
        Settings = SettingsStore.Load();
        try { ApplyTheme(); report.AppendLine("theme: ok"); }
        catch (Exception ex) { report.AppendLine("theme: " + ex); }

        void Check(string name, Func<Window> make)
        {
            try
            {
                var w = make();
                w.ShowActivated = false;
                w.Show();
                w.UpdateLayout();
                w.Close();
                report.AppendLine(name + ": ok");
            }
            catch (Exception ex) { report.AppendLine(name + ": " + ex); }
        }

        Check("settings", () => new SettingsWindow(this));
        Check("colorpicker", () => new ColorPickerWindow(ThemeManager.DefaultAccent, "test", "test"));
        Check("iconpicker", () => new IconPickerWindow("builtin:folder", true));
        Check("welcome", () => new WelcomeWindow(this));
        Check("nook", () =>
        {
            var tmp = Path.Combine(Path.GetTempPath(), "CatNookSelfTest");
            Directory.CreateDirectory(tmp);
            return new NookWindow(this, new NookConfig { Name = "Тест", FolderPath = tmp, X = 100, Y = 100 });
        });

        Directory.CreateDirectory(SettingsStore.AppDataDir);
        File.WriteAllText(Path.Combine(SettingsStore.AppDataDir, "selftest.txt"), report.ToString());
        Shutdown();
    }

    public static void Log(Exception? ex)
    {
        if (ex == null) return;
        try
        {
            Directory.CreateDirectory(SettingsStore.AppDataDir);
            File.AppendAllText(SettingsStore.LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch { }
    }
}
