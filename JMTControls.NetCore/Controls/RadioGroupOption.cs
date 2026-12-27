#nullable enable
using System;
using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace JMTControls.NetCore.Controls;

public enum RadioSelectionMode { Single, Multiple }
public enum RadioItemsLayout { Column, Flow }

public class RadioValueChangingEventArgs : CancelEventArgs
{
    public RadioValueChangingEventArgs(object? oldValue, object? newValue) { OldValue = oldValue; NewValue = newValue; }
    public object? OldValue { get; }
    public object? NewValue { get; }
}

[ToolboxItem(false), DesignTimeVisible(false)]
public class RadioGroupOption
{
    internal JMTRadioGroup? Owner;
    internal bool IsChecked;
    private string _description = "Opción";
    private bool _enabled = true;

    public RadioGroupOption() { }
    public RadioGroupOption(object? value, string description) { Value = value; _description = description; }

    [DefaultValue(null), TypeConverter(typeof(StringConverter))]
    public object? Value { get; set; }

    public string Description
    {
        get => _description;
        set { _description = value ?? ""; Owner?.Relayout(); }
    }

    [DefaultValue(true)]
    public bool Enabled
    {
        get => _enabled;
        set { _enabled = value; Owner?.Invalidate(); }
    }

    [DefaultValue(false)]
    public bool Checked
    {
        get => IsChecked;
        set { if (Owner == null) IsChecked = value; else Owner.SetChecked(this, value); }
    }

    [Browsable(false), DefaultValue(null)]
    public object? Tag { get; set; }

    public override string ToString() => Description;
}

public class RadioGroupOptionCollection : Collection<RadioGroupOption>
{
    private readonly JMTRadioGroup _owner;
    internal RadioGroupOptionCollection(JMTRadioGroup owner) => _owner = owner;

    public RadioGroupOption Add(object? value, string description)
    {
        var item = new RadioGroupOption(value, description);
        Add(item);
        return item;
    }

    protected override void InsertItem(int index, RadioGroupOption item)
    {
        base.InsertItem(index, item);
        _owner.Attach(item);
    }

    protected override void SetItem(int index, RadioGroupOption item)
    {
        this[index].Owner = null;
        base.SetItem(index, item);
        _owner.Attach(item);
    }

    protected override void RemoveItem(int index)
    {
        this[index].Owner = null;
        base.RemoveItem(index);
        _owner.Relayout();
    }

    protected override void ClearItems()
    {
        foreach (var item in this) item.Owner = null;
        base.ClearItems();
        _owner.Relayout();
    }
}

[ToolboxItem(true)]
[DefaultEvent(nameof(SelectedIndexChanged))]
[DefaultProperty(nameof(Items))]
#if DESIGNER_SDK
[Designer(typeof(JMTRadioGroupDesigner))]
#endif
public class JMTRadioGroup : Control, ISupportInitialize
{
    private RadioSelectionMode _mode = RadioSelectionMode.Single;
    private RadioItemsLayout _layout = RadioItemsLayout.Column;
    private int _columns = 1, _hover = -1, _pressed = -1, _focus;
    private bool _initializing = true;
    private bool _showBorder = false;
    private Color _accent = Color.FromArgb(0, 120, 215);

    public JMTRadioGroup()
    {
        Items = new RadioGroupOptionCollection(this);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
        TabStop = true;
    }

    protected override Size DefaultSize => new(160, 96);

    #region Propiedades

    [Category("Datos"), DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
    public RadioGroupOptionCollection Items { get; }

    [Category("Comportamiento"), DefaultValue(RadioSelectionMode.Single)]
    public RadioSelectionMode SelectionMode
    {
        get => _mode;
        set
        {
            if (_mode == value) return;
            _mode = value;
            if (!_initializing) EnforceSingle();
            Invalidate();
        }
    }

    [Category("Diseño"), DefaultValue(RadioItemsLayout.Column)]
    public RadioItemsLayout ItemsLayout
    {
        get => _layout;
        set { _layout = value; Relayout(); }
    }

    /// <summary>Columnas en modo Column. 0 = todas las opciones en una fila.</summary>
    [Category("Diseño"), DefaultValue(1)]
    public int Columns
    {
        get => _columns;
        set { _columns = Math.Max(0, value); Relayout(); }
    }

    [Category("Comportamiento"), DefaultValue(false)]
    public bool ReadOnly { get; set; }

    [Category("Comportamiento"), DefaultValue(true)]
    public bool AllowMouseWheel { get; set; } = true;

    [Category("Comportamiento"), DefaultValue(false)]
    public bool EnterMoveNextControl { get; set; }

    [Category("Apariencia"), DefaultValue(false)]
    public bool ShowBorder
    {
        get => _showBorder;
        set { 
            if ( _showBorder == value) return;  
            _showBorder = value; Invalidate(); }
    }

    [Category("Apariencia"), DefaultValue(typeof(Color), "0, 120, 215")]
    public Color AccentColor
    {
        get => _accent;
        set { _accent = value; Invalidate(); }
    }

    [Browsable(true), DefaultValue(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public override bool AutoSize
    {
        get => base.AutoSize;
        set { base.AutoSize = value; Relayout(); }
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SelectedIndex
    {
        get => SelectedIndices.DefaultIfEmpty(-1).First();
        set
        {
            if (value < -1 || value >= Items.Count) throw new ArgumentOutOfRangeException(nameof(value));
            Apply(i => i == value);
        }
    }

    [Browsable(false)]
    public int[] SelectedIndices => Enumerable.Range(0, Items.Count).Where(i => Items[i].IsChecked).ToArray();

    [Browsable(false)]
    public object?[] SelectedValues => Items.Where(o => o.IsChecked).Select(o => o.Value).ToArray();

    /// <summary>Single: el Value marcado o null. Multiple: object[] con los Value marcados.</summary>
    [Bindable(true), Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public object? EditValue
    {
        get => _mode == RadioSelectionMode.Multiple ? SelectedValues : SelectedValues.FirstOrDefault();
        set
        {
            if (_mode == RadioSelectionMode.Multiple && value is IEnumerable list && value is not string)
            {
                var values = list.Cast<object?>().ToArray();
                Apply(i => values.Any(v => Matches(Items[i].Value, v)));
            }
            else
            {
                int index = -1;
                for (int i = 0; i < Items.Count && index < 0; i++)
                    if (Matches(Items[i].Value, value)) index = i;
                Apply(i => i == index);
            }
        }
    }

    #endregion

    public event EventHandler<RadioValueChangingEventArgs>? EditValueChanging;
    public event EventHandler? EditValueChanged;
    public event EventHandler? SelectedIndexChanged;

    #region Selección

    public void SelectAll() { if (_mode == RadioSelectionMode.Multiple) Apply(_ => true); }
    public void ClearSelection() => Apply(_ => false);

    // Compara también como texto: el diseñador guarda string y la base de datos puede traer int
    private static bool Matches(object? a, object? b) =>
        Equals(a, b) || (a != null && b != null && a.ToString() == b.ToString());

    private void Apply(Func<int, bool> state)
    {
        var next = Enumerable.Range(0, Items.Count).Select(state).ToArray();
        if (next.SequenceEqual(Items.Select(o => o.IsChecked))) return;

        var values = Items.Where((_, i) => next[i]).Select(o => o.Value).ToArray();
        object? newValue = _mode == RadioSelectionMode.Multiple ? values : values.FirstOrDefault();
        var args = new RadioValueChangingEventArgs(EditValue, newValue);
        EditValueChanging?.Invoke(this, args);
        if (args.Cancel) return;

        for (int i = 0; i < next.Length; i++) Items[i].IsChecked = next[i];
        Invalidate();
        SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        EditValueChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void SetChecked(RadioGroupOption item, bool value)
    {
        if (_initializing) { item.IsChecked = value; return; }
        int index = Items.IndexOf(item);
        if (_mode == RadioSelectionMode.Single && value) Apply(i => i == index);
        else Apply(i => i == index ? value : Items[i].IsChecked);
    }

    internal void Attach(RadioGroupOption item)
    {
        item.Owner = this;
        if (!_initializing && _mode == RadioSelectionMode.Single && item.IsChecked &&
            Items.Any(o => o != item && o.IsChecked))
            item.IsChecked = false;
        Relayout();
    }

    private void EnforceSingle()
    {
        if (_mode == RadioSelectionMode.Single) { int first = SelectedIndex; Apply(i => i == first); }
    }

    // El diseñador asigna Items antes que SelectionMode: se valida al terminar
    public void BeginInit() => _initializing = true;
    public void EndInit() { _initializing = false; EnforceSingle(); Relayout(); }

    // Acción del usuario (mouse o teclado)
    private void Activate(int index)
    {
        if (ReadOnly || index < 0 || index >= Items.Count || !Items[index].Enabled) return;
        _focus = index;
        if (_mode == RadioSelectionMode.Multiple) Apply(i => i == index ? !Items[i].IsChecked : Items[i].IsChecked);
        else Apply(i => i == index);
        Invalidate();
    }

    #endregion

    #region Distribución

    private int Glyph => LogicalToDeviceUnits(16);
    private int Pad => LogicalToDeviceUnits(6);

    private Size Measure(RadioGroupOption item)
    {
        var text = TextRenderer.MeasureText(item.Description, Font);
        return new Size(Glyph + Pad * 3 + text.Width, Math.Max(Glyph, text.Height) + Pad);
    }

    private Rectangle[] CalcRects(int width, int height, bool preferred)
    {
        var rects = new Rectangle[Items.Count];
        if (Items.Count == 0) return rects;

        if (_layout == RadioItemsLayout.Flow)
        {
            int x = Pad, y = Pad;
            for (int i = 0; i < rects.Length; i++)
            {
                var size = Measure(Items[i]);
                if (x > Pad && x + size.Width > width - Pad) { x = Pad; y += size.Height; }
                rects[i] = new Rectangle(new Point(x, y), size);
                x += size.Width;
            }
            return rects;
        }

        int cols = _columns == 0 ? Items.Count : Math.Min(_columns, Items.Count);
        int rows = (Items.Count + cols - 1) / cols;
        int w = preferred ? Items.Max(o => Measure(o).Width) : (width - Pad * 2) / cols;
        int h = preferred ? Items.Max(o => Measure(o).Height) : (height - Pad * 2) / rows;
        for (int i = 0; i < rects.Length; i++)
            rects[i] = new Rectangle(Pad + i % cols * w, Pad + i / cols * h, w, h);
        return rects;
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        if (Items.Count == 0) return Size;
        var rects = CalcRects(Width, Height, true);
        int bottom = rects.Max(r => r.Bottom) + Pad;
        return _layout == RadioItemsLayout.Flow
            ? new Size(Width, bottom)
            : new Size(rects.Max(r => r.Right) + Pad, bottom);
    }

    internal void Relayout()
    {
        _focus = Math.Clamp(_focus, 0, Math.Max(0, Items.Count - 1));
        _hover = _pressed = -1;
        if (AutoSize && !_initializing) Size = GetPreferredSize(Size);
        Invalidate();
    }

    private int HitTest(Point p) => Array.FindIndex(CalcRects(Width, Height, false), r => r.Contains(p));

    #endregion

    #region Dibujo

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rects = CalcRects(Width, Height, false);

        for (int i = 0; i < rects.Length; i++)
        {
            var item = Items[i];
            var r = rects[i];
            bool enabled = Enabled && item.Enabled;
            var box = new Rectangle(r.X + Pad, r.Y + (r.Height - Glyph) / 2, Glyph, Glyph);
            var color = !enabled ? SystemColors.GrayText
                      : item.IsChecked || i == _hover ? _accent : SystemColors.ControlDark;

            using var pen = new Pen(color, 1.6f);
            using var fill = new SolidBrush(color);
            using var back = new SolidBrush(SystemColors.Window);

            if (_mode == RadioSelectionMode.Single)
            {
                g.FillEllipse(back, box);
                g.DrawEllipse(pen, box);
                if (item.IsChecked) g.FillEllipse(fill, Rectangle.Inflate(box, -Glyph / 4, -Glyph / 4));
            }
            else
            {
                g.FillRectangle(item.IsChecked ? fill : back, box);
                g.DrawRectangle(pen, box);
                if (item.IsChecked)
                {
                    using var check = new Pen(Color.White, 2f);
                    g.DrawLines(check, new[]
                    {
                        new PointF(box.X + Glyph * .22f, box.Y + Glyph * .52f),
                        new PointF(box.X + Glyph * .42f, box.Y + Glyph * .72f),
                        new PointF(box.X + Glyph * .80f, box.Y + Glyph * .28f)
                    });
                }
            }

            var text = new Rectangle(box.Right + Pad, r.Y, r.Right - box.Right - Pad, r.Height);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
            if (!ShowKeyboardCues) flags |= TextFormatFlags.HidePrefix;
            TextRenderer.DrawText(g, item.Description, Font, text,
                enabled ? ForeColor : SystemColors.GrayText, flags);

            if (Focused && ShowFocusCues && i == _focus) ControlPaint.DrawFocusRectangle(g, r);
        }

        if (_showBorder)
            ControlPaint.DrawBorder(g, ClientRectangle, SystemColors.ControlDark, ButtonBorderStyle.Solid);
    }

    #endregion

    #region Mouse y teclado

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        _pressed = HitTest(e.Location);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left && _pressed >= 0 && HitTest(e.Location) == _pressed) Activate(_pressed);
        _pressed = -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int index = HitTest(e.Location);
        if (index != _hover) { _hover = index; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = -1; Invalidate(); }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (AllowMouseWheel && Focused && _mode == RadioSelectionMode.Single) MoveSelection(e.Delta > 0 ? -1 : 1);
    }

    private void MoveSelection(int step)
    {
        if (ReadOnly || Items.Count == 0) return;
        int index = SelectedIndex >= 0 && _mode == RadioSelectionMode.Single ? SelectedIndex : _focus;
        for (int n = 0; n < Items.Count; n++)
        {
            index = (index + step + Items.Count) % Items.Count;
            if (!Items[index].Enabled) continue;
            _focus = index;
            if (_mode == RadioSelectionMode.Single) Activate(index);
            Invalidate();
            return;
        }
    }

    private void JumpTo(int index)
    {
        if (ReadOnly || index < 0 || index >= Items.Count || !Items[index].Enabled) return;
        _focus = index;
        if (_mode == RadioSelectionMode.Single) Activate(index);
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End
        || (keyData == Keys.Enter && EnterMoveNextControl) || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        switch (e.KeyCode)
        {
            case Keys.Left or Keys.Up: MoveSelection(-1); break;
            case Keys.Right or Keys.Down: MoveSelection(1); break;
            case Keys.Home: JumpTo(0); break;
            case Keys.End: JumpTo(Items.Count - 1); break;
            case Keys.Space: Activate(_focus); break;
            case Keys.Enter when EnterMoveNextControl: FindForm()?.SelectNextControl(this, true, true, true, true); break;
            default: return;
        }
        e.Handled = true;
        Invalidate();
    }

    protected override bool ProcessMnemonic(char charCode)
    {
        if (!CanSelect || ReadOnly) return false;
        for (int i = 0; i < Items.Count; i++)
        {
            if (!Items[i].Enabled || !IsMnemonic(charCode, Items[i].Description)) continue;
            Focus();
            Activate(i);
            return true;
        }
        return false;
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Relayout(); }

    #endregion
}