using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;

namespace MinimalDock.Models;

public sealed class DockItemViewModel : INotifyPropertyChanged
{
    private static readonly Brush FocusedIndicatorBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
    private static readonly Brush OpenIndicatorBrush = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF));

    static DockItemViewModel()
    {
        FocusedIndicatorBrush.Freeze();
        OpenIndicatorBrush.Freeze();
    }

    private string _name = string.Empty;
    private string _executablePath = string.Empty;
    private string _arguments = string.Empty;
    private ImageSource? _icon;
    private bool _isPinned;
    private bool _isRunning;
    private bool _isFocused;

    // Estado de animação GPU (sem redimensionar a janela durante o hover)
    private double _currentScale = 1.0;
    private double _currentTranslateY;
    private double _currentTranslateX;
    private double _entryProgress = 1.0;
    private double _currentIndicatorWidth = 4.0;
    private double _slotWidth = 42.0;
    private int _zIndex;

    public List<IntPtr> WindowHandles { get; } = new();

    public double TargetScale { get; set; } = 1.0;
    public double TargetTranslateY { get; set; }
    public double TargetWaveX { get; set; }
    public double BaseTranslateY { get; set; }
    public double WaveTranslateX { get; set; }
    public double DragOffsetX { get; set; }
    public double TargetEntryProgress { get; set; } = 1.0;
    public bool IsExiting { get; set; }
    public bool IsPressed { get; set; }
    public bool IsDragged { get; set; }

    public double BounceElapsed { get; set; } = -1.0;
    public double BounceDuration { get; set; } = 0.34;

    public string Name
    {
        get => _name;
        set => SetField(ref _name, value);
    }

    public string ExecutablePath
    {
        get => _executablePath;
        set => SetField(ref _executablePath, value);
    }

    public string Arguments
    {
        get => _arguments;
        set => SetField(ref _arguments, value);
    }

    public ImageSource? Icon
    {
        get => _icon;
        set => SetField(ref _icon, value);
    }

    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            if (SetField(ref _isPinned, value))
                OnPropertyChanged(nameof(PinToggleLabel));
        }
    }

    public bool IsRunning
    {
        get => _isRunning;
        set
        {
            if (SetField(ref _isRunning, value))
            {
                OnPropertyChanged(nameof(IndicatorVisibility));
                OnPropertyChanged(nameof(CloseMenuVisibility));
            }
        }
    }

    public bool IsFocused
    {
        get => _isFocused;
        set
        {
            if (SetField(ref _isFocused, value))
                OnPropertyChanged(nameof(IndicatorBrush));
        }
    }

    public double CurrentScale
    {
        get => _currentScale;
        set
        {
            if (SetField(ref _currentScale, value))
                OnPropertyChanged(nameof(RenderScale));
        }
    }

    public double CurrentTranslateY
    {
        get => _currentTranslateY;
        set => SetField(ref _currentTranslateY, value);
    }

    public double CurrentTranslateX
    {
        get => _currentTranslateX;
        set => SetField(ref _currentTranslateX, value);
    }

    public double EntryProgress
    {
        get => _entryProgress;
        set
        {
            if (SetField(ref _entryProgress, value))
            {
                OnPropertyChanged(nameof(RenderScale));
                OnPropertyChanged(nameof(ItemOpacity));
            }
        }
    }

    public double SlotWidth
    {
        get => _slotWidth;
        set => SetField(ref _slotWidth, value);
    }

    public double CurrentIndicatorWidth
    {
        get => _currentIndicatorWidth;
        set => SetField(ref _currentIndicatorWidth, value);
    }

    public int ZIndex
    {
        get => _zIndex;
        set => SetField(ref _zIndex, value);
    }

    public double RenderScale => _currentScale * (0.55 + 0.45 * _entryProgress);
    public double ItemOpacity => _entryProgress;

    public Visibility IndicatorVisibility => IsRunning ? Visibility.Visible : Visibility.Hidden;
    public Visibility CloseMenuVisibility => IsRunning ? Visibility.Visible : Visibility.Collapsed;
    public double TargetIndicatorWidth => IsFocused ? 12.0 : 4.0;
    public Brush IndicatorBrush => IsFocused ? FocusedIndicatorBrush : OpenIndicatorBrush;
    public string PinToggleLabel => IsPinned ? "Desafixar da dock" : "Fixar na dock";

    public void TriggerLaunchBounce()
    {
        BounceElapsed = 0.0;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
