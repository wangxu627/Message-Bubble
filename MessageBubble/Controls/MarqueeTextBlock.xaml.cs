using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MessageBubble.Controls;

public partial class MarqueeTextBlock : System.Windows.Controls.UserControl
{
    private const double GapWidth = 48.0;
    private const double PixelsPerSecond = 45.0;

    private Storyboard? _storyboard;

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text),
        typeof(string),
        typeof(MarqueeTextBlock),
        new PropertyMetadata(string.Empty, OnContentChanged));

    public static readonly DependencyProperty TextBrushProperty = DependencyProperty.Register(
        nameof(TextBrush),
        typeof(System.Windows.Media.Brush),
        typeof(MarqueeTextBlock),
        new PropertyMetadata(System.Windows.Media.Brushes.White, OnBrushChanged));

    public static readonly DependencyProperty TextFontWeightProperty = DependencyProperty.Register(
        nameof(TextFontWeight),
        typeof(FontWeight),
        typeof(MarqueeTextBlock),
        new PropertyMetadata(FontWeights.Normal, OnFontWeightChanged));

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public System.Windows.Media.Brush TextBrush
    {
        get => (System.Windows.Media.Brush)GetValue(TextBrushProperty);
        set => SetValue(TextBrushProperty, value);
    }

    public FontWeight TextFontWeight
    {
        get => (FontWeight)GetValue(TextFontWeightProperty);
        set => SetValue(TextFontWeightProperty, value);
    }

    public MarqueeTextBlock()
    {
        InitializeComponent();
        Loaded += (_, _) => RefreshMarquee();
        Unloaded += (_, _) => StopAnimation();
        SizeChanged += (_, _) => RefreshMarquee();
        MouseEnter += (_, _) => _storyboard?.Pause(this);
        MouseLeave += (_, _) => _storyboard?.Resume(this);
    }

    private static void OnContentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MarqueeTextBlock control)
        {
            control.PrimaryText.Text = e.NewValue as string ?? string.Empty;
            control.SecondaryText.Text = e.NewValue as string ?? string.Empty;
            control.Dispatcher.InvokeAsync(control.RefreshMarquee, System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private static void OnBrushChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MarqueeTextBlock control && e.NewValue is System.Windows.Media.Brush brush)
        {
            control.PrimaryText.Foreground = brush;
            control.SecondaryText.Foreground = brush;
        }
    }

    private static void OnFontWeightChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MarqueeTextBlock control && e.NewValue is FontWeight weight)
        {
            control.PrimaryText.FontWeight = weight;
            control.SecondaryText.FontWeight = weight;
            control.Dispatcher.InvokeAsync(control.RefreshMarquee, System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private void StopAnimation()
    {
        if (_storyboard is not null)
        {
            _storyboard.Stop(this);
            _storyboard = null;
        }

        PrimaryText.BeginAnimation(Canvas.LeftProperty, null);
        SecondaryText.BeginAnimation(Canvas.LeftProperty, null);
        Canvas.SetLeft(PrimaryText, 0);
        SecondaryText.Visibility = Visibility.Collapsed;
    }

    private void RefreshMarquee()
    {
        StopAnimation();

        var containerWidth = ActualWidth;
        if (containerWidth <= 4 || string.IsNullOrEmpty(Text))
        {
            return;
        }

        PrimaryText.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        var textWidth = PrimaryText.DesiredSize.Width;

        // Static display when text fits within available width
        if (textWidth <= containerWidth)
        {
            Canvas.SetLeft(PrimaryText, 0);
            SecondaryText.Visibility = Visibility.Collapsed;
            return;
        }

        // Seamless looping marquee when text exceeds available width
        var distance = textWidth + GapWidth;
        var durationSeconds = Math.Max(3.0, distance / PixelsPerSecond);
        var duration = new Duration(TimeSpan.FromSeconds(durationSeconds));
        var beginDelay = TimeSpan.FromSeconds(0.8);

        SecondaryText.Visibility = Visibility.Visible;
        Canvas.SetLeft(PrimaryText, 0);
        Canvas.SetLeft(SecondaryText, distance);

        var animPrimary = new DoubleAnimation(0, -distance, duration)
        {
            BeginTime = beginDelay,
            RepeatBehavior = RepeatBehavior.Forever
        };
        Storyboard.SetTarget(animPrimary, PrimaryText);
        Storyboard.SetTargetProperty(animPrimary, new PropertyPath("(Canvas.Left)"));

        var animSecondary = new DoubleAnimation(distance, 0, duration)
        {
            BeginTime = beginDelay,
            RepeatBehavior = RepeatBehavior.Forever
        };
        Storyboard.SetTarget(animSecondary, SecondaryText);
        Storyboard.SetTargetProperty(animSecondary, new PropertyPath("(Canvas.Left)"));

        var sb = new Storyboard();
        sb.Children.Add(animPrimary);
        sb.Children.Add(animSecondary);
        _storyboard = sb;
        sb.Begin(this, isControllable: true);

        if (IsMouseOver)
        {
            sb.Pause(this);
        }
    }
}
