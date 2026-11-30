using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace SynScanControl
{
    /// <summary>
    /// 映像入力画面（Phase 1 のガイドカメラ画面を Phase 2 で拡張）。新しい C API（gc_*）で映像源を ID 指定で開く。
    /// ・映像源: カメラ（メーカーを問わず一覧から明示的に選ぶ）、ウィンドウ取り込み（SharpCap のプレビュー、動画プレーヤー）、SER ファイル再生。
    /// ・プレビュー上のドラッグで取り込み領域（ROI）を選び（FR-M2）、クリックで照準点を決める（FR-V7）。
    /// ・映像源ごとに ROI、照準点、fps 上限、露出などを保存し、次に開いたときに戻す（FR-C7）。
    /// ・SER に録画できる（FR-L2）。
    /// ・ISS を検出し（Phase 3、DLL の取得スレッドで全フレーム）、外接矩形・重心・目標からの誤差を重ねて表示する（FR-V2）。
    ///   ガイドは点状（POINT）、メインは広がった像（EXTENDED）。検出結果は CSV に記録できる（FR-L1 の検出部分）。
    /// ・プレビューは別スレッドで最新フレームだけを読み、表示 fps を抑える（既定 10 fps）。
    /// 画面はコードだけで組み立てている（デザイナーは使わない）。
    /// U3: もとの映像画面（FormGuideCamera）を UserControl にして、セットアップのタブ（ガイドカメラ / メインカメラ）に載せる。
    /// セットアップを閉じても映像源は閉じない。プレビューは Active のとき（タブが見えているとき）だけ動かす。
    /// </summary>
    public class VideoSetupView : UserControl
    {
        private readonly VideoRole role;

        private readonly ComboBox comboCameras = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 330 };
        private readonly Button buttonRefresh = new Button { Text = "カメラ一覧更新", Width = 100 };
        private readonly Button buttonAddDir = new Button { Text = "SDK フォルダ追加…", Width = 120 };
        private readonly Button buttonWindow = new Button { Text = "ウィンドウ…", Width = 85 };
        private readonly Button buttonSer = new Button { Text = "SER…", Width = 55 };
        private readonly Button buttonOpen = new Button { Text = "開く", Width = 60 };
        private readonly Button buttonClose = new Button { Text = "閉じる", Width = 60, Enabled = false };
        private readonly Label labelProviders = new Label { AutoSize = true, ForeColor = Color.DimGray };
        private readonly Label labelWarn = new Label { AutoSize = true, ForeColor = Color.Firebrick };

        private readonly NumericUpDown numX = Num(0, 20000, 0);
        private readonly NumericUpDown numY = Num(0, 20000, 0);
        private readonly NumericUpDown numW = Num(0, 20000, 0);
        private readonly NumericUpDown numH = Num(0, 20000, 0);
        private readonly NumericUpDown numBin = Num(1, 4, 1);
        private readonly Button buttonRoi = new Button { Text = "ROI 適用", Width = 75 };
        private readonly Button buttonRoiFull = new Button { Text = "全画面", Width = 60 };
        private readonly CheckBox checkSelectRoi = ToggleButton("領域をドラッグで選ぶ", 140);
        private readonly CheckBox checkAim = ToggleButton("照準点をクリック", 115);
        private readonly Button buttonAimCenter = new Button { Text = "照準を中心に", Width = 90 };
        private readonly CheckBox checkRoiCentered = new CheckBox { Text = "照準点を中心に保つ", Checked = true, AutoSize = true, Margin = new Padding(3, 5, 0, 0) };
        private readonly ComboBox comboRoiPreset = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
        private readonly Button buttonPresetAdd = new Button { Text = "追加", Width = 44 };
        private readonly Button buttonPresetDel = new Button { Text = "削除", Width = 44 };
        private readonly Button buttonRoiAuto = new Button { Text = "画像の範囲を自動判定", Width = 150 };

        private readonly NumericUpDown numExposureMs = Num(0.01m, 10000, 20, 2);
        private readonly TrackBar trackExposure = new TrackBar { Minimum = 0, Maximum = 1000, TickStyle = TickStyle.None, Width = 300, AutoSize = false, Height = 28 };
        private readonly NumericUpDown numGain =Num(0, 10000, 0);
        private readonly NumericUpDown numUsb = Num(0, 1000, 0);
        private readonly NumericUpDown numSpeed = Num(0.05m, 20, 1, 2);
        private readonly NumericUpDown numFpsLimit = Num(0, 1000, 30);
        private readonly NumericUpDown numPreviewFps = Num(1, 60, 10);

        private readonly Button buttonStart = new Button { Text = "取得開始", Width = 80, Enabled = false };
        private readonly Button buttonStop = new Button { Text = "取得停止", Width = 80, Enabled = false };
        private readonly Button buttonRecord = new Button { Text = "録画…", Width = 70, Enabled = false };
        private readonly CheckBox checkDetect = ToggleButton("ISS 検出", 80);
        private readonly Button buttonDetectSettings = new Button { Text = "検出設定…", Width = 80, Enabled = false };
        private readonly Button buttonDetectLog = new Button { Text = "検出ログ…", Width = 80, Enabled = false };

        private readonly PictureBox picture = new DoubleBufferedPictureBox
        {
            SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black, Dock = DockStyle.Fill,
        };
        private readonly Label labelStats = new Label { Dock = DockStyle.Bottom, Height = 68, Font = new Font("Consolas", 9) };
        private readonly System.Windows.Forms.Timer statsTimer = new System.Windows.Forms.Timer { Interval = 1000 };

        // U1: 映像源の処理（開閉、設定、ROI、照準点、検出、録画）は VideoSession が持つ。この画面は表示と入力だけ
        private readonly VideoSession session;
        private GuideCamera camera { get { return session.Camera; } }
        private VideoSourceSettings settings { get { return session.Settings; } }
        private int roiX { get { return session.RoiX; } }
        private int roiY { get { return session.RoiY; } }
        private int roiW { get { return session.RoiW; } }
        private int roiH { get { return session.RoiH; } }
        private int roiBin { get { return session.Bin; } }

        private Thread previewThread;
        private volatile bool previewRun;
        private volatile int previewIntervalMs = 100;
        private bool updatingUi;

        private Size imageSize;
        // 領域選択
        private bool dragging;
        private Point dragStart, dragNow;
        private int[] roiBeforeSelect;

        // 統計
        private TimeSpan cpuPrev;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private double tPrev;
        private double latencySum, latencyMax;
        private int latencyCount;
        private readonly object latencyLock = new object();

        // 表示中のフレームの検出結果（UI スレッドだけで使う）
        private GcDetection shownDet;
        private bool hasShownDet;

        // U3: タブが見えているときだけプレビューを動かす（PC の負荷を抑える）
        private bool active;

        public VideoSetupView(VideoRole role)
        {
            this.role = role;
            session = VideoSession.Get(role);
            Dock = DockStyle.Fill;

            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(6), WrapContents = true };
            top.Controls.AddRange(new Control[] {
                comboCameras, buttonOpen, buttonClose, buttonRefresh, buttonAddDir, buttonWindow, buttonSer,
                buttonStart, buttonStop, buttonRecord,
                checkDetect, buttonDetectSettings, buttonDetectLog,
            });
            top.SetFlowBreak(buttonSer, true);
            var info = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 0, 0, 2) };
            info.Controls.Add(labelProviders);
            info.Controls.Add(labelWarn);
            info.SetFlowBreak(labelProviders, true);
            Controls.Add(picture);
            Controls.Add(BuildSidePanel());
            Controls.Add(labelStats);
            Controls.Add(info);
            Controls.Add(top);

            buttonRefresh.Click += (s, e) => RefreshCameras();
            buttonAddDir.Click += (s, e) => AddSdkDir();
            buttonWindow.Click += (s, e) => PickWindow();
            buttonSer.Click += (s, e) => PickSer();
            buttonOpen.Click += (s, e) => OpenSelected();
            buttonClose.Click += (s, e) => CloseCamera();
            buttonStart.Click += (s, e) => Try(() => session.Start());
            buttonStop.Click += (s, e) => Try(() => session.Stop());
            buttonRecord.Click += (s, e) => ToggleRecord();
            checkDetect.CheckedChanged += (s, e) => OnDetectToggled();
            buttonDetectSettings.Click += (s, e) => EditDetectSettings();
            buttonDetectLog.Click += (s, e) => ToggleDetectLog();
            buttonRoi.Click += (s, e) => ApplyRoiFromFields();
            buttonRoiFull.Click += (s, e) => ApplyRoi(0, 0, 0, 0, (int)numBin.Value);
            checkRoiCentered.CheckedChanged += (s, e) => UpdateRoiFieldsEnabled();
            comboRoiPreset.SelectedIndexChanged += (s, e) => OnRoiPresetPicked();
            numBin.ValueChanged += (s, e) => { if (camera != null) FillRoiPresets(); }; // 既定のプリセットはビニング後の大きさ
            buttonPresetAdd.Click += (s, e) => AddRoiPreset();
            buttonRoiAuto.Click += (s, e) => AutoDetectImageArea();
            buttonPresetDel.Click += (s, e) => DeleteRoiPreset();
            // 中央基準のときは、幅・高さで Enter を押せばすぐ適用する
            numW.KeyDown += OnRoiSizeKeyDown;
            numH.KeyDown += OnRoiSizeKeyDown;
            checkSelectRoi.CheckedChanged += (s, e) => OnSelectRoiToggled();
            checkAim.CheckedChanged += (s, e) => { if (checkAim.Checked) checkSelectRoi.Checked = false; picture.Cursor = checkAim.Checked ? Cursors.Cross : Cursors.Default; };
            buttonAimCenter.Click += (s, e) => SetAimToCenter();
            numExposureMs.ValueChanged += (s, e) =>
            {
                SyncExposureSlider();
                SetControl(GcControl.ExposureUs, (double)numExposureMs.Value * 1000.0);
            };
            trackExposure.Scroll += (s, e) =>
            {
                double ms = ExposureSliderMin * Math.Pow(ExposureSliderMax / ExposureSliderMin, trackExposure.Value / 1000.0);
                numExposureMs.Value = Clamp(numExposureMs, (decimal)Math.Round(ms, 2));
            };
            numGain.ValueChanged += (s, e) => SetControl(GcControl.Gain, (double)numGain.Value);
            numUsb.ValueChanged += (s, e) => SetControl(GcControl.UsbTraffic, (double)numUsb.Value);
            numSpeed.ValueChanged += (s, e) => SetControl(GcControl.PlaySpeed, (double)numSpeed.Value);
            numFpsLimit.ValueChanged += (s, e) =>
            {
                if (camera == null || updatingUi) return;
                Try(() => session.SetFpsLimit((double)numFpsLimit.Value));
            };
            numPreviewFps.ValueChanged += (s, e) => previewIntervalMs = (int)(1000 / numPreviewFps.Value);
            statsTimer.Tick += (s, e) => UpdateStats();
            // U3: セットアップを閉じても映像源は閉じない（閉じるのは「閉じる」ボタンとアプリの終了）
            session.Opened += OnSessionOpened;
            session.Closing += OnSessionClosing;
            session.Changed += OnSessionChanged;
            Disposed += (s, e) =>
            {
                session.Opened -= OnSessionOpened;
                session.Closing -= OnSessionClosing;
                session.Changed -= OnSessionChanged;
                statsTimer.Stop();
                StopPreview();
            };

            picture.Paint += OnPicturePaint;
            picture.MouseDown += OnPictureMouseDown;
            picture.MouseMove += OnPictureMouseMove;
            picture.MouseUp += OnPictureMouseUp;

            labelStats.Text = role == VideoRole.Main
                ? "未接続。「ウィンドウ…」で SharpCap（試験では動画プレーヤー）のウィンドウを選び、「領域をドラッグで選ぶ」で画像の部分を指定します。"
                : "未接続。「カメラ一覧更新」で接続中のカメラを探します（SharpCap が使用中のカメラは選ばないでください）。";
            if (role == VideoRole.Main) numFpsLimit.Value = 30;
            FillRecent();
            // 配色はセットアップのウィンドウが DarkTheme.Apply でまとめて当てる
            UpdateButtons();
            if (session.IsOpen) OnSessionOpened(); // 映像源が既に開いていれば（別の画面から開いた場合）表示を始める
        }

        private bool providersShown;

        /// <summary>
        /// タブが見えているか。true でプレビューを始め、false で止める（統計の更新と目標の決め直しは 1 秒ごとに続ける）。
        /// 見えなくなるときは、途中の領域選択と照準点のクリックを取りやめる。
        /// </summary>
        public bool Active
        {
            get { return active; }
            set
            {
                if (active == value) return;
                active = value;
                if (active)
                {
                    if (!providersShown)
                    {
                        providersShown = true;
                        ShowProviders();
                        // 前回のカメラを選んでおく（見つからなければ接続の確認を出す）。表示の後に回す
                        if (!session.IsOpen) BeginInvoke(new Action(SelectLastCamera));
                    }
                    if (session.IsOpen) StartPreview();
                }
                else
                {
                    checkSelectRoi.Checked = false;
                    checkAim.Checked = false;
                    StopPreview();
                }
            }
        }

        /// <summary>タブの見出しに付ける短い名前。</summary>
        public string RoleTitle { get { return role == VideoRole.Main ? "メインカメラ" : "ガイドカメラ"; } }

        private string RoleName { get { return role == VideoRole.Main ? "メイン" : "ガイド"; } }

        // ---------------------------------------------------------------- 映像源の一覧と開閉

        /// <summary>一覧の 1 行（カメラ、または最近使った ID）。</summary>
        private class SourceItem
        {
            public string Id;
            public string Label;
            public bool IsCamera;
            public bool OpenedHere;
            public override string ToString() { return Label; }
        }

        private void FillRecent()
        {
            foreach (var id in session.Recent())
                comboCameras.Items.Add(new SourceItem { Id = id, Label = "最近: " + Describe(id), IsCamera = IsCameraId(id) });
            if (comboCameras.Items.Count > 0) comboCameras.SelectedIndex = 0;
        }

        private static bool IsCameraId(string id) { return VideoSession.IsCameraId(id); }

        private static string Describe(string id) { return VideoSession.Describe(id); }

        private void RefreshCameras()
        {
            Try(() =>
            {
                Cursor = Cursors.WaitCursor;
                try
                {
                    var list = GuideCamera.Enumerate();
                    comboCameras.Items.Clear();
                    foreach (var c in list)
                        comboCameras.Items.Add(new SourceItem { Id = c.Id, Label = c.ToString(), IsCamera = IsCameraId(c.Id), OpenedHere = c.OpenedHere });
                    int cameras = comboCameras.Items.Count;
                    FillRecent();
                    // 前回使ったカメラが一覧にあればそれを、無ければ先頭のカメラを選ぶ
                    int last = IndexOfCamera(LastCameraId(), cameras);
                    if (last >= 0) comboCameras.SelectedIndex = last;
                    else if (cameras > 0) comboCameras.SelectedIndex = 0;
                }
                finally { Cursor = Cursors.Default; }
                ShowProviders();
            });
        }

        /// <summary>前回この役割で使った映像源がカメラなら、その ID（ウィンドウ・SER・SIM なら null）。</summary>
        private string LastCameraId()
        {
            foreach (var id in session.Recent()) return IsCameraId(id) ? id : null;
            return null;
        }

        /// <summary>一覧の先頭 count 行（列挙したカメラ）から id の行を探す。</summary>
        private int IndexOfCamera(string id, int count)
        {
            if (id == null) return -1;
            for (int i = 0; i < count && i < comboCameras.Items.Count; i++)
            {
                var it = comboCameras.Items[i] as SourceItem;
                if (it != null && it.Id == id) return i;
            }
            return -1;
        }

        /// <summary>
        /// ページを最初に開いたとき：前回のカメラがあれば一覧を作り、それを選ぶ（開くのは「開く」を押したとき）。
        /// 見つからなければ USB の接続忘れの確認を出す（「再試行」で探し直す）。
        /// </summary>
        private void SelectLastCamera()
        {
            string lastId = LastCameraId();
            if (lastId == null || session.IsOpen) return;
            while (true)
            {
                RefreshCameras();
                if (IndexOfCamera(lastId, CameraCount()) >= 0) return;
                var r = MessageBox.Show(this,
                    string.Format("前回の{0}カメラが見つかりません。\n{1}\n\nUSB ケーブルが接続されているか確認してください。\n接続したら「再試行」を押してください。", RoleName, Describe(lastId)),
                    RoleName + "カメラ", MessageBoxButtons.RetryCancel, MessageBoxIcon.Warning);
                if (r != DialogResult.Retry) return;
            }
        }

        /// <summary>一覧のうち、列挙したカメラの行数（「最近:」の行を除く）。</summary>
        private int CameraCount()
        {
            int n = 0;
            foreach (var o in comboCameras.Items) { var it = o as SourceItem; if (it != null && !it.Label.StartsWith("最近: ")) n++; }
            return n;
        }

        private void ShowProviders()
        {
            Try(() =>
            {
                var parts = new List<string>();
                foreach (var p in GuideCamera.Providers())
                {
                    if (p.Vendor == "WIN" || p.Vendor == "SER") continue;
                    parts.Add(p.Loaded ? string.Format("{0} {1}（{2} 台）", p.Vendor, p.SdkVersion, p.CameraCount)
                        : p.Error == "未読み込み" ? string.Format("{0} 未確認", p.Vendor)
                        : string.Format("{0} なし", p.Vendor));
                }
                labelProviders.Text = "SDK: " + string.Join("  /  ", parts);
            });
        }

        private void AddSdkDir()
        {
            using (var dlg = new FolderBrowserDialog { Description = "qhyccd.dll などメーカー SDK の DLL があるフォルダ" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                Try(() => { GuideCamera.AddSdkSearchDir(dlg.SelectedPath); RefreshCameras(); });
            }
        }

        private void PickWindow()
        {
            string id;
            using (var dlg = new WindowPickerDialog()) { if (dlg.ShowDialog(this) != DialogResult.OK) return; id = dlg.SelectedId; }
            OpenSource(id, false);
        }

        private void PickSer()
        {
            using (var dlg = new OpenFileDialog { Filter = "SER ファイル (*.ser)|*.ser|すべてのファイル (*.*)|*.*", Title = "再生する SER ファイル" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                OpenSource(GuideCamera.SerFileId(dlg.FileName), false);
            }
        }

        private void OpenSelected()
        {
            var entry = comboCameras.SelectedItem as SourceItem;
            if (entry == null) { MessageBox.Show(this, "映像源を選んでください"); return; }
            if (entry.OpenedHere) { MessageBox.Show(this, "このカメラは既に開いています"); return; }
            OpenSource(entry.Id, entry.IsCamera);
        }

        private void OpenSource(string id, bool confirmCamera)
        {
            if (confirmCamera && MessageBox.Show(this, string.Format("{0} を開きます。\nSharpCap などが使用中のカメラではないことを確認してください。", Describe(id)),
                    RoleName + "映像", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            Try(() => session.Open(id)); // 開けたら OnSessionOpened が呼ばれる
            UpdateButtons();
            picture.Invalidate();
        }

        private void CloseCamera()
        {
            session.Close(); // 開いていれば OnSessionClosing が呼ばれる
            UpdateButtons();
        }

        /// <summary>映像源が開いた（この画面から、または他の画面から）。表示を合わせ、プレビューを始める。</summary>
        private void OnSessionOpened()
        {
            LoadControls();
            cpuPrev = Process.GetCurrentProcess().TotalProcessorTime;
            tPrev = clock.Elapsed.TotalMilliseconds;
            labelWarn.Text = session.Warning;
            if (active) StartPreview();
            statsTimer.Start();
            UpdateButtons();
            picture.Invalidate();
        }

        /// <summary>映像源を閉じる直前。カメラを解放する前にプレビューのスレッドを止める。</summary>
        private void OnSessionClosing()
        {
            statsTimer.Stop();
            StopPreview();
            hasShownDet = false;
            roiBeforeSelect = null; // 閉じるので ROI を元に戻さない
            dragging = false;
            checkSelectRoi.Checked = false;
            checkAim.Checked = false;
            labelWarn.Text = "";
        }

        /// <summary>ROI・照準点・検出・ログ・録画・警告が変わった。</summary>
        private void OnSessionChanged()
        {
            if (session.IsOpen)
            {
                updatingUi = true;
                try { LoadRoi(); checkDetect.Checked = session.DetectOn; } finally { updatingUi = false; }
                if (!session.DetectOn) hasShownDet = false;
                labelWarn.Text = session.Warning;
            }
            UpdateButtons();
            picture.Invalidate();
        }

        private void UpdateButtons()
        {
            bool open = camera != null;
            UpdateSideVisibility();
            if (role == VideoRole.Main)
            {
                // メインは SharpCap の画面の切り出しだけ。カメラは選ばない
                comboCameras.Visible = false; buttonOpen.Visible = false;
                buttonRefresh.Visible = false; buttonAddDir.Visible = false;
            }
            bool streaming = false, recording = false;
            if (open) { try { var st = camera.GetStats(); streaming = st.streaming != 0; recording = st.recording != 0; } catch { } }
            buttonOpen.Enabled = !open;
            buttonClose.Enabled = open;
            buttonStart.Enabled = open && !streaming;
            buttonStop.Enabled = open && streaming;
            buttonRecord.Enabled = open;
            buttonRecord.Text = recording ? "録画停止" : "録画…";
            checkDetect.Enabled = open;
            buttonDetectSettings.Enabled = open;
            buttonDetectLog.Enabled = open;
            buttonDetectLog.Text = session.DetectLogPath != null ? "ログ停止" : "検出ログ…";
            foreach (Control c in new Control[] { numW, numH, numBin, buttonRoi, buttonRoiFull, numFpsLimit, checkSelectRoi, checkAim, buttonAimCenter,
                checkRoiCentered, comboRoiPreset, buttonPresetAdd })
                DarkTheme.SetEnabled(c, open); // 数値欄は無効の代わりに読み取り専用（ダークモードで読めるように）
            UpdateRoiFieldsEnabled();
            // 映像源が対応していない制御項目は無効のままにする
            DarkTheme.SetEnabled(numExposureMs, open && session.Supports(GcControl.ExposureUs));
            DarkTheme.SetEnabled(numGain, open && session.Supports(GcControl.Gain));
            DarkTheme.SetEnabled(numUsb, open && session.Supports(GcControl.UsbTraffic));
            DarkTheme.SetEnabled(numSpeed, open && session.Supports(GcControl.PlaySpeed));
        }

        // ---------------------------------------------------------------- 設定

        private void LoadControls()
        {
            // 保存してあった設定は VideoSession.Open が映像源に設定済み。ここでは映像源の現在値を表示するだけ
            updatingUi = true;
            try
            {
                var caps = camera.Caps;
                numBin.Maximum = Math.Max(1, caps.maxBin);
                LoadRoi();
                FillRoiPresets();
                numFpsLimit.Value = Clamp(numFpsLimit, (decimal)settings.FpsLimit);
                LoadNumeric(GcControl.ExposureUs, numExposureMs, 0.001);
                LoadNumeric(GcControl.Gain, numGain, 1);
                LoadNumeric(GcControl.UsbTraffic, numUsb, 1);
                LoadNumeric(GcControl.PlaySpeed, numSpeed, 1);
                GcControlCaps bc;
                if (camera.TryGetControlCaps(GcControl.BitDepth, out bc)) comboBits.SelectedIndex = bc.value >= 16 ? 1 : 0;
                checkDetect.Checked = session.DetectOn;
                Text = string.Format("{0}映像 - {1}（{2}x{3}、{4}）", RoleName, camera.Model, caps.maxWidth, caps.maxHeight,
                    caps.isColor != 0 ? "カラー " + (GcBayer)caps.bayer : "モノクロ");
            }
            finally { updatingUi = false; }
        }

        /// <summary>VideoSession の ROI を数値欄に出す（呼ぶ側で updatingUi を立てる）。</summary>
        private void LoadRoi()
        {
            numX.Value = Clamp(numX, roiX); numY.Value = Clamp(numY, roiY); numW.Value = Clamp(numW, roiW); numH.Value = Clamp(numH, roiH);
            numBin.Value = Math.Min(numBin.Maximum, Math.Max(1, roiBin));
        }

        private void LoadNumeric(GcControl c, NumericUpDown n, double scale)
        {
            GcControlCaps cc;
            if (!camera.TryGetControlCaps(c, out cc)) return;
            n.Minimum = (decimal)(cc.minValue * scale);
            n.Maximum = (decimal)Math.Max(cc.maxValue * scale, cc.minValue * scale + 1);
            decimal v = (decimal)(cc.value * scale);
            n.Value = Math.Min(n.Maximum, Math.Max(n.Minimum, v));
        }

        private void SetControl(GcControl c, double value)
        {
            if (camera == null || updatingUi) return;
            Try(() => session.SetControl(c, value));
        }

        /// <summary>ROI を設定し、実際に設定された値（倍数に丸めた値）を表示して保存する（表示は OnSessionChanged）。</summary>
        private void ApplyRoi(int x, int y, int w, int h, int bin, bool save = true)
        {
            if (camera == null) return;
            Try(() => session.ApplyRoi(x, y, w, h, bin, save));
            picture.Invalidate();
        }

        /// <summary>「ROI 適用」: 中央基準なら幅と高さだけ使い、照準点（無ければ今の中心）を保つ。そうでなければ x, y もそのまま使う。</summary>
        private void ApplyRoiFromFields()
        {
            if (camera == null) return;
            if (checkRoiCentered.Checked)
            {
                Try(() => session.ApplyRoiCentered((int)numW.Value, (int)numH.Value, (int)numBin.Value));
                picture.Invalidate();
            }
            else ApplyRoi((int)numX.Value, (int)numY.Value, (int)numW.Value, (int)numH.Value, (int)numBin.Value);
        }

        private void OnRoiSizeKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter) return;
            e.Handled = e.SuppressKeyPress = true;
            // NumericUpDown は Enter だけでは Value を確定しないので、先に確定させる
            var n = (NumericUpDown)sender;
            decimal v;
            if (decimal.TryParse(n.Text, out v)) n.Value = Clamp(n, v);
            ApplyRoiFromFields();
        }

        /// <summary>メイン: SharpCap のウィンドウの中から、カメラの画像が写っている範囲を探して ROI にする。</summary>
        private void AutoDetectImageArea()
        {
            if (camera == null) return;
            checkSelectRoi.Checked = false;
            string msg = null;
            bool ok = false;
            var old = Cursor;
            Cursor = Cursors.WaitCursor;
            try { ok = session.AutoDetectImageArea(out msg); }
            catch (Exception ex) { msg = ex.Message; }
            finally { Cursor = old; }
            if (ok) MessageBox.Show(this, msg, RoleName + "映像", MessageBoxButtons.OK, MessageBoxIcon.Information);
            else labelWarn.Text = msg ?? "";
            picture.Invalidate();
        }

        private void UpdateRoiFieldsEnabled()
        {
            bool open = camera != null;
            DarkTheme.SetEnabled(numX, open && !checkRoiCentered.Checked);
            DarkTheme.SetEnabled(numY, open && !checkRoiCentered.Checked);
        }

        // ---- ROI のプリセット: センサーの大きさから決まる既定（全画面、3/4、1/2、1/3、1/4）と、利用者が登録した大きさ

        private sealed class RoiPreset
        {
            public string Text; public int W, H; public bool User;
            public override string ToString() { return Text; }
        }

        private bool fillingPresets;

        private void FillRoiPresets()
        {
            fillingPresets = true;
            try
            {
                comboRoiPreset.Items.Clear();
                comboRoiPreset.Items.Add(new RoiPreset { Text = "（選ぶ）" });
                if (camera != null)
                {
                    var caps = camera.Caps;
                    int bin = Math.Max(1, (int)numBin.Value);
                    int fw = caps.maxWidth / bin, fh = caps.maxHeight / bin;
                    comboRoiPreset.Items.Add(new RoiPreset { Text = string.Format("全画面 {0}x{1}", fw, fh), W = fw, H = fh });
                    foreach (var f in new[] { new[] { 3, 4 }, new[] { 1, 2 }, new[] { 1, 3 }, new[] { 1, 4 } })
                    {
                        int w = fw * f[0] / f[1] / 8 * 8, h = fh * f[0] / f[1] / 2 * 2;
                        comboRoiPreset.Items.Add(new RoiPreset { Text = string.Format("{0}/{1} {2}x{3}", f[0], f[1], w, h), W = w, H = h });
                    }
                    foreach (var z in settings.RoiPresets)
                        comboRoiPreset.Items.Add(new RoiPreset { Text = string.Format("★ {0}x{1}", z.Width, z.Height), W = z.Width, H = z.Height, User = true });
                }
                comboRoiPreset.SelectedIndex = 0;
            }
            finally { fillingPresets = false; }
            buttonPresetDel.Enabled = false;
        }

        private void OnRoiPresetPicked()
        {
            var p = comboRoiPreset.SelectedItem as RoiPreset;
            buttonPresetDel.Enabled = p != null && p.User;
            if (fillingPresets || camera == null || p == null || p.W <= 0) return;
            updatingUi = true;
            try { numW.Value = Clamp(numW, p.W); numH.Value = Clamp(numH, p.H); }
            finally { updatingUi = false; }
            // プリセットは常に中央基準（照準点を保つ）
            Try(() => session.ApplyRoiCentered(p.W, p.H, (int)numBin.Value));
            picture.Invalidate();
        }

        private void AddRoiPreset()
        {
            if (camera == null) return;
            var z = new Size((int)numW.Value, (int)numH.Value);
            if (z.Width <= 0 || z.Height <= 0 || settings.RoiPresets.Contains(z)) return;
            settings.RoiPresets.Add(z);
            session.Save();
            FillRoiPresets();
        }

        private void DeleteRoiPreset()
        {
            var p = comboRoiPreset.SelectedItem as RoiPreset;
            if (p == null || !p.User) return;
            settings.RoiPresets.Remove(new Size(p.W, p.H));
            session.Save();
            FillRoiPresets();
        }

        /// <summary>ROI を決めたときと取り込み元の大きさが違えば知らせる（FR-M4）。</summary>
        private void CheckSourceSize(int w, int h)
        {
            if (session.CheckSourceSize(w, h)) labelWarn.Text = session.Warning;
        }

        // ---------------------------------------------------------------- 領域選択と照準点

        private void OnSelectRoiToggled()
        {
            if (camera == null) return;
            if (checkSelectRoi.Checked)
            {
                checkAim.Checked = false;
                // 映像が無いと選べないので、止まっていれば取得を始める
                try { if (!session.IsStreaming) session.Start(); } catch (Exception ex) { labelWarn.Text = ex.Message; }
                // 全体を表示して選ばせる（ビニングはそのまま）
                roiBeforeSelect = new[] { roiX, roiY, roiW, roiH, roiBin };
                ApplyRoi(0, 0, 0, 0, roiBin, false);
                picture.Cursor = Cursors.Cross;
            }
            else
            {
                picture.Cursor = Cursors.Default;
                dragging = false;
                if (roiBeforeSelect != null)
                {
                    // ドラッグせずにやめたら元に戻す
                    var r = roiBeforeSelect;
                    roiBeforeSelect = null;
                    ApplyRoi(r[0], r[1], r[2], r[3], r[4], false);
                }
            }
        }

        private void OnPictureMouseDown(object sender, MouseEventArgs e)
        {
            if (camera == null || e.Button != MouseButtons.Left) return;
            if (checkSelectRoi.Checked)
            {
                dragging = true;
                dragStart = dragNow = e.Location;
            }
            else if (checkAim.Checked)
            {
                PointF p;
                if (!ClientToImage(e.Location, out p)) return;
                Try(() => session.SetAim((roiX + p.X) * roiBin, (roiY + p.Y) * roiBin));
                checkAim.Checked = false;
                picture.Invalidate();
            }
        }

        private void OnPictureMouseMove(object sender, MouseEventArgs e)
        {
            if (!dragging) return;
            dragNow = e.Location;
            picture.Invalidate();
        }

        private void OnPictureMouseUp(object sender, MouseEventArgs e)
        {
            if (!dragging) return;
            dragging = false;
            PointF a, b;
            ClientToImage(dragStart, out a);
            ClientToImage(e.Location, out b);
            int x0 = (int)Math.Floor(Math.Min(a.X, b.X)), y0 = (int)Math.Floor(Math.Min(a.Y, b.Y));
            int x1 = (int)Math.Ceiling(Math.Max(a.X, b.X)), y1 = (int)Math.Ceiling(Math.Max(a.Y, b.Y));
            if (x1 - x0 < 8 || y1 - y0 < 8) { picture.Invalidate(); return; } // 小さすぎる（クリックだけ）は無視
            roiBeforeSelect = null; // 選んだので元に戻さない
            // 選択中は ROI が全体なので、画像座標 = ROI 座標（ビニング後）
            ApplyRoi(roiX + x0, roiY + y0, x1 - x0, y1 - y0, roiBin);
            checkSelectRoi.Checked = false;
        }

        private void SetAimToCenter()
        {
            if (camera == null) return;
            Try(() => session.SetAimToCenter());
            picture.Invalidate();
        }

        /// <summary>PictureBox（Zoom 表示）の座標を、表示中の画像の画素座標にする。画像の外なら false（値は端に寄せる）。</summary>
        private bool ClientToImage(Point c, out PointF p)
        {
            p = PointF.Empty;
            float scale; PointF off;
            if (!ImageTransform(out scale, out off)) return false;
            float x = (c.X - off.X) / scale, y = (c.Y - off.Y) / scale;
            bool inside = x >= 0 && y >= 0 && x < imageSize.Width && y < imageSize.Height;
            p = new PointF(Math.Max(0, Math.Min(imageSize.Width, x)), Math.Max(0, Math.Min(imageSize.Height, y)));
            return inside;
        }

        private bool ImageTransform(out float scale, out PointF offset)
        {
            scale = 1; offset = PointF.Empty;
            if (imageSize.Width <= 0 || imageSize.Height <= 0) return false;
            var cs = picture.ClientSize;
            scale = Math.Min((float)cs.Width / imageSize.Width, (float)cs.Height / imageSize.Height);
            if (scale <= 0) return false;
            offset = new PointF((cs.Width - imageSize.Width * scale) / 2, (cs.Height - imageSize.Height * scale) / 2);
            return true;
        }

        private void OnPicturePaint(object sender, PaintEventArgs e)
        {
            if (camera == null) return;
            float scale; PointF off;
            if (!ImageTransform(out scale, out off)) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            // 画像の中心（メインでは補正の目標の既定値）
            float cx = off.X + imageSize.Width * scale / 2, cy = off.Y + imageSize.Height * scale / 2;
            using (var pen = new Pen(Color.FromArgb(110, Color.DeepSkyBlue), 1) { DashStyle = DashStyle.Dash })
            {
                g.DrawLine(pen, cx - 12, cy, cx + 12, cy);
                g.DrawLine(pen, cx, cy - 12, cx, cy + 12);
            }

            // 照準点（全画面座標 → 表示中の ROI の画素 → 画面）
            if (settings.HasAim && !checkSelectRoi.Checked)
            {
                float ix = (float)(settings.AimX / roiBin - roiX), iy = (float)(settings.AimY / roiBin - roiY);
                float ax = off.X + ix * scale, ay = off.Y + iy * scale;
                using (var pen = new Pen(Color.Lime, 1.5f))
                {
                    g.DrawEllipse(pen, ax - 10, ay - 10, 20, 20);
                    g.DrawLine(pen, ax - 18, ay, ax - 4, ay); g.DrawLine(pen, ax + 4, ay, ax + 18, ay);
                    g.DrawLine(pen, ax, ay - 18, ax, ay - 4); g.DrawLine(pen, ax, ay + 4, ax, ay + 18);
                }
                bool outside = ix < 0 || iy < 0 || ix >= imageSize.Width || iy >= imageSize.Height;
                using (var br = new SolidBrush(Color.Lime))
                    g.DrawString(string.Format("照準 ({0:0.0}, {1:0.0}){2}", settings.AimX, settings.AimY, outside ? " 表示範囲の外" : ""),
                        Font, br, off.X + 4, off.Y + 4);
            }

            if (hasShownDet && !checkSelectRoi.Checked) DrawDetection(g, scale, off);

            if (dragging)
            {
                var r = Rectangle.FromLTRB(Math.Min(dragStart.X, dragNow.X), Math.Min(dragStart.Y, dragNow.Y),
                    Math.Max(dragStart.X, dragNow.X), Math.Max(dragStart.Y, dragNow.Y));
                using (var pen = new Pen(Color.Yellow, 1.5f) { DashStyle = DashStyle.Dash }) g.DrawRectangle(pen, r);
                PointF a, b;
                ClientToImage(dragStart, out a); ClientToImage(dragNow, out b);
                using (var br = new SolidBrush(Color.Yellow))
                    g.DrawString(string.Format("{0:0} x {1:0}", Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y)), Font, br, r.Right + 4, r.Bottom + 2);
            }
            else if (checkSelectRoi.Checked)
            {
                using (var br = new SolidBrush(Color.Yellow))
                    g.DrawString("取り込む領域をドラッグしてください（ボタンをもう一度押すとやめます）", Font, br, off.X + 4, off.Y + 4);
            }
        }

        /// <summary>補正の目標（全画面座標）。照準点があればそれ、メインで照準点が無ければ表示中の ROI の中心。</summary>
        private bool GetTarget(out double tx, out double ty) { return session.GetTarget(out tx, out ty); }

        private readonly StableValue<GcDetStatus> statusHold = new StableValue<GcDetStatus>(0.5);

        /// <summary>検出結果の重ね表示（FR-V2）: 外接矩形、重心、目標からの誤差ベクトル、数値。</summary>
        private void DrawDetection(Graphics g, float scale, PointF off)
        {
            var d = shownDet;
            if (d.frameWidth != imageSize.Width || d.frameHeight != imageSize.Height) return; // ROI を変えた直後
            var status = d.Status;
            bool hasBlob = d.area > 0;
            Color c = status == GcDetStatus.Ok ? Color.Orange : status == GcDetStatus.Low ? Color.Yellow : Color.Gray;
            float px = off.X + (float)d.x * scale, py = off.Y + (float)d.y * scale;
            if (hasBlob)
            {
                using (var pen = new Pen(c, 1.5f) { DashStyle = status == GcDetStatus.Ok ? DashStyle.Solid : DashStyle.Dash })
                {
                    var r = new RectangleF(off.X + d.bboxX * scale - 3, off.Y + d.bboxY * scale - 3, d.bboxW * scale + 6, d.bboxH * scale + 6);
                    g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
                    g.DrawLine(pen, px - 6, py, px + 6, py);
                    g.DrawLine(pen, px, py - 6, px, py + 6);
                }
            }
            string err = "";
            double tx, ty;
            if (status != GcDetStatus.None && GetTarget(out tx, out ty))
            {
                float ax = off.X + (float)(tx / roiBin - roiX) * scale, ay = off.Y + (float)(ty / roiBin - roiY) * scale;
                using (var pen = new Pen(c, 2f) { EndCap = LineCap.ArrowAnchor })
                    g.DrawLine(pen, ax, ay, px, py);
                err = string.Format("  誤差 ({0:+0.0;-0.0}, {1:+0.0;-0.0}) px", d.fullX - tx, d.fullY - ty);
            }
            // 下の文字は 1 行で必要なことだけ。状態は 0.5 秒続いたときだけ切り替える（OK と見失いの往復でちらつかないように）
            var shownStatus = statusHold.Update(status);
            Color tc = shownStatus == GcDetStatus.Ok ? Color.Orange : shownStatus == GcDetStatus.Low ? Color.Khaki : Color.Silver;
            string text = shownStatus == GcDetStatus.None
                ? "見失い"
                : string.Format("{0}  信頼度 {1:0.00}  面積 {2}{3}",
                    shownStatus == GcDetStatus.Ok ? "検出" : shownStatus == GcDetStatus.Low ? "低信頼" : "不採用",
                    d.confidence, d.area, status == GcDetStatus.None ? "" : err);
            using (var bg = new SolidBrush(Color.FromArgb(150, Color.Black)))
            using (var br = new SolidBrush(tc))
            {
                var size = g.MeasureString(text, Font);
                float ty2 = off.Y + imageSize.Height * scale - size.Height - 4;
                g.FillRectangle(bg, off.X + 2, ty2 - 1, size.Width + 4, size.Height + 2);
                g.DrawString(text, Font, br, off.X + 4, ty2);
            }
        }

        // ---------------------------------------------------------------- 検出（Phase 3）

        private void OnDetectToggled()
        {
            if (camera == null || updatingUi) return;
            bool on = checkDetect.Checked;
            Try(() => session.DetectOn = on);
        }

        private void EditDetectSettings()
        {
            if (camera == null) return;
            using (var dlg = new DetectSettingsDialog(RoleName, session.DetectParams, session.DefaultDetectParams,
                session.IsStreaming ? session.SuggestDetectParams : (DetectSuggester)null))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                Try(() => session.SetDetectParams(dlg.Result));
            }
        }

        private void ToggleDetectLog()
        {
            if (camera == null) return;
            if (session.DetectLogPath != null) { session.StopDetectLog(); return; }
            string dir = VideoSession.LogDir;
            Directory.CreateDirectory(dir);
            using (var dlg = new SaveFileDialog
            {
                Filter = "CSV ファイル (*.csv)|*.csv",
                InitialDirectory = dir,
                FileName = session.DefaultDetectLogName,
                Title = "検出ログ",
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                Try(() => session.StartDetectLog(dlg.FileName));
            }
        }

        public VideoRole Role { get { return role; } }

        // ---------------------------------------------------------------- 録画

        private void ToggleRecord()
        {
            if (camera == null) return;
            Try(() =>
            {
                if (session.IsRecording)
                {
                    session.StopRecord();
                }
                else
                {
                    string dir = VideoSession.RecordDir;
                    Directory.CreateDirectory(dir);
                    using (var dlg = new SaveFileDialog
                    {
                        Filter = "SER ファイル (*.ser)|*.ser",
                        InitialDirectory = dir,
                        FileName = session.DefaultRecordName,
                        Title = "録画ファイル",
                    })
                    {
                        if (dlg.ShowDialog(this) != DialogResult.OK) return;
                        session.StartRecord(dlg.FileName);
                    }
                }
            });
            UpdateButtons();
        }

        // ---------------------------------------------------------------- プレビュー

        private void StartPreview()
        {
            if (previewThread != null) return;
            previewRun = true;
            previewThread = new Thread(PreviewLoop) { IsBackground = true, Name = "VideoPreview" };
            previewThread.Start();
        }

        private void StopPreview()
        {
            previewRun = false;
            if (previewThread != null) { previewThread.Join(1000); previewThread = null; }
        }

        private void PreviewLoop()
        {
            byte[] buf = null;
            long lastNo = 0;
            var cam = camera;
            while (previewRun)
            {
                var t0 = Stopwatch.GetTimestamp();
                GcFrameInfo f;
                bool got;
                try { got = cam.GetFrame(ref buf, out f, lastNo, 500); }
                catch (ObjectDisposedException) { return; }
                catch (Exception) { Thread.Sleep(200); continue; }
                if (!got) continue;
                lastNo = f.frameNo;
                double lat = Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency - f.qpcMs;
                lock (latencyLock) { latencySum += lat; latencyMax = Math.Max(latencyMax, lat); latencyCount++; }

                // このフレーム（か、その間に届いたもっと新しいフレーム）の検出結果。フレームと同時に公開されるので、検出中なら必ずある
                GcDetection det;
                bool hasDet = false;
                try { hasDet = cam.GetDetection(out det, f.frameNo - 1, 0); }
                catch (Exception) { det = new GcDetection(); }

                var bmp = ToBitmap(buf, f, DisplayStretch.For(role));
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        var old = picture.Image;
                        imageSize = bmp.Size;
                        picture.Image = bmp;
                        shownDet = det;
                        hasShownDet = hasDet && checkDetect.Checked;
                        if (old != null) old.Dispose();
                    }));
                }
                catch (InvalidOperationException) { bmp.Dispose(); return; } // 画面が閉じられた

                // 表示 fps を抑える
                int spent = (int)((Stopwatch.GetTimestamp() - t0) * 1000 / Stopwatch.Frequency);
                int wait = previewIntervalMs - spent;
                if (wait > 0) Thread.Sleep(wait);
            }
        }

        private static readonly ColorPalette GrayPalette = CreateGrayPalette();

        private static ColorPalette CreateGrayPalette()
        {
            using (var b = new Bitmap(1, 1, PixelFormat.Format8bppIndexed))
            {
                var p = b.Palette;
                for (int i = 0; i < 256; i++) p.Entries[i] = Color.FromArgb(i, i, i);
                return p;
            }
        }

        /// <summary>8bit 1 チャンネル（RAW はデベイヤーせず濃淡で表示）を Bitmap にする。</summary>
        private static Bitmap ToBitmap(byte[] buf, GcFrameInfo f, DisplayStretch stretch)
        {
            var bmp = new Bitmap(f.width, f.height, PixelFormat.Format8bppIndexed);
            bmp.Palette = GrayPalette;
            var gray = new byte[f.width * f.height];
            FrameConvert.ToGray8(buf, f, gray, stretch);
            var data = bmp.LockBits(new Rectangle(0, 0, f.width, f.height), ImageLockMode.WriteOnly, PixelFormat.Format8bppIndexed);
            try
            {
                for (int y = 0; y < f.height; y++)
                    Marshal.Copy(gray, y * f.width, data.Scan0 + y * data.Stride, f.width);
            }
            finally { bmp.UnlockBits(data); }
            return bmp;
        }

        // ---------------------------------------------------------------- 統計

        private void UpdateStats()
        {
            if (camera == null) return;
            try
            {
                var st = camera.GetStats();
                double t = clock.Elapsed.TotalMilliseconds;
                var cpu = Process.GetCurrentProcess().TotalProcessorTime;
                double cpuPct = (cpu - cpuPrev).TotalMilliseconds / Math.Max(1, t - tPrev) / Environment.ProcessorCount * 100;
                cpuPrev = cpu; tPrev = t;
                double avg, max;
                lock (latencyLock)
                {
                    avg = latencyCount > 0 ? latencySum / latencyCount : 0;
                    max = latencyMax;
                    latencySum = 0; latencyMax = 0; latencyCount = 0;
                }
                labelFpsNow.Text = st.streaming != 0 ? st.fps.ToString("0.0") + " fps" : "停止中";
                string src = camera.IsWindowSource ?string.Format("  ウィンドウ {0}x{1}", st.sourceWidth, st.sourceHeight) : "";
                string rec = st.recording != 0 || st.framesRecorded > 0
                    ? string.Format("  録画{0} {1} 枚（落ち {2}）", st.recording != 0 ? "中" : "済", st.framesRecorded, st.recordDropped) : "";
                labelStats.Text = string.Format(
                    "{0}  取得 {1:0.0} fps（上限 {2}）  取得数 {3}  上書き {4}  SDK落ち {5}  エラー {6}  SDK {7:0.0} ms\r\n" +
                    "遅延 平均 {8:0.0} 最大 {9:0.0} ms{10}  本アプリ CPU {11:0.0}%（{12} コア換算）\r\n" +
                    "ROI {13},{14} {15}x{16} bin{17}{18}",
                    st.streaming != 0 ? "取得中" : "停止中", st.fps, st.fpsLimit > 0 ? st.fpsLimit.ToString("0") : "なし",
                    st.framesCaptured, st.framesSkipped, st.sdkDropped < 0 ? "-" : st.sdkDropped.ToString(), st.errors,
                    st.avgSdkMs, avg, max, camera.IsWindowSource ? "（画面表示から）" : "", cpuPct, Environment.ProcessorCount,
                    roiX, roiY, roiW, roiH, roiBin, src + rec) + "\r\n" + session.TakeDetectStatsLine();
                session.UpdateTarget();
                if (camera.IsWindowSource && st.sourceWidth > 0) CheckSourceSize(st.sourceWidth, st.sourceHeight);
                // 録画が止まった（書き込みエラーなど）ときのボタン表示
                if ((st.recording != 0) != (buttonRecord.Text == "録画停止")) UpdateButtons();
            }
            catch (Exception ex)
            {
                labelStats.Text = ex.Message;
            }
        }

        // ---------------------------------------------------------------- 部品

        private void Try(Action a)
        {
            try { a(); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, RoleName + "映像", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        private static decimal Clamp(NumericUpDown n, decimal v) { return Math.Min(n.Maximum, Math.Max(n.Minimum, v)); }

        // ---------------------------------------------------------------- 右パネル（SharpCap 風: 折りたたみグループ）

        private Control secExposure, rowSpeed, rowBin, rowBits;
        private readonly Label labelFpsNow = new Label { Text = "-", Width = 90, Margin = new Padding(0, 7, 0, 0) };
        private readonly ComboBox comboBits = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };

        /// <summary>映像源に関係しない項目を隠す。メイン（SharpCap の画面の切り出し）とウィンドウ・SER では露出などが無い。</summary>
        private void UpdateSideVisibility()
        {
            if (secExposure == null) return;
            bool open = camera != null;
            bool window = role == VideoRole.Main || (open && camera.IsWindowSource);
            secExposure.Visible = !window;
            rowBin.Visible = !window;
            buttonRoiAuto.Visible = window;
            rowSpeed.Visible = open && session.Supports(GcControl.PlaySpeed);
            rowBits.Visible = open && session.Supports(GcControl.BitDepth);
            if (!open) labelFpsNow.Text = "-";
        }

        private const double ExposureSliderMin = 0.01;   // ms
        private const double ExposureSliderMax = 10000;  // ms

        private void SyncExposureSlider()
        {
            double ms = Math.Max(ExposureSliderMin, Math.Min(ExposureSliderMax, (double)numExposureMs.Value));
            int v = (int)Math.Round(1000.0 * Math.Log(ms / ExposureSliderMin) / Math.Log(ExposureSliderMax / ExposureSliderMin));
            trackExposure.Value = Math.Max(0, Math.Min(1000, v));
        }

        private Control BuildSidePanel()
        {
            const int W = 322;
            var side = new Panel { Dock = DockStyle.Right, Width = 344, AutoScroll = true, Padding = new Padding(4) };
            var col = new FlowLayoutPanel
            {
                Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.TopDown, WrapContents = false,
            };

            // ストレッチ（ガイドだけ。表示だけで、検出・録画は生のデータ）。いちばんよく触るので先頭に置く
            var stretch = DisplayStretch.For(role);
            if (stretch != null)
            {
                var hsc = new HistogramStretchControl(stretch) { Width = W - 12 };
                hsc.UserChanged += () => session.SaveStretch();
                col.Controls.Add(Section("ヒストグラムストレッチ（表示のみ）", hsc, W, true));
            }

            // 露出（対数スライダー + 数値）
            SyncExposureSlider();
            var exposure = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            exposure.Controls.Add(Row("露出 ms", numExposureMs));
            exposure.Controls.Add(trackExposure);
            exposure.Controls.Add(Row("ゲイン", numGain));
            exposure.Controls.Add(Row("USB 転送", numUsb));
            secExposure = Section("露出とゲイン", exposure, W, true);
            col.Controls.Add(secExposure);

            // フレームレート
            var rate = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            rate.Controls.Add(Row("実測 fps", labelFpsNow));
            rate.Controls.Add(Row("取得上限 fps", numFpsLimit));
            rate.Controls.Add(Row("表示 fps", numPreviewFps));
            rowSpeed = Row("再生速度", numSpeed);
            rate.Controls.Add(rowSpeed);
            col.Controls.Add(Section("フレームレート", rate, W, true));

            // ROI（幅と高さを先に。既定は照準点を中心に保ったまま大きさだけ変える）
            var roi = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            var presetRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            presetRow.Controls.Add(new Label { Text = "プリセット", Width = 96, Margin = new Padding(6, 7, 0, 0) });
            presetRow.Controls.Add(comboRoiPreset);
            presetRow.Controls.Add(buttonPresetAdd);
            presetRow.Controls.Add(buttonPresetDel);
            roi.Controls.Add(presetRow);
            roi.Controls.Add(Row("幅", numW));
            roi.Controls.Add(Row("高さ", numH));
            roi.Controls.Add(Row("", checkRoiCentered));
            roi.Controls.Add(Row("x", numX));
            roi.Controls.Add(Row("y", numY));
            rowBin = Row("bin", numBin);
            roi.Controls.Add(rowBin);
            comboBits.Items.AddRange(new object[] { "8 bit", "16 bit" });
            comboBits.SelectedIndexChanged += (s, e) => SetControl(GcControl.BitDepth, comboBits.SelectedIndex == 1 ? 16 : 8);
            rowBits = Row("ビット深度", comboBits);
            roi.Controls.Add(rowBits);
            var roiButtons = new FlowLayoutPanel { Width = W - 12, AutoSize = true, WrapContents = true };
            roiButtons.Controls.AddRange(new Control[] { buttonRoi, buttonRoiFull, buttonRoiAuto, checkSelectRoi, checkAim, buttonAimCenter });
            roi.Controls.Add(roiButtons);
            col.Controls.Add(Section("ROI（切り出し）", roi, W, true));

            side.Controls.Add(col);
            return side;
        }

        private static Control Row(string caption, Control c)
        {
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            row.Controls.Add(new Label { Text = caption, Width = 96, Margin = new Padding(6, 7, 0, 0) });
            row.Controls.Add(c);
            return row;
        }

        // 見出しをクリックすると中身を開閉する
        private static Control Section(string title, Control content, int width, bool expanded)
        {
            var box = new FlowLayoutPanel
            {
                AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0, 0, 0, 6),
            };
            var head = new Button
            {
                Width = width, Height = 26, TextAlign = ContentAlignment.MiddleLeft, FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0, 0, 0, 2), Cursor = Cursors.Hand,
            };
            Action refresh = () => head.Text = (content.Visible ? "▼ " : "▶ ") + title;
            content.Visible = expanded;
            content.Margin = new Padding(6, 0, 0, 0);
            head.Click += (s, e) => { content.Visible = !content.Visible; refresh(); };
            refresh();
            box.Controls.Add(head);
            box.Controls.Add(content);
            return box;
        }

        private static NumericUpDown Num(decimal min, decimal max, decimal value, int decimals = 0)
        {
            return new NumericUpDown { Minimum = min, Maximum = max, Value = value, DecimalPlaces = decimals, Width = 70 };
        }

        private static Label Cap(string text)
        {
            return new Label { Text = text, AutoSize = true, Margin = new Padding(6, 7, 0, 0) };
        }

        private static CheckBox ToggleButton(string text, int width)
        {
            return new CheckBox { Text = text, Appearance = Appearance.Button, Width = width, TextAlign = ContentAlignment.MiddleCenter, Enabled = false };
        }

        private class DoubleBufferedPictureBox : PictureBox
        {
            public DoubleBufferedPictureBox() { DoubleBuffered = true; }
        }
    }
}
