// DarkTheme.cs
// 全ウィンドウ共通のダークモード配色。フォームの生成後に DarkTheme.Apply(form) を呼ぶ。
// 状態を色で示すボタンなどは StateBack / IdleBack を使う。
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SynScanControl
{
    /// <summary>ちらつかないラベル（200 ms ごとに書き換える状態表示用）。</summary>
    public class BufferedLabel : Label
    {
        public BufferedLabel()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        }
    }

    /// <summary>
    /// 状態の表示を落ち着かせる。新しい値が holdSec 続いたときだけ表示を切り替える（1 フレームごとの OK / 見失いの往復で文字がちらつかないように）。
    /// </summary>
    public sealed class StableValue<T>
    {
        private readonly double holdSec;
        private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        private bool hasShown;
        private T shown, pending;
        private double pendingSince;

        public StableValue(double holdSec) { this.holdSec = holdSec; }

        public T Update(T v)
        {
            double now = clock.Elapsed.TotalSeconds;
            var eq = System.Collections.Generic.EqualityComparer<T>.Default;
            if (!hasShown) { hasShown = true; shown = pending = v; pendingSince = now; return shown; }
            if (eq.Equals(v, shown)) { pending = v; pendingSince = now; return shown; }
            if (!eq.Equals(v, pending)) { pending = v; pendingSince = now; }
            if (now - pendingSince >= holdSec) shown = v;
            return shown;
        }
    }

    public static class DarkTheme
    {
        public static readonly Color Back = Color.FromArgb(30, 30, 30);
        public static readonly Color Field = Color.FromArgb(45, 45, 48);
        public static readonly Color ButtonBack = Color.FromArgb(55, 55, 60);
        public static readonly Color Border = Color.FromArgb(90, 90, 95);
        public static readonly Color Fore = Color.FromArgb(225, 225, 225);
        public static readonly Color Disabled = Color.FromArgb(140, 140, 140);
        public static readonly Color Dim = Color.FromArgb(160, 160, 160);
        public static readonly Color Warn = Color.FromArgb(255, 120, 110);
        public static readonly Color Select = Color.FromArgb(0, 90, 160);
        /// <summary>ON・接続中など「動いている」状態の背景。</summary>
        public static readonly Color OnBack = Color.FromArgb(30, 110, 55);
        /// <summary>Slewing など注意を引く状態の背景（文字は黒にする）。</summary>
        public static readonly Color AttentionBack = Color.FromArgb(220, 190, 40);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        /// <summary>フォームと子コントロールすべてに配色を当て、タイトルバーも暗くする。</summary>
        public static void Apply(Form form)
        {
            ApplyTree(form);
            form.HandleCreated += (s, e) => DarkTitleBar(form.Handle);
            if (form.IsHandleCreated) DarkTitleBar(form.Handle);
        }

        /// <summary>タイトルバーを暗くする（WPF のパネルからも使う）。</summary>
        internal static void DarkTitleBar(IntPtr h)
        {
            int on = 1;
            try
            {
                if (DwmSetWindowAttribute(h, 20, ref on, 4) != 0) DwmSetWindowAttribute(h, 19, ref on, 4); // 20: Win10 20H1 以降、19: それ以前
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }

        /// <summary>ボタンの状態色。active なら color（文字色も合わせる）、そうでなければ通常のボタン色。</summary>
        public static void SetStateBack(Control c, bool active, Color color)
        {
            var back = active ? color : (c is ButtonBase ? ButtonBack : Back);
            var fore = active && color.GetBrightness() > 0.5f ? Color.Black : Fore;
            if (c.BackColor != back) c.BackColor = back;
            if (c.ForeColor != fore) c.ForeColor = fore;
        }

        /// <summary>
        /// 有効・無効を切り替える。NumericUpDown は無効にすると明るいグレーで描かれるので、
        /// 代わりに読み取り専用にして上下ボタンを止め、文字を灰色にする。
        /// </summary>
        public static void SetEnabled(Control c, bool enabled)
        {
            // チェックボックス・ラジオボタンも無効にすると暗い背景で読めない色になるので、
            // 有効のままクリックだけ止めて文字を灰色にする
            var cbx = c as CheckBox;
            var rb = c as RadioButton;
            if (cbx != null || rb != null)
            {
                if (!c.Enabled) c.Enabled = true;
                if (cbx != null) cbx.AutoCheck = enabled; else rb.AutoCheck = enabled;
                c.TabStop = enabled;
                c.ForeColor = enabled ? Fore : Disabled;
                return;
            }
            var nu = c as NumericUpDown;
            if (nu == null) { if (c.Enabled != enabled) c.Enabled = enabled; return; }
            if (!nu.Enabled) nu.Enabled = true;
            if (nu.ReadOnly == !enabled && nu.ForeColor == (enabled ? Fore : Disabled)) return;
            nu.ReadOnly = !enabled;
            nu.InterceptArrowKeys = enabled;
            nu.TabStop = enabled;
            foreach (Control ch in nu.Controls) if (!(ch is TextBox) && ch.GetType().Name == "UpDownButtons") ch.Enabled = enabled;
            nu.ForeColor = enabled ? Fore : Disabled;
            nu.BackColor = Field;
        }

        private static void DrawComboItem(object sender, DrawItemEventArgs e)
        {
            var cb = (ComboBox)sender;
            // 閉じた状態の表示部分（ComboBoxEdit）と空のときは選択色にしない
            bool sel = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0
                && e.Index >= 0 && cb.Enabled;
            using (var bg = new SolidBrush(sel ? Select : Field))
                e.Graphics.FillRectangle(bg, e.Bounds);
            if (e.Index >= 0)
                TextRenderer.DrawText(e.Graphics, cb.GetItemText(cb.Items[e.Index]), cb.Font, e.Bounds,
                    cb.Enabled ? Fore : Disabled, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        }

        /// <summary>個別に指定された意味のある文字色（注意の赤、補足の灰色）は、暗い背景で読める色に置き換える。</summary>
        private static Color MapFore(Color c)
        {
            if (c == Color.DimGray || c == Color.Gray || c == SystemColors.GrayText) return Dim;
            if (c == Color.Firebrick || c == Color.Red || c == Color.DarkRed) return Warn;
            return Fore;
        }

        private static void ApplyTree(Control c)
        {
            c.ForeColor = MapFore(c.ForeColor);
            var b = c as ButtonBase;
            var grid = c as PropertyGrid;
            if (b != null && (!(b is CheckBox || b is RadioButton) || (b is CheckBox && ((CheckBox)b).Appearance == Appearance.Button)))
            {
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderColor = Border;
                b.FlatAppearance.CheckedBackColor = Select;
                b.BackColor = ButtonBack;
                b.UseVisualStyleBackColor = false;
            }
            else if (c is TextBox || c is NumericUpDown || c is ComboBox || c is ListBox || c is ListView || c is RichTextBox)
            {
                c.BackColor = Field;
                var cb = c as ComboBox;
                if (cb != null)
                {
                    // 無効のときも暗い背景で描くため自前で描く（標準の描画は明るいグレーになる）
                    cb.FlatStyle = FlatStyle.Flat;
                    if (cb.DrawMode == DrawMode.Normal)
                    {
                        cb.DrawMode = DrawMode.OwnerDrawFixed;
                        cb.DrawItem += DrawComboItem;
                    }
                    DarkArrowPainter.Attach(cb, true);
                }
                var tb = c as TextBox;
                if (tb != null) tb.BorderStyle = BorderStyle.FixedSingle;
                var nu = c as NumericUpDown;
                if (nu != null)
                {
                    nu.BorderStyle = BorderStyle.FixedSingle;
                    // 読み取り専用（SetEnabled で無効扱い）のときはホイールで値を変えない
                    nu.MouseWheel += (s, e) => { var he = e as HandledMouseEventArgs; if (he != null && nu.ReadOnly) he.Handled = true; };
                    if (!nu.Enabled) SetEnabled(nu, false);
                    SelectAllOnFocus(nu);
                    foreach (Control ch in nu.Controls)
                        if (ch.GetType().Name == "UpDownButtons") DarkArrowPainter.Attach(ch, false);
                }
                var lb = c as ListBox;
                if (lb != null) lb.BorderStyle = BorderStyle.FixedSingle;
            }
            else if (grid != null)
            {
                grid.BackColor = Back;
                grid.ViewBackColor = Field;
                grid.ViewForeColor = Fore;
                grid.LineColor = ButtonBack;
                grid.CategoryForeColor = Fore;
                grid.CategorySplitterColor = ButtonBack;
                grid.HelpBackColor = Back;
                grid.HelpForeColor = Fore;
                grid.ViewBorderColor = Border;
                grid.HelpBorderColor = Border;
                grid.SelectedItemWithFocusBackColor = Select;
                grid.SelectedItemWithFocusForeColor = Color.White;
                return;
            }
            else if (c is PictureBox)
            {
                // 映像表示の黒はそのまま。既定色（Control）のものだけ暗くする
                if (c.BackColor == SystemColors.Control) c.BackColor = Back;
            }
            else c.BackColor = Back;
            foreach (Control ch in c.Controls) ApplyTree(ch);
        }

        /// <summary>
        /// フォーカスが来たら文字を全選択する（Tab でもクリックでも）。そのまま数字を打てば置き換わる。
        /// クリックは MouseDown でカーソルが置かれて選択が消えるので、入った直後の最初のクリックだけ選び直す。
        /// </summary>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<NumericUpDown, object> selectAllAttached =
            new System.Runtime.CompilerServices.ConditionalWeakTable<NumericUpDown, object>();

        public static void SelectAllOnFocus(NumericUpDown nu)
        {
            object dummy;
            if (selectAllAttached.TryGetValue(nu, out dummy)) return;
            selectAllAttached.Add(nu, null);
            bool justEntered = false;
            Action selectAll = () => { if (!nu.ReadOnly) nu.Select(0, nu.Text.Length); };
            nu.Enter += (s, e) =>
            {
                justEntered = true;
                if (nu.IsHandleCreated) nu.BeginInvoke(selectAll);
            };
            nu.MouseUp += (s, e) =>
            {
                if (!justEntered) return;
                justEntered = false;
                selectAll();
            };
            nu.Leave += (s, e) => justEntered = false;
        }
    }
}
