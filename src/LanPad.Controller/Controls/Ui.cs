using Microsoft.Maui.Controls.Shapes;

namespace LanPad.Controller.Controls;

public static class Ui
{
    public const string IconFont = "MaterialSymbolsRounded";

    public static readonly Color Accent = Color.FromArgb("#466B1F");
    public static readonly Color AccentDark = Color.FromArgb("#B6F36B");
    public static readonly Color PageLight = Color.FromArgb("#F0ECE0");
    public static readonly Color PageDark = Color.FromArgb("#0B1114");
    public static readonly Color CardLight = Color.FromArgb("#FFFFFF");
    public static readonly Color CardDark = Color.FromArgb("#142126");
    public static readonly Color CardRaisedDark = Color.FromArgb("#19282E");
    public static readonly Color InkLight = Color.FromArgb("#14211E");
    public static readonly Color InkDark = Color.FromArgb("#E8EFEA");
    public static readonly Color MutedLight = Color.FromArgb("#5A6863");
    public static readonly Color MutedDark = Color.FromArgb("#9BAEA7");
    public static readonly Color BorderLight = Color.FromArgb("#E3DDD0");
    public static readonly Color BorderDark = Color.FromArgb("#24363D");
    public static readonly Color Warning = Color.FromArgb("#B45309");
    public static readonly Color WarningDark = Color.FromArgb("#E6B450");
    public static readonly Color Danger = Color.FromArgb("#B42318");
    public static readonly Color DangerDark = Color.FromArgb("#E06C5C");
    public static readonly Color Signal = Color.FromArgb("#B6F36B");
    public static readonly Color SignalInk = Color.FromArgb("#0B1114");

    public static class Icons
    {
        public const string Wifi = "\uE63E";
        public const string WifiOff = "\uE648";
        public const string Signal = "\uE202";
        public const string Battery = "\uE1A5";
        public const string ChevronLeft = "\uE5CB";
        public const string More = "\uE5D3";
        public const string Touch = "\uE913";
        public const string Keyboard = "\uE312";
        public const string PlayCircle = "\uE1C4";
        public const string Apps = "\uE5C3";
        public const string Backspace = "\uE14A";
        public const string ArrowBack = "\uE5C4";
        public const string ArrowForward = "\uE5C8";
        public const string ArrowUp = "\uE5D8";
        public const string ArrowDown = "\uE5DB";
        public const string SkipPrevious = "\uE045";
        public const string Play = "\uE037";
        public const string Pause = "\uE034";
        public const string SkipNext = "\uE044";
        public const string VolumeDown = "\uE04D";
        public const string VolumeUp = "\uE050";
        public const string Language = "\uE894";
        public const string Folder = "\uE2C7";
        public const string Description = "\uE873";
        public const string Calculate = "\uEA5F";
        public const string Settings = "\uE8B8";
        public const string Terminal = "\uEB8E";
        public const string Lock = "\uE899";
        public const string Bedtime = "\uF159";
        public const string Desktop = "\uE30C";
        public const string Power = "\uF8C7";
        public const string Restart = "\uF053";
        public const string Remove = "\uE15B";
        public const string Add = "\uE145";
        public const string Close = "\uE5CD";
        public const string Search = "\uE8B6";
        public const string Qr = "\uF206";
        public const string Clipboard = "\uE14F";
        public const string Check = "\uF0BE";
        public const string Warning = "\uF014";
        public const string Save = "\uE161";
        public const string Send = "\uE163";
        public const string Router = "\uE328";
    }

    public static IconGlyph Icon(string glyph, double size, bool muted = false, bool accent = false)
        => new(glyph, size, muted, accent);

    public static Label Text(string value, double size, bool muted = false, bool bold = false)
    {
        var label = new Label
        {
            Text = value,
            FontSize = size,
            FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None,
            LineBreakMode = LineBreakMode.WordWrap
        };
        label.SetAppThemeColor(Label.TextColorProperty,
            muted ? MutedLight : InkLight,
            muted ? MutedDark : InkDark);
        return label;
    }

    public static Label Section(string value) => Text(value, 17, bold: true);

    public static Border Card(params View[] children)
    {
        var stack = new VerticalStackLayout { Spacing = 10 };
        foreach (var child in children)
        {
            stack.Add(child);
        }

        var border = new Border
        {
            Padding = 18,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 22 },
            Content = stack
        };
        border.SetAppThemeColor(VisualElement.BackgroundColorProperty, CardLight, CardDark);
        border.SetAppThemeColor(Border.StrokeProperty, BorderLight, BorderDark);
        return border;
    }

    public static Button Primary(string text, Func<Task> action, Page page, bool compact = false)
    {
        var button = new Button
        {
            Text = text,
            CornerRadius = compact ? 11 : 12,
            Padding = compact ? new Thickness(12, 7) : new Thickness(18, 11),
            FontSize = compact ? 13 : 15,
            HorizontalOptions = LayoutOptions.Start
        };
        button.SetAppThemeColor(Button.BackgroundColorProperty, InkLight, Signal);
        button.SetAppThemeColor(Button.TextColorProperty, Color.FromArgb("#F5F1E8"), SignalInk);
        button.Clicked += async (_, _) =>
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                await page.DisplayAlertAsync("Error", ex.Message, "Cerrar");
            }
        };
        return button;
    }

    public static Button Outline(string text, Func<Task> action, Page page, bool compact = true)
    {
        var button = new Button
        {
            Text = text,
            BackgroundColor = Colors.Transparent,
            BorderWidth = 1,
            CornerRadius = compact ? 11 : 12,
            Padding = compact ? new Thickness(12, 7) : new Thickness(18, 11),
            FontSize = compact ? 13 : 15,
            HorizontalOptions = LayoutOptions.End
        };
        button.SetAppThemeColor(Button.BorderColorProperty, Color.FromArgb("#C9C2B3"), BorderDark);
        button.SetAppThemeColor(Button.TextColorProperty, InkLight, InkDark);
        button.Clicked += async (_, _) =>
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                await page.DisplayAlertAsync("Error", ex.Message, "Cerrar");
            }
        };
        return button;
    }

    public static Button IconButton(string glyph, Func<Task> action, Page page, double size = 40, bool filled = false)
    {
        var button = new Button
        {
            Text = glyph,
            FontFamily = IconFont,
            FontSize = size * 0.5,
            WidthRequest = size,
            HeightRequest = size,
            Padding = 0,
            CornerRadius = (int)(size / 2),
            BackgroundColor = Colors.Transparent,
            BorderWidth = filled ? 1 : 0,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Center
        };
        button.SetAppThemeColor(Button.BackgroundColorProperty, filled ? CardLight : Colors.Transparent, filled ? CardDark : Colors.Transparent);
        button.SetAppThemeColor(Button.BorderColorProperty, BorderLight, BorderDark);
        button.SetAppThemeColor(Button.TextColorProperty, InkLight, InkDark);
        button.Clicked += async (_, _) =>
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                await page.DisplayAlertAsync("Error", ex.Message, "Cerrar");
            }
        };
        return button;
    }

    public static View Labeled(string title, View control) => new VerticalStackLayout
    {
        Spacing = 4,
        Children = { Text(title, 12, muted: true), control }
    };

    public static View Row(View left, View right)
    {
        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            },
            ColumnSpacing = 8,
            Children = { left, right }
        };
        grid.SetColumn(right, 1);
        return grid;
    }

    public static Button BackButton(Page page)
    {
        var button = new Button
        {
            Text = Icons.ChevronLeft,
            FontFamily = IconFont,
            FontSize = 22,
            WidthRequest = 40,
            HeightRequest = 40,
            Padding = 0,
            CornerRadius = 20,
            BackgroundColor = Colors.Transparent,
            BorderWidth = 1
        };
        button.SetAppThemeColor(Button.BackgroundColorProperty, CardLight, CardDark);
        button.SetAppThemeColor(Button.BorderColorProperty, BorderLight, BorderDark);
        button.SetAppThemeColor(Button.TextColorProperty, InkLight, InkDark);
        button.Clicked += async (_, _) => await page.Navigation.PopAsync();
        return button;
    }

    public static void SetDanger(Label label)
        => label.SetAppThemeColor(Label.TextColorProperty, Danger, DangerDark);

    public static void StyleSlider(Slider slider)
    {
        slider.SetAppThemeColor(Slider.MinimumTrackColorProperty, InkLight, Signal);
        slider.SetAppThemeColor(Slider.MaximumTrackColorProperty, BorderLight, BorderDark);
        slider.SetAppThemeColor(Slider.ThumbColorProperty, InkLight, Signal);
    }

    public static void StyleSwitch(Switch toggle)
    {
        toggle.SetAppThemeColor(Switch.OnColorProperty, Accent, AccentDark);
        toggle.ThumbColor = Colors.White;
    }

    public static void StylePage(Page page)
    {
        page.BackgroundColor = PageLight;
        page.SetAppThemeColor(VisualElement.BackgroundColorProperty, PageLight, PageDark);
        NavigationPage.SetHasNavigationBar(page, false);
    }
}

public sealed class IconGlyph : Label
{
    public IconGlyph(string glyph, double size, bool muted, bool accent)
    {
        Text = glyph;
        FontFamily = Ui.IconFont;
        FontSize = size;
        HorizontalTextAlignment = TextAlignment.Center;
        VerticalTextAlignment = TextAlignment.Center;
        LineBreakMode = LineBreakMode.NoWrap;
        this.SetAppThemeColor(Label.TextColorProperty,
            accent ? Ui.Accent : muted ? Ui.MutedLight : Ui.InkLight,
            accent ? Ui.AccentDark : muted ? Ui.MutedDark : Ui.InkDark);
    }
}
