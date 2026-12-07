using System;
using System.ComponentModel;
using System.IO;
using System.Windows.Media;

namespace CatNook.Core;

public sealed class NookItem : INotifyPropertyChanged
{
    public NookItem(FileSystemInfo info)
    {
        FullPath = info.FullName;
        IsDirectory = info is DirectoryInfo;
        Stamp = info.LastWriteTimeUtc.Ticks;

        // Как на рабочем столе: у ярлыков расширение скрыто.
        if (!IsDirectory && FileOps.IsShortcut(info.Name))
        {
            DisplayName = Path.GetFileNameWithoutExtension(info.Name);
            HiddenExtension = Path.GetExtension(info.Name);
        }
        else
        {
            DisplayName = info.Name;
            HiddenExtension = "";
        }
    }

    public string FullPath { get; }
    public string DisplayName { get; }
    public string HiddenExtension { get; }
    public bool IsDirectory { get; }
    public long Stamp { get; }

    ImageSource? _icon;
    public ImageSource? Icon
    {
        get => _icon;
        set
        {
            if (ReferenceEquals(_icon, value)) return;
            _icon = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon)));
        }
    }

    bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
