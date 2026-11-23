using System;
using System.Drawing;
using System.Reflection;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace SynScanControl
{
    /// <summary>バージョン表示とアプリのアイコン（exe に埋め込んだ AppIcon.ico）。</summary>
    internal static class AppInfo
    {
        /// <summary>ウィンドウのタイトルに付けるバージョン（例: v1.0.0.12）。</summary>
        public static string VersionText
        {
            get
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                return v == null ? "" : "v" + v;
            }
        }

        private static Icon icon;

        /// <summary>exe のアイコン（WinForms の Form.Icon 用）。取れなければ null。</summary>
        public static Icon Icon
        {
            get
            {
                if (icon == null)
                {
                    try { icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); }
                    catch (Exception) { }
                }
                return icon;
            }
        }

        /// <summary>WPF の Window.Icon 用。取れなければ null。</summary>
        public static BitmapSource WpfIcon
        {
            get
            {
                var i = Icon;
                if (i == null) return null;
                try
                {
                    var src = Imaging.CreateBitmapSourceFromHIcon(i.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    return src;
                }
                catch (Exception) { return null; }
            }
        }
    }
}
