// FormAutoCenter.cs
// Phase 4: 自動センタリングの操作画面。出力先（SynScan Pro / 模擬架台）への接続、ガイドとメインの校正、
// 自動補正の ON/OFF、制御設定、CSV ログ。検出はガイド・メインの映像画面（FormGuideCamera）で ON にしておく。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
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
        private readonly NumericUpDown numButtonRate = new NumericUpDown { Minimum = 0.001m, Maximum = 5, DecimalPlaces = 4, Increment = 0.01m, Value = 0.1m, Width = 80 };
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

        private readonly GuideController controller = new GuideController();
        private IMountCorrector mount;
        private SimMountParams simParams = new SimMountParams();
        private Calibration savedGuide, savedMain;
        private AcMode prevMode = AcMode.Off;
        private bool updatingUi;
        private string lastMessage = "";

        private static string SettingsPath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SynScanControl", "autocenter.txt");
            }
        }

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
            buttonCalAbort.Click += (s, e) => controller.AbortCalibration();
            checkAuto.CheckedChanged += (s, e) => OnAutoToggled();
            buttonParams.Click += (s, e) => EditParams();
            buttonSim.Click += (s, e) => EditSim();
            buttonLog.Click += (s, e) => ToggleLog();
            controller.Message += m => { lastMessage = m; };
            timer.Tick += (s, e) => UpdateStatus();
            FormClosing += (s, e) => Shutdown();
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape && controller.Enabled) checkAuto.Checked = false; };

            DoubleBuffered = true;
            DarkTheme.Apply(this);
            LoadSettings();
            UpdateButtons();
            timer.Start();
        }

        // ---------------------------------------------------------------- 接続

        private bool IsSim { get { return comboOutput.SelectedIndex == 1; } }
        private bool IsButtons { get { return comboOutput.SelectedIndex == 2; } }

        private void Connect()
        {
            Disconnect();
            try
            {
                if (IsSim)
                {
                    mount = new SimMount(simParams, r => FormGuideCamera.Find(r));
                }
                else if (IsButtons)
                {
                    // 案 A: SatelliteTracker のボタン。高度は（つながれば）SynScan Pro に問い合わせるだけ
                    SatelliteTracker_util.FindSatelliteTracker();
                    if (SatelliteTracker_util.LeftButton == IntPtr.Zero) return; // 見つからない旨は FindSatelliteTracker が表示済み
                    SynScanAppClient q = null;
                    if (checkAltQuery.Checked)
                    {
                        q = new SynScanAppClient(textHost.Text.Trim(), (int)numPort.Value);
                        if (q.Probe() == null) { q.Dispose(); q = null; lastMessage = "SynScan Pro に応答がないので、高度補正なしで動かします"; }
                    }
                    mount = new SatelliteTrackerButtons((double)numButtonRate.Value, 200, 20, q);
                }
                else
                {
                    var c = new SynScanAppClient(textHost.Text.Trim(), (int)numPort.Value);
                    var v = c.Probe();
                    if (v == null)
                    {
                        c.Dispose();
                        MessageBox.Show(this, "SynScan Pro から応答がありません。SynScan Pro が起動しているか、ホストとポートを確認してください。",
                            Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    mount = c;
                    lastMessage = "接続: " + v;
                }
                controller.Mount = mount;
                SaveSettings();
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
            controller.AbortCalibration();
            if (controller.Calibrating) return; // 校正の後始末（rate 0）が終わるまで待つ
            if (mount != null)
            {
                try { mount.Dispose(); } catch { }
                mount = null;
            }
            try { controller.Mount = null; } catch (InvalidOperationException) { }
            UpdateButtons();
        }

        // ---------------------------------------------------------------- 校正

        private void StartCal(VideoRole role)
        {
            var f = FormGuideCamera.Find(role);
            if (f == null)
            {
                MessageBox.Show(this, (role == VideoRole.Guide ? "ガイド" : "メイン") + "映像の画面を開き、ISS 検出を ON にしてください。",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var p = controller.Params;
            double rate = role == VideoRole.Guide ? p.CalGuideRate : p.CalMainRate;
            double sec = role == VideoRole.Guide ? p.CalGuideSec : p.CalMainSec;
            if (!IsSim && MessageBox.Show(this, string.Format(CultureInfo.InvariantCulture,
                    "{0}の校正をします。\n各軸に ±{1} deg/s を {2} 秒ずつ送ります（1 軸あたり {3:0.###}° 動かして戻す）。\n" +
                    "架台が自由に動けること、目標（ISS・恒星・遠景）が映像の中で検出されていることを確認してください。",
                    role == VideoRole.Guide ? "ガイド" : "メイン", rate, sec, rate * sec),
                    Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            try { controller.StartCalibration(role); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            UpdateButtons();
        }

        // ---------------------------------------------------------------- 自動補正

        private void OnAutoToggled()
        {
            if (updatingUi) return;
            if (checkAuto.Checked)
            {
                try { controller.Enable(); }
                catch (Exception ex)
                {
                    SetAutoCheck(false);
                    MessageBox.Show(this, "開始できません: " + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            else controller.Disable("OFF");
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
                controller.Params = (ControllerParams)dlg.Result;
                SaveSettings();
            }
        }

        private void EditSim()
        {
            using (var dlg = new PropertyDialog("模擬架台の設定（次の接続から有効）", simParams.Clone(), new SimMountParams()))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                simParams = (SimMountParams)dlg.Result;
                SaveSettings();
            }
        }

        private void ToggleLog()
        {
            if (controller.LogPath != null)
            {
                controller.StopLog();
                buttonLog.Text = "ログ開始";
                return;
            }
            try
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SynScanControl", "logs");
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, "autocenter_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv");
                controller.StartLog(path);
                buttonLog.Text = "ログ停止";
                lastMessage = "ログ: " + path;
            }
            catch (Exception ex) { MessageBox.Show(this, "ログを開けません: " + ex.Message, Text); }
        }

        // ---------------------------------------------------------------- 表示

        private void UpdateButtons()
        {
            bool conn = mount != null;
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
            SetText(labelConn, conn ? "接続中: " + mount.Name : "未接続");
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
            var st = controller.GetStatus();
            if (controller.Enabled != checkAuto.Checked) SetAutoCheck(controller.Enabled);
            if (st.Mode == AcMode.Fault && prevMode != AcMode.Fault)
            {
                prevMode = st.Mode;
                UpdateButtons();
                MessageBox.Show(this, "自動補正を止めました: " + st.Reason, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            prevMode = st.Mode;
            UpdateButtons();

            SetText(labelCalGuide, controller.GuideCalibration != null ? controller.GuideCalibration.Describe() + controller.GuideCalibration.Note : "未校正");
            SetText(labelCalMain, controller.MainCalibration != null ? controller.MainCalibration.Describe() + controller.MainCalibration.Note : "未校正");
            if (controller.GuideCalibration != savedGuide || controller.MainCalibration != savedMain) SaveSettings();
            controller.FlushLog();

            var sb = new StringBuilder();
            sb.AppendFormat("モード  {0}  {1}\r\n", ModeName(st.Mode), st.Reason);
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
            var sim = mount as SimMount;
            if (sim != null)
            {
                double t, th0, th1, e0, e1;
                sim.GetState(out t, out th0, out th1, out e0, out e1);
                sb.AppendFormat("模擬    t={0:0.0} s  架台 ({1:+0.0000;-0.0000}, {2:+0.0000;-0.0000})°  ISS ({3:+0.0000;-0.0000}, {4:+0.0000;-0.0000})°  {5}\r\n",
                    t, th0, th1, e0, e1, sim.LastError);
            }
            if (!string.IsNullOrEmpty(st.CalProgress)) sb.AppendLine("校正    " + st.CalProgress);
            if (!string.IsNullOrEmpty(lastMessage)) sb.AppendLine("通知    " + lastMessage.Replace("\r\n", " "));
            if (controller.LogPath != null) sb.AppendLine("ログ    " + controller.LogPath);
            sb.AppendLine();
            sb.AppendLine("手順: ガイド・メインの映像画面で ISS 検出を ON、ガイドは照準点を設定 → 接続 → 校正 → 自動センタリング ON。");
            sb.AppendLine("Esc で OFF。方向ボタンを押している間は自動補正を止めます。");
            SetText(labelStatus, sb.ToString());
        }

        /// <summary>検出の状態は校正の有無に関係なく出す。「補正に使用」は ON の間に制御部がその結果を使っているとき。</summary>
        private static void AppendDetLine(StringBuilder sb, string name, string det, bool hasErr, double ex, double ey,
            Calibration cal, bool used, VideoRole role, string extra)
        {
            if (FormGuideCamera.Find(role) == null) { sb.AppendFormat("{0}  （画面なし）\r\n", name); return; }
            string err = hasErr ? string.Format("誤差 ({0:+0.0;-0.0}, {1:+0.0;-0.0}) px", ex, ey) : "誤差 -";
            string use = used ? "補正に使用" : (cal == null || !cal.Valid ? "未校正" : "");
            sb.AppendFormat("{0}  {1,-6}  {2}  {3}{4}\r\n", name, det ?? "-", err, use, extra);
        }

        private static string ModeName(AcMode m)
        {
            switch (m)
            {
                case AcMode.Off: return "停止";
                case AcMode.Acquire: return "捕捉（ガイド）";
                case AcMode.Fine: return "精密（メイン）";
                case AcMode.Hold: return "待機（rate 0）";
                case AcMode.Manual: return "手動優先";
                case AcMode.Calibrating: return "校正中";
                case AcMode.Fault: return "異常停止";
                default: return m.ToString();
            }
        }

        // ---------------------------------------------------------------- 設定の保存

        private void LoadSettings()
        {
            try
            {
                if (!File.Exists(SettingsPath)) return;
                foreach (var line in File.ReadAllLines(SettingsPath, Encoding.UTF8))
                {
                    int i = line.IndexOf('=');
                    if (i <= 0) continue;
                    string k = line.Substring(0, i).Trim(), v = line.Substring(i + 1).Trim();
                    switch (k)
                    {
                        case "output": comboOutput.SelectedIndex = v == "sim" ? 1 : v == "buttons" ? 2 : 0; break;
                        case "button_rate": decimal br; if (decimal.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out br) && br >= numButtonRate.Minimum && br <= numButtonRate.Maximum) numButtonRate.Value = br; break;
                        case "alt_query": checkAltQuery.Checked = v != "0"; break;
                        case "host": textHost.Text = v; break;
                        case "port": decimal port; if (decimal.TryParse(v, out port) && port >= 1 && port <= 65535) numPort.Value = port; break;
                        case "params": controller.Params = ControllerParams.FromText(v); break;
                        case "sim": simParams = PropertyText.FromText(new SimMountParams(), v); break;
                        case "cal_guide": controller.GuideCalibration = Calibration.Parse(v); break;
                        case "cal_main": controller.MainCalibration = Calibration.Parse(v); break;
                    }
                }
                savedGuide = controller.GuideCalibration;
                savedMain = controller.MainCalibration;
            }
            catch (Exception ex) { lastMessage = "設定を読めません: " + ex.Message; }
        }

        private void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
                var lines = new List<string>
                {
                    "output=" + (IsSim ? "sim" : IsButtons ? "buttons" : "udp"),
                    "button_rate=" + numButtonRate.Value.ToString(CultureInfo.InvariantCulture),
                    "alt_query=" + (checkAltQuery.Checked ? "1" : "0"),
                    "host=" + textHost.Text.Trim(),
                    "port=" + numPort.Value.ToString(CultureInfo.InvariantCulture),
                    "params=" + controller.Params.ToText(),
                    "sim=" + PropertyText.ToText(simParams),
                };
                if (controller.GuideCalibration != null) lines.Add("cal_guide=" + controller.GuideCalibration.ToText());
                if (controller.MainCalibration != null) lines.Add("cal_main=" + controller.MainCalibration.ToText());
                File.WriteAllLines(SettingsPath, lines, new UTF8Encoding(false));
                savedGuide = controller.GuideCalibration;
                savedMain = controller.MainCalibration;
            }
            catch (Exception ex) { lastMessage = "設定を保存できません: " + ex.Message; }
        }

        private void Shutdown()
        {
            timer.Stop();
            controller.Dispose(); // OFF にして rate 0 を送る
            if (mount != null) { try { mount.Dispose(); } catch { } mount = null; }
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

    /// <summary>公開プロパティを "名前=値,..." で読み書きする（SimMountParams 用）。</summary>
    public static class PropertyText
    {
        public static string ToText(object o)
        {
            var sb = new StringBuilder();
            foreach (var pi in o.GetType().GetProperties())
            {
                if (!pi.CanRead || !pi.CanWrite) continue;
                if (sb.Length > 0) sb.Append(',');
                sb.Append(pi.Name).Append('=').Append(Convert.ToString(pi.GetValue(o), CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        public static T FromText<T>(T o, string text)
        {
            if (string.IsNullOrEmpty(text)) return o;
            foreach (var kv in text.Split(','))
            {
                int i = kv.IndexOf('=');
                if (i <= 0) continue;
                var pi = o.GetType().GetProperty(kv.Substring(0, i).Trim());
                if (pi == null || !pi.CanWrite) continue;
                try { pi.SetValue(o, Convert.ChangeType(kv.Substring(i + 1).Trim(), pi.PropertyType, CultureInfo.InvariantCulture)); }
                catch (FormatException) { }
            }
            return o;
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
