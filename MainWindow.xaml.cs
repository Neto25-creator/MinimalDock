using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using MinimalDock.Models;
using MinimalDock.Services;

namespace MinimalDock;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x00000080L;
    private const long WS_EX_NOACTIVATE = 0x08000000L;

    private const double MinScale = 0.75;
    private const double MaxScale = 1.40;
    private const double BasePillHeight = 48.0;
    private const double BaseIconSize = 32.0;
    private const double BaseIconGap = 10.0;
    private const double BaseHorizontalPadding = 12.0;
    private const double BaseCornerRadius = 12.0;
    private const double BaseBottomMargin = 8.0;
    private const double BaseGearIconSize = 18.0;
    private const double BaseLeftUtilityIconSize = 16.0;
    private const double BaseClockFontSize = 12.0;

    private const double MaxHoverScaleBoost = 0.32;
    private const double MaxHoverLiftPx = 6.0;
    private const double MaxWavePushPx = 4.0;
    private const double HoverSmoothingSpeed = 20.0;
    private const double EntrySmoothingSpeed = 14.0;
    private const double IndicatorSmoothingSpeed = 16.0;
    private const double DragThresholdPx = 8.0;

    private static readonly Geometry VolumeOnGeometry = CreateFrozenGeometry("M14,3.23V5.29C16.89,6.15 19,8.83 19,12C19,15.17 16.89,17.84 14,18.7V20.77C18,19.86 21,16.28 21,12C21,7.72 18,4.14 14,3.23M16.5,12C16.5,10.23 15.5,8.71 14,7.97V16C15.5,15.29 16.5,13.76 16.5,12M3,9V15H7L12,20V4L7,9H3Z");
    private static readonly Geometry VolumeMutedGeometry = CreateFrozenGeometry("M12,4L9.91,6.09L12,8.18M4.27,3L3,4.27L7.73,9H3V15H7L12,20V13.27L16.25,17.53C15.58,18.04 14.83,18.46 14,18.7V20.77C15.38,20.45 16.63,19.82 17.68,18.96L19.73,21L21,19.73L12,10.73M19,12C19,12.94 18.8,13.82 18.46,14.64L19.97,16.15C20.62,14.91 21,13.5 21,12C21,7.72 18,4.14 14,3.23V5.29C16.89,6.15 19,8.83 19,12M16.5,12C16.5,10.23 15.5,8.71 14,7.97V10.18L16.45,12.63C16.5,12.43 16.5,12.21 16.5,12Z");

    private static Geometry CreateFrozenGeometry(string pathData)
    {
        var g = Geometry.Parse(pathData);
        g.Freeze();
        return g;
    }

    private static readonly CultureInfo PtBrCulture = new("pt-BR");

    private readonly ConfigService _configService = new();
    private readonly TaskbarService _taskbarService = new();
    private readonly AppBarService _appBarService = new();
    private readonly WindowTrackerService _windowTracker = new();
    private readonly AudioService _audioService = new();

    private readonly DispatcherTimer _refreshDebounceTimer;
    private readonly DispatcherTimer _fullscreenTimer;
    private readonly DispatcherTimer _guardTimer;
    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _trayPeekTimer;
    private readonly Stopwatch _animationClock = new();

    private DockConfig _config = new();
    private double _dockScale = 1.0;
    private bool _isHiddenForFullscreen;
    private bool _isAnimating;
    private double _lastFrameSeconds;
    private bool _isSyncingVolumeUi;
    private string _lastClockText = string.Empty;

    // Estado de redimensionamento nas bordas
    private ResizeEdge _activeResizeEdge = ResizeEdge.None;
    private POINT _dragStartCursor;
    private double _dragStartScale;

    // Estado de arraste para reordenar ícones
    private DockItemViewModel? _pressedItem;
    private UIElement? _pressedElement;
    private POINT _iconPressStartScreen;
    private double _dragAnchorScreenX;
    private bool _isDraggingIcon;

    public ObservableCollection<DockItemViewModel> DockItems { get; } = new();

    public double IconSize => Math.Round(BaseIconSize * _dockScale);
    private double BaseSlotWidth => (BaseIconSize + BaseIconGap) * _dockScale;

    public event PropertyChangedEventHandler? PropertyChanged;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;
        AppsItemsControl.ItemsSource = DockItems;

        _refreshDebounceTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(150)
        };
        _refreshDebounceTimer.Tick += (_, _) =>
        {
            _refreshDebounceTimer.Stop();
            SyncRunningWindows();
            UpdateFullscreenVisibility();
        };

        _fullscreenTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(800)
        };
        _fullscreenTimer.Tick += (_, _) => UpdateFullscreenVisibility();

        _guardTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        _guardTimer.Tick += (_, _) => _taskbarService.EnforceHiddenIfActive();

        // Alinha o timer do relógio para disparar apenas na virada do minuto (1x a cada 60s)
        _clockTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(60 - DateTime.Now.Second + 0.2)
        };
        _clockTimer.Tick += (_, _) =>
        {
            UpdateClockDisplay();
            _clockTimer.Interval = TimeSpan.FromSeconds(Math.Max(1.0, 60.2 - DateTime.Now.Second));
        };

        _trayPeekTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(10)
        };
        _trayPeekTimer.Tick += (_, _) =>
        {
            _trayPeekTimer.Stop();
            _taskbarService.SetTrayPeek(false);
            TrayPeekLabel.Text = "Bandeja";
        };

        LoadConfiguration();
        ApplyScale(_config.Scale, updateAppBar: false);
        UpdateClockDisplay(force: true);

        SourceInitialized += MainWindow_SourceInitialized;
        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    private void MainWindow_SourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        long exStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(exStyle | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW));
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        // Preserva o estado original real da taskbar mesmo após reinicialização abrupta do Windows
        int? persistedState = _config.TaskbarHiddenByDock ? _config.OriginalTaskbarState : null;
        _taskbarService.HideTaskbar(persistedState);
        _config.OriginalTaskbarState = _taskbarService.OriginalTaskbarState;
        _config.TaskbarHiddenByDock = true;
        SaveConfiguration();

        await Task.Delay(120);

        _appBarService.FullscreenStateChanged += isFs => Dispatcher.Invoke(() => SetFullscreenHidden(isFs));
        _appBarService.PositionChanged += () => Dispatcher.Invoke(PositionDock);
        _appBarService.Register(CalculateReservedPhysicalHeight());

        _windowTracker.WindowsChanged += ScheduleWindowRefresh;
        _windowTracker.Start();

        PositionDock();
        SyncRunningWindows(animateNewItems: false);
        UpdateFullscreenVisibility();

        _clockTimer.Start();
        _fullscreenTimer.Start();
        _guardTimer.Start();

        // Após o carregamento inicial estabilizar, devolve páginas de memória não usadas ao Windows
        await Task.Delay(3500);
        if (!_isHiddenForFullscreen)
            TrimWorkingSet(aggressive: false);
    }

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        StopAnimationLoop();
        _trayPeekTimer.Stop();
        _clockTimer.Stop();
        _fullscreenTimer.Stop();
        _guardTimer.Stop();
        _refreshDebounceTimer.Stop();
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;

        _windowTracker.WindowsChanged -= ScheduleWindowRefresh;
        _windowTracker.Dispose();
        _audioService.Dispose();
        _appBarService.Dispose();
        _taskbarService.Dispose();

        _config.TaskbarHiddenByDock = false;
        SaveConfiguration();
    }

    private void ScheduleWindowRefresh()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(ScheduleWindowRefresh);
            return;
        }

        _refreshDebounceTimer.Stop();
        _refreshDebounceTimer.Start();
    }

    private void UpdateClockDisplay(bool force = false)
    {
        var now = DateTime.Now;
        var hhmm = now.ToString("HH:mm", PtBrCulture);

        if (!force && hhmm == _lastClockText)
            return;

        _lastClockText = hhmm;
        PillClockText.Text = hhmm;
        ModalTimeText.Text = hhmm;

        var shortDate = now.ToString("ddd, dd MMM", PtBrCulture).TrimEnd('.');
        ModalDateText.Text = char.ToUpper(shortDate[0], PtBrCulture) + shortDate[1..];

        var fullDate = now.ToString("dddd, dd 'de' MMMM 'de' yyyy", PtBrCulture);
        ClockToolTip.Content = char.ToUpper(fullDate[0], PtBrCulture) + fullDate[1..];
    }

    private void SyncModalSystemState()
    {
        UpdateClockDisplay(force: true);

        // Volume
        _isSyncingVolumeUi = true;
        try
        {
            int vol = _audioService.GetVolumePercent();
            bool muted = _audioService.IsMuted();
            VolumeSlider.Value = vol;
            UpdateVolumeVisual(vol, muted);
        }
        finally
        {
            _isSyncingVolumeUi = false;
        }

        // Bateria
        var battery = SystemControlsService.GetBatteryInfo();
        if (battery.HasBattery)
        {
            BatteryPanel.Visibility = Visibility.Visible;
            BatteryText.Text = battery.IsCharging ? $"{battery.Percent}% ⚡" : $"{battery.Percent}%";
        }
        else
        {
            BatteryPanel.Visibility = Visibility.Collapsed;
        }

        // Estado da bandeja temporária e inicialização
        TrayPeekLabel.Text = _taskbarService.IsPeekingTray ? "Ocultar" : "Bandeja";
        StartupToggle.IsChecked = SystemControlsService.IsStartupEnabled();
    }

    private void UpdateVolumeVisual(int percent, bool muted)
    {
        VolumePercentText.Text = muted ? "Mudo" : $"{percent}%";
        VolumeIconPath.Data = muted || percent == 0 ? VolumeMutedGeometry : VolumeOnGeometry;
    }

    private void LoadConfiguration()
    {
        _config = _configService.Load();
        DockItems.Clear();

        var initialSlot = BaseSlotWidth;
        foreach (var app in _config.PinnedApps)
        {
            DockItems.Add(new DockItemViewModel
            {
                Name = app.Name,
                ExecutablePath = app.Path,
                Arguments = app.Arguments,
                Icon = IconExtractor.GetIcon(app.Path),
                IsPinned = true,
                EntryProgress = 1.0,
                TargetEntryProgress = 1.0,
                SlotWidth = initialSlot
            });
        }
    }

    private void SaveConfiguration()
    {
        _config.Scale = Math.Round(_dockScale, 3);
        _config.PinnedApps = DockItems
            .Where(item => item.IsPinned && !item.IsExiting)
            .Select(item => new PinnedAppItem
            {
                Name = item.Name,
                Path = item.ExecutablePath,
                Arguments = item.Arguments
            })
            .ToList();

        _configService.Save(_config);
    }

    private void SyncRunningWindows(bool animateNewItems = true)
    {
        var openWindows = _windowTracker.GetOpenWindows();

        var groupedByExe = openWindows
            .GroupBy(w => NormalizePath(w.ExecutablePath), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        bool needsAnimation = false;

        foreach (var item in DockItems)
        {
            var key = NormalizePath(item.ExecutablePath);
            if (groupedByExe.TryGetValue(key, out var windows))
            {
                bool wasExiting = item.IsExiting;
                item.IsExiting = false;
                item.TargetEntryProgress = 1.0;

                item.WindowHandles.Clear();
                item.WindowHandles.AddRange(windows.Select(w => w.Hwnd));
                item.IsRunning = true;
                bool focused = windows.Any(w => w.IsFocused);
                if (item.IsFocused != focused || wasExiting)
                    needsAnimation = true;
                item.IsFocused = focused;

                if (item.Icon is null)
                    item.Icon = windows.FirstOrDefault(w => w.Icon is not null)?.Icon;

                groupedByExe.Remove(key);
            }
            else
            {
                item.WindowHandles.Clear();
                if (item.IsRunning || item.IsFocused)
                    needsAnimation = true;
                item.IsRunning = false;
                item.IsFocused = false;

                if (!item.IsPinned && !item.IsExiting)
                {
                    item.IsExiting = true;
                    item.TargetEntryProgress = 0.0;
                    needsAnimation = true;
                }
            }
        }

        foreach (var kvp in groupedByExe)
        {
            var windows = kvp.Value;
            var first = windows[0];
            bool focused = windows.Any(w => w.IsFocused);

            var newItem = new DockItemViewModel
            {
                Name = first.AppName,
                ExecutablePath = first.ExecutablePath,
                Icon = first.Icon,
                IsPinned = false,
                IsRunning = true,
                IsFocused = focused,
                CurrentIndicatorWidth = focused ? 12.0 : 4.0,
                EntryProgress = animateNewItems ? 0.01 : 1.0,
                TargetEntryProgress = 1.0,
                SlotWidth = animateNewItems ? 0.0 : BaseSlotWidth
            };
            newItem.WindowHandles.AddRange(windows.Select(w => w.Hwnd));
            DockItems.Add(newItem);

            if (animateNewItems)
                needsAnimation = true;
        }

        if (needsAnimation)
            StartAnimationLoop();
    }

    // --- Motor de animações GPU sob demanda ---

    private void StartAnimationLoop()
    {
        if (_isAnimating)
            return;

        _isAnimating = true;
        _animationClock.Restart();
        _lastFrameSeconds = 0.0;
        CompositionTarget.Rendering += OnAnimationFrame;
    }

    private void StopAnimationLoop()
    {
        if (!_isAnimating)
            return;

        _isAnimating = false;
        CompositionTarget.Rendering -= OnAnimationFrame;
        _animationClock.Stop();
    }

    private void OnAnimationFrame(object? sender, EventArgs e)
    {
        double now = _animationClock.Elapsed.TotalSeconds;
        double dt = Math.Clamp(now - _lastFrameSeconds, 0.001, 0.05);
        _lastFrameSeconds = now;

        double hoverAlpha = 1.0 - Math.Exp(-HoverSmoothingSpeed * dt);
        double entryAlpha = 1.0 - Math.Exp(-EntrySmoothingSpeed * dt);
        double indicatorAlpha = 1.0 - Math.Exp(-IndicatorSmoothingSpeed * dt);

        double baseSlot = BaseSlotWidth;

        bool anyActive = false;
        List<DockItemViewModel>? exitedItems = null;

        for (int i = 0; i < DockItems.Count; i++)
        {
            var item = DockItems[i];

            double targetScale = item.IsDragged
                ? 1.15
                : item.IsPressed
                    ? 0.92
                    : item.TargetScale;

            item.CurrentScale = LerpSnap(item.CurrentScale, targetScale, hoverAlpha, 0.002, out bool scaleMoving);

            double bounceY = 0.0;
            bool bouncing = false;
            if (item.BounceElapsed >= 0.0)
            {
                item.BounceElapsed += dt;
                if (item.BounceElapsed >= item.BounceDuration)
                {
                    item.BounceElapsed = -1.0;
                }
                else
                {
                    double t = item.BounceElapsed / item.BounceDuration;
                    bounceY = -Math.Sin(t * Math.PI) * 8.0 * _dockScale;
                    bouncing = true;
                }
            }

            double targetY = item.IsDragged ? -4.0 * _dockScale : item.TargetTranslateY;
            item.BaseTranslateY = LerpSnap(item.BaseTranslateY, targetY, hoverAlpha, 0.05, out bool yMoving);
            item.CurrentTranslateY = item.BaseTranslateY + bounceY;

            double targetWaveX = item.IsDragged ? 0.0 : item.TargetWaveX;
            item.WaveTranslateX = LerpSnap(item.WaveTranslateX, targetWaveX, hoverAlpha, 0.05, out bool xMoving);
            item.CurrentTranslateX = item.WaveTranslateX + item.DragOffsetX;

            double nextEntry = LerpSnap(item.EntryProgress, item.TargetEntryProgress, entryAlpha, 0.005, out bool entryMoving);
            item.EntryProgress = nextEntry;

            double desiredSlotWidth = baseSlot * nextEntry;
            if (Math.Abs(item.SlotWidth - desiredSlotWidth) > 0.25)
                item.SlotWidth = desiredSlotWidth;

            item.CurrentIndicatorWidth = LerpSnap(item.CurrentIndicatorWidth, item.TargetIndicatorWidth, indicatorAlpha, 0.05, out bool indMoving);

            int desiredZ = item.IsDragged
                ? 100
                : item.CurrentScale > 1.02
                    ? (int)Math.Round((item.CurrentScale - 1.0) * 100)
                    : 0;
            if (item.ZIndex != desiredZ)
                item.ZIndex = desiredZ;

            if (item.IsExiting && item.EntryProgress <= 0.01)
            {
                exitedItems ??= new List<DockItemViewModel>();
                exitedItems.Add(item);
            }

            if (scaleMoving || yMoving || xMoving || entryMoving || indMoving || bouncing)
                anyActive = true;
        }

        if (exitedItems is not null)
        {
            foreach (var exited in exitedItems)
                DockItems.Remove(exited);
        }

        if (!anyActive)
            StopAnimationLoop();
    }

    private static double LerpSnap(double current, double target, double alpha, double epsilon, out bool stillMoving)
    {
        double diff = target - current;
        if (Math.Abs(diff) <= epsilon)
        {
            stillMoving = false;
            return target;
        }

        stillMoving = true;
        return current + diff * alpha;
    }

    // --- Efeito de onda/zoom estilo Apple no hover ---

    private void DockPill_MouseMove(object sender, MouseEventArgs e)
    {
        if (_activeResizeEdge != ResizeEdge.None || _isDraggingIcon || GearPopup.IsOpen)
            return;

        UpdateWaveTargets(e.GetPosition(AppsItemsControl));
    }

    private void DockPill_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_isDraggingIcon)
            return;

        ResetWaveTargets();
    }

    private void UpdateWaveTargets(Point posInItemsControl)
    {
        int count = DockItems.Count;
        if (count == 0)
            return;

        double totalActualWidth = AppsItemsControl.ActualWidth;
        if (totalActualWidth <= 1.0)
            return;

        if (posInItemsControl.X < -6 || posInItemsControl.X > totalActualWidth + 4)
        {
            ResetWaveTargets();
            return;
        }

        double baseSlot = BaseSlotWidth;
        double sigma = baseSlot * 1.15;
        double twoSigmaSq = 2.0 * sigma * sigma;

        for (int i = 0; i < count; i++)
        {
            var item = DockItems[i];
            if (item.IsExiting)
                continue;

            double center = (i + 0.5) * baseSlot;
            double signedDist = center - posInItemsControl.X;
            double influence = Math.Exp(-(signedDist * signedDist) / twoSigmaSq);
            if (influence < 0.015)
                influence = 0.0;

            item.TargetScale = 1.0 + MaxHoverScaleBoost * influence;
            item.TargetTranslateY = -MaxHoverLiftPx * _dockScale * influence;

            double normDist = signedDist / sigma;
            double push = normDist * Math.Exp(-(normDist * normDist) * 0.7) * MaxWavePushPx * _dockScale;
            item.TargetWaveX = Math.Abs(push) < 0.1 ? 0.0 : push;
        }

        StartAnimationLoop();
    }

    private void ResetWaveTargets()
    {
        bool needsAnim = false;
        foreach (var item in DockItems)
        {
            if (Math.Abs(item.TargetScale - 1.0) > 0.001 ||
                Math.Abs(item.TargetTranslateY) > 0.01 ||
                Math.Abs(item.TargetWaveX) > 0.01)
                needsAnim = true;

            item.TargetScale = 1.0;
            item.TargetTranslateY = 0.0;
            item.TargetWaveX = 0.0;
        }

        if (needsAnim)
            StartAnimationLoop();
    }

    // --- Clique e Arraste para reordenar ícones ---

    private void AppSlot_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement element || element.Tag is not DockItemViewModel item)
            return;

        _pressedItem = item;
        _pressedElement = element;
        _isDraggingIcon = false;
        GetCursorPos(out _iconPressStartScreen);
        _dragAnchorScreenX = _iconPressStartScreen.X;

        item.IsPressed = true;
        element.CaptureMouse();
        StartAnimationLoop();
        e.Handled = true;
    }

    private void AppSlot_MouseMove(object sender, MouseEventArgs e)
    {
        if (_pressedItem is null || e.LeftButton != MouseButtonState.Pressed)
            return;

        GetCursorPos(out var currentScreen);
        var dpi = VisualTreeHelper.GetDpi(this);
        double totalDxLogical = (currentScreen.X - _iconPressStartScreen.X) / dpi.DpiScaleX;

        if (!_isDraggingIcon)
        {
            if (Math.Abs(totalDxLogical) >= DragThresholdPx)
            {
                _isDraggingIcon = true;
                _pressedItem.IsPressed = false;
                _pressedItem.IsDragged = true;
                _dragAnchorScreenX = currentScreen.X;
                ResetWaveTargets();
                StartAnimationLoop();
            }
            else
            {
                return;
            }
        }

        double offsetLogical = (currentScreen.X - _dragAnchorScreenX) / dpi.DpiScaleX;
        double slotStep = BaseSlotWidth;
        int currentIndex = DockItems.IndexOf(_pressedItem);

        if (currentIndex >= 0)
        {
            if (offsetLogical > slotStep * 0.55 && currentIndex < DockItems.Count - 1)
            {
                DockItems.Move(currentIndex, currentIndex + 1);
                _dragAnchorScreenX += slotStep * dpi.DpiScaleX;
                offsetLogical -= slotStep;
            }
            else if (offsetLogical < -slotStep * 0.55 && currentIndex > 0)
            {
                DockItems.Move(currentIndex, currentIndex - 1);
                _dragAnchorScreenX -= slotStep * dpi.DpiScaleX;
                offsetLogical += slotStep;
            }
        }

        _pressedItem.DragOffsetX = Math.Clamp(offsetLogical, -slotStep * 0.7, slotStep * 0.7);
        _pressedItem.CurrentTranslateX = _pressedItem.DragOffsetX;
    }

    private void AppSlot_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_pressedItem is null)
            return;

        var item = _pressedItem;
        bool wasDragging = _isDraggingIcon;

        FinishIconInteraction();

        if (wasDragging)
        {
            SaveConfiguration();
        }
        else
        {
            if (item.IsRunning && item.WindowHandles.Count > 0)
            {
                WindowTrackerService.ActivateOrToggle(item.WindowHandles);
                ScheduleWindowRefresh();
            }
            else
            {
                item.TriggerLaunchBounce();
                StartAnimationLoop();
                LaunchApp(item);
            }
        }

        e.Handled = true;
    }

    private void AppSlot_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_pressedItem is not null)
        {
            bool wasDragging = _isDraggingIcon;
            FinishIconInteraction();
            if (wasDragging)
                SaveConfiguration();
        }
    }

    private void FinishIconInteraction()
    {
        if (_pressedItem is not null)
        {
            _pressedItem.IsPressed = false;
            _pressedItem.IsDragged = false;
            _pressedItem.DragOffsetX = 0.0;
        }

        if (_pressedElement is not null && _pressedElement.IsMouseCaptured)
            _pressedElement.ReleaseMouseCapture();

        _pressedItem = null;
        _pressedElement = null;
        _isDraggingIcon = false;
        StartAnimationLoop();
    }

    // --- Arrastar arquivos (.exe / .lnk) para fixar na dock ---

    private void DockPill_DragEnter(object sender, DragEventArgs e)
    {
        if (HasDroppableApps(e))
        {
            e.Effects = DragDropEffects.Copy;
            DockPill.BorderBrush = (Brush)FindResource("ResizeHighlightBorderBrush");
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void DockPill_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = HasDroppableApps(e) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void DockPill_DragLeave(object sender, DragEventArgs e)
    {
        if (_activeResizeEdge == ResizeEdge.None)
            DockPill.BorderBrush = (Brush)FindResource("SubtleBorderBrush");
    }

    private void DockPill_Drop(object sender, DragEventArgs e)
    {
        DockPill.BorderBrush = (Brush)FindResource("SubtleBorderBrush");

        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
            return;

        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files)
            return;

        bool changed = false;
        foreach (var file in files)
        {
            var ext = Path.GetExtension(file);
            if (!string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(ext, ".lnk", StringComparison.OrdinalIgnoreCase))
                continue;

            PinAppPath(file);
            changed = true;
        }

        if (changed)
        {
            SaveConfiguration();
            SyncRunningWindows();
        }
    }

    private static bool HasDroppableApps(DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
            return false;

        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files)
            return false;

        return files.Any(f =>
            string.Equals(Path.GetExtension(f), ".exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Path.GetExtension(f), ".lnk", StringComparison.OrdinalIgnoreCase));
    }

    private void PinAppPath(string filePath)
    {
        var displayName = Path.GetFileNameWithoutExtension(filePath);
        var resolved = ShortcutResolver.Resolve(filePath);
        var targetPath = resolved.TargetPath;
        var normalized = NormalizePath(targetPath);

        var existing = DockItems.FirstOrDefault(i =>
            !i.IsExiting && string.Equals(NormalizePath(i.ExecutablePath), normalized, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            existing.IsPinned = true;
            return;
        }

        DockItems.Add(new DockItemViewModel
        {
            Name = displayName,
            ExecutablePath = targetPath,
            Arguments = resolved.Arguments,
            Icon = IconExtractor.GetIcon(targetPath, resolved.IconPath, resolved.IconIndex),
            IsPinned = true,
            EntryProgress = 0.01,
            TargetEntryProgress = 1.0,
            SlotWidth = 0.0
        });
        StartAnimationLoop();
    }

    // --- Iniciar, Pesquisar, Engrenagem, Relógio e Controles do Modal (Fase 4) ---

    private void StartMenuButton_Click(object sender, RoutedEventArgs e)
    {
        GearPopup.IsOpen = false;
        SystemControlsService.OpenStartMenu();
    }

    private void SearchButton_Click(object sender, RoutedEventArgs e)
    {
        GearPopup.IsOpen = false;
        SystemControlsService.OpenSearch();
    }

    private void GearButton_Click(object sender, RoutedEventArgs e)
    {
        GearPopup.IsOpen = !GearPopup.IsOpen;
    }

    private void ClockButton_Click(object sender, RoutedEventArgs e)
    {
        GearPopup.IsOpen = false;
        SystemControlsService.OpenNotificationCenter();
    }

    private void GearPopup_Opened(object? sender, EventArgs e)
    {
        ResetWaveTargets();
        MainModalPanel.Visibility = Visibility.Visible;
        DockSettingsPanel.Visibility = Visibility.Collapsed;
        SyncModalSystemState();

        AnimateGearRotation(45.0);

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(160);

        GearModalCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, duration) { EasingFunction = ease });
        GearModalTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8.0, 0.0, duration) { EasingFunction = ease });
    }

    private void GearPopup_Closed(object? sender, EventArgs e)
    {
        AnimateGearRotation(0.0);
    }

    private void GearPopup_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            GearPopup.IsOpen = false;
            e.Handled = true;
        }
    }

    private void AnimateGearRotation(double targetAngle)
    {
        var anim = new DoubleAnimation(targetAngle, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        GearRotateTransform.BeginAnimation(RotateTransform.AngleProperty, anim);
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isSyncingVolumeUi)
            return;

        int vol = (int)Math.Round(e.NewValue);
        _audioService.SetVolumePercent(vol);
        UpdateVolumeVisual(vol, muted: vol == 0);
    }

    private void MuteButton_Click(object sender, RoutedEventArgs e)
    {
        bool muted = _audioService.ToggleMute();
        int vol = _audioService.GetVolumePercent();
        UpdateVolumeVisual(vol, muted);
    }

    private void QuickSettings_Click(object sender, RoutedEventArgs e)
    {
        GearPopup.IsOpen = false;
        SystemControlsService.OpenQuickSettings();
    }

    private void Notifications_Click(object sender, RoutedEventArgs e)
    {
        GearPopup.IsOpen = false;
        SystemControlsService.OpenNotificationCenter();
    }

    private void NetworkSettings_Click(object sender, RoutedEventArgs e)
    {
        GearPopup.IsOpen = false;
        SystemControlsService.OpenWindowsSettings("ms-settings:network");
    }

    private void OpenWindowsSettings_Click(object sender, RoutedEventArgs e)
    {
        GearPopup.IsOpen = false;
        SystemControlsService.OpenWindowsSettings("ms-settings:");
    }

    private void TrayPeek_Click(object sender, RoutedEventArgs e)
    {
        GearPopup.IsOpen = false;

        if (_taskbarService.IsPeekingTray)
        {
            _trayPeekTimer.Stop();
            _taskbarService.SetTrayPeek(false);
            TrayPeekLabel.Text = "Bandeja";
        }
        else
        {
            _taskbarService.SetTrayPeek(true);
            TrayPeekLabel.Text = "Ocultar";
            _trayPeekTimer.Stop();
            _trayPeekTimer.Start();
        }
    }

    private void ShowDockSettings_Click(object sender, RoutedEventArgs e)
    {
        StartupToggle.IsChecked = SystemControlsService.IsStartupEnabled();
        MainModalPanel.Visibility = Visibility.Collapsed;
        DockSettingsPanel.Visibility = Visibility.Visible;
    }

    private void BackToMainModal_Click(object sender, RoutedEventArgs e)
    {
        DockSettingsPanel.Visibility = Visibility.Collapsed;
        MainModalPanel.Visibility = Visibility.Visible;
    }

    private void StartupToggle_Click(object sender, RoutedEventArgs e)
    {
        bool enabled = StartupToggle.IsChecked == true;
        SystemControlsService.SetStartupEnabled(enabled);
    }

    // --- Tela cheia, escala e posicionamento ---

    private void UpdateFullscreenVisibility()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        bool isFullscreen = _appBarService.IsFullscreenActive(hwnd);
        SetFullscreenHidden(isFullscreen);
    }

    private void SetFullscreenHidden(bool hide)
    {
        if (_isHiddenForFullscreen == hide)
            return;

        _isHiddenForFullscreen = hide;
        if (hide)
        {
            // MODO JOGO / TELA CHEIA: hiberna completamente a dock (0% CPU, 0% GPU, RAM enxuta, sem hooks)
            GearPopup.IsOpen = false;
            StopAnimationLoop();
            _clockTimer.Stop();
            _guardTimer.Stop();
            _refreshDebounceTimer.Stop();
            _windowTracker.Pause();
            _fullscreenTimer.Interval = TimeSpan.FromMilliseconds(1500);
            Visibility = Visibility.Hidden;

            try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.Idle; } catch { }
            TrimWorkingSet(aggressive: true);
        }
        else
        {
            // Saiu do jogo/tela cheia: acorda imediatamente
            try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.Normal; } catch { }
            _fullscreenTimer.Interval = TimeSpan.FromMilliseconds(800);
            _windowTracker.Resume();
            _clockTimer.Interval = TimeSpan.FromSeconds(Math.Max(1.0, 60.2 - DateTime.Now.Second));
            _clockTimer.Start();
            _guardTimer.Start();

            UpdateClockDisplay(force: true);
            SyncRunningWindows(animateNewItems: false);
            Visibility = Visibility.Visible;
            PositionDock();
        }
    }

    private static void TrimWorkingSet(bool aggressive)
    {
        try
        {
            if (aggressive)
                GC.Collect(2, GCCollectionMode.Aggressive, blocking: false, compacting: true);
            else
                GC.Collect(2, GCCollectionMode.Optimized, blocking: false);

            SetProcessWorkingSetSize(GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1));
        }
        catch
        {
            // Best-effort memory trim
        }
    }

    private void ApplyScale(double scale, bool updateAppBar = true)
    {
        _dockScale = Math.Clamp(scale, MinScale, MaxScale);

        var pillHeight = Math.Round(BasePillHeight * _dockScale);
        var cornerRadius = Math.Round(BaseCornerRadius * _dockScale);
        var hPad = Math.Round(BaseHorizontalPadding * _dockScale);
        var gearSize = Math.Round(BaseGearIconSize * _dockScale);
        var leftUtilSize = Math.Round(BaseLeftUtilityIconSize * _dockScale);

        DockPill.Height = pillHeight;
        DockPill.CornerRadius = new CornerRadius(cornerRadius);
        DockPill.Padding = new Thickness(Math.Max(8, hPad - 2), 0, Math.Max(8, hPad - 2), 0);

        var divHeight = Math.Round(pillHeight * 0.55);
        var divMargin = Math.Round(6 * _dockScale);
        LeftPillDivider.Height = divHeight;
        LeftPillDivider.Margin = new Thickness(divMargin, 0, divMargin, 0);
        PillDivider.Height = divHeight;
        PillDivider.Margin = new Thickness(divMargin, 0, divMargin, 0);

        StartIconBox.Width = leftUtilSize;
        StartIconBox.Height = leftUtilSize;
        SearchIconBox.Width = leftUtilSize;
        SearchIconBox.Height = leftUtilSize;

        GearIconBox.Width = gearSize;
        GearIconBox.Height = gearSize;

        PillClockText.FontSize = Math.Max(10.5, Math.Round(BaseClockFontSize * _dockScale, 1));
        ScaleStatusText.Text = $"{Math.Round(_dockScale * 100)}%";

        var baseSlot = BaseSlotWidth;
        foreach (var item in DockItems)
        {
            if (!item.IsExiting)
                item.SlotWidth = baseSlot * item.EntryProgress;
        }

        OnPropertyChanged(nameof(IconSize));

        UpdateLayout();
        PositionDock();

        if (updateAppBar)
            _appBarService.UpdateReservedHeight(CalculateReservedPhysicalHeight());
    }

    private int CalculateReservedPhysicalHeight()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        double logicalHeight = (BasePillHeight + BaseBottomMargin + 4.0) * _dockScale;
        return (int)Math.Ceiling(logicalHeight * dpi.DpiScaleY);
    }

    private void PositionDock()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0)
            return;

        var screenWidth = SystemParameters.PrimaryScreenWidth;
        var screenHeight = SystemParameters.PrimaryScreenHeight;
        var bottomMargin = Math.Round(BaseBottomMargin * _dockScale);

        Left = Math.Round((screenWidth - ActualWidth) / 2.0);
        Top = Math.Round(screenHeight - ActualHeight + OuterContainer.Margin.Bottom - bottomMargin);
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        PositionDock();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.Invoke(() =>
        {
            _taskbarService.EnforceHiddenIfActive();
            _appBarService.UpdateReservedHeight(CalculateReservedPhysicalHeight());
            PositionDock();
        });
    }

    // --- Menus de contexto e ações ---

    private void ContextLaunchNew_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: DockItemViewModel item })
        {
            item.TriggerLaunchBounce();
            StartAnimationLoop();
            LaunchApp(item);
        }
    }

    private void ContextTogglePin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: DockItemViewModel item })
            return;

        item.IsPinned = !item.IsPinned;
        if (!item.IsPinned && !item.IsRunning)
        {
            item.IsExiting = true;
            item.TargetEntryProgress = 0.0;
            StartAnimationLoop();
        }

        SaveConfiguration();
    }

    private void ContextCloseApp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: DockItemViewModel item } && item.WindowHandles.Count > 0)
        {
            WindowTrackerService.CloseWindows(item.WindowHandles);
            ScheduleWindowRefresh();
        }
    }

    private static void LaunchApp(DockItemViewModel item)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = item.ExecutablePath,
                Arguments = item.Arguments,
                UseShellExecute = true
            };
            Process.Start(psi);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Não foi possível abrir \"{item.Name}\".\n{ex.Message}",
                "MinimalDock",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void AddApp_Click(object sender, RoutedEventArgs e)
    {
        GearPopup.IsOpen = false;

        var dialog = new OpenFileDialog
        {
            Title = "Escolher aplicativo para fixar na dock",
            Filter = "Aplicativos e Atalhos (*.exe;*.lnk)|*.exe;*.lnk|Todos os arquivos (*.*)|*.*",
            DereferenceLinks = true
        };

        if (dialog.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dialog.FileName))
        {
            PinAppPath(dialog.FileName);
            SaveConfiguration();
            SyncRunningWindows();
        }
    }

    private void ResetScale_Click(object sender, RoutedEventArgs e)
    {
        GearPopup.IsOpen = false;
        ApplyScale(1.0);
        SaveConfiguration();
    }

    private void ExitDock_Click(object sender, RoutedEventArgs e)
    {
        GearPopup.IsOpen = false;
        Close();
    }

    // --- Redimensionamento por arraste nas bordas ---

    private void ResizeGrip_MouseEnter(object sender, MouseEventArgs e)
    {
        DockPill.BorderBrush = (Brush)FindResource("ResizeHighlightBorderBrush");
    }

    private void ResizeGrip_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_activeResizeEdge == ResizeEdge.None)
            DockPill.BorderBrush = (Brush)FindResource("SubtleBorderBrush");
    }

    private void TopResizeGrip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        => BeginResize(ResizeEdge.Top, (UIElement)sender, e);

    private void LeftResizeGrip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        => BeginResize(ResizeEdge.Left, (UIElement)sender, e);

    private void RightResizeGrip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        => BeginResize(ResizeEdge.Right, (UIElement)sender, e);

    private void BeginResize(ResizeEdge edge, UIElement grip, MouseButtonEventArgs e)
    {
        _activeResizeEdge = edge;
        ResetWaveTargets();
        GetCursorPos(out _dragStartCursor);
        _dragStartScale = _dockScale;
        DockPill.BorderBrush = (Brush)FindResource("ResizeHighlightBorderBrush");
        grip.CaptureMouse();
        e.Handled = true;
    }

    private void ResizeGrip_MouseMove(object sender, MouseEventArgs e)
    {
        if (_activeResizeEdge == ResizeEdge.None)
            return;

        GetCursorPos(out var current);
        double deltaScale = _activeResizeEdge switch
        {
            ResizeEdge.Top => (_dragStartCursor.Y - current.Y) / 70.0,
            ResizeEdge.Right => (current.X - _dragStartCursor.X) / 180.0,
            ResizeEdge.Left => (_dragStartCursor.X - current.X) / 180.0,
            _ => 0.0
        };

        ApplyScale(_dragStartScale + deltaScale, updateAppBar: false);
    }

    private void ResizeGrip_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_activeResizeEdge == ResizeEdge.None)
            return;

        _activeResizeEdge = ResizeEdge.None;
        ((UIElement)sender).ReleaseMouseCapture();
        DockPill.BorderBrush = (Brush)FindResource("SubtleBorderBrush");
        _appBarService.UpdateReservedHeight(CalculateReservedPhysicalHeight());
        SaveConfiguration();
        e.Handled = true;
    }

    private static string NormalizePath(string path)
    {
        try
        {
            return Path.GetFullPath(path).TrimEnd('\\');
        }
        catch
        {
            return path.Trim();
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private enum ResizeEdge
    {
        None,
        Top,
        Left,
        Right
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);
}
