using LanPad.Controller.Controls;
using LanPad.Controller.Models;
using LanPad.Controller.Platforms;
using LanPad.Controller.Services;
using LanPad.Protocol.Client;
using LanPad.Protocol.Diagnostics;
using LanPad.Protocol.Framing;
using LanPad.Protocol.Messages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Devices;
using System.Diagnostics;

namespace LanPad.Controller;

public sealed class RemotePage : ContentPage
{
    private const int ClipboardChunk = 12_000;
    private const int ModCtrl = 1;
    private const int ModAlt = 2;
    private const int ModShift = 4;
    private const int ModWin = 8;

    private readonly ControllerSettingsStore _settings;
    private readonly KnownDeviceStore _devices;
    private readonly SessionDiagnostics _diagnostics;
    private readonly AndroidNetworkBinder _network;
    private readonly HapticsService _haptics;
    private readonly ConnectionTarget _target;
    private readonly MotionBatcher _batcher = new();
    private readonly CancellationTokenSource _pageCts = new();
    private readonly TouchpadView _touchpad = new();
    private readonly Grid _content = new();
    private readonly Label _statusDot = Ui.Icon(Ui.Icons.Wifi, 20, accent: true);
    private readonly Label _statusText = new() { Text = "Conectado", FontSize = 14, FontAttributes = FontAttributes.Bold };
    private readonly Label _latency = Ui.Text("—", 12, muted: true);
    private readonly Label _battery = Ui.Text("—", 12, muted: true);
    private readonly Label _reconnectBar = new() { FontSize = 13 };
    private readonly Label _panelStatus = new() { FontSize = 13 };
    private readonly Label _touchpadHint = Ui.Text("Arrastra para mover · toca para clic", 13, muted: true);
    private readonly Dictionary<string, NavItem> _navItems = new(StringComparer.Ordinal);
    private Border? _topShell;
    private Border? _navBar;
    private View? _scrollRail;
    private Button? _tapButton;
    private Label? _tapRowDetail;
    private readonly VerticalStackLayout _mediaButtons = new() { Spacing = 8 };
    private readonly VerticalStackLayout _appButtons = new() { Spacing = 8 };
    private readonly VerticalStackLayout _powerButtons = new() { Spacing = 8 };
    private readonly Editor _clipboardEditor = new()
    {
        Placeholder = "Texto para pegar...",
        HeightRequest = 180,
        AutoSize = EditorAutoSizeOption.Disabled
    };
    private readonly Editor _textEditor = new()
    {
        Placeholder = "Escribe aquí.",
        HeightRequest = 130,
        AutoSize = EditorAutoSizeOption.Disabled
    };
    private readonly VerticalStackLayout _keyRows = new() { Spacing = 6 };
    private readonly Dictionary<int, Button> _modifierButtons = [];
    private readonly Dictionary<string, View> _modeViews = new(StringComparer.Ordinal);
    private readonly IDispatcherTimer _batteryTimer;

    private readonly IServiceProvider _services;
    private RemoteClient _client;
    private string _lastText = string.Empty;
    private int _modifierBits;
    private bool _suppressTextChange;
    private bool _leaving;
    private bool _reconnecting;
    private bool _paused;
    private bool _visible;
    private bool _invertScroll;
    private string _mode = "touchpad";
    private string _lastNetworkKey = string.Empty;

    public RemotePage(
        ControllerSettingsStore settings,
        KnownDeviceStore devices,
        SessionDiagnostics diagnostics,
        AndroidNetworkBinder network,
        HapticsService haptics,
        IServiceProvider services,
        ConnectionTarget target,
        RemoteClient client)
    {
        _settings = settings;
        _devices = devices;
        _diagnostics = diagnostics;
        _network = network;
        _haptics = haptics;
        _services = services;
        _target = target;
        _client = client;
        Ui.StylePage(this);

        var current = settings.Current;
        _invertScroll = current.InvertScroll;
        _touchpad.Sensitivity = current.Sensitivity;
        _touchpad.Acceleration = current.Acceleration;
        _touchpad.HapticIntensity = current.Haptics;
        _touchpad.TapToPosition = current.TapToPosition;
        _touchpad.ActionGenerated += OnTouchpadAction;
        SemanticProperties.SetDescription(_touchpad, "Área táctil. Arrastra para mover el puntero y toca para hacer clic.");
        _touchpadHint.Opacity = 0.5;
        _touchpadHint.HorizontalOptions = LayoutOptions.Center;
        _touchpadHint.VerticalOptions = LayoutOptions.Center;
        _touchpadHint.InputTransparent = true;

        _statusDot.SetAppThemeColor(Label.TextColorProperty, Ui.Accent, Ui.AccentDark);
        _reconnectBar.IsVisible = false;

        BuildMediaPanel();
        BuildAppsPanel();
        BuildPowerPanel();
        BuildKeyboardPanel();
        Content = BuildLayout();
        ApplyThemeColors();
        if (Application.Current is { } app)
        {
            app.RequestedThemeChanged += OnThemeChanged;
        }
        SubscribeClient(client);
        UpdateConnectedState();
        UpdateBattery();

        _batteryTimer = Dispatcher.CreateTimer();
        _batteryTimer.Interval = TimeSpan.FromSeconds(10);
        _batteryTimer.Tick += (_, _) => UpdateBattery();

        MainActivity.Resumed += OnResumed;
        MainActivity.Paused += OnPaused;
        _network.Changed += OnNetworkChanged;
        Battery.Default.BatteryInfoChanged += OnBatteryInfoChanged;
        _ = Task.Run(() => MotionLoopAsync(_pageCts.Token));
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _visible = true;
        ApplyThemeColors();
        _batteryTimer.Start();
        var current = _settings.Current;
        _invertScroll = current.InvertScroll;
        _touchpad.Sensitivity = current.Sensitivity;
        _touchpad.Acceleration = current.Acceleration;
        _touchpad.HapticIntensity = current.Haptics;
        _touchpad.TapToPosition = current.TapToPosition;
        ScreenKeeper.Set(_client.State == ClientState.Connected);
        WifiLowLatency.Set(_client.State == ClientState.Connected);
        _lastNetworkKey = NetworkKey();
        if (_client.State != ClientState.Connected && !_leaving && !_paused)
        {
            StartReconnect();
        }
    }

    protected override void OnDisappearing()
    {
        _visible = false;
        _batteryTimer.Stop();
        base.OnDisappearing();
    }

    protected override bool OnBackButtonPressed()
    {
        _ = LeaveAsync();
        return true;
    }

    private View BuildLayout()
    {
        var top = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto)
            },
            ColumnSpacing = 10,
            Padding = new Thickness(12, 10, 16, 4)
        };
        top.Add(Ui.IconButton(Ui.Icons.ChevronLeft, async () => await LeaveAsync(), this, 36, filled: true), 0, 0);
        var statusChip = new Border
        {
            BackgroundColor = Ui.Signal,
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 9 },
            Padding = new Thickness(8, 2),
            HorizontalOptions = LayoutOptions.Start,
            Content = _statusText
        };
        _statusText.FontSize = 11;
        top.Add(new HorizontalStackLayout
        {
            Spacing = 8,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                _statusDot,
                new VerticalStackLayout
                {
                    Spacing = 0,
                    VerticalOptions = LayoutOptions.Center,
                    Children = { statusChip, _reconnectBar, _panelStatus }
                }
            }
        }, 1, 0);
        top.Add(new HorizontalStackLayout
        {
            Spacing = 4,
            VerticalOptions = LayoutOptions.Center,
            Children = { Ui.Icon(Ui.Icons.Signal, 13, muted: true), _latency }
        }, 2, 0);
        top.Add(new HorizontalStackLayout
        {
            Spacing = 4,
            VerticalOptions = LayoutOptions.Center,
            Children = { Ui.Icon(Ui.Icons.Battery, 14, muted: true), _battery }
        }, 3, 0);

        var topShell = new Border
        {
            StrokeThickness = 0,
            VerticalOptions = LayoutOptions.Start,
            Content = top
        };
        _topShell = topShell;

        _content.BackgroundColor = Colors.Transparent;
        _touchpad.HorizontalOptions = LayoutOptions.Fill;
        _touchpad.VerticalOptions = LayoutOptions.Fill;

        _tapButton = Ui.Outline("Toque", ToggleTapToPositionAsync, this, compact: true);
        _tapButton.FontSize = 10;
        _tapButton.Padding = new Thickness(12, 6);
        _tapButton.CornerRadius = 14;
        _tapButton.HorizontalOptions = LayoutOptions.End;
        _tapButton.VerticalOptions = LayoutOptions.Start;
        _tapButton.Margin = new Thickness(0, 66, 58, 0);
        UpdateTapChip();

        var scrollRail = BuildScrollRail();
        _scrollRail = scrollRail;
        var touchpadFrame = new Border
        {
            Margin = 0,
            Padding = 0,
            StrokeThickness = 0,
            Content = new Grid
            {
                Children = { _touchpad, _touchpadHint, scrollRail, _tapButton }
            }
        };
        touchpadFrame.SetAppThemeColor(VisualElement.BackgroundColorProperty, Color.FromArgb("#FFFFFF"), Color.FromArgb("#101A1E"));
        AddModeView("touchpad", touchpadFrame);
        AddModeView("keyboard", BuildKeyboardLayout());
        AddModeView("media", BuildPanelLayout("Media", _mediaButtons));
        AddModeView("apps", BuildPanelLayout("Apps", _appButtons));
        AddModeView("power", BuildPanelLayout("Energía", _powerButtons));
        AddModeView("clipboard", BuildPanelLayout("Portapapeles", new VerticalStackLayout
        {
            Spacing = 10,
            Children =
            {
                _clipboardEditor,
                Ui.Primary("Enviar a la PC", SendClipboardAsync, this)
            }
        }));
        AddModeView("more", BuildMorePanel());

        var bar = BuildNavBar();
        _navBar = bar;
        SetMode("touchpad", haptic: false);

        topShell.SizeChanged += (_, _) => UpdateChrome();
        bar.SizeChanged += (_, _) => UpdateChrome();

        var layout = new Grid();
        layout.Add(_content, 0, 0);
        layout.Add(topShell, 0, 0);
        layout.Add(bar, 0, 0);
        return layout;
    }

    private View BuildScrollRail()
    {
        var grip = new BoxView
        {
            WidthRequest = 2,
            HeightRequest = 48,
            CornerRadius = 1,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center
        };
        grip.SetAppThemeColor(BoxView.ColorProperty,
            Ui.MutedLight.WithAlpha(0.5f),
            Ui.MutedDark.WithAlpha(0.5f));

        var up = Ui.Icon(Ui.Icons.ArrowUp, 15, muted: true);
        var down = Ui.Icon(Ui.Icons.ArrowDown, 15, muted: true);
        up.Opacity = 0.7;
        down.Opacity = 0.7;

        var body = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
                new RowDefinition(GridLength.Auto)
            },
            Padding = new Thickness(0, 10)
        };
        body.Add(up, 0, 0);
        body.Add(grip, 0, 1);
        body.Add(down, 0, 2);

        var rail = new Border
        {
            Padding = 0,
            StrokeThickness = 1,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 22 },
            Content = body
        };

        void SetActive(bool active)
        {
            rail.SetAppThemeColor(VisualElement.BackgroundColorProperty,
                active ? Ui.Accent.WithAlpha(0.18f) : Ui.PageLight.WithAlpha(0.85f),
                active ? Ui.Signal.WithAlpha(0.22f) : Ui.CardRaisedDark.WithAlpha(0.7f));
            rail.SetAppThemeColor(Border.StrokeProperty,
                active ? Ui.Accent : Ui.BorderLight,
                active ? Ui.Signal : Ui.BorderDark);
        }

        SetActive(false);

        var surface = new ScrollRailView();
        SemanticProperties.SetDescription(surface,
            "Barra de desplazamiento. Desliza hacia arriba o hacia abajo para desplazar la PC.");
        surface.Scrolled += (_, e) =>
        {
            var steps = _invertScroll ? -e.Steps : e.Steps;
            _ = SendAsync(new PointerScrollMessage(0, steps));
            _haptics.Tap();
        };
        surface.ActiveChanged += (_, active) => SetActive(active);

        return new Grid
        {
            WidthRequest = 44,
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Fill,
            Margin = new Thickness(0, 62, 8, 78),
            Children = { rail, surface }
        };
    }

    private void UpdateChrome()
    {
        if (_topShell is null || _navBar is null)
        {
            return;
        }

        var full = _mode == "touchpad";
        var topInset = _topShell.Height > 0 ? _topShell.Height : 54;
        var bottomInset = _navBar.Height > 0 ? _navBar.Height : 64;
        var padding = full ? new Thickness(0) : new Thickness(0, topInset, 0, bottomInset);
        if (_content.Padding != padding)
        {
            _content.Padding = padding;
        }

        if (_scrollRail is not null)
        {
            _scrollRail.Margin = new Thickness(0, topInset + 8, 8, bottomInset + 8);
        }

        if (_tapButton is not null)
        {
            _tapButton.Margin = new Thickness(0, topInset + 14, 58, 0);
        }

        _topShell.SetAppThemeColor(VisualElement.BackgroundColorProperty,
            full ? Colors.Transparent : Ui.PageLight,
            full ? Colors.Transparent : Ui.PageDark);

        _navBar.VerticalOptions = LayoutOptions.End;
        _navBar.Margin = full ? new Thickness(12, 0, 12, 10) : new Thickness(0);
        _navBar.StrokeThickness = full ? 1 : 0;
        _navBar.StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle
        {
            CornerRadius = full ? 24 : 0
        };
        _navBar.SetAppThemeColor(VisualElement.BackgroundColorProperty,
            full ? Ui.CardLight.WithAlpha(0.96f) : Ui.CardLight,
            full ? Ui.CardDark.WithAlpha(0.96f) : Ui.CardDark);
        _navBar.SetAppThemeColor(Border.StrokeProperty, Ui.BorderLight, Ui.BorderDark);
        _navBar.Shadow = new Shadow
        {
            Brush = new SolidColorBrush(Colors.Black),
            Offset = new Point(0, 4),
            Radius = full ? 14 : 0,
            Opacity = full ? 0.18f : 0f
        };
    }

    private View BuildPanelLayout(string title, View content) => new ScrollView
    {
        Content = new VerticalStackLayout
        {
            Padding = new Thickness(16, 12, 16, 20),
            Spacing = 10,
            Children =
            {
                Ui.Text(title, 22, bold: true),
                Ui.Card(content)
            }
        }
    };

    private View BuildKeyboardLayout() => new ScrollView
    {
        Content = new VerticalStackLayout
        {
            Padding = new Thickness(14, 8, 14, 20),
            Spacing = 10,
            Children =
            {
                Ui.Text("Teclado", 22, bold: true),
                new HorizontalStackLayout
                {
                    Spacing = 8,
                    Children =
                    {
                        Ui.Outline("Touchpad", () =>
                        {
                            SetMode("touchpad");
                            return Task.CompletedTask;
                        }, this),
                        Ui.Outline("Ocultar", () =>
                        {
                            _textEditor.Unfocus();
                            return Task.CompletedTask;
                        }, this)
                    }
                },
                Ui.Card(
                    Ui.Text("Texto", 16, bold: true),
                    _textEditor),
                Ui.Card(
                    Ui.Text("Teclas especiales", 16, bold: true),
                    _keyRows)
            }
        }
    };

    private void BuildKeyboardPanel()
    {
        var row1 = new HorizontalStackLayout { Spacing = 6 };
        AddModifier(row1, "Ctrl", ModCtrl, 0x11);
        AddModifier(row1, "Alt", ModAlt, 0x12);
        AddModifier(row1, "Win", ModWin, 0x5B);
        AddModifier(row1, "Shift", ModShift, 0x10);
        AddKey(row1, "Esc", 0x1B);
        AddKey(row1, "Tab", 0x09);
        AddKey(row1, "⌫", 0x08);
        AddKey(row1, "Enter", 0x0D);
        _keyRows.Add(new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = row1
        });

        var row2 = new HorizontalStackLayout { Spacing = 6 };
        AddKey(row2, "←", 0x25);
        AddKey(row2, "↑", 0x26);
        AddKey(row2, "↓", 0x28);
        AddKey(row2, "→", 0x27);
        for (var i = 1; i <= 6; i++)
        {
            AddKey(row2, $"F{i}", 0x6F + i);
        }

        _keyRows.Add(new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = row2
        });

        var row3 = new HorizontalStackLayout { Spacing = 6 };
        for (var i = 7; i <= 12; i++)
        {
            AddKey(row3, $"F{i}", 0x6F + i);
        }

        AddKey(row3, "Limpiar", 0, special: async () =>
        {
            var oldLength = _lastText.Length;
            _suppressTextChange = true;
            _textEditor.Text = string.Empty;
            _lastText = string.Empty;
            _suppressTextChange = false;
            for (var i = 0; i < oldLength; i++)
            {
                await SendKeyAsync(0x08, 0);
            }
        });
        _keyRows.Add(new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = row3
        });

        _textEditor.TextChanged += OnTextChanged;
    }

    private void AddModifier(HorizontalStackLayout row, string text, int bit, int vk)
    {
        var button = Ui.Outline(text, () =>
        {
            _ = vk;
            _modifierBits ^= bit;
            UpdateModifierStyles();
            _haptics.Tap();
            return Task.CompletedTask;
        }, this);
        button.WidthRequest = 62;
        _modifierButtons[bit] = button;
        row.Add(button);
    }

    private void AddKey(HorizontalStackLayout row, string text, int vk, Func<Task>? special = null)
    {
        var button = Ui.Outline(text, async () =>
        {
            _haptics.Tap();
            if (special is not null)
            {
                await special();
                return;
            }

            var modifiers = _modifierBits;
            _modifierBits = 0;
            UpdateModifierStyles();
            await SendKeyAsync(vk, modifiers);
        }, this);
        button.MinimumWidthRequest = 52;
        if (text is "⌫" or "←" or "↑" or "↓" or "→")
        {
            button.Text = text switch
            {
                "⌫" => Ui.Icons.Backspace,
                "←" => Ui.Icons.ArrowBack,
                "↑" => Ui.Icons.ArrowUp,
                "↓" => Ui.Icons.ArrowDown,
                _ => Ui.Icons.ArrowForward
            };
            button.FontFamily = Ui.IconFont;
            button.FontSize = 20;
        }
        row.Add(button);
    }

    private void UpdateModifierStyles()
    {
        foreach (var (bit, button) in _modifierButtons)
        {
            var active = (_modifierBits & bit) != 0;
            button.SetAppThemeColor(Button.BackgroundColorProperty,
                active ? Ui.InkLight : Colors.Transparent,
                active ? Ui.Signal : Colors.Transparent);
            button.SetAppThemeColor(Button.TextColorProperty,
                active ? Color.FromArgb("#F5F1E8") : Ui.InkLight,
                active ? Ui.SignalInk : Ui.InkDark);
        }
    }

    private async void OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_suppressTextChange)
        {
            return;
        }

        var previous = _lastText;
        var next = e.NewTextValue ?? string.Empty;
        if (next.Length > 5000)
        {
            _suppressTextChange = true;
            _textEditor.Text = next[..5000];
            _suppressTextChange = false;
            next = next[..5000];
        }

        _lastText = next;
        var prefix = 0;
        while (prefix < previous.Length && prefix < next.Length && previous[prefix] == next[prefix])
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < previous.Length - prefix
               && suffix < next.Length - prefix
               && previous[^(suffix + 1)] == next[^(suffix + 1)])
        {
            suffix++;
        }

        var deleted = previous.Length - prefix - suffix;
        var inserted = next.Substring(prefix, next.Length - prefix - suffix);
        try
        {
            for (var i = 0; i < deleted; i++)
            {
                await SendKeyAsync(0x08, 0);
            }

            if (inserted.Length > 0)
            {
                await SendAsync(new TextMessage(inserted));
            }
        }
        catch (Exception ex)
        {
            _diagnostics.LastError = $"No se pudo enviar el texto: {ex.Message}";
            _diagnostics.Notify();
        }
    }

    private async Task SendKeyAsync(int vk, int modifiers)
    {
        await SendAsync(new KeyMessage(vk, true, modifiers));
        await SendAsync(new KeyMessage(vk, false, 0));
    }

    private void BuildMediaPanel()
    {
        _mediaButtons.Add(ButtonRow(false,
            ("Play / Pausa", "play_pause"),
            ("Anterior", "previous"),
            ("Siguiente", "next")));
        _mediaButtons.Add(ButtonRow(false,
            ("Volumen −", "volume_down"),
            ("Volumen +", "volume_up"),
            ("Silencio", "mute")));
    }

    private void BuildAppsPanel()
    {
        _appButtons.Add(ButtonRow(false,
            ("Navegador", "browser"),
            ("Explorador", "explorer"),
            ("Notas", "notepad")));
        _appButtons.Add(ButtonRow(false,
            ("Calculadora", "calc"),
            ("Ajustes", "settings"),
            ("Terminal", "terminal")));
        var altTab = Ui.Primary("Cambiar ventana con Alt + Tab", async () =>
        {
            await SendAsync(new AppMessage("switch"));
        }, this, compact: true);
        _appButtons.Add(altTab);
    }

    private void BuildPowerPanel()
    {
        _powerButtons.Add(ButtonRow(true,
            ("Bloquear", "lock"),
            ("Suspender", "sleep"),
            ("Apagar pantalla", "screen_off")));
        _powerButtons.Add(ButtonRow(true,
            ("Apagar PC", "shutdown"),
            ("Reiniciar PC", "restart")));
    }

    private View ButtonRow(bool power, params (string Text, string Action)[] actions)
    {
        var columns = power ? 2 : actions.Length;
        var rows = (actions.Length + columns - 1) / columns;
        var grid = new Grid
        {
            ColumnSpacing = 8,
            RowSpacing = 6
        };
        for (var i = 0; i < columns; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        }
        for (var i = 0; i < rows; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        }

        for (var i = 0; i < actions.Length; i++)
        {
            var action = actions[i];
            var danger = power && action.Action is "shutdown" or "restart";
            var button = IconAction(action.Text, GlyphForAction(action.Action), () => power
                ? ConfirmPowerAsync(action.Action)
                : SendActionAsync(action.Action), danger);
            Grid.SetColumn(button, i % columns);
            Grid.SetRow(button, i / columns);
            grid.Add(button, i % columns, i / columns);
        }

        return grid;
    }

    private static string GlyphForAction(string action) => action switch
    {
        "play_pause" => Ui.Icons.Play,
        "previous" => Ui.Icons.SkipPrevious,
        "next" => Ui.Icons.SkipNext,
        "volume_down" => Ui.Icons.VolumeDown,
        "volume_up" => Ui.Icons.VolumeUp,
        "mute" => Ui.Icons.VolumeDown,
        "browser" => Ui.Icons.Language,
        "explorer" => Ui.Icons.Folder,
        "notepad" => Ui.Icons.Description,
        "calc" => Ui.Icons.Calculate,
        "settings" => Ui.Icons.Settings,
        "terminal" => Ui.Icons.Terminal,
        "lock" => Ui.Icons.Lock,
        "sleep" => Ui.Icons.Bedtime,
        "screen_off" => Ui.Icons.Desktop,
        "shutdown" => Ui.Icons.Power,
        "restart" => Ui.Icons.Restart,
        _ => Ui.Icons.Play
    };

    private View IconAction(string text, string glyph, Func<Task> action, bool danger = false)
    {
        var icon = Ui.Icon(glyph, 18, accent: !danger);
        if (danger)
        {
            icon.SetAppThemeColor(Label.TextColorProperty, Ui.Warning, Ui.WarningDark);
        }

        var label = Ui.Text(text, 11);
        label.LineBreakMode = LineBreakMode.NoWrap;
        var stack = new HorizontalStackLayout
        {
            Spacing = 7,
            VerticalOptions = LayoutOptions.Center,
            Children = { icon, label }
        };
        var border = new Border
        {
            Padding = new Thickness(11, 10),
            StrokeThickness = 1,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 14 },
            Content = stack
        };
        border.SetAppThemeColor(VisualElement.BackgroundColorProperty, Ui.CardLight, Ui.CardRaisedDark);
        border.SetAppThemeColor(Border.StrokeProperty, Ui.BorderLight, Ui.BorderDark);
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) =>
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                await DisplayAlertAsync("Error", ex.Message, "Cerrar");
            }
        };
        border.GestureRecognizers.Add(tap);
        return border;
    }

    private Task SendActionAsync(string action)
    {
        if (action is "play_pause" or "next" or "previous" or "volume_up" or "volume_down" or "mute" or "stop")
        {
            return SendAsync(new MediaMessage(action));
        }

        return SendAsync(new AppMessage("open", action));
    }

    private async Task ConfirmPowerAsync(string action)
    {
        var label = action switch
        {
            "lock" => "Bloquear la sesión de Windows",
            "sleep" => "Suspender la PC",
            "screen_off" => "Apagar la pantalla",
            "shutdown" => "Apagar la PC",
            "restart" => "Reiniciar la PC",
            _ => action
        };
        var confirmed = await DisplayAlertAsync("Confirmar energía", $"{label}. ¿Continuar?", "Sí", "Cancelar");
        if (!confirmed)
        {
            return;
        }

        await SendAsync(new PowerMessage(action));
        _panelStatus.Text = $"{label}: enviado.";
    }

    private async Task SendClipboardAsync()
    {
        var text = _clipboardEditor.Text ?? string.Empty;
        if (text.Length == 0)
        {
            _panelStatus.Text = "No hay texto que enviar.";
            return;
        }

        var total = (text.Length + ClipboardChunk - 1) / ClipboardChunk;
        for (var part = 0; part < total; part++)
        {
            var chunk = text.Substring(part * ClipboardChunk, Math.Min(ClipboardChunk, text.Length - (part * ClipboardChunk)));
            await SendAsync(new ClipboardMessage(chunk, part, part == total - 1));
        }

        _panelStatus.Text = $"Enviados {text.Length} caracteres en {total} parte(s).";
        _haptics.Tap();
    }

    private async Task ToggleTapToPositionAsync()
    {
        var enabled = !_touchpad.TapToPosition;
        _touchpad.TapToPosition = enabled;
        _settings.Update(s => s.TapToPosition = enabled);
        UpdateTapChip();
        if (_tapRowDetail is not null)
        {
            _tapRowDetail.Text = enabled
                ? "Activado · un toque coloca el puntero"
                : "Desactivado";
        }
        _haptics.Tap();
        _panelStatus.Text = enabled ? "Toque para posicionar activado." : "Toque para posicionar desactivado.";
        await Task.CompletedTask;
    }

    private Border BuildNavBar()
    {
        var grid = new Grid
        {
            ColumnSpacing = 4,
            Padding = new Thickness(8, 6, 8, 8)
        };
        for (var i = 0; i < 5; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        }

        void Add(int column, string mode, string glyph, string text, Func<Task> action)
        {
            var item = new NavItem(mode, glyph, text, action, this);
            _navItems[mode] = item;
            Grid.SetColumn(item, column);
            grid.Add(item, column, 0);
        }

        Add(0, "touchpad", Ui.Icons.Touch, "Touchpad", () => { SetMode("touchpad"); return Task.CompletedTask; });
        Add(1, "keyboard", Ui.Icons.Keyboard, "Teclado", () => { SetMode("keyboard"); return Task.CompletedTask; });
        Add(2, "media", Ui.Icons.PlayCircle, "Media", () => { SetMode("media"); return Task.CompletedTask; });
        Add(3, "apps", Ui.Icons.Apps, "Apps", () => { SetMode("apps"); return Task.CompletedTask; });
        Add(4, "more", Ui.Icons.More, "Más", () => { SetMode("more"); return Task.CompletedTask; });

        var bar = new Border
        {
            StrokeThickness = 0,
            Content = grid
        };
        bar.SetAppThemeColor(VisualElement.BackgroundColorProperty, Ui.CardLight, Ui.CardDark);
        return bar;
    }

    private View BuildMorePanel()
    {
        var rows = new VerticalStackLayout { Spacing = 0 };

        void AddRow(string glyph, string title, string detail, Func<Task> action, out Label detailLabel)
        {
            detailLabel = Ui.Text(detail, 12, muted: true);
            var row = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Auto),
                    new ColumnDefinition(GridLength.Star)
                },
                ColumnSpacing = 12,
                Padding = new Thickness(2, 12)
            };
            row.Add(Ui.Icon(glyph, 22, accent: true), 0, 0);
            row.Add(new VerticalStackLayout
            {
                Spacing = 2,
                VerticalOptions = LayoutOptions.Center,
                Children = { Ui.Text(title, 15, bold: true), detailLabel }
            }, 1, 0);
            var tap = new TapGestureRecognizer();
            tap.Tapped += async (_, _) =>
            {
                try
                {
                    await action();
                }
                catch (Exception ex)
                {
                    await DisplayAlertAsync("Error", ex.Message, "Cerrar");
                }
            };
            row.GestureRecognizers.Add(tap);
            rows.Add(row);
        }

        void AddSeparator()
        {
            var line = new BoxView { HeightRequest = 1 };
            line.SetAppThemeColor(BoxView.ColorProperty, Ui.BorderLight, Ui.BorderDark);
            rows.Add(line);
        }

        AddRow(Ui.Icons.Power, "Energía", "Suspender, reiniciar o apagar la PC", () =>
        {
            SetMode("power");
            return Task.CompletedTask;
        }, out _);
        AddSeparator();
        AddRow(Ui.Icons.Clipboard, "Portapapeles", "Enviar texto del celular a la PC", () =>
        {
            SetMode("clipboard");
            return Task.CompletedTask;
        }, out _);
        AddSeparator();
        AddRow(Ui.Icons.Touch, "Toque para posicionar",
            _touchpad.TapToPosition ? "Activado · un toque coloca el puntero" : "Desactivado",
            ToggleTapToPositionAsync, out _tapRowDetail);
        AddSeparator();
        AddRow(Ui.Icons.Terminal, "Diagnóstico", "Latencia, pérdida y red", async () =>
            await Navigation.PushAsync(ActivatorUtilities.CreateInstance<DiagnosticsPage>(_services)), out _);
        AddSeparator();
        AddRow(Ui.Icons.Settings, "Ajustes", "Sensibilidad y preferencias", async () =>
            await Navigation.PushAsync(new SettingsPage(_settings)), out _);
        AddSeparator();
        AddRow(Ui.Icons.Description, "Información", "Red, teclado, energía y privacidad", async () =>
            await Navigation.PushAsync(new InfoPage()), out _);

        return new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(16, 12, 16, 20),
                Spacing = 10,
                Children =
                {
                    Ui.Text("Más", 22, bold: true),
                    Ui.Card(rows)
                }
            }
        };
    }

    private void UpdateTapChip()
    {
        if (_tapButton is null)
        {
            return;
        }

        var enabled = _touchpad.TapToPosition;
        _tapButton.SetAppThemeColor(Button.BackgroundColorProperty,
            enabled ? Ui.InkLight : Colors.Transparent,
            enabled ? Ui.Signal : Colors.Transparent);
        _tapButton.SetAppThemeColor(Button.TextColorProperty,
            enabled ? Color.FromArgb("#F5F1E8") : Ui.Accent,
            enabled ? Ui.SignalInk : Ui.AccentDark);
        _tapButton.SetAppThemeColor(Button.BorderColorProperty,
            enabled ? Ui.InkLight : Ui.BorderLight,
            enabled ? Ui.Signal : Ui.BorderDark);
    }

    private void AddModeView(string mode, View view)
    {
        view.IsVisible = false;
        _modeViews[mode] = view;
        _content.Add(view, 0, 0);
    }

    private void SetMode(string mode, bool haptic = true)
    {
        _mode = mode;
        foreach (var (name, view) in _modeViews)
        {
            view.IsVisible = name == mode;
        }

        foreach (var (name, item) in _navItems)
        {
            var active = name == mode || (name == "more" && mode is "power" or "clipboard");
            item.SetActive(active);
        }

        if (mode == "keyboard")
        {
            _ = Task.Delay(120).ContinueWith(_ => MainThread.BeginInvokeOnMainThread(() => _textEditor.Focus()));
        }
        else
        {
            _textEditor.Unfocus();
            _clipboardEditor.Unfocus();
        }

        if (haptic)
        {
            _haptics.Tap();
        }

        UpdateChrome();
    }

    private void OnTouchpadAction(object? sender, TouchpadAction action)
    {
        if (_leaving)
        {
            return;
        }

        if (_touchpadHint.IsVisible)
        {
            _touchpadHint.IsVisible = false;
        }

        switch (action.Kind)
        {
            case TouchpadActionKind.Move:
                _batcher.Add(action.X, action.Y);
                break;
            case TouchpadActionKind.Click:
                _ = ClickAsync("left");
                break;
            case TouchpadActionKind.RightClick:
                _ = ClickAsync("right");
                break;
            case TouchpadActionKind.Scroll:
                _ = SendAsync(new PointerScrollMessage(action.X, _invertScroll ? -action.Y : action.Y));
                break;
            case TouchpadActionKind.DragStart:
                _ = SendAsync(new PointerButtonMessage("left", true));
                break;
            case TouchpadActionKind.DragEnd:
                _ = SendAsync(new PointerButtonMessage("left", false));
                break;
            case TouchpadActionKind.Zoom:
                if (Math.Abs(action.Value) >= 1)
                {
                    _ = ZoomAsync((int)action.Value);
                }

                break;
            case TouchpadActionKind.AbsoluteTap:
                _ = AbsoluteClickAsync(action.X, action.Y);
                break;
        }
    }

    private async Task ClickAsync(string button)
    {
        await SendAsync(new PointerButtonMessage(button, true));
        await SendAsync(new PointerButtonMessage(button, false));
    }

    private async Task AbsoluteClickAsync(double x, double y)
    {
        await SendAsync(new PointerMoveMessage(x, y, true));
        await ClickAsync("left");
    }

    private async Task ZoomAsync(int notches)
    {
        await SendAsync(new KeyMessage(0x11, true, 0));
        foreach (var _ in Enumerable.Range(0, Math.Abs(notches)))
        {
            await SendAsync(new PointerScrollMessage(0, Math.Sign(notches)));
        }

        await SendAsync(new KeyMessage(0x11, false, 0));
    }

    private async Task MotionLoopAsync(CancellationToken cancellationToken)
    {
        var nextSend = 0L;
        var minInterval = TimeSpan.FromMilliseconds(6);
        try
        {
            while (true)
            {
                await _batcher.WaitAsync(cancellationToken).ConfigureAwait(false);
                var wait = minInterval - Stopwatch.GetElapsedTime(nextSend);
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
                }

                var delta = _batcher.Take();
                if (delta is null)
                {
                    continue;
                }

                var waitMs = _batcher.LastWaitMs;
                if (waitMs > 15)
                {
                    global::Android.Util.Log.Warn("LanPadMotion",
                        $"cola {waitMs:0.0} ms delta={delta.Value.Dx:0.0},{delta.Value.Dy:0.0}");
                }

                var sendStarted = Stopwatch.GetTimestamp();
                await SendPointerAsync(new PointerMoveMessage(delta.Value.Dx, delta.Value.Dy, false)).ConfigureAwait(false);
                var sendMs = Stopwatch.GetElapsedTime(sendStarted).TotalMilliseconds;
                if (sendMs > 10)
                {
                    global::Android.Util.Log.Warn("LanPadMotion", $"envío {sendMs:0.0} ms");
                }
                nextSend = Stopwatch.GetTimestamp();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task SendPointerAsync(IProtocolMessage message)
    {
        var client = _client;
        if (client.State != ClientState.Connected)
        {
            return;
        }

        try
        {
            await client.SendAsync(message, _pageCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                _diagnostics.LastError = $"No se pudo enviar {message.GetType().Name}: {ex.Message}";
                _diagnostics.Notify();
            });
        }
    }

    private async Task SendAsync(IProtocolMessage message)
    {
        var client = _client;
        if (client.State != ClientState.Connected)
        {
            return;
        }

        try
        {
            await client.SendAsync(message, _pageCts.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _diagnostics.LastError = $"No se pudo enviar {message.GetType().Name}: {ex.Message}";
            _diagnostics.Notify();
        }
    }

    private void SubscribeClient(RemoteClient client)
    {
        client.StateChanged += (state, reason) =>
        {
            if (!ReferenceEquals(client, _client))
            {
                return;
            }

            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (state == ClientState.Connected)
                {
                    _diagnostics.Connected = true;
                    UpdateStatus("Conectado", Ui.Accent);
                    _reconnectBar.IsVisible = false;
                    ScreenKeeper.Set(_visible && !_paused);
        WifiLowLatency.Set(_visible && !_paused);
                }
                else if (state is ClientState.Disconnected or ClientState.Failed)
                {
                    _diagnostics.Connected = false;
                    _diagnostics.LastError = reason ?? "Conexión perdida.";
                    _diagnostics.Notify();
                    UpdateStatus("Desconectado", Ui.Warning);
                    if (!_leaving && !_paused)
                    {
                        StartReconnect();
                    }
                }
                else if (state == ClientState.Revoked)
                {
                    _diagnostics.Connected = false;
                    _diagnostics.LastError = "La PC revocó este dispositivo.";
                    _diagnostics.Notify();
                    _ = ShowRevokedAsync();
                }
            });
        };

        client.LatencyChanged += snapshot =>
        {
            if (!ReferenceEquals(client, _client))
            {
                return;
            }

            MainThread.BeginInvokeOnMainThread(() => ApplyLatency(snapshot));
        };

        client.ErrorReceived += message =>
        {
            if (!ReferenceEquals(client, _client))
            {
                return;
            }

            MainThread.BeginInvokeOnMainThread(() =>
            {
                _diagnostics.LastError = message;
                _diagnostics.Notify();
                _panelStatus.Text = message;
            });
        };
    }

    private void StartReconnect()
    {
        if (_reconnecting || _leaving)
        {
            return;
        }

        _ = ReconnectLoopAsync();
    }

    private async Task ReconnectLoopAsync()
    {
        _reconnecting = true;
        var attempt = 0;
        UpdateStatus("Reconectando", Ui.Warning);
        try
        {
            while (!_leaving && !_pageCts.IsCancellationRequested)
            {
                var delay = attempt switch
                {
                    0 => 1,
                    1 => 2,
                    2 => 4,
                    _ => 8
                };
                _reconnectBar.IsVisible = true;
                _reconnectBar.Text = $"Sin PC. Reintento {attempt + 1} en {delay} s.";
                await Task.Delay(TimeSpan.FromSeconds(delay), _pageCts.Token);
                attempt++;
                _diagnostics.ReconnectAttempts = attempt;
                _diagnostics.Notify();

                if (!_network.HasLocalNetwork)
                {
                    _reconnectBar.Text = "Sin red local. Conecta la Wi-Fi o Ethernet.";
                    continue;
                }

                var known = _devices.FindByFingerprint(_target.Fingerprint)
                            ?? _devices.FindForEndpoint(_target.Address.ToString(), _target.Port);
                var secret = known is null ? null : _devices.GetSecret(known);
                if (secret is null)
                {
                    UpdateStatus("Necesita emparejar", Ui.Warning);
                    _reconnectBar.Text = "El secreto ya no está. Vuelve a emparejar.";
                    return;
                }

                RemoteClient? next = null;
                try
                {
                    next = new RemoteClient(new RemoteClientOptions
                    {
                        DeviceId = _settings.DeviceId,
                        DeviceName = _settings.Current.DeviceName,
                        PinProvider = _ => Task.FromResult<string?>(null)
                    });
                    var info = await next.ConnectAsync(
                        _target.Address,
                        _target.Port,
                        _target.Name,
                        secret,
                        _pageCts.Token);

                    var previous = _client;
                    _client = next;
                    next = null;
                    SubscribeClient(_client);
                    _diagnostics.HostName = info.HostName;
                    _diagnostics.Connected = true;
                    _diagnostics.ConnectedSince = DateTimeOffset.UtcNow;
                    _diagnostics.PublicFirewall = info.PublicFirewall;
                    _diagnostics.LastError = null;
                    _diagnostics.Notify();
                    if (known is not null)
                    {
                        _devices.RecordSeen(known, info.HostName, _target.Address.ToString(), _target.Port, info.Mac);
                    }

                    UpdateStatus("Conectado", Ui.Accent);
                    _reconnectBar.IsVisible = false;
                    ScreenKeeper.Set(_visible);
        WifiLowLatency.Set(_visible);
                    await previous.DisposeAsync();
                    return;
                }
                catch (RemoteClientException ex)
                {
                    _diagnostics.LastError = ex.Message;
                    _reconnectBar.Text = ex.Message;
                    if (ex.Code is "needs_pairing" or "pin_required" or "locked" or "version_mismatch")
                    {
                        UpdateStatus("No se puede reconectar", Ui.Warning);
                        return;
                    }
                }
                catch (OperationCanceledException) when (_pageCts.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _diagnostics.LastError = ex.Message;
                }
                finally
                {
                    if (next is not null)
                    {
                        await next.DisposeAsync();
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _reconnecting = false;
        }
    }

    private void UpdateConnectedState()
    {
        if (_client.State == ClientState.Connected)
        {
            UpdateStatus("Conectado", Ui.Accent);
            ApplyLatency(_client.Latency.Snapshot());
        }
        else
        {
            UpdateStatus("Desconectado", Ui.Warning);
        }

        _diagnostics.Connected = _client.State == ClientState.Connected;
        _diagnostics.HostName = _target.Name;
        _diagnostics.HostIp = _target.Address.ToString();
        _diagnostics.Port = _target.Port;
        _diagnostics.Notify();
    }

    private void UpdateStatus(string text, Color color)
    {
        _statusText.Text = text;
        ApplyThemeColors();
        _statusDot.Text = _client.State == ClientState.Connected ? Ui.Icons.Wifi : Ui.Icons.WifiOff;
        var dark = IsDarkTheme();
        _statusDot.TextColor = color == Ui.Accent
            ? (dark ? Ui.AccentDark : Ui.Accent)
            : (dark ? Ui.WarningDark : Ui.Warning);
    }

    private static bool IsDarkTheme()
        => Application.Current?.RequestedTheme == AppTheme.Dark
           || Application.Current?.PlatformAppTheme == AppTheme.Dark;

    private void ApplyThemeColors()
    {
        var dark = IsDarkTheme();
        _statusText.TextColor = Ui.SignalInk;
        _reconnectBar.TextColor = dark ? Ui.WarningDark : Ui.Warning;
        _panelStatus.TextColor = dark ? Ui.MutedDark : Ui.MutedLight;
        _latency.TextColor = dark ? Ui.MutedDark : Ui.MutedLight;
        _battery.TextColor = dark ? Ui.MutedDark : Ui.MutedLight;
    }

    private void OnThemeChanged(object? sender, AppThemeChangedEventArgs e)
        => MainThread.BeginInvokeOnMainThread(ApplyThemeColors);

    private void ApplyLatency(LatencySnapshot snapshot)
    {
        _latency.Text = snapshot.CurrentMs is { } current ? $"{current:0} ms" : "—";
        _diagnostics.Latency = snapshot;
        _diagnostics.Notify();
        if (snapshot.CurrentMs is > 40)
        {
            global::Android.Util.Log.Warn("LanPadMotion", $"rtt {snapshot.CurrentMs:0.0} ms");
        }
    }

    private void UpdateBattery()
    {
        try
        {
            var info = Battery.Default;
            double? level = info.ChargeLevel < 0 ? null : info.ChargeLevel * 100;
            _battery.Text = level is null ? "—" : $"{level:0}%";
        }
        catch (Exception)
        {
            _battery.Text = "—";
        }
    }

    private void OnBatteryInfoChanged(object? sender, BatteryInfoChangedEventArgs e)
        => MainThread.BeginInvokeOnMainThread(UpdateBattery);

    private void OnResumed()
    {
        if (_leaving)
        {
            return;
        }

        _paused = false;
        _visible = true;
        ScreenKeeper.Set(_client.State == ClientState.Connected);
        WifiLowLatency.Set(_client.State == ClientState.Connected);
        if (_client.State != ClientState.Connected)
        {
            StartReconnect();
        }
    }

    private void OnPaused()
    {
        if (_leaving)
        {
            return;
        }

        _paused = true;
        ScreenKeeper.Set(false);
        WifiLowLatency.Set(false);
        _ = _client.DisconnectAsync("La app pasó a segundo plano.");
    }

    private void OnNetworkChanged()
    {
        if (_leaving || _paused)
        {
            return;
        }

        var key = NetworkKey();
        if (string.Equals(key, _lastNetworkKey, StringComparison.Ordinal))
        {
            return;
        }

        _lastNetworkKey = key;
        if (_client.State == ClientState.Connected)
        {
            _ = RestartSessionAsync();
        }
    }

    private async Task RestartSessionAsync()
    {
        _reconnectBar.IsVisible = true;
        _reconnectBar.Text = "Cambió la red. Reconectando...";
        await _client.DisconnectAsync("Cambió la red local.");
        StartReconnect();
    }

    private string NetworkKey()
        => $"{_network.CurrentNetwork}:{_network.InterfaceName}:{_network.HasInternet}";

    private async Task ShowRevokedAsync()
    {
        if (_leaving)
        {
            return;
        }

        await DisplayAlertAsync(
            "Dispositivo revocado",
            "La PC eliminó este celular. Vuelve a emparejarlo con un PIN nuevo.",
            "Volver");
        await LeaveAsync();
    }

    private async Task LeaveAsync()
    {
        if (_leaving)
        {
            return;
        }

        _leaving = true;
        _batteryTimer.Stop();
        ScreenKeeper.Set(false);
        WifiLowLatency.Set(false);
        MainActivity.Resumed -= OnResumed;
        MainActivity.Paused -= OnPaused;
        _network.Changed -= OnNetworkChanged;
        Battery.Default.BatteryInfoChanged -= OnBatteryInfoChanged;
        if (Application.Current is { } app)
        {
            app.RequestedThemeChanged -= OnThemeChanged;
        }
        await _pageCts.CancelAsync();
        _diagnostics.Connected = false;
        _diagnostics.Notify();
        try
        {
            await _client.DisconnectAsync("Sesión cerrada desde el celular.");
            await _client.DisposeAsync();
        }
        catch (Exception)
        {
        }

        await Navigation.PopAsync();
    }

    private sealed class NavItem : Border
    {
        private readonly Label _icon;
        private readonly Label _label;
        private readonly BoxView _underline;

        public string Mode { get; }

        public NavItem(string mode, string glyph, string text, Func<Task> action, Page page)
        {
            Mode = mode;
            _icon = new Label
            {
                Text = glyph,
                FontFamily = Ui.IconFont,
                FontSize = 22,
                HorizontalTextAlignment = TextAlignment.Center,
                VerticalTextAlignment = TextAlignment.Center,
                LineBreakMode = LineBreakMode.NoWrap
            };
            _label = new Label
            {
                Text = text,
                FontSize = 9,
                HorizontalTextAlignment = TextAlignment.Center,
                LineBreakMode = LineBreakMode.NoWrap
            };
            _underline = new BoxView
            {
                Color = Ui.Signal,
                HeightRequest = 2,
                HorizontalOptions = LayoutOptions.Fill,
                IsVisible = false
            };

            var stack = new VerticalStackLayout
            {
                Spacing = 2,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
                Children = { _icon, _label }
            };
            var grid = new Grid
            {
                RowDefinitions =
                {
                    new RowDefinition(GridLength.Star),
                    new RowDefinition(2)
                },
                Children = { stack, _underline }
            };
            grid.SetRow(_underline, 1);

            Content = grid;
            Padding = new Thickness(4);
            StrokeThickness = 0;
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 14 };
            BackgroundColor = Colors.Transparent;

            var tap = new TapGestureRecognizer();
            tap.Tapped += async (_, _) =>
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
            GestureRecognizers.Add(tap);
            SetActive(false);
        }

        public void SetActive(bool active)
        {
            _icon.SetAppThemeColor(Label.TextColorProperty,
                active ? Ui.Accent : Ui.MutedLight,
                active ? Ui.AccentDark : Ui.MutedDark);
            _label.SetAppThemeColor(Label.TextColorProperty,
                active ? Ui.Accent : Ui.MutedLight,
                active ? Ui.AccentDark : Ui.MutedDark);
            _underline.IsVisible = active;
        }
    }
}








