using System;
using System.Collections.Generic;
using System.Windows.Media;

namespace CatNook.Core;

/// <summary>
/// Встроенный монохромный набор значков (24×24, векторный).
/// Цвет задаётся темой: белый в тёмной, чёрный в светлой.
/// </summary>
public static class BuiltinIcons
{
    public sealed record Entry(string Key, string Title, string Data);

    public static readonly IReadOnlyList<Entry> All = new Entry[]
    {
        new("folder",    "Папка",        "M2,6 A2,2 0 0 1 4,4 H9 L11,6 H20 A2,2 0 0 1 22,8 V18 A2,2 0 0 1 20,20 H4 A2,2 0 0 1 2,18 Z"),
        new("cat",       "Кот",          "M4,3 L9,8 H15 L20,3 V13 A8,8 0 0 1 4,13 Z M7.6,12.5 A1.4,1.4 0 1 0 10.4,12.5 A1.4,1.4 0 1 0 7.6,12.5 Z M13.6,12.5 A1.4,1.4 0 1 0 16.4,12.5 A1.4,1.4 0 1 0 13.6,12.5 Z M11,15.5 H13 L12,16.8 Z"),
        new("star",      "Избранное",    "M12,17.27L18.18,21L16.54,13.97L22,9.24L14.81,8.62L12,2L9.19,8.62L2,9.24L7.45,13.97L5.82,21L12,17.27Z"),
        new("heart",     "Любимое",      "M12,21.35L10.55,20.03C5.4,15.36 2,12.27 2,8.5C2,5.41 4.42,3 7.5,3C9.24,3 10.91,3.81 12,5.08C13.09,3.81 14.76,3 16.5,3C19.58,3 22,5.41 22,8.5C22,12.27 18.6,15.36 13.45,20.03L12,21.35Z"),
        new("home",      "Дом",          "M10,20V14H14V20H19V12H22L12,3L2,12H5V20H10Z"),
        new("gamepad",   "Игры",         "M7,6 H17 A5,5 0 0 1 22,11 V15 A3,3 0 0 1 16.8,17 L15,15 H9 L7.2,17 A3,3 0 0 1 2,15 V11 A5,5 0 0 1 7,6 Z M5.5,10 H7 V8.5 H8.5 V10 H10 V11.5 H8.5 V13 H7 V11.5 H5.5 Z M15.3,9.5 A1.2,1.2 0 1 0 17.7,9.5 A1.2,1.2 0 1 0 15.3,9.5 Z M16.8,12.3 A1.2,1.2 0 1 0 19.2,12.3 A1.2,1.2 0 1 0 16.8,12.3 Z"),
        new("music",     "Музыка",       "M12,3V13.55C11.41,13.21 10.73,13 10,13A4,4 0 0,0 6,17A4,4 0 0,0 10,21A4,4 0 0,0 14,17V7H18V3H12Z"),
        new("video",     "Видео",        "M17,10.5V7A1,1 0 0,0 16,6H4A1,1 0 0,0 3,7V17A1,1 0 0,0 4,18H16A1,1 0 0,0 17,17V13.5L21,17.5V6.5L17,10.5Z"),
        new("image",     "Изображения",  "M8.5,13.5L11,16.5L14.5,12L19,18H5M21,19V5C21,3.89 20.1,3 19,3H5A2,2 0 0,0 3,5V19A2,2 0 0,0 5,21H19A2,2 0 0,0 21,19Z"),
        new("camera",    "Фото",         "M4,6 H7.5 L9,4 H15 L16.5,6 H20 A2,2 0 0 1 22,8 V18 A2,2 0 0 1 20,20 H4 A2,2 0 0 1 2,18 V8 A2,2 0 0 1 4,6 Z M12,9 A4,4 0 1 0 12,17 A4,4 0 1 0 12,9 Z M12,11 A2,2 0 1 0 12,15 A2,2 0 1 0 12,11 Z"),
        new("document",  "Документы",    "M14,2H6A2,2 0 0,0 4,4V20A2,2 0 0,0 6,22H18A2,2 0 0,0 20,20V8L14,2M13,9V3.5L18.5,9H13Z"),
        new("download",  "Загрузки",     "M5,20H19V18H5M19,9H15V3H9V9H5L12,16L19,9Z"),
        new("code",      "Код",          "M14.6,16.6L19.2,12L14.6,7.4L16,6L22,12L16,18L14.6,16.6M9.4,16.6L4.8,12L9.4,7.4L8,6L2,12L8,18L9.4,16.6Z"),
        new("tune",      "Настройки",    "F1 M3,6 H21 V8 H3 Z M3,11 H21 V13 H3 Z M3,16 H21 V18 H3 Z M4.5,7 A2.5,2.5 0 1 1 9.5,7 A2.5,2.5 0 1 1 4.5,7 Z M12.5,12 A2.5,2.5 0 1 1 17.5,12 A2.5,2.5 0 1 1 12.5,12 Z M7.5,17 A2.5,2.5 0 1 1 12.5,17 A2.5,2.5 0 1 1 7.5,17 Z"),
        new("flash",     "Быстрое",      "M7,2V13H10V22L17,10H13L17,2H7Z"),
        new("briefcase", "Работа",       "M10,2H14A2,2 0 0 1 16,4V6H20A2,2 0 0 1 22,8V19A2,2 0 0 1 20,21H4A2,2 0 0 1 2,19V8A2,2 0 0 1 4,6H8V4A2,2 0 0 1 10,2M14,6V4H10V6Z"),
        new("book",      "Книги",        "M6,2 H18 A2,2 0 0 1 20,4 V20 A2,2 0 0 1 18,22 H6 A2,2 0 0 1 4,20 V4 A2,2 0 0 1 6,2 Z M8,5 V11 L10.5,9.5 L13,11 V5 Z"),
        new("chat",      "Общение",      "M4,3 H20 A2,2 0 0 1 22,5 V15 A2,2 0 0 1 20,17 H8 L4,21 V17 A2,2 0 0 1 2,15 V5 A2,2 0 0 1 4,3 Z"),
        new("mail",      "Почта",        "M4,4 H20 A2,2 0 0 1 22,6 V18 A2,2 0 0 1 20,20 H4 A2,2 0 0 1 2,18 V6 A2,2 0 0 1 4,4 Z M4,8 L12,13 L20,8 V6 L12,11 L4,6 Z"),
        new("cloud",     "Облако",       "M6,19 A4,4 0 0 1 5.5,11 A6,6 0 0 1 17,9 A5,5 0 0 1 18,19 Z"),
        new("archive",   "Архив",        "M3,3 H21 V8 H3 Z M4,9 H20 V20 A1,1 0 0 1 19,21 H5 A1,1 0 0 1 4,20 Z M9,12 V14 H15 V12 Z"),
        new("lock",      "Личное",       "M6,10 V8 A6,6 0 0 1 18,8 V10 H19 A1,1 0 0 1 20,11 V21 A1,1 0 0 1 19,22 H5 A1,1 0 0 1 4,21 V11 A1,1 0 0 1 5,10 Z M8.5,10 H15.5 V8 A3.5,3.5 0 0 0 8.5,8 Z"),
        new("calendar",  "Календарь",    "M5,4 H19 A2,2 0 0 1 21,6 V20 A2,2 0 0 1 19,22 H5 A2,2 0 0 1 3,20 V6 A2,2 0 0 1 5,4 Z M5,9 V20 H19 V9 Z M7,2 H9 V4 H7 Z M15,2 H17 V4 H15 Z M7,11 H11 V15 H7 Z"),
        new("user",      "Профиль",      "M12,4 A4,4 0 1 1 12,12 A4,4 0 1 1 12,4 Z M12,14 C16.4,14 20,15.8 20,18 V20 H4 V18 C4,15.8 7.6,14 12,14 Z"),
        new("monitor",   "Компьютер",    "M3,4 H21 A1,1 0 0 1 22,5 V16 A1,1 0 0 1 21,17 H14 V19 H16 V21 H8 V19 H10 V17 H3 A1,1 0 0 1 2,16 V5 A1,1 0 0 1 3,4 Z M4,6 V15 H20 V6 Z"),
        new("apps",      "Приложения",   "M4,4 H10 V10 H4 Z M14,4 H20 V10 H14 Z M4,14 H10 V20 H4 Z M14,14 H20 V20 H14 Z"),
        new("trash",     "Корзина",      "M9,3 V4 H4 V6 H20 V4 H15 V3 Z M5,7 H19 L18,21 H6 Z"),
    };

    static readonly Dictionary<string, Geometry> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static Geometry Get(string key)
    {
        if (Cache.TryGetValue(key, out var g)) return g;
        var entry = Find(key) ?? All[0];
        g = Geometry.Parse(entry.Data);
        g.Freeze();
        Cache[key] = g;
        return g;
    }

    public static Entry? Find(string key)
    {
        foreach (var e in All)
            if (string.Equals(e.Key, key, StringComparison.OrdinalIgnoreCase)) return e;
        return null;
    }
}
