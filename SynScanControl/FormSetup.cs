// FormSetup.cs
// U3: セットアップのウィンドウ。上の見出しのボタンでページ（接続 / ガイドカメラ / メイン取り込み / 校正 / 制御とログ）を切り替える。
// ・準備が済んだら閉じる。閉じても隠すだけで、接続・映像源・校正はそのまま残る（パネルの「設定…」で同じ画面に戻る）。
// ・プレビューは見えている映像のページだけで動かす。隠している間と最小化中は描かない。
// ・見出しには済んだページに ✓ を付ける（接続済み、映像源が開いている、ガイドとメインが校正済み）。
// ・Esc で自動センタリングを OFF にする（パネルと同じ）。ON にするのはパネルだけ。
// 見出しは TabControl を使わずトグルボタンで作る（TabControl の見出しは暗い配色にできないため）。
using System;
using System.Drawing;
using System.Windows.Forms;

namespace SynScanControl
{
    public sealed class FormSetup : Form
    {
        private static FormSetup instance;
        private static bool topMost;

        /// <summary>最前面にするか（パネルの「最前面」に合わせる。パネルだけ最前面だとセットアップが隠れるため）。</summary>
        public static void SetTopMost(bool on)
        {
            topMost = on;
            if (instance != null && !instance.IsDisposed) instance.TopMost = on;
        }

        /// <summary>セットアップを開く（開いていれば前に出す）。</summary>
        public static void ShowSetup()
        {
            if (instance == null || instance.IsDisposed) instance = new FormSetup();
            instance.TopMost = topMost;
            instance.Show();
            if (instance.WindowState == FormWindowState.Minimized) instance.WindowState = FormWindowState.Normal;
            instance.Activate();
        }

        /// <summary>アプリの終了のときに呼ぶ。本当に閉じる（プレビューのスレッドを止める）。</summary>
        public static void DisposeIfCreated()
        {
            if (instance != null && !instance.IsDisposed)
            {
                instance.exiting = true;
                instance.Close();
                instance.Dispose();
            }
            instance = null;
        }

        private readonly AutoCenterSetup auto;
        private readonly VideoSetupView guideView = new VideoSetupView(VideoRole.Guide);
        private readonly VideoSetupView mainView = new VideoSetupView(VideoRole.Main);
        private readonly string[] titles = { "1. 接続", "2. ガイドカメラ", "3. メイン取り込み", "4. 校正", "5. 制御とログ" };
        private readonly CheckBox[] heads;
        private readonly Control[] pages;
        private readonly Timer timer = new Timer { Interval = 200 };
        private int selected = -1;
        private bool exiting;

        private FormSetup()
        {
            Text = "セットアップ  " + AppInfo.VersionText;
            if (AppInfo.Icon != null) Icon = AppInfo.Icon;
            ClientSize = new Size(1120, 800);
            MinimumSize = new Size(760, 520);
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;

            auto = new AutoCenterSetup(this);
            pages = new Control[] { auto.ConnectPage, guideView, mainView, auto.CalibrationPage, auto.ControlPage };
            heads = new CheckBox[pages.Length];

            var content = new Panel { Dock = DockStyle.Fill };
            var headRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Padding = new Padding(6, 6, 6, 4) };
            var closeButton = new Button { Text = "閉じる（パネルで運用）", Width = 170, Height = 32, Margin = new Padding(24, 3, 3, 3) };
            closeButton.Click += (s, e) => Close();
            for (int i = 0; i < pages.Length; i++)
            {
                int index = i;
                heads[i] = new CheckBox
                {
                    Appearance = Appearance.Button, Text = titles[i], Width = 150, Height = 32,
                    TextAlign = ContentAlignment.MiddleCenter, AutoCheck = false,
                };
                heads[i].Click += (s, e) => ShowPage(index);
                headRow.Controls.Add(heads[i]);
                pages[i].Dock = DockStyle.Fill;
                pages[i].Visible = false;
                content.Controls.Add(pages[i]);
            }
            headRow.Controls.Add(closeButton);
            Controls.Add(content);
            Controls.Add(headRow);

            timer.Tick += (s, e) => OnTick();
            KeyDown += OnKeyDown;
            VisibleChanged += (s, e) => { UpdateActive(); if (Visible) timer.Start(); else timer.Stop(); };
            Resize += (s, e) => UpdateActive();
            FormClosing += OnFormClosing;
            FormClosed += (s, e) => { timer.Stop(); guideView.Active = mainView.Active = false; };

            DarkTheme.Apply(this); // 全ページを載せてから当てる（隠れているページにも配色が要る）
            ShowPage(0);
            OnTick();
        }

        private void ShowPage(int index)
        {
            if (index == selected) return;
            selected = index;
            for (int i = 0; i < pages.Length; i++)
            {
                pages[i].Visible = i == index;
                heads[i].Checked = i == index;
            }
            UpdateActive();
            auto.UpdateStatus();
        }

        /// <summary>見えている映像のページだけプレビューを動かす。</summary>
        private void UpdateActive()
        {
            bool shown = Visible && WindowState != FormWindowState.Minimized;
            guideView.Active = shown && selected == 1;
            mainView.Active = shown && selected == 2;
        }

        private void OnTick()
        {
            auto.UpdateStatus();
            bool[] done =
            {
                auto.IsConnected,
                VideoSession.Get(VideoRole.Guide).IsOpen,
                VideoSession.Get(VideoRole.Main).IsOpen,
                auto.IsCalibrated,
                false,
            };
            for (int i = 0; i < heads.Length; i++)
            {
                string text = done[i] ? titles[i] + " ✓" : titles[i];
                if (heads[i].Text != text) heads[i].Text = text;
            }
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Escape) return;
            var s = AutoCenterSession.Existing;
            if (s != null && s.Controller.Enabled)
            {
                s.SetAuto(false);
                e.Handled = true;
            }
        }

        /// <summary>×や「閉じる」では隠すだけにする（接続・映像源・校正は残す）。アプリの終了のときだけ本当に閉じる。</summary>
        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (exiting || e.CloseReason == CloseReason.ApplicationExitCall || e.CloseReason == CloseReason.WindowsShutDown) return;
            e.Cancel = true;
            Hide();
        }
    }
}
