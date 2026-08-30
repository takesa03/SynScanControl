using ASCOM.DeviceInterface;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using static System.Windows.Forms.VisualStyles.VisualStyleElement;

namespace SynScanControl
{
    internal class SatelliteTracker_util
    {
        public const int WM_LBUTTONDOWN = 0x201;
        public const int WM_LBUTTONUP = 0x202;
        public const int MK_LBUTTON = 0x0001;
        public static int GWL_STYLE = -16;

        [DllImport("user32.dll")]
        public static extern int SendMessage(IntPtr hWnd, uint Msg, uint wParam, uint lParam);

        [DllImport("user32.dll")]
        public static extern IntPtr FindWindowEx(IntPtr hWnd, IntPtr hwndChildAfter, string lpszClass, string lpszWindow);

        [DllImport("user32")]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        //delegate
        static UpdateSatelliteTrackerInfo _UpdateSatelliteTrackerInfo;

        static public void Setup_delegate(FormMain f)
        {
            _UpdateSatelliteTrackerInfo = new UpdateSatelliteTrackerInfo(f.UpdateSatelliteTrackerInfo);
        }

        /// <summary>
        /// SatelliteTrackerアプリのウィンドウを検索する
        /// </summary>
        public static void FindSatelliteTracker()
        {
            try
            {
                // トップウィンドウのウィンドウハンドル
                Process[] searchWin = Process.GetProcessesByName(Properties.Settings.Default.SatelliteTracker_Caption);
                //Debug.WriteLine(searchWin.Length);
                var mainWindowHandle = searchWin[0].MainWindowHandle;

                //メインウィンドウのキャプション表示
                Window main = GetWindow(mainWindowHandle);
                _UpdateSatelliteTrackerInfo(main.Title);

                // 操作対象のボタンを探す
                FindTargetButton(GetWindow(mainWindowHandle));

                // マウスを押して放す
                //SendMessage(SpeedUpButton, WM_LBUTTONDOWN, MK_LBUTTON, 0x000A000A);
                //SendMessage(SpeedUpButton, WM_LBUTTONUP, 0x00000000, 0x000A000A);
            } catch (Exception ex)
            {
                
                //ハンドルをリセット
                UpButton = new IntPtr();
                DownButton = new IntPtr();
                LeftButton = new IntPtr();
                RightButton = new IntPtr();
                SpeedUpButton = new IntPtr();
                SpeedDownButton = new IntPtr();
                _UpdateSatelliteTrackerInfo("");

                MessageBox.Show("SatelliteTrackerが見つかりません", "FindSatelliteTracker", MessageBoxButtons.OK, MessageBoxIcon.Error);

            }
        }

        public static IntPtr LeftButton;
        public static IntPtr RightButton;
        public static IntPtr UpButton;
        public static IntPtr DownButton;
        public static IntPtr SpeedUpButton;
        public static IntPtr SpeedDownButton;

        /// <summary>
        /// ボタン検索を行いウィンドウハンドルを取得する
        /// </summary>
        /// <param name="top"></param>
        public static void FindTargetButton(Window top)
        {
            try
            {
                LeftButton = new IntPtr();
                RightButton = new IntPtr();
                UpButton = new IntPtr();
                DownButton = new IntPtr();
                SpeedUpButton = new IntPtr();
                SpeedDownButton = new IntPtr();

                List<Window> slewing=null;


                var all = GetAllChildWindows(top, new List<Window>());
                foreach (Window win in all)
                {
                    if (win.Title.Equals("Slewing"))
                    {
                        slewing = EnumChildWindows(win.hWnd).ToList();
                        break;
                    }
                }
                //Slewingパネル直下のウィンドウを検索する
                if (!(slewing is null))
                {
                    foreach (Window win in slewing)
                    {
                        if (win.Title is null)
                        {
                            var slewing_panel = GetAllChildWindows(win, new List<Window>());
                            switch (slewing_panel.Count)
                            {
                                case 5: //方向
                                    //if (slewing_panel[0].Title.Equals(""))
                                    if (slewing_panel[1].Title.Equals("+")) RightButton = slewing_panel[1].hWnd;
                                    if (slewing_panel[2].Title.Equals("+")) UpButton = slewing_panel[2].hWnd;
                                    if (slewing_panel[3].Title.Equals("-")) LeftButton = slewing_panel[3].hWnd;
                                    if (slewing_panel[4].Title.Equals("-")) DownButton = slewing_panel[4].hWnd;
                                    break;
                                case 4: //スピード
                                    //if (slewing_panel[0].Title.Equals(""))
                                    if (slewing_panel[1].Title.Equals("-")) SpeedDownButton = slewing_panel[1].hWnd;
                                    if (slewing_panel[2].Title.Equals("+")) SpeedUpButton = slewing_panel[2].hWnd;
                                    break;
                            }
                        }
                    }
                }

            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex.Message);
            }
            //return all.Where(x => x.ClassName == "Button").Skip(9).First().hWnd;
        }


        /// <summary>
        /// 指定したウィンドウの全ての子孫ウィンドウを取得し、リストに追加する
        /// </summary>
        /// <param name="parent"></param>
        /// <param name="dest"></param>
        /// <returns></returns>
        public static List<Window> GetAllChildWindows(Window parent, List<Window> dest)
        {
            dest.Add(parent);
            EnumChildWindows(parent.hWnd).ToList().ForEach(x => GetAllChildWindows(x, dest));
            return dest;
        }

        /// <summary>
        /// 与えた親ウィンドウの直下にある子ウィンドウを列挙する（孫ウィンドウは見つけてくれない）
        /// </summary>
        /// <param name="hParentWindow"></param>
        /// <returns></returns>
        public static IEnumerable<Window> EnumChildWindows(IntPtr hParentWindow)
        {
            IntPtr hWnd = IntPtr.Zero;
            while ((hWnd = FindWindowEx(hParentWindow, hWnd, null, null)) != IntPtr.Zero) { yield return GetWindow(hWnd); }
        }

        /// <summary>
        /// ウィンドウハンドルを渡すと、ウィンドウテキスト（ラベルなど）、クラス、スタイルを取得してWindowsクラスに格納して返す
        /// </summary>
        /// <param name="hWnd"></param>
        /// <returns></returns>
        public static Window GetWindow(IntPtr hWnd)
        {
            int textLen = GetWindowTextLength(hWnd);
            string windowText = null;
            if (0 < textLen)
            {
                //ウィンドウのタイトルを取得する
                StringBuilder windowTextBuffer = new StringBuilder(textLen + 1);
                GetWindowText(hWnd, windowTextBuffer, windowTextBuffer.Capacity);
                windowText = windowTextBuffer.ToString();
            }

            //ウィンドウのクラス名を取得する
            StringBuilder classNameBuffer = new StringBuilder(256);
            GetClassName(hWnd, classNameBuffer, classNameBuffer.Capacity);

            // スタイルを取得する
            int style = GetWindowLong(hWnd, GWL_STYLE);
            return new Window() { hWnd = hWnd, Title = windowText, ClassName = classNameBuffer.ToString(), Style = style };
        }

        public static void Move(string direction)
        {
            switch (direction)
            {
                case "U":
                    SendMessage(UpButton, WM_LBUTTONDOWN, MK_LBUTTON, 0x000A000A);
                    break;
                case "~U":
                    SendMessage(UpButton, WM_LBUTTONUP, 0x00000000, 0x000A000A);
                    break;

                case "D":
                    SendMessage(DownButton, WM_LBUTTONDOWN, MK_LBUTTON, 0x000A000A);
                    break;
                case "~D":
                    SendMessage(DownButton, WM_LBUTTONUP, 0x00000000, 0x000A000A);
                    break;

                case "L":
                    SendMessage(LeftButton, WM_LBUTTONDOWN, MK_LBUTTON, 0x000A000A);
                    break;
                case "~L":
                    SendMessage(LeftButton, WM_LBUTTONUP, 0x00000000, 0x000A000A);
                    break;

                case "R":
                    SendMessage(RightButton, WM_LBUTTONDOWN, MK_LBUTTON, 0x000A000A);
                    break;
                case "~R":
                    SendMessage(RightButton, WM_LBUTTONUP, 0x00000000, 0x000A000A);
                    break;

                case "SU":
                    SendMessage(SpeedUpButton, WM_LBUTTONDOWN, MK_LBUTTON, 0x000A000A);
                    break;
                case "~SU":
                    SendMessage(SpeedUpButton, WM_LBUTTONUP, 0x00000000, 0x000A000A);
                    break;

                case "SD":
                    SendMessage(SpeedDownButton, WM_LBUTTONDOWN, MK_LBUTTON, 0x000A000A);
                    break;
                case "~SD":
                    SendMessage(SpeedDownButton, WM_LBUTTONUP, 0x00000000, 0x000A000A);
                    break;

            }

        }
    }

    class Window
    {
        public string ClassName;
        public string Title;
        public IntPtr hWnd;
        public int Style;
    }
}
