using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WindowsEmDia
{
    internal enum Role { Text, Muted, Accent }

    internal sealed class Palette
    {
        public Color Canvas, Side, Surface, Border, BorderStrong, Text, Muted, Hover, Selected,
            Accent, AccentOn, AccentSoft, Warn, Danger;
    }

    // Design tokens and drawing helpers shared by every custom control.
    internal static class Ui
    {
        public static readonly Palette Light = new Palette
        {
            Canvas = Color.FromArgb(247, 248, 247), Side = Color.FromArgb(240, 242, 241), Surface = Color.White,
            Border = Color.FromArgb(226, 230, 228), BorderStrong = Color.FromArgb(200, 207, 203),
            Text = Color.FromArgb(19, 23, 22), Muted = Color.FromArgb(91, 100, 95),
            Hover = Color.FromArgb(233, 236, 234), Selected = Color.FromArgb(224, 230, 227),
            Accent = Color.FromArgb(10, 125, 98), AccentOn = Color.White, AccentSoft = Color.FromArgb(222, 241, 235),
            Warn = Color.FromArgb(180, 110, 10), Danger = Color.FromArgb(190, 50, 50)
        };

        public static readonly Palette Dark = new Palette
        {
            Canvas = Color.FromArgb(15, 18, 17), Side = Color.FromArgb(11, 14, 13), Surface = Color.FromArgb(21, 25, 24),
            Border = Color.FromArgb(36, 42, 40), BorderStrong = Color.FromArgb(56, 66, 62),
            Text = Color.FromArgb(236, 240, 238), Muted = Color.FromArgb(152, 162, 157),
            Hover = Color.FromArgb(28, 34, 32), Selected = Color.FromArgb(35, 43, 40),
            Accent = Color.FromArgb(52, 211, 166), AccentOn = Color.FromArgb(5, 32, 24), AccentSoft = Color.FromArgb(20, 48, 42),
            Warn = Color.FromArgb(232, 170, 70), Danger = Color.FromArgb(240, 110, 110)
        };

        public static Palette P = Light;

        private static readonly bool Variable = Installed("Segoe UI Variable Text");
        private static readonly Dictionary<string, Font> Fonts = new Dictionary<string, Font>();

        private static bool Installed(string family)
        {
            using (var fonts = new InstalledFontCollection())
                return fonts.Families.Any(item => item.Name == family);
        }

        public static Font Font(float size, bool semibold)
        {
            string key = size + (semibold ? "s" : "r");
            Font font;
            if (!Fonts.TryGetValue(key, out font))
            {
                string family = (Variable ? "Segoe UI Variable Text" : "Segoe UI") + (semibold ? " Semibold" : "");
                font = new Font(family, size, FontStyle.Regular, GraphicsUnit.Point);
                Fonts[key] = font;
            }
            return font;
        }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr window, string app, string list);

        // Dark scrollbars on stock list/grid controls.
        public static void ThemeScrollbars(Control control)
        {
            if (control.IsHandleCreated) SetWindowTheme(control.Handle, ReferenceEquals(P, Dark) ? "DarkMode_Explorer" : "Explorer", null);
        }

        public static bool Motion { get { return SystemInformation.UIEffectsEnabled; } }

        public static Color Mix(Color a, Color b, float t)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Max(0.1f, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void FillRound(Graphics g, RectangleF r, float radius, Color fill, Color? border, float width)
        {
            using (var path = Round(r, radius))
            {
                using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
                if (border.HasValue) using (var pen = new Pen(border.Value, width)) g.DrawPath(pen, path);
            }
        }

        public static void DrawCheck(Graphics g, RectangleF box, bool on, bool hot, bool enabled)
        {
            float s = box.Width / 16f;
            Color fill = on ? P.Accent : P.Surface;
            Color edge = on ? P.Accent : (hot ? P.Muted : P.BorderStrong);
            if (!enabled) { fill = on ? Mix(P.Accent, P.Canvas, .55f) : P.Hover; edge = fill; }
            var inner = new RectangleF(box.X + .5f, box.Y + .5f, box.Width - 1, box.Height - 1);
            FillRound(g, inner, 4 * s, fill, edge, 1.2f);
            if (!on) return;
            using (var pen = new Pen(P.AccentOn, 1.8f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(pen, new[] { new PointF(box.X + 4 * s, box.Y + 8.3f * s), new PointF(box.X + 6.8f * s, box.Y + 11 * s),
                    new PointF(box.X + 12 * s, box.Y + 5.2f * s) });
        }

        // 24-unit line icons, one stroke weight, drawn into a square.
        public static void DrawIcon(Graphics g, string name, RectangleF r, Color color)
        {
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(r.X, r.Y);
            g.ScaleTransform(r.Width / 24f, r.Height / 24f);
            using (var pen = new Pen(color, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var fill = new SolidBrush(color))
            {
                switch (name)
                {
                    case "disk":
                        g.DrawEllipse(pen, 3, 3, 18, 18);
                        g.DrawLines(pen, new[] { new PointF(12, 3), new PointF(12, 12), new PointF(19.8f, 16.5f) });
                        break;
                    case "clean":
                        g.DrawLine(pen, 4, 7, 20, 7);
                        g.DrawLines(pen, new[] { new PointF(9, 7), new PointF(9, 4), new PointF(15, 4), new PointF(15, 7) });
                        g.DrawLines(pen, new[] { new PointF(6, 7), new PointF(7, 20), new PointF(17, 20), new PointF(18, 7) });
                        g.DrawLine(pen, 10, 11, 10, 16);
                        g.DrawLine(pen, 14, 11, 14, 16);
                        break;
                    case "apps":
                        g.DrawPolygon(pen, new[] { new PointF(12, 3), new PointF(20, 7.5f), new PointF(20, 16.5f),
                            new PointF(12, 21), new PointF(4, 16.5f), new PointF(4, 7.5f) });
                        g.DrawLines(pen, new[] { new PointF(4, 7.5f), new PointF(12, 12), new PointF(20, 7.5f) });
                        g.DrawLine(pen, 12, 12, 12, 21);
                        break;
                    case "startup":
                        g.DrawArc(pen, 4.5f, 5.5f, 15, 15, -60, 300);
                        g.DrawLine(pen, 12, 3, 12, 12);
                        break;
                    case "tools":
                        g.DrawPath(pen, Shield());
                        g.DrawLines(pen, new[] { new PointF(8.5f, 12), new PointF(11, 14.5f), new PointF(15.5f, 9.5f) });
                        break;
                    case "gauge":
                        g.DrawArc(pen, 3, 3, 18, 18, 150, 240);
                        g.DrawLine(pen, 12, 12, 16.5f, 7.5f);
                        g.FillEllipse(fill, 10.4f, 10.4f, 3.2f, 3.2f);
                        break;
                    case "folder":
                        g.DrawPolygon(pen, new[] { new PointF(3, 6), new PointF(9, 6), new PointF(11, 8.5f), new PointF(21, 8.5f),
                            new PointF(21, 19), new PointF(3, 19) });
                        break;
                    case "file":
                        g.DrawPolygon(pen, new[] { new PointF(6, 3), new PointF(14, 3), new PointF(18, 7), new PointF(18, 21), new PointF(6, 21) });
                        g.DrawLines(pen, new[] { new PointF(14, 3), new PointF(14, 7), new PointF(18, 7) });
                        break;
                    case "theme":
                        g.DrawEllipse(pen, 4, 4, 16, 16);
                        g.FillPie(fill, 4, 4, 16, 16, 90, 180);
                        break;
                    case "check":
                        g.DrawLines(pen, new[] { new PointF(5, 12.5f), new PointF(10, 17), new PointF(19, 7) });
                        break;
                    case "wifi":
                        g.DrawArc(pen, 1, 7, 22, 22, 225, 90);
                        g.DrawArc(pen, 5, 11, 14, 14, 225, 90);
                        g.FillEllipse(fill, 10.5f, 16.5f, 3, 3);
                        break;
                    case "chevron":
                        g.DrawLines(pen, new[] { new PointF(6, 9), new PointF(12, 15), new PointF(18, 9) });
                        break;
                }
            }
            g.Restore(state);
        }

        private static GraphicsPath Shield()
        {
            var path = new GraphicsPath();
            path.AddLine(12, 3, 19, 6);
            path.AddLine(19, 6, 19, 12);
            path.AddBezier(19, 12, 19, 17, 15.5f, 19.5f, 12, 21);
            path.AddBezier(12, 21, 8.5f, 19.5f, 5, 17, 5, 12);
            path.AddLine(5, 12, 5, 6);
            path.CloseFigure();
            return path;
        }
    }

    // Shared hover/press state with a short eased transition.
    internal class AnimButton : Button
    {
        protected float Hover;
        protected bool Down;
        private Timer timer;
        private float target;

        public AnimButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
                | ControlStyles.AllPaintingInWmPaint, true);
            FlatStyle = FlatStyle.Flat;
            Cursor = Cursors.Hand;
            UseVisualStyleBackColor = false;
        }

        private void Go(float value)
        {
            target = value;
            if (!Ui.Motion) { Hover = value; Invalidate(); return; }
            if (timer == null)
            {
                timer = new Timer { Interval = 16 };
                timer.Tick += delegate
                {
                    Hover += (target - Hover) * .35f;
                    if (Math.Abs(target - Hover) < .02f) { Hover = target; timer.Stop(); }
                    Invalidate();
                };
            }
            timer.Start();
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Go(1); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Down = false; Go(0); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Down = true; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Down = false; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing && timer != null) timer.Dispose();
            base.Dispose(disposing);
        }

        protected bool FocusRing { get { return Focused && ShowFocusCues; } }

        protected void Ring(Graphics g, RectangleF bounds, float radius)
        {
            if (!FocusRing) return;
            var r = new RectangleF(bounds.X + 1, bounds.Y + 1, bounds.Width - 2, bounds.Height - 2);
            Ui.FillRound(g, r, radius, Color.Transparent, Ui.P.Accent, 2f);
        }
    }

    internal sealed class Btn : AnimButton
    {
        public bool Primary { get { return Equals(Tag, true); } }

        public Btn()
        {
            AutoSize = true;
            MinimumSize = new Size(0, 34);
            Padding = new Padding(14, 0, 14, 0);
            Margin = new Padding(0, 0, 8, 0);
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            var text = TextRenderer.MeasureText(Text, Font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding);
            return new Size(text.Width + Padding.Horizontal + 4, Math.Max(MinimumSize.Height, text.Height + 14));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var p = Ui.P;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent == null ? p.Canvas : Parent.BackColor);
            float s = g.DpiX / 96f;
            var r = new RectangleF(.5f, .5f, Width - 1, Height - 1);
            Color fill, edge, text;
            if (!Enabled)
            {
                fill = Primary ? Ui.Mix(p.Accent, p.Canvas, .7f) : p.Canvas; edge = p.Border;
                text = Ui.Mix(p.Muted, p.Canvas, .35f);
                if (Primary) { text = Ui.Mix(p.AccentOn, p.Canvas, .2f); edge = fill; }
            }
            else if (Primary)
            {
                fill = Ui.Mix(p.Accent, Down ? Color.Black : (p.Canvas.R > 128 ? Color.Black : Color.White), Down ? .2f : .12f * Hover);
                edge = fill; text = p.AccentOn;
            }
            else
            {
                fill = Ui.Mix(p.Surface, p.Hover, Down ? 1 : Hover);
                edge = Ui.Mix(p.Border, p.BorderStrong, Hover); text = p.Text;
            }
            Ui.FillRound(g, r, 7 * s, fill, edge, 1f);
            Ring(g, r, 7 * s);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }
    }

    internal sealed class NavItem : AnimButton
    {
        public string Icon;
        public bool Active;
        public bool Compact;

        public NavItem()
        {
            Font = Ui.Font(9.5f, false);
            Margin = new Padding(0, 0, 0, 2);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var p = Ui.P;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(p.Side);
            float s = g.DpiX / 96f;
            var r = new RectangleF(0, 0, Width, Height);
            Color fill = Active ? p.Selected : Ui.Mix(p.Side, p.Hover, Hover);
            if (Active || Hover > 0) Ui.FillRound(g, r, 7 * s, fill, null, 0);
            Color ink = Active ? p.Text : Ui.Mix(p.Muted, p.Text, Hover);
            float icon = 18 * s;
            float x = Compact ? (Width - icon) / 2 : 12 * s;
            Ui.DrawIcon(g, Icon, new RectangleF(x, (Height - icon) / 2, icon, icon), Active ? p.Accent : ink);
            if (!Compact)
                TextRenderer.DrawText(g, Text, Active ? Ui.Font(9.5f, true) : Font,
                    new Rectangle((int)(x + icon + 10 * s), 0, Width - (int)(x + icon + 14 * s), Height), ink,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            Ring(g, r, 7 * s);
        }
    }

    // Replaces ComboBox: themed button that opens a themed menu.
    internal sealed class Dropdown : AnimButton
    {
        public readonly List<object> Items = new List<object>();
        public bool IconOnly;
        private int index = -1;
        public event EventHandler SelectedIndexChanged;

        public Dropdown(int width)
        {
            Width = width;
            Height = 34;
            Font = Ui.Font(9.5f, false);
            Margin = new Padding(0, 0, 8, 0);
            TextAlign = ContentAlignment.MiddleLeft;
        }

        public int SelectedIndex
        {
            get { return index; }
            set
            {
                index = value;
                Invalidate();
                var handler = SelectedIndexChanged;
                if (handler != null) handler(this, EventArgs.Empty);
            }
        }

        public object SelectedItem
        {
            get { return index >= 0 && index < Items.Count ? Items[index] : null; }
            set { SelectedIndex = Items.IndexOf(value); }
        }

        protected override bool IsInputKey(Keys key) { return key == Keys.Up || key == Keys.Down || base.IsInputKey(key); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            int next = index + (e.KeyCode == Keys.Down ? 1 : (e.KeyCode == Keys.Up ? -1 : 0));
            if (next != index && next >= 0 && next < Items.Count) { SelectedIndex = next; e.Handled = true; }
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (Items.Count == 0) return;
            // One menu per dropdown, never disposed while open: WinForms still touches it while handling the closing click.
            if (menu == null)
                menu = new ContextMenuStrip { Renderer = new MenuRenderer(), ShowImageMargin = false,
                    Font = Ui.Font(9.5f, false), Padding = new Padding(4) };
            menu.Items.Clear();
            menu.MinimumSize = new Size(Width, 0);
            for (int i = 0; i < Items.Count; i++)
            {
                int chosen = i;
                var item = new ToolStripMenuItem(Items[i].ToString()) { Padding = new Padding(8, 6, 8, 6) };
                if (i == index) item.Font = Ui.Font(9.5f, true);
                item.Click += delegate { SelectedIndex = chosen; };
                menu.Items.Add(item);
            }
            menu.Show(this, new Point(0, Height + 4));
        }

        private ContextMenuStrip menu;

        protected override void Dispose(bool disposing)
        {
            if (disposing && menu != null) menu.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var p = Ui.P;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent == null ? p.Canvas : Parent.BackColor);
            float s = g.DpiX / 96f;
            var r = new RectangleF(.5f, .5f, Width - 1, Height - 1);
            Ui.FillRound(g, r, 7 * s, Ui.Mix(p.Surface, p.Hover, Hover),
                Ui.Mix(p.Border, p.BorderStrong, Hover), 1f);
            float icon = 14 * s;
            if (IconOnly) Ui.DrawIcon(g, "theme", new RectangleF((Width - 16 * s) / 2, (Height - 16 * s) / 2, 16 * s, 16 * s), p.Text);
            else
            {
                var item = SelectedItem;
                TextRenderer.DrawText(g, item == null ? "" : item.ToString(), Font,
                    new Rectangle((int)(12 * s), 0, Width - (int)(40 * s), Height), Enabled ? p.Text : p.Muted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                Ui.DrawIcon(g, "chevron", new RectangleF(Width - icon - 10 * s, (Height - icon) / 2, icon, icon), p.Muted);
            }
            Ring(g, r, 7 * s);
        }
    }

    internal sealed class MenuRenderer : ToolStripRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (var brush = new SolidBrush(Ui.P.Surface)) e.Graphics.FillRectangle(brush, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using (var pen = new Pen(Ui.P.BorderStrong))
                e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Ui.FillRound(e.Graphics, new RectangleF(1, 0, e.Item.Width - 2, e.Item.Height), 5, Ui.P.Hover, null, 0);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = Ui.P.Text;
            base.OnRenderItemText(e);
        }
    }

    internal sealed class CheckList : ListBox
    {
        private readonly HashSet<object> on = new HashSet<object>();
        private int hot = -1;
        public int RowHeight = 40;
        public event EventHandler ItemCheck;

        public CheckList()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            BorderStyle = BorderStyle.None;
            IntegralHeight = false;
            SelectionMode = SelectionMode.One;
            SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
            Font = Ui.Font(9.5f, false);
        }

        public int DetailColumn;
        public bool TwoLine;

        protected override void OnHandleCreated(EventArgs e)
        {
            ItemHeight = (int)Math.Round(RowHeight * DeviceDpi / 96.0);
            base.OnHandleCreated(e);
            Ui.ThemeScrollbars(this);
        }

        public IEnumerable<object> CheckedItems { get { return Items.Cast<object>().Where(on.Contains); } }
        public bool GetItemChecked(int i) { return on.Contains(Items[i]); }

        public void Add(object item, bool check)
        {
            Items.Add(item);
            if (check) on.Add(item);
        }

        public void SetItemChecked(int i, bool check)
        {
            if (check ? on.Add(Items[i]) : on.Remove(Items[i])) Raise(i);
        }

        private void Toggle(int i)
        {
            if (i < 0 || i >= Items.Count) return;
            SetItemChecked(i, !on.Contains(Items[i]));
        }

        private void Raise(int i)
        {
            Invalidate(GetItemRectangle(i));
            var handler = ItemCheck;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int i = IndexFromPoint(e.Location);
            if (i >= 0) { SelectedIndex = i; Toggle(i); }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int i = IndexFromPoint(e.Location);
            if (i == hot) return;
            hot = i;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = -1; Invalidate(); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space) { Toggle(SelectedIndex); e.Handled = true; }
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            var p = Ui.P;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var row = e.Bounds;
            using (var brush = new SolidBrush(p.Surface)) g.FillRectangle(brush, row);
            if (e.Index < 0) return;
            float s = g.DpiX / 96f;
            bool selected = (e.State & DrawItemState.Selected) != 0 && Focused;
            if (e.Index == hot || selected)
                using (var brush = new SolidBrush(p.Hover)) g.FillRectangle(brush, row);
            using (var pen = new Pen(p.Border)) g.DrawLine(pen, row.Left, row.Bottom - 1, row.Right, row.Bottom - 1);
            bool check = on.Contains(Items[e.Index]);
            float box = 16 * s;
            Ui.DrawCheck(g, new RectangleF(row.Left + 16 * s, row.Top + (row.Height - box) / 2, box, box), check, e.Index == hot, Enabled);
            string caption = Items[e.Index].ToString();
            string detail = "";
            int split = caption.IndexOf("  ·  ", StringComparison.Ordinal);
            if (split > 0) { detail = caption.Substring(split + 5); caption = caption.Substring(0, split); }
            int x = row.Left + (int)(48 * s);
            int detailX = DetailColumn > 0 ? x + (int)(DetailColumn * s) : -1;
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            var nameSize = TextRenderer.MeasureText(caption, Font, new Size(int.MaxValue, row.Height), flags);
            if (TwoLine)
            {
                int w = row.Right - x - (int)(16 * s);
                TextRenderer.DrawText(g, caption, Font, new Rectangle(x, row.Top + (int)(9 * s), w, (int)(20 * s)), p.Text, flags);
                if (detail.Length > 0)
                    TextRenderer.DrawText(g, detail, Ui.Font(9f, false), new Rectangle(x, row.Top + (int)(29 * s), w, (int)(20 * s)), p.Muted, flags);
                goto Done;
            }
            int nameWidth = Math.Min(nameSize.Width, row.Right - x - 16);
            TextRenderer.DrawText(g, caption, Font, new Rectangle(x, row.Top, nameWidth, row.Height), p.Text, flags);
            if (detail.Length > 0)
            {
                int dx = detailX > 0 ? detailX : x + nameWidth + (int)(12 * s);
                if (row.Right - dx - 16 > 40)
                    TextRenderer.DrawText(g, detail, Ui.Font(9f, false), new Rectangle(dx, row.Top, row.Right - dx - (int)(16 * s), row.Height), p.Muted, flags);
            }
            Done:
            if (selected && Focused)
                Ui.FillRound(g, new RectangleF(row.Left + 2, row.Top + 2, row.Width - 4, row.Height - 5), 5 * s, Color.Transparent, p.Accent, 2f);
        }
    }

    internal sealed class Check : CheckBox
    {
        public Check()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Font = Ui.Font(9.5f, false);
            Cursor = Cursors.Hand;
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            var text = TextRenderer.MeasureText(Text, Font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding);
            return new Size(text.Width + 30, Math.Max(24, text.Height + 6));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var p = Ui.P;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent == null ? p.Canvas : Parent.BackColor);
            float s = g.DpiX / 96f;
            float box = 16 * s;
            Ui.DrawCheck(g, new RectangleF(1, (Height - box) / 2, box, box), Checked, ClientRectangle.Contains(PointToClient(MousePosition)), Enabled);
            TextRenderer.DrawText(g, Text, Font, new Rectangle((int)(26 * s), 0, Width - (int)(26 * s), Height), p.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            if (Focused && ShowFocusCues)
                Ui.FillRound(g, new RectangleF(-1, 1, box + 3, Height - 2), 5 * s, Color.Transparent, p.Accent, 2f);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    }

    // Thin top-of-footer line that animates while an operation runs.
    internal sealed class Activity : Control
    {
        private readonly Timer timer = new Timer { Interval = 16 };
        private float phase;
        private bool running;

        public Activity()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            Height = 2;
            timer.Tick += delegate { phase = (phase + .012f) % 1.3f; Invalidate(); };
        }

        public bool Running
        {
            get { return running; }
            set
            {
                running = value;
                if (value && Ui.Motion) timer.Start(); else timer.Stop();
                phase = 0;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (var brush = new SolidBrush(Ui.P.Border)) e.Graphics.FillRectangle(brush, ClientRectangle);
            if (!running) return;
            int w = Width * 30 / 100;
            int x = (int)((phase - .15f) * Width);
            using (var brush = new SolidBrush(Ui.P.Accent))
                e.Graphics.FillRectangle(brush, new Rectangle(Ui.Motion ? x : 0, 0, Ui.Motion ? w : Width, Height));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) timer.Dispose();
            base.Dispose(disposing);
        }
    }

    internal sealed class BrandMark : Control
    {
        public bool Compact;

        public BrandMark() { SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var p = Ui.P;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(p.Side);
            float s = g.DpiX / 96f;
            float size = 26 * s;
            float x = Compact ? (Width - size) / 2 : 6 * s;
            float y = (Height - size) / 2;
            Ui.FillRound(g, new RectangleF(x, y, size, size), 7 * s, p.Accent, null, 0);
            Ui.DrawIcon(g, "check", new RectangleF(x + 4 * s, y + 4 * s, 18 * s, 18 * s), p.AccentOn);
            if (!Compact)
                TextRenderer.DrawText(g, "Windows em Dia", Ui.Font(11f, true), new Rectangle((int)(x + size + 10 * s), 0, Width, Height),
                    p.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }
    }
}

namespace WindowsEmDia
{
    // Label without GDI's built-in side padding, so text lines up with the controls beside it.
    internal sealed class Txt : Label
    {
        private TextFormatFlags Flags()
        {
            var flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
            if (AutoEllipsis) flags |= TextFormatFlags.EndEllipsis;
            switch (TextAlign)
            {
                case ContentAlignment.BottomLeft: flags |= TextFormatFlags.Bottom; break;
                case ContentAlignment.MiddleLeft: flags |= TextFormatFlags.VerticalCenter; break;
            }
            return flags;
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            return TextRenderer.MeasureText(Text, Font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor, Flags());
        }
    }
}

namespace WindowsEmDia
{
    // Text tabs with an accent underline on the active one.
    internal sealed class TabBar : Control
    {
        public readonly List<string> Tabs = new List<string>();
        private int index;
        private int hot = -1;
        public event EventHandler Changed;

        public TabBar()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable, true);
            TabStop = true;
            Cursor = Cursors.Hand;
            Font = Ui.Font(9.5f, false);
        }

        public int SelectedIndex
        {
            get { return index; }
            set
            {
                if (value == index) return;
                index = value;
                Invalidate();
                var handler = Changed;
                if (handler != null) handler(this, EventArgs.Empty);
            }
        }

        private Rectangle TabRect(int i)
        {
            int pad = (int)(14 * DeviceDpi / 96.0);
            int x = 0;
            for (int k = 0; k < i; k++) x += TextRenderer.MeasureText(Tabs[k], Ui.Font(9.5f, true), Size.Empty, TextFormatFlags.NoPadding).Width + 2 * pad;
            int w = TextRenderer.MeasureText(Tabs[i], Ui.Font(9.5f, true), Size.Empty, TextFormatFlags.NoPadding).Width + 2 * pad;
            return new Rectangle(x, 0, w, Height);
        }

        private int Hit(Point point)
        {
            for (int i = 0; i < Tabs.Count; i++) if (TabRect(i).Contains(point)) return i;
            return -1;
        }

        protected override bool IsInputKey(Keys key) { return key == Keys.Left || key == Keys.Right || base.IsInputKey(key); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Right && index < Tabs.Count - 1) SelectedIndex = index + 1;
            else if (e.KeyCode == Keys.Left && index > 0) SelectedIndex = index - 1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int i = Hit(e.Location);
            if (i != hot) { hot = i; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = -1; Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int i = Hit(e.Location);
            if (i >= 0) { Focus(); SelectedIndex = i; }
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var p = Ui.P;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent == null ? p.Canvas : Parent.BackColor);
            float s = g.DpiX / 96f;
            using (var pen = new Pen(p.Border)) g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
            for (int i = 0; i < Tabs.Count; i++)
            {
                var r = TabRect(i);
                bool active = i == index;
                Color ink = active ? p.Text : (i == hot ? p.Text : p.Muted);
                TextRenderer.DrawText(g, Tabs[i], Ui.Font(9.5f, true), new Rectangle(r.X, r.Y, r.Width, r.Height - 2), ink,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                if (active)
                    using (var brush = new SolidBrush(p.Accent)) g.FillRectangle(brush, r.X + 8 * s, Height - 2 * s, r.Width - 16 * s, 2 * s);
                if (active && Focused && ShowFocusCues)
                    Ui.FillRound(g, new RectangleF(r.X + 2, 4, r.Width - 4, Height - 10), 6 * s, Color.Transparent, p.Accent, 2f);
            }
        }
    }

    // One measured value (speed, latency) with its unit.
    internal sealed class StatTile : Control
    {
        public string Caption = "";
        private string value = "—";
        private string unit = "";

        public StatTile() { SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true); }

        public void Set(string newValue, string newUnit)
        {
            value = newValue; unit = newUnit;
            AccessibleName = Caption;
            AccessibleDescription = value + " " + unit;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var p = Ui.P;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent == null ? p.Canvas : Parent.BackColor);
            float s = g.DpiX / 96f;
            Ui.FillRound(g, new RectangleF(.5f, .5f, Width - 1, Height - 1), 8 * s, p.Surface, p.Border, 1f);
            TextRenderer.DrawText(g, Caption, Ui.Font(9f, false), new Point((int)(16 * s), (int)(12 * s)), p.Muted, TextFormatFlags.NoPadding);
            var big = Ui.Font(20f, true);
            var size = TextRenderer.MeasureText(value, big, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, value, big, new Point((int)(16 * s), (int)(36 * s)), p.Text, TextFormatFlags.NoPadding);
            if (unit.Length > 0)
                TextRenderer.DrawText(g, unit, Ui.Font(9.5f, false), new Point((int)(16 * s) + size.Width + (int)(6 * s), (int)(48 * s)), p.Muted,
                    TextFormatFlags.NoPadding);
        }
    }
}
