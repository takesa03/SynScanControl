// FormAutoCenter.cs
// Phase 4: 自動センタリングの操作画面。出力先（SynScan Pro / 模擬架台）への接続、ガイドとメインの校正、
// 自動補正の ON/OFF、制御設定、CSV ログ。検出はガイド・メインの映像画面（FormGuideCamera）で ON にしておく。
// U1: 処理（制御部、接続、校正、設定の保存）は AutoCenterSession が持つ。この画面は表示と入力だけ。
using System;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Windows.Forms;

namespace SynScanControl
{
    public class FormAutoCenter : Form
    {
        private readonly ComboBox comboOutput = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
        private readonly TextBox textHost = new TextBox { Width = 110, Text = "127.0.0.1" };
        private readonly NumericUpDown numPort = new NumericUpDown { Minimum = 1, Maximum = 65535, Value = 11881, Width = 70 };
        private readonly Button buttonConnect = new Button { Text = "接続", Width = 70 };
        private readonly Button buttonDisconnect = new Button { Text = "切断", Width = 70 };
        private readonly NumericUpDown numButtonRate = new NumericUpDown
        {
            Minimum = (decimal)AutoCenterSession.ButtonRateMin, Maximum = (decimal)AutoCenterSession.ButtonRateMax,
            DecimalPlaces = 4, Increment = 0.01m, Value = 0.1m, Width = 80,
        };
        private readonly CheckBox checkAltQuery = new CheckBox { Text = "高度は SynScan Pro に問い合わせる（FR-G4）", AutoSize = true, Checked = true };
        private readonly Label labelConn =new Label { AutoSize = true, Padding = new Padding(0, 6, 0, 0) };

        private readonly Button buttonCalGuide = new Button { Text = "ガイドを校正", Width = 110 };
        private readonly Button buttonCalMain = new Button { Text = "メインを校正", Width = 110 };
        private readonly Button buttonCalAbort = new Button { Text = "校正を中止", Width = 100 };
        private readonly Label labelCalGuide = new Label { AutoSize = true };
        private readonly Label labelCalMain = new Label { AutoSize = true };

        private readonly CheckBox checkAuto = new CheckBox
        {
            Appearance = Appearance.Button, Text = "自動センタリング OFF", Width = 220, Height = 40,
            TextAlign = ContentAlignment.MiddleCenter, Font = new Font(SystemFonts.DefaultFont.FontFamily, 11, FontStyle.Bold),
        };
        private readonly Button buttonParams = new Button { Text = "制御設定…", Width = 90, Height = 40 };
        private readonly Button buttonSim = new Button { Text = "模擬設定…", Width = 90, Height = 40 };
        private readonly Button buttonLog = new Button { Text = "ログ開始", Width = 90, Height = 40 };

        private readonly Label labelStatus = new BufferedLabel { Dock = DockStyle.Fill, Font = new Font("Consolas", 9.5f), Padding = new Padding(6) };
        private readonly Timer timer = new Timer { Interval = 200 };

        private readonly AutoCenterSession session = AutoCenterSession.Current;
        private GuideController controller { get { return session.Controller; } }
        private bool updatingUi;

        public FormAutoCenter()
        {
            Text = "自動センタリング（Phase 4）";
            ClientSize = new Size(760, 470);
            MinimumSize = new Size(640, 400);
            StartPosition = FormStartPosition.Manual;

            comboOutput.Items.AddRange(new object[] { "SynScan Pro (UDP)", "模擬架台", "SatelliteTracker ボタン (案A)" });
            comboOutput.SelectedIndex = 0;

            var rowConn = Row(Cap("出力"), comboOutput, Cap("ホスト"), textHost, Cap("ポート"), numPort, buttonConnect, buttonDisconnect, labelConn);
            var rowButtons = Row(Cap("案A: ボタンの速さ [deg/s]"), numButtonRate, checkAltQuery);
            var rowCal = Row(buttonCalGuide, buttonCalMain, buttonCalAbort);
            var rowCalG = Row(Cap("ガイド:"), labelCalGuide);
            var rowCalM = Row(Cap("メイン:"), labelCalMain);
            var rowAuto = Row(checkAuto, buttonParams, buttonSim, buttonLog);
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Padding = new Padding(4) };
            top.Controls.AddRange(new Control[] { rowConn, rowButtons, rowCal, rowCalG, rowCalM, rowAuto });
            Controls.Add(labelStatus);
            Controls.Add(top);

            buttonConnect.Click += (s, e) => Connect();
            buttonDisconnect.Click += (s, e) => Disconnect();
            comboOutput.SelectedIndexChanged += (s, e) => UpdateButtons();
            buttonCalGuide.Click += (s, e) => StartCal(VideoRole.Guide);
            buttonCalMain.Click += (s, e) => StartCal(VideoRole.Main);
            buttonCalAbort.Click += (s, e) => session.AbortCalibration();
            checkAuto.CheckedChanged += (s, e) => OnAutoToggled();
            buttonParams.Click += (s, e) => EditParams();
            buttonSim.Click += (s, e) => EditSim();
            buttonLog.Click += (s, e) => ToggleLog();
            timer.Tick += (s, e) => UpdateStatus();
            FormClosing += (s, e) => Shutdown();
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape && controller.Enabled) checkAuto.Checked = false; };

            DoubleBuffered = true;
            DarkTheme.Apply(this);
            LoadFromSession();
            UpdateButtons();
            timer.Start();
        }

        // ---------------------------------------------------------------- 接続

        private bool IsSim { get { return comboOutput.SelectedIndex == (int)MountOutput.Sim; } }
        private bool IsButtons { get { return comboOutput.SelectedIndex == (int)MountOutput.Buttons; } }

        /// <summary>セッションの接続の設定を画面に出す。</summary>
        private void LoadFromSession()
        {
            comboOutput.SelectedIndex = (int)session.Output;
            textHost.Text = session.Host;
            numPort.Value = Math.Min(numPort.Maximum, Math.Max(numPort.Minimum, session.Port));
            numButtonRate.Value = Math.Min(numButtonRate.Maximum, Math.Max(numButtonRate.Minimum, (decimal)session.ButtonRate));
            checkAltQuery.Checked = session.AltQuery;
        }

        /// <summary>画面の接続の設定をセッションに入れる。</summary>
        private void StoreToSession()
        {
            session.Output = (MountOutput)comboOutput.SelectedIndex;
            session.Host = textHost.Text.Trim();
            session.Port = (int)numPort.Value;
            session.ButtonRate = (double)numButtonRate.Value;
            session.AltQuery = checkAltQuery.Checked;
        }

        private void Connect()
        {
            StoreToSession();
            try
            {
                session.Connect();
            }
            catch (MountConnectException ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "接続できません: " + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            UpdateButtons();
        }

        private void Disconnect()
        {
            if (controller.Enabled) checkAuto.Checked = false;
            session.Disconnect();
            UpdateButtons();
        }

        // ---------------------------------------------------------------- 校正

        private void StartCal(VideoRole role)
        {
            if (!VideoSession.Get(role).IsOpen)
            {
                MessageBox.Show(this, (role == VideoRole.Guide ? "ガイド" : "メイン") + "映像の画面を開き、ISS 検出を ON にしてください。",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            double rate, sec;
            session.GetCalibrationMove(role, out rate, out sec);
            if (!IsSim && MessageBox.Show(this, string.Format(CultureInfo.InvariantCulture,
                    "{0}の校正をします。\n各軸に ±{1} deg/s を {2} 秒ずつ送ります（1 軸あたり {3:0.###}° 動かして戻す）。\n" +
                    "架台が自由に動けること、目標（ISS・恒星・遠景）が映像の中で検出されていることを確認してください。",
                    role == VideoRole.Guide ? "ガイド" : "メイン", rate, sec, rate * sec),
                    Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            try { session.StartCalibration(role); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            UpdateButtons();
        }

        // ---------------------------------------------------------------- 自動補正

        private void OnAutoToggled()
        {
            if (updatingUi) return;
            if (checkAuto.Checked)
            {
                try { session.SetAuto(true); }
                catch (Exception ex)
                {
                    SetAutoCheck(false);
                    MessageBox.Show(this, "開始できません: " + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            else session.SetAuto(false);
            UpdateButtons();
        }

        private void SetAutoCheck(bool on)
        {
            updatingUi = true;
            try { checkAuto.Checked = on; } finally { updatingUi = false; }
        }

        private void EditParams()
        {
            using (var dlg = new PropertyDialog("制御設定", controller.Params, new ControllerParams()))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                session.Params = (ControllerParams)dlg.Result;
            }
        }

        private void EditSim()
        {
            using (var dlg = new PropertyDialog("模擬架台の設定（次の接続から有効）", session.SimParams.Clone(), new SimMountParams()))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                session.SimParams = (SimMountParams)dlg.Result;
            }
        }

        private void ToggleLog()
        {
            if (session.LogPath != null)
            {
                session.StopLog();
                buttonLog.Text = "ログ開始";
                return;
            }
            try
            {
                session.StartLog();
                buttonLog.Text = "ログ停止";
            }
            catch (Exception ex) { MessageBox.Show(this, "ログを開けません: " + ex.Message, Text); }
        }

        // ---------------------------------------------------------------- 表示

        private void UpdateButtons()
        {
            bool conn = session.IsConnected;
            bool cal = controller.Calibrating, auto = controller.Enabled;
            comboOutput.Enabled = !conn;
            textHost.Enabled = !conn && !IsSim;
            DarkTheme.SetEnabled(numPort, !conn && !IsSim);
            DarkTheme.SetEnabled(numButtonRate, !conn && IsButtons);
            checkAltQuery.Enabled = !conn && IsButtons;
            buttonConnect.Enabled = !conn;
            buttonDisconnect.Enabled = conn && !cal;
            buttonCalGuide.Enabled = buttonCalMain.Enabled = conn && !cal && !auto;
            buttonCalAbort.Enabled = cal;
            checkAuto.Enabled = conn && !cal;
            buttonSim.Enabled = !conn || !IsSim;
            SetText(labelConn, conn ? "接続中: " + session.Mount.Name : "未接続");
            SetText(checkAuto, auto ? "自動センタリング ON" : "自動センタリング OFF");
            var back = auto ? DarkTheme.OnBack : DarkTheme.ButtonBack;
            if (checkAuto.BackColor != back) checkAuto.BackColor = back;
        }

        /// <summary>200 ms ごとの更新で同じ文字列を入れ直すと再描画・再レイアウトでちらつくので、変わったときだけ入れる。</summary>
        private static void SetText(Control c, string text)
        {
            if (c.Text != text) c.Text = text;
        }

        private void UpdateStatus()
        {
            string fault;
            var st = session.Poll(out fault);
            if (controller.Enabled != checkAuto.Checked) SetAutoCheck(controller.Enabled);
            // ISS 追尾パネルが開いていれば、異常はパネルのバナーで出す（追尾中に MessageBox を出さない）
            if (fault != null && !TrackingPanel.IsOpen)
            {
                UpdateButtons();
                MessageBox.Show(this, "自動補正を止めました: " + fault, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            UpdateButtons();

            SetText(labelCalGuide, controller.GuideCalibration != null ? controller.GuideCalibration.Describe() + controller.GuideCalibration.Note : "未校正");
            SetText(labelCalMain, controller.MainCalibration != null ? controller.MainCalibration.Describe() + controller.MainCalibration.Note : "未校正");

            var sb = new StringBuilder();
            sb.AppendFormat("モード  {0}  {1}\r\n", AutoCenterSession.ModeName(st.Mode), st.Reason);
            AppendDetLine(sb, "ガイド", st.GuideDet, st.GuideRawHas, st.GuideRawEx, st.GuideRawEy,
                controller.GuideCalibration, st.Enabled && st.GuideOk, VideoRole.Guide, "");
            AppendDetLine(sb, "メイン", st.MainDet, st.MainRawHas, st.MainRawEx, st.MainRawEy,
                controller.MainCalibration, st.Enabled && st.MainOk, VideoRole.Main, "  連続 OK " + st.MainOkRun);
            if (st.Enabled)
            {
                sb.AppendFormat("指令    軸0 {0:+0.00000;-0.00000} deg/s  軸1 {1:+0.00000;-0.00000} deg/s\r\n", st.Cmd0, st.Cmd1);
                sb.AppendFormat("積分    軸0 {0:+0.00000;-0.00000} deg/s  軸1 {1:+0.00000;-0.00000} deg/s（ISS のずれの速さの推定）\r\n", st.Int0, st.Int1);
            }
            else
            {
                // OFF の間は制御部が指令を送らない（OFF にしたとき rate 0 を送り済み）。前回の値は出さない
                sb.AppendLine("指令    なし（自動補正 OFF）");
                sb.AppendLine("積分    -（ON にすると 0 から始めます）");
            }
            sb.AppendFormat("高度    {0}  方位軸の倍率 {1:0.000}\r\n", double.IsNaN(st.AltDeg) ? "-" : st.AltDeg.ToString("0.0") + "°", st.Col0Scale);
            sb.AppendFormat("通信    応答 {0:0.0} ms  連続失敗 {1}  更新 {2}\r\n", st.RttMs, st.CommFailures, st.Updates);
            var sim = session.Mount as SimMount;
            if (sim != null)
            {
                double t, th0, th1, e0, e1;
                sim.GetState(out t, out th0, out th1, out e0, out e1);
                sb.AppendFormat("模擬    t={0:0.0} s  架台 ({1:+0.0000;-0.0000}, {2:+0.0000;-0.0000})°  ISS ({3:+0.0000;-0.0000}, {4:+0.0000;-0.0000})°  {5}\r\n",
                    t, th0, th1, e0, e1, sim.LastError);
            }
            if (!string.IsNullOrEmpty(st.CalProgress)) sb.AppendLine("校正    " + st.CalProgress);
            if (!string.IsNullOrEmpty(session.LastMessage)) sb.AppendLine("通知    " + session.LastMessage.Replace("\r\n", " "));
            if (session.LogPath != null) sb.AppendLine("ログ    " + session.LogPath);
            sb.AppendLine();
            sb.AppendLine("手順: ガイド・メインの映像画面で ISS 検出を ON、ガイドは照準点を設定 → 接続 → 校正 → 自動センタリング ON。");
            sb.AppendLine("Esc で OFF。方向ボタンを押している間は自動補正を止めます。");
            SetText(labelStatus, sb.ToString());
        }

        /// <summary>検出の状態は校正の有無に関係なく出す。「補正に使用」は ON の間に制御部がその結果を使っているとき。</summary>
        private static void AppendDetLine(StringBuilder sb, string name, string det, bool hasErr, double ex, double ey,
            Calibration cal, bool used, VideoRole role, string extra)
        {
            if (!VideoSession.Get(role).IsOpen) { sb.AppendFormat("{0}  （映像なし）\r\n", name); return; }
            string err = hasErr ? string.Format("誤差 ({0:+0.0;-0.0}, {1:+0.0;-0.0}) px", ex, ey) : "誤差 -";
            string use = used ? "補正に使用" : (cal == null || !cal.Valid ? "未校正" : "");
            sb.AppendFormat("{0}  {1,-6}  {2}  {3}{4}\r\n", name, det ?? "-", err, use, extra);
        }

        private void Shutdown()
        {
            timer.Stop();
            AutoCenterSession.ShutdownCurrent(); // OFF にして rate 0 を送り、接続を切る
        }

        // ---------------------------------------------------------------- 部品

        private static FlowLayoutPanel Row(params Control[] cs)
        {
            var p = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 2) };
            p.Controls.AddRange(cs);
            return p;
        }

        private static Label Cap(string text)
        {
            return new Label { Text = text, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
        }
    }

    /// <summary>設定オブジェクトを PropertyGrid で編集するダイアログ。</summary>
    public class PropertyDialog : Form
    {
        private readonly PropertyGrid grid = new PropertyGrid { Dock = DockStyle.Fill, ToolbarVisible = false, PropertySort = PropertySort.Categorized };
        public object Result { get { return grid.SelectedObject; } }

        public PropertyDialog(string title, object current, object defaults)
        {
            Text = title;
            ClientSize = new Size(520, 600);
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false; MaximizeBox = false;
            grid.SelectedObject = current;
            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 80 };
            var cancel = new Button { Text = "キャンセル", DialogResult = DialogResult.Cancel, Width = 80 };
            var reset = new Button { Text = "既定値に戻す", Width = 100 };
            reset.Click += (s, e) => { grid.SelectedObject = defaults; };
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(6) };
            bottom.Controls.AddRange(new Control[] { cancel, ok, reset });
            Controls.Add(grid);
            Controls.Add(bottom);
            AcceptButton = ok;
            CancelButton = cancel;
            DarkTheme.Apply(this);
        }
    }
}
