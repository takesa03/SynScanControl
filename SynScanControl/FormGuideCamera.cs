using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace SynScanControl
{
    /// <summary>映像入力の役割。設定の「最近使った映像源」と表示の既定値を分ける。</summary>
    public enum VideoRole { Guide, Main }

    /// <summary>
    /// 映像入力画面（Phase 1 のガイドカメラ画面を Phase 2 で拡張）。新しい C API（gc_*）で映像源を ID 指定で開く。
    /// ・映像源: カメラ（メーカーを問わず一覧から明示的に選ぶ）、ウィンドウ取り込み（SharpCap のプレビュー、動画プレーヤー）、SER ファイル再生。
    /// ・プレビュー上のドラッグで取り込み領域（ROI）を選び（FR-M2）、クリックで照準点を決める（FR-V7）。
    /// ・映像源ごとに ROI、照準点、fps 上限、露出などを保存し、次に開いたときに戻す（FR-C7）。
    /// ・SER に録画できる（FR-L2）。
    /// ・プレビューは別スレッドで最新フレームだけを読み、表示 fps を抑える（既定 10 fps）。
    /// 画面はコードだけで組み立てている（デザイナーは使わない）。
    /// </summary>
    public class FormGuideCamera : Form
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

        private readonly NumericUpDown numExposureMs = Num(0.01m, 10000, 20, 2);
        private readonly NumericUpDown numGain = Num(0, 10000, 0);
        private readonly NumericUpDown numUsb = Num(0, 1000, 0);
        private readonly NumericUpDown numSpeed = Num(0.05m, 20, 1, 2);
        private readonly NumericUpDown numFpsLimit = Num(0, 1000, 30);
        private readonly NumericUpDown numPreviewFps = Num(1, 60, 10);

        private readonly Button buttonStart = new Button { Text = "取得開始", Width = 80, Enabled = false };
        private readonly Button buttonStop = new Button { Text = "取得停止", Width = 80, Enabled = false };
        private readonly Button buttonRecord = new Button { Text = "録画…", Width = 70, Enabled = false };

        private readonly PictureBox picture = new DoubleBufferedPictureBox
        {
            SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black, Dock = DockStyle.Fill,
        };
        private readonly Label labelStats = new Label { Dock = DockStyle.Bottom, Height = 52, Font = new Font("Consolas", 9) };
        private readonly System.Windows.Forms.Timer statsTimer = new System.Windows.Forms.Timer { Interval = 1000 };

        private GuideCamera camera;
        private VideoSourceSettings settings = new VideoSourceSettings();
        private Thread previewThread;
        private volatile bool previewRun;
        private volatile int previewIntervalMs = 100;
        private bool updatingUi;
        private readonly HashSet<GcControl> supported = new HashSet<GcControl>();

        // 表示中フレームの ROI（オーバーレイの座標変換用。UI スレッドだけで使う）
        private int roiX, roiY, roiW, roiH, roiBin = 1;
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

        public FormGuideCamera() : this(VideoRole.Guide) { }

        public FormGuideCamera(VideoRole role)
        {
            this.role = role;
            Text = RoleName + "映像";
            ClientSize = new Size(1120, 760);
            StartPosition = FormStartPosition.CenterScreen;

            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(6), WrapContents = true };
            top.Controls.AddRange(new Control[] {
                comboCameras, buttonOpen, buttonClose, buttonRefresh, buttonAddDir, buttonWindow, buttonSer,
                Cap("ROI x"), numX, Cap("y"), numY, Cap("幅"), numW, Cap("高さ"), numH, Cap("bin"), numBin,
                buttonRoi, buttonRoiFull, checkSelectRoi, checkAim, buttonAimCenter,
                Cap("露出 ms"), numExposureMs, Cap("ゲイン"), numGain, Cap("USB"), numUsb, Cap("再生速度"), numSpeed,
                Cap("取得上限 fps"), numFpsLimit, Cap("表示 fps"), numPreviewFps, buttonStart, buttonStop, buttonRecord,
            });
            top.SetFlowBreak(buttonSer, true);
            top.SetFlowBreak(buttonAimCenter, true);
            var info = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 0, 0, 2) };
            info.Controls.Add(labelProviders);
            info.Controls.Add(labelWarn);
            info.SetFlowBreak(labelProviders, true);
            Controls.Add(picture);
            Controls.Add(labelStats);
            Controls.Add(info);
            Controls.Add(top);

            buttonRefresh.Click += (s, e) => RefreshCameras();
            buttonAddDir.Click += (s, e) => AddSdkDir();
            buttonWindow.Click += (s, e) => PickWindow();
            buttonSer.Click += (s, e) => PickSer();
            buttonOpen.Click += (s, e) => OpenSelected();
            buttonClose.Click += (s, e) => CloseCamera();
            buttonStart.Click += (s, e) => Try(() => { camera.Start(); UpdateButtons(); });
            buttonStop.Click += (s, e) => Try(() => { camera.Stop(); UpdateButtons(); });
            buttonRecord.Click += (s, e) => ToggleRecord();
            buttonRoi.Click += (s, e) => ApplyRoi((int)numX.Value, (int)numY.Value, (int)numW.Value, (int)numH.Value, (int)numBin.Value);
            buttonRoiFull.Click += (s, e) => ApplyRoi(0, 0, 0, 0, (int)numBin.Value);
            checkSelectRoi.CheckedChanged += (s, e) => OnSelectRoiToggled();
            checkAim.CheckedChanged += (s, e) => { if (checkAim.Checked) checkSelectRoi.Checked = false; picture.Cursor = checkAim.Checked ? Cursors.Cross : Cursors.Default; };
            buttonAimCenter.Click += (s, e) => SetAimToCenter();
            numExposureMs.ValueChanged += (s, e) => SetControl(GcControl.ExposureUs, (double)numExposureMs.Value * 1000.0);
            numGain.ValueChanged += (s, e) => SetControl(GcControl.Gain, (double)numGain.Value);
            numUsb.ValueChanged += (s, e) => SetControl(GcControl.UsbTraffic, (double)numUsb.Value);
            numSpeed.ValueChanged += (s, e) => SetControl(GcControl.PlaySpeed, (double)numSpeed.Value);
            numFpsLimit.ValueChanged += (s, e) =>
            {
                if (camera == null || updatingUi) return;
                Try(() => camera.SetFpsLimit((double)numFpsLimit.Value));
                settings.FpsLimit = (double)numFpsLimit.Value;
                SaveSettings();
            };
            numPreviewFps.ValueChanged += (s, e) => previewIntervalMs = (int)(1000 / numPreviewFps.Value);
            statsTimer.Tick += (s, e) => UpdateStats();
            FormClosing += (s, e) => CloseCamera();

            picture.Paint += OnPicturePaint;
            picture.MouseDown += OnPictureMouseDown;
            picture.MouseMove += OnPictureMouseMove;
            picture.MouseUp += OnPictureMouseUp;

            labelStats.Text = role == VideoRole.Main
                ? "未接続。「ウィンドウ…」で SharpCap（試験では動画プレーヤー）のウィンドウを選び、「領域をドラッグで選ぶ」で画像の部分を指定します。"
                : "未接続。「カメラ一覧更新」で接続中のカメラを探します（SharpCap が使用中のカメラは選ばないでください）。";
            if (role == VideoRole.Main) numFpsLimit.Value = 30;
            FillRecent();
            UpdateButtons();
            Shown += (s, e) => ShowProviders();
        }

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
            foreach (var id in VideoSourceSettings.Recent(role.ToString()))
                comboCameras.Items.Add(new SourceItem { Id = id, Label = "最近: " + Describe(id), IsCamera = IsCameraId(id) });
            if (comboCameras.Items.Count > 0) comboCameras.SelectedIndex = 0;
        }

        private static bool IsCameraId(string id)
        {
            return !(id.StartsWith("WIN:") || id.StartsWith("SER:") || id.StartsWith("SIM:"));
        }

        private static string Describe(string id)
        {
            if (id.StartsWith("WIN:title=")) return "ウィンドウ「" + id.Substring(10) + "」";
            if (id.StartsWith("WIN:")) return "ウィンドウ " + id.Substring(4);
            if (id.StartsWith("SER:")) return "SER " + Path.GetFileName(id.Substring(4));
            return id;
        }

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
                    if (cameras > 0) comboCameras.SelectedIndex = 0;
                }
                finally { Cursor = Cursors.Default; }
                ShowProviders();
            });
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
            CloseCamera();
            Try(() =>
            {
                camera = new GuideCamera(id);
                settings = VideoSourceSettings.Get(id);
                LoadControls();
                ApplySavedSettings();
                cpuPrev = Process.GetCurrentProcess().TotalProcessorTime;
                tPrev = clock.Elapsed.TotalMilliseconds;
                StartPreview();
                statsTimer.Start();
                VideoSourceSettings.AddRecent(role.ToString(), id);
            });
            UpdateButtons();
            picture.Invalidate();
        }

        private void CloseCamera()
        {
            statsTimer.Stop();
            StopPreview();
            if (camera != null)
            {
                try { camera.Dispose(); } catch { }
                camera = null;
            }
            checkSelectRoi.Checked = false;
            checkAim.Checked = false;
            labelWarn.Text = "";
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            bool open = camera != null;
            bool streaming = false, recording = false;
            if (open) { try { var st = camera.GetStats(); streaming = st.streaming != 0; recording = st.recording != 0; } catch { } }
            buttonOpen.Enabled = !open;
            buttonClose.Enabled = open;
            buttonStart.Enabled = open && !streaming;
            buttonStop.Enabled = open && streaming;
            buttonRecord.Enabled = open;
            buttonRecord.Text = recording ? "録画停止" : "録画…";
            foreach (Control c in new Control[] { numX, numY, numW, numH, numBin, buttonRoi, buttonRoiFull, numFpsLimit, checkSelectRoi, checkAim, buttonAimCenter })
                c.Enabled = open;
            // 映像源が対応していない制御項目は無効のままにする
            numExposureMs.Enabled = open && supported.Contains(GcControl.ExposureUs);
            numGain.Enabled = open && supported.Contains(GcControl.Gain);
            numUsb.Enabled = open && supported.Contains(GcControl.UsbTraffic);
            numSpeed.Enabled = open && supported.Contains(GcControl.PlaySpeed);
        }

        // ---------------------------------------------------------------- 設定

        private void LoadControls()
        {
            updatingUi = true;
            supported.Clear();
            try
            {
                var caps = camera.Caps;
                numBin.Maximum = Math.Max(1, caps.maxBin);
                LoadRoi();
                LoadNumeric(GcControl.ExposureUs, numExposureMs, 0.001);
                LoadNumeric(GcControl.Gain, numGain, 1);
                LoadNumeric(GcControl.UsbTraffic, numUsb, 1);
                LoadNumeric(GcControl.PlaySpeed, numSpeed, 1);
                Text = string.Format("{0}映像 - {1}（{2}x{3}、{4}）", RoleName, camera.Model, caps.maxWidth, caps.maxHeight,
                    caps.isColor != 0 ? "カラー " + (GcBayer)caps.bayer : "モノクロ");
            }
            finally { updatingUi = false; }
        }

        /// <summary>保存してあった ROI、fps 上限、露出などを映像源に設定する。</summary>
        private void ApplySavedSettings()
        {
            updatingUi = true;
            try
            {
                numFpsLimit.Value = Clamp(numFpsLimit, (decimal)settings.FpsLimit);
                camera.SetFpsLimit((double)numFpsLimit.Value);
                if (settings.ExposureUs.HasValue && supported.Contains(GcControl.ExposureUs)) TrySet(GcControl.ExposureUs, settings.ExposureUs.Value);
                if (settings.Gain.HasValue && supported.Contains(GcControl.Gain)) TrySet(GcControl.Gain, settings.Gain.Value);
                if (settings.UsbTraffic.HasValue && supported.Contains(GcControl.UsbTraffic)) TrySet(GcControl.UsbTraffic, settings.UsbTraffic.Value);
                if (settings.PlaySpeed.HasValue && supported.Contains(GcControl.PlaySpeed)) TrySet(GcControl.PlaySpeed, settings.PlaySpeed.Value);
                LoadNumeric(GcControl.ExposureUs, numExposureMs, 0.001);
                LoadNumeric(GcControl.Gain, numGain, 1);
                LoadNumeric(GcControl.UsbTraffic, numUsb, 1);
                LoadNumeric(GcControl.PlaySpeed, numSpeed, 1);
            }
            finally { updatingUi = false; }
            if (settings.HasRoi)
            {
                try { camera.SetRoi(settings.RoiX, settings.RoiY, settings.RoiW, settings.RoiH, settings.Bin); }
                catch (GuideCameraException ex) { labelWarn.Text = "保存してあった ROI を設定できません: " + ex.Message; }
                updatingUi = true;
                try { LoadRoi(); } finally { updatingUi = false; }
            }
            CheckSourceSize(camera.Caps.maxWidth, camera.Caps.maxHeight);
        }

        private void TrySet(GcControl c, double v)
        {
            try { camera.SetControl(c, v); } catch (GuideCameraException) { }
        }

        private void SaveSettings()
        {
            if (camera == null) return;
            VideoSourceSettings.Put(camera.Id, settings);
        }

        private void LoadRoi()
        {
            int x, y, w, h, b;
            camera.GetRoi(out x, out y, out w, out h, out b);
            numX.Value = Clamp(numX, x); numY.Value = Clamp(numY, y); numW.Value = Clamp(numW, w); numH.Value = Clamp(numH, h);
            numBin.Value = Math.Min(numBin.Maximum, Math.Max(1, b));
            roiX = x; roiY = y; roiW = w; roiH = h; roiBin = Math.Max(1, b);
        }

        private void LoadNumeric(GcControl c, NumericUpDown n, double scale)
        {
            GcControlCaps cc;
            if (!camera.TryGetControlCaps(c, out cc)) return;
            supported.Add(c);
            n.Minimum = (decimal)(cc.minValue * scale);
            n.Maximum = (decimal)Math.Max(cc.maxValue * scale, cc.minValue * scale + 1);
            decimal v = (decimal)(cc.value * scale);
            n.Value = Math.Min(n.Maximum, Math.Max(n.Minimum, v));
        }

        private void SetControl(GcControl c, double value)
        {
            if (camera == null || updatingUi) return;
            Try(() => camera.SetControl(c, value));
            switch (c)
            {
                case GcControl.ExposureUs: settings.ExposureUs = value; break;
                case GcControl.Gain: settings.Gain = value; break;
                case GcControl.UsbTraffic: settings.UsbTraffic = value; break;
                case GcControl.PlaySpeed: settings.PlaySpeed = value; break;
            }
            SaveSettings();
        }

        /// <summary>ROI を設定し、実際に設定された値（倍数に丸めた値）を表示して保存する。</summary>
        private void ApplyRoi(int x, int y, int w, int h, int bin, bool save = true)
        {
            if (camera == null) return;
            Try(() =>
            {
                camera.SetRoi(x, y, w, h, bin);
                updatingUi = true;
                try { LoadRoi(); } finally { updatingUi = false; }
                if (!save) return;
                var caps = camera.RefreshCaps();
                settings.HasRoi = true;
                settings.RoiX = roiX; settings.RoiY = roiY; settings.RoiW = roiW; settings.RoiH = roiH; settings.Bin = roiBin;
                settings.SourceW = caps.maxWidth; settings.SourceH = caps.maxHeight;
                SaveSettings();
                labelWarn.Text = "";
            });
            picture.Invalidate();
        }

        /// <summary>ROI を決めたときと取り込み元の大きさが違えば知らせる（FR-M4）。</summary>
        private void CheckSourceSize(int w, int h)
        {
            if (camera == null || !camera.IsWindowSource || settings.SourceW <= 0 || w <= 0) { labelWarn.Text = ""; return; }
            labelWarn.Text = (w != settings.SourceW || h != settings.SourceH)
                ? string.Format("ウィンドウの大きさが、領域を決めたとき（{0}x{1}）と違います（現在 {2}x{3}）。取り込み領域と表示倍率を確認してください。",
                    settings.SourceW, settings.SourceH, w, h)
                : "";
        }

        // ---------------------------------------------------------------- 領域選択と照準点

        private void OnSelectRoiToggled()
        {
            if (camera == null) return;
            if (checkSelectRoi.Checked)
            {
                checkAim.Checked = false;
                // 映像が無いと選べないので、止まっていれば取得を始める
                try { if (camera.GetStats().streaming == 0) { camera.Start(); UpdateButtons(); } } catch (Exception ex) { labelWarn.Text = ex.Message; }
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
                settings.HasAim = true;
                settings.AimX = (roiX + p.X) * roiBin;
                settings.AimY = (roiY + p.Y) * roiBin;
                SaveSettings();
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
            settings.HasAim = true;
            settings.AimX = (roiX + roiW / 2.0) * roiBin;
            settings.AimY = (roiY + roiH / 2.0) * roiBin;
            SaveSettings();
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

        // ---------------------------------------------------------------- 録画

        private void ToggleRecord()
        {
            if (camera == null) return;
            Try(() =>
            {
                if (camera.GetStats().recording != 0)
                {
                    camera.StopRecord();
                }
                else
                {
                    string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "SynScanControl");
                    Directory.CreateDirectory(dir);
                    using (var dlg = new SaveFileDialog
                    {
                        Filter = "SER ファイル (*.ser)|*.ser",
                        InitialDirectory = dir,
                        FileName = string.Format("{0}_{1:yyyyMMdd_HHmmss}.ser", role == VideoRole.Main ? "main" : "guide", DateTime.Now),
                        Title = "録画ファイル",
                    })
                    {
                        if (dlg.ShowDialog(this) != DialogResult.OK) return;
                        camera.StartRecord(dlg.FileName);
                    }
                }
            });
            UpdateButtons();
        }

        // ---------------------------------------------------------------- プレビュー

        private void StartPreview()
        {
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

                var bmp = ToBitmap(buf, f);
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        var old = picture.Image;
                        imageSize = bmp.Size;
                        picture.Image = bmp;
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
        private static Bitmap ToBitmap(byte[] buf, GcFrameInfo f)
        {
            var bmp = new Bitmap(f.width, f.height, PixelFormat.Format8bppIndexed);
            bmp.Palette = GrayPalette;
            var data = bmp.LockBits(new Rectangle(0, 0, f.width, f.height), ImageLockMode.WriteOnly, PixelFormat.Format8bppIndexed);
            try
            {
                int rowBytes = f.width * Math.Max(1, f.channels) * Math.Max(1, f.bpp / 8);
                for (int y = 0; y < f.height; y++)
                    Marshal.Copy(buf, y * rowBytes, data.Scan0 + y * data.Stride, f.width);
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
                string src = camera.IsWindowSource ? string.Format("  ウィンドウ {0}x{1}", st.sourceWidth, st.sourceHeight) : "";
                string rec = st.recording != 0 || st.framesRecorded > 0
                    ? string.Format("  録画{0} {1} 枚（落ち {2}）", st.recording != 0 ? "中" : "済", st.framesRecorded, st.recordDropped) : "";
                labelStats.Text = string.Format(
                    "{0}  取得 {1:0.0} fps（上限 {2}）  取得数 {3}  上書き {4}  SDK落ち {5}  エラー {6}  SDK {7:0.0} ms\r\n" +
                    "遅延 平均 {8:0.0} 最大 {9:0.0} ms{10}  本アプリ CPU {11:0.0}%（{12} コア換算）\r\n" +
                    "ROI {13},{14} {15}x{16} bin{17}{18}",
                    st.streaming != 0 ? "取得中" : "停止中", st.fps, st.fpsLimit > 0 ? st.fpsLimit.ToString("0") : "なし",
                    st.framesCaptured, st.framesSkipped, st.sdkDropped < 0 ? "-" : st.sdkDropped.ToString(), st.errors,
                    st.avgSdkMs, avg, max, camera.IsWindowSource ? "（画面表示から）" : "", cpuPct, Environment.ProcessorCount,
                    roiX, roiY, roiW, roiH, roiBin, src + rec);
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

    /// <summary>取り込むウィンドウを選ぶダイアログ。タイトルの一部で指定すると、次回もウィンドウを探し直して同じ設定を使える。</summary>
    public class WindowPickerDialog : Form
    {
        private readonly ListBox list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
        private readonly TextBox textTitle = new TextBox { Width = 380 };
        private readonly CheckBox checkByTitle = new CheckBox { Text = "タイトルの一部で指定する（次回も同じ設定を使う）", AutoSize = true, Checked = true };
        private readonly Button buttonOk = new Button { Text = "開く", DialogResult = DialogResult.OK, Width = 80 };
        private readonly Button buttonCancel = new Button { Text = "キャンセル", DialogResult = DialogResult.Cancel, Width = 80 };
        private readonly Button buttonReload = new Button { Text = "再読み込み", Width = 80 };

        public string SelectedId { get; private set; }

        public WindowPickerDialog()
        {
            Text = "取り込むウィンドウ";
            ClientSize = new Size(620, 420);
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false; MaximizeBox = false;
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(6), WrapContents = true };
            bottom.Controls.AddRange(new Control[] {
                new Label { Text = "タイトルの一部", AutoSize = true, Margin = new Padding(3, 7, 0, 0) }, textTitle, checkByTitle,
                buttonReload, buttonOk, buttonCancel,
            });
            bottom.SetFlowBreak(textTitle, true);
            bottom.SetFlowBreak(checkByTitle, true);
            var note = new Label
            {
                Dock = DockStyle.Top, Height = 34, Padding = new Padding(6, 4, 6, 0), ForeColor = Color.DimGray,
                Text = "SharpCap（試験では Timeline 1.mp4 を再生しているプレーヤー）を選びます。最小化中のウィンドウは取り込めません。",
            };
            Controls.Add(list);
            Controls.Add(note);
            Controls.Add(bottom);
            AcceptButton = buttonOk; CancelButton = buttonCancel;

            list.SelectedIndexChanged += (s, e) =>
            {
                var w = list.SelectedItem as WindowEntry;
                if (w != null) textTitle.Text = w.Title;
            };
            list.DoubleClick += (s, e) => { if (list.SelectedItem != null) { DialogResult = DialogResult.OK; } };
            buttonReload.Click += (s, e) => Reload();
            FormClosing += (s, e) =>
            {
                if (DialogResult != DialogResult.OK) return;
                var w = list.SelectedItem as WindowEntry;
                if (checkByTitle.Checked && textTitle.Text.Trim().Length > 0) SelectedId = GuideCamera.WindowIdByTitle(textTitle.Text.Trim());
                else if (w != null) SelectedId = w.Id;
                else { MessageBox.Show(this, "ウィンドウを選んでください"); e.Cancel = true; }
            };
            Reload();
        }

        private void Reload()
        {
            list.Items.Clear();
            try
            {
                foreach (var w in GuideCamera.EnumerateWindows()) list.Items.Add(w);
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message); }
        }
    }
}
