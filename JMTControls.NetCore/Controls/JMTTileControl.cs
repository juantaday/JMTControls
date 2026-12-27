using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.ComponentModel.Design;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
#if DESIGNER_SDK
using Microsoft.DotNet.DesignTools.Designers;
using Microsoft.DotNet.DesignTools.Designers.Actions;
#endif

namespace JMTControls.NetCore.Controls;

public enum JMTTileSize { Small, Medium, Wide, Large }
public enum JMTTileCheckMode { None, Single, Multiple }

public class JMTTileEventArgs : EventArgs
{
    public JMTTileEventArgs(JMTTileItem item) => Item = item;
    public JMTTileItem Item { get; }
}

public abstract class JMTTileElement
{
    internal Action? Notify;
    private string _text = "";
    [DefaultValue("")]
    public string Text { get => _text; set { _text = value ?? ""; Notify?.Invoke(); } }
    public override string ToString() => Text;
}

public class JMTTileCollection<T> : Collection<T> where T : JMTTileElement
{
    private readonly Action _changed;
    public JMTTileCollection(Action changed) => _changed = changed;
    protected override void InsertItem(int i, T item) { item.Notify = _changed; base.InsertItem(i, item); _changed(); }
    protected override void SetItem(int i, T item) { item.Notify = _changed; base.SetItem(i, item); _changed(); }
    protected override void RemoveItem(int i) { base.RemoveItem(i); _changed(); }
    protected override void ClearItems() { base.ClearItems(); _changed(); }
}

public enum JMTTileTextAlignment { Manual, TopLeft, TopRight, MiddleLeft, MiddleCenter, MiddleRight, BottomLeft, BottomRight }

// Color.Empty / Font null = no se aplica (no hacen falta los Options.UseXxx)
[TypeConverter(typeof(ExpandableObjectConverter))]
public class JMTTileAppearance
{
    [DefaultValue(typeof(Color), "")] public Color BackColor { get; set; }
    [DefaultValue(typeof(Color), "")] public Color ForeColor { get; set; }
    [DefaultValue(typeof(Color), "")] public Color BorderColor { get; set; }
    [DefaultValue(null)] public Font? Font { get; set; }
}

[TypeConverter(typeof(ExpandableObjectConverter))]
public class JMTTileAppearances
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)] public JMTTileAppearance Normal { get; } = new();
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)] public JMTTileAppearance Hovered { get; } = new();
}

[ToolboxItem(false), DesignTimeVisible(false)]
public class JMTTileItemElement : JMTTileElement
{
    [DefaultValue(JMTTileTextAlignment.TopLeft)] public JMTTileTextAlignment TextAlignment { get; set; } = JMTTileTextAlignment.TopLeft;
    public Point TextLocation { get; set; }
    [DefaultValue(0)] public int Width { get; set; }
    [DefaultValue(0)] public int Height { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)] public JMTTileAppearances Appearance { get; } = new();
}

[ToolboxItem(false), DesignTimeVisible(false)]
public class JMTTileItem : JMTTileElement
{
    internal Rectangle Bounds;
    internal Action<JMTTileItem>? CheckNotify;
    private string _description = "";
    private JMTTileSize _size = JMTTileSize.Medium;
    private Color _back = Color.FromArgb(0, 120, 215), _fore = Color.White;
    private Image? _image;
    private bool _checked, _visible = true;

    [DefaultValue("")] public string Description { get => _description; set { _description = value ?? ""; Notify?.Invoke(); } }
    [DefaultValue(JMTTileSize.Medium)] public JMTTileSize ItemSize { get => _size; set { _size = value; Notify?.Invoke(); } }
    [DefaultValue(typeof(Color), "0, 120, 215")] public Color BackColor { get => _back; set { _back = value; Notify?.Invoke(); } }
    [DefaultValue(typeof(Color), "White")] public Color ForeColor { get => _fore; set { _fore = value; Notify?.Invoke(); } }
    [DefaultValue(null)] public Image? Image { get => _image; set { _image = value; Notify?.Invoke(); } }
    [DefaultValue(true)] public bool Visible { get => _visible; set { _visible = value; Notify?.Invoke(); } }
    [DefaultValue(true)] public bool Enabled { get; set; } = true;
    [Browsable(false), DefaultValue(null)] public object? Tag { get; set; }

    public JMTTileItem() => Elements = new(() => Notify?.Invoke());

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)] public JMTTileCollection<JMTTileItemElement> Elements { get; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)] public JMTTileAppearances AppearanceItem { get; } = new();
    public Padding Padding { get; set; } = new(8);
    private bool ShouldSerializePadding() => Padding != new Padding(8);

    [DefaultValue(false)]
    public bool Checked
    {
        get => _checked;
        set { if (_checked == value) return; _checked = value; CheckNotify?.Invoke(this); }
    }
}

[ToolboxItem(false), DesignTimeVisible(false)]
public class JMTTileGroup : JMTTileElement
{
    internal Point Header;
    public JMTTileGroup() => Items = new(() => Notify?.Invoke());

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
    public JMTTileCollection<JMTTileItem> Items { get; }
}

[ToolboxItem(true)]
[DefaultEvent(nameof(ItemClick))]
#if DESIGNER_SDK
[Designer(typeof(JMTTileDesigner))]
#endif
public class JMTTileControl : ScrollableControl
{
    private int _itemSize = 120, _indent = 8, _groupIndent = 40, _rows = 3, _columns;
    private Orientation _orientation = Orientation.Horizontal;
    private bool _showText, _showGroupText, _arranging, _dragging;
    private JMTTileItem? _hover, _pressed, _selected;
    private Point _down;

    public JMTTileControl()
    {
        Groups = new(Changed);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.Selectable |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AutoScroll = true;
        TabStop = true;
    }

    protected override Size DefaultSize => new(480, 300);
    protected override Padding DefaultPadding => new(18);

    [Category("Tiles"), DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
    public JMTTileCollection<JMTTileGroup> Groups { get; }

    [Category("Tiles"), DefaultValue(120)] public int ItemSize { get => _itemSize; set { _itemSize = Math.Max(40, value); Changed(); } }
    [Category("Tiles"), DefaultValue(8)] public int IndentBetweenItems { get => _indent; set { _indent = Math.Max(0, value); Changed(); } }
    [Category("Tiles"), DefaultValue(40)] public int IndentBetweenGroups { get => _groupIndent; set { _groupIndent = Math.Max(0, value); Changed(); } }
    [Category("Tiles"), DefaultValue(3)] public int RowCount { get => _rows; set { _rows = Math.Max(1, value); Changed(); } }
    /// <summary>Solo en vertical. 0 = según el ancho disponible.</summary>
    [Category("Tiles"), DefaultValue(0)] public int ColumnCount { get => _columns; set { _columns = Math.Max(0, value); Changed(); } }
    [Category("Tiles"), DefaultValue(Orientation.Horizontal)] public Orientation Orientation { get => _orientation; set { _orientation = value; Changed(); } }
    [Category("Appearance"), DefaultValue(false)] public bool ShowText { get => _showText; set { _showText = value; Changed(); } }
    [Category("Appearance"), DefaultValue(false)] public bool ShowGroupText { get => _showGroupText; set { _showGroupText = value; Changed(); } }
    [Category("Appearance"), DefaultValue(typeof(Color), "Orange")] public Color SelectionColor { get; set; } = Color.Orange;
    [Category("Behavior"), DefaultValue(true)] public bool AllowDrag { get; set; } = true;
    [Category("Behavior"), DefaultValue(true)] public bool AllowDragTilesBetweenGroups { get; set; } = true;
    [Category("Appearance"), DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
    public JMTTileAppearances AppearanceItem { get; } = new();
    [Category("Behavior"), DefaultValue(true)] public bool AllowItemHover { get; set; } = true;
    [Category("Behavior"), DefaultValue(false)] public bool AllowSelectedItem { get; set; }
    [Category("Behavior"), DefaultValue(JMTTileCheckMode.None)] public JMTTileCheckMode ItemCheckMode { get; set; }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public JMTTileItem? SelectedItem
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            Invalidate();
            if (value != null) SelectedItemChanged?.Invoke(this, new(value));
        }
    }

    public event EventHandler<JMTTileEventArgs>? ItemClick, ItemDoubleClick, RightItemClick, ItemPress,
        ItemCheckedChanged, SelectedItemChanged, ItemDropped;

    private IEnumerable<JMTTileItem> AllItems => Groups.SelectMany(g => g.Items);
    private IEnumerable<JMTTileItem> VisibleItems => AllItems.Where(i => i.Visible);
    public List<JMTTileItem> GetCheckedItems() => AllItems.Where(i => i.Checked).ToList();

    private void Changed() { Arrange(); Invalidate(); }

    private void Arrange()
    {
        if (Groups == null || _arranging) return;
        _arranging = true;

        int gap = LogicalToDeviceUnits(_indent), size = LogicalToDeviceUnits(_itemSize);
        int cell = (size - gap) / 2, step = cell + gap;
        bool horizontal = _orientation == Orientation.Horizontal;
        int columns = _columns > 0 ? _columns : Math.Max(1, (Width - Padding.Horizontal - SystemInformation.VerticalScrollBarWidth + gap) / (size + gap));
        int limit = 2 * (horizontal ? _rows : columns);
        int x = Padding.Left, y = Padding.Top + (_showText ? LogicalToDeviceUnits(44) : 0);
        int right = 0, bottom = 0;

        foreach (var group in Groups)
        {
            group.Header = new Point(x, y);
            int top = y + (_showGroupText ? LogicalToDeviceUnits(30) : 0);
            int groupRight = x, groupBottom = top;
            var used = new HashSet<(int, int)>();
            int groupLimit = group.Items.Where(i => i.Visible)
                .Select(i => horizontal ? (i.ItemSize == JMTTileSize.Large ? 4 : i.ItemSize == JMTTileSize.Small ? 1 : 2)
                                        : (i.ItemSize is JMTTileSize.Wide or JMTTileSize.Large ? 4 : 2))
                .Append(limit).Max();

            foreach (var item in group.Items)
            {
                item.CheckNotify = OnItemChecked;
                if (!item.Visible) continue;

                var (w, h) = item.ItemSize switch
                {
                    JMTTileSize.Small => (1, 1),
                    JMTTileSize.Wide => (4, 2),
                    JMTTileSize.Large => (4, 4),
                    _ => (2, 2)
                };
                int across = horizontal ? h : w, along = horizontal ? w : h;

                // Primer hueco libre de la cuadrícula
                (int A, int B) Find()
                {
                    for (int b = 0; ; b++)
                        for (int a = 0; a + across <= groupLimit; a++)
                            if (Enumerable.Range(0, across).All(i => Enumerable.Range(0, along).All(j => !used.Contains((a + i, b + j)))))
                                return (a, b);
                }

                var spot = Find();
                for (int i = 0; i < across; i++)
                    for (int j = 0; j < along; j++) used.Add((spot.A + i, spot.B + j));

                int cw = horizontal ? along : across, ch = horizontal ? across : along;
                item.Bounds = new Rectangle(
                    x + (horizontal ? spot.B : spot.A) * step,
                    top + (horizontal ? spot.A : spot.B) * step,
                    cw * step - gap, ch * step - gap);

                groupRight = Math.Max(groupRight, item.Bounds.Right);
                groupBottom = Math.Max(groupBottom, item.Bounds.Bottom);
            }

            right = Math.Max(right, groupRight);
            bottom = Math.Max(bottom, groupBottom);
            if (horizontal) x = groupRight + LogicalToDeviceUnits(_groupIndent);
            else y = groupBottom + LogicalToDeviceUnits(_groupIndent);
        }

        AutoScrollMinSize = new Size(horizontal ? right + Padding.Right : 0, bottom + Padding.Bottom);
        _arranging = false;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        var scroll = AutoScrollPosition;
        using var title = new Font(Font.FontFamily, Font.Size * 1.8f);
        using var header = new Font(Font.FontFamily, Font.Size * 1.25f);

        if (_showText)
            TextRenderer.DrawText(g, Text, title, new Point(Padding.Left + scroll.X, Padding.Top + scroll.Y), ForeColor);

        foreach (var group in Groups)
        {
            if (_showGroupText)
                TextRenderer.DrawText(g, group.Text, header, new Point(group.Header.X + scroll.X, group.Header.Y + scroll.Y), ForeColor);

            foreach (var item in group.Items.Where(i => i.Visible))
                DrawItem(g, item, new Rectangle(item.Bounds.X + scroll.X, item.Bounds.Y + scroll.Y, item.Bounds.Width, item.Bounds.Height));
        }
    }

    private void DrawItem(Graphics g, JMTTileItem item, Rectangle r)
    {
        bool enabled = Enabled && item.Enabled;
        if (item == _pressed) r.Inflate(-2, -2);

        bool hovered = AllowItemHover && enabled && item == _hover;
        var own = item.AppearanceItem;
        var over = Pick(own.Hovered.BackColor, AppearanceItem.Hovered.BackColor);
        var fill = Pick(hovered ? over : default, own.Normal.BackColor, AppearanceItem.Normal.BackColor, item.BackColor);

        using (var back = new SolidBrush(enabled ? fill : Color.Silver)) g.FillRectangle(back, r);
        if (hovered && over.IsEmpty)
        {
            using var light = new SolidBrush(Color.FromArgb(35, Color.White));
            g.FillRectangle(light, r);
        }

        if (item.Elements.Count > 0) DrawElements(g, item, r);
        else DrawDefault(g, item, r);

        var border = Pick(hovered ? own.Hovered.BorderColor : default, hovered ? AppearanceItem.Hovered.BorderColor : default,
            own.Normal.BorderColor, AppearanceItem.Normal.BorderColor);
        if (!border.IsEmpty)
        {
            using var line = new Pen(border);
            g.DrawRectangle(line, r.X, r.Y, r.Width - 1, r.Height - 1);
        }

        if (item.Checked)
        {
            var mark = new Rectangle(r.Right - 22, r.Y + 4, 18, 18);
            g.FillEllipse(Brushes.White, mark);
            TextRenderer.DrawText(g, "✓", Font, mark, Color.Black,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        if (item == _selected)
        {
            using var pen = new Pen(SelectionColor, 3);
            g.DrawRectangle(pen, Rectangle.Inflate(r, 2, 2));
        }
    }

    private static Color Pick(params Color[] colors) => colors.FirstOrDefault(c => !c.IsEmpty);

    private void DrawDefault(Graphics g, JMTTileItem item, Rectangle r)
    {
        bool small = item.ItemSize == JMTTileSize.Small;
        if (item.Image != null)
        {
            int icon = Math.Min(r.Height / 2, LogicalToDeviceUnits(64));
            g.DrawImage(item.Image, r.X + (r.Width - icon) / 2, r.Y + (r.Height - icon) / 2, icon, icon);
        }

        var inner = Rectangle.Inflate(r, -8, -6);
        if (!small || item.Image == null)
            TextRenderer.DrawText(g, item.Text, Font, inner, item.ForeColor,
                TextFormatFlags.Bottom | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        if (!small)
            TextRenderer.DrawText(g, item.Description, Font, inner, item.ForeColor,
                TextFormatFlags.Top | TextFormatFlags.Left | TextFormatFlags.WordBreak);
    }

    private void DrawElements(Graphics g, JMTTileItem item, Rectangle r)
    {
        const TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping;
        var p = item.Padding;
        var area = Rectangle.FromLTRB(r.Left + p.Left, r.Top + p.Top, r.Right - p.Right, r.Bottom - p.Bottom);
        var state = g.Save();
        g.SetClip(r);

        foreach (var element in item.Elements)
        {
            var look = element.Appearance.Normal;
            var font = look.Font ?? Font;
            var text = TextRenderer.MeasureText(element.Text, font, Size.Empty, flags);
            var size = new Size(element.Width > 0 ? LogicalToDeviceUnits(element.Width) : text.Width,
                                element.Height > 0 ? LogicalToDeviceUnits(element.Height) : text.Height);
            string align = element.TextAlignment.ToString();
            int x = align.EndsWith("Right") ? area.Right - size.Width
                  : align.EndsWith("Center") ? area.X + (area.Width - size.Width) / 2 : area.X;
            int y = align.StartsWith("Bottom") ? area.Bottom - size.Height
                  : align.StartsWith("Middle") ? area.Y + (area.Height - size.Height) / 2 : area.Y;
            var box = new Rectangle(x + LogicalToDeviceUnits(element.TextLocation.X),
                                    y + LogicalToDeviceUnits(element.TextLocation.Y), size.Width, size.Height);

            if (!look.BackColor.IsEmpty)
            {
                using var back = new SolidBrush(look.BackColor);
                g.FillRectangle(back, box);
            }
            TextRenderer.DrawText(g, element.Text, font, box.Location, Pick(look.ForeColor, item.ForeColor), flags);
        }

        g.Restore(state);
    }

    private JMTTileItem? HitTest(Point p)
    {
        p.Offset(-AutoScrollPosition.X, -AutoScrollPosition.Y);
        return VisibleItems.FirstOrDefault(i => i.Enabled && i.Bounds.Contains(p));
    }

    private void OnItemChecked(JMTTileItem item)
    {
        if (ItemCheckMode == JMTTileCheckMode.Single && item.Checked)
            foreach (var other in GetCheckedItems().Where(o => o != item)) other.Checked = false;
        Invalidate();
        ItemCheckedChanged?.Invoke(this, new(item));
    }

    private void Activate(JMTTileItem item)
    {
        if (AllowSelectedItem) SelectedItem = item;
        if (ItemCheckMode != JMTTileCheckMode.None) item.Checked = !item.Checked;
        ItemClick?.Invoke(this, new(item));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        _down = e.Location;
        _pressed = HitTest(e.Location);
        if (_pressed != null) ItemPress?.Invoke(this, new(_pressed));
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var drag = SystemInformation.DragSize;
        if (AllowDrag && _pressed != null && e.Button == MouseButtons.Left &&
            (Math.Abs(e.X - _down.X) > drag.Width || Math.Abs(e.Y - _down.Y) > drag.Height))
        {
            _dragging = true;
            Cursor = Cursors.SizeAll;
        }

        var hit = HitTest(e.Location);
        if (hit == _hover) return;
        _hover = hit;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var item = _pressed;
        var target = HitTest(e.Location);
        bool dragged = _dragging;
        _pressed = null;
        _dragging = false;
        Cursor = Cursors.Default;
        Invalidate();
        if (item == null || target == null) return;

        if (dragged)
        {
            if (target == item) return;
            var from = Groups.First(g => g.Items.Contains(item));
            var to = Groups.First(g => g.Items.Contains(target));
            if (!AllowDragTilesBetweenGroups && from != to) return;
            int index = to.Items.IndexOf(target);
            from.Items.Remove(item);
            to.Items.Insert(index, item);
            ItemDropped?.Invoke(this, new(item));
        }
        else if (target == item)
        {
            if (e.Button == MouseButtons.Left) Activate(item);
            else if (e.Button == MouseButtons.Right) RightItemClick?.Invoke(this, new(item));
        }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (HitTest(e.Location) is { } item) ItemDoubleClick?.Invoke(this, new(item));
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Enter or Keys.Space) { if (_selected != null) Activate(_selected); return; }

        var (dx, dy) = e.KeyCode switch
        {
            Keys.Left => (-1, 0), Keys.Right => (1, 0), Keys.Up => (0, -1), Keys.Down => (0, 1), _ => (0, 0)
        };
        if (dx == 0 && dy == 0) return;

        static Point Center(Rectangle r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);
        var from = _selected == null ? Point.Empty : Center(_selected.Bounds);
        var next = _selected == null ? VisibleItems.FirstOrDefault() : VisibleItems
            .Select(i => (Item: i, X: Center(i.Bounds).X - from.X, Y: Center(i.Bounds).Y - from.Y))
            .Where(c => c.X * dx + c.Y * dy > 0)
            .OrderBy(c => c.X * dx + c.Y * dy + 3 * Math.Abs(c.X * dy - c.Y * dx))
            .Select(c => c.Item).FirstOrDefault();
        if (next != null) SelectedItem = next;
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = null; Invalidate(); }
    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Invalidate(); }
    protected override void OnScroll(ScrollEventArgs se) { base.OnScroll(se); Invalidate(); }
    protected override void OnLayout(LayoutEventArgs levent) { Arrange(); base.OnLayout(levent); }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Changed(); }
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
}

#if DESIGNER_SDK
public class JMTTileDesigner : ControlDesigner
{
    public override DesignerActionListCollection ActionLists
    {
        get
        {
            var lists = new DesignerActionListCollection();
            lists.Add(new JMTTileActionList((JMTTileControl)Component));
            return lists;
        }
    }
}

public class JMTTileActionList : DesignerActionList
{
    private readonly JMTTileControl _control;
    public JMTTileActionList(JMTTileControl control) : base(control) => _control = control;

    public void AddGroup() => Edit(() => _control.Groups.Add(new JMTTileGroup { Text = "Grupo" }));

    public void AddTile() => Edit(() =>
    {
        if (_control.Groups.Count == 0) _control.Groups.Add(new JMTTileGroup { Text = "Grupo" });
        _control.Groups[^1].Items.Add(new JMTTileItem { Text = "Mosaico" });
    });

    public override DesignerActionItemCollection GetSortedActionItems()
    {
        var list = new DesignerActionItemCollection();
        list.Add(new DesignerActionMethodItem(this, nameof(AddGroup), "Agregar grupo", true));
        list.Add(new DesignerActionMethodItem(this, nameof(AddTile), "Agregar mosaico", true));
        return list;
    }

    private void Edit(Action change)
    {
        var property = TypeDescriptor.GetProperties(_control)[nameof(JMTTileControl.Groups)];
        var service = GetService(typeof(IComponentChangeService)) as IComponentChangeService;
        service?.OnComponentChanging(_control, property);
        change();
        service?.OnComponentChanged(_control, property, null, null);
    }
}
#endif
