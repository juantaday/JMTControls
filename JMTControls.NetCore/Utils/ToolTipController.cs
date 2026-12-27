using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace JMTControls.NetCore.Utils
{
    public enum ToolTipIconType { None, Information, Question, Warning, Error, Shield }

    public enum ToolTipAnchor { Default, Cursor, Object }

    public enum ToolTipLocation
    {
        Default,
        TopLeft, TopCenter, TopRight,
        BottomLeft, BottomCenter, BottomRight,
        LeftTop, LeftCenter, LeftBottom,
        RightTop, RightCenter, RightBottom
    }

    public class ToolTipBeforeShowEventArgs : EventArgs
    {
        public ToolTipBeforeShowEventArgs(Control? control, string toolTip, string title,
            ToolTipIconType iconType, ToolTipLocation location)
        {
            Control = control;
            ToolTip = toolTip;
            Title = title;
            IconType = iconType;
            ToolTipLocation = location;
        }

        public Control? Control { get; }
        public string ToolTip { get; set; }
        public string Title { get; set; }
        public ToolTipIconType IconType { get; set; }
        public ToolTipLocation ToolTipLocation { get; set; }

        /// <summary>Poner en false para no mostrar el tooltip.</summary>
        public bool Show { get; set; } = true;
    }

    [ProvideProperty("ToolTip", typeof(Control))]
    [ProvideProperty("Title", typeof(Control))]
    [ProvideProperty("ToolTipIconType", typeof(Control))]
    [ProvideProperty("ToolTipAnchor", typeof(Control))] // CAMBIO 1
    [DefaultEvent(nameof(BeforeShow))]
    [ToolboxItem(true)]
    [Description("Administra los tooltips de los controles.")]
    public class ToolTipController : Component, IExtenderProvider
    {
        private sealed class Info
        {
            public string Text = string.Empty;
            public string Title = string.Empty;
            public ToolTipIconType Icon = ToolTipIconType.None;
            public ToolTipAnchor Anchor = ToolTipAnchor.Default; 

            public bool IsEmpty => Text.Length == 0 && Title.Length == 0 &&
                Icon == ToolTipIconType.None && Anchor == ToolTipAnchor.Default;
        }

        private static ToolTipController? _default;

        private readonly Dictionary<Control, Info> _items = new Dictionary<Control, Info>();
        private readonly Timer _initialTimer = new Timer();
        private readonly Timer _autoPopTimer = new Timer();
        private readonly Timer _hoverTimer = new Timer { Interval = 300 };

        private Popup? _popup;
        private Control? _activeControl;
        private DateTime _lastHidden = DateTime.MinValue;
        private Font? _font;
        private bool _active = true;
        private bool _showShadow = true;
        private int _initialDelay = 500;
        private int _reshowDelay = 100;
        private int _autoPopDelay = 5000;

        public ToolTipController()
        {
            _initialTimer.Tick += OnInitialTick;
            _autoPopTimer.Tick += OnAutoPopTick;
            _hoverTimer.Tick += OnHoverTick;
        }

        public ToolTipController(IContainer container) : this()
        {
            container.Add(this);
        }

        public static ToolTipController DefaultController => _default ??= new ToolTipController();

        [Category("Events")]
        public event EventHandler<ToolTipBeforeShowEventArgs>? BeforeShow;

        #region Propiedades

        [Category("Behavior"), DefaultValue(true)]
        public bool Active
        {
            get => _active;
            set { _active = value; if (!value) HideHint(); }
        }

        [Category("Behavior"), DefaultValue(500)]
        public int InitialDelay { get => _initialDelay; set => _initialDelay = Math.Max(1, value); }

        [Category("Behavior"), DefaultValue(100)]
        public int ReshowDelay { get => _reshowDelay; set => _reshowDelay = Math.Max(1, value); }

        [Category("Behavior"), DefaultValue(5000)]
        public int AutoPopDelay { get => _autoPopDelay; set => _autoPopDelay = Math.Max(1, value); }

        [Category("Behavior"), DefaultValue(false)]
        public bool KeepWhileHovered { get; set; }

        [Category("ToolTip"), DefaultValue(ToolTipLocation.BottomRight)]
        public ToolTipLocation ToolTipLocation { get; set; } = ToolTipLocation.BottomRight;

        [Category("ToolTip"), DefaultValue(ToolTipAnchor.Default)]
        public ToolTipAnchor ToolTipAnchor { get; set; } = ToolTipAnchor.Default;

        [Category("Appearance"), DefaultValue(false)]
        public bool ShowBeak { get; set; }

        [Category("Appearance"), DefaultValue(false)]
        public bool Rounded { get; set; }

        [Category("Appearance"), DefaultValue(7)]
        public int RoundRadius { get; set; } = 7;

        [Category("Appearance"), DefaultValue(true)]
        public bool ShowShadow
        {
            get => _showShadow;
            set
            {
                if (_showShadow == value) return;
                _showShadow = value;
                DestroyPopup(); // el estilo de sombra se fija al crear la ventana
            }
        }

        [Category("Appearance"), DefaultValue(320)]
        public int MaxWidth { get; set; } = 320;

        [Category("Appearance"), DefaultValue(typeof(Color), "White")]
        public Color BackColor { get; set; } = Color.White;

        [Category("Appearance"), DefaultValue(typeof(Color), "64, 64, 64")]
        public Color ForeColor { get; set; } = Color.FromArgb(64, 64, 64);

        [Category("Appearance"), DefaultValue(typeof(Color), "Silver")]
        public Color BorderColor { get; set; } = Color.Silver;

        [Category("Appearance")]
        public Font Font
        {
            get => _font ?? SystemFonts.MessageBoxFont!;
            set => _font = value;
        }

        private bool ShouldSerializeFont() => _font != null;
        private void ResetFont() => _font = null;

        #endregion

        #region Propiedades extendidas

        public bool CanExtend(object extendee) => extendee is Control && extendee != _popup;

        [Category("Tooltip"), DefaultValue(""), Localizable(true)]
        [Editor("System.ComponentModel.Design.MultilineStringEditor, System.Design",
                "System.Drawing.Design.UITypeEditor, System.Drawing")]
        public string GetToolTip(Control control) =>
            _items.TryGetValue(control, out var info) ? info.Text : string.Empty;

        public void SetToolTip(Control control, string? value) =>
            Change(control, i => i.Text = value ?? string.Empty);

        [Category("Tooltip"), DefaultValue(""), Localizable(true)]
        public string GetTitle(Control control) =>
            _items.TryGetValue(control, out var info) ? info.Title : string.Empty;

        public void SetTitle(Control control, string? value) =>
            Change(control, i => i.Title = value ?? string.Empty);

        [Category("Tooltip"), DefaultValue(ToolTipIconType.None)]
        public ToolTipIconType GetToolTipIconType(Control control) =>
            _items.TryGetValue(control, out var info) ? info.Icon : ToolTipIconType.None;

        public void SetToolTipIconType(Control control, ToolTipIconType value) =>
            Change(control, i => i.Icon = value);

        // CAMBIO 3: ahora se guarda para cada control
        [Category("Tooltip"), DefaultValue(ToolTipAnchor.Default)]
        public ToolTipAnchor GetToolTipAnchor(Control control) =>
            _items.TryGetValue(control, out var info) ? info.Anchor : ToolTipAnchor.Default;

        public void SetToolTipAnchor(Control control, ToolTipAnchor value) =>
            Change(control, i => i.Anchor = value);

        private void Change(Control control, Action<Info> change)
        {
            bool exists = _items.TryGetValue(control, out var info);
            info ??= new Info();
            change(info);

            if (info.IsEmpty)
            {
                if (exists) Remove(control);
            }
            else if (!exists)
            {
                _items.Add(control, info);
                control.MouseEnter += OnControlMouseEnter;
                control.MouseLeave += OnControlMouseLeave;
                control.MouseDown += OnControlMouseDown;
                control.Disposed += OnControlDisposed;
            }
        }

        private void Remove(Control control)
        {
            control.MouseEnter -= OnControlMouseEnter;
            control.MouseLeave -= OnControlMouseLeave;
            control.MouseDown -= OnControlMouseDown;
            control.Disposed -= OnControlDisposed;
            _items.Remove(control);

            if (_activeControl == control) HideHint();
        }

        #endregion

        #region Mostrar y ocultar

        public void ShowHint(string toolTip) =>
            ShowHint(toolTip, string.Empty, Cursor.Position);

        public void ShowHint(string toolTip, string title) =>
            ShowHint(toolTip, title, Cursor.Position);

        public void ShowHint(string toolTip, Point screenPoint) =>
            ShowHint(toolTip, string.Empty, screenPoint);

        public void ShowHint(string toolTip, string title, Point screenPoint) =>
            Display(null, toolTip, title, ToolTipIconType.None, CursorArea(screenPoint), ToolTipLocation);

        public void ShowHint(string toolTip, Control control, ToolTipLocation location) =>
            ShowHint(toolTip, string.Empty, control, location);

        public void ShowHint(string toolTip, string title, Control control, ToolTipLocation location)
        {
            _activeControl = control;
            Display(control, toolTip, title, GetToolTipIconType(control),
                control.RectangleToScreen(control.ClientRectangle), location);
        }

        public void HideHint()
        {
            _initialTimer.Stop();
            _autoPopTimer.Stop();
            _hoverTimer.Stop();

            if (_popup != null && !_popup.IsDisposed && _popup.Visible)
            {
                _popup.Hide();
                _lastHidden = DateTime.UtcNow;
            }
        }

        private static Rectangle CursorArea(Point p) => new Rectangle(p.X - 1, p.Y - 1, 2, 20);

        private void Display(Control? control, string? toolTip, string? title, ToolTipIconType icon,
            Rectangle anchorArea, ToolTipLocation location)
        {
            if (!Active || DesignMode) return;

            var args = new ToolTipBeforeShowEventArgs(control, toolTip ?? string.Empty,
                title ?? string.Empty, icon, location);
            BeforeShow?.Invoke(this, args);

            if (!args.Show || (string.IsNullOrEmpty(args.ToolTip) && string.IsNullOrEmpty(args.Title)))
            {
                HideHint();
                return;
            }

            if (_popup == null || _popup.IsDisposed)
                _popup = new Popup(this);

            _hoverTimer.Stop();

            float scale = (control?.DeviceDpi ?? 96) / 96f;
            _popup.Present(args, anchorArea, scale);

            _autoPopTimer.Stop();
            _autoPopTimer.Interval = AutoPopDelay;
            _autoPopTimer.Start();
        }

        #endregion

        #region Eventos internos

        private void OnControlMouseEnter(object? sender, EventArgs e)
        {
            if (!Active || DesignMode || !(sender is Control control)) return;

            if (control == _activeControl && _popup != null && !_popup.IsDisposed && _popup.Visible)
                return;

            HideHint();
            _activeControl = control;

            bool recent = (DateTime.UtcNow - _lastHidden).TotalMilliseconds < 500;
            _initialTimer.Interval = recent ? ReshowDelay : InitialDelay;
            _initialTimer.Start();
        }

        private void OnControlMouseLeave(object? sender, EventArgs e)
        {
            _initialTimer.Stop();

            // Con KeepWhileHovered decide el temporizador, para poder llegar al tooltip
            if (!KeepWhileHovered) HideHint();
        }

        private void OnControlMouseDown(object? sender, MouseEventArgs e) => HideHint();

        private void OnControlDisposed(object? sender, EventArgs e)
        {
            if (sender is Control control) Remove(control);
        }

        private void OnInitialTick(object? sender, EventArgs e)
        {
            _initialTimer.Stop();

            var control = _activeControl;
            if (control == null || control.IsDisposed || !_items.TryGetValue(control, out var info))
                return;

            // CAMBIO 4: manda el valor del control; si es Default, se usa el global
            var anchor = info.Anchor != ToolTipAnchor.Default ? info.Anchor : ToolTipAnchor;
            bool atObject = anchor == ToolTipAnchor.Object;

            Rectangle area = atObject
                ? control.RectangleToScreen(control.ClientRectangle)
                : CursorArea(Cursor.Position);

            Display(control, info.Text, info.Title, info.Icon, area, ToolTipLocation);

            // Solo los tooltips abiertos al pasar el mouse vigilan el cursor
            if (KeepWhileHovered && _popup != null && !_popup.IsDisposed && _popup.Visible)
                _hoverTimer.Start();
        }

        private void OnAutoPopTick(object? sender, EventArgs e)
        {
            if (KeepWhileHovered && IsCursorOver(_popup)) return;
            HideHint();
        }

        private void OnHoverTick(object? sender, EventArgs e)
        {
            if (!IsCursorOver(_popup) && !IsCursorOver(_activeControl))
                HideHint();
        }

        private static bool IsCursorOver(Control? control)
        {
            if (control == null || control.IsDisposed || !control.Visible) return false;

            Rectangle area = control is Form
                ? control.Bounds
                : control.RectangleToScreen(control.ClientRectangle);

            return area.Contains(Cursor.Position);
        }

        #endregion

        private void DestroyPopup()
        {
            _popup?.Dispose();
            _popup = null;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (var control in _items.Keys.ToList())
                    Remove(control);

                _initialTimer.Dispose();
                _autoPopTimer.Dispose();
                _hoverTimer.Dispose();
                DestroyPopup();

                if (_default == this) _default = null;
            }

            base.Dispose(disposing);
        }

        #region Ventana del tooltip

        private sealed class Popup : Form
        {
            private enum Side { Top, Bottom, Left, Right }

            private readonly ToolTipController _owner;

            private string _text = string.Empty;
            private string _title = string.Empty;
            private ToolTipIconType _icon;
            private Font? _titleFont;
            private Rectangle _iconBounds, _titleBounds, _textBounds, _body;
            private Side _side;
            private int _beak, _beakPosition, _radius;

            private const TextFormatFlags Flags =
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

            public Popup(ToolTipController owner)
            {
                _owner = owner;
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                AutoScaleMode = AutoScaleMode.None;
                MinimumSize = Size.Empty;
                DoubleBuffered = true;
            }

            protected override bool ShowWithoutActivation => true;

            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= 0x08000000 | 0x00000080 | 0x00000008; // NOACTIVATE, TOOLWINDOW, TOPMOST
                    if (_owner != null && _owner.ShowShadow)
                        cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
                    return cp;
                }
            }

            public void Present(ToolTipBeforeShowEventArgs args, Rectangle anchor, float scale)
            {
                _text = args.ToolTip ?? string.Empty;
                _title = args.Title ?? string.Empty;
                _icon = args.IconType;

                _titleFont?.Dispose();
                _titleFont = new Font(_owner.Font, FontStyle.Bold);

                Size body = Measure(scale);
                _beak = _owner.ShowBeak ? (int)(7 * scale) : 0;
                _radius = _owner.Rounded ? (int)(_owner.RoundRadius * scale) : 0;
                _radius = Math.Max(0, Math.Min(_radius, Math.Min(body.Width, body.Height) / 2));

                Place(body, anchor, args.ToolTipLocation, scale);

                Region? old = Region;
                if (_beak > 0 || _radius > 0)
                {
                    using var path = BuildPath(new Rectangle(Point.Empty, Size), _body);
                    Region = new Region(path);
                }
                else
                {
                    Region = null;
                }
                old?.Dispose();

                if (!Visible) Show();
                Invalidate();
            }

            private Size Measure(float scale)
            {
                int pad = (int)(8 * scale);
                int iconSize = _icon == ToolTipIconType.None ? 0 : (int)(16 * scale);
                int iconSpace = iconSize == 0 ? 0 : iconSize + pad;
                var max = new Size(Math.Max(50, (int)(_owner.MaxWidth * scale) - iconSpace - 2 * pad), int.MaxValue);

                Size title = _title.Length == 0 ? Size.Empty : TextRenderer.MeasureText(_title, _titleFont!, max, Flags);
                Size text = _text.Length == 0 ? Size.Empty : TextRenderer.MeasureText(_text, _owner.Font, max, Flags);

                int gap = title.Height > 0 && text.Height > 0 ? (int)(4 * scale) : 0;
                int width = Math.Max(title.Width, text.Width);
                int height = Math.Max(iconSize, title.Height + gap + text.Height);
                int left = pad + iconSpace;

                _iconBounds = new Rectangle(pad, pad, iconSize, iconSize);
                _titleBounds = new Rectangle(left, pad, width, title.Height);
                _textBounds = new Rectangle(left, pad + title.Height + gap, width, text.Height);

                return new Size(left + width + pad, height + 2 * pad);
            }

            private void Place(Size body, Rectangle anchor, ToolTipLocation location, float scale)
            {
                if (location == ToolTipLocation.Default) location = ToolTipLocation.BottomRight;

                string name = location.ToString();
                _side = name.StartsWith("Top") ? Side.Top
                      : name.StartsWith("Bottom") ? Side.Bottom
                      : name.StartsWith("Left") ? Side.Left
                      : Side.Right;

                Point center = new Point(anchor.Left + anchor.Width / 2, anchor.Top + anchor.Height / 2);
                Rectangle screen = Screen.FromPoint(center).WorkingArea;
                int gap = 2;

                // Si no cabe en el lado pedido, se usa el opuesto
                if (_side == Side.Bottom && anchor.Bottom + gap + _beak + body.Height > screen.Bottom) _side = Side.Top;
                else if (_side == Side.Top && anchor.Top - gap - _beak - body.Height < screen.Top) _side = Side.Bottom;
                else if (_side == Side.Right && anchor.Right + gap + _beak + body.Width > screen.Right) _side = Side.Left;
                else if (_side == Side.Left && anchor.Left - gap - _beak - body.Width < screen.Left) _side = Side.Right;

                bool vertical = _side == Side.Top || _side == Side.Bottom;
                var size = new Size(body.Width + (vertical ? 0 : _beak), body.Height + (vertical ? _beak : 0));
                int offset = (int)(16 * scale);
                int x, y;

                if (vertical)
                {
                    x = name.EndsWith("Center") ? center.X - size.Width / 2
                      : name.EndsWith("Left") ? center.X - size.Width + offset
                      : center.X - offset;
                    y = _side == Side.Top ? anchor.Top - gap - size.Height : anchor.Bottom + gap;
                }
                else
                {
                    y = name.EndsWith("Center") ? center.Y - size.Height / 2
                      : name.EndsWith("Top") ? center.Y - size.Height + offset
                      : center.Y - offset;
                    x = _side == Side.Left ? anchor.Left - gap - size.Width : anchor.Right + gap;
                }

                x = Math.Max(screen.Left, Math.Min(x, screen.Right - size.Width));
                y = Math.Max(screen.Top, Math.Min(y, screen.Bottom - size.Height));

                _body = new Rectangle(_side == Side.Right ? _beak : 0, _side == Side.Bottom ? _beak : 0,
                    body.Width, body.Height);

                int along = vertical ? center.X - x : center.Y - y;
                int length = vertical ? body.Width : body.Height;
                int margin = _radius + _beak;
                _beakPosition = Math.Max(margin, Math.Min(along, length - margin));

                Bounds = new Rectangle(new Point(x, y), size);
            }

            private GraphicsPath BuildPath(Rectangle window, Rectangle body)
            {
                // window y body permiten generar el contorno de la región y el del borde
                int d = _radius * 2;
                int l = body.Left, t = body.Top;
                int r = Math.Min(body.Right, window.Right), b = Math.Min(body.Bottom, window.Bottom);
                var path = new GraphicsPath();

                void Corner(int x, int y, int cx, int cy, float start)
                {
                    if (d > 0) path.AddArc(x, y, d, d, start, 90);
                    else path.AddLine(cx, cy, cx, cy);
                }

                Corner(l, t, l, t, 180);
                if (_beak > 0 && _side == Side.Bottom)
                    path.AddLines(new[] { new Point(_beakPosition - _beak, t), new Point(_beakPosition, window.Top), new Point(_beakPosition + _beak, t) });

                Corner(r - d, t, r, t, 270);
                if (_beak > 0 && _side == Side.Left)
                    path.AddLines(new[] { new Point(r, _beakPosition - _beak), new Point(window.Right, _beakPosition), new Point(r, _beakPosition + _beak) });

                Corner(r - d, b - d, r, b, 0);
                if (_beak > 0 && _side == Side.Top)
                    path.AddLines(new[] { new Point(_beakPosition + _beak, b), new Point(_beakPosition, window.Bottom), new Point(_beakPosition - _beak, b) });

                Corner(l, b - d, l, b, 90);
                if (_beak > 0 && _side == Side.Right)
                    path.AddLines(new[] { new Point(l, _beakPosition + _beak), new Point(window.Left, _beakPosition), new Point(l, _beakPosition - _beak) });

                path.CloseFigure();
                return path;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.Clear(_owner.BackColor);
                g.SmoothingMode = SmoothingMode.AntiAlias;

                var window = new Rectangle(0, 0, Width - 1, Height - 1);
                var body = new Rectangle(_body.X, _body.Y, _body.Width - 1, _body.Height - 1);

                using (var path = BuildPath(window, body))
                using (var pen = new Pen(_owner.BorderColor))
                    g.DrawPath(pen, path);

                Point origin = _body.Location;
                Icon? icon = GetIcon(_icon);
                if (icon != null)
                {
                    using Bitmap bitmap = icon.ToBitmap();
                    Rectangle bounds = _iconBounds;
                    bounds.Offset(origin);
                    g.DrawImage(bitmap, bounds);
                }

                Rectangle title = _titleBounds;
                title.Offset(origin);
                Rectangle text = _textBounds;
                text.Offset(origin);

                TextRenderer.DrawText(g, _title, _titleFont, title, _owner.ForeColor, Flags);
                TextRenderer.DrawText(g, _text, _owner.Font, text, _owner.ForeColor, Flags);
            }

            private static Icon? GetIcon(ToolTipIconType type) => type switch
            {
                ToolTipIconType.Information => SystemIcons.Information,
                ToolTipIconType.Question => SystemIcons.Question,
                ToolTipIconType.Warning => SystemIcons.Warning,
                ToolTipIconType.Error => SystemIcons.Error,
                ToolTipIconType.Shield => SystemIcons.Shield,
                _ => null
            };

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    _titleFont?.Dispose();
                    Region?.Dispose();
                }

                base.Dispose(disposing);
            }
        }

        #endregion
    }
}
