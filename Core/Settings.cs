using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CatNook.Core;

public enum AppTheme { System, Dark, Light }

/// <summary>Анимация раскрытия группы.</summary>
public enum OpenAnimation
{
    /// <summary>Полоса выдвигается вбок на N колонок, затем разворачивается вниз (по умолчанию).</summary>
    Slide,
    /// <summary>Сначала вниз одной колонкой, затем вбок.</summary>
    Drop,
    /// <summary>Рост из угла значка.</summary>
    Grow,
    /// <summary>Проявление со сдвигом.</summary>
    Fade,
    /// <summary>Пружинистое появление.</summary>
    Pop,
}

/// <summary>Что показывается на первом этапе двухэтапной анимации.</summary>
public enum FirstStage
{
    /// <summary>Только полоска с названием группы.</summary>
    Header,
    /// <summary>Название и первый ряд файлов.</summary>
    Row,
}

public sealed class NookConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Новая группа";
    public string FolderPath { get; set; } = "";
    /// <summary>Положение значка на экране (DIP).</summary>
    public double X { get; set; }
    public double Y { get; set; }
    /// <summary>"builtin:folder" или "file:C:\...\icon.png".</summary>
    public string Icon { get; set; } = "builtin:folder";
    /// <summary>Перекрашивать свой значок в цвет темы.</summary>
    public bool RecolorIcon { get; set; } = true;
    public bool Locked { get; set; }
}

public sealed class AppSettings
{
    public AppTheme Theme { get; set; } = AppTheme.System;
    public OpenAnimation Animation { get; set; } = OpenAnimation.Slide;
    public int AnimationMs { get; set; } = 650;
    public FirstStage FirstStage { get; set; } = FirstStage.Header;
    /// <summary>Где хранятся папки групп. Пусто — %USERPROFILE%\CatNook.</summary>
    public string StorageRoot { get; set; } = "";
    /// <summary>Пользователь уже выбрал папку хранения (окно первого запуска).</summary>
    public bool StorageChosen { get; set; }
    public int SettingsVersion { get; set; }
    /// <summary>Цвета в формате #RRGGBB; пусто — цвет темы по умолчанию.</summary>
    public string FrameColor { get; set; } = "";        // рамка открытого списка
    public string TileFrameColor { get; set; } = "";    // рамка значка группы
    public string TileOpenColor { get; set; } = "";     // рамка значка, когда группа открыта
    public string BandColor { get; set; } = "";
    public string SelectedColor { get; set; } = "";

    /// <summary>Непрозрачность фона раскрытой группы (0..1).</summary>
    public double PanelOpacity { get; set; } = 0.9;
    /// <summary>Непрозрачность фона значка на рабочем столе (0..1).</summary>
    public double TileOpacity { get; set; } = 0.35;
    /// <summary>Непрозрачность названия, пока мышь не наведена (0 — скрыто, 1 — всегда видно).</summary>
    public double LabelIdleOpacity { get; set; }
    /// <summary>N — сколько файлов в полосе (колонок).</summary>
    public int Columns { get; set; } = 4;

    // Выравнивание значков групп по сетке: шаг = размер значка + расстояние.
    public bool SnapToGrid { get; set; } = false;
    public int GridGapX { get; set; } = 14;
    public int GridGapY { get; set; } = 14;
    /// <summary>N — на сколько файлов разворачивается вниз (строк), дальше — прокрутка.</summary>
    public int Rows { get; set; } = 3;
    public bool AutoClose { get; set; } = true;
    public double AutoCloseSeconds { get; set; } = 3;
    public bool SingleClickOpen { get; set; }
    public int IconSize { get; set; } = 40;
    public bool StartWithWindows { get; set; }
    /// <summary>Пункт «Группа CatNook» в меню «Создать» рабочего стола.</summary>
    public bool ShellNewMenu { get; set; } = true;
    public List<NookConfig> Nooks { get; set; } = new();

    /// <summary>Все папки хранения, которые когда-либо выбирались: в них ищутся группы.</summary>
    public List<string> KnownRoots { get; set; } = new();

    [JsonIgnore]
    public string NooksRoot =>
        string.IsNullOrWhiteSpace(StorageRoot) ? SettingsStore.DefaultNooksRoot : StorageRoot;

    public void Normalize()
    {
        if (SettingsVersion < 2)
        {
            // v1 был слишком быстрым (320 мс).
            if (AnimationMs == 320) AnimationMs = 650;
            SettingsVersion = 2;
        }
        StorageRoot ??= "";
        if (SettingsVersion < 3)
        {
            // v3: значок на рабочем столе стал светлее, название скрыто до наведения.
            TileOpacity = 0.35;
            LabelIdleOpacity = 0;
            if (PanelOpacity <= 0) PanelOpacity = 0.9;
            SettingsVersion = 3;
        }
        PanelOpacity = Math.Clamp(PanelOpacity, 0.1, 1);
        TileOpacity = Math.Clamp(TileOpacity, 0, 1);
        LabelIdleOpacity = Math.Clamp(LabelIdleOpacity, 0, 1);
        Columns = Math.Clamp(Columns, 1, 12);
        GridGapX = Math.Clamp(GridGapX, 0, 200);
        GridGapY = Math.Clamp(GridGapY, 0, 200);
        Rows = Math.Clamp(Rows, 1, 12);
        AnimationMs = Math.Clamp(AnimationMs, 0, 2000);
        AutoCloseSeconds = Math.Clamp(AutoCloseSeconds, 0.5, 120);
        IconSize = Math.Clamp(IconSize, 24, 96);
        Nooks ??= new();
        KnownRoots ??= new();
    }
}

public static class SettingsStore
{
    public static readonly string AppDataDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CatNook");

    public static string SettingsPath => Path.Combine(AppDataDir, "settings.json");
    public static string CustomIconsDir => Path.Combine(AppDataDir, "Icons");
    public static string LogPath => Path.Combine(AppDataDir, "error.log");

    /// <summary>Папка групп по умолчанию: %USERPROFILE%\CatNook\&lt;Имя&gt;.</summary>
    public static readonly string DefaultNooksRoot =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "CatNook");

    static readonly JsonSerializerOptions Opts = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // кириллица читаемым текстом
        Converters = { new JsonStringEnumConverter() },
    };

    public static AppSettings Load()
    {
        AppSettings? s = null;
        try
        {
            if (File.Exists(SettingsPath))
                s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), Opts);
        }
        catch
        {
            try { File.Copy(SettingsPath, SettingsPath + ".broken", true); } catch { }
        }
        s ??= new AppSettings();
        s.Normalize();
        return s;
    }

    public static void Save(AppSettings s)
    {
        Directory.CreateDirectory(AppDataDir);
        // Резервная копия предыдущей версии — на случай ошибки или неудачного выбора.
        try { if (File.Exists(SettingsPath)) File.Copy(SettingsPath, SettingsPath + ".bak", true); } catch { }
        var tmp = SettingsPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(s, Opts));
        File.Move(tmp, SettingsPath, true);
    }
}
