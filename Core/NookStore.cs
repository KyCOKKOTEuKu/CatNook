using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CatNook.Core;

/// <summary>
/// «Паспорт» группы: скрытый файл <c>.catnook.json</c> в папке каждой группы.
/// Благодаря ему папка хранения самодостаточна: если настройки потерялись,
/// выбрана другая папка или программа запущена на другом ПК — группы
/// находятся и восстанавливаются вместе с названием, значком и положением.
/// </summary>
public static class NookStore
{
    public const string MarkerName = ".catnook.json";

    sealed class Marker
    {
        public int Version { get; set; } = 1;
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Icon { get; set; } = "builtin:folder";
        public bool RecolorIcon { get; set; } = true;
        public double X { get; set; }
        public double Y { get; set; }
        public bool Locked { get; set; }
    }

    static readonly JsonSerializerOptions Opts = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    /// <summary>Записать паспорт (только если он изменился — чтобы не дёргать наблюдатель папки).</summary>
    public static void WriteMarker(NookConfig cfg)
    {
        try
        {
            if (string.IsNullOrEmpty(cfg.FolderPath) || !Directory.Exists(cfg.FolderPath)) return;
            var path = Path.Combine(cfg.FolderPath, MarkerName);
            var json = JsonSerializer.Serialize(new Marker
            {
                Id = cfg.Id,
                Name = cfg.Name,
                Icon = cfg.Icon,
                RecolorIcon = cfg.RecolorIcon,
                X = Math.Round(cfg.X, 1),
                Y = Math.Round(cfg.Y, 1),
                Locked = cfg.Locked,
            }, Opts);

            if (File.Exists(path))
            {
                if (File.ReadAllText(path) == json) return;
                File.SetAttributes(path, FileAttributes.Normal); // скрытый файл нельзя перезаписать напрямую
            }
            File.WriteAllText(path, json);
            File.SetAttributes(path, FileAttributes.Hidden);
        }
        catch (Exception ex) { App.Log(ex); /* папка только для чтения и т.п. — не критично */ }
    }

    public static NookConfig? ReadMarker(string folder)
    {
        try
        {
            var path = Path.Combine(folder, MarkerName);
            if (!File.Exists(path)) return null;
            var m = JsonSerializer.Deserialize<Marker>(File.ReadAllText(path), Opts);
            if (m == null || string.IsNullOrWhiteSpace(m.Id)) return null;
            return new NookConfig
            {
                Id = m.Id,
                Name = string.IsNullOrWhiteSpace(m.Name) ? Path.GetFileName(folder) : m.Name,
                Icon = m.Icon,
                RecolorIcon = m.RecolorIcon,
                X = m.X,
                Y = m.Y,
                Locked = m.Locked,
                FolderPath = folder,
            };
        }
        catch { return null; }
    }

    /// <summary>Все группы с паспортом в папке хранения (подпапки первого уровня).</summary>
    public static IEnumerable<NookConfig> Scan(string root)
    {
        string[] dirs;
        try { dirs = Directory.Exists(root) ? Directory.GetDirectories(root) : Array.Empty<string>(); }
        catch { yield break; }
        foreach (var d in dirs)
            if (ReadMarker(d) is { } cfg) yield return cfg;
    }
}
