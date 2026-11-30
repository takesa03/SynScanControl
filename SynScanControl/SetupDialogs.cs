// SetupDialogs.cs
// セットアップから開くダイアログ：取り込むウィンドウの選択、検出設定、設定オブジェクトの編集（PropertyDialog）。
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
            DarkTheme.Apply(this);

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

    /// <summary>検出設定（GcDetectParams）を項目名と説明つきで編集するダイアログ。</summary>
    public class DetectSettingsDialog : Form
    {
        private readonly DetectParamsView view;
        private readonly GcDetectParams defaults;
        private readonly PropertyGrid grid = new PropertyGrid { Dock = DockStyle.Fill, ToolbarVisible = false, PropertySort = PropertySort.Categorized };
        private readonly Label labelAuto = new Label { AutoSize = false, Dock = DockStyle.Fill, Padding = new Padding(4, 6, 4, 0) };

        public GcDetectParams Result { get { return view.Params; } }

        /// <summary>suggest があれば「自動調整」を使える（いま映っている像から閾値と面積を決める）。</summary>
        public DetectSettingsDialog(string roleName, GcDetectParams current, GcDetectParams defaults, DetectSuggester suggest = null)
        {
            this.defaults = defaults;
            view = new DetectParamsView(current);
            Text = roleName + "映像の検出設定（" + (current.mode == (int)GcDetectMode.Extended ? "広がった像" : "点状の像") + "）";
            Font = new Font("Yu Gothic UI", 10.5f);
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(640, 720);
            MinimumSize = new Size(520, 480);
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false; MaximizeBox = true;
            grid.SelectedObject = view;
            grid.HelpVisible = true;

            // 上: 自動調整（よく使う操作を先に）
            var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = 100, ColumnCount = 2, RowCount = 1, Padding = new Padding(8, 8, 8, 4) };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var auto = new Button { Text = "自動調整", Dock = DockStyle.Fill, Font = new Font("Yu Gothic UI", 12f, FontStyle.Bold), Enabled = suggest != null };
            labelAuto.Text = suggest != null
                ? "目標（準備中は近くの恒星）を視野に入れて押すと、いま映っている像の明るさと大きさから設定を決めます。"
                : "自動調整は、映像の取得中に使えます（取得を開始してから開き直してください）。";
            top.Controls.Add(auto, 0, 0);
            top.Controls.Add(labelAuto, 1, 0);
            auto.Click += (s, e) =>
            {
                GcDetectParams r;
                string msg;
                bool done;
                try { done = suggest(view.Params, out r, out msg); }
                catch (Exception ex) { done = false; r = view.Params; msg = ex.Message; }
                if (done) { view.Params = r; grid.Refresh(); labelAuto.ForeColor = DarkTheme.Fore; labelAuto.Text = "設定しました。" + msg + " OK で保存します。"; }
                else { labelAuto.ForeColor = DarkTheme.Warn; labelAuto.Text = msg; }
            };

            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 100, Height = 32 };
            var cancel = new Button { Text = "キャンセル", DialogResult = DialogResult.Cancel, Width = 100, Height = 32 };
            var reset = new Button { Text = "既定値に戻す", Width = 120, Height = 32 };
            reset.Click += (s, e) => { view.Params = this.defaults; grid.Refresh(); };
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(8) };
            bottom.Controls.AddRange(new Control[] { cancel, ok, reset });
            var detail = new Label { Text = "詳細（通常は自動調整だけで足ります）", Dock = DockStyle.Top, Height = 28, Padding = new Padding(8, 6, 0, 0) };
            Controls.Add(grid);
            Controls.Add(detail);
            Controls.Add(top);
            Controls.Add(bottom);
            AcceptButton = ok;
            CancelButton = cancel;
            DarkTheme.Apply(this);
            detail.ForeColor = DarkTheme.Dim;
        }
    }

    /// <summary>「自動調整」の処理（VideoSession.SuggestDetectParams）。成功なら true と新しい設定。どちらでも説明を返す。</summary>
    public delegate bool DetectSuggester(GcDetectParams current, out GcDetectParams result, out string message);

    /// <summary>PropertyGrid 用の表示（日本語の項目名と説明）。値は GcDetectParams にそのまま入れる。</summary>
    public class DetectParamsView
    {
        public GcDetectParams Params;

        public DetectParamsView(GcDetectParams p) { Params = p; }

        private const string C1 = "1. 明るさ（閾値）", C2 = "2. 大きさと形", C3 = "3. 追跡", C4 = "4. 判定";

        [System.ComponentModel.Category(C1), System.ComponentModel.DisplayName("コントラストの下限"),
         System.ComponentModel.Description("閾値の下限（背景からの輝度差、0〜255）。これより暗い像は検出しない。")]
        public int MinContrast { get { return Params.minContrast; } set { Params.minContrast = Math.Max(1, Math.Min(255, value)); } }

        [System.ComponentModel.Category(C1), System.ComponentModel.DisplayName("ノイズの倍数（σ）"),
         System.ComponentModel.Description("閾値 = 背景 + この値 × ノイズ（他の条件と大きいほう）。ノイズの多い映像で大きくする。")]
        public double Sigma { get { return Params.sigma; } set { Params.sigma = Math.Max(0, value); } }

        [System.ComponentModel.Category(C1), System.ComponentModel.DisplayName("最大輝度に対する割合"),
         System.ComponentModel.Description("閾値 = 背景 + この割合 × (最大輝度 - 背景)。点状は 0.5 程度で芯だけ、広がった像は 0.2 程度で全体を取る。")]
        public double PeakFraction { get { return Params.peakFraction; } set { Params.peakFraction = Math.Max(0, Math.Min(0.95, value)); } }

        [System.ComponentModel.Category(C1), System.ComponentModel.DisplayName("最大輝度の下限"),
         System.ComponentModel.Description("像の最も明るい画素がこれ未満なら捨てる（0〜255）。ガイドでは飽和に近い値にして星を除く。0 で使わない。")]
        public int MinPeak { get { return Params.minPeak; } set { Params.minPeak = Math.Max(0, Math.Min(255, value)); } }

        [System.ComponentModel.Category(C2), System.ComponentModel.DisplayName("最小面積（画素）"),
         System.ComponentModel.Description("これより小さい像は捨てる（ホットピクセル、雑音）。ビニング後の画素数。")]
        public int MinArea { get { return Params.minArea; } set { Params.minArea = Math.Max(1, value); } }

        [System.ComponentModel.Category(C2), System.ComponentModel.DisplayName("最大面積（画素）"),
         System.ComponentModel.Description("これより大きい像は捨てる（月、建物の灯り、ドームの縁）。0 で制限なし。")]
        public int MaxArea { get { return Params.maxArea; } set { Params.maxArea = Math.Max(0, value); } }

        [System.ComponentModel.Category(C2), System.ComponentModel.DisplayName("まとめる距離（画素）"),
         System.ComponentModel.Description("この距離以内の領域を 1 つの像にまとめる（広がった像は太陽電池パネルが分かれて写るため、点状の像は照準線などで割れるため）。")]
        public int MergeDistance { get { return Params.mergeDistance; } set { Params.mergeDistance = Math.Max(0, value); } }

        [System.ComponentModel.Category(C2), System.ComponentModel.DisplayName("画面端の幅（画素）"),
         System.ComponentModel.Description("像が画面端からこの距離以内にかかっていたら見切れとみなし、信頼度を下げる。")]
        public int EdgeMargin { get { return Params.edgeMargin; } set { Params.edgeMargin = Math.Max(0, value); } }

        [System.ComponentModel.Category(C3), System.ComponentModel.DisplayName("追跡窓の余白（画素）"),
         System.ComponentModel.Description("前の位置の周りのこの範囲だけを探す（速く、他の物を拾いにくい）。0 で毎回全画面。")]
        public int TrackMargin { get { return Params.trackMargin; } set { Params.trackMargin = Math.Max(0, value); } }

        [System.ComponentModel.Category(C3), System.ComponentModel.DisplayName("移動量の上限（画素）"),
         System.ComponentModel.Description("予測位置からこれ以上離れた像は別物として捨てる。0 で制限なし。")]
        public double MaxJump { get { return Params.maxJump; } set { Params.maxJump = Math.Max(0, value); } }

        [System.ComponentModel.Category(C3), System.ComponentModel.DisplayName("見失い（フレーム）"),
         System.ComponentModel.Description("これだけ続けて見つからなければ、追跡をやめて全画面から探し直す。")]
        public int LostFrames { get { return Params.lostFrames; } set { Params.lostFrames = Math.Max(1, value); } }

        [System.ComponentModel.Category(C3), System.ComponentModel.DisplayName("再捕捉の確認（フレーム）"),
         System.ComponentModel.Description("見失った後、同じ場所にこれだけ続けて見えるまで「低信頼」のままにする（一瞬の誤検出で補正しない）。")]
        public int ConfirmFrames { get { return Params.confirmFrames; } set { Params.confirmFrames = Math.Max(1, value); } }

        [System.ComponentModel.Category(C4), System.ComponentModel.DisplayName("信頼度の下限"),
         System.ComponentModel.Description("信頼度（0〜1）がこれ以上なら「OK」（補正に使える）、未満なら「低信頼」。")]
        public double MinConfidence { get { return Params.minConfidence; } set { Params.minConfidence = Math.Max(0, Math.Min(1, value)); } }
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
