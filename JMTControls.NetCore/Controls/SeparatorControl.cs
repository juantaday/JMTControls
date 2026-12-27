using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace JMTControls.NetCore.Controls
{
    public class SeparatorControl : Control
    {
        private Orientation _orientation = Orientation.Vertical;
        private Color _lineColor = Color.Gray;
        private int _lineWidth = 2;
        private DashStyle _lineStyle = DashStyle.Solid;
        private int _fadeLength = 10;
        private int _endOpacity = 0;

        public SeparatorControl()
        {
            // SupportsTransparentBackColor debe activarse ANTES de asignar Transparent
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.Selectable, false);

            BackColor = Color.Transparent; // toma el fondo del contenedor
            TabStop = false;
            Size = new Size(2, 200);
        }

        [DefaultValue(typeof(Color), "Transparent")]
        public override Color BackColor
        {
            get => base.BackColor;
            set => base.BackColor = value;
        }

        [Category("Appearance")]
        [Description("Define la orientación del separador.")]
        [DefaultValue(Orientation.Vertical)]
        public Orientation LineOrientation
        {
            get => _orientation;
            set
            {
                if (_orientation == value) return;
                _orientation = value;
                Size = new Size(Height, Width); // intercambia largo y grosor
                AdjustSize();
                Invalidate();
            }
        }

        [Category("Appearance")]
        [Description("Color de la línea del separador.")]
        [DefaultValue(typeof(Color), "Gray")]
        public Color LineColor
        {
            get => _lineColor;
            set { _lineColor = value; Invalidate(); }
        }

        [Category("Appearance")]
        [Description("Grosor de la línea del separador.")]
        [DefaultValue(2)]
        public int LineThickness
        {
            get => _lineWidth;
            set
            {
                if (value <= 0 || _lineWidth == value) return;
                _lineWidth = value;
                AdjustSize();
                Invalidate();
            }
        }

        [Category("Appearance")]
        [Description("Estilo de la línea del separador.")]
        [DefaultValue(DashStyle.Solid)]
        public DashStyle LineStyle
        {
            get => _lineStyle;
            set { _lineStyle = value; Invalidate(); }
        }

        [Category("Appearance")]
        [Description("Píxeles de degradado en cada punta. 0 = sin degradado.")]
        [DefaultValue(10)]
        public int FadeLength
        {
            get => _fadeLength;
            set { _fadeLength = Math.Max(0, value); Invalidate(); }
        }

        [Category("Appearance")]
        [Description("Opacidad en el extremo de cada punta (0 = invisible, 255 = sólida).")]
        [DefaultValue(0)]
        public int EndOpacity
        {
            get => _endOpacity;
            set { _endOpacity = Math.Clamp(value, 0, 255); Invalidate(); }
        }

        private void AdjustSize()
        {
            if (_orientation == Orientation.Vertical)
                Width = _lineWidth;
            else
                Height = _lineWidth;
        }

        private Brush CreateLineBrush()
        {
            if (_fadeLength == 0) return new SolidBrush(_lineColor);

            bool vertical = _orientation == Orientation.Vertical;
            int length = vertical ? Height : Width;

            // Si la línea es muy corta, cada punta ocupa como máximo la mitad
            float fade = Math.Min((float)_fadeLength / length, 0.49f);
            Color end = Color.FromArgb(Math.Min(_endOpacity, _lineColor.A), _lineColor);

            var brush = new LinearGradientBrush(ClientRectangle, end, end,
                vertical ? LinearGradientMode.Vertical : LinearGradientMode.Horizontal);

            brush.InterpolationColors = new ColorBlend
            {
                Colors = new[] { end, _lineColor, _lineColor, end },
                Positions = new[] { 0f, fade, 1f - fade, 1f }
            };

            return brush;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Width <= 0 || Height <= 0) return;

            using Brush brush = CreateLineBrush();
            bool vertical = _orientation == Orientation.Vertical;

            if (_lineStyle == DashStyle.Solid)
            {
                // Un rectángulo da una línea nítida, sin medios píxeles
                if (vertical)
                    e.Graphics.FillRectangle(brush, (Width - _lineWidth) / 2, 0, _lineWidth, Height);
                else
                    e.Graphics.FillRectangle(brush, 0, (Height - _lineWidth) / 2, Width, _lineWidth);
                return;
            }

            using var pen = new Pen(brush, _lineWidth) { DashStyle = _lineStyle };
            if (vertical)
                e.Graphics.DrawLine(pen, Width / 2, 0, Width / 2, Height);
            else
                e.Graphics.DrawLine(pen, 0, Height / 2, Width, Height / 2);
        }
    }
}