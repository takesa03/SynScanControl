// TrackingPanel.cs
// U2（docs/UI_REDESIGN.md §4.1）: ISS 追尾パネル。運用中に画面の右に出しておく WPF の Window（XAML は使わず、コードで組む）。
// 中身：異常のバナー、接続の状態、自動センタリングの ON/OFF とモード、ガイドとメインのプレビュー、手動の方向ボタン。
// 処理は VideoSession と AutoCenterSession が持つ。このクラスは表示と入力だけ。
// 追尾中にモーダルの MessageBox は出さない（異常や失敗はバナーで出す）。Esc で自動補正を OFF。
// 接続・校正・映像源の設定はセットアップ（FormSetup、「設定…」）で行う。
// U3: このパネルがアプリの本体。閉じると（確認の後）アプリを終了する（PanelClosed を受けた Program が後始末をする）。
// U4: 誤差と指令のグラフ（直近 60 秒）、「配置」（右 1/3）、「最前面」、位置の保存（PanelSettings、panel.txt）。
using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace SynScanControl
{
    public sealed class TrackingPanel : System.Windows.Window // SynScanControl.Window（ウィンドウ列挙）と区別する
    {
        // ---------------------------------------------------------------- 1 つだけ開く

        private static TrackingPanel instance;

        /// <summary>パネルが開いているか（開いていれば、異常はパネルのバナーで出す）。</summary>
        public static bool IsOpen { get { return instance != null; } }

        /// <summary>パネルが閉じた（アプリを終了する合図）。</summary>
        public static event Action PanelClosed;

        /// <summary>パネルの「最前面」が変わった（セットアップなどを合わせる）。</summary>
        public static event Action<bool> TopmostChanged;

        /// <summary>パネルが最前面か（開いていなければ false）。</summary>
        public static bool PanelTopmost { get { return instance != null && instance.Topmost; } }

        /// <summary>パネルを開く（開いていれば前に出す）。引数は下の行のボタンで開く画面（セットアップ、旧メイン画面）。</summary>
        public static void ShowPanel(Action openSetup, Action openOther)
        {
            if (instance == null)
            {
                instance = new TrackingPanel(openSetup, openOther);
                // WinForms のメッセージループの中で WPF のキー入力（Esc、Tab）を通す
                System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(instance);
                instance.Show();
            }
            else
            {
                if (instance.WindowState == WindowState.Minimized) instance.WindowState = WindowState.Normal;
                instance.Activate();
            }
        }

        /// <summary>確認を出さずに閉じる。</summary>
        public static void CloseIfOpen()
        {
            if (instance != null) { instance.closeConfirmed = true; instance.Close(); }
        }

        // ---------------------------------------------------------------- 配色（DarkTheme と同じ値）

        private static SolidColorBrush Rgb(byte r, byte g, byte b)
        {
            var x = new SolidColorBrush(Color.FromRgb(r, g, b));
            x.Freeze();
            return x;
        }

        private static readonly SolidColorBrush BackBr = Rgb(30, 30, 30);
        private static readonly SolidColorBrush FieldBr = Rgb(45, 45, 48);
        private static readonly SolidColorBrush ButtonBr = Rgb(55, 55, 60);
        private static readonly SolidColorBrush BorderBr = Rgb(90, 90, 95);
        private static readonly SolidColorBrush ForeBr = Rgb(225, 225, 225);
        private static readonly SolidColorBrush DimBr = Rgb(160, 160, 160);
        private static readonly SolidColorBrush DisabledBr = Rgb(120, 120, 120);
        private static readonly SolidColorBrush OnBr = Rgb(30, 110, 55);
        private static readonly SolidColorBrush SelectBr = Rgb(0, 90, 160);
        private static readonly SolidColorBrush OkBr = Rgb(70, 200, 100);
        private static readonly SolidColorBrush CautionBr = Rgb(230, 190, 40);
        private static readonly SolidColorBrush BadBr = Rgb(235, 80, 70);
        private static readonly SolidColorBrush UnusedBr = Rgb(100, 100, 100);
        private static readonly SolidColorBrush FaultBackBr = Rgb(150, 30, 30);
        private static readonly SolidColorBrush WarnBackBr = Rgb(120, 90, 10);
        private static readonly SolidColorBrush AimBr = Rgb(50, 230, 50);    // ガイドの照準点
        private static readonly SolidColorBrush TargetBr = Rgb(0, 190, 255); // メインの目標

        private static Brush ModeBrush(AcMode m)
        {
            switch (m)
            {
                case AcMode.Acquire: return CautionBr;
                case AcMode.Fine: return OkBr;
                case AcMode.Hold: return Rgb(120, 170, 255);
                case AcMode.Manual: return Rgb(200, 140, 255);
                case AcMode.Calibrating: return Rgb(80, 210, 230);
                case AcMode.Fault: return BadBr;
                default: return DimBr;
            }
        }

        // ---------------------------------------------------------------- 部品

        private readonly Action openSetup, openOther;
        private bool closeConfirmed;
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };

        private Border banner;
        private TextBlock bannerText;
        private Ellipse dotOut, dotGuide, dotMain, dotSt;
        private UIElement itemSt;
        private TextBlock textOut, textGuide, textMain, textSt;
        private Button buttonAuto;
        private TextBlock textMode, textReason, textCmd;
        private PreviewView viewGuide, viewMain;
        private TextBlock infoGuide, infoMain;
        private Button buttonMainShow;
        private Grid videoGrid;
        private ColumnDefinition colGuide, colMain;
        private Border borderMain;
        private TextBlock mainHeadText;
        private Button[] dirButtons;
        private Button[] speedButtons;
        private TextBlock textCal, textNotice;
        private ErrorGraph graph;
        private CheckBox checkTopmost;

        private Feed feedGuide, feedMain;
        private bool mainShown = true;

        private static readonly double[] Speeds = { 0.01, 0.05, 0.2, 1.0 };
        private double manualRate = 0.05;

        private AcMode prevMode = AcMode.Off;
        private int tick;
        private double srcFpsGuide, srcFpsMain, shownFpsGuide, shownFpsMain;
        private readonly Stopwatch fpsClock = Stopwatch.StartNew();
        private double fpsLastSec;

        private TrackingPanel(Action openSetup, Action openOther)
        {
            this.openSetup = openSetup;
            this.openOther = openOther;

            Title = "ISS 追尾パネル  " + AppInfo.VersionText;
            Icon = AppInfo.WpfIcon;
            Background = BackBr;
            Foreground = ForeBr;
            FontFamily = new FontFamily("Yu Gothic UI");
            FontSize = 13;
            MinWidth = 600;
            MinHeight = 600;
            WindowStartupLocation = WindowStartupLocation.Manual;
            // U4: 前回の位置（panel.txt）。どのモニタにも入っていなければ既定（主モニタの右端）
            var saved = PanelSettings.Load();
            if (saved.HasBounds && OnAnyScreen(saved.Left, saved.Top, saved.Width, saved.Height))
            {
                Width = Math.Max(MinWidth, saved.Width);
                Height = Math.Max(MinHeight, saved.Height);
                Left = saved.Left;
                Top = saved.Top;
            }
            else
            {
                var work = SystemParameters.WorkArea;
                Width = Math.Min(640, work.Width);
                Height = Math.Min(1040, work.Height);
                Left = work.Right - Width;
                Top = work.Top;
            }
            Topmost = saved.Topmost;
            Resources.Add(typeof(Button), MakeButtonStyle());
            Resources.Add(typeof(TextBlock), MakeTextStyle());

            Content = BuildLayout();
            // プレビューの高さの上限：ほかの段（状態の帯〜下の行、グラフの最小 120 px）を除いた残り
            SizeChanged += (s, e) =>
            {
                double mh = Math.Max(120, ActualHeight - 620);
                viewGuide.MaxHeight = mh;
                viewMain.MaxHeight = mh;
            };

            SourceInitialized += (s, e) => DarkTheme.DarkTitleBar(new WindowInteropHelper(this).Handle);
            PreviewKeyDown += OnPreviewKeyDown;
            Deactivated += (s, e) => EndManual(); // 押したままほかのウィンドウへ移ったら止める
            Closing += OnClosing;
            Closed += OnClosed;

            feedGuide = new Feed(VideoRole.Guide, viewGuide, Dispatcher, 100); // 10 fps
            feedMain = new Feed(VideoRole.Main, viewMain, Dispatcher, 200);    // 5 fps
            foreach (var role in new[] { VideoRole.Guide, VideoRole.Main })
            {
                var vs = VideoSession.Get(role);
                vs.Opened += OnVideoOpened;
                vs.Closing += OnVideoClosing;
            }
            RestartFeeds();

            timer.Tick += (s, e) => UpdateStatus();
            timer.Start();
            UpdateStatus();
        }

        // ---------------------------------------------------------------- 画面の組み立て

        private static Style MakeTextStyle()
        {
            var st = new Style(typeof(TextBlock));
            st.Setters.Add(new Setter(TextBlock.ForegroundProperty, ForeBr));
            st.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center));
            return st;
        }

        /// <summary>暗い配色のボタン（既定のテンプレートはマウスを載せると明るくなるので作り直す）。</summary>
        private static Style MakeButtonStyle()
        {
            var st = new Style(typeof(Button));
            st.Setters.Add(new Setter(Control.BackgroundProperty, ButtonBr));
            st.Setters.Add(new Setter(Control.ForegroundProperty, ForeBr));
            st.Setters.Add(new Setter(Control.BorderBrushProperty, BorderBr));
            st.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 4, 10, 4)));
            st.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(2)));
            st.Setters.Add(new Setter(UIElement.FocusableProperty, false)); // Space / Enter で意図せず押さないように

            var border = new FrameworkElementFactory(typeof(Border), "bd");
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            cp.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
            border.AppendChild(cp);

            var tpl = new ControlTemplate(typeof(Button)) { VisualTree = border };
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BorderBrushProperty, Rgb(170, 170, 175), "bd"));
            var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(Border.BackgroundProperty, Rgb(85, 85, 95), "bd"));
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(Control.ForegroundProperty, DisabledBr));
            disabled.Setters.Add(new Setter(Border.BorderBrushProperty, Rgb(65, 65, 70), "bd"));
            tpl.Triggers.Add(hover);
            tpl.Triggers.Add(pressed);
            tpl.Triggers.Add(disabled);
            st.Setters.Add(new Setter(Control.TemplateProperty, tpl));
            return st;
        }

        private static TextBlock Text(string s, Brush fore = null, double size = 0)
        {
            var t = new TextBlock { Text = s, TextTrimming = TextTrimming.CharacterEllipsis };
            if (fore != null) t.Foreground = fore;
            if (size > 0) t.FontSize = size;
            return t;
        }

        private static Button MakeButton(string text, RoutedEventHandler click)
        {
            var b = new Button { Content = text };
            if (click != null) b.Click += click;
            return b;
        }

        private UIElement BuildLayout()
        {
            var root = new Grid { Margin = new Thickness(8) };
            for (int i = 0; i < 7; i++) root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            // プレビューの高さは幅と縦横比で決まる（Auto）。残りの高さはグラフに回す
            root.RowDefinitions[4].Height = new GridLength(1, GridUnitType.Star);

            // 0. 異常・失敗のバナー（普段は隠す）
            bannerText = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Brushes.White };
            var bannerClose = MakeButton("閉じる", (s, e) => HideBanner());
            DockPanel.SetDock(bannerClose, Dock.Right);
            var bannerDock = new DockPanel();
            bannerDock.Children.Add(bannerClose);
            bannerDock.Children.Add(bannerText);
            banner = new Border { Child = bannerDock, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 6), CornerRadius = new CornerRadius(3), Visibility = Visibility.Collapsed };
            Add(root, banner, 0);

            // 1. 接続の状態
            var strip = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            strip.Children.Add(StatusItem("出力", out dotOut, out textOut));
            strip.Children.Add(StatusItem("ガイド", out dotGuide, out textGuide));
            strip.Children.Add(StatusItem("メイン", out dotMain, out textMain));
            itemSt = StatusItem("SatelliteTracker", out dotSt, out textSt);
            itemSt.Visibility = Visibility.Collapsed; // 出力が SatelliteTracker ボタンのときだけ表示する
            strip.Children.Add(itemSt);
            Add(root, new Border { Child = strip, Background = FieldBr, Padding = new Thickness(6, 4, 6, 4), CornerRadius = new CornerRadius(3) }, 1);

            // 2. 自動センタリング
            buttonAuto = MakeButton("自動センタリング OFF", (s, e) => OnAutoClick());
            buttonAuto.Width = 230;
            buttonAuto.Height = 64;
            buttonAuto.FontSize = 18;
            buttonAuto.FontWeight = FontWeights.Bold;
            buttonAuto.ToolTip = "Esc で OFF";
            textMode = Text("停止", DimBr, 26);
            textMode.FontWeight = FontWeights.Bold;
            textReason = Text("", DimBr);
            textCmd = Text("", DimBr, 12);
            var modeStack = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            modeStack.Children.Add(textMode);
            modeStack.Children.Add(textReason);
            modeStack.Children.Add(textCmd);
            var autoRow = new DockPanel { Margin = new Thickness(0, 4, 0, 8) };
            DockPanel.SetDock(buttonAuto, Dock.Left);
            autoRow.Children.Add(buttonAuto);
            autoRow.Children.Add(modeStack);
            Add(root, autoRow, 2);

            // 3. ガイド（左）とメイン（右）のプレビューを同じ幅で横に並べる。枠の高さは幅 × PreviewView.BoxRatio
            videoGrid = new Grid();
            colGuide = new ColumnDefinition();
            colMain = new ColumnDefinition();
            videoGrid.ColumnDefinitions.Add(colGuide);
            videoGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) }); // すき間
            videoGrid.ColumnDefinitions.Add(colMain);
            for (int i = 0; i < 3; i++) videoGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            AddCell(videoGrid, Text("ガイド（照準 緑、検出 橙）", DimBr, 12), 0, 0);
            viewGuide = new PreviewView(VideoRole.Guide, AimBr);
            AddCell(videoGrid, new Border { Child = viewGuide, BorderBrush = BorderBr, BorderThickness = new Thickness(1) }, 1, 0);
            infoGuide = Text("", null, 12);
            infoGuide.TextWrapping = TextWrapping.Wrap;
            infoGuide.TextTrimming = TextTrimming.None;
            infoGuide.Margin = new Thickness(0, 2, 0, 6);
            AddCell(videoGrid, infoGuide, 2, 0);

            buttonMainShow = MakeButton("表示 ON", (s, e) => SetMainShown(!mainShown));
            buttonMainShow.Padding = new Thickness(8, 0, 8, 0);
            mainHeadText = Text("メイン（取り込み ROI、目標 青）", DimBr, 12);
            var mainHead = new DockPanel();
            DockPanel.SetDock(buttonMainShow, Dock.Right);
            mainHead.Children.Add(buttonMainShow);
            mainHead.Children.Add(mainHeadText);
            AddCell(videoGrid, mainHead, 0, 2);
            viewMain = new PreviewView(VideoRole.Main, TargetBr);
            borderMain = new Border { Child = viewMain, BorderBrush = BorderBr, BorderThickness = new Thickness(1) };
            AddCell(videoGrid, borderMain, 1, 2);
            infoMain = Text("", null, 12);
            infoMain.TextWrapping = TextWrapping.Wrap;
            infoMain.TextTrimming = TextTrimming.None;
            infoMain.Margin = new Thickness(0, 2, 0, 6);
            AddCell(videoGrid, infoMain, 2, 2);
            viewGuide.AspectChanged += UpdateVideoColumns;
            viewMain.AspectChanged += UpdateVideoColumns;
            UpdateVideoColumns();
            Add(root, videoGrid, 3);

            // 4. 誤差と指令のグラフ（U4、直近 60 秒）。プレビューの残りの高さを使う
            graph = new ErrorGraph { MinHeight = 120 };
            Add(root, new Border { Child = graph, BorderBrush = BorderBr, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 6) }, 4);

            // 5. 手動の操作
            Add(root, BuildManual(), 5);

            // 6. 下の行：校正、通知、配置・最前面、既存の画面を開くボタン
            textCal = Text("", DimBr);
            textNotice = Text("", DimBr, 12);
            var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            checkTopmost = new CheckBox
            {
                Content = "最前面", Foreground = ForeBr, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 2, 8, 2), Focusable = false, IsChecked = Topmost,
                ToolTip = "ほかのウィンドウより前に出したままにする",
            };
            checkTopmost.Click += (s, e) =>
            {
                Topmost = checkTopmost.IsChecked == true;
                SaveBounds();
                var h = TopmostChanged;
                if (h != null) h(Topmost);
            };
            buttons.Children.Add(checkTopmost);
            var buttonArrange = MakeButton("配置", (s, e) => ArrangeRight());
            buttonArrange.ToolTip = "このパネルを、いまのモニタの作業領域の右 1/3 に置く（ほかのウィンドウは動かさない）";
            buttons.Children.Add(buttonArrange);
            buttons.Children.Add(MakeButton("設定…", (s, e) => { if (openSetup != null) openSetup(); }));
            buttons.Children.Add(MakeButton("その他…", (s, e) => { if (openOther != null) openOther(); }));
            var bottom = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
            var calRow = new DockPanel();
            DockPanel.SetDock(buttons, Dock.Right);
            calRow.Children.Add(buttons);
            calRow.Children.Add(textCal);
            bottom.Children.Add(calRow);
            bottom.Children.Add(textNotice);
            Add(root, bottom, 6);
            return root;
        }

        private static void Add(Grid g, UIElement e, int row)
        {
            Grid.SetRow(e, row);
            g.Children.Add(e);
        }

        private static void AddCell(Grid g, UIElement e, int row, int col)
        {
            Grid.SetRow(e, row);
            Grid.SetColumn(e, col);
            g.Children.Add(e);
        }

        /// <summary>
        /// プレビューの列の幅。ガイドとメインは同じ幅にする（高さは、縦横比で高くなる方に合わせる）。
        /// メインを隠したときは見出しのボタンの幅だけにし、ガイドが広がる。
        /// </summary>
        private void UpdateVideoColumns()
        {
            colGuide.Width = new GridLength(1, GridUnitType.Star);
            colMain.Width = mainShown ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        }

        private static UIElement StatusItem(string name, out Ellipse dot, out TextBlock text)
        {
            dot = new Ellipse { Width = 11, Height = 11, Fill = UnusedBr, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
            text = Text("-");
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 16, 2) };
            sp.Children.Add(dot);
            sp.Children.Add(Text(name + " ", DimBr));
            sp.Children.Add(text);
            return sp;
        }

        private UIElement BuildManual()
        {
            var pad = new Grid();
            for (int i = 0; i < 3; i++)
            {
                pad.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
                pad.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });
            }
            // 軸 0 = 方位（右が +）、軸 1 = 高度（上が +）。旧メイン画面の方向ボタンと同じ向き
            var up = DirButton("▲", 1, +1); Grid.SetRow(up, 0); Grid.SetColumn(up, 1);
            var left = DirButton("◀", 0, -1); Grid.SetRow(left, 1); Grid.SetColumn(left, 0);
            var right = DirButton("▶", 0, +1); Grid.SetRow(right, 1); Grid.SetColumn(right, 2);
            var down = DirButton("▼", 1, -1); Grid.SetRow(down, 2); Grid.SetColumn(down, 1);
            var center = Text("手動", DimBr, 12);
            center.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetRow(center, 1); Grid.SetColumn(center, 1);
            dirButtons = new[] { up, left, right, down };
            foreach (var b in dirButtons) pad.Children.Add(b);
            pad.Children.Add(center);

            var speeds = new WrapPanel();
            speedButtons = new Button[Speeds.Length];
            for (int i = 0; i < Speeds.Length; i++)
            {
                double v = Speeds[i];
                var b = MakeButton(v.ToString("0.##", CultureInfo.InvariantCulture), (s, e) => { manualRate = v; UpdateSpeedButtons(); });
                b.MinWidth = 52;
                speedButtons[i] = b;
                speeds.Children.Add(b);
            }
            UpdateSpeedButtons();
            var right2 = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            right2.Children.Add(Text("速さ [deg/s]", DimBr, 12));
            right2.Children.Add(speeds);
            var hint = Text("押している間だけ動きます（MoveAxis）。自動補正はその間止まり、離すと少し待って再開します。", DimBr, 12);
            hint.TextWrapping = TextWrapping.Wrap;
            hint.TextTrimming = TextTrimming.None;
            right2.Children.Add(hint);

            var dock = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
            DockPanel.SetDock(pad, Dock.Left);
            dock.Children.Add(pad);
            dock.Children.Add(right2);
            return dock;
        }

        private void UpdateSpeedButtons()
        {
            for (int i = 0; i < speedButtons.Length; i++)
                speedButtons[i].Background = Math.Abs(Speeds[i] - manualRate) < 1e-9 ? SelectBr : ButtonBr;
        }

        // ---------------------------------------------------------------- バナー

        private void ShowBanner(string text, bool fault)
        {
            bannerText.Text = text;
            banner.Background = fault ? FaultBackBr : WarnBackBr;
            banner.Visibility = Visibility.Visible;
        }

        private void HideBanner() { banner.Visibility = Visibility.Collapsed; }

        // ---------------------------------------------------------------- 自動センタリング

        private void OnAutoClick()
        {
            var s = AutoCenterSession.Existing;
            if (s == null || !s.IsConnected)
            {
                ShowBanner("接続していません。「設定…」で出力先に接続し、校正してください。", false);
                return;
            }
            if (s.AutoEnabled) s.SetAuto(false);
            else
            {
                try { s.SetAuto(true); HideBanner(); }
                catch (Exception ex) { ShowBanner("開始できません: " + ex.Message, false); }
            }
            UpdateStatus();
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;
            var s = AutoCenterSession.Existing;
            if (s != null && s.AutoEnabled) { s.SetAuto(false); UpdateStatus(); }
            e.Handled = true;
        }

        // ---------------------------------------------------------------- 手動の方向ボタン（FR-G6）

        private IMountCorrector manualMount;
        private int manualAxis = -1;

        private Button DirButton(string text, int axis, int sign)
        {
            var b = new Button { Content = text, FontSize = 16 };
            b.PreviewMouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                if (!b.IsEnabled) return;
                b.CaptureMouse();
                BeginManual(axis, sign);
            };
            b.PreviewMouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                if (b.IsMouseCaptured) b.ReleaseMouseCapture(); // LostMouseCapture から EndManual
                EndManual();
            };
            b.LostMouseCapture += (s, e) => EndManual();
            return b;
        }

        private void BeginManual(int axis, int sign)
        {
            if (manualAxis >= 0) return;
            var s = AutoCenterSession.Existing;
            var m = s != null ? s.Mount : null;
            if (m == null) { ShowBanner("接続していないので動かせません。", false); return; }
            manualMount = m;
            manualAxis = axis;
            ManualOverride.Begin(); // 自動補正の rate 0 を先に送ってから戻る
            bool ok;
            try { ok = m.SetRate(axis, sign * manualRate); }
            catch (Exception ex) { ok = false; ShowBanner("手動の指令を送れません: " + ex.Message, false); return; }
            if (!ok) ShowBanner("手動の指令（MoveAxis）の応答がありません。", false);
        }

        private void EndManual()
        {
            if (manualAxis < 0) return;
            int axis = manualAxis;
            var m = manualMount;
            manualAxis = -1;
            manualMount = null;
            try
            {
                bool ok;
                try { ok = m.SetRate(axis, 0); }
                catch (ObjectDisposedException) { ok = true; } // 接続を切ったとき（切るときに止めている）
                catch (Exception) { ok = false; }
                if (!ok) ShowBanner("停止（rate 0）の応答を確認できません。SynScan Pro 側で停止を確認してください。", true);
            }
            finally { ManualOverride.End(); }
        }

        // ---------------------------------------------------------------- プレビュー

        private void OnVideoOpened() { RestartFeeds(); }

        private void OnVideoClosing()
        {
            // どちらの映像源が閉じるのかはイベントから分からないので、両方止めて、閉じた後に開いている方だけ戻す
            feedGuide.Stop();
            feedMain.Stop();
            Dispatcher.BeginInvoke((Action)RestartFeeds);
        }

        private void RestartFeeds()
        {
            StartFeed(feedGuide, true);
            StartFeed(feedMain, mainShown);
        }

        private static void StartFeed(Feed f, bool want)
        {
            var vs = VideoSession.Get(f.Role);
            if (want && vs.IsOpen) { if (!f.IsRunningFor(vs.Camera)) f.Start(vs.Camera); }
            else f.Stop();
        }

        private void SetMainShown(bool on)
        {
            mainShown = on;
            buttonMainShow.Content = on ? "表示 ON" : "表示 OFF";
            var vis = on ? Visibility.Visible : Visibility.Collapsed;
            borderMain.Visibility = vis;
            infoMain.Visibility = vis;
            mainHeadText.Visibility = vis;
            UpdateVideoColumns();
            StartFeed(feedMain, on);
        }

        // ---------------------------------------------------------------- 定期更新（200 ms）

        private void UpdateStatus()
        {
            tick++;
            var s = AutoCenterSession.Existing;
            var guide = VideoSession.Get(VideoRole.Guide);
            var main = VideoSession.Get(VideoRole.Main);

            ControllerStatus st = new ControllerStatus();
            bool conn = s != null && s.IsConnected;
            if (s != null)
            {
                string unused;
                st = s.Poll(out unused); // 異常の通知は自分で mode の変化から拾う（セットアップの画面と取り合わないように）
            }
            else st.Mode = AcMode.Off;

            if (st.Mode == AcMode.Fault && prevMode != AcMode.Fault)
                ShowBanner("自動補正を止めました: " + (st.Reason ?? ""), true);
            prevMode = st.Mode;

            // 1 秒ごと：表示 fps と取得 fps
            double now = fpsClock.Elapsed.TotalSeconds;
            if (now - fpsLastSec >= 1)
            {
                double dt = now - fpsLastSec;
                fpsLastSec = now;
                shownFpsGuide = viewGuide.TakeFrames() / dt;
                shownFpsMain = viewMain.TakeFrames() / dt;
                srcFpsGuide = SourceFps(guide);
                srcFpsMain = SourceFps(main);
            }

            // 状態の帯
            if (conn)
            {
                bool comm = st.CommFailures == 0;
                SetDot(dotOut, textOut, comm ? OkBr : CautionBr, s.Mount.Name + (comm ? "" : "  失敗 " + st.CommFailures));
            }
            else SetDot(dotOut, textOut, BadBr, "未接続");
            SetVideoDot(dotGuide, textGuide, guide);
            SetVideoDot(dotMain, textMain, main);
            bool useSt = s != null && s.Output == MountOutput.Buttons;
            var stVis = useSt ? Visibility.Visible : Visibility.Collapsed;
            if (itemSt.Visibility != stVis) itemSt.Visibility = stVis;
            if (useSt) SetDot(dotSt, textSt, conn ? OkBr : BadBr, conn ? "ボタン操作" : "未接続");

            // 自動センタリング
            bool cal = s != null && s.Controller.Calibrating;
            bool auto = s != null && s.AutoEnabled;
            buttonAuto.IsEnabled = conn && !cal;
            SetText(buttonAuto, auto ? "自動センタリング ON" : "自動センタリング OFF");
            buttonAuto.Background = auto ? OnBr : ButtonBr;
            SetText(textMode, AutoCenterSession.ModeName(st.Mode));
            textMode.Foreground = ModeBrush(st.Mode);
            SetText(textReason, st.Reason ?? "");
            if (auto)
                SetText(textCmd, string.Format(CultureInfo.InvariantCulture, "指令 軸0 {0:+0.0000;-0.0000}  軸1 {1:+0.0000;-0.0000} deg/s   高度 {2}   応答 {3:0} ms",
                    st.Cmd0, st.Cmd1, double.IsNaN(st.AltDeg) ? "-" : st.AltDeg.ToString("0.0", CultureInfo.InvariantCulture) + "°", st.RttMs));
            else if (cal && !string.IsNullOrEmpty(st.CalProgress)) SetText(textCmd, "校正 " + st.CalProgress);
            else SetText(textCmd, conn ? "Esc で OFF" : "");

            // プレビューの下の行
            SetText(infoGuide, VideoLine(guide, st.GuideDet, st.GuideRawHas, st.GuideRawEx, st.GuideRawEy, auto && st.GuideOk, shownFpsGuide, srcFpsGuide, true, ""));
            SetText(infoMain, VideoLine(main, st.MainDet, st.MainRawHas, st.MainRawEx, st.MainRawEy, auto && st.MainOk, shownFpsMain, srcFpsMain, mainShown,
                st.MainOkRun > 0 ? "  連続 OK " + st.MainOkRun : ""));

            // 誤差のグラフ（U4）：1 tick に 1 点。無い値は NaN
            double deadPx = double.NaN;
            bool fine = st.Mode == AcMode.Fine;
            if (s != null)
            {
                var prm = s.Controller.Params;
                deadPx = fine ? prm.MainDeadbandPx : prm.GuideDeadbandPx;
            }
            graph.Add(now,
                st.GuideRawHas ? st.GuideRawEx : double.NaN, st.GuideRawHas ? st.GuideRawEy : double.NaN,
                st.MainRawHas ? st.MainRawEx : double.NaN, st.MainRawHas ? st.MainRawEy : double.NaN,
                auto ? st.Cmd0 : double.NaN, auto ? st.Cmd1 : double.NaN, deadPx, fine);

            // 手動
            bool padOk = conn && !cal;
            foreach (var b in dirButtons) b.IsEnabled = padOk;
            if (!padOk) EndManual();

            // 下の行
            string cg = s != null && s.Controller.GuideCalibration != null && s.Controller.GuideCalibration.Valid ? "✓" : "未";
            string cm = s != null && s.Controller.MainCalibration != null && s.Controller.MainCalibration.Valid ? "✓" : "未";
            SetText(textCal, "校正  ガイド " + cg + "   メイン " + cm + (s != null && s.LogPath != null ? "   ログ記録中" : ""));
            SetText(textNotice, s != null && !string.IsNullOrEmpty(s.LastMessage) ? "通知  " + s.LastMessage.Replace("\r\n", " ") : "");
        }

        private static double SourceFps(VideoSession vs)
        {
            try { return vs.IsOpen ? vs.Camera.GetStats().fps : 0; }
            catch (Exception) { return 0; }
        }

        private static string VideoLine(VideoSession vs, string det, bool hasErr, double ex, double ey, bool used,
            double shownFps, double srcFps, bool shown, string extra)
        {
            if (!vs.IsOpen) return "（映像なし）";
            if (!vs.DetectOn) return string.Format(CultureInfo.InvariantCulture, "検出 OFF   取得 {0:0.0} fps", srcFps);
            string err = hasErr ? string.Format(CultureInfo.InvariantCulture, "誤差 ({0:+0.0;-0.0}, {1:+0.0;-0.0}) px", ex, ey) : "誤差 -";
            string fps = shown
                ? string.Format(CultureInfo.InvariantCulture, "   表示 {0:0} / 取得 {1:0.0} fps", shownFps, srcFps)
                : string.Format(CultureInfo.InvariantCulture, "   取得 {0:0.0} fps", srcFps);
            return (det ?? "-") + "   " + err + (used ? "   補正に使用" : "") + extra + fps;
        }

        private static void SetVideoDot(Ellipse dot, TextBlock text, VideoSession vs)
        {
            if (!vs.IsOpen) { SetDot(dot, text, BadBr, "映像なし"); return; }
            if (!vs.IsStreaming) { SetDot(dot, text, CautionBr, "取得停止中"); return; }
            if (!vs.DetectOn) { SetDot(dot, text, CautionBr, "検出 OFF"); return; }
            SetDot(dot, text, OkBr, "検出中");
        }

        private static void SetDot(Ellipse dot, TextBlock text, Brush color, string s)
        {
            if (dot.Fill != color) dot.Fill = color;
            SetText(text, s);
        }

        private static void SetText(TextBlock t, string s) { if (t.Text != s) t.Text = s; }
        private static void SetText(Button b, string s) { if (!(b.Content is string) || (string)b.Content != s) b.Content = s; }

        // ---------------------------------------------------------------- 閉じる

        /// <summary>×で閉じるときは確認する（パネルを閉じるとアプリが終わるため）。</summary>
        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (closeConfirmed) return;
            var r = MessageBox.Show(this,
                "ISS 追尾パネルを閉じると、アプリを終了します。\n自動センタリングを止め（rate 0 を送り）、架台との接続と映像源を閉じます。\n\n終了しますか？",
                "ISS 追尾パネル", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (r != MessageBoxResult.Yes) { e.Cancel = true; return; }
            closeConfirmed = true;
        }

        // ---------------------------------------------------------------- 位置（U4）

        /// <summary>タイトルバーのあたり（上端の 40 px）が、どれかのモニタの作業領域に 80 px 以上入っているか。</summary>
        private static bool OnAnyScreen(double left, double top, double width, double height)
        {
            var title = new System.Drawing.Rectangle((int)left, (int)top, (int)Math.Max(1, width), 40);
            foreach (var sc in System.Windows.Forms.Screen.AllScreens)
            {
                var r = System.Drawing.Rectangle.Intersect(sc.WorkingArea, title);
                if (r.Width >= 80 && r.Height >= 20) return true;
            }
            return false;
        }

        /// <summary>「配置」：このパネルだけを、いまあるモニタの作業領域の右 1/3 に置く（幅 600〜850、高さは作業領域いっぱい）。</summary>
        private void ArrangeRight()
        {
            if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
            var center = new System.Drawing.Point((int)(Left + ActualWidth / 2), (int)(Top + ActualHeight / 2));
            var work = System.Windows.Forms.Screen.FromPoint(center).WorkingArea;
            double w = Math.Max(600, Math.Min(850, work.Width / 3.0));
            w = Math.Min(w, work.Width);
            Width = w;
            Height = Math.Max(MinHeight, work.Height);
            Left = work.Right - w;
            Top = work.Top;
        }

        /// <summary>いまの位置・大きさ・最前面を panel.txt に書く（最大化・最小化中は元の大きさ）。</summary>
        private void SaveBounds()
        {
            var b = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth > 0 ? ActualWidth : Width, ActualHeight > 0 ? ActualHeight : Height) : RestoreBounds;
            var ps = new PanelSettings { Topmost = Topmost };
            if (!b.IsEmpty && b.Width > 0 && b.Height > 0)
            {
                ps.HasBounds = true;
                ps.Left = b.Left; ps.Top = b.Top; ps.Width = b.Width; ps.Height = b.Height;
            }
            ps.Save();
        }

        private void OnClosed(object sender, EventArgs e)
        {
            SaveBounds();
            timer.Stop();
            EndManual();
            foreach (var role in new[] { VideoRole.Guide, VideoRole.Main })
            {
                var vs = VideoSession.Get(role);
                vs.Opened -= OnVideoOpened;
                vs.Closing -= OnVideoClosing;
            }
            feedGuide.Stop();
            feedMain.Stop();
            if (instance == this) instance = null;
            var h = PanelClosed;
            if (h != null) h();
        }

        // ================================================================ フレームの受け取り

        /// <summary>
        /// 1 つの映像源のフレームを、決めた間隔で読み出してプレビューへ渡すスレッド。
        /// 映像の取得と検出は DLL の中で動いているので、ここは表示用に読むだけ（表示が遅れたフレームは捨てる）。
        /// </summary>
        private sealed class Feed
        {
            public readonly VideoRole Role;
            private readonly PreviewView view;
            private readonly Dispatcher dispatcher;
            private readonly int intervalMs;
            private readonly object sync = new object();
            private Thread thread;
            private GuideCamera camera;
            private volatile bool run;
            // back: スレッドが書く、pending: 渡し待ち、front: UI が表示に使った
            private byte[] back, pending, front;
            private int pendW, pendH;
            private GcDetection pendDet;
            private bool pendHasDet, posted;

            public Feed(VideoRole role, PreviewView view, Dispatcher dispatcher, int intervalMs)
            {
                Role = role;
                this.view = view;
                this.dispatcher = dispatcher;
                this.intervalMs = intervalMs;
            }

            public bool IsRunningFor(GuideCamera cam) { return thread != null && camera == cam; }

            public void Start(GuideCamera cam)
            {
                Stop();
                camera = cam;
                run = true;
                thread = new Thread(() => Loop(cam)) { IsBackground = true, Name = "PanelPreview" + Role };
                thread.Start();
            }

            /// <summary>スレッドを止めて表示を消す（UI スレッド。映像源を閉じる前に呼ぶこと）。</summary>
            public void Stop()
            {
                run = false;
                if (thread != null) { thread.Join(1500); thread = null; }
                camera = null;
                view.Clear();
            }

            private void Loop(GuideCamera cam)
            {
                byte[] buf = null;
                long lastNo = 0;
                while (run)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    GcFrameInfo f;
                    bool got;
                    try { got = cam.GetFrame(ref buf, out f, lastNo, 500); }
                    catch (ObjectDisposedException) { return; }
                    catch (Exception) { Thread.Sleep(200); continue; }
                    if (!got || !run) continue;
                    lastNo = f.frameNo;
                    int w = f.width, h = f.height, n = w * h;
                    if (w <= 0 || h <= 0) continue;

                    GcDetection det;
                    bool hasDet;
                    try { hasDet = cam.GetDetection(out det, f.frameNo - 1, 0); }
                    catch (Exception) { det = new GcDetection(); hasDet = false; }

                    // 8bit 1 チャンネルに詰める（映像画面と同じく、RAW はデベイヤーせず濃淡で表示）
                    if (back == null || back.Length < n) back = new byte[n];
                    FrameConvert.ToGray8(buf, f, back, DisplayStretch.For(Role));

                    bool post;
                    lock (sync)
                    {
                        var t = pending; pending = back; back = t;
                        pendW = w; pendH = h; pendDet = det; pendHasDet = hasDet;
                        post = !posted;
                        posted = true;
                    }
                    if (post) dispatcher.BeginInvoke((Action)Consume);

                    int spent = (int)((Stopwatch.GetTimestamp() - t0) * 1000 / Stopwatch.Frequency);
                    int wait = intervalMs - spent;
                    if (wait > 0) Thread.Sleep(wait);
                }
            }

            private void Consume()
            {
                int w, h;
                GcDetection det;
                bool hasDet;
                lock (sync)
                {
                    var t = front; front = pending; pending = t;
                    w = pendW; h = pendH; det = pendDet; hasDet = pendHasDet;
                    posted = false;
                }
                if (!run || front == null) return;
                view.SetFrame(front, w, h, det, hasDet);
            }
        }

        // ================================================================ プレビューの描画

        /// <summary>フレームを縦横比を保って描き、照準点（目標）と検出位置、誤差の矢印を重ねる。</summary>
        private sealed class PreviewView : FrameworkElement
        {
            private readonly VideoRole role;
            private readonly Pen targetPen;
            private WriteableBitmap bmp;
            private GcDetection det;
            private bool hasDet;
            private int frames;

            private static readonly Pen CenterPen = MakePen(Color.FromArgb(110, 0, 190, 255), 1, true);
            private static readonly Pen OkPen = MakePen(Colors.Orange, 1.5, false);
            private static readonly Pen LowPen = MakePen(Colors.Yellow, 1.5, true);
            private static readonly Pen NonePen = MakePen(Colors.Gray, 1.5, true);

            private static Pen MakePen(Color c, double w, bool dash)
            {
                var p = new Pen(new SolidColorBrush(c), w);
                if (dash) p.DashStyle = DashStyles.Dash;
                p.Freeze();
                return p;
            }

            public PreviewView(VideoRole role, Brush targetBrush)
            {
                this.role = role;
                targetPen = new Pen(targetBrush, 1.5);
                targetPen.Freeze();
                MinHeight = 120;
                RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);
            }

            /// <summary>前回の呼び出しから表示したフレーム数（読んだら数え直す）。</summary>
            public int TakeFrames() { int n = frames; frames = 0; return n; }

            /// <summary>映像の縦横比（幅 / 高さ）。映像が無いときは 0。</summary>
            public double Aspect { get { return bmp == null ? 0 : (double)bmp.PixelWidth / bmp.PixelHeight; } }

            /// <summary>映像の大きさが変わった（列の幅を合わせ直す合図）。</summary>
            public event Action AspectChanged;

            private void OnAspectChanged()
            {
                InvalidateMeasure();
                var h = AspectChanged;
                if (h != null) h();
            }

            /// <summary>枠の高さ / 幅。映像の縦横比によらず一定にする（映像は枠の中に縦横比を保って収める）。</summary>
            public const double BoxRatio = 0.9;

            /// <summary>高さは、与えられた幅 × BoxRatio（上限は MaxHeight）。</summary>
            protected override Size MeasureOverride(Size available)
            {
                double w = double.IsInfinity(available.Width) ? 300 : available.Width;
                double h = w * BoxRatio;
                if (!double.IsInfinity(available.Height)) h = Math.Min(h, available.Height);
                return new Size(0, h);
            }

            public void SetFrame(byte[] data, int w, int h, GcDetection d, bool has)
            {
                bool resized = bmp == null || bmp.PixelWidth != w || bmp.PixelHeight != h;
                if (resized)
                    bmp = new WriteableBitmap(w, h, 96, 96, PixelFormats.Gray8, null);
                bmp.WritePixels(new Int32Rect(0, 0, w, h), data, w, 0);
                if (resized) OnAspectChanged();
                det = d;
                hasDet = has;
                frames++;
                InvalidateVisual();
            }

            public void Clear()
            {
                bool had = bmp != null;
                bmp = null;
                hasDet = false;
                InvalidateVisual();
                if (had) OnAspectChanged();
            }

            protected override void OnRender(DrawingContext dc)
            {
                var size = new Rect(0, 0, ActualWidth, ActualHeight);
                dc.DrawRectangle(Brushes.Black, null, size);
                if (bmp == null)
                {
                    var ft = Label(VideoSession.Get(role).IsOpen ? "表示の準備中" : "映像なし", Brushes.Gray, 14);
                    dc.DrawText(ft, new Point((ActualWidth - ft.Width) / 2, (ActualHeight - ft.Height) / 2));
                    return;
                }
                int bw = bmp.PixelWidth, bh = bmp.PixelHeight;
                double s = Math.Min(ActualWidth / bw, ActualHeight / bh);
                if (s <= 0 || double.IsNaN(s)) return;
                double ox = (ActualWidth - bw * s) / 2, oy = (ActualHeight - bh * s) / 2;
                dc.DrawImage(bmp, new Rect(ox, oy, bw * s, bh * s));

                // 画像の中心
                double cx = ox + bw * s / 2, cy = oy + bh * s / 2;
                dc.DrawLine(CenterPen, new Point(cx - 10, cy), new Point(cx + 10, cy));
                dc.DrawLine(CenterPen, new Point(cx, cy - 10), new Point(cx, cy + 10));

                // 補正の目標（ガイドは照準点、メインは目標の点）。全画面座標 → 表示中の ROI の画素 → 画面
                var vs = VideoSession.Get(role);
                int bin = Math.Max(1, vs.Bin);
                double rx = vs.RoiX, ry = vs.RoiY;
                double tx, ty;
                bool hasTarget = vs.GetTarget(out tx, out ty);
                Point tp = new Point(ox + (tx / bin - rx) * s, oy + (ty / bin - ry) * s);
                if (hasTarget)
                {
                    dc.DrawEllipse(null, targetPen, tp, 9, 9);
                    dc.DrawLine(targetPen, new Point(tp.X - 16, tp.Y), new Point(tp.X - 4, tp.Y));
                    dc.DrawLine(targetPen, new Point(tp.X + 4, tp.Y), new Point(tp.X + 16, tp.Y));
                    dc.DrawLine(targetPen, new Point(tp.X, tp.Y - 16), new Point(tp.X, tp.Y - 4));
                    dc.DrawLine(targetPen, new Point(tp.X, tp.Y + 4), new Point(tp.X, tp.Y + 16));
                }

                // 検出結果（ROI を変えた直後で大きさが合わないものは描かない）
                if (!hasDet || !vs.DetectOn || det.frameWidth != bw || det.frameHeight != bh) return;
                var status = det.Status;
                bool hasBlob = det.area > 0;
                var pen = status == GcDetStatus.Ok ? OkPen : status == GcDetStatus.Low ? LowPen : NonePen;
                var p = new Point(ox + det.x * s, oy + det.y * s);
                if (hasBlob)
                {
                    dc.DrawRectangle(null, pen, new Rect(ox + det.bboxX * s - 3, oy + det.bboxY * s - 3, det.bboxW * s + 6, det.bboxH * s + 6));
                    dc.DrawLine(pen, new Point(p.X - 6, p.Y), new Point(p.X + 6, p.Y));
                    dc.DrawLine(pen, new Point(p.X, p.Y - 6), new Point(p.X, p.Y + 6));
                }
                if (status != GcDetStatus.None && hasTarget) DrawArrow(dc, pen, tp, p);
            }

            private static void DrawArrow(DrawingContext dc, Pen pen, Point a, Point b)
            {
                var v = b - a;
                double len = v.Length;
                if (len < 2) return;
                dc.DrawLine(pen, a, b);
                v /= len;
                var n = new Vector(-v.Y, v.X);
                double hl = Math.Min(10, len / 2);
                dc.DrawLine(pen, b, b - v * hl + n * hl * 0.5);
                dc.DrawLine(pen, b, b - v * hl - n * hl * 0.5);
            }

            private FormattedText Label(string text, Brush brush, double size)
            {
                return new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface("Yu Gothic UI"), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            }
        }

        // ================================================================ 誤差のグラフ（U4）

        /// <summary>
        /// 直近 60 秒の誤差と指令のグラフ。上段：ガイドの誤差 x/y [px]（メインの検出中はメインの誤差も重ねる）、
        /// ゼロ線と不感帯の帯。下段：指令 軸0/軸1 [deg/s]。200 ms の定期更新で 1 点ずつ足す（最大 300 点）。
        /// 縦軸は表示中の値に合わせる。x は実線、y は破線。
        /// </summary>
        private sealed class ErrorGraph : FrameworkElement
        {
            public const double SpanSec = 60;
            private const int MaxSamples = 300;

            private struct Sample
            {
                public double T, Gx, Gy, Mx, My, C0, C1;
            }

            private readonly Sample[] buf = new Sample[MaxSamples];
            private int head, count; // head = 次に書く位置
            private double dead = double.NaN;
            private bool deadMain;
            private double nowSec;

            private static readonly SolidColorBrush CmdBr0 = Rgb(255, 170, 60);
            private static readonly SolidColorBrush CmdBr1 = Rgb(200, 140, 255);
            private static readonly SolidColorBrush GridBr = Rgb(70, 70, 75);
            private static readonly SolidColorBrush DeadBr = MakeDeadBrush();
            private static readonly Pen GridPen = Frozen(new Pen(GridBr, 1));
            private static readonly Pen ZeroPen = Frozen(new Pen(Rgb(130, 130, 135), 1));

            private static SolidColorBrush MakeDeadBrush()
            {
                var b = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
                b.Freeze();
                return b;
            }

            private static Pen Frozen(Pen p) { p.Freeze(); return p; }

            private static Pen LinePen(Brush b, bool dashed)
            {
                var p = new Pen(b, 1.5);
                if (dashed) p.DashStyle = new DashStyle(new double[] { 3, 2 }, 0);
                p.Freeze();
                return p;
            }

            private static readonly Pen PenGx = LinePen(AimBr, false), PenGy = LinePen(AimBr, true);
            private static readonly Pen PenMx = LinePen(TargetBr, false), PenMy = LinePen(TargetBr, true);
            private static readonly Pen PenC0 = LinePen(CmdBr0, false), PenC1 = LinePen(CmdBr1, true);

            public ErrorGraph()
            {
                SnapsToDevicePixels = true;
                ClipToBounds = true;
            }

            /// <summary>1 点足す。無い値は NaN（線が切れる）。deadPx は今の不感帯（mainDead = メインの px）。</summary>
            public void Add(double tSec, double gx, double gy, double mx, double my, double c0, double c1, double deadPx, bool mainDead)
            {
                buf[head] = new Sample { T = tSec, Gx = gx, Gy = gy, Mx = mx, My = my, C0 = c0, C1 = c1 };
                head = (head + 1) % MaxSamples;
                if (count < MaxSamples) count++;
                nowSec = tSec;
                dead = deadPx;
                deadMain = mainDead;
                InvalidateVisual();
            }

            private Sample At(int i) // i = 0 が最も古い
            {
                return buf[(head - count + i + MaxSamples) % MaxSamples];
            }

            protected override void OnRender(DrawingContext dc)
            {
                double w = ActualWidth, h = ActualHeight;
                if (w < 20 || h < 20) return;
                dc.DrawRectangle(FieldBr, null, new Rect(0, 0, w, h));

                const double gap = 6;
                double hTop = Math.Floor((h - gap) * 0.6);
                var top = new Rect(0, 0, w, hTop);
                var bot = new Rect(0, hTop + gap, w, h - hTop - gap);

                // 縦の目盛り（10 秒ごと）
                for (int s = 10; s < SpanSec; s += 10)
                {
                    double x = w * (1 - s / SpanSec);
                    dc.DrawLine(GridPen, new Point(x, 0), new Point(x, h));
                }
                dc.DrawLine(GridPen, new Point(0, hTop + gap / 2), new Point(w, hTop + gap / 2));

                // 上段の縮尺：誤差の最大と不感帯の 1.5 倍の大きいほう（最小 2 px）
                double maxPx = 2;
                if (!double.IsNaN(dead)) maxPx = Math.Max(maxPx, dead * 1.5);
                double maxCmd = 0.001;
                for (int i = 0; i < count; i++)
                {
                    var p = At(i);
                    if (nowSec - p.T > SpanSec) continue;
                    maxPx = MaxAbs(maxPx, p.Gx, p.Gy, p.Mx, p.My);
                    maxCmd = MaxAbs(maxCmd, p.C0, p.C1);
                }
                maxPx = Nice(maxPx * 1.1);
                maxCmd = Nice(maxCmd * 1.1);

                // 不感帯の帯とゼロ線
                if (!double.IsNaN(dead) && dead > 0)
                {
                    double y0 = Y(top, dead, maxPx), y1 = Y(top, -dead, maxPx);
                    dc.DrawRectangle(DeadBr, null, new Rect(0, y0, w, Math.Max(1, y1 - y0)));
                }
                dc.DrawLine(ZeroPen, new Point(0, Y(top, 0, maxPx)), new Point(w, Y(top, 0, maxPx)));
                dc.DrawLine(ZeroPen, new Point(0, Y(bot, 0, maxCmd)), new Point(w, Y(bot, 0, maxCmd)));

                // 線
                DrawSeries(dc, PenGx, top, maxPx, p => p.Gx);
                DrawSeries(dc, PenGy, top, maxPx, p => p.Gy);
                DrawSeries(dc, PenMx, top, maxPx, p => p.Mx);
                DrawSeries(dc, PenMy, top, maxPx, p => p.My);
                DrawSeries(dc, PenC0, bot, maxCmd, p => p.C0);
                DrawSeries(dc, PenC1, bot, maxCmd, p => p.C1);

                // 文字：縮尺と凡例
                string deadText = double.IsNaN(dead) ? "" : string.Format(CultureInfo.InvariantCulture, "  不感帯 {0:0.#} px（{1}）", dead, deadMain ? "メイン" : "ガイド");
                DrawLabel(dc, string.Format(CultureInfo.InvariantCulture, "誤差 ±{0:0.##} px", maxPx) + deadText, DimBr, 3, top.Top + 1);
                DrawLegend(dc, top.Top + 1, new[] { "ガイド", "メイン", "x 実線 / y 破線" }, new Brush[] { AimBr, TargetBr, DimBr });
                DrawLabel(dc, string.Format(CultureInfo.InvariantCulture, "指令 ±{0:0.####} deg/s", maxCmd), DimBr, 3, bot.Top + 1);
                DrawLegend(dc, bot.Top + 1, new[] { "軸0 実線", "軸1 破線" }, new Brush[] { CmdBr0, CmdBr1 });
                DrawLabel(dc, "−60 s", DimBr, 3, h - 14);
            }

            private void DrawSeries(DrawingContext dc, Pen pen, Rect r, double scale, Func<Sample, double> f)
            {
                var g = new StreamGeometry();
                bool any = false;
                using (var c = g.Open())
                {
                    bool open = false;
                    for (int i = 0; i < count; i++)
                    {
                        var p = At(i);
                        double age = nowSec - p.T;
                        double v = f(p);
                        if (age > SpanSec || double.IsNaN(v)) { open = false; continue; }
                        var pt = new Point(r.Width * (1 - age / SpanSec), Y(r, v, scale));
                        if (!open) { c.BeginFigure(pt, false, false); open = true; }
                        else { c.LineTo(pt, true, false); any = true; }
                    }
                }
                if (!any) return;
                g.Freeze();
                dc.DrawGeometry(null, pen, g);
            }

            private static double Y(Rect r, double v, double scale)
            {
                if (v > scale) v = scale;
                if (v < -scale) v = -scale;
                return r.Top + r.Height / 2 - v / scale * (r.Height / 2 - 2);
            }

            private static double MaxAbs(double m, params double[] v)
            {
                foreach (var x in v) if (!double.IsNaN(x) && Math.Abs(x) > m) m = Math.Abs(x);
                return m;
            }

            /// <summary>1, 2, 5 × 10^n に切り上げる（縮尺が細かく揺れないように）。</summary>
            private static double Nice(double v)
            {
                double e = Math.Pow(10, Math.Floor(Math.Log10(v)));
                double m = v / e;
                return (m <= 1 ? 1 : m <= 2 ? 2 : m <= 5 ? 5 : 10) * e;
            }

            private void DrawLegend(DrawingContext dc, double y, string[] names, Brush[] brushes)
            {
                double x = ActualWidth - 4;
                for (int i = names.Length - 1; i >= 0; i--)
                {
                    var ft = Label(names[i], brushes[i], 11);
                    x -= ft.Width + 10;
                    dc.DrawText(ft, new Point(x, y));
                }
            }

            private void DrawLabel(DrawingContext dc, string text, Brush b, double x, double y)
            {
                dc.DrawText(Label(text, b, 11), new Point(x, y));
            }

            private FormattedText Label(string text, Brush brush, double size)
            {
                return new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface("Yu Gothic UI"), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            }
        }
    }
}
