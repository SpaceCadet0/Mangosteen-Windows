using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Mangosteen.Core;
using Mangosteen.Core.Imaging;
using Mangosteen.Core.Media;
using Mangosteen.Media;

namespace Mangosteen.Tools;

/// <summary>
/// Watermark: text, a logo or both on photos and videos, as one mark or a mosaic; on a video the mark can move. The
/// settings are kept for the next time.
/// </summary>
internal sealed class WatermarkTool : ToolWindow
{
    /// <summary>For the CI snapshots: "tiled" or "motion" opens the window with those settings.</summary>
    public static string? SnapshotDemo;

    private const int PreviewSide = 900;
    private readonly List<string> _files;
    private readonly Jobs _jobs;
    private readonly WatermarkSettings _initial;
    private readonly bool _hasVideo;
    private readonly bool _showsVideo;
    private readonly Image _preview;
    private readonly DispatcherTimer _debounce;
    private readonly PreviewScheduler<BitmapSource> _frames;
    /// <summary>With the settings beside it the window still fits a screen 1024 wide, where a wider one would be cut off.</summary>
    private const double PreviewWidth = 440;

    private readonly Slider _time = new() { Minimum = 0, Maximum = 1, IsEnabled = false, Margin = new Thickness(0, 10, 0, 0), ToolTip = L("Preview frame") };
    private readonly RadioButton[] _contents;
    private readonly TextBox _text;
    private readonly ComboBox _font = new() { MaxDropDownHeight = 360 };
    private readonly CheckBox _bold;
    private readonly CheckBox _shadow;
    private readonly Swatches _color;
    private readonly TextBlock _logoName = new() { Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly RadioButton[] _layouts;
    private readonly ComboBox _motion = new();
    private readonly ToggleButton[] _anchors;
    private readonly Slider _size, _opacity, _rotation, _margin, _spacing, _period;
    private readonly FrameworkElement _textRow, _fontRow, _colorRow, _logoRow, _motionRow, _anchorRow, _marginRow, _spacingRow, _periodRow;
    private readonly TextBlock _hint = Note("");
    private WatermarkAnchor _anchor;
    private string? _logoPath;
    private BitmapSource? _logo;
    private string? _logoError;
    private Bgra? _frame;
    private double _duration;
    private readonly bool _ready;
    private bool _settled;

    public WatermarkTool(IReadOnlyList<string> files, Jobs jobs) : base(L("Watermark"), files, L("Save"))
    {
        _files = files.Where(f => FileFormats.Detect(f) is { } format && WheelCatalog.CanWatermark(format)).ToList();
        _jobs = jobs;
        _hasVideo = _files.Any(IsVideo);
        _showsVideo = _files.Count > 0 && IsVideo(_files[0]);
        StatusText = WheelCatalog.FileCount(_files.Count);
        var settings = _initial = Demo(WatermarkRenderer.Saved());

        var (frame, image) = PreviewPane(PreviewWidth, 400);
        _preview = image;
        _debounce = new DispatcherTimer(TimeSpan.FromMilliseconds(80), DispatcherPriority.Background, (_, _) => Draw(), Dispatcher);
        _debounce.Stop();
        _frames = new PreviewScheduler<BitmapSource>(Dispatcher, ShowFrame, _ => _settled = true);

        _contents = Radios("watermark-content", (int)settings.Content, L("Text"), L("Logo"), L("Logo and text"));
        _text = new TextBox { Text = settings.Text, MaxLength = 200 };
        _text.TextChanged += (_, _) => Changed();
        _font.Items.Add(L("System"));
        foreach (var name in Fonts.SystemFontFamilies.Select(f => f.Source).Distinct().Order(StringComparer.CurrentCultureIgnoreCase))
        {
            _font.Items.Add(name);
        }
        _font.SelectedIndex = settings.FontFamily.Length > 0 ? Math.Max(0, _font.Items.IndexOf(settings.FontFamily)) : 0;
        _font.SelectionChanged += (_, _) => Changed();
        _bold = Check(L("Bold"), settings.Bold);
        _shadow = Check(L("Shadow"), settings.Shadow);
        _shadow.ToolTip = L("A shadow keeps the mark readable on light and dark");
        _color = new Swatches(settings.TextColor);
        _color.Changed += _ => Changed();
        var choose = new Button { Content = L("Choose…"), MinWidth = 90 };
        choose.Click += (_, _) => ChooseLogo();
        var logoPanel = new DockPanel();
        DockPanel.SetDock(choose, Dock.Left);
        logoPanel.Children.Add(choose);
        logoPanel.Children.Add(_logoName);

        _layouts = Radios("watermark-layout", (int)settings.Layout, L("Single"), L("Tiled"));
        foreach (var name in new[] { L("None"), "DVD", L("Rain"), L("In a circle"), L("Spiral") })
        {
            _motion.Items.Add(name);
        }
        _motion.SelectedIndex = (int)settings.Motion;
        _motion.ToolTip = L("Video only: on photos the mark stays still");
        _motion.SelectionChanged += (_, _) => Changed();
        _anchor = settings.Anchor;
        _anchors = new ToggleButton[9];
        var grid = new UniformGrid { Rows = 3, Columns = 3, Width = 96, Height = 72, HorizontalAlignment = HorizontalAlignment.Left };
        for (var i = 0; i < 9; i++)
        {
            var anchor = (WatermarkAnchor)i;
            var cell = new ToggleButton
            {
                IsChecked = anchor == _anchor, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), Margin = new Thickness(1.5),
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
            };
            System.Windows.Automation.AutomationProperties.SetName(cell, $"{L("Position")} {i + 1}");
            cell.Click += (_, _) => ChooseAnchor(anchor);
            _anchors[i] = cell;
            grid.Children.Add(cell);
        }

        var defaults = new WatermarkSettings();
        (var sizeView, _size) = LabeledSlider(0.03, 0.9, settings.Size, defaults.Size, Percent);
        (var opacityView, _opacity) = LabeledSlider(0.05, 1, settings.Opacity, defaults.Opacity, Percent);
        (var rotationView, _rotation) = LabeledSlider(-90, 90, settings.Rotation, defaults.Rotation, v => $"{Math.Round(v)}°");
        (var marginView, _margin) = LabeledSlider(0, 0.2, settings.Margin, defaults.Margin, Percent);
        (var spacingView, _spacing) = LabeledSlider(0.1, 3, settings.Spacing, defaults.Spacing, Percent);
        (var periodView, _period) = LabeledSlider(2, 40, settings.Period, defaults.Period, v => string.Format(L("{0} s"), Math.Round(v)));
        periodView.ToolTip = L("Seconds per cycle: crossing the frame, falling from top to bottom or going round once");
        foreach (var slider in new[] { _size, _opacity, _rotation, _margin, _spacing, _period })
        {
            slider.ValueChanged += (_, _) => Changed();
        }

        var checks = new StackPanel { Orientation = Orientation.Horizontal };
        checks.Children.Add(_bold);
        checks.Children.Add(_shadow);
        // The tallest set of rows decides the height, so the window does not cut off rows that appear later.
        var panel = new StackPanel { Width = 440, MinHeight = _hasVideo ? 600 : 560, Margin = new Thickness(0, 0, 16, 0) };
        panel.Children.Add(Row(L("Mark"), Line(_contents)));
        panel.Children.Add(_textRow = Row(L("Text"), _text));
        panel.Children.Add(_fontRow = Row(L("Font"), _font));
        panel.Children.Add(_colorRow = Row(L("Colour"), _color));
        panel.Children.Add(_logoRow = Row(L("Logo"), logoPanel));
        panel.Children.Add(Row("", checks));
        panel.Children.Add(Row(L("Layout"), Line(_layouts)));
        panel.Children.Add(_motionRow = Row(L("Motion"), _motion));
        panel.Children.Add(_periodRow = Row(L("Cycle"), periodView));
        panel.Children.Add(_anchorRow = Row(L("Position"), grid));
        panel.Children.Add(Row(L("Size"), sizeView));
        panel.Children.Add(Row(L("Opacity"), opacityView));
        panel.Children.Add(Row(L("Rotation"), rotationView));
        panel.Children.Add(_marginRow = Row(L("Margin"), marginView));
        panel.Children.Add(_spacingRow = Row(L("Spacing"), spacingView));
        panel.Children.Add(_hint);

        var left = new StackPanel { Width = PreviewWidth };
        left.Children.Add(frame);
        if (_showsVideo)
        {
            left.Children.Add(_time);
            _time.ValueChanged += (_, _) => LoadFrame();
        }
        var body = new StackPanel { Orientation = Orientation.Horizontal };
        body.Children.Add(left);
        // On a small screen the window is lower than its content; the settings scroll then.
        body.Children.Add(new ScrollViewer
        {
            Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(20, 0, 0, 0), Focusable = false,
        });
        Body = body;
        _logoPath = settings.LogoPath;
        LoadLogo();
        _ready = true;
        Changed();
        if (_showsVideo)
        {
            LoadDuration();
        }
        LoadFrame();
    }

    public override bool IsSettled => _settled;

    private static bool IsVideo(string path) => FileFormats.Detect(path)?.Category() == FormatCategory.Video;

    private static string Percent(double value) => $"{Math.Round(value * 100)}%";

    private static WatermarkSettings Demo(WatermarkSettings saved) => SnapshotDemo switch
    {
        "tiled" => saved with { Text = "© Mangosteen", Layout = WatermarkLayout.Tiled, Size = 0.2, Rotation = 30, Opacity = 0.5 },
        "motion" => saved with { Text = "© Mangosteen", Motion = WatermarkMotion.Dvd },
        _ => saved,
    };

    private RadioButton[] Radios(string group, int selected, params string[] titles) => titles.Select((title, i) =>
    {
        var radio = new RadioButton { Content = title, GroupName = group, IsChecked = i == selected, Margin = new Thickness(0, 0, 14, 0) };
        radio.Checked += (_, _) => Changed();
        return radio;
    }).ToArray();

    private static WrapPanel Line(IEnumerable<UIElement> elements)
    {
        var panel = new WrapPanel();
        foreach (var element in elements)
        {
            panel.Children.Add(element);
        }
        return panel;
    }

    private CheckBox Check(string title, bool isChecked)
    {
        var box = new CheckBox { Content = title, IsChecked = isChecked, Margin = new Thickness(0, 0, 18, 0) };
        box.Click += (_, _) => Changed();
        return box;
    }

    private void ChooseAnchor(WatermarkAnchor anchor)
    {
        _anchor = anchor;
        for (var i = 0; i < _anchors.Length; i++)
        {
            _anchors[i].IsChecked = i == (int)anchor;
        }
        Changed();
    }

    private WatermarkSettings Settings() => _initial with
    {
        Content = (WatermarkContent)Math.Max(0, Array.FindIndex(_contents, r => r.IsChecked == true)),
        Text = _text.Text,
        FontFamily = _font.SelectedIndex > 0 ? (string)_font.SelectedItem : "",
        Bold = _bold.IsChecked == true,
        TextColor = _color.Value,
        Shadow = _shadow.IsChecked == true,
        LogoPath = _logoPath,
        Layout = (WatermarkLayout)Math.Max(0, Array.FindIndex(_layouts, r => r.IsChecked == true)),
        Motion = (WatermarkMotion)Math.Max(0, _motion.SelectedIndex),
        Anchor = _anchor,
        Size = _size.Value,
        Opacity = _opacity.Value,
        Rotation = _rotation.Value,
        Margin = _margin.Value,
        Spacing = _spacing.Value,
        Period = _period.Value,
    };

    // ---------------------------------------------------------------- The logo

    private void ChooseLogo()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = L("Logo"), Filter = $"{L("Images")}|*.png;*.jpg;*.jpeg;*.webp;*.heic;*.tif;*.tiff;*.bmp;*.gif;*.ico",
        };
        if (dialog.ShowDialog(this) == true)
        {
            _logoPath = dialog.FileName;
            LoadLogo();
            Changed();
        }
    }

    private void LoadLogo()
    {
        (_logo, _logoError) = (null, null);
        _logoName.Text = _logoPath is { Length: > 0 } path ? Path.GetFileName(path) : L("No image chosen");
        if (_logoPath is not { Length: > 0 })
        {
            return;
        }
        try
        {
            _logo = WatermarkRenderer.LoadLogo(new WatermarkSettings { Content = WatermarkContent.Logo, LogoPath = _logoPath });
        }
        catch (ShownException error)
        {
            _logoError = error.Message;
        }
    }

    // ---------------------------------------------------------------- The preview

    private void LoadDuration()
    {
        var input = _files[0];
        Task.Run(() => MediaConverter.Probe(input, CancellationToken.None).Duration ?? 0).ContinueWith(task =>
        {
            if (task.Exception is not null || task.Result <= 0)
            {
                return;
            }
            _duration = task.Result;
            _time.IsEnabled = true;
            // Not the very start: a video often opens on black, and a falling mark is still above the frame there.
            _settled = false;
            _time.Value = SnapshotDemo == "motion" ? 0.4 : 0.2;
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>The moment shown; a little before the end, where there still is a frame.</summary>
    private double Time => _time.Value * Math.Max(_duration - 0.1, 0);

    private void LoadFrame()
    {
        if (_files.Count == 0)
        {
            _settled = true;
            return;
        }
        var (input, time, isVideo) = (_files[0], Time, _showsVideo);
        _frames.Request(token => isVideo ? MediaTools.Frame(input, time, 540, token) : ImageIO.Load(input, PreviewSide), isVideo ? 150 : 0);
    }

    private void ShowFrame(BitmapSource image)
    {
        _frame = ImageIO.ToBgra(image);
        Draw();
        _settled = true;
    }

    private void Changed()
    {
        // The controls report changes while the window is still being built.
        if (!_ready)
        {
            return;
        }
        var settings = Settings();
        var tiled = settings.Layout == WatermarkLayout.Tiled;
        var moves = _hasVideo && settings.Motion != WatermarkMotion.None;
        Show(_textRow, settings.UsesText);
        Show(_fontRow, settings.UsesText);
        Show(_colorRow, settings.UsesText);
        _bold.Visibility = settings.UsesText ? Visibility.Visible : Visibility.Collapsed;
        Show(_logoRow, settings.UsesLogo);
        Show(_motionRow, _hasVideo);
        Show(_periodRow, moves);
        // Photos among the files still need a place for the mark.
        Show(_anchorRow, !tiled && (!moves || _files.Any(f => !IsVideo(f))));
        Show(_marginRow, !tiled);
        Show(_spacingRow, tiled);
        var complete = settings.UsesLogo ? _logo is not null : settings.HasText;
        _hint.Text = complete ? "" : settings.UsesLogo && _logoError is { } error ? error : L("Enter text or choose a logo");
        Show(_hint, !complete);
        ActionEnabled = complete && _files.Count > 0;
        _debounce.Stop();
        _debounce.Start();

        static void Show(FrameworkElement element, bool visible) => element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Draw()
    {
        _debounce.Stop();
        if (_frame is null)
        {
            return;
        }
        var settings = Settings();
        var shown = _frame.Clone();
        if (WatermarkRenderer.Mark(settings, _logo, shown.Width) is { } mark)
        {
            Watermark.Draw(shown, mark, settings, _showsVideo ? Time : null);
        }
        _preview.Source = ImageIO.ToBitmap(shown);
    }

    protected override void Run()
    {
        var settings = Settings();
        try
        {
            settings.Save(WatermarkRenderer.SettingsFile);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Platform.Log.Error("watermark settings", error);
        }
        Close();
        _jobs.RunEach(L("Adding the watermark"), L("Watermark added"), _files,
            (input, token, progress) => WatermarkRenderer.Apply(input, settings, progress, token));
    }
}
