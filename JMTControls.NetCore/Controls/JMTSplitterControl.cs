#nullable enable
using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
#if DESIGNER_SDK
using Microsoft.DotNet.DesignTools.Designers;
using Microsoft.DotNet.DesignTools.Designers.Actions;
#endif

namespace JMTControls.NetCore.Controls
{
    [ToolboxItem(true)]
    [Description("Permite redimensionar los controles acoplados a sus bordes.")]
#if DESIGNER_SDK
    [Designer(typeof(JMTSplitterDesigner))]
#endif
    public class JMTSplitterControl : Splitter
    {
        private const int GripDots = 5;

        private Color _lineColor = Color.Silver;
        private Color _hoverColor = Color.FromArgb(0, 120, 215);
        private Color _pressedColor = Color.FromArgb(0, 84, 153);
        private int _lineThickness = 1;
        private int _fadeLength = 20;
        private bool _showSplitGlyph = true;
        private bool _hover, _pressed;

        public JMTSplitterControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Width = 6; // Splitter conserva este grosor aunque cambie el Dock
        }

        private bool IsVertical => Dock is DockStyle.Left or DockStyle.Right;

        #region Propiedades

        [DefaultValue(typeof(Color), "Transparent")]
        public override Color BackColor
        {
            get => base.BackColor;
            set => base.BackColor = value;
        }

        [Category("Appearance"), DefaultValue(typeof(Color), "Silver")]
        public Color LineColor
        {
            get => _lineColor;
            set { _lineColor = value; Invalidate(); }
        }

        [Category("Appearance"), DefaultValue(typeof(Color), "0, 120, 215")]
        public Color HoverColor
        {
            get => _hoverColor;
            set { _hoverColor = value; Invalidate(); }
        }

        [Category("Appearance"), DefaultValue(typeof(Color), "0, 84, 153")]
        public Color PressedColor
        {
            get => _pressedColor;
            set { _pressedColor = value; Invalidate(); }
        }

        [Category("Appearance"), DefaultValue(1)]
        public int LineThickness
        {
            get => _lineThickness;
            set { _lineThickness = Math.Max(1, value); Invalidate(); }
        }

        [Category("Appearance"), DefaultValue(20)]
        [Description("Píxeles de degradado en cada punta. 0 = sin degradado.")]
        public int FadeLength
        {
            get => _fadeLength;
            set { _fadeLength = Math.Max(0, value); Invalidate(); }
        }

        [Category("Appearance"), DefaultValue(true)]
        [Description("Muestra los puntos de agarre en el centro.")]
        public bool ShowSplitGlyph
        {
            get => _showSplitGlyph;
            set { _showSplitGlyph = value; Invalidate(); }
        }

        /// <summary>Ancho (Left/Right) o alto (Top/Bottom) de la zona de arrastre.</summary>
        [Category("Layout"), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int Thickness
        {
            get => IsVertical ? Width : Height;
            set
            {
                if (IsVertical) Width = Math.Max(1, value);
                else Height = Math.Max(1, value);
            }
        }

        #endregion

        #region Dibujo

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width > 0 && Height > 0) Draw(e.Graphics);
            base.OnPaint(e); // los manejadores de Paint dibujan encima
        }

        private void Draw(Graphics g)
        {
            bool vertical = IsVertical;
            int length = vertical ? Height : Width;
            Color color = _pressed ? _pressedColor : _hover ? _hoverColor : _lineColor;

            // Fondo suave para indicar que se puede arrastrar
            if (_hover || _pressed)
            {
                using var back = new SolidBrush(Color.FromArgb(28, color));
                g.FillRectangle(back, ClientRectangle);
            }

            int dot = LogicalToDeviceUnits(3);
            int total = dot * (GripDots * 2 - 1);
            int start = (length - total) / 2;
            bool grip = _showSplitGlyph && length > total * 2;

            var state = g.Save();
            if (grip) // la línea no atraviesa los puntos
            {
                g.ExcludeClip(vertical
                    ? new Rectangle(0, start - dot, Width, total + dot * 2)
                    : new Rectangle(start - dot, 0, total + dot * 2, Height));
            }

            using (var brush = CreateLineBrush(color, length, vertical))
            {
                if (vertical)
                    g.FillRectangle(brush, (Width - _lineThickness) / 2, 0, _lineThickness, Height);
                else
                    g.FillRectangle(brush, 0, (Height - _lineThickness) / 2, Width, _lineThickness);
            }
            g.Restore(state);

            if (!grip) return;

            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var dots = new SolidBrush(color);
            for (int i = 0; i < GripDots; i++)
            {
                int pos = start + i * dot * 2;
                g.FillEllipse(dots,
                    vertical ? (Width - dot) / 2 : pos,
                    vertical ? pos : (Height - dot) / 2,
                    dot, dot);
            }
        }

        private Brush CreateLineBrush(Color color, int length, bool vertical)
        {
            if (_fadeLength == 0) return new SolidBrush(color);

            float fade = Math.Min((float)_fadeLength / length, 0.49f);
            Color end = Color.FromArgb(0, color);
            var brush = new LinearGradientBrush(ClientRectangle, end, end,
                vertical ? LinearGradientMode.Vertical : LinearGradientMode.Horizontal);
            brush.InterpolationColors = new ColorBlend
            {
                Colors = new[] { end, color, color, end },
                Positions = new[] { 0f, fade, 1f - fade, 1f }
            };
            return brush;
        }

        #endregion

        #region Mouse

        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _pressed = true;
                Invalidate();
                Update();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            _pressed = false;
            Invalidate();
            base.OnMouseUp(e);
        }

        #endregion
    }

#if DESIGNER_SDK
    public class JMTSplitterDesigner : ControlDesigner
    {
        private DesignerActionListCollection? _actions;

        public override DesignerActionListCollection ActionLists
        {
            get
            {
                if (_actions == null)
                {
                    _actions = new DesignerActionListCollection();
                    _actions.Add(new JMTSplitterActionList((JMTSplitterControl)Component));
                }
                return _actions;
            }
        }
    }

    public class JMTSplitterActionList : DesignerActionList
    {
        private readonly JMTSplitterControl _control;

        public JMTSplitterActionList(JMTSplitterControl control) : base(control) => _control = control;

        public DockStyle Dock { get => _control.Dock; set => Set(nameof(Dock), value); }
        public int Thickness { get => _control.Thickness; set => Set(nameof(Thickness), value); }
        public Color LineColor { get => _control.LineColor; set => Set(nameof(LineColor), value); }
        public int FadeLength { get => _control.FadeLength; set => Set(nameof(FadeLength), value); }
        public bool ShowSplitGlyph { get => _control.ShowSplitGlyph; set => Set(nameof(ShowSplitGlyph), value); }

        public override DesignerActionItemCollection GetSortedActionItems()
        {
            var list = new DesignerActionItemCollection();
            list.Add(new DesignerActionPropertyItem(nameof(Dock), "Acoplar"));
            list.Add(new DesignerActionPropertyItem(nameof(Thickness), "Grosor de arrastre"));
            list.Add(new DesignerActionPropertyItem(nameof(LineColor), "Color de línea"));
            list.Add(new DesignerActionPropertyItem(nameof(FadeLength), "Degradado en puntas"));
            list.Add(new DesignerActionPropertyItem(nameof(ShowSplitGlyph), "Mostrar agarre"));
            return list;
        }

        private void Set(string name, object value) =>
            TypeDescriptor.GetProperties(_control)[name]!.SetValue(_control, value);
    }
#endif
}