using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Wingmate;

/// <summary>The colours of day and night, and the few kinds of controls the small window is made of.</summary>
static class Kit
{
    public static readonly Brush Orange = Paint(255, Glow.Orange.R, Glow.Orange.G, Glow.Orange.B), Soft = Paint(71, Glow.Orange.R, Glow.Orange.G, Glow.Orange.B), Faint = Paint(41, Glow.Orange.R, Glow.Orange.G, Glow.Orange.B),
        Badge = Paint(255, 35, 31, 30), Yours = Paint(255, 33, 140, 69), Speaking = Paint(255, 204, 77, 13), Busy = Paint(255, 97, 97, 97);
    const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";

    public static Brush Paint(byte a, byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromArgb(a, r, g, b)); x.Freeze(); return x; }
    /// <summary>`glass` says whether Windows blurs what is behind; without that, the veil itself has to keep the text readable.</summary>
    public static void Dress(ResourceDictionary d, bool dark, bool glass)
    {
        var veil = (byte)(glass ? 115 : 236);
        byte ink = dark ? (byte)255 : (byte)0;
        d["veil"] = dark ? Paint(veil, 32, 32, 34) : Paint(veil, 248, 248, 250);
        d["ink"] = dark ? Paint(255, 255, 255, 255) : Paint(255, 20, 20, 22);
        d["soft"] = dark ? Paint(255, 190, 190, 196) : Paint(255, 78, 78, 84);
        d["fill"] = Paint(dark ? (byte)26 : (byte)18, ink, ink, ink);
        d["round"] = dark ? Paint(255, 98, 98, 104) : Paint(255, 128, 128, 134);
        d["good"] = dark ? Paint(255, 76, 217, 100) : Paint(255, 30, 160, 65);
        d["bad"] = dark ? Paint(255, 255, 100, 95) : Paint(255, 205, 35, 40);
        d["accent"] = dark ? Paint(255, 255, 140, 75) : Paint(255, 196, 70, 5);
    }

    public static TextBlock Words(string t, double size, string color = "ink", bool bold = false)
    {
        var b = new TextBlock { Text = t, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        b.SetResourceReference(TextBlock.ForegroundProperty, color);
        return b;
    }
    /// The symbol font that every Windows 10 and 11 has. Takes the colour of the button around it.
    public static TextBlock Sign(string symbol, double size) => new() { Text = symbol, FontSize = size, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    /// A half filled circle for "the same as Windows".
    public static Path Half(double size)
    {
        // The left half filled, the right half as a thin edge.
        var g = new GeometryGroup();
        g.Children.Add(Geometry.Parse("M 5,0 A 5,5 0 0 0 5,10 Z"));
        g.Children.Add(Geometry.Parse("M 5,0 A 5,5 0 0 1 5,10 L 5,9 A 4,4 0 0 0 5,1 Z"));
        return new Path { Data = g, Fill = Brushes.White, Width = size, Height = size, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center };
    }

    static ControlTemplate Shape(double radius) => (ControlTemplate)XamlReader.Parse($$"""
        <ControlTemplate {{Ns}} TargetType="Button">
          <Border x:Name="face" Background="{TemplateBinding Background}" CornerRadius="{{radius}}" Padding="{TemplateBinding Padding}">
            <ContentPresenter HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}" VerticalAlignment="Center"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="face" Property="Opacity" Value="0.85"/></Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter TargetName="face" Property="Opacity" Value="0.45"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """);
    static readonly ControlTemplate wide = Shape(14), narrow = Shape(7);
    public static readonly object ScrollBars = XamlReader.Parse($$"""
        <Style {{Ns}} TargetType="ScrollBar">
          <Setter Property="Width" Value="6"/><Setter Property="MinWidth" Value="6"/>
          <Setter Property="Template"><Setter.Value>
            <ControlTemplate TargetType="ScrollBar">
              <Track x:Name="PART_Track" IsDirectionReversed="True">
                <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType="Thumb"><Border CornerRadius="3" Background="#80888888"/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
              </Track>
            </ControlTemplate>
          </Setter.Value></Setter>
        </Style>
        """);

    public static Button Press(object content, string? help, Action act, bool square = false)
    {
        var b = new Button { Content = content, Template = square ? narrow : wide, Focusable = false, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, Background = Brushes.Transparent, Foreground = Brushes.White };
        if (help is not null) Help(b, help);
        b.Click += (_, _) => act();
        return b;
    }
    public static void Help(FrameworkElement b, string help) { b.ToolTip = help; AutomationProperties.SetName(b, help); }
    /// A round button in the header.
    public static Button Round(string symbol, string help, Action act)
    {
        var b = Press(Sign(symbol, 12), help, act);
        b.Width = b.Height = 28; b.Margin = new Thickness(8, 0, 0, 0);
        b.SetResourceReference(Control.BackgroundProperty, "round");
        return b;
    }
    /// A small grey button with words, such as Done.
    public static Button Small(string text, Action act, string? name = null)
    {
        var b = Press(Words(text, 12), name ?? text, act, true);
        b.ToolTip = null; b.Padding = new Thickness(10, 4, 10, 4);
        b.SetResourceReference(Control.BackgroundProperty, "fill");
        return b;
    }
    /// A few choices next to each other, of which one is on.
    public static UIElement Segments(string about, string[] names, int on, Action<int> pick)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        for (var i = 0; i < names.Length; i++)
        {
            var mine = i;
            var b = Small(names[i], () => pick(mine), $"{about}: {names[i]}" + (i == on ? " (chosen)" : ""));
            b.Background = i == on ? Orange : Brushes.Transparent;
            if (i == on) ((TextBlock)b.Content).Foreground = Brushes.White;
            row.Children.Add(b);
        }
        var box = new Border { CornerRadius = new CornerRadius(7), Child = row, VerticalAlignment = VerticalAlignment.Top };
        box.SetResourceReference(Border.BackgroundProperty, "fill");
        return box;
    }
    public static ScrollViewer Scroll(UIElement content, double max) => new() { Content = content, MaxHeight = max, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
    public static T Below<T>(this T e, double space = 10) where T : FrameworkElement { e.Margin = new Thickness(e.Margin.Left, space, e.Margin.Right, 0); return e; }
    public static bool Within(DependencyObject? x, Func<DependencyObject, bool> what)
    {
        for (; x is not null and not Window; x = x is Visual ? VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x)) if (what(x)) return true;
        return false;
    }
    /// Things that keep their own clicks.
    public static bool Handles(DependencyObject x) => x is ButtonBase or TextBox or ScrollBar;
}
