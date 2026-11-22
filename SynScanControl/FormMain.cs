using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Diagnostics;
using System.Runtime.InteropServices;
using ASCOM.DriverAccess;
using ASCOM.Utilities;
using System.Security.Policy;
using SynScanControl.Properties;

namespace SynScanControl
{
    delegate void UpdateTelescopeInfo(Telescope T,Util U);
    delegate void UpdateTextBoxSynScanInfo(string text);
    delegate void UpdateSatelliteTrackerInfo(string text);

    public partial class FormMain : Form
    {
        public FormMain()
        {
            int memChangeSizeIndex = Properties.Settings.Default.ChangeSizeIndex;

            InitializeComponent();
            Ascom_util.Setup_delegate(this);
            SatelliteTracker_util.Setup_delegate(this);

            //labelクリア
            labelDriverInfo.Text = "";
            labelSatelliteTracker.Text = "";

            //ROIサイズ
            List<RoiSize> roiSizes= new List<RoiSize>();
            roiSizes.Add(new RoiSize(1920, 1080));
            roiSizes.Add(new RoiSize(1080, 1080));
            roiSizes.Add(new RoiSize(800, 800));
            roiSizes.Add(new RoiSize(800, 600));
            roiSizes.Add(new RoiSize(600, 600));
            roiSizes.Add(new RoiSize(480, 480));
            roiSizes.Add(new RoiSize(320, 320));
            comboBoxChangeSize.DataSource=roiSizes;
            //comboBoxChangeSize.SelectedIndex = Properties.Settings.Default.ChangeSizeIndex;
            comboBoxChangeSize.SelectedIndex = memChangeSizeIndex;

            trackBarGain.Value = int.Parse(Properties.Settings.Default.Gain);
            trackBarExposure.Value = int.Parse(Properties.Settings.Default.Exposure);

            AddGuideCameraButton();
            DarkTheme.Apply(this);
        }

        // ---- Phase 1〜2: 映像入力画面（FormGuideCamera）を開くボタン。ガイド用とメイン用を別々に開ける ----
        private FormGuideCamera formGuideVideo, formMainVideo;
        private FormAutoCenter formAutoCenter; // Phase 4

        private void AddGuideCameraButton()
        {
            // textBoxSynScanInfo は下端に Anchor されているので、広げた分だけ縮めてボタンの場所を空ける
            int y = ClientSize.Height + 4;
            ClientSize = new System.Drawing.Size(Math.Max(ClientSize.Width, 510), ClientSize.Height + 36);
            textBoxSynScanInfo.Height -= 36;
            var buttonGuide = new Button
            {
                Text = "ガイド映像（新）…",
                Location = new System.Drawing.Point(12, y),
                Size = new System.Drawing.Size(150, 28),
            };
            var buttonMain = new Button
            {
                Text = "メイン映像（取り込み）…",
                Location = new System.Drawing.Point(170, y),
                Size = new System.Drawing.Size(170, 28),
            };
            var buttonAuto = new Button
            {
                Text = "自動センタリング…",
                Location = new System.Drawing.Point(348, y),
                Size = new System.Drawing.Size(150, 28),
            };
            buttonGuide.Click += (s, e) => ShowVideoForm(ref formGuideVideo, VideoRole.Guide);
            buttonMain.Click += (s, e) => ShowVideoForm(ref formMainVideo, VideoRole.Main);
            buttonAuto.Click += (s, e) =>
            {
                if (formAutoCenter == null || formAutoCenter.IsDisposed)
                {
                    formAutoCenter = new FormAutoCenter();
                    formAutoCenter.Location = new System.Drawing.Point(Right, Top);
                }
                formAutoCenter.Show();
                formAutoCenter.Activate();
            };
            // U2: ISS 追尾パネル（WPF）。接続・校正・映像源の設定は上の 3 つの画面で行う
            ClientSize = new System.Drawing.Size(Math.Max(ClientSize.Width, 650), ClientSize.Height);
            var buttonPanel = new Button
            {
                Text = "ISS 追尾パネル…",
                Location = new System.Drawing.Point(506, y),
                Size = new System.Drawing.Size(132, 28),
            };
            buttonPanel.Click += (s, e) => TrackingPanel.ShowPanel(
                () => buttonAuto.PerformClick(), () => buttonGuide.PerformClick(), () => buttonMain.PerformClick());
            foreach (var b in new[] { buttonGuide, buttonMain, buttonAuto, buttonPanel })
            {
                b.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
                Controls.Add(b);
                b.BringToFront();
            }
            FormClosed += (s, e) =>
            {
                // パネルのプレビューのスレッドを先に止める（手動中なら rate 0 を送る）
                TrackingPanel.CloseIfOpen();
                // 自動補正を先に止める（rate 0 を送る）
                if (formAutoCenter != null && !formAutoCenter.IsDisposed) formAutoCenter.Close();
                if (formGuideVideo != null && !formGuideVideo.IsDisposed) formGuideVideo.Close();
                if (formMainVideo != null && !formMainVideo.IsDisposed) formMainVideo.Close();
                VideoSession.CloseAll(); // 画面を閉じた後も開いている映像源があれば閉じる
                try { GuideCamera.Shutdown(); } catch (DllNotFoundException) { }
            };
        }

        private static void ShowVideoForm(ref FormGuideCamera form, VideoRole role)
        {
            if (form == null || form.IsDisposed) form = new FormGuideCamera(role);
            form.Show();
            form.Activate();
        }


        private void buttonTest_Click(object sender, EventArgs e)
        {
            //int ret = fnSVBONYDLL();
            int ret = SvbonyDll.test();
            MessageBox.Show($"Return Code {ret.ToString()}");

        }


        private void buttonStart_Click(object sender, EventArgs e)
        {
            //Detectorの反映
            //SvbonyDll.setDetector(0);
            comboBoxDetector_SelectedIndexChanged(buttonStart, new EventArgs());

            int ret = SvbonyDll.open();
            //timer1.Interval = 1000;
            if (ret == 0)
            {
                //パラメータ取得
                try {
                    ret = SvbonyDll.getParams(ref param);
                    trackBarGain.Minimum = param.gain_min;
                    trackBarGain.Maximum = param.gain_max;
                    //trackBarGain.Value = param.gain;
                    trackBarExposure.Minimum = param.exposure_min/1000;
                    trackBarExposure.Maximum = param.exposure_max/1000;
                    if (trackBarExposure.Minimum <= 0) 
                        trackBarExposure.Minimum = 1; //最低1msに設定
                    if (trackBarExposure.Maximum > int.Parse(Settings.Default.Exposure_Max))
                        trackBarExposure.Maximum = int.Parse(Settings.Default.Exposure_Max); //上限を超える場合
                }
                catch (Exception ex)
                {
                    Debug.WriteLine(ex.Message);
                }

                buttonChangeSize_Click(buttonChangeSize, new EventArgs());

                Application.DoEvents();
                //timer1.Interval = Properties.Settings.Default.Svbony_Interval;
                timer1.Interval = 
                    int.Parse(Properties.Settings.Default.Exposure) 
                    + Properties.Settings.Default.Svbony_Interval_Add;
                timer1.Start();

                buttonChangeSize.Enabled = true;
                buttonStop.Enabled = true;
                buttonStart.Enabled = false;
            } else
            {
                MessageBox.Show($"Error {ret.ToString()}", "Start", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }

        }

        static private bool take_task_run_flag = false;
        
        private void buttonTake_Click(object sender, EventArgs e)
        {
            ////int ret = take();
            ////if (ret != 0)
            ////{
            ////    MessageBox.Show(ret.ToString());
            ////}

            //if (!take_task_run_flag)
            //{
            //    take_task_run_flag = true;
            //    timer1.Interval = 1000;
            //    timer1.Start();

            //}
            //else
            //{
            //    take_task_run_flag = false;
            //    timer1.Stop();
            //    //timer1.Enabled = false;
            //}
        }

        private void buttonStop_Click(object sender, EventArgs e)
        {
            timer1.Stop();
            int ret = SvbonyDll.close();

            buttonStart.Enabled = true;
            buttonStop.Enabled=false;
            buttonChangeSize.Enabled = false;

            if (ret!=0)
                MessageBox.Show($"Error {ret.ToString()}","Stop",MessageBoxButtons.OK,MessageBoxIcon.Error);
        }

        static private SvbonyDllParamData param= new SvbonyDllParamData();
        static RoiSize roiSize;
        //static System.IntPtr m_ptr;
        static int detectorIndex;

        /// <summary>
        /// 画像取得
        /// </summary>
        /// <returns></returns>
        static private SvbonyDllTestData Take_proc()
        {

            // アンマネージド配列のメモリ確保
            //m_ptr = Marshal.AllocCoTaskMem(Marshal.SizeOf(typeof(SvbonyDllData)) );

            SvbonyDllTestData data = new SvbonyDllTestData();
            data.test1 = 0;
            data.test2 = 0;
            data.test3 = 0.0;

            if (take_task_run_flag)
                return data;
            else
                take_task_run_flag = true;

            try
            {
                int ret = SvbonyDll.take(ref data);
            } catch (Exception ex)
            {
                Debug.WriteLine(ex.Message);
            }
            //SvbonyDll.takeAPicture(m_ptr);

            //SvbonyDllData data = (SvbonyDllData)Marshal.PtrToStructure(m_ptr, typeof(SvbonyDllData));
            //return ret;

            // アンマネージドのメモリを解放 
            //Marshal.FreeCoTaskMem(m_ptr);

            //パラメータ取得テスト
            //param.cameraID = 0;
            //param.width = 0;
            //param.height = 0;
            try
            {
                //int ret = SvbonyDll.getParams(ref param);
                //Debug.Print($"cameraID= {param.cameraID}");
                //Debug.Print($"width= {param.width}");
                //Debug.Print($"height= {param.height}");
                //Debug.Print($"gain= {param.gain}");
                //Debug.Print($"exposure= {param.exposure}");

                //パラメータ変更
                if (isChangeSize)
                {
                    int ret2 = SvbonyDll.setSize(roiSize.width, roiSize.height);
                    ret2 = SvbonyDll.setGain(int.Parse(Properties.Settings.Default.Gain));
                    ret2 = SvbonyDll.setExposure((long.Parse(Properties.Settings.Default.Exposure))*1000);
                    ret2 = SvbonyDll.getParams(ref param); //変更後のパラメータ値取得
                    //SvbonyDll.setDetector(detectorIndex);
                    isChangeSize = false;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex.Message);
            }

            take_task_run_flag = false;
            return data;
        }

        Task<SvbonyDllTestData> take_task=new Task<SvbonyDllTestData>(()=> { return Take_proc(); });
        private void timer1_Tick(object sender, EventArgs e)
        {
            try
            {
                //if (take_task is null)
                //{
                //    take_task = Task.Run(() => {
                //        return take_proc();
                //    });
                //} else if (!(take_task.Status == TaskStatus.Running))
                //{
                //    //take_task.Dispose();
                //    take_task = Task.Run(() => { 
                //        return take_proc(); 
                //    });
                //}
                Application.DoEvents();
                if (!take_task_run_flag)
                {
                    //Debug.WriteLine("Running Flag=false");
                    if (!(take_task.Status == TaskStatus.Running))
                    {
                        take_task = new Task<SvbonyDllTestData>(() => { return Take_proc(); });
                        take_task.Start();
                        //take_task.Wait();
                        Debug.WriteLine($"{take_task.Result.test1} {take_task.Result.test2} {take_task.Result.test3}");
                        //Debug.WriteLine($"{take_task.Result.test1} {take_task.Result.test2} ");
                    }
                    else
                    {
                        Debug.WriteLine("Running");
                    }
                }
                else
                {
                    Debug.WriteLine("Running Flag=true");
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex.Message);
            }
        }

        private void buttonAscomTest_Click(object sender, EventArgs e)
        {
            Ascom_util.DriverAccessExamples();
        }

        private void buttonSynScan_Click(object sender, EventArgs e)
        {
            //ascom_util.SynScanTest(ref textBoxSynScanInfo);
            if (Ascom_util.SynScanTest())
            {
                timer2.Interval = Properties.Settings.Default.Ascom_Interval;
                timer2.Start();
            } else
            {
                timer2.Stop();
            }
        }
        private void timer2_Tick(object sender, EventArgs e)
        {
            Ascom_util.UpdateUI();
        }

        public void UpdateTelescopeInfo(Telescope T,Util U)
        {
            try
            {
                //接続中のハイライト表示
                DarkTheme.SetStateBack(pictureBoxSynScan, T.Connected, DarkTheme.Select);

                if (T.Connected)
                {
                    //接続時のみ実行
                    //旋回表示
                    DarkTheme.SetStateBack(buttonSlewing, T.Slewing, DarkTheme.AttentionBack);
                    //恒星追尾駆動
                    DarkTheme.SetStateBack(buttonTracking, T.Tracking, DarkTheme.AttentionBack);

                    //UTC
                    textBoxUTC.Text = T.UTCDate.ToString("yyyy/MM/dd HH:mm:ss");

                    textBoxAzimuth.Text = U.DegreesToDMS(T.Azimuth, "°", "’ ", "”", 4);
                    textBoxAltitude.Text = U.DegreesToDMS(T.Altitude, "°", "’ ", "”", 4);
                    textBoxRightAscension.Text = U.HoursToHMS(T.RightAscension, "h ", "m ", "s", 4);
                    textBoxDeclination.Text = U.DegreesToDMS(T.Declination, "°", "’ ", "”", 4);
                }
                else
                {
                    //旋回表示
                    DarkTheme.SetStateBack(buttonSlewing, false, DarkTheme.AttentionBack);
                    //恒星追尾駆動
                    DarkTheme.SetStateBack(buttonTracking, false, DarkTheme.AttentionBack);
                }

                //接続・非接続で実行
                labelDriverInfo.Text = T.DriverInfo;

            } catch (Exception ex)
            {
                Debug.WriteLine(ex.Message);
            }
            
        }

        public void UpdateTextBoxSynScanInfo(string text)
        {
            try
            {
                if (text.Equals("$CLR"))
                {
                    textBoxSynScanInfo.Text = "";
                }
                else
                {
                    textBoxSynScanInfo.Text += text;
                }
            } catch (Exception ex)
            {
                Debug.WriteLine(ex.Message);
            }
        }


        public void UpdateSatelliteTrackerInfo(string text)
        {
            try
            {
                labelSatelliteTracker.Text = text;
                //接続中のハイライト表示
                DarkTheme.SetStateBack(pictureBoxSatelliteTracker, !text.Equals(""), DarkTheme.Select);

                Application.DoEvents();
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex.Message);
            }
        }

        // 方向ボタンを押している間は自動センタリングを止める（FR-G6）。Begin は自動補正の rate 0 を送ってから戻る
        private void button_MouseDown(object sender, MouseEventArgs e)
        {
            ManualOverride.Begin();
            Ascom_util.Move(((Button)sender).Tag.ToString());
        }
        private void button_MouseUp(object sender, MouseEventArgs e)
        {
            try { Ascom_util.Move($"~{((Button)sender).Tag.ToString()}"); }
            finally { ManualOverride.End(); }
        }


        private void buttonSatelliteTrackerTest_Click(object sender, EventArgs e)
        {
            SatelliteTracker_util.FindSatelliteTracker();
        }

        private void buttonSatellite_MouseDown(object sender, MouseEventArgs e)
        {
            ManualOverride.Begin();
            SatelliteTracker_util.Move(((Button)sender).Tag.ToString());
        }

        private void buttonSatellite_MouseUp(object sender, MouseEventArgs e)
        {
            try { SatelliteTracker_util.Move($"~{((Button)sender).Tag.ToString()}"); }
            finally { ManualOverride.End(); }
        }

        static bool isChangeSize = false;
        private void buttonChangeSize_Click(object sender, EventArgs e)
        {
            if (!isChangeSize)
            {
                roiSize = (RoiSize)this.comboBoxChangeSize.SelectedItem;
                isChangeSize = true;
            }
        }

        private void trackBarGain_Scroll(object sender, EventArgs e)
        {
            Properties.Settings.Default.Gain = trackBarGain.Value.ToString();
            Properties.Settings.Default.Save();
            isChangeSize = true;
        }


        private void textBoxGain_KeyPress(object sender, KeyPressEventArgs e)
        {
            if (e.KeyChar=='\r')
            {
                //Enterの場合スライダーに反映する
                textBoxGain.SelectionStart= 0;
                textBoxGain.SelectionLength = textBoxGain.Text.Length;
                try
                {
                    if (int.Parse(textBoxGain.Text) > trackBarGain.Maximum)
                    {
                        trackBarGain.Value = trackBarGain.Maximum;
                    }
                    else if (int.Parse(textBoxGain.Text) < trackBarGain.Minimum)
                    {
                        trackBarGain.Value = trackBarGain.Minimum;
                    }
                    else
                    {
                        trackBarGain.Value = int.Parse(textBoxGain.Text);
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine(ex.Message);
                }
                trackBarGain_Scroll(textBoxGain, new EventArgs());
            }
        }

        private void comboBoxChangeSize_SelectedIndexChanged(object sender, EventArgs e)
        {
            Properties.Settings.Default.ChangeSizeIndex = comboBoxChangeSize.SelectedIndex;
            Properties.Settings.Default.Save();
        }

        private void textBoxExposure_KeyPress(object sender, KeyPressEventArgs e)
        {
            if (e.KeyChar == '\r')
            {
                //Enterの場合スライダーに反映する
                textBoxExposure.SelectionStart = 0;
                textBoxExposure.SelectionLength = textBoxExposure.Text.Length;
                try
                {
                    if (int.Parse(textBoxExposure.Text) > trackBarExposure.Maximum)
                    {
                        trackBarExposure.Value = trackBarExposure.Maximum;
                    }
                    else if (int.Parse(textBoxExposure.Text) < trackBarExposure.Minimum)
                    {
                        trackBarExposure.Value = trackBarExposure.Minimum;
                    }
                    else
                    {
                        trackBarExposure.Value = int.Parse(textBoxExposure.Text);
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine(ex.Message);
                }
                trackBarExposure_Scroll(textBoxExposure, new EventArgs());
            }
        }

        private void trackBarExposure_Scroll(object sender, EventArgs e)
        {
            Properties.Settings.Default.Exposure = trackBarExposure.Value.ToString();
            Properties.Settings.Default.Save();
            timer1.Interval= timer1.Interval = 
                int.Parse(Properties.Settings.Default.Exposure)
                + Properties.Settings.Default.Svbony_Interval_Add;
            isChangeSize = true;

        }

        private void comboBoxDetector_SelectedIndexChanged(object sender, EventArgs e)
        {
            Properties.Settings.Default.Save();
            detectorIndex= comboBoxDetector.SelectedIndex;
            SvbonyDll.setDetector(detectorIndex);
            //isChangeSize = true;
        }

        private void buttonWB_Click(object sender, EventArgs e)
        {
            SvbonyDll.whiteBalance();
        }
    }
    
 
}
