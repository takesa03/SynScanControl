// AutoCenterSetup.cs
// U3: セットアップの「接続」「校正」「制御とログ」のページ。もとの自動センタリング画面（FormAutoCenter）の設定部分を移したもの。
// 処理（制御部、接続、校正、設定の保存）は AutoCenterSession が持つ。ここは表示と入力だけ。
// 自動センタリングの ON/OFF と異常の知らせは ISS 追尾パネルが受け持つ（ここでは MessageBox を出さない）。
// セットアップを閉じても接続は切らない（切るのは「切断」とアプリの終了）。
using System;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Windows.Forms;

namespace SynScanControl
{
    public sealed class AutoCenterSetup
    {
        private readonly ComboBox comboOutput = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 190 };
        private readonly TextBox textHost = new TextBox { Width = 110, Text = "127.0.0.1" };
        private readonly NumericUpDown numPort = new NumericUpDown { Minimum = 1, Maximum = 65535, Value = 11881, Width = 70 };
        private readonly Button buttonConnect = new Button { Text = "接続", Width = 70 };
        private readonly Button buttonDisconnect = new Button { Text = "切断", Width = 70 };
        private readonly NumericUpDown numButtonRate = new NumericUpDown
        {
            Minimum = (decimal)AutoCenterSession.ButtonRateMin, Maximum = (decimal)AutoCenterSession.ButtonRateMax,
            DecimalPlaces = 4, Increment = 0.01m, Value = 0.1m, Width = 80,
        };
        private readonly CheckBox checkAltQuery = new CheckBox { Text = "高度は SynScan Pro に問い合わせる", AutoSize = true, Checked = true };
        private readonly Label labelConn = new Label { AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
        // SatelliteTracker ボタン出力のときだけ表示する見出しと行
        private readonly Control sectionButtons, rowButtons;
        // 出力ごとの説明。それぞれ独立したラベルで、選んだ出力のものだけ表示する
        private readonly Label noteUdp = Note("SynScan Pro（UDP）へは MoveAxis の速度指令だけを送ります。");
        private readonly Label noteSim = Note("模擬架台は試験用です。架台につながず、ISS の動きを模擬します。");
        private readonly Label noteButtons = Note("SatelliteTracker の方向ボタンを外から押して架台を動かします。");

        private readonly Button buttonCalGuide = new Button { Text = "ガイドを校正", Width = 110 };
        private readonly Button buttonCalMain = new Button { Text = "メインを校正", Width = 110 };
        private readonly Button buttonCalAbort = new Button { Text = "校正を中止", Width = 100 };
        private readonly Label labelCalGuide = new Label { AutoSize = true };
        private readonly Label labelCalMain = new Label { AutoSize = true };

        private readonly Button buttonParams = new Button { Text = "制御設定…", Width = 90, Height = 32 };
        private readonly Button buttonSim = new Button { Text = "模擬設定…", Width = 90, Height = 32 };
        private readonly Button buttonLog = new Button { Text = "ログ開始", Width = 90, Height = 32 };

        // 詳しい状態の文字表示。校正のページと制御とログのページの両方に置き、見えている方だけ書き換える
        private readonly Label labelStatusCal = NewStatusLabel();
        private readonly Label labelStatusCtl = NewStatusLabel();

        private readonly AutoCenterSession session = AutoCenterSession.Current;
        private GuideController controller { get { return session.Controller; } }

        /// <summary>ダイアログの親（セットアップのウィンドウ）。</summary>
        private readonly IWin32Window owner;
        private const string Title = "セットアップ";

        public Control ConnectPage { get; private set; }
        public Control CalibrationPage { get; private set; }
        public Control ControlPage { get; private set; }

        public AutoCenterSetup(IWin32Window owner)
        {
            this.owner = owner;
            comboOutput.Items.AddRange(new object[] { "SynScan Pro (UDP)", "模擬架台", "SatelliteTracker ボタン" });
            comboOutput.SelectedIndex = 0;

            sectionButtons = Section("SatelliteTracker ボタン出力の設定");
            rowButtons = IndentRow(Cap("ボタンの速さ [deg/s]"), numButtonRate, checkAltQuery);
            ConnectPage = Page(null,
                Row(Cap("出力"), comboOutput, Cap("ホスト"), textHost, Cap("ポート"), numPort, buttonConnect, buttonDisconnect, labelConn),
                sectionButtons,
                rowButtons,
                noteUdp, noteSim, noteButtons);
            CalibrationPage = Page(labelStatusCal,
                Row(buttonCalGuide, buttonCalMain, buttonCalAbort),
                Row(Cap("ガイド:"), labelCalGuide),
                Row(Cap("メイン:"), labelCalMain),
                Note("校正の前に、ガイドカメラとメイン取り込みのページで映像源を開き、ISS 検出を ON にしてください。"));
            ControlPage = Page(labelStatusCtl,
                Row(buttonParams, buttonSim, buttonLog));

            buttonConnect.Click += (s, e) => Connect();
            buttonDisconnect.Click += (s, e) => Disconnect();
            comboOutput.SelectedIndexChanged += (s, e) => UpdateButtons();
            buttonCalGuide.Click += (s, e) => StartCal(VideoRole.Guide);
            buttonCalMain.Click += (s, e) => StartCal(VideoRole.Main);
            buttonCalAbort.Click += (s, e) => session.AbortCalibration();
            buttonParams.Click += (s, e) => EditParams();
            buttonSim.Click += (s, e) => EditSim();
            buttonLog.Click += (s, e) => ToggleLog();

            LoadFromSession();
            UpdateButtons();
        }

        /// <summary>接続中か（見出しの ✓ に使う）。</summary>
        public bool IsConnected { get { return session.IsConnected; } }

        /// <summary>ガイドとメインの両方が校正済みか（見出しの ✓ に使う）。</summary>
        public bool IsCalibrated
        {
            get
            {
                var g = controller.GuideCalibration; var m = controller.MainCalibration;
                return g != null && g.Valid && m != null && m.Valid;
            }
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
                MessageBox.Show(owner, ex.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show(owner, "接続できません: " + ex.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            UpdateButtons();
        }

        private void Disconnect()
        {
            if (controller.Enabled) session.SetAuto(false); // OFF にして rate 0 を送ってから切る
            session.Disconnect();
            UpdateButtons();
        }

        // ---------------------------------------------------------------- 校正

        private void StartCal(VideoRole role)
        {
            if (!VideoSession.Get(role).IsOpen)
            {
                MessageBox.Show(owner, (role == VideoRole.Guide ? "ガイドカメラ" : "メイン取り込み") + "のページで映像源を開き、ISS 検出を ON にしてください。",
                    Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            double rate, sec;
            session.GetCalibrationMove(role, out rate, out sec);
            if (!IsSim && MessageBox.Show(owner, string.Format(CultureInfo.InvariantCulture,
                    "{0}の校正をします。\n各軸に ±{1} deg/s を {2} 秒ずつ送ります（1 軸あたり {3:0.###}° 動かして戻す）。\n" +
                    "架台が自由に動けること、目標（ISS・恒星・遠景）が映像の中で検出されていることを確認してください。",
                    role == VideoRole.Guide ? "ガイド" : "メイン", rate, sec, rate * sec),
                    Title, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            try { session.StartCalibration(role); }
            catch (Exception ex) { MessageBox.Show(owner, ex.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            UpdateButtons();
        }

        // ---------------------------------------------------------------- 制御とログ

        private void EditParams()
        {
            using (var dlg = new PropertyDialog("制御設定", controller.Params, new ControllerParams()))
            {
                if (dlg.ShowDialog(owner) != DialogResult.OK) return;
                session.Params = (ControllerParams)dlg.Result;
            }
        }

        private void EditSim()
        {
            using (var dlg = new PropertyDialog("模擬架台の設定（次の接続から有効）", session.SimParams.Clone(), new SimMountParams()))
            {
                if (dlg.ShowDialog(owner) != DialogResult.OK) return;
                session.SimParams = (SimMountParams)dlg.Result;
            }
        }

        private void ToggleLog()
        {
            if (session.LogPath != null) session.StopLog();
            else
            {
                try { session.StartLog(); }
                catch (Exception ex) { MessageBox.Show(owner, "ログを開けません: " + ex.Message, Title); }
            }
            UpdateButtons();
        }

        // ---------------------------------------------------------------- 表示

        private void UpdateButtons()
        {
            bool conn = session.IsConnected;
            bool cal = controller.Calibrating, auto = controller.Enabled;
            comboOutput.Enabled = !conn;
            if (sectionButtons.Visible != IsButtons) sectionButtons.Visible = rowButtons.Visible = IsButtons;
            bool udp = !IsSim && !IsButtons;
            if (noteUdp.Visible != udp) noteUdp.Visible = udp;
            if (noteSim.Visible != IsSim) noteSim.Visible = IsSim;
            if (noteButtons.Visible != IsButtons) noteButtons.Visible = IsButtons;
            textHost.Enabled = !conn && !IsSim;
            DarkTheme.SetEnabled(numPort, !conn && !IsSim);
            DarkTheme.SetEnabled(numButtonRate, !conn && IsButtons);
            DarkTheme.SetEnabled(checkAltQuery, !conn && IsButtons);
            buttonConnect.Enabled = !conn;
            buttonDisconnect.Enabled = conn && !cal;
            buttonCalGuide.Enabled = buttonCalMain.Enabled = conn && !cal && !auto;
            buttonCalAbort.Enabled = cal;
            buttonSim.Enabled = !conn || !IsSim;
            SetText(labelConn, conn ? "接続中: " + session.Mount.Name : "未接続");
            SetText(buttonLog, session.LogPath != null ? "ログ停止" : "ログ開始");
        }

        /// <summary>200 ms ごとの更新で同じ文字列を入れ直すと再描画・再レイアウトでちらつくので、変わったときだけ入れる。</summary>
        private static void SetText(Control c, string text)
        {
            if (c.Text != text) c.Text = text;
        }

        /// <summary>
        /// セットアップが見えている間、200 ms ごとに呼ぶ。異常の通知（newFault）はパネルが mode の変化から拾うので、ここでは使わない。
        /// </summary>
        public void UpdateStatus()
        {
            string unused;
            var st = session.Poll(out unused);
            UpdateButtons();
            SetText(labelCalGuide, controller.GuideCalibration != null ? controller.GuideCalibration.Describe() + controller.GuideCalibration.Note : "未校正");
            SetText(labelCalMain, controller.MainCalibration != null ? controller.MainCalibration.Describe() + controller.MainCalibration.Note : "未校正");

            var label = CalibrationPage.Visible ? labelStatusCal : ControlPage.Visible ? labelStatusCtl : null;
            if (label == null) return;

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
            sb.AppendLine("手順: 接続 → ガイドカメラ（ISS 検出 ON、照準点）→ メイン取り込み（ISS 検出 ON）→ 校正 → 閉じて、パネルで自動センタリング ON。");
            sb.AppendLine("Esc で自動センタリングを OFF にします（パネルでもセットアップでも）。");
            SetText(label, sb.ToString());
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

        // ---------------------------------------------------------------- 部品

        private static Label NewStatusLabel()
        {
            return new BufferedLabel { Dock = DockStyle.Fill, Font = new Font("Consolas", 9.5f), Padding = new Padding(6) };
        }

        /// <summary>上に行を並べ、下の残りに状態の文字表示（あれば）を置いたページ。</summary>
        private static Control Page(Label status, params Control[] rows)
        {
            var page = new Panel { Dock = DockStyle.Fill };
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Padding = new Padding(4) };
            top.Controls.AddRange(rows);
            if (status != null) page.Controls.Add(status);
            page.Controls.Add(top);
            return page;
        }

        private static FlowLayoutPanel Row(params Control[] cs)
        {
            var p = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 2) };
            p.Controls.AddRange(cs);
            return p;
        }

        /// <summary>設定のまとまりの見出し（SatelliteTracker 専用の項目だと分かるようにする）。</summary>
        private static Label Section(string text)
        {
            return new Label { Text = text, AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(3, 10, 3, 0) };
        }

        private static FlowLayoutPanel IndentRow(params Control[] cs)
        {
            var p = Row(cs);
            p.Margin = new Padding(16, 2, 0, 2);
            return p;
        }

        private static Label Cap(string text)
        {
            return new Label { Text = text, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
        }

        private static Label Note(string text)
        {
            return new Label { Text = text, AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(3, 8, 3, 3) };
        }
    }
}
