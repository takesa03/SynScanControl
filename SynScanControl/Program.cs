using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SynScanControl
{
    internal static class Program
    {
        /// <summary>
        /// アプリケーションのメイン エントリ ポイントです。
        /// </summary>
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new AppContext());
        }
    }

    /// <summary>
    /// U3: 起動すると ISS 追尾パネルを開き、パネルが閉じたら後始末をしてアプリを終える。
    /// セットアップ（FormSetup）と旧メイン画面（FormMain）はパネルの「設定…」「その他…」で開く。どちらも閉じてもアプリは終わらない。
    /// </summary>
    internal sealed class AppContext : ApplicationContext
    {
        private FormMain formMain;

        public AppContext()
        {
            TrackingPanel.PanelClosed += OnPanelClosed;
            TrackingPanel.TopmostChanged += OnPanelTopmostChanged;
            TrackingPanel.ShowPanel(FormSetup.ShowSetup, ShowFormMain);
            OnPanelTopmostChanged(TrackingPanel.PanelTopmost);
        }

        /// <summary>パネルの「最前面」に、セットアップと旧メイン画面を合わせる（パネルの後ろに隠れないように）。</summary>
        private void OnPanelTopmostChanged(bool on)
        {
            FormSetup.SetTopMost(on);
            if (formMain != null && !formMain.IsDisposed) formMain.TopMost = on;
        }

        private void ShowFormMain()
        {
            if (formMain == null || formMain.IsDisposed) formMain = new FormMain();
            formMain.TopMost = TrackingPanel.PanelTopmost;
            formMain.Show();
            if (formMain.WindowState == FormWindowState.Minimized) formMain.WindowState = FormWindowState.Normal;
            formMain.Activate();
        }

        /// <summary>終了の順番：パネル（済み）→ セットアップ → 旧メイン画面 → 自動補正（OFF、rate 0、切断）→ 映像源 → DLL。</summary>
        private void OnPanelClosed()
        {
            TrackingPanel.PanelClosed -= OnPanelClosed;
            TrackingPanel.TopmostChanged -= OnPanelTopmostChanged;
            FormSetup.DisposeIfCreated();
            if (formMain != null && !formMain.IsDisposed) formMain.Close();
            AutoCenterSession.ShutdownCurrent();
            VideoSession.CloseAll();
            try { GuideCamera.Shutdown(); } catch (DllNotFoundException) { }
            ExitThread();
        }
    }
}
