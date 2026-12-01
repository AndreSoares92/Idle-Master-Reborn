using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using IdleMasterReborn.Properties;
using Microsoft.Win32;

namespace IdleMasterReborn
{
    internal static class ThemeManager
    {
        private const string PersonalizeKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;
        private const int DwmwaUseImmersiveDarkMode = 20;
        private const int LvmGetHeader = 0x101F;
        private const int LvmSetExtendedListViewStyle = 0x1036;
        private const int LvsExDoubleBuffer = 0x00010000;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("uxtheme.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string pszSubAppName, string pszSubIdList);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        internal static bool IsWindowsDarkTheme()
        {
            try
            {
                object value = Registry.GetValue(PersonalizeKey, "AppsUseLightTheme", 1);
                if (value is int)
                {
                    return (int)value == 0;
                }
            }
            catch
            {
            }

            return false;
        }

        internal static void ApplyThemeSetting()
        {
            string mode = Settings.Default.themeMode;
            bool isDark;

            if (string.Equals(mode, "dark", StringComparison.OrdinalIgnoreCase))
            {
                isDark = true;
            }
            else if (string.Equals(mode, "light", StringComparison.OrdinalIgnoreCase))
            {
                isDark = false;
            }
            else
            {
                isDark = IsWindowsDarkTheme();
            }

            Settings.Default.customTheme = isDark;
            Settings.Default.whiteIcons = isDark;
        }

        internal static void ApplyTitleBarTheme(Form form, bool isDark)
        {
            if (form == null || !form.IsHandleCreated)
            {
                return;
            }

            try
            {
                int useImmersiveDarkMode = isDark ? 1 : 0;
                if (DwmSetWindowAttribute(form.Handle, DwmwaUseImmersiveDarkMode, ref useImmersiveDarkMode, sizeof(int)) != 0)
                {
                    DwmSetWindowAttribute(form.Handle, DwmwaUseImmersiveDarkModeBefore20H1, ref useImmersiveDarkMode, sizeof(int));
                }
            }
            catch
            {
            }
        }

        internal static ToolStripRenderer CreateMenuRenderer(bool isDark)
        {
            if (isDark)
            {
                return new DarkMenuRenderer();
            }
            return new ToolStripProfessionalRenderer();
        }

        internal static void ApplyVisualPolish(Form form, bool isDark)
        {
            if (form == null)
            {
                return;
            }

            ApplyTitleBarTheme(form, isDark);

            if (form.Font.Name != "Segoe UI")
            {
                form.Font = new Font("Segoe UI", 8.5F, FontStyle.Regular);
            }

            StyleControls(form.Controls, isDark);
        }

        private static void StyleControls(Control.ControlCollection controls, bool isDark)
        {
            foreach (Control ctrl in controls)
            {
                var btn = ctrl as Button;
                if (btn != null)
                {
                    btn.Paint -= DarkDisabledButton_Paint;
                    if (isDark)
                    {
                        btn.FlatStyle = FlatStyle.Flat;
                        btn.BackColor = Color.FromArgb(48, 48, 48);
                        btn.ForeColor = Settings.Default.colorTxt;
                        btn.FlatAppearance.BorderColor = Color.FromArgb(80, 80, 80);
                        btn.FlatAppearance.BorderSize = 1;
                        btn.FlatAppearance.MouseOverBackColor = Color.FromArgb(66, 66, 66);
                        btn.FlatAppearance.MouseDownBackColor = Color.FromArgb(82, 82, 82);
                        btn.Paint += DarkDisabledButton_Paint;
                    }
                    else
                    {
                        btn.FlatStyle = FlatStyle.Standard;
                        btn.UseVisualStyleBackColor = true;
                        btn.ForeColor = Settings.Default.colorTxtOriginal;
                    }
                }

                var txt = ctrl as TextBox;
                if (txt != null)
                {
                    txt.BorderStyle = BorderStyle.FixedSingle;
                    if (isDark)
                    {
                        txt.BackColor = Color.FromArgb(45, 45, 45);
                        txt.ForeColor = Settings.Default.colorTxt;
                    }
                    else
                    {
                        txt.BackColor = SystemColors.Window;
                        txt.ForeColor = Settings.Default.colorTxtOriginal;
                    }
                }

                var nud = ctrl as NumericUpDown;
                if (nud != null)
                {
                    if (isDark)
                    {
                        nud.BackColor = Color.FromArgb(45, 45, 45);
                        nud.ForeColor = Settings.Default.colorTxt;
                    }
                    else
                    {
                        nud.BackColor = SystemColors.Window;
                        nud.ForeColor = Settings.Default.colorTxtOriginal;
                    }
                }

                var cbo = ctrl as ComboBox;
                if (cbo != null)
                {
                    if (isDark)
                    {
                        cbo.FlatStyle = FlatStyle.Flat;
                        cbo.BackColor = Color.FromArgb(45, 45, 45);
                        cbo.ForeColor = Settings.Default.colorTxt;
                    }
                    else
                    {
                        cbo.FlatStyle = FlatStyle.Standard;
                        cbo.BackColor = SystemColors.Window;
                        cbo.ForeColor = Settings.Default.colorTxtOriginal;
                    }
                }

                var lst = ctrl as ListBox;
                if (lst != null)
                {
                    lst.BorderStyle = BorderStyle.FixedSingle;
                    ApplyScrollBarTheme(lst, isDark);
                    if (isDark)
                    {
                        lst.BackColor = Color.FromArgb(32, 32, 32);
                        lst.ForeColor = Settings.Default.colorTxt;
                    }
                    else
                    {
                        lst.BackColor = SystemColors.Window;
                        lst.ForeColor = Settings.Default.colorTxtOriginal;
                    }
                }

                var lv = ctrl as ListView;
                if (lv != null)
                {
                    lv.BorderStyle = BorderStyle.FixedSingle;
                    ApplyScrollBarTheme(lv, isDark);
                    lv.DrawColumnHeader -= DarkListView_DrawColumnHeader;
                    lv.DrawItem -= DarkListView_DrawItem;
                    lv.DrawSubItem -= DarkListView_DrawSubItem;
                    lv.ColumnWidthChanging -= ListView_ColumnWidthChanging;
                    lv.ColumnWidthChanging += ListView_ColumnWidthChanging;
                    AttachEmptyAreaPainter(lv, isDark);
                    AutoFillFirstColumn(lv);

                    if (isDark)
                    {
                        lv.OwnerDraw = true;
                        lv.DrawColumnHeader += DarkListView_DrawColumnHeader;
                        lv.DrawItem += DarkListView_DrawItem;
                        lv.DrawSubItem += DarkListView_DrawSubItem;
                        lv.BackColor = Color.FromArgb(32, 32, 32);
                        lv.ForeColor = Settings.Default.colorTxt;
                    }
                    else
                    {
                        lv.OwnerDraw = false;
                        lv.BackColor = SystemColors.Window;
                        lv.ForeColor = Settings.Default.colorTxtOriginal;
                    }
                }

                if (ctrl.HasChildren)
                {
                    StyleControls(ctrl.Controls, isDark);
                }
            }
        }

        private static void ApplyScrollBarTheme(Control ctrl, bool isDark)
        {
            if (ctrl == null)
                return;

            if (ctrl.IsHandleCreated)
            {
                ApplyNativeThemeToHandle(ctrl, isDark);
            }
            else
            {
                ctrl.Tag = isDark;
                ctrl.HandleCreated -= ScrollableControl_HandleCreated;
                ctrl.HandleCreated += ScrollableControl_HandleCreated;
            }
        }

        private static void ScrollableControl_HandleCreated(object sender, EventArgs e)
        {
            var ctrl = sender as Control;
            if (ctrl == null || !(ctrl.Tag is bool))
                return;

            ApplyNativeThemeToHandle(ctrl, (bool)ctrl.Tag);
        }

        private static void ApplyNativeThemeToHandle(Control ctrl, bool isDark)
        {
            try
            {
                SetWindowTheme(ctrl.Handle, isDark ? "DarkMode_Explorer" : "Explorer", null);
                var lv = ctrl as ListView;
                if (lv != null)
                {
                    SendMessage(lv.Handle, LvmSetExtendedListViewStyle, (IntPtr)LvsExDoubleBuffer, (IntPtr)LvsExDoubleBuffer);
                    IntPtr headerHwnd = SendMessage(lv.Handle, LvmGetHeader, IntPtr.Zero, IntPtr.Zero);
                    if (headerHwnd != IntPtr.Zero)
                    {
                        SetWindowTheme(headerHwnd, isDark ? "DarkMode_ItemsView" : "Explorer", null);
                    }
                }
            }
            catch
            {
            }
        }

        private static int GetMinimumColumnWidth(ListView lv, ColumnHeader col)
        {
            if (lv == null || col == null)
                return 48;

            string baseTitle = (col.Text ?? string.Empty).Replace(" ▲", string.Empty).Replace(" ▼", string.Empty).Trim();
            int measured = TextRenderer.MeasureText(baseTitle + " ▲", lv.Font).Width + 16;
            return Math.Max(48, measured);
        }

        private static void ListView_ColumnWidthChanging(object sender, ColumnWidthChangingEventArgs e)
        {
            var lv = sender as ListView;
            if (lv == null || e.ColumnIndex < 0 || e.ColumnIndex >= lv.Columns.Count)
                return;

            var col = lv.Columns[e.ColumnIndex];
            if (col.Width == 0 && e.NewWidth == 0)
                return;

            int minWidth = GetMinimumColumnWidth(lv, col);
            if (e.NewWidth < minWidth)
            {
                e.NewWidth = minWidth;
                e.Cancel = true;
            }
        }

        internal static void AutoFillFirstColumn(ListView lv)
        {
            if (lv == null || lv.Columns.Count == 0 || lv.ClientSize.Width <= 0)
                return;

            int otherWidths = 0;
            for (int i = 1; i < lv.Columns.Count; i++)
            {
                var col = lv.Columns[i];
                if (col.Width > 0)
                {
                    int minCol = GetMinimumColumnWidth(lv, col);
                    if (col.Width < minCol)
                    {
                        col.Width = minCol;
                    }
                }
                otherWidths += col.Width;
            }

            int minFirst = GetMinimumColumnWidth(lv, lv.Columns[0]);
            int targetWidth = Math.Max(minFirst, lv.ClientSize.Width - otherWidths);
            if (lv.Columns[0].Width != targetWidth)
            {
                lv.Columns[0].Width = targetWidth;
            }
            lv.Invalidate();
        }

        private static void DarkListView_DrawColumnHeader(object sender, DrawListViewColumnHeaderEventArgs e)
        {
            var lv = sender as ListView;
            using (var bgBrush = new SolidBrush(Color.FromArgb(46, 46, 46)))
            using (var borderPen = new Pen(Color.FromArgb(72, 72, 72)))
            {
                e.Graphics.FillRectangle(bgBrush, e.Bounds);
                e.Graphics.DrawLine(borderPen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right - 1, e.Bounds.Bottom - 1);
                e.Graphics.DrawLine(borderPen, e.Bounds.Right - 1, e.Bounds.Top, e.Bounds.Right - 1, e.Bounds.Bottom - 1);

                if (lv != null && e.ColumnIndex == lv.Columns.Count - 1 && e.Bounds.Right < lv.ClientSize.Width)
                {
                    var extraRect = new Rectangle(e.Bounds.Right, e.Bounds.Top, lv.ClientSize.Width - e.Bounds.Right, e.Bounds.Height);
                    e.Graphics.FillRectangle(bgBrush, extraRect);
                    e.Graphics.DrawLine(borderPen, extraRect.Left, extraRect.Bottom - 1, extraRect.Right - 1, extraRect.Bottom - 1);
                }
            }

            TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            if (e.Header != null && e.Header.TextAlign == HorizontalAlignment.Right)
                flags |= TextFormatFlags.Right;
            else if (e.Header != null && e.Header.TextAlign == HorizontalAlignment.Center)
                flags |= TextFormatFlags.HorizontalCenter;
            else
                flags |= TextFormatFlags.Left;

            Rectangle textBounds = new Rectangle(e.Bounds.X + 4, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 8), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, e.Header != null ? e.Header.Text : string.Empty, e.Font, textBounds, Color.FromArgb(220, 220, 220), flags);
        }

        private static void DarkListView_DrawItem(object sender, DrawListViewItemEventArgs e)
        {
            e.DrawDefault = false;
        }

        private static void DarkListView_DrawSubItem(object sender, DrawListViewSubItemEventArgs e)
        {
            var lv = sender as ListView;
            bool isSelected = e.Item != null && e.Item.Selected;

            Color bgColor = isSelected ? Color.FromArgb(62, 72, 84) : Color.FromArgb(32, 32, 32);
            Color fgColor = isSelected ? Color.White : Settings.Default.colorTxt;

            using (var bgBrush = new SolidBrush(bgColor))
            {
                e.Graphics.FillRectangle(bgBrush, e.Bounds);
            }

            Rectangle textBounds = new Rectangle(e.Bounds.X + 4, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 8), e.Bounds.Height);

            if (e.ColumnIndex == 0 && lv != null && lv.CheckBoxes && e.Item != null)
            {
                int boxSize = 13;
                int boxX = e.Bounds.X + 5;
                int boxY = e.Bounds.Y + Math.Max(0, (e.Bounds.Height - boxSize) / 2);
                var boxRect = new Rectangle(boxX, boxY, boxSize, boxSize);

                Color boxFill = e.Item.Checked ? Color.FromArgb(58, 120, 194) : Color.FromArgb(38, 38, 38);
                Color boxBorder = e.Item.Checked ? Color.FromArgb(91, 155, 213) : Color.FromArgb(136, 136, 136);

                using (var fillBrush = new SolidBrush(boxFill))
                using (var borderPen = new Pen(boxBorder))
                {
                    e.Graphics.FillRectangle(fillBrush, boxRect);
                    e.Graphics.DrawRectangle(borderPen, boxRect);
                }

                if (e.Item.Checked)
                {
                    using (var checkPen = new Pen(Color.White, 1.8F))
                    {
                        var prevMode = e.Graphics.SmoothingMode;
                        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                        e.Graphics.DrawLines(checkPen, new Point[]
                        {
                            new Point(boxX + 3, boxY + 6),
                            new Point(boxX + 5, boxY + 9),
                            new Point(boxX + 10, boxY + 4)
                        });
                        e.Graphics.SmoothingMode = prevMode;
                    }
                }

                textBounds = new Rectangle(e.Bounds.X + 23, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 27), e.Bounds.Height);
            }

            TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            if (e.Header != null && e.Header.TextAlign == HorizontalAlignment.Right)
                flags |= TextFormatFlags.Right;
            else if (e.Header != null && e.Header.TextAlign == HorizontalAlignment.Center)
                flags |= TextFormatFlags.HorizontalCenter;
            else
                flags |= TextFormatFlags.Left;

            string text = e.SubItem != null ? e.SubItem.Text : string.Empty;
            TextRenderer.DrawText(e.Graphics, text, e.Item != null ? e.Item.Font : lv.Font, textBounds, fgColor, flags);
        }

        private static readonly Dictionary<ListView, DarkListViewEmptyAreaPainter> EmptyAreaPainters = new Dictionary<ListView, DarkListViewEmptyAreaPainter>();

        private static void AttachEmptyAreaPainter(ListView lv, bool isDark)
        {
            if (lv == null)
                return;

            DarkListViewEmptyAreaPainter painter;
            if (!EmptyAreaPainters.TryGetValue(lv, out painter))
            {
                painter = new DarkListViewEmptyAreaPainter(lv, isDark);
                EmptyAreaPainters[lv] = painter;
                lv.Disposed += delegate
                {
                    painter.ReleaseHandle();
                    EmptyAreaPainters.Remove(lv);
                };
            }
            else
            {
                painter.SetDark(isDark);
            }
        }

        private sealed class DarkListViewEmptyAreaPainter : NativeWindow
        {
            private const int WmPaint = 0x000F;
            private readonly ListView _lv;
            private bool _isDark;

            public DarkListViewEmptyAreaPainter(ListView lv, bool isDark)
            {
                _lv = lv;
                _isDark = isDark;

                _lv.HandleCreated += delegate
                {
                    if (_lv.IsHandleCreated)
                        AssignHandle(_lv.Handle);
                };
                _lv.HandleDestroyed += delegate
                {
                    ReleaseHandle();
                };

                if (_lv.IsHandleCreated)
                    AssignHandle(_lv.Handle);
            }

            public void SetDark(bool isDark)
            {
                _isDark = isDark;
            }

            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);

                if (m.Msg == WmPaint && _isDark && _lv.IsHandleCreated && _lv.View == View.Details && _lv.Items.Count > 0)
                {
                    try
                    {
                        var lastItem = _lv.Items[_lv.Items.Count - 1];
                        int topY = lastItem.Bounds.Bottom;
                        if (topY > 0 && topY < _lv.ClientSize.Height)
                        {
                            using (var g = Graphics.FromHwnd(_lv.Handle))
                            using (var brush = new SolidBrush(Color.FromArgb(32, 32, 32)))
                            {
                                g.FillRectangle(brush, new Rectangle(0, topY, _lv.ClientSize.Width, _lv.ClientSize.Height - topY));
                            }
                        }
                    }
                    catch
                    {
                    }
                }
            }
        }

        private static void DarkDisabledButton_Paint(object sender, PaintEventArgs e)
        {
            var btn = sender as Button;
            if (btn == null || btn.Enabled || string.IsNullOrEmpty(btn.Text))
            {
                return;
            }

            var rect = btn.ClientRectangle;
            using (var bgBrush = new SolidBrush(Color.FromArgb(40, 40, 40)))
            using (var borderPen = new Pen(Color.FromArgb(65, 65, 65)))
            {
                e.Graphics.FillRectangle(bgBrush, rect);
                e.Graphics.DrawRectangle(borderPen, 0, 0, rect.Width - 1, rect.Height - 1);
            }

            TextRenderer.DrawText(
                e.Graphics,
                btn.Text,
                btn.Font,
                rect,
                Color.FromArgb(135, 135, 135),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        private sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
        {
            public DarkMenuRenderer()
                : base(new DarkMenuColorTable())
            {
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                if (e != null && e.Item != null)
                {
                    e.TextColor = e.Item.Enabled ? Color.FromArgb(220, 220, 220) : Color.FromArgb(120, 120, 120);
                }
                base.OnRenderItemText(e);
            }

            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
            {
                if (e != null)
                {
                    e.ArrowColor = (e.Item == null || e.Item.Enabled) ? Color.FromArgb(220, 220, 220) : Color.FromArgb(120, 120, 120);
                }
                base.OnRenderArrow(e);
            }

            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
            {
                if (e == null)
                {
                    return;
                }

                var g = e.Graphics;
                var rect = new Rectangle(e.ImageRectangle.Left, e.ImageRectangle.Top, e.ImageRectangle.Width - 1, e.ImageRectangle.Height - 1);
                using (var bgBrush = new SolidBrush(Color.FromArgb(62, 62, 66)))
                using (var borderPen = new Pen(Color.FromArgb(95, 95, 102)))
                using (var checkPen = new Pen(Color.FromArgb(126, 166, 75), 1.8F))
                {
                    g.FillRectangle(bgBrush, rect);
                    g.DrawRectangle(borderPen, rect);

                    var prevMode = g.SmoothingMode;
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    var p1 = new Point(rect.Left + 3, rect.Top + rect.Height / 2);
                    var p2 = new Point(rect.Left + rect.Width / 2 - 1, rect.Bottom - 4);
                    var p3 = new Point(rect.Right - 3, rect.Top + 4);
                    g.DrawLines(checkPen, new Point[] { p1, p2, p3 });
                    g.SmoothingMode = prevMode;
                }
            }
        }

        private sealed class DarkMenuColorTable : ProfessionalColorTable
        {
            private static readonly Color BgDark = Color.FromArgb(38, 38, 38);
            private static readonly Color BgHover = Color.FromArgb(62, 62, 66);
            private static readonly Color BgPressed = Color.FromArgb(74, 74, 79);
            private static readonly Color BorderDark = Color.FromArgb(74, 74, 79);

            public override Color MenuStripGradientBegin { get { return BgDark; } }
            public override Color MenuStripGradientEnd { get { return BgDark; } }
            public override Color MenuItemSelected { get { return BgHover; } }
            public override Color MenuItemSelectedGradientBegin { get { return BgHover; } }
            public override Color MenuItemSelectedGradientEnd { get { return BgHover; } }
            public override Color MenuItemPressedGradientBegin { get { return BgPressed; } }
            public override Color MenuItemPressedGradientEnd { get { return BgPressed; } }
            public override Color MenuItemPressedGradientMiddle { get { return BgPressed; } }
            public override Color MenuItemBorder { get { return BorderDark; } }
            public override Color MenuBorder { get { return BorderDark; } }
            public override Color CheckBackground { get { return BgHover; } }
            public override Color CheckPressedBackground { get { return BgHover; } }
            public override Color CheckSelectedBackground { get { return BgHover; } }
            public override Color ToolStripDropDownBackground { get { return BgDark; } }
            public override Color ImageMarginGradientBegin { get { return BgDark; } }
            public override Color ImageMarginGradientMiddle { get { return BgDark; } }
            public override Color ImageMarginGradientEnd { get { return BgDark; } }
            public override Color SeparatorDark { get { return BorderDark; } }
            public override Color SeparatorLight { get { return BgDark; } }
        }
    }
}
