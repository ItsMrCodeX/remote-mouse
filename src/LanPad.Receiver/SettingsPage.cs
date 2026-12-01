using System.Diagnostics;
using LanPad.Protocol.Security;
using LanPad.Receiver.Services;
using Microsoft.Maui.Controls.Shapes;
using ZXing.Net.Maui;
using ZXing.Net.Maui.Controls;
using Switch = Microsoft.Maui.Controls.Switch;

namespace LanPad.Receiver;

public sealed class SettingsPage : ContentPage
{
    private static readonly Color Accent = Color.FromArgb("#466B1F");
    private static readonly Color AccentDark = Color.FromArgb("#B6F36B");
    private static readonly Color CardLight = Color.FromArgb("#FFFFFF");
    private static readonly Color CardDark = Color.FromArgb("#142126");
    private static readonly Color PageLight = Color.FromArgb("#F0ECE0");
    private static readonly Color PageDark = Color.FromArgb("#0B1114");
    private static readonly Color InkLight = Color.FromArgb("#14211E");
    private static readonly Color InkDark = Color.FromArgb("#E8EFEA");
    private static readonly Color MutedLight = Color.FromArgb("#5A6863");
    private static readonly Color MutedDark = Color.FromArgb("#9BAEA7");
    private static readonly Color BorderLight = Color.FromArgb("#E3DDD0");
    private static readonly Color BorderDark = Color.FromArgb("#24363D");
    private static readonly Color Signal = Color.FromArgb("#B6F36B");
    private static readonly Color SignalInk = Color.FromArgb("#14211E");
    private static readonly Color Warning = Color.FromArgb("#B45309");
    private static readonly Color WarningDark = Color.FromArgb("#E6B450");
    private static readonly Color Danger = Color.FromArgb("#C2543F");
    private static readonly Color DangerDark = Color.FromArgb("#E8846F");
    private static readonly Color SideText = Color.FromArgb("#E8EFEA");
    private static readonly Color SideMuted = Color.FromArgb("#9BAEA7");
    private static readonly Color SideActive = Color.FromArgb("#19282E");

    private readonly ReceiverHost _host;
    private readonly Entry _name = new();
    private readonly Slider _sensitivity = new() { Minimum = 0.2, Maximum = 4, Value = 1 };
    private readonly Label _sensitivityValue = Text("1.00×", 13, muted: true);
    private readonly Switch _naturalScroll = new();
    private readonly Switch _startWithWindows = new();
    private readonly Label _saveStatus = Text(string.Empty, 12, muted: true);
    private readonly Label _pcName = new()
    {
        Text = "—",
        FontSize = 16,
        FontAttributes = FontAttributes.Bold,
        TextColor = SideText
    };
    private readonly Label _title = new()
    {
        FontSize = 30,
        FontAttributes = FontAttributes.Bold,
        LineBreakMode = LineBreakMode.WordWrap
    };
    private readonly Label _status = Text("Iniciando", 13);
    private readonly Label _statusRight = Text("SIN SESIÓN · 0 ms", 9, muted: true);
    private readonly Label _pin = new()
    {
        Text = "------",
        FontSize = 32,
        FontAttributes = FontAttributes.Bold,
        CharacterSpacing = 1
    };
    private readonly Label _pinHint = new() { FontSize = 11 };
    private readonly Label _pinAttempts = Text(string.Empty, 11, muted: true);
    private readonly BarcodeGeneratorView _qr = new()
    {
        WidthRequest = 190,
        HeightRequest = 190,
        HorizontalOptions = LayoutOptions.Fill,
        VerticalOptions = LayoutOptions.Fill,
        BackgroundColor = Colors.White,
        ForegroundColor = Colors.Black,
        Format = BarcodeFormat.QrCode,
        CharacterSet = "UTF-8"
    };
    private readonly Label _qrMissing = Text("Sin IPv4 local: no se puede generar el QR.", 12, muted: true);
    private readonly Label _sessionName = Text("Nadie conectado", 18, bold: true);
    private readonly Label _sessionDetail = Text(string.Empty, 11, muted: true);
    private readonly Label _sessionRtt = Text("—", 13, bold: true);
    private readonly Label _sessionP95 = Text("—", 13, bold: true);
    private readonly Label _sessionLoss = Text("—", 13, bold: true);
    private readonly Label _linkState = Text("—", 22, bold: true);
    private readonly Label _rttBig = Text("—", 34, bold: true);
    private readonly Label _p95 = Text("—", 13, bold: true);
    private readonly Label _loss = Text("—", 13, bold: true);
    private readonly Label _pings = Text("—", 13, bold: true);
    private readonly Label _sessionAge = Text("—", 13, bold: true);
    private readonly Label _adapterSummary = Text("Sin red local.", 12, muted: true);
    private readonly Label _errorBig = Text("Ninguno.", 21, bold: true);
    private readonly Label _devicesTitle = Text("Ningún equipo emparejado", 19, bold: true);
    private readonly Label _firewallTitle = Text("Firewall", 13, bold: true);
    private readonly Label _firewallSummary = Text(string.Empty, 12, muted: true);
    private readonly Label _privacyPath = Text("%LOCALAPPDATA%\\LanPad", 11, muted: true);
    private readonly VerticalStackLayout _addressesList = new() { Spacing = 0 };
    private readonly VerticalStackLayout _devicesList = new() { Spacing = 0 };
    private readonly VerticalStackLayout _adaptersList = new() { Spacing = 0 };
    private readonly VerticalStackLayout _wizardAdapters = new() { Spacing = 8 };
    private readonly ContentView _contentHost = new();
    private readonly BoxView _statusDot = new()
    {
        WidthRequest = 7,
        HeightRequest = 7,
        CornerRadius = 3.5,
        Color = Signal,
        VerticalOptions = LayoutOptions.Center
    };
    private readonly BoxView _firewallDot = new()
    {
        WidthRequest = 7,
        HeightRequest = 7,
        CornerRadius = 3.5,
        VerticalOptions = LayoutOptions.Center
    };
    private readonly List<(string Key, Border Border, BoxView Bar, Label Number, Label Label)> _navItems = [];

    private ScrollView _connectionView = null!;
    private ScrollView _diagnosticsView = null!;
    private ScrollView _preferencesView = null!;
    private ScrollView _informationView = null!;
    private Border _pairOverlay = null!;
    private Border _wizardOverlay = null!;
    private Label _pairName = null!;
    private Label _pairPin = null!;
    private Label _pairMeta = null!;
    private Label _pairFoot = null!;
    private PairingChallenge? _pairChallenge;
    private Button _segUnicode = null!;
    private Button _segCompatible = null!;
    private Label _wizardIps = null!;
    private Label _wizardProfile = null!;
    private Label _wizardCommands = null!;

    private IDispatcherTimer? _timer;
    private bool _refreshing;
    private bool _listsDirty = true;
    private bool _wizardDismissed;
    private string? _lastQrValue;
    private string? _lastTitleName;
    private bool _lastTitleDark;
    private string _currentView = "connection";
    private string _keyboardMode = "normal";

    public SettingsPage(ReceiverHost host)
    {
        _host = host;
        Title = "LanPad";
        BackgroundColor = PageLight;
        this.SetAppThemeColor(BackgroundColorProperty, PageLight, PageDark);
        StyleSlider(_sensitivity);
        StyleSwitch(_naturalScroll);
        StyleSwitch(_startWithWindows);
        _pin.SetAppThemeColor(Label.TextColorProperty, InkLight, InkDark);
        _pinHint.SetAppThemeColor(Label.TextColorProperty, Accent, AccentDark);
        _name.SetAppThemeColor(Entry.TextColorProperty, InkLight, InkDark);
        _name.SetAppThemeColor(Entry.PlaceholderColorProperty, MutedLight, MutedDark);

        _qrMissing.SetAppThemeColor(Label.TextColorProperty, MutedLight, MutedDark);
        _linkState.SetAppThemeColor(Label.TextColorProperty, Accent, AccentDark);
        _rttBig.SetAppThemeColor(Label.TextColorProperty, Accent, AccentDark);
        _errorBig.SetAppThemeColor(Label.TextColorProperty, InkLight, InkDark);

        _name.TextChanged += (_, _) => _saveStatus.Text = string.Empty;
        _sensitivity.ValueChanged += (_, e) => _sensitivityValue.Text = $"{e.NewValue:0.00}×";

        Content = BuildContent();
        ShowView("connection");

        _host.Changed += OnHostChanged;
        _host.PairingRequested += OnPairingRequested;
        _host.PairingClosed += OnPairingClosed;
        if (Application.Current is { } app)
        {
            app.RequestedThemeChanged += (_, _) =>
            {
                UpdateTitle();
                UpdateKeyboardSegments();
            };
        }
    }

    public void RequestRefresh()
    {
        _listsDirty = true;
        MainThread.BeginInvokeOnMainThread(() => _ = RefreshAsync());
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _timer ??= Dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick -= OnTick;
        _timer.Tick += OnTick;
        _timer.Start();
        RequestRefresh();
    }

    protected override void OnDisappearing()
    {
        _timer?.Stop();
        base.OnDisappearing();
    }

    private View BuildContent()
    {
        _connectionView = BuildConnectionView();
        _diagnosticsView = BuildDiagnosticsView();
        _preferencesView = BuildPreferencesView();
        _informationView = BuildInformationView();
        _contentHost.Content = _connectionView;
        _contentHost.BackgroundColor = Colors.Transparent;

        var shell = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(224),
                new ColumnDefinition(GridLength.Star)
            }
        };
        shell.Add(BuildSidebar(), 0, 0);
        shell.Add(_contentHost, 1, 0);

        _pairOverlay = BuildPairingOverlay();
        _wizardOverlay = BuildFirstRunOverlay();
        _pairOverlay.IsVisible = false;
        _wizardOverlay.IsVisible = false;

        var root = new Grid();
        root.Add(shell);
        root.Add(_pairOverlay);
        root.Add(_wizardOverlay);
        return root;
    }

    private View BuildSidebar()
    {
        var nav = new VerticalStackLayout { Spacing = 4 };
        AddNav(nav, "connection", "01", "Conexión");
        AddNav(nav, "diagnostics", "02", "Diagnóstico");
        AddNav(nav, "preferences", "03", "Preferencias");
        AddNav(nav, "information", "04", "Información");

        var top = new VerticalStackLayout
        {
            Spacing = 6,
            Children =
            {
                SideEyebrow("RECEPTOR"),
                _pcName,
                new BoxView { HeightRequest = 18, Color = Colors.Transparent },
                nav
            }
        };

        var footer = new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                new BoxView { HeightRequest = 1 }.WithSideBorder(),
                SideLabel("v1.0 · LAN", 9, muted: true),
                new HorizontalStackLayout
                {
                    Spacing = 6,
                    Children =
                    {
                        new BoxView
                        {
                            Color = Signal,
                            WidthRequest = 6,
                            HeightRequest = 6,
                            CornerRadius = 3,
                            VerticalOptions = LayoutOptions.Center
                        },
                        SideLabel("Receptor activo", 9, muted: true)
                    }
                }
            }
        };

        var grid = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
                new RowDefinition(GridLength.Auto)
            },
            Padding = new Thickness(16, 24, 16, 20)
        };
        grid.Add(top, 0, 0);
        grid.Add(footer, 0, 2);

        return new Border
        {
            BackgroundColor = PageDark,
            StrokeThickness = 0,
            Content = grid
        };
    }

    private void AddNav(VerticalStackLayout nav, string key, string number, string label)
    {
        var bar = new BoxView
        {
            WidthRequest = 2,
            HeightRequest = 20,
            CornerRadius = 1,
            Color = Signal,
            Opacity = 0,
            VerticalOptions = LayoutOptions.Center
        };
        var numberLabel = new Label
        {
            Text = number,
            FontSize = 9,
            TextColor = SideMuted,
            VerticalOptions = LayoutOptions.Center
        };
        var nameLabel = new Label
        {
            Text = label,
            FontSize = 12,
            TextColor = SideMuted,
            VerticalOptions = LayoutOptions.Center
        };
        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(2),
                new ColumnDefinition(28),
                new ColumnDefinition(GridLength.Star)
            },
            ColumnSpacing = 10,
            Padding = new Thickness(10, 0),
            HeightRequest = 42
        };
        row.Add(bar, 0, 0);
        row.Add(numberLabel, 1, 0);
        row.Add(nameLabel, 2, 0);

        var hit = new Button
        {
            Text = string.Empty,
            BackgroundColor = Colors.Transparent,
            BorderWidth = 0,
            Padding = 0,
            CornerRadius = 8,
            Opacity = 0,
            AutomationId = $"nav-{key}"
        };
        hit.Clicked += (_, _) => ShowView(key);
        row.Add(hit, 0, 0);
        Grid.SetColumnSpan(hit, 3);

        var border = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            Content = row
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => ShowView(key);
        border.GestureRecognizers.Add(tap);

        _navItems.Add((key, border, bar, numberLabel, nameLabel));
        nav.Add(border);
    }

    private ScrollView BuildConnectionView()
    {
        var header = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            },
            ColumnSpacing = 16
        };
        header.Add(new VerticalStackLayout
        {
            Spacing = 4,
            Children =
            {
                Eyebrow("CONEXIÓN"),
                _title
            }
        }, 0, 0);
        header.Add(SecondaryAction("Copiar dirección", CopyAddressAsync), 1, 0);

        var statusStrip = Card(new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            },
            Children =
            {
                new HorizontalStackLayout
                {
                    Spacing = 8,
                    VerticalOptions = LayoutOptions.Center,
                    Children = { _statusDot, _status }
                },
                _statusRight
            }
        }, padding: 14, radius: 12);
        if (statusStrip.Content is Grid statusGrid)
        {
            statusGrid.SetColumn(statusGrid.Children[1], 1);
            ((View)statusGrid.Children[1]).VerticalOptions = LayoutOptions.Center;
        }

        var pinBlock = new VerticalStackLayout
        {
            Spacing = 6,
            Children =
            {
                _pin,
                _pinHint,
                _pinAttempts,
                new BoxView { HeightRequest = 1 }.WithBorder(),
                SecondaryAction("Copiar enlace", CopyPairingLinkAsync)
            }
        };

        var qrBox = new Border
        {
            WidthRequest = 198,
            HeightRequest = 198,
            Padding = 4,
            BackgroundColor = Colors.White,
            Stroke = Colors.Transparent,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            Content = new Grid
            {
                WidthRequest = 190,
                HeightRequest = 190,
                Children = { _qr, _qrMissing }
            }
        };
        var qrBlock = new VerticalStackLayout
        {
            Spacing = 8,
            HorizontalOptions = LayoutOptions.End,
            Children =
            {
                qrBox
            }
        };

        var pairGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            },
            ColumnSpacing = 22
        };
        pairGrid.Add(pinBlock, 0, 0);
        pairGrid.Add(qrBlock, 1, 0);

        var pairingCard = Card(new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                Eyebrow("EMPAREJAMIENTO"),
                Text("Un PIN, una vez.", 20, bold: true),
                pairGrid
            }
        }, padding: 16);

        var devicesCard = Card(new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                Eyebrow("DISPOSITIVOS"),
                _devicesTitle,
                _devicesList
            }
        }, padding: 16);

        var sessionCard = Card(new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                Eyebrow("SESIÓN"),
                _sessionName,
                _sessionDetail,
                new Grid
                {
                    ColumnDefinitions =
                    {
                        new ColumnDefinition(GridLength.Star),
                        new ColumnDefinition(GridLength.Star),
                        new ColumnDefinition(GridLength.Star)
                    },
                    ColumnSpacing = 8,
                    Children =
                    {
                        Metric("RTT", _sessionRtt, 0),
                        Metric("P95", _sessionP95, 1),
                        Metric("PÉRDIDA", _sessionLoss, 2)
                    }
                }
            }
        }, padding: 16);

        var firewallCard = Card(new VerticalStackLayout
        {
            Spacing = 6,
            Children =
            {
                new HorizontalStackLayout
                {
                    Spacing = 8,
                    Children = { _firewallDot, _firewallTitle }
                },
                _firewallSummary,
                new HorizontalStackLayout
                {
                    Spacing = 14,
                    Children =
                    {
                        LinkButton("Copiar comando", CopyFirewallCommandsAsync),
                        LinkButton("Ver información", () =>
                        {
                            ShowView("information");
                            return Task.CompletedTask;
                        })
                    }
                }
            }
        }, padding: 16);

        var addressCard = Card(new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                Eyebrow("ESTE PC"),
                Text("Todas las IPv4", 18, bold: true),
                _addressesList
            }
        }, padding: 16);

        var columns = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(new GridLength(1.65, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(1, GridUnitType.Star))
            },
            ColumnSpacing = 16
        };
        columns.Add(new VerticalStackLayout
        {
            Spacing = 16,
            Children = { pairingCard, devicesCard }
        }, 0, 0);
        columns.Add(new VerticalStackLayout
        {
            Spacing = 12,
            Children = { sessionCard, firewallCard, addressCard }
        }, 1, 0);

        return new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(32, 24, 32, 36),
                Spacing = 14,
                MaximumWidthRequest = 1080,
                HorizontalOptions = LayoutOptions.Fill,
                Children = { header, statusStrip, columns }
            }
        };
    }

    private ScrollView BuildDiagnosticsView()
    {
        var header = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            },
            ColumnSpacing = 16
        };
        header.Add(new VerticalStackLayout
        {
            Spacing = 4,
            Children =
            {
                Eyebrow("DIAGNÓSTICO"),
                Text("La red, sin cajas negras.", 30, bold: true)
            }
        }, 0, 0);
        header.Add(SecondaryAction("Copiar informe", CopyReportAsync), 1, 0);

        var linkCard = Card(new VerticalStackLayout
        {
            Spacing = 10,
            Children =
            {
                Eyebrow("ENLACE ACTUAL"),
                new HorizontalStackLayout
                {
                    Spacing = 8,
                    Children =
                    {
                        _linkState,
                        new BoxView
                        {
                            WidthRequest = 7,
                            HeightRequest = 7,
                            CornerRadius = 3.5,
                            Color = Signal,
                            VerticalOptions = LayoutOptions.Center
                        }
                    }
                },
                new HorizontalStackLayout
                {
                    Spacing = 6,
                    Children =
                    {
                        _rttBig,
                        new Label
                        {
                            Text = "ms",
                            FontSize = 12,
                            VerticalOptions = LayoutOptions.End,
                            Margin = new Thickness(0, 0, 0, 8)
                        }.WithThemeColor(MutedLight, MutedDark)
                    }
                },
                new Grid
                {
                    ColumnDefinitions =
                    {
                        new ColumnDefinition(GridLength.Star),
                        new ColumnDefinition(GridLength.Star),
                        new ColumnDefinition(GridLength.Star),
                        new ColumnDefinition(GridLength.Star)
                    },
                    ColumnSpacing = 8,
                    Children =
                    {
                        Metric("P95", _p95, 0),
                        Metric("PÉRDIDA", _loss, 1),
                        Metric("PING", _pings, 2),
                        Metric("SESIÓN", _sessionAge, 3)
                    }
                },
                new BoxView { HeightRequest = 1 }.WithBorder(),
                _adapterSummary
            }
        });

        var adaptersCard = Card(new VerticalStackLayout
        {
            Spacing = 10,
            Children =
            {
                Eyebrow("ADAPTADORES"),
                Text("Interfaz / IPv4 / Perfil", 18, bold: true),
                _adaptersList
            }
        }, padding: 18);

        var errorCard = Card(new VerticalStackLayout
        {
            Spacing = 10,
            Children =
            {
                Eyebrow("ÚLTIMO ERROR"),
                _errorBig,
                new BoxView { HeightRequest = 1 }.WithBorder(),
                LinkButton("Abrir registro", OpenLog)
            }
        });

        var helpCard = Card(new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                Eyebrow("AYUDA"),
                Text("Revisa la red, el firewall y los avisos.", 12, muted: true),
                LinkButton("Abrir información", () =>
                {
                    ShowView("information");
                    return Task.CompletedTask;
                })
            }
        });

        var columns = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(new GridLength(1.7, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(1, GridUnitType.Star))
            },
            ColumnSpacing = 16,
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto)
            }
        };
        columns.Add(new VerticalStackLayout { Spacing = 16, Children = { linkCard, adaptersCard } }, 0, 0);
        columns.Add(new VerticalStackLayout { Spacing = 16, Children = { errorCard, helpCard } }, 1, 0);

        return new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(32, 28, 32, 36),
                Spacing = 16,
                MaximumWidthRequest = 1080,
                HorizontalOptions = LayoutOptions.Fill,
                Children = { header, columns }
            }
        };
    }

    private ScrollView BuildPreferencesView()
    {
        var header = new VerticalStackLayout
        {
            Spacing = 4,
            Children =
            {
                Eyebrow("PREFERENCIAS"),
                Text("Que se adapte a tu escritorio.", 30, bold: true)
            }
        };

        _segUnicode = SegmentButton("Unicode", () =>
        {
            _keyboardMode = "normal";
            UpdateKeyboardSegments();
            return Task.CompletedTask;
        });
        _segCompatible = SegmentButton("Compatible", () =>
        {
            _keyboardMode = "compatible";
            UpdateKeyboardSegments();
            return Task.CompletedTask;
        });
        var segments = new Border
        {
            Padding = 3,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            Content = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Star)
                },
                ColumnSpacing = 4,
                Children = { _segUnicode, _segCompatible }
            }
        };
        segments.SetAppThemeColor(VisualElement.BackgroundColorProperty, Color.FromArgb("#E8E3D8"), Color.FromArgb("#101A1E"));
        segments.SetAppThemeColor(Border.StrokeProperty, BorderLight, BorderDark);
        ((Grid)segments.Content).SetColumn(_segCompatible, 1);

        var settingsCard = Card(new VerticalStackLayout
        {
            Spacing = 14,
            Children =
            {
                Eyebrow("ENTRADA Y TECLADO"),
                Text("Cómo responde la PC", 20, bold: true),
                Field("Nombre visible", _name),
                new VerticalStackLayout
                {
                    Spacing = 2,
                    Children =
                    {
                        Row(Text("Sensibilidad del puntero", 13, muted: true), _sensitivityValue),
                        _sensitivity
                    }
                },
                SwitchRow("Scroll natural", _naturalScroll),
                Field("Modo de teclado", segments),
                SwitchRow("Iniciar con Windows", _startWithWindows),
                SaveChangesButton(),
                _saveStatus
            }
        });

        var trayPreview = new Border
        {
            Padding = new Thickness(4, 2),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            Content = new VerticalStackLayout
            {
                Spacing = 0,
                Children =
                {
                    TrayRow("Abrir ajustes"),
                    new BoxView { HeightRequest = 1 }.WithBorder(),
                    TrayRow("Copiar dirección"),
                    new BoxView { HeightRequest = 1 }.WithBorder(),
                    TrayRow("Reiniciar conexiones"),
                    new BoxView { HeightRequest = 1 }.WithBorder(),
                    TrayRow("Salir", danger: true)
                }
            }
        };
        trayPreview.SetAppThemeColor(VisualElement.BackgroundColorProperty, Color.FromArgb("#FBFAF6"), Color.FromArgb("#101A1E"));
        trayPreview.SetAppThemeColor(Border.StrokeProperty, BorderLight, BorderDark);

        var trayCopy = SecondaryAction("Copiar dirección", CopyAddressAsync);
        trayCopy.HorizontalOptions = LayoutOptions.Fill;

        var trayCard = Card(new VerticalStackLayout
        {
            Spacing = 12,
            Children =
            {
                Eyebrow("BANDEJA Y ARRANQUE"),
                trayPreview,
                trayCopy,
                LinkButton("Ver guía de primer arranque", () =>
                {
                    _wizardDismissed = false;
                    _wizardOverlay.IsVisible = true;
                    return Task.CompletedTask;
                })
            }
        });

        var columns = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(new GridLength(1.85, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(1, GridUnitType.Star))
            },
            ColumnSpacing = 16
        };
        columns.Add(settingsCard, 0, 0);
        columns.Add(trayCard, 1, 0);

        return new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(32, 28, 32, 36),
                Spacing = 16,
                MaximumWidthRequest = 1080,
                HorizontalOptions = LayoutOptions.Fill,
                Children = { header, columns }
            }
        };
    }

    private ScrollView BuildInformationView()
    {
        var header = new VerticalStackLayout
        {
            Spacing = 4,
            Children =
            {
                Eyebrow("INFORMACIÓN"),
                Text("Cómo funciona LanPad.", 30, bold: true)
            }
        };

        var connectionCard = Card(new VerticalStackLayout
        {
            Spacing = 10,
            Children =
            {
                Eyebrow("CONEXIÓN"),
                Text("La PC y el celular en la misma red.", 18, bold: true),
                Text("LanPad se anuncia por broadcast y multicast. Si el router los bloquea, escribe la IP y el puerto 47820 a mano o escanea el QR.", 12),
                Text("El firewall de Windows debe permitir TCP 47820 y UDP 47821. Con el perfil de red en Público, el celular no podrá entrar.", 12),
                Text("Una VPN o dos adaptadores pueden cambiar la ruta. Usa la IP del adaptador que está en la misma red que el celular.", 12, muted: true)
            }
        });

        var controlCard = Card(new VerticalStackLayout
        {
            Spacing = 10,
            Children =
            {
                Eyebrow("CONTROL"),
                Text("Todo lo que envía el celular.", 18, bold: true),
                Text("El touchpad y el teclado llegan a la PC en tiempo real. Las teclas multimedia actúan sobre la app que esté en primer plano.", 12),
                Text("El portapapeles se envía por partes y se queda en la PC.", 12),
                Text("Los comandos de energía pueden fallar si Windows no concede el privilegio; LanPad nunca pide elevación.", 12, muted: true),
                Text("El celular puede encender la PC con Wake-on-LAN. La placa y el driver de la tarjeta tienen que tenerlo activado.", 12, muted: true)
            }
        });

        var trayCard = Card(new VerticalStackLayout
        {
            Spacing = 10,
            Children =
            {
                Eyebrow("ENERGÍA Y BANDEJA"),
                Text("El receptor sigue en la bandeja.", 18, bold: true),
                Text("Al cerrar la ventana, sigue en la bandeja. Desde ahí puedes abrir los ajustes, copiar la dirección o reiniciar las conexiones.", 12),
                Text("El arranque automático se guarda en HKCU y no necesita permisos de administrador.", 12, muted: true)
            }
        });

        var privacyCard = Card(new VerticalStackLayout
        {
            Spacing = 10,
            Children =
            {
                Eyebrow("PRIVACIDAD"),
                Text("Nada sale de tu red.", 18, bold: true),
                Text("Sin cuentas, sin nube y sin telemetría. Los secretos de emparejamiento se cifran con DPAPI y se guardan en la carpeta de datos de la app:", 12),
                _privacyPath,
                SecondaryAction("Abrir carpeta", OpenFolder)
            }
        });

        var helpCard = Card(new VerticalStackLayout
        {
            Spacing = 6,
            Children =
            {
                Eyebrow("SI NO CONECTA"),
                Text("Revisa que la PC y el celular estén en la misma red.", 12),
                Text("Permite TCP 47820 y UDP 47821 en el firewall.", 12),
                Text("Cambia el perfil de red a Privado si está en Público.", 12),
                Text("Si usas VPN o tienes dos adaptadores, prueba con la otra IP.", 12, muted: true)
            }
        }, padding: 18);

        var columns = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(new GridLength(1, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(1, GridUnitType.Star))
            },
            ColumnSpacing = 16
        };
        columns.Add(new VerticalStackLayout { Spacing = 16, Children = { connectionCard, controlCard } }, 0, 0);
        columns.Add(new VerticalStackLayout { Spacing = 16, Children = { trayCard, privacyCard } }, 1, 0);

        return new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(32, 28, 32, 36),
                Spacing = 16,
                MaximumWidthRequest = 1080,
                HorizontalOptions = LayoutOptions.Fill,
                Children = { header, columns, helpCard }
            }
        };
    }

    private Border BuildPairingOverlay()
    {
        _pairName = new Label { FontSize = 15, FontAttributes = FontAttributes.Bold, TextColor = InkDark };
        _pairPin = new Label
        {
            FontSize = 34,
            FontAttributes = FontAttributes.Bold,
            TextColor = InkDark,
            CharacterSpacing = 3
        };
        _pairMeta = new Label { FontSize = 11, TextColor = Signal };
        _pairFoot = new Label { FontSize = 11, TextColor = MutedDark };

        var deviceCard = new Border
        {
            Padding = 12,
            BackgroundColor = Color.FromArgb("#0B1114"),
            Stroke = Color.FromArgb("#24363D"),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            Content = new HorizontalStackLayout
            {
                Spacing = 10,
                Children =
                {
                    new BoxView
                    {
                        Color = Signal,
                        WidthRequest = 7,
                        HeightRequest = 7,
                        CornerRadius = 3.5,
                        VerticalOptions = LayoutOptions.Center
                    },
                    new VerticalStackLayout
                    {
                        Spacing = 2,
                        Children = { _pairName }
                    }
                }
            }
        };

        var card = new Border
        {
            WidthRequest = 580,
            Padding = 26,
            BackgroundColor = Color.FromArgb("#101A1E"),
            Stroke = Color.FromArgb("#24363D"),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 18 },
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Content = new VerticalStackLayout
            {
                Spacing = 12,
                Children =
                {
                    new Label
                    {
                        Text = "SOLICITUD DE EMPAREJAMIENTO",
                        FontSize = 9,
                        CharacterSpacing = 1.2,
                        TextColor = MutedDark
                    },
                    new Label
                    {
                        Text = "Un celular quiere entrar.",
                        FontSize = 26,
                        FontAttributes = FontAttributes.Bold,
                        TextColor = InkDark
                    },
                    deviceCard,
                    new Label
                    {
                        Text = "Escribe este PIN en el celular.",
                        FontSize = 12,
                        TextColor = MutedDark
                    },
                    _pairPin,
                    _pairMeta,
                    _pairFoot,
                    new HorizontalStackLayout
                    {
                        Spacing = 10,
                        Children =
                        {
                            AllowButton(),
                            RejectButton()
                        }
                    }
                }
            }
        };

        return new Border
        {
            BackgroundColor = Color.FromArgb("#D90B1114"),
            StrokeThickness = 0,
            Content = new Grid { Children = { card } }
        };
    }

    private Button AllowButton()
    {
        var button = new Button
        {
            Text = "Permitir",
            BackgroundColor = Signal,
            TextColor = SignalInk,
            CornerRadius = 10,
            Padding = new Thickness(22, 10),
            FontAttributes = FontAttributes.Bold
        };
        button.Clicked += (_, _) => _pairOverlay.IsVisible = false;
        return button;
    }

    private Button RejectButton()
    {
        var button = new Button
        {
            Text = "Rechazar",
            BackgroundColor = Colors.Transparent,
            BorderColor = Color.FromArgb("#24363D"),
            BorderWidth = 1,
            TextColor = InkDark,
            CornerRadius = 10,
            Padding = new Thickness(18, 10)
        };
        button.Clicked += (_, _) =>
        {
            if (_pairChallenge is not null)
            {
                _host.Pairing.Cancel(_pairChallenge.DeviceId);
            }

            _pairOverlay.IsVisible = false;
        };
        return button;
    }

    private Border BuildFirstRunOverlay()
    {
        _wizardIps = new Label
        {
            Text = "Comprobando la red...",
            FontSize = 11,
            TextColor = Signal
        };
        _wizardProfile = new Label
        {
            Text = "Privado",
            FontSize = 11,
            TextColor = InkLight
        };
        _wizardCommands = new Label
        {
            Text = FirewallCommands(),
            FontFamily = "Cascadia Code",
            FontSize = 10,
            TextColor = Color.FromArgb("#E8EFEA"),
            LineBreakMode = LineBreakMode.CharacterWrap
        };

        var left = new Border
        {
            BackgroundColor = PageDark,
            Padding = 40,
            StrokeThickness = 0,
            Content = new Grid
            {
                RowDefinitions =
                {
                    new RowDefinition(GridLength.Auto),
                    new RowDefinition(GridLength.Star),
                    new RowDefinition(GridLength.Auto)
                },
                Children =
                {
                    new VerticalStackLayout
                    {
                        Spacing = 6,
                        Children =
                        {
                            new HorizontalStackLayout
                            {
                                Spacing = 8,
                                Children =
                                {
                                    new BoxView
                                    {
                                        Color = Signal,
                                        WidthRequest = 8,
                                        HeightRequest = 8,
                                        CornerRadius = 4,
                                        VerticalOptions = LayoutOptions.Center
                                    },
                                    new Label
                                    {
                                        Text = "LanPad",
                                        FontSize = 18,
                                        FontAttributes = FontAttributes.Bold,
                                        TextColor = InkDark
                                    }
                                }
                            },
                            new BoxView { HeightRequest = 30, Color = Colors.Transparent },
                            new Label
                            {
                                Text = "PRIMER ARRANQUE",
                                FontSize = 9,
                                CharacterSpacing = 1.2,
                                TextColor = MutedDark
                            },
                            new Label
                            {
                                Text = "Pon la PC en la red.",
                                FontSize = 34,
                                FontAttributes = FontAttributes.Bold,
                                TextColor = InkDark
                            },
                            new Label
                            {
                                Text = "Tres pasos y el celular entra.",
                                FontSize = 13,
                                TextColor = MutedDark
                            }
                        }
                    },
                    BuildNetworkDiagram(),
                    new VerticalStackLayout
                    {
                        Spacing = 4,
                        Children =
                        {
                            new Label { Text = "Windows 10/11 · x64", FontSize = 10, TextColor = MutedDark }
                        }
                    }
                }
            }
        };
        var leftGrid = (Grid)left.Content;
        leftGrid.SetRow(leftGrid.Children[1], 1);
        leftGrid.SetRow(leftGrid.Children[2], 2);

        var right = new ScrollView
        {
            BackgroundColor = PageLight,
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(40, 36, 40, 36),
                Spacing = 18,
                Children =
                {
                    new Label { Text = "CONFIGURACIÓN INICIAL", FontSize = 9, CharacterSpacing = 1.2, TextColor = MutedLight },
                    new Label { Text = "Tres pasos para empezar.", FontSize = 30, FontAttributes = FontAttributes.Bold, TextColor = InkLight },
                    new BoxView { HeightRequest = 1, Color = BorderLight },
                    WizardStep("01", "Elige la interfaz que llega al celular", _wizardAdapters, null),
                    new BoxView { HeightRequest = 1, Color = BorderLight },
                    WizardStep("02", "Permite la entrada una vez", new VerticalStackLayout
                    {
                        Spacing = 8,
                        Children =
                        {
                            new Label { Text = "Perfil del adaptador", FontSize = 11, TextColor = MutedLight },
                            new Border
                            {
                                Padding = new Thickness(10, 6),
                                BackgroundColor = Color.FromArgb("#E9E1CF"),
                                StrokeThickness = 0,
                                StrokeShape = new RoundRectangle { CornerRadius = 8 },
                                HorizontalOptions = LayoutOptions.Start,
                                Content = _wizardProfile
                            },
                            new Border
                            {
                                Padding = 10,
                                BackgroundColor = Color.FromArgb("#0B1114"),
                                StrokeShape = new RoundRectangle { CornerRadius = 8 },
                                Stroke = Color.FromArgb("#2C3638"),
                                StrokeThickness = 1,
                                Content = _wizardCommands
                            },
                            new HorizontalStackLayout
                            {
                                Spacing = 12,
                                Children =
                                {
                                    WizardOutlineButton("Copiar comandos", CopyFirewallCommandsAsync),
                                    new Label
                                    {
                                        Text = "Solo si el perfil es Público.",
                                        FontSize = 10,
                                        TextColor = MutedLight,
                                        VerticalOptions = LayoutOptions.Center
                                    }
                                }
                            }
                        }
                    }, null),
                    new BoxView { HeightRequest = 1, Color = BorderLight },
                    WizardStep("03", "Empareja el celular con un PIN", new VerticalStackLayout
                    {
                        Spacing = 10,
                        Children =
                        {
                            new Label
                            {
                                Text = "La PC mostrará seis dígitos. El celular los pide una vez.",
                                FontSize = 12,
                                TextColor = MutedLight
                            },
                            new HorizontalStackLayout
                            {
                                Spacing = 10,
                                Children =
                                {
                                    WizardOpenButton(),
                                    WizardOutlineButton("Lo haré luego", () =>
                                    {
                                        _wizardDismissed = true;
                                        _wizardOverlay.IsVisible = false;
                                        return Task.CompletedTask;
                                    })
                                }
                            }
                        }
                    }, null)
                }
            }
        };

        var overlay = new Border
        {
            StrokeThickness = 0,
            Content = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(new GridLength(0.37, GridUnitType.Star)),
                    new ColumnDefinition(new GridLength(0.63, GridUnitType.Star))
                },
                Children = { left, right }
            }
        };
        ((Grid)overlay.Content).SetColumn(right, 1);
        return overlay;
    }

    private Button WizardOpenButton()
    {
        var button = new Button
        {
            Text = "Abrir emparejamiento",
            BackgroundColor = InkLight,
            TextColor = Color.FromArgb("#F5F1E8"),
            CornerRadius = 10,
            Padding = new Thickness(18, 10)
        };
        button.Clicked += (_, _) =>
        {
            _wizardDismissed = true;
            _wizardOverlay.IsVisible = false;
            ShowView("connection");
        };
        return button;
    }

    private Button WizardOutlineButton(string text, Func<Task> action)
    {
        var button = new Button
        {
            Text = text,
            BackgroundColor = Colors.Transparent,
            BorderColor = BorderLight,
            BorderWidth = 1,
            TextColor = InkLight,
            CornerRadius = 10,
            Padding = new Thickness(14, 8),
            FontSize = 11,
            HorizontalOptions = LayoutOptions.Start
        };
        button.Clicked += async (_, _) =>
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
        return button;
    }

    private string FirewallCommands()
    {
        var profile = _host.PublicFirewalls.FirstOrDefault();
        var index = profile?.InterfaceIndex ?? 15;
        return $"Set-NetConnectionProfile -InterfaceIndex {index} -NetworkCategory Private\r\n" +
               "netsh advfirewall firewall add rule name=\"LanPad TCP\" dir=in action=allow protocol=TCP localport=47820\r\n" +
               "netsh advfirewall firewall add rule name=\"LanPad UDP\" dir=in action=allow protocol=UDP localport=47821";
    }

    private static Grid NetworkHeader()
    {
        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star)
            }
        };
        grid.Add(new Label { Text = "PC", FontSize = 10, TextColor = MutedDark }, 0, 0);
        grid.Add(new Label
        {
            Text = "Celular",
            FontSize = 10,
            TextColor = MutedDark,
            HorizontalTextAlignment = TextAlignment.End
        }, 1, 0);
        return grid;
    }

    private View BuildNetworkDiagram()
    {
        var leftDot = new BoxView
        {
            Color = Signal,
            WidthRequest = 8,
            HeightRequest = 8,
            CornerRadius = 4,
            VerticalOptions = LayoutOptions.Center
        };
        var line = new BoxView
        {
            Color = Color.FromArgb("#2E4A3D"),
            HeightRequest = 1,
            VerticalOptions = LayoutOptions.Center,
            Margin = new Thickness(8, 0)
        };
        var rightDot = new BoxView
        {
            Color = Signal,
            WidthRequest = 8,
            HeightRequest = 8,
            CornerRadius = 4,
            VerticalOptions = LayoutOptions.Center
        };
        var networkRow = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            }
        };
        networkRow.Add(leftDot, 0, 0);
        networkRow.Add(line, 1, 0);
        networkRow.Add(rightDot, 2, 0);

        return new Border
        {
            Margin = new Thickness(0, 28, 0, 28),
            Padding = 20,
            HeightRequest = 230,
            VerticalOptions = LayoutOptions.Start,
            BackgroundColor = Color.FromArgb("#101A1E"),
            Stroke = Color.FromArgb("#24363D"),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            Content = new VerticalStackLayout
            {
                Spacing = 12,
                VerticalOptions = LayoutOptions.Center,
                Children =
                {
                    NetworkHeader(),
                    networkRow,
                    new Label { Text = "MISMA RED", FontSize = 9, CharacterSpacing = 1.2, TextColor = MutedDark },
                    _wizardIps
                }
            }
        };
    }

    private static View WizardStep(string number, string title, View? body, string? note)
    {
        var content = new VerticalStackLayout
        {
            Spacing = 10,
            Children =
            {
                new HorizontalStackLayout
                {
                    Spacing = 10,
                    Children =
                    {
                        new Label { Text = number, FontSize = 10, TextColor = Accent },
                        new Label
                        {
                            Text = title,
                            FontSize = 17,
                            FontAttributes = FontAttributes.Bold,
                            TextColor = InkLight
                        }
                    }
                }
            }
        };
        if (body is not null)
        {
            content.Add(body);
        }

        if (!string.IsNullOrEmpty(note))
        {
            content.Add(new Label { Text = note, FontSize = 10, TextColor = MutedLight });
        }

        return content;
    }

    private void ShowView(string key)
    {
        _currentView = key;
        _contentHost.Content = key switch
        {
            "diagnostics" => _diagnosticsView,
            "preferences" => _preferencesView,
            "information" => _informationView,
            _ => _connectionView
        };

        foreach (var (name, border, bar, number, label) in _navItems)
        {
            var active = name == key;
            border.BackgroundColor = active ? SideActive : Colors.Transparent;
            bar.Opacity = active ? 1 : 0;
            number.TextColor = active ? Signal : SideMuted;
            label.TextColor = active ? SideText : SideMuted;
        }
    }

    private async Task RefreshAsync()
    {
        if (_refreshing || !IsVisible)
        {
            return;
        }

        _refreshing = true;
        try
        {
            var settings = _host.Settings;
            if (!_name.IsFocused)
            {
                _name.Text = settings.DeviceName;
            }

            _sensitivity.Value = settings.Sensitivity;
            _naturalScroll.IsToggled = settings.NaturalScroll;
            _startWithWindows.IsToggled = StartupRegistration.IsEnabled();
            _keyboardMode = settings.KeyboardMode == "compatible" ? "compatible" : "normal";
            UpdateKeyboardSegments();

            _pcName.Text = settings.DeviceName;
            UpdateTitle();

            var server = _host.ServerStatus;
            _status.Text = _host.IsRunning ? "Escuchando en 0.0.0.0:47820" : "Detenido";
            _status.SetAppThemeColor(Label.TextColorProperty,
                _host.IsRunning ? InkLight : Warning,
                _host.IsRunning ? InkDark : WarningDark);
            _statusDot.Color = _host.IsRunning ? Signal : Warning;
            var rtt = server.Latency.CurrentMs;
            _statusRight.Text = server.ActiveDeviceName is not null
                ? rtt is { } activeRtt ? $"CONECTADO · {activeRtt:0.0} ms" : "CONECTADO · — ms"
                : "SIN SESIÓN · 0 ms";

            _sessionName.Text = server.ActiveDeviceName ?? "Nadie conectado";
            _sessionDetail.IsVisible = server.ActiveDeviceName is not null;
            _sessionDetail.Text = server.ActiveDeviceName is not null
                ? $"Conectado desde {server.ClientAddress ?? "la red local"}"
                : string.Empty;
            _sessionRtt.Text = rtt is { } current ? $"{current:0.0} ms" : "—";
            _sessionP95.Text = server.ActiveDeviceName is not null ? $"{server.Latency.P95Ms:0.0} ms" : "—";
            _sessionLoss.Text = server.ActiveDeviceName is not null ? server.Latency.LossPercent : "0.0 %";

            var display = _host.GetPairingDisplay();
            _pin.Text = FormatPin(display.Pin);
            _pinHint.Text = $"Caduca en {Math.Max(0, display.ExpiresInSeconds / 60)}:{Math.Max(0, display.ExpiresInSeconds % 60):00}";
            _pinAttempts.Text = $"{Math.Min(display.AttemptsLeft, PairingManager.MaxAttempts)} intentos";

            var uri = _host.BuildPairingUri();
            _qr.IsVisible = uri is not null;
            _qrMissing.IsVisible = uri is null;
            if (uri is not null && uri != _lastQrValue)
            {
                _lastQrValue = uri;
                _qr.Value = uri;
            }

            var error = _host.LastError ?? server.LastError ?? _host.FirewallError ?? _host.DiscoveryError;
            _errorBig.Text = error is null ? "Ninguno." : "Hay un aviso.";
            _errorBig.SetAppThemeColor(Label.TextColorProperty,
                error is null ? InkLight : Warning,
                error is null ? InkDark : WarningDark);

            _linkState.Text = !_host.IsRunning ? "Detenido" : server.ActiveDeviceName is not null ? "Estable" : "Esperando";
            _linkState.SetAppThemeColor(Label.TextColorProperty,
                !_host.IsRunning ? Warning : Accent,
                !_host.IsRunning ? WarningDark : AccentDark);
            _rttBig.Text = rtt is { } big ? $"{big:0.0}" : "—";
            _p95.Text = _host.IsRunning ? $"{server.Latency.P95Ms:0.0} ms" : "—";
            _loss.Text = _host.IsRunning ? server.Latency.LossPercent : "—";
            _pings.Text = _host.IsRunning
                ? $"{server.Latency.PongsReceived} / {server.Latency.PingsSent}"
                : "—";
            _sessionAge.Text = server.ConnectedSince is { } since
                ? $"{DateTimeOffset.UtcNow - since:hh\\:mm\\:ss}"
                : "—";

            var primary = _host.PrimaryAddress;
            _adapterSummary.Text = primary is null
                ? "Sin red local."
                : $"{primary.InterfaceName} · {primary.Address} · {server.Latency.P50Ms:0.0} ms de mediana";
            _wizardIps.Text = primary is null ? "Sin IPv4 local" : $"{primary.Address} · celular en la misma subred";

            _privacyPath.Text = "%LOCALAPPDATA%\\LanPad";

            if (_pairOverlay.IsVisible && _pairChallenge is not null)
            {
                var remaining = Math.Max(0, _pairChallenge.ExpiresInSeconds - (int)(DateTimeOffset.UtcNow - _pairStart).TotalSeconds);
                _pairMeta.Text = $"Caduca en {remaining / 60}:{remaining % 60:00}";
            }

            if (_listsDirty)
            {
                await RebuildAddressesAsync();
                await RebuildFirewallsAsync();
                await RebuildDevicesAsync();
                RebuildAdapters();
                RebuildWizardAdapters();
                _listsDirty = false;
            }

            if (_host.IsFirstRun && !_wizardDismissed && !_wizardOverlay.IsVisible)
            {
                _wizardOverlay.IsVisible = true;
            }
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void UpdateTitle()
    {
        var dark = IsDark;
        var name = _host.Settings.DeviceName;
        if (name == _lastTitleName && dark == _lastTitleDark)
        {
            return;
        }

        _lastTitleName = name;
        _lastTitleDark = dark;
        var formatted = new FormattedString();
        formatted.Spans.Add(new Span
        {
            Text = name,
            FontAttributes = FontAttributes.Bold,
            TextColor = dark ? InkDark : InkLight
        });
        formatted.Spans.Add(new Span
        {
            Text = " está listo para recibir.",
            FontAttributes = FontAttributes.Bold,
            TextColor = dark ? AccentDark : Accent
        });
        _title.FormattedText = formatted;
    }

    private void UpdateKeyboardSegments()
    {
        if (_segUnicode is null || _segCompatible is null)
        {
            return;
        }

        StyleSegment(_segUnicode, _keyboardMode == "normal");
        StyleSegment(_segCompatible, _keyboardMode == "compatible");
    }

    private static void StyleSegment(Button button, bool active)
    {
        button.SetAppThemeColor(Button.BackgroundColorProperty,
            active ? Colors.White : Colors.Transparent,
            active ? Signal : Colors.Transparent);
        button.SetAppThemeColor(Button.TextColorProperty,
            active ? InkLight : MutedLight,
            active ? SignalInk : InkDark);
    }

    private Button SaveChangesButton()
    {
        var button = PrimaryButton("Guardar cambios", SaveAsync);
        button.HorizontalOptions = LayoutOptions.Fill;
        return button;
    }

    private Task RebuildAddressesAsync()
    {
        _addressesList.Clear();
        if (_host.Addresses.Count == 0)
        {
            _addressesList.Add(Text("No hay ninguna IPv4 local utilizable. Revisa los adaptadores de la PC.", 12, muted: true));
            return Task.CompletedTask;
        }

        for (var i = 0; i < _host.Addresses.Count; i++)
        {
            var address = _host.Addresses[i];
            var row = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto)
                },
                ColumnSpacing = 8,
                Padding = new Thickness(0, 8)
            };
            row.Add(Text(address.InterfaceName, 11, muted: true), 0, 0);
            var endpoint = Text(address.Endpoint(47820), 12);
            endpoint.HorizontalTextAlignment = TextAlignment.End;
            if (address.IsVirtual)
            {
                endpoint.Opacity = 0.6;
            }

            row.Add(endpoint, 1, 0);
            _addressesList.Add(row);
            if (i < _host.Addresses.Count - 1)
            {
                _addressesList.Add(new BoxView { HeightRequest = 1 }.WithBorder());
            }
        }

        return Task.CompletedTask;
    }

    private Task RebuildFirewallsAsync()
    {
        var publicProfiles = _host.PublicFirewalls;
        if (_host.Firewalls.Count == 0)
        {
            _firewallTitle.Text = "Firewall sin datos";
            _firewallTitle.SetAppThemeColor(Label.TextColorProperty, MutedLight, MutedDark);
            _firewallDot.Color = MutedLight;
            _firewallSummary.Text = _host.FirewallError ?? "No se pudo leer el perfil.";
            return Task.CompletedTask;
        }

        if (publicProfiles.Count == 0)
        {
            _firewallTitle.Text = "Firewall correcto";
            _firewallTitle.SetAppThemeColor(Label.TextColorProperty, InkLight, InkDark);
            _firewallDot.Color = Signal;
            _firewallSummary.Text = "El puerto 47820 está permitido.";
            return Task.CompletedTask;
        }

        _firewallTitle.Text = "Firewall en Público";
        _firewallTitle.SetAppThemeColor(Label.TextColorProperty, Warning, WarningDark);
        _firewallDot.Color = Warning;
        _firewallSummary.Text = publicProfiles.Count == 1
            ? "El celular no podrá entrar hasta cambiar el perfil."
            : $"El celular no podrá entrar en {publicProfiles.Count} interfaces.";
        return Task.CompletedTask;
    }

    private async Task RebuildDevicesAsync()
    {
        _devicesList.Clear();
        IReadOnlyList<Protocol.Server.PairedDevice> devices;
        try
        {
            devices = await _host.GetDevicesAsync();
        }
        catch (Exception ex)
        {
            _devicesTitle.Text = "Equipos emparejados";
            _devicesList.Add(Text($"No se pudo leer la lista: {ex.Message}", 12, muted: true));
            return;
        }

        _devicesTitle.Text = devices.Count switch
        {
            0 => "Ningún equipo emparejado",
            1 => "1 equipo emparejado",
            _ => $"{devices.Count} equipos emparejados"
        };

        if (devices.Count == 0)
        {
            _devicesList.Add(Text("Empareja el primero con el PIN de arriba.", 12, muted: true));
            return;
        }

        for (var i = 0; i < devices.Count; i++)
        {
            var device = devices[i];
            var row = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto)
                },
                ColumnSpacing = 10,
                Padding = new Thickness(0, 6)
            };
            var lastSeen = device.LastSeen.LocalDateTime;
            var day = lastSeen.Date == DateTime.Today
                ? "hoy"
                : lastSeen.ToString("dd MMM", new System.Globalization.CultureInfo("es-ES"));
            row.Add(new VerticalStackLayout
            {
                Spacing = 2,
                Children =
                {
                    Text(device.DeviceName, 13, bold: true),
                    Text($"{day} · {lastSeen:HH:mm}", 11, muted: true)
                }
            }, 0, 0);
            row.Add(LinkButton("Revocar", async () =>
            {
                var confirmed = await DisplayAlertAsync(
                    "Revocar dispositivo",
                    $"¿Quitar el acceso de {device.DeviceName}? Tendrá que emparejarse otra vez con PIN.",
                    "Revocar",
                    "Cancelar");
                if (!confirmed)
                {
                    return;
                }

                await _host.RevokeAsync(device.DeviceId);
                _listsDirty = true;
                await RefreshAsync();
            }), 1, 0);
            _devicesList.Add(row);
            if (i < devices.Count - 1)
            {
                _devicesList.Add(new BoxView { HeightRequest = 1 }.WithBorder());
            }
        }
    }

    private void RebuildAdapters()
    {
        _adaptersList.Clear();
        var header = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(new GridLength(1.7, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(1.2, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(0.9, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(0.7, GridUnitType.Star))
            },
            ColumnSpacing = 6
        };
        header.Add(Text("INTERFAZ", 9, muted: true), 0, 0);
        header.Add(Text("IPV4", 9, muted: true), 1, 0);
        header.Add(Text("PERFIL", 9, muted: true), 2, 0);
        header.Add(Text("ESTADO", 9, muted: true), 3, 0);
        _adaptersList.Add(header);

        if (_host.Addresses.Count == 0)
        {
            _adaptersList.Add(Text("Sin adaptadores con IPv4.", 12, muted: true));
            return;
        }

        foreach (var address in _host.Addresses)
        {
            var profile = _host.Firewalls.FirstOrDefault(f =>
                string.Equals(f.InterfaceAlias, address.InterfaceName, StringComparison.OrdinalIgnoreCase));
            var row = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(new GridLength(1.7, GridUnitType.Star)),
                    new ColumnDefinition(new GridLength(1.2, GridUnitType.Star)),
                    new ColumnDefinition(new GridLength(0.9, GridUnitType.Star)),
                    new ColumnDefinition(new GridLength(0.7, GridUnitType.Star))
                },
                ColumnSpacing = 6,
                Padding = new Thickness(0, 7)
            };
            row.Add(Text(address.InterfaceName, 11), 0, 0);
            row.Add(Text(address.Address.ToString(), 11), 1, 0);
            row.Add(Text(profile?.Category ?? "—", 10, muted: profile is null), 2, 0);
            row.Add(Text(address.IsVirtual ? "Virtual" : address.IsUp ? "Activa" : "Oculta", 10,
                muted: !address.IsUp || address.IsVirtual), 3, 0);
            _adaptersList.Add(row);
            _adaptersList.Add(new BoxView { HeightRequest = 1 }.WithBorder());
        }
    }

    private void RebuildWizardAdapters()
    {
        _wizardAdapters.Clear();
        if (_wizardProfile is not null)
        {
            var publicProfile = _host.PublicFirewalls.FirstOrDefault();
            _wizardProfile.Text = publicProfile?.Category ?? "Privado";
            _wizardProfile.TextColor = publicProfile is null ? Accent : Warning;
        }

        if (_wizardCommands is not null)
        {
            _wizardCommands.Text = FirewallCommands();
        }

        if (_host.Addresses.Count == 0)
        {
            _wizardAdapters.Add(new Label { Text = "Sin IPv4 local. Conecta Ethernet o Wi-Fi.", FontSize = 12, TextColor = MutedLight });
            return;
        }

        foreach (var address in _host.Addresses.Where(a => !a.IsVirtual).Take(3))
        {
            var badge = new Label
            {
                Text = "PRIVADA",
                FontSize = 8,
                CharacterSpacing = 1,
                TextColor = Accent,
                VerticalOptions = LayoutOptions.Center
            };
            var row = new Border
            {
                Padding = new Thickness(14, 10),
                BackgroundColor = CardLight,
                Stroke = BorderLight,
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 10 },
                Content = new Grid
                {
                    ColumnDefinitions =
                    {
                        new ColumnDefinition(GridLength.Star),
                        new ColumnDefinition(GridLength.Auto)
                    },
                    Children =
                    {
                        new VerticalStackLayout
                        {
                            Spacing = 1,
                            Children =
                            {
                                new Label { Text = address.InterfaceName, FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = InkLight },
                                new Label { Text = $"{address.Address} · {address.PrefixLength} bits", FontSize = 10, TextColor = MutedLight }
                            }
                        },
                        badge
                    }
                }
            };
            ((Grid)row.Content).SetColumn(badge, 1);
            _wizardAdapters.Add(row);
        }
    }

    private async Task CopyReportAsync()
    {
        var server = _host.ServerStatus;
        var report = string.Join(Environment.NewLine,
            "LanPad — informe",
            $"Equipo: {_host.Settings.DeviceName}",
            $"Escuchando: {(_host.IsRunning ? "sí, 0.0.0.0:47820" : "no")}",
            $"Sesión: {server.ActiveDeviceName ?? "ninguna"} · {server.ClientAddress ?? "sin IP"}",
            $"RTT: {_rttBig.Text} ms · p95: {_p95.Text} · pérdida: {_loss.Text} · pings: {_pings.Text}",
            $"Sesión desde: {server.ConnectedSince?.ToLocalTime():g}",
            $"Direcciones: {string.Join(", ", _host.Addresses.Select(a => $"{a.InterfaceName}={a.Address}"))}",
            $"Firewall: {string.Join(", ", _host.Firewalls.Select(f => $"{f.InterfaceAlias}={f.Category}"))}",
            $"Último error: {_host.LastError ?? server.LastError ?? "ninguno"}");
        await Clipboard.Default.SetTextAsync(report);
        await ShowAsync("Informe copiado", "El diagnóstico está en el portapapeles.");
    }

    private async Task CopyAddressAsync()
    {
        if (_host.PrimaryAddress is null)
        {
            await ShowAsync("Sin red", "No hay ninguna IPv4 local utilizable.");
            return;
        }

        await Clipboard.Default.SetTextAsync(_host.PrimaryEndpoint);
        await ShowAsync("Copiada", _host.PrimaryEndpoint);
    }

    private async Task CopyPairingLinkAsync()
    {
        var uri = _host.BuildPairingUri() ?? _host.PrimaryEndpoint;
        await Clipboard.Default.SetTextAsync(uri);
        await ShowAsync("Enlace copiado", uri);
    }

    private async Task CopyFirewallCommandsAsync()
    {
        var publicProfile = _host.PublicFirewalls.FirstOrDefault();
        var command = publicProfile?.FixCommand
            ?? "Set-NetConnectionProfile -InterfaceIndex 15 -NetworkCategory Private";
        await Clipboard.Default.SetTextAsync(
            command + "\r\n" +
            "netsh advfirewall firewall add rule name=\"LanPad TCP\" dir=in action=allow protocol=TCP localport=47820\r\n" +
            "netsh advfirewall firewall add rule name=\"LanPad UDP\" dir=in action=allow protocol=UDP localport=47821");
        await ShowAsync("Copiado", "Los comandos están en el portapapeles.");
    }

    private Task OpenLog()
    {
        var log = System.IO.Path.Combine(LanPadPaths.Directory, "receiver.log");
        if (File.Exists(log))
        {
            Process.Start(new ProcessStartInfo { FileName = log, UseShellExecute = true });
        }
        else
        {
            return OpenFolder();
        }

        return Task.CompletedTask;
    }

    private Task OpenFolder()
    {
        LanPadPaths.Ensure();
        Process.Start(new ProcessStartInfo { FileName = LanPadPaths.Directory, UseShellExecute = true });
        return Task.CompletedTask;
    }

    private async Task SaveAsync()
    {
        try
        {
            var settings = _host.Settings;
            var name = string.IsNullOrWhiteSpace(_name.Text) ? settings.DeviceName : _name.Text.Trim();
            var updated = new ReceiverSettings
            {
                DeviceName = name,
                Sensitivity = _sensitivity.Value,
                NaturalScroll = _naturalScroll.IsToggled,
                StartWithWindows = _startWithWindows.IsToggled,
                KeyboardMode = _keyboardMode
            };
            await _host.SaveSettingsAsync(updated);
            _saveStatus.Text = "Cambios guardados.";
            _saveStatus.SetAppThemeColor(Label.TextColorProperty, Accent, AccentDark);
            _listsDirty = true;
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            _saveStatus.Text = $"No se pudo guardar: {ex.Message}";
            _saveStatus.SetAppThemeColor(Label.TextColorProperty, Warning, WarningDark);
        }
    }

    private void OnTick(object? sender, EventArgs e) => _ = RefreshAsync();

    private void OnHostChanged()
    {
        _listsDirty = true;
        _ = RefreshAsync();
    }

    private DateTimeOffset _pairStart;

    private void OnPairingRequested(PairingChallenge challenge)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            _pairChallenge = challenge;
            _pairStart = DateTimeOffset.UtcNow;
            _pairName.Text = challenge.DeviceName;
            _pairPin.Text = FormatPin(challenge.Pin);
            _pairMeta.Text = $"Caduca en {challenge.ExpiresInSeconds / 60}:{challenge.ExpiresInSeconds % 60:00}";
            _pairFoot.Text = $"{challenge.AttemptsLeft} intentos";
            _pairOverlay.IsVisible = true;
            _wizardOverlay.IsVisible = false;
            _ = RefreshAsync();
        });
    }

    private void OnPairingClosed()
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            _pairChallenge = null;
            _pairOverlay.IsVisible = false;
            _ = RefreshAsync();
        });
    }

    private Task ShowAsync(string title, string message) => DisplayAlertAsync(title, message, "Cerrar");

    private bool IsDark => Application.Current?.RequestedTheme == AppTheme.Dark
        || Application.Current?.PlatformAppTheme == AppTheme.Dark;

    private static string FormatPin(string pin)
        => pin.Length == 6 ? $"{pin[..3]} {pin[3..]}" : pin;

    private static void StyleSlider(Slider slider)
    {
        slider.SetAppThemeColor(Slider.MinimumTrackColorProperty, InkLight, Signal);
        slider.SetAppThemeColor(Slider.MaximumTrackColorProperty, BorderLight, BorderDark);
        slider.SetAppThemeColor(Slider.ThumbColorProperty, InkLight, Signal);
    }

    private static void StyleSwitch(Switch toggle)
    {
        toggle.SetAppThemeColor(Switch.OnColorProperty, InkLight, Signal);
        toggle.ThumbColor = Colors.White;
    }

    private static Label Text(string value, double size, bool muted = false, bool bold = false)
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

    private static Label Eyebrow(string value) => new Label
    {
        Text = value,
        FontSize = 9,
        CharacterSpacing = 1.2,
        FontAttributes = FontAttributes.Bold
    }.WithThemeColor(MutedLight, MutedDark);

    private static Label SideLabel(string value, double size, bool muted = false, bool bold = false) => new()
    {
        Text = value,
        FontSize = size,
        FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None,
        TextColor = muted ? SideMuted : SideText
    };

    private static Label SideEyebrow(string value) => new()
    {
        Text = value,
        FontSize = 9,
        CharacterSpacing = 1.2,
        TextColor = SideMuted
    };

    private static Border Card(View content, double padding = 20, double radius = 16)
    {
        var border = new Border
        {
            Padding = padding,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = radius },
            Content = content
        };
        border.SetAppThemeColor(VisualElement.BackgroundColorProperty, CardLight, CardDark);
        border.SetAppThemeColor(Border.StrokeProperty, BorderLight, BorderDark);
        return border;
    }

    private static View Field(string title, View control) => new VerticalStackLayout
    {
        Spacing = 5,
        Children = { Text(title, 12, muted: true), control }
    };

    private static View SwitchRow(string title, Switch toggle)
    {
        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            }
        };
        row.Add(Text(title, 13), 0, 0);
        toggle.HorizontalOptions = LayoutOptions.End;
        row.Add(toggle, 1, 0);
        return row;
    }

    private static View Row(View left, View right)
    {
        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            },
            ColumnSpacing = 8
        };
        grid.Add(left, 0, 0);
        grid.Add(right, 1, 0);
        return grid;
    }

    private static View Metric(string label, Label value, int column)
    {
        var stack = new VerticalStackLayout
        {
            Spacing = 1,
            Children = { Text(label, 8, muted: true), value }
        };
        Grid.SetColumn(stack, column);
        return stack;
    }

    private static View TrayRow(string label, bool danger = false)
    {
        var text = new Label
        {
            Text = label,
            FontSize = 12,
            Padding = new Thickness(12, 9)
        };
        text.SetAppThemeColor(Label.TextColorProperty,
            danger ? Danger : InkLight,
            danger ? DangerDark : InkDark);
        return text;
    }

    private static Button SegmentButton(string text, Func<Task> action)
    {
        var button = new Button
        {
            Text = text,
            FontSize = 11,
            BackgroundColor = Colors.Transparent,
            CornerRadius = 8,
            Padding = new Thickness(10, 6)
        };
        button.Clicked += async (_, _) => await action();
        return button;
    }

    private Button SecondaryAction(string text, Func<Task> action)
    {
        var button = new Button
        {
            Text = text,
            BackgroundColor = Colors.Transparent,
            BorderWidth = 1,
            CornerRadius = 10,
            Padding = new Thickness(14, 8),
            FontSize = 12,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Start
        };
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
                await DisplayAlertAsync("Error", ex.Message, "Cerrar");
            }
        };
        return button;
    }

    private Button PrimaryButton(string text, Func<Task> action)
    {
        var button = new Button
        {
            Text = text,
            CornerRadius = 10,
            Padding = new Thickness(18, 10),
            FontSize = 12,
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
                await DisplayAlertAsync("Error", ex.Message, "Cerrar");
            }
        };
        return button;
    }

    private Button LinkButton(string text, Func<Task> action)
    {
        var button = new Button
        {
            Text = text,
            BackgroundColor = Colors.Transparent,
            Padding = new Thickness(0),
            FontSize = 12,
            HeightRequest = 26,
            HorizontalOptions = LayoutOptions.Start
        };
        button.SetAppThemeColor(Button.TextColorProperty, Accent, AccentDark);
        button.Clicked += async (_, _) =>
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
        return button;
    }
}

internal static class ReceiverViewExtensions
{
    public static T WithThemeColor<T>(this T label, Color light, Color dark) where T : Label
    {
        label.SetAppThemeColor(Label.TextColorProperty, light, dark);
        return label;
    }

    public static BoxView WithBorder(this BoxView view)
    {
        view.SetAppThemeColor(BoxView.ColorProperty, Color.FromArgb("#E3DDD0"), Color.FromArgb("#24363D"));
        return view;
    }

    public static BoxView WithSideBorder(this BoxView view)
    {
        view.SetAppThemeColor(BoxView.ColorProperty, Color.FromArgb("#24363D"), Color.FromArgb("#24363D"));
        return view;
    }
}
