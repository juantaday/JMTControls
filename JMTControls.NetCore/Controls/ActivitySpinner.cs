using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace JMTControls.NetCore.Controls
{
    public enum SpinnerStyle { Ring, Dots, Bars, Line }

    /// <summary>
    /// Indicador de actividad nativo (GDI+). La animación se dibuja en un hilo propio
    /// directamente sobre su ventana, así que sigue fluida aunque el hilo UI esté ocupado.
    /// El hilo de dibujo nunca toca propiedades del control: lee una copia inmutable.
    /// </summary>
    [ToolboxItem(true)]
    [DefaultProperty(nameof(Running))]
    public class ActivitySpinner : Control
    {
        private sealed record RenderSettings(
            Size Size, float Dpi, SpinnerStyle Style,
            Color Back, Color Accent, Color Track, Color CaptionColor, Color DescriptionColor,
            string Caption, string Description,
            string FontName, float FontSize,
            float Thickness, float IndicatorSize, float Speed);

        [DllImport("dwmapi.dll")]
        private static extern int DwmFlush();

        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private volatile RenderSettings? _settings;
        private Thread? _thread;
        private CancellationTokenSource? _stop = new();

        private bool _running;
        private SpinnerStyle _style = SpinnerStyle.Ring;
        private Color _accent = Color.MediumSlateBlue;
        private Color _track = Color.FromArgb(40, 255, 255, 255);
        private Color _captionColor = Color.Gainsboro;
        private Color _descriptionColor = Color.DarkGray;
        private string _caption = "Please Wait";
        private string _description = "Loading...";
        private int _thickness = 5;
        private int _indicatorSize = 52;
        private float _speed = 1f;

        public ActivitySpinner()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            Size = new Size(150, 130);
            TabStop = false;
        }

        #region Propiedades

        [Category("Behavior"), DefaultValue(false)]
        public bool Running
        {
            get => _running;
            set { _running = value; UpdateAnimation(); }
        }

        [Category("Appearance"), DefaultValue(SpinnerStyle.Ring)]
        public SpinnerStyle Style { get => _style; set { _style = value; Publish(); } }

        [Category("Appearance")]
        public Color AccentColor { get => _accent; set { _accent = value; Publish(); } }

        [Category("Appearance")]
        public Color TrackColor { get => _track; set { _track = value; Publish(); } }

        [Category("Appearance")]
        public Color CaptionColor { get => _captionColor; set { _captionColor = value; Publish(); } }

        [Category("Appearance")]
        public Color DescriptionColor { get => _descriptionColor; set { _descriptionColor = value; Publish(); } }

        [Category("Appearance"), DefaultValue("Please Wait")]
        public string Caption { get => _caption; set { _caption = value ?? ""; Publish(); } }

        [Category("Appearance"), DefaultValue("Loading...")]
        public string Description { get => _description; set { _description = value ?? ""; Publish(); } }

        [Category("Appearance"), DefaultValue(5)]
        public int Thickness { get => _thickness; set { _thickness = Math.Max(1, value); Publish(); } }

        [Category("Appearance"), DefaultValue(52)]
        public int IndicatorSize { get => _indicatorSize; set { _indicatorSize = Math.Max(16, value); Publish(); } }

        /// <summary>Vueltas (o ciclos) por segundo.</summary>
        [Category("Behavior"), DefaultValue(1f)]
        public float Speed { get => _speed; set { _speed = Math.Clamp(value, 0.1f, 5f); Publish(); } }

        #endregion

        #region Ciclo de vida

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Publish();
            UpdateAnimation();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            StopThread();
            base.OnHandleDestroyed(e);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            Publish();
            UpdateAnimation();
        }

        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Publish(); }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Publish(); }
        protected override void OnBackColorChanged(EventArgs e) { base.OnBackColorChanged(e); Publish(); }
        protected override void OnParentBackColorChanged(EventArgs e) { base.OnParentBackColorChanged(e); Publish(); }
        protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); Publish(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) StopThread();
            base.Dispose(disposing);
        }

        private void UpdateAnimation()
        {
            if (_running && IsHandleCreated && Visible && !DesignMode)
                StartThread();
            else
                StopThread();
        }

        private void StartThread()
        {
            if (_thread != null) return;

            Publish();
            var hwnd = Handle;
            var stop = new CancellationTokenSource();
            _stop = stop;
            _thread = new Thread(() => RenderLoop(hwnd, stop.Token))
            {
                IsBackground = true,
                Name = nameof(ActivitySpinner),
                Priority = ThreadPriority.AboveNormal
            };
            _thread.Start();
        }

        private void StopThread()
        {
            if (_thread == null) return;

            _stop!.Cancel();
            // El hilo de dibujo nunca llama al hilo UI, por eso Join no puede bloquearse con él
            if (_thread.Join(500)) _stop.Dispose();
            _thread = null;
            _stop = null;
        }

        #endregion

        #region Dibujo

        // Se ejecuta siempre en el hilo UI
        private void Publish()
        {
            float scale = DeviceDpi / 96f;
            _settings = new RenderSettings(
                ClientSize, DeviceDpi, _style,
                ResolveBackColor(), _accent, _track, _captionColor, _descriptionColor,
                _caption, _description,
                Font.FontFamily.Name, Font.SizeInPoints,
                _thickness * scale, _indicatorSize * scale, _speed);
            Invalidate();
        }

        private Color ResolveBackColor()
        {
            for (Control? c = this; c != null; c = c.Parent)
                if (c.BackColor.A == 255) return c.BackColor;
            return SystemColors.Control;
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var s = _settings;
            if (s != null) Draw(e.Graphics, s, _clock.Elapsed.TotalSeconds * s.Speed);
        }

        private void RenderLoop(IntPtr hwnd, CancellationToken token)
        {
            Bitmap? buffer = null;
            Graphics? canvas = null;
            try
            {
                while (!token.IsCancellationRequested)
                {
                    long start = Stopwatch.GetTimestamp();
                    var s = _settings;

                    if (s != null && s.Size.Width > 0 && s.Size.Height > 0)
                    {
                        if (buffer == null || buffer.Size != s.Size)
                        {
                            canvas?.Dispose();
                            buffer?.Dispose();
                            buffer = new Bitmap(s.Size.Width, s.Size.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                            canvas = Graphics.FromImage(buffer);
                        }

                        buffer.SetResolution(s.Dpi, s.Dpi);
                        Draw(canvas!, s, _clock.Elapsed.TotalSeconds * s.Speed);

                        using var screen = Graphics.FromHwnd(hwnd);
                        screen.CompositingMode = CompositingMode.SourceCopy;
                        screen.InterpolationMode = InterpolationMode.NearestNeighbor;
                        screen.DrawImage(buffer, new Rectangle(Point.Empty, s.Size));
                    }

                    // DwmFlush sincroniza con el refresco del monitor; si no puede, se usa una pausa
                    if (DwmFlush() != 0 || Stopwatch.GetElapsedTime(start).TotalMilliseconds < 4)
                        token.WaitHandle.WaitOne(15);
                }
            }
            catch (Exception ex) when (ex is ExternalException or ArgumentException or ObjectDisposedException)
            {
                Debug.WriteLine($"[ActivitySpinner] {ex.Message}");
            }
            finally
            {
                canvas?.Dispose();
                buffer?.Dispose();
            }
        }

        private static void Draw(Graphics g, RenderSettings s, double t)
        {
            g.Clear(s.Back);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            using var captionFont = new Font(s.FontName, s.FontSize + 1.5f, FontStyle.Bold);
            using var textFont = new Font(s.FontName, s.FontSize);
            float captionHeight = s.Caption.Length > 0 ? captionFont.GetHeight(g) + 2 : 0;
            float textHeight = s.Description.Length > 0 ? textFont.GetHeight(g) + 2 : 0;

            float available = s.Size.Height - captionHeight - textHeight - 8;
            float d = Math.Max(8, Math.Min(s.IndicatorSize, Math.Min(available, s.Size.Width - 4)));
            var area = new RectangleF((s.Size.Width - d) / 2f, 2, d, d);

            switch (s.Style)
            {
                case SpinnerStyle.Ring: DrawRing(g, s, area, t); break;
                case SpinnerStyle.Dots: DrawDots(g, s, area, t); break;
                case SpinnerStyle.Bars: DrawBars(g, s, area, t); break;
                case SpinnerStyle.Line: DrawLine(g, s, area, t); break;
            }

            using var format = new StringFormat
            {
                Alignment = StringAlignment.Center,
                Trimming = StringTrimming.EllipsisCharacter,
                FormatFlags = StringFormatFlags.NoWrap
            };
            using var captionBrush = new SolidBrush(s.CaptionColor);
            using var textBrush = new SolidBrush(s.DescriptionColor);
            float y = area.Bottom + 6;
            g.DrawString(s.Caption, captionFont, captionBrush, new RectangleF(0, y, s.Size.Width, captionHeight), format);
            g.DrawString(s.Description, textFont, textBrush, new RectangleF(0, y + captionHeight, s.Size.Width, textHeight), format);
        }

        private static void DrawRing(Graphics g, RenderSettings s, RectangleF area, double t)
        {
            area.Inflate(-s.Thickness / 2, -s.Thickness / 2);

            using var track = new Pen(s.Track, s.Thickness);
            g.DrawEllipse(track, area);

            using var pen = new Pen(s.Accent, s.Thickness) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            float start = (float)(t * 360 % 360);
            float sweep = (float)(40 + 220 * (0.5 - 0.5 * Math.Cos(t * Math.PI * 1.4)));
            g.DrawArc(pen, area, start, sweep);
        }

        private static void DrawDots(Graphics g, RenderSettings s, RectangleF area, double t)
        {
            const int count = 10;
            float dot = s.Thickness * 1.7f;
            float radius = (area.Width - dot) / 2;
            float cx = area.X + area.Width / 2, cy = area.Y + area.Height / 2;

            for (int i = 0; i < count; i++)
            {
                double angle = 2 * Math.PI * i / count;
                double age = (t - (double)i / count) % 1.0;
                if (age < 0) age += 1;
                int alpha = (int)(35 + 220 * (1 - age));

                using var brush = new SolidBrush(Color.FromArgb(alpha, s.Accent));
                g.FillEllipse(brush,
                    cx + (float)Math.Cos(angle) * radius - dot / 2,
                    cy + (float)Math.Sin(angle) * radius - dot / 2,
                    dot, dot);
            }
        }

        private static void DrawBars(Graphics g, RenderSettings s, RectangleF area, double t)
        {
            const int count = 5;
            float width = area.Width / (count * 2 - 1);
            using var brush = new SolidBrush(s.Accent);

            for (int i = 0; i < count; i++)
            {
                double wave = 0.5 + 0.5 * Math.Sin(2 * Math.PI * (t - i * 0.12));
                float height = (float)(area.Height * (0.25 + 0.75 * wave));
                g.FillRectangle(brush, area.X + i * width * 2, area.Y + (area.Height - height) / 2, width, height);
            }
        }

        private static void DrawLine(Graphics g, RenderSettings s, RectangleF area, double t)
        {
            const int count = 5;
            float dot = s.Thickness * 1.5f;
            float width = s.Size.Width - dot;
            float y = area.Y + (area.Height - dot) / 2;
            using var brush = new SolidBrush(s.Accent);

            for (int i = 0; i < count; i++)
            {
                double p = (t * 0.6 - i * 0.07) % 1.0;
                if (p < 0) p += 1;
                // Rápido en los extremos y lento al centro
                double eased = 0.5 + 4 * Math.Pow(p - 0.5, 3);
                g.FillEllipse(brush, (float)(eased * width), y, dot, dot);
            }
        }

        #endregion
    }
}