using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using CatNook.Core;
using CatNook.Native;

namespace CatNook.Views;

/// <summary>
/// Одна группа: значок на рабочем столе + раскрывающаяся панель.
/// Окно прозрачное и всегда размером «значок + максимальная панель»; прозрачные
/// места пропускают клики насквозь, поэтому раскрытие — это чистая GPU-анимация
/// клипа, без дёрганья размеров окна.
/// </summary>
public partial class NookWindow : Window
{
    const double TileW = 76, TileH = 86, Gap = 6, HeaderH = 30, PadL = 8, PadB = 8, Edge = 2;

    readonly App _app;
    public NookConfig Config { get; }

    readonly ObservableCollection<NookItem> _items = new();
    readonly RectangleGeometry _clip = new(new Rect(0, 0, 0, 0), 10, 10);
    readonly ScaleTransform _scale = new(1, 1);
    readonly TranslateTransform _shift = new();
    readonly DispatcherTimer _autoClose, _reload, _spring;
    readonly List<TaskCompletionSource> _pending = new();
    FileSystemWatcher? _watcher;

    bool _isOpen;
    int _token;
    bool _right = true, _down = true;
    int _cols = 4, _rows = 3;
    double _cellW, _cellH, _pw, _ph, _tileCX, _tileCY, _iconSize;
    bool _modal, _internalDrag;

    Point _tileDown;
    bool _tilePressed, _openedBySequence;

    // Выделение нескольких значков групп (Ctrl+щелчок) и их совместное перетаскивание.
    bool _tileSelected, _groupDrag, _tileOpenLook;
    Point _groupDragStart;
    List<(NookWindow W, double L, double T)> _groupDragStarts = new();

    public bool IsTileSelected
    {
        get => _tileSelected;
        set { if (_tileSelected == value) return; _tileSelected = value; UpdateTileBorder(); }
    }

    Point _itemDown;
    NookItem? _itemPressed;
    bool _itemDragged;

    static readonly IEasingFunction EaseOut = Frozen(new CubicEase { EasingMode = EasingMode.EaseOut });
    static readonly IEasingFunction EaseIn = Frozen(new CubicEase { EasingMode = EasingMode.EaseIn });
    static readonly IEasingFunction Back = Frozen(new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 });

    static IEasingFunction Frozen(EasingFunctionBase e) { e.Freeze(); return e; }

    AppSettings S => _app.Settings;
    public bool IsOpen => _isOpen;
    IntPtr Hwnd => new WindowInteropHelper(this).Handle;

    public NookWindow(App app, NookConfig config)
    {
        _app = app;
        Config = config;

        Resources["CellW"] = 84.0;
        Resources["CellH"] = 90.0;
        Resources["ItemIconSize"] = 40.0;
        Resources["WrapW"] = 336.0;

        InitializeComponent();

        ItemsHost.ItemsSource = _items;
        var tg = new TransformGroup();
        tg.Children.Add(_scale);
        tg.Children.Add(_shift);
        Sheet.RenderTransform = tg;
        Sheet.Clip = _clip;

        _autoClose = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _autoClose.Tick += AutoClose_Tick;
        _reload = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _reload.Tick += (_, _) => { _reload.Stop(); Reload(); };
        _spring = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };
        _spring.Tick += (_, _) => { _spring.Stop(); Open(); };

        ThemeManager.Changed += OnThemeChanged;
        SourceInitialized += OnSourceInitialized;
        Activated += (_, _) => _autoClose.Stop();
        Deactivated += (_, _) => { if (_isOpen) StartAutoClose(); };
        KeyDown += OnKeyDown;
        MouseEnter += (_, _) => UpdateLabel(true);
        MouseLeave += (_, _) => UpdateLabel(true);
        Scroller.AddHandler(MouseLeftButtonDownEvent, new MouseButtonEventHandler(Band_Down), handledEventsToo: true);
        Scroller.AddHandler(MouseLeftButtonUpEvent, new MouseButtonEventHandler(Band_Up), handledEventsToo: true);
        Scroller.MouseMove += Band_Move;
        Scroller.LostMouseCapture += (_, _) => { if (_banding) EndBand(); };
        Closed += (_, _) => { ThemeManager.Changed -= OnThemeChanged; StopWatching(); };

        RefreshVisuals();
        Relayout();
        StartWatching();
        Reload();
        UpdateLabel(false);
    }

    /// <summary>
    /// Название под значком: видно при наведении мыши и пока группа открыта,
    /// в остальное время — с прозрачностью из настроек (по умолчанию скрыто).
    /// </summary>
    void UpdateLabel(bool animate)
    {
        double target = IsMouseOver || _isOpen ? 1 : S.LabelIdleOpacity;
        if (!animate)
        {
            TileLabelBox.BeginAnimation(OpacityProperty, null);
            TileLabelBox.Opacity = target;
            return;
        }
        TileLabelBox.BeginAnimation(OpacityProperty,
            new DoubleAnimation(target, TimeSpan.FromMilliseconds(180)) { EasingFunction = EaseOut });
    }

    // ------------------------------------------------------------------ окно

    void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = Hwnd;
        // Не показывать в Alt+Tab и на панели задач.
        long ex = (long)NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
        ex = (ex | NativeMethods.WS_EX_TOOLWINDOW) & ~NativeMethods.WS_EX_APPWINDOW;
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, (IntPtr)ex);
        // Владелец — рабочий стол: окно не прячется по Win+D.
        var progman = NativeMethods.FindWindow("Progman", null);
        if (progman != IntPtr.Zero)
            NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWLP_HWNDPARENT, progman);
    }

    void OnThemeChanged() => TileIcon.Content = NookIcons.Create(Config.Icon, Config.RecolorIcon);

    public void RefreshVisuals()
    {
        TileLabel.Text = Config.Name;
        HeaderText.Text = Config.Name;
        TileIcon.Content = NookIcons.Create(Config.Icon, Config.RecolorIcon);
    }

    /// <summary>
    /// Считает направление раскрытия (туда, где больше места на мониторе) и размеры.
    /// </summary>
    /// <summary>Если клетка занята другой группой — ближайшая свободная (по расстоянию).</summary>
    void FindFreeCell(Rect wa, double stepX, double stepY)
    {
        if (!_app.IsCellTaken(this, Config.X, Config.Y)) return;
        double bestD = double.MaxValue, bx = Config.X, by = Config.Y;
        for (int r = 1; r <= 12 && bestD == double.MaxValue; r++)
            for (int dx = -r; dx <= r; dx++)
                for (int dy = -r; dy <= r; dy++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue; // только кольцо радиуса r
                    double x = Config.X + dx * stepX, y = Config.Y + dy * stepY;
                    if (x < wa.Left - 0.5 || y < wa.Top - 0.5 || x + TileW > wa.Right + 0.5 || y + TileH > wa.Bottom + 0.5) continue;
                    if (_app.IsCellTaken(this, x, y)) continue;
                    double d = dx * dx * stepX * stepX + dy * dy * stepY * stepY;
                    if (d < bestD) { bestD = d; bx = x; by = y; }
                }
        Config.X = bx;
        Config.Y = by;
    }

    public void Relayout()
    {
        _iconSize = S.IconSize;
        _cellW = _iconSize + 44;
        _cellH = _iconSize + 50;
        Resources["CellW"] = _cellW;
        Resources["CellH"] = _cellH;
        Resources["ItemIconSize"] = _iconSize;

        double sb = SystemParameters.VerticalScrollBarWidth + 2;
        var wa = NativeMethods.GetWorkAreaDip(Config.X + TileW / 2, Config.Y + TileH / 2);

        if (S.SnapToGrid)
        {
            // Сетка привязана к ближайшему краю экрана: в правой половине считается от правого края,
            // в нижней — от нижнего. Так значок встаёт вплотную к любому краю.
            double stepX = TileW + S.GridGapX, stepY = TileH + S.GridGapY;
            bool fromRight = Config.X + TileW / 2 > wa.Left + wa.Width / 2;
            bool fromBottom = Config.Y + TileH / 2 > wa.Top + wa.Height / 2;
            double ox = fromRight ? wa.Right - TileW : wa.Left;
            double oy = fromBottom ? wa.Bottom - TileH : wa.Top;
            Config.X = ox + Math.Round((Config.X - ox) / stepX) * stepX;
            Config.Y = oy + Math.Round((Config.Y - oy) / stepY) * stepY;
            // Клетка не должна вылезать за экран — отступаем внутрь на целый шаг.
            while (Config.X + TileW > wa.Right + 0.5) Config.X -= stepX;
            while (Config.X < wa.Left - 0.5) Config.X += stepX;
            while (Config.Y + TileH > wa.Bottom + 0.5) Config.Y -= stepY;
            while (Config.Y < wa.Top - 0.5) Config.Y += stepY;
            FindFreeCell(wa, stepX, stepY);
        }

        Config.X = Math.Clamp(Config.X, wa.Left, Math.Max(wa.Left, wa.Right - TileW));
        Config.Y = Math.Clamp(Config.Y, wa.Top, Math.Max(wa.Top, wa.Bottom - TileH));

        double spaceR = wa.Right - (Config.X + TileW + Gap);
        double spaceL = Config.X - Gap - wa.Left;
        double spaceD = wa.Bottom - Config.Y;
        double spaceU = Config.Y + TileH - wa.Top;

        double wantW = PadL + S.Columns * _cellW + sb + Edge;
        double wantH = HeaderH + S.Rows * _cellH + PadB + Edge;

        _right = spaceR >= wantW || spaceR >= spaceL;
        _down = spaceD >= wantH || spaceD >= spaceU;

        double availW = _right ? spaceR : spaceL;
        double availH = _down ? spaceD : spaceU;
        _cols = Math.Clamp((int)((availW - PadL - sb - Edge) / _cellW), 1, S.Columns);
        _rows = Math.Clamp((int)((availH - HeaderH - PadB - Edge) / _cellH), 1, S.Rows);

        _pw = PadL + _cols * _cellW + sb + Edge;
        double phMax = HeaderH + _rows * _cellH + PadB + Edge;
        Resources["WrapW"] = _cols * _cellW;

        double boxW = TileW + Gap + _pw;
        double boxH = Math.Max(TileH, phMax);
        _tileCX = _right ? 0 : _pw + Gap;
        _tileCY = _down ? 0 : boxH - TileH;

        Canvas.SetLeft(Tile, _tileCX);
        Canvas.SetTop(Tile, _tileCY);
        Canvas.SetLeft(Sheet, _right ? TileW + Gap : 0);
        Sheet.Width = _pw;

        // Заголовок всегда со стороны значка: при раскрытии вверх он внизу,
        // чтобы первым этапом выезжала именно полоска с названием.
        int headerRow = _down ? 0 : 1, bodyRow = 1 - headerRow;
        Row0.Height = _down ? new GridLength(HeaderH) : new GridLength(1, GridUnitType.Star);
        Row1.Height = _down ? new GridLength(1, GridUnitType.Star) : new GridLength(HeaderH);
        Grid.SetRow(HeaderBar, headerRow);
        Grid.SetRow(Scroller, bodyRow);
        Grid.SetRow(EmptyText, bodyRow);
        Grid.SetRow(BandLayer, bodyRow);
        Scroller.Margin = _down ? new Thickness(8, 0, 0, PadB) : new Thickness(8, PadB, 0, 0);
        BandLayer.Margin = Scroller.Margin;

        Width = boxW;
        Height = boxH;
        Left = Config.X - _tileCX;
        Top = Config.Y - _tileCY;

        UpdateSheetHeight();
    }

    void UpdateSheetHeight()
    {
        int needRows = Math.Max(1, (int)Math.Ceiling(_items.Count / (double)_cols));
        int rows = Math.Min(needRows, _rows);
        _ph = HeaderH + rows * _cellH + PadB + Edge;
        Sheet.Height = _ph;
        Canvas.SetTop(Sheet, _down ? _tileCY : _tileCY + TileH - _ph);
    }

    public void ApplySettings(bool iconSizeChanged)
    {
        CollapseInstant();
        Relayout();
        if (iconSizeChanged) foreach (var it in _items) QueueIcon(it);
    }

    // ------------------------------------------------------------------ содержимое

    public void StartWatching()
    {
        StopWatching();
        try
        {
            Directory.CreateDirectory(Config.FolderPath);
            _watcher = new FileSystemWatcher(Config.FolderPath)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Attributes,
            };
            FileSystemEventHandler h = (_, _) => Dispatcher.BeginInvoke(ScheduleReload);
            _watcher.Created += h;
            _watcher.Deleted += h;
            _watcher.Changed += h;
            _watcher.Renamed += (_, _) => Dispatcher.BeginInvoke(ScheduleReload);
            _watcher.EnableRaisingEvents = true;
        }
        catch { /* папка недоступна — покажем пусто */ }
    }

    public void StopWatching()
    {
        if (_watcher == null) return;
        _watcher.EnableRaisingEvents = false;
        _watcher.Dispose();
        _watcher = null;
    }

    void ScheduleReload()
    {
        _reload.Stop();
        _reload.Start();
    }

    public void Reload()
    {
        var old = _items.ToDictionary(i => i.FullPath, StringComparer.OrdinalIgnoreCase);
        var fresh = new List<NookItem>();
        try
        {
            var di = new DirectoryInfo(Config.FolderPath);
            if (di.Exists)
            {
                var entries = di.EnumerateFileSystemInfos()
                    .Where(f => (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0
                                && !f.Name.Equals(NookStore.MarkerName, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(f => f is DirectoryInfo ? 0 : 1)
                    .ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase);
                foreach (var e in entries)
                {
                    if (old.TryGetValue(e.FullName, out var it) && it.Stamp == e.LastWriteTimeUtc.Ticks) fresh.Add(it);
                    else fresh.Add(new NookItem(e));
                }
            }
        }
        catch { }

        _items.Clear();
        foreach (var it in fresh)
        {
            _items.Add(it);
            if (it.Icon == null) QueueIcon(it);
        }

        CountText.Text = _items.Count.ToString();
        EmptyText.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        UpdateSheetHeight();
        if (_isOpen)
        {
            NewToken();
            ResetSheetEffects();
            EndCache();
            SetClip(new Rect(0, 0, _pw, _ph));
        }
    }

    void QueueIcon(NookItem it)
    {
        int px = (int)Math.Ceiling(_iconSize * NativeMethods.Scale);
        Dispatcher.BeginInvoke(DispatcherPriority.Background,
            () => it.Icon = ShellIcons.Get(it.FullPath, px, it.Stamp));
    }

    // ------------------------------------------------------------------ раскрытие / закрытие

    public void Toggle()
    {
        if (_isOpen) Collapse(); else Open();
    }

    public void Open()
    {
        if (_isOpen) return;
        _isOpen = true;
        int t = NewToken();
        _autoClose.Stop();
        _spring.Stop();

        UpdateSheetHeight();
        ResetSheetEffects();
        SetTileOpenLook(true);
        Sheet.Visibility = Visibility.Visible;

        Activate();
        Focus(); // чтобы работали Ctrl+A, Delete, Enter, Esc
        if (!IsActive) StartAutoClose(); // окно не стало активным (например, при перетаскивании) — следим по таймеру

        _ = RunOpen(t);
    }

    public void Collapse()
    {
        if (!_isOpen) return;
        _isOpen = false;
        int t = NewToken();
        _autoClose.Stop();
        if (_banding) EndBand();
        ClearSelection();
        SetTileOpenLook(false);
        _ = RunClose(t);
    }

    public void CollapseInstant()
    {
        _isOpen = false;
        NewToken();
        _autoClose.Stop();
        ResetSheetEffects();
        EndCache();
        Sheet.Visibility = Visibility.Hidden;
        SetTileOpenLook(false);
    }

    /// <summary>Высота первого этапа: только название или название + первый ряд.</summary>
    double StripH(double h) => S.FirstStage == FirstStage.Header
        ? Math.Min(h, HeaderH + Edge)
        : Math.Min(h, HeaderH + _cellH + PadB + Edge);
    double ColumnW(double w) => Math.Min(w, PadL + _cellW + Edge + 4);

    async Task RunOpen(int t)
    {
        double d = S.AnimationMs;
        double w = _pw, h = _ph, strip = StripH(h);
        double ax = _right ? 0 : w;              // край, от которого растём по горизонтали
        double sy = _down ? 0 : h - strip;       // где находится полоса по вертикали
        var full = new Rect(0, 0, w, h);

        if (d < 1) { SetClip(full); return; }

        BeginCache();
        switch (S.Animation)
        {
            case OpenAnimation.Slide:
                // 1) вбок выезжает полоска с названием, 2) группа плавно разворачивается вниз (у низа экрана — вверх).
                // Одна непрерывная анимация на ключевых кадрах — без паузы и рывка между этапами.
                SetClip(new Rect(ax, sy, 0, strip));
                await AnimRectPath(new Rect(0, sy, w, strip), full, d, 0.4, opening: true);
                break;

            case OpenAnimation.Drop:
            {
                // 1) вниз выезжает колонка шириной в один файл, 2) группа плавно раздвигается вбок.
                double cw = ColumnW(w), cx = _right ? 0 : w - cw;
                SetClip(new Rect(cx, _down ? 0 : h, cw, 0));
                await AnimRectPath(new Rect(cx, 0, cw, h), full, d, 0.5, opening: true);
                break;
            }

            case OpenAnimation.Grow:
                SetClip(new Rect(ax, _down ? 0 : h, 0, 0));
                await AnimRect(full, d, EaseOut);
                break;

            case OpenAnimation.Fade:
                SetClip(full);
                Sheet.Opacity = 0;
                _shift.X = _right ? -14 : 14;
                await Task.WhenAll(
                    Anim(Sheet, OpacityProperty, 1, d, null),
                    Anim(_shift, TranslateTransform.XProperty, 0, d, EaseOut));
                break;

            case OpenAnimation.Pop:
                SetClip(full);
                Sheet.RenderTransformOrigin = new Point(_right ? 0 : 1, _down ? 0 : 1);
                _scale.ScaleX = _scale.ScaleY = 0.6;
                Sheet.Opacity = 0;
                await Task.WhenAll(
                    Anim(_scale, ScaleTransform.ScaleXProperty, 1, d, Back),
                    Anim(_scale, ScaleTransform.ScaleYProperty, 1, d, Back),
                    Anim(Sheet, OpacityProperty, 1, d * 0.6, null));
                break;
        }
        if (t == _token) EndCache();
    }

    async Task RunClose(int t)
    {
        double d = S.AnimationMs * 0.7;
        double w = _pw, h = _ph, strip = StripH(h);
        double ax = _right ? 0 : w;
        double sy = _down ? 0 : h - strip;

        if (d >= 1)
        {
            BeginCache();
            switch (S.Animation)
            {
                case OpenAnimation.Slide:
                    // обратный порядок: сворачиваемся до полоски с названием, затем она уезжает в значок
                    await AnimRectPath(new Rect(0, sy, w, strip), new Rect(ax, sy, 0, strip), d, 0.6, opening: false);
                    break;

                case OpenAnimation.Drop:
                {
                    double cw = ColumnW(w), cx = _right ? 0 : w - cw;
                    await AnimRectPath(new Rect(cx, 0, cw, h), new Rect(cx, _down ? 0 : h, cw, 0), d, 0.5, opening: false);
                    break;
                }

                case OpenAnimation.Grow:
                    await AnimRect(new Rect(ax, _down ? 0 : h, 0, 0), d, EaseIn);
                    break;

                case OpenAnimation.Fade:
                    await Task.WhenAll(
                        Anim(Sheet, OpacityProperty, 0, d, null),
                        Anim(_shift, TranslateTransform.XProperty, _right ? -14 : 14, d, EaseIn));
                    break;

                case OpenAnimation.Pop:
                    Sheet.RenderTransformOrigin = new Point(_right ? 0 : 1, _down ? 0 : 1);
                    await Task.WhenAll(
                        Anim(_scale, ScaleTransform.ScaleXProperty, 0.6, d, EaseIn),
                        Anim(_scale, ScaleTransform.ScaleYProperty, 0.6, d, EaseIn),
                        Anim(Sheet, OpacityProperty, 0, d, null));
                    break;
            }
        }

        if (t != _token) return;
        Sheet.Visibility = Visibility.Hidden;
        ResetSheetEffects();
        EndCache();
    }

    // Мягкие кривые (как CSS ease / ease-in-out). Этапы стыкуются без остановки.
    static readonly KeySpline OpenSeg1 = FrozenSpline(0.25, 0.1, 0.25, 1.0);
    static readonly KeySpline OpenSeg2 = FrozenSpline(0.45, 0.0, 0.2, 1.0);
    static readonly KeySpline CloseSeg = FrozenSpline(0.4, 0.0, 0.6, 1.0);

    static KeySpline FrozenSpline(double x1, double y1, double x2, double y2)
    {
        var k = new KeySpline(x1, y1, x2, y2);
        k.Freeze();
        return k;
    }

    /// <summary>Двухэтапная анимация клипа одной временной шкалой: текущее → mid → end.</summary>
    Task AnimRectPath(Rect mid, Rect end, double ms, double split, bool opening)
    {
        var a = new RectAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(ms) };
        a.KeyFrames.Add(new SplineRectKeyFrame(mid, KeyTime.FromPercent(split), opening ? OpenSeg1 : CloseSeg));
        a.KeyFrames.Add(new SplineRectKeyFrame(end, KeyTime.FromPercent(1.0), opening ? OpenSeg2 : CloseSeg));
        return Run(_clip, RectangleGeometry.RectProperty, a);
    }

    /// <summary>
    /// На время анимации содержимое панели рисуется один раз в текстуру,
    /// а каждый кадр двигается только клип — меньше нагрузки, плавнее.
    /// </summary>
    void BeginCache()
    {
        if (Sheet.CacheMode == null)
            Sheet.CacheMode = new BitmapCache(NativeMethods.Scale) { SnapsToDevicePixels = true };
    }

    void EndCache() => Sheet.CacheMode = null;

    int NewToken()
    {
        foreach (var p in _pending) p.TrySetResult();
        _pending.Clear();
        return ++_token;
    }

    void SetClip(Rect r)
    {
        _clip.BeginAnimation(RectangleGeometry.RectProperty, null);
        _clip.Rect = r;
    }

    void ResetSheetEffects()
    {
        Sheet.BeginAnimation(OpacityProperty, null);
        Sheet.Opacity = 1;
        _scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        _scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        _scale.ScaleX = _scale.ScaleY = 1;
        _shift.BeginAnimation(TranslateTransform.XProperty, null);
        _shift.X = 0;
    }

    Task AnimRect(Rect to, double ms, IEasingFunction ease) =>
        Run(_clip, RectangleGeometry.RectProperty,
            new RectAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease });

    Task Anim(IAnimatable target, DependencyProperty dp, double to, double ms, IEasingFunction? ease) =>
        Run(target, dp, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease });

    Task Run(IAnimatable target, DependencyProperty dp, AnimationTimeline anim)
    {
        var tcs = new TaskCompletionSource();
        _pending.Add(tcs);
        anim.Completed += (_, _) => { tcs.TrySetResult(); _pending.Remove(tcs); };
        target.BeginAnimation(dp, anim);
        return tcs.Task;
    }

    void SetTileOpenLook(bool open)
    {
        _tileOpenLook = open;
        UpdateTileBorder();
        UpdateLabel(true);
    }

    void UpdateTileBorder()
    {
        if (_tileSelected)
        {
            TileBox.SetResourceReference(Border.BorderBrushProperty, "SelectedBorder");
            TileBox.BorderThickness = new Thickness(2);
        }
        else
        {
            TileBox.SetResourceReference(Border.BorderBrushProperty, _tileOpenLook ? "TileOpenBorder" : "TileBorder");
            TileBox.BorderThickness = new Thickness(1);
        }
    }

    static Point CursorDip()
    {
        var p = Native.DesktopIcons.CursorScreenPosition();
        double s = NativeMethods.Scale;
        return new Point(p.X / s, p.Y / s);
    }

    // ------------------------------------------------------------------ авто-закрытие

    void StartAutoClose()
    {
        if (!S.AutoClose || !_isOpen) return;
        _autoClose.Interval = TimeSpan.FromSeconds(Math.Max(0.5, S.AutoCloseSeconds));
        _autoClose.Stop();
        _autoClose.Start();
    }

    void AutoClose_Tick(object? sender, EventArgs e)
    {
        if (!_isOpen || IsActive) { _autoClose.Stop(); return; }
        // Не закрываем под курсором, во время перетаскивания и пока открыт диалог — проверим позже.
        if (_modal || _internalDrag || IsMouseOver) return;
        _autoClose.Stop();
        Collapse();
    }

    // ------------------------------------------------------------------ мышь: значок

    void Tile_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (e.ClickCount >= 2)
        {
            // Двойной щелчок по открытой группе — закрыть.
            // (Если этот же двойной щелчок её только что открыл — ничего не делаем.)
            if (_openedBySequence) { _openedBySequence = false; return; }
            if (_isOpen) Collapse();
            return;
        }
        _openedBySequence = false;

        // Ctrl+щелчок — добавить/убрать значок из выделения, группу не открываем.
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            IsTileSelected = !IsTileSelected;
            return;
        }
        // Обычный щелчок по невыделенному значку снимает выделение с остальных.
        if (!IsTileSelected) _app.ClearTileSelection();

        _tilePressed = true;
        _tileDown = e.GetPosition(this);
        Tile.CaptureMouse();
    }

    void Tile_MouseMove(object sender, MouseEventArgs e)
    {
        if (_groupDrag)
        {
            if (e.LeftButton != MouseButtonState.Pressed) { EndGroupDrag(); return; }
            var c = CursorDip();
            double dx = c.X - _groupDragStart.X, dy = c.Y - _groupDragStart.Y;
            foreach (var (w, l, t) in _groupDragStarts) { w.Left = l + dx; w.Top = t + dy; }
            return;
        }
        if (!_tilePressed || e.LeftButton != MouseButtonState.Pressed || Config.Locked) return;
        var p = e.GetPosition(this);
        if (Math.Abs(p.X - _tileDown.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(p.Y - _tileDown.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        _tilePressed = false;

        // Выделено несколько — тащим их все вместе, сохраняя взаимное расположение.
        var group = IsTileSelected ? _app.SelectedTiles.Where(w => !w.Config.Locked).ToList() : new List<NookWindow>();
        if (group.Count > 1)
        {
            _groupDrag = true;
            _groupDragStart = CursorDip();
            _groupDragStarts = group.Select(w => (w, w.Left, w.Top)).ToList();
            foreach (var w in group) if (w._isOpen) w.CollapseInstant();
            return; // захват мыши остаётся у значка — дальше двигаем в Tile_MouseMove
        }

        Tile.ReleaseMouseCapture();
        if (_isOpen) CollapseInstant();
        try { DragMove(); } catch { }

        Config.X = Left + _tileCX;
        Config.Y = Top + _tileCY;
        Relayout();
        _app.Save();
    }

    void EndGroupDrag()
    {
        _groupDrag = false;
        Tile.ReleaseMouseCapture();
        // Сначала все новые координаты, потом раскладка — чтобы сетка видела итоговые позиции.
        foreach (var (w, _, _) in _groupDragStarts)
        {
            w.Config.X = w.Left + w._tileCX;
            w.Config.Y = w.Top + w._tileCY;
        }
        foreach (var (w, _, _) in _groupDragStarts) w.Relayout();
        _groupDragStarts.Clear();
        _app.Save();
    }

    void Tile_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_groupDrag) EndGroupDrag();
    }

    void Tile_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_groupDrag) { EndGroupDrag(); return; }
        if (!_tilePressed) return;
        _tilePressed = false;
        Tile.ReleaseMouseCapture();
        if (!_isOpen)
        {
            Open();
            _openedBySequence = true;
        }
        else Activate();
    }

    void Tile_MouseEnter(object sender, MouseEventArgs e) =>
        TileBox.SetResourceReference(Border.BackgroundProperty, "TileHoverBg");

    void Tile_MouseLeave(object sender, MouseEventArgs e) =>
        TileBox.SetResourceReference(Border.BackgroundProperty, "TileBg");

    // ------------------------------------------------------------------ перетаскивание внутрь

    void Tile_DragEnter(object sender, DragEventArgs e)
    {
        if (!_isOpen && e.Data.GetDataPresent(DataFormats.FileDrop)) _spring.Start(); // «подпружиненное» открытие
    }

    void Tile_DragLeave(object sender, DragEventArgs e) => _spring.Stop();

    void Sheet_DragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) { e.Effects = DragDropEffects.None; return; }
        var eff = FileOps.PredictEffect(paths, Config.FolderPath, e.KeyStates);
        e.Effects = (eff & e.AllowedEffects) != 0 ? eff : e.AllowedEffects & (DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
        if (_isOpen) _autoClose.Stop();
    }

    void Sheet_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        _spring.Stop();
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        var keys = e.KeyStates;
        // Даём Проводнику завершить операцию перетаскивания, потом работаем с файлами.
        Dispatcher.BeginInvoke(() =>
        {
            FileOps.AddToNook(paths, Config.FolderPath, keys, Hwnd);
            ScheduleReload();
        });
    }

    // ------------------------------------------------------------------ мышь: файлы

    static NookItem? ItemOf(object sender) => (sender as FrameworkElement)?.DataContext as NookItem;

    // ---- выделение (как в Проводнике) ----
    // Щелчок — выделить один; Ctrl+щелчок — добавить/убрать; Shift+щелчок — диапазон;
    // протянуть мышью по пустому месту — рамка выделения; Ctrl+A — всё; Delete — в корзину.

    NookItem? _anchor;                 // от него считается диапазон Shift
    bool _deselectOnUp;                // щелчок по уже выделенному: снять остальное, если не начали тащить
    bool _banding;
    Point _bandStart;                  // в координатах ItemsHost (прокручивается вместе с содержимым)
    HashSet<NookItem>? _bandBase;      // что было выделено до рамки (при Ctrl)

    List<NookItem> Selected => _items.Where(i => i.IsSelected).ToList();

    void ClearSelection()
    {
        foreach (var i in _items) i.IsSelected = false;
    }

    void SelectOnly(NookItem it)
    {
        foreach (var i in _items) i.IsSelected = ReferenceEquals(i, it);
        _anchor = it;
    }

    void SelectRange(NookItem to)
    {
        int a = _anchor != null ? _items.IndexOf(_anchor) : -1;
        int b = _items.IndexOf(to);
        if (a < 0) { SelectOnly(to); return; }
        int lo = Math.Min(a, b), hi = Math.Max(a, b);
        for (int i = 0; i < _items.Count; i++) _items[i].IsSelected = i >= lo && i <= hi;
    }

    void Item_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ItemOf(sender) is not { } it) return;
        e.Handled = true;
        Activate();
        Focus();

        if (e.ClickCount == 2 && !S.SingleClickOpen && Keyboard.Modifiers == ModifierKeys.None)
        {
            _itemPressed = null;
            OpenItem(it);
            return;
        }

        var mods = Keyboard.Modifiers;
        _deselectOnUp = false;
        if (mods.HasFlag(ModifierKeys.Shift)) SelectRange(it);
        else if (mods.HasFlag(ModifierKeys.Control)) { it.IsSelected = !it.IsSelected; _anchor = it; }
        else if (!it.IsSelected) SelectOnly(it);
        else _deselectOnUp = true; // оставляем выделение, чтобы можно было перетащить всю группу файлов

        _itemPressed = it;
        _itemDown = e.GetPosition(this);
        _itemDragged = false;
    }

    void Item_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var it = ItemOf(sender);
        if (it != null && ReferenceEquals(it, _itemPressed) && !_itemDragged)
        {
            if (_deselectOnUp) SelectOnly(it);
            if (S.SingleClickOpen && Keyboard.Modifiers == ModifierKeys.None) OpenItem(it);
        }
        _itemPressed = null;
        _deselectOnUp = false;
    }

    void Item_MouseMove(object sender, MouseEventArgs e)
    {
        if (_itemPressed == null || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(this);
        if (Math.Abs(p.X - _itemDown.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(p.Y - _itemDown.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        var it = _itemPressed;
        _itemPressed = null;
        _itemDragged = true;
        _deselectOnUp = false;
        if (!it.IsSelected) SelectOnly(it);
        var paths = Selected.Select(i => i.FullPath).ToArray();
        var data = new DataObject(DataFormats.FileDrop, paths);
        _internalDrag = true;
        try
        {
            DragDrop.DoDragDrop((DependencyObject)sender, data,
                DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
        }
        catch { }
        finally { _internalDrag = false; }
        ScheduleReload();
    }

    // ---- рамка выделения ----

    static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null && d is not T)
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }

    void Band_Down(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement { DataContext: NookItem }) return; // щелчок по файлу
        if (e.OriginalSource is DependencyObject src && FindParent<ScrollBar>(src) != null) return;

        Activate();
        Focus();
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        _bandBase = ctrl ? Selected.ToHashSet() : new HashSet<NookItem>();
        if (!ctrl) ClearSelection();
        _bandStart = e.GetPosition(ItemsHost);
        _banding = true;
        Scroller.CaptureMouse();
        e.Handled = true;
    }

    void Band_Move(object sender, MouseEventArgs e)
    {
        if (!_banding) return;

        // Автопрокрутка, если тянем рамку за край.
        var pv = e.GetPosition(Scroller);
        if (pv.Y < 0) Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset - 14);
        else if (pv.Y > Scroller.ViewportHeight) Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset + 14);

        var rect = new Rect(_bandStart, e.GetPosition(ItemsHost));
        var tl = ItemsHost.TranslatePoint(rect.TopLeft, BandLayer);
        Canvas.SetLeft(Band, tl.X);
        Canvas.SetTop(Band, tl.Y);
        Band.Width = rect.Width;
        Band.Height = rect.Height;
        Band.Visibility = rect.Width > 2 || rect.Height > 2 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var it in _items)
        {
            if (ItemsHost.ItemContainerGenerator.ContainerFromItem(it) is not FrameworkElement c || !c.IsVisible) continue;
            var bounds = c.TransformToAncestor(ItemsHost).TransformBounds(new Rect(c.RenderSize));
            it.IsSelected = rect.IntersectsWith(bounds) || _bandBase!.Contains(it);
        }
    }

    void Band_Up(object sender, MouseButtonEventArgs e)
    {
        if (!_banding) return;
        EndBand();
        e.Handled = true;
    }

    void EndBand()
    {
        _banding = false;
        _bandBase = null;
        Band.Visibility = Visibility.Collapsed;
        if (Scroller.IsMouseCaptured) Scroller.ReleaseMouseCapture();
    }

    // ---- клавиатура ----

    void OnKeyDown(object sender, KeyEventArgs e)
    {
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        switch (e.Key)
        {
            case Key.Escape:
                if (_items.Any(i => i.IsSelected)) ClearSelection();
                else if (_app.SelectedTiles.Any()) _app.ClearTileSelection();
                else Collapse();
                break;
            case Key.A when ctrl && _isOpen:
                foreach (var i in _items) i.IsSelected = true;
                break;
            case Key.Delete when _isOpen:
                RecycleSelected();
                break;
            case Key.Enter when _isOpen:
                foreach (var i in Selected) OpenItem(i);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    void RecycleSelected()
    {
        var paths = Selected.Select(i => i.FullPath).ToList();
        if (paths.Count == 0) return;
        Modal(() => { FileOps.Recycle(paths, Hwnd); return true; });
        ScheduleReload();
    }

    void OpenItem(NookItem it)
    {
        try
        {
            Process.Start(new ProcessStartInfo(it.FullPath)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(it.FullPath) ?? "",
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Не удалось открыть «{it.DisplayName}».\n\n{ex.Message}", "CatNook",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ------------------------------------------------------------------ контекстные меню

    static MenuItem MI(string header, Action act, bool enabled = true)
    {
        var m = new MenuItem { Header = header, IsEnabled = enabled };
        m.Click += (_, _) => act();
        return m;
    }

    void ShowMenu(ContextMenu cm, UIElement target)
    {
        cm.PlacementTarget = target;
        cm.Placement = PlacementMode.MousePoint;
        cm.IsOpen = true;
    }

    void Item_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (ItemOf(sender) is not { } it) return;
        e.Handled = true;
        // Правый щелчок вне выделения — выделяем только этот файл (как в Проводнике).
        if (!it.IsSelected) SelectOnly(it);
        var sel = Selected;
        bool many = sel.Count > 1;
        string suffix = many ? $" ({sel.Count})" : "";

        var cm = new ContextMenu();
        cm.Items.Add(MI("Открыть" + suffix, () => { foreach (var i in sel) OpenItem(i); }));
        cm.Items.Add(MI("Показать в папке", () => Process.Start("explorer.exe", $"/select,\"{it.FullPath}\""), !many));
        cm.Items.Add(MI("Вернуть на рабочий стол" + suffix, () =>
        {
            FileOps.MoveTo(sel.Select(i => i.FullPath), FileOps.UserDesktop, Hwnd);
            ScheduleReload();
        }));
        cm.Items.Add(MI("Переименовать…", () => RenameItem(it), !many));
        cm.Items.Add(new Separator());
        cm.Items.Add(MI("Удалить" + suffix, RecycleSelected));
        cm.Items.Add(MI("Свойства", () => NativeMethods.ShowProperties(it.FullPath), !many));
        ShowMenu(cm, (UIElement)sender);
    }

    void Nook_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _tilePressed = false;
        var cm = new ContextMenu();
        cm.Items.Add(MI(_isOpen ? "Свернуть" : "Открыть", Toggle));
        cm.Items.Add(MI("Переименовать…", BeginRename));
        cm.Items.Add(MI("Сменить значок…", ChangeIcon));
        cm.Items.Add(MI("Открыть в Проводнике", () => Process.Start("explorer.exe", $"\"{Config.FolderPath}\"")));
        var lockItem = new MenuItem { Header = "Закрепить на месте", IsCheckable = true, IsChecked = Config.Locked };
        lockItem.Click += (_, _) => { Config.Locked = lockItem.IsChecked; _app.Save(); };
        cm.Items.Add(lockItem);
        cm.Items.Add(new Separator());
        cm.Items.Add(MI("Новая группа", () => _app.CreateNook(Config.X, Config.Y + TileH + 12)));
        cm.Items.Add(MI("Настройки…", _app.ShowSettings));
        cm.Items.Add(new Separator());
        cm.Items.Add(MI("Удалить группу…", () => _app.DeleteNook(this)));
        cm.Items.Add(MI("Выход из CatNook", _app.ExitApp));
        ShowMenu(cm, (UIElement)sender);
    }

    T Modal<T>(Func<T> f)
    {
        _modal = true;
        try { return f(); }
        finally { _modal = false; }
    }

    public void BeginRename()
    {
        var name = Modal(() => InputDialog.Ask("Переименовать группу", "Название группы:", Config.Name));
        if (!string.IsNullOrWhiteSpace(name)) _app.RenameNook(this, name.Trim());
    }

    void ChangeIcon()
    {
        var picker = new IconPickerWindow(Config.Icon, Config.RecolorIcon);
        if (Modal(() => picker.ShowDialog()) == true && picker.ResultSpec != null)
        {
            Config.Icon = picker.ResultSpec;
            Config.RecolorIcon = picker.ResultRecolor;
            RefreshVisuals();
            _app.Save();
        }
    }

    void RenameItem(NookItem it)
    {
        var name = Modal(() => InputDialog.Ask("Переименовать", "Новое имя:", it.DisplayName));
        if (string.IsNullOrWhiteSpace(name) || name == it.DisplayName) return;
        try
        {
            var target = Path.Combine(Path.GetDirectoryName(it.FullPath)!, FileOps.SanitizeName(name) + it.HiddenExtension);
            if (it.IsDirectory) Directory.Move(it.FullPath, target);
            else File.Move(it.FullPath, target);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Не удалось переименовать.\n\n{ex.Message}", "CatNook", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        ScheduleReload();
    }
}
