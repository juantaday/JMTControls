#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;
#if DESIGNER_SDK
using Microsoft.DotNet.DesignTools.Designers;
using Microsoft.DotNet.DesignTools.Designers.Actions;
#endif

namespace JMTControls.NetCore.Controls
{
    public enum GroupCaptionLocation { Top, Bottom, Left, Right }
    public enum GroupButtonsLocation { AfterText, BeforeText }
    public enum GroupButtonStyle { Push, Check }

    public class JMTGroupButtonEventArgs : EventArgs
    {
        public JMTGroupButtonEventArgs(JMTGroupButton button) => Button = button;
        public JMTGroupButton Button { get; }
    }

    public class JMTCaptionDrawEventArgs : HandledEventArgs
    {
        public JMTCaptionDrawEventArgs(Graphics g, Rectangle bounds) { Graphics = g; Bounds = bounds; }
        public Graphics Graphics { get; }
        public Rectangle Bounds { get; }
    }

    [ToolboxItem(false), DesignTimeVisible(false)]
    public class JMTGroupButton
    {
        internal JMTGroupControl? Owner;
        private string _caption = "...", _toolTip = "";
        private Image? _image;
        private bool _checked, _enabled = true, _visible = true;

        public string Caption { get => _caption; set { _caption = value ?? ""; Owner?.Invalidate(); } }
        [DefaultValue("")] public string ToolTip { get => _toolTip; set => _toolTip = value ?? ""; }
        [DefaultValue(null)] public Image? Image { get => _image; set { _image = value; Owner?.Invalidate(); } }
        [DefaultValue(GroupButtonStyle.Push)] public GroupButtonStyle Style { get; set; }
        [DefaultValue(true)] public bool Enabled { get => _enabled; set { _enabled = value; Owner?.Invalidate(); } }
        [DefaultValue(true)] public bool Visible { get => _visible; set { _visible = value; Owner?.Invalidate(); } }

        [DefaultValue(false)]
        public bool Checked
        {
            get => _checked;
            set
            {
                if (_checked == value) return;
                _checked = value;
                Owner?.OnButtonChecked(this);
            }
        }

        [Browsable(false), DefaultValue(null)] public object? Tag { get; set; }
        public override string ToString() => Caption;
    }

    public class JMTGroupButtonCollection : Collection<JMTGroupButton>
    {
        private readonly JMTGroupControl _owner;
        internal JMTGroupButtonCollection(JMTGroupControl owner) => _owner = owner;

        protected override void InsertItem(int index, JMTGroupButton item) { item.Owner = _owner; base.InsertItem(index, item); _owner.Invalidate(); }
        protected override void SetItem(int index, JMTGroupButton item) { item.Owner = _owner; base.SetItem(index, item); _owner.Invalidate(); }
        protected override void RemoveItem(int index) { this[index].Owner = null; base.RemoveItem(index); _owner.Invalidate(); }
        protected override void ClearItems() { foreach (var b in this) b.Owner = null; base.ClearItems(); _owner.Invalidate(); }
    }

    [ToolboxItem(true)]
    [DefaultEvent(nameof(CustomButtonClick))]
#if DESIGNER_SDK
    [Designer(typeof(JMTGroupDesigner))]
#endif
    public class JMTGroupControl : Panel
    {
        private GroupCaptionLocation _location = GroupCaptionLocation.Top;
        private GroupButtonsLocation _buttonsLocation = GroupButtonsLocation.AfterText;
        private bool _showCaption = true;
        private int _captionHeight, _radius = 8;
        private Color _captionBack = Color.FromArgb(240, 242, 245);
        private Color _captionFore = Color.FromArgb(32, 32, 32);
        private Color _border = Color.FromArgb(200, 204, 210);
        private Font? _captionFont;
        private Image? _captionImage;
        private JMTGroupButton? _hover, _pressed;
        private readonly ToolTip _tips = new();

        public JMTGroupControl()
        {
            CustomHeaderButtons = new JMTGroupButtonCollection(this);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override Size DefaultSize => new(250, 150);

        #region Propiedades

        [System.Diagnostics.CodeAnalysis.AllowNull]
        [Browsable(true), EditorBrowsable(EditorBrowsableState.Always)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public override string Text { get => base.Text; set { base.Text = value; Invalidate(); } }

        [Category("Caption"), DefaultValue(true)]
        public bool ShowCaption { get => _showCaption; set { _showCaption = value; Relayout(); } }

        [Category("Caption"), DefaultValue(GroupCaptionLocation.Top)]
        public GroupCaptionLocation CaptionLocation { get => _location; set { _location = value; Relayout(); } }

        [Category("Caption"), DefaultValue(0), Description("0 = automático según la fuente.")]
        public int CaptionHeight { get => _captionHeight; set { _captionHeight = Math.Max(0, value); Relayout(); } }

        [Category("Caption"), DefaultValue(typeof(Color), "240, 242, 245")]
        public Color CaptionBackColor { get => _captionBack; set { _captionBack = value; Invalidate(); } }

        [Category("Caption"), DefaultValue(typeof(Color), "32, 32, 32")]
        public Color CaptionForeColor { get => _captionFore; set { _captionFore = value; Invalidate(); } }

        [Category("Caption")]
        public Font CaptionFont { get => _captionFont ?? Font; set { _captionFont = value; Relayout(); } }
        private bool ShouldSerializeCaptionFont() => _captionFont != null;
        private void ResetCaptionFont() { _captionFont = null; Relayout(); }

        [Category("Caption"), DefaultValue(null)]
        public Image? CaptionImage { get => _captionImage; set { _captionImage = value; Invalidate(); } }

        [Category("Appearance"), DefaultValue(typeof(Color), "200, 204, 210")]
        public Color BorderColor { get => _border; set { _border = value; Invalidate(); } }

        [Category("Appearance"), DefaultValue(8)]
        public int CornerRadius { get => _radius; set { _radius = Math.Max(0, value); Invalidate(); } }

        [Category("Header Buttons"), DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
        public JMTGroupButtonCollection CustomHeaderButtons { get; }

        [Category("Header Buttons"), DefaultValue(GroupButtonsLocation.AfterText)]
        public GroupButtonsLocation CustomHeaderButtonsLocation
        {
            get => _buttonsLocation;
            set { _buttonsLocation = value; Invalidate(); }
        }

        #endregion

        public event EventHandler<JMTGroupButtonEventArgs>? CustomButtonClick;
        public event EventHandler<JMTGroupButtonEventArgs>? CustomButtonChecked;
        public event EventHandler<JMTGroupButtonEventArgs>? CustomButtonUnchecked;
        public event EventHandler<JMTCaptionDrawEventArgs>? CustomDrawCaption;

        internal void OnButtonChecked(JMTGroupButton button)
        {
            Invalidate();
            (button.Checked ? CustomButtonChecked : CustomButtonUnchecked)?.Invoke(this, new(button));
        }

        #region Geometría

        private bool Vertical => _location is GroupCaptionLocation.Left or GroupCaptionLocation.Right;

        private int CaptionSize => !_showCaption ? 0 :
            _captionHeight > 0 ? _captionHeight :
            Math.Max(CaptionFont.Height, LogicalToDeviceUnits(16)) + LogicalToDeviceUnits(12);

        private Rectangle CaptionBounds
        {
            get
            {
                int s = CaptionSize;
                return _location switch
                {
                    GroupCaptionLocation.Bottom => new(0, Height - s, Width, s),
                    GroupCaptionLocation.Left => new(0, 0, s, Height),
                    GroupCaptionLocation.Right => new(Width - s, 0, s, Height),
                    _ => new(0, 0, Width, s)
                };
            }
        }

        // Los controles hijos (incluidos los Dock = Fill) respetan el título
        public override Rectangle DisplayRectangle
        {
            get
            {
                int s = CaptionSize;
                int left = 1 + Padding.Left + (_location == GroupCaptionLocation.Left ? s : 0);
                int top = 1 + Padding.Top + (_location == GroupCaptionLocation.Top ? s : 0);
                int right = 1 + Padding.Right + (_location == GroupCaptionLocation.Right ? s : 0);
                int bottom = 1 + Padding.Bottom + (_location == GroupCaptionLocation.Bottom ? s : 0);
                return new Rectangle(left, top, Math.Max(0, Width - left - right), Math.Max(0, Height - top - bottom));
            }
        }

        // El título se calcula siempre en horizontal y se rota para Left/Right
        private Matrix CaptionTransform()
        {
            var c = CaptionBounds;
            var m = new Matrix();
            if (_location == GroupCaptionLocation.Left) { m.Translate(c.Left, c.Bottom); m.Rotate(-90); }
            else if (_location == GroupCaptionLocation.Right) { m.Translate(c.Right, c.Top); m.Rotate(90); }
            else m.Translate(c.Left, c.Top);
            return m;
        }

        private List<(JMTGroupButton Button, Rectangle Bounds)> ButtonRects()
        {
            var result = new List<(JMTGroupButton, Rectangle)>();
            if (!_showCaption) return result;

            int length = Vertical ? Height : Width;
            int size = CaptionSize - LogicalToDeviceUnits(6);
            bool after = _buttonsLocation == GroupButtonsLocation.AfterText;
            int x = after ? length - LogicalToDeviceUnits(6) : LogicalToDeviceUnits(6);
            var visible = CustomHeaderButtons.Where(b => b.Visible);

            foreach (var b in after ? visible.Reverse() : visible)
            {
                int w = b.Image != null ? size : Math.Max(size, TextRenderer.MeasureText(b.Caption, Font).Width + 6);
                if (after) x -= w;
                result.Add((b, new Rectangle(x, LogicalToDeviceUnits(3), w, size)));
                if (!after) x += w + 2; else x -= 2;
            }
            return result;
        }

        private JMTGroupButton? HitButton(Point p)
        {
            using var m = CaptionTransform();
            m.Invert();
            var points = new[] { p };
            m.TransformPoints(points);
            return ButtonRects().FirstOrDefault(r => r.Button.Enabled && r.Bounds.Contains(points[0])).Button;
        }

        private void Relayout() { PerformLayout(); Invalidate(); }

        #endregion

        #region Dibujo

        private GraphicsPath Outline()
        {
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            var path = new GraphicsPath();
            int d = Math.Min(_radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { path.AddRectangle(r); return path; }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 2 || Height < 2) return;
            var g = e.Graphics;
            using var path = Outline();

            // Esquinas con el color del contenedor y cuerpo redondeado
            g.Clear(Parent?.BackColor is { A: 255 } parent ? parent : SystemColors.Control);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var body = new SolidBrush(BackColor)) g.FillPath(body, path);

            if (_showCaption) DrawCaption(g, path);

            using (var pen = new Pen(_border)) g.DrawPath(pen, path);
            base.OnPaint(e);
        }

        private void DrawCaption(Graphics g, GraphicsPath outline)
        {
            var bounds = CaptionBounds;
            var custom = new JMTCaptionDrawEventArgs(g, bounds);
            CustomDrawCaption?.Invoke(this, custom);
            if (custom.Handled) return;

            var state = g.Save();
            g.SetClip(outline);
            using (var back = new SolidBrush(_captionBack)) g.FillRectangle(back, bounds);

            using (var transform = CaptionTransform()) g.MultiplyTransform(transform);
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            int length = Vertical ? Height : Width, height = CaptionSize, gap = LogicalToDeviceUnits(8);
            var buttons = ButtonRects();
            int start = gap, end = length - gap;
            if (buttons.Count > 0)
            {
                if (_buttonsLocation == GroupButtonsLocation.AfterText) end = buttons.Min(b => b.Bounds.Left) - gap;
                else start = buttons.Max(b => b.Bounds.Right) + gap;
            }

            if (_captionImage != null)
            {
                int icon = LogicalToDeviceUnits(16);
                g.DrawImage(_captionImage, start, (height - icon) / 2, icon, icon);
                start += icon + gap / 2;
            }

            using var format = new StringFormat(StringFormatFlags.NoWrap)
            {
                LineAlignment = StringAlignment.Center,
                Trimming = StringTrimming.EllipsisCharacter,
                HotkeyPrefix = ShowKeyboardCues ? HotkeyPrefix.Show : HotkeyPrefix.Hide
            };
            using var fore = new SolidBrush(Enabled ? _captionFore : SystemColors.GrayText);
            g.DrawString(Text, CaptionFont, fore, new RectangleF(start, 0, Math.Max(0, end - start), height), format);

            format.Alignment = StringAlignment.Center;
            foreach (var (button, r) in buttons)
            {
                int alpha = button == _pressed || button.Checked ? 55 : button == _hover ? 28 : 0;
                using (var hot = new SolidBrush(Color.FromArgb(alpha, _captionFore))) g.FillRectangle(hot, r);

                if (button.Image == null)
                    g.DrawString(button.Caption, Font, button.Enabled ? fore : SystemBrushes.GrayText, r, format);
                else
                {
                    var box = Rectangle.Inflate(r, -3, -3);
                    if (button.Enabled) g.DrawImage(button.Image, box);
                    else ControlPaint.DrawImageDisabled(g, button.Image, box.X, box.Y, _captionBack);
                }
            }
            g.Restore(state);

            using var line = new Pen(_border);
            if (_location == GroupCaptionLocation.Top) g.DrawLine(line, 0, bounds.Bottom, Width, bounds.Bottom);
            else if (_location == GroupCaptionLocation.Bottom) g.DrawLine(line, 0, bounds.Top, Width, bounds.Top);
            else if (_location == GroupCaptionLocation.Left) g.DrawLine(line, bounds.Right, 0, bounds.Right, Height);
            else g.DrawLine(line, bounds.Left, 0, bounds.Left, Height);
        }

        #endregion

        #region Eventos

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var hit = HitButton(e.Location);
            if (hit == _hover) return;
            _hover = hit;
            _tips.SetToolTip(this, hit?.ToolTip);
            Cursor = hit != null ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = null; Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            _pressed = HitButton(e.Location);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            var button = _pressed;
            _pressed = null;
            Invalidate();
            if (button == null || e.Button != MouseButtons.Left || HitButton(e.Location) != button) return;
            if (button.Style == GroupButtonStyle.Check) button.Checked = !button.Checked;
            CustomButtonClick?.Invoke(this, new(button));
        }

        protected override bool ProcessMnemonic(char charCode)
        {
            if (!_showCaption || !Enabled || !IsMnemonic(charCode, Text)) return false;
            SelectNextControl(null, true, true, true, false);
            return true;
        }

        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Relayout(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
        protected override void OnPaddingChanged(EventArgs e) { base.OnPaddingChanged(e); Relayout(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _tips.Dispose();
            base.Dispose(disposing);
        }

        #endregion
    }

#if DESIGNER_SDK
    // ParentControlDesigner permite arrastrar controles dentro del grupo
    public class JMTGroupDesigner : ParentControlDesigner
    {
        public override DesignerActionListCollection ActionLists
        {
            get
            {
                var lists = new DesignerActionListCollection();
                lists.Add(new JMTGroupActionList((JMTGroupControl)Component));
                return lists;
            }
        }
    }

    public class JMTGroupActionList : DesignerActionList
    {
        private readonly JMTGroupControl _control;
        public JMTGroupActionList(JMTGroupControl control) : base(control) => _control = control;

        public string Text { get => _control.Text; set => Set(nameof(Text), value); }
        public bool ShowCaption { get => _control.ShowCaption; set => Set(nameof(ShowCaption), value); }
        public GroupCaptionLocation CaptionLocation { get => _control.CaptionLocation; set => Set(nameof(CaptionLocation), value); }

        public override DesignerActionItemCollection GetSortedActionItems()
        {
            var list = new DesignerActionItemCollection();
            list.Add(new DesignerActionPropertyItem(nameof(Text), "Título"));
            list.Add(new DesignerActionPropertyItem(nameof(ShowCaption), "Mostrar título"));
            list.Add(new DesignerActionPropertyItem(nameof(CaptionLocation), "Posición del título"));
            return list;
        }

        private void Set(string name, object value) =>
            TypeDescriptor.GetProperties(_control)[name]!.SetValue(_control, value);
    }
#endif
}