using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.Design;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace JMTControls.NetCore.Controls;

/// <summary>
/// Accordion tipo DevExpress, dibujado a mano (un solo handle):
///  - Header con botón hamburguesa (minimiza/expande horizontalmente con animación) y buscador.
///  - Grupos / ítems / sub-ítems (árbol de cualquier profundidad).
///  - Footer con botones (horizontal; en modo minimizado pasa a vertical).
///  - Modo minimizado: solo iconos; al hacer clic en un grupo/botón se abre un panel flotante (flyout).
///  - Soporte de diseñador: Elements y FooterElements se editan con el editor de colecciones.
/// </summary>
[DefaultEvent("ElementClick")]
[DefaultProperty("Elements")]
[ToolboxItem(true)]
#if DESIGNER_SDK
[Designer(typeof(AccordionControlDesigner))]
#endif
public class AccordionControl : System.Windows.Forms.Control
{
    // ============================================================
    //  Tipos internos
    // ============================================================
    private enum RowKind { Body, Header, Item, Separator }
    private enum HitKind { None, Hamburger, Footer, Row }

    private readonly record struct Row(RowKind Kind, Rectangle Bounds, Rectangle Clip, AccordionElement Element, int Depth);
    private readonly record struct Hit(HitKind Kind, AccordionElement? Element, Rectangle Rect, int Depth);

    // ============================================================
    //  Campos
    // ============================================================
    private readonly AccordionControl? _flyoutOwner;     // != null => este control ES un flyout
    private readonly bool _flat;                         // modo flyout: todo expandido, sin header/footer
    private readonly bool _flyoutFooter;
    private readonly List<AccordionElement> _flatRoots = new();
    private readonly AccordionElementCollection _elements;
    private readonly AccordionElementCollection _footerElements;
    private readonly List<AccordionElement> _footerVisible = new();

    private readonly List<Row> _rows = new();
    private readonly HashSet<AccordionElement> _anim = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    private readonly Stopwatch _clock = new();
    private readonly ToolTip _tip = new();
    private long _lastTick;

    private readonly TextBox? _search;
    private string _filter = "";
    private Rectangle _searchRect;

    // layout
    private Rectangle _vp;                // viewport del contenido (coordenadas de cliente)
    private int _headerPx, _footerPx, _footerTop;
    private int _scroll, _contentHeight;

    // minimizado
    private float _mini, _miniTarget;     // 0 = normal, 1 = minimizado
    private int _normalWidth = 300;
    private bool _settingWidth;

    // interacción
    private HitKind _hotKind;
    private AccordionElement? _hotElement;
    private bool _thumbHot, _dragThumb;
    private int _dragStartY, _dragStartScroll;
    private AccordionElement? _selected, _selectedFooter;
    private ToolStripDropDown? _drop;

    // scroll automático al expandir / al seleccionar en el diseñador
    private AccordionElement? _ensure;

    // apariencia general
    private readonly Dictionary<(string, float, FontStyle), Font> _fontCache = new();
    private int _groupIconSize = 28, _itemIconSize = 22, _footerIconSize = 30;
    private float _groupFontSize, _itemFontSize, _hoverGrow = 1f;

    // congelar el layout del contenedor durante la animación de ancho
    private bool _freezeLayout = true;
    private Control? _frozenParent;
    private readonly List<(Control Control, int Left)> _pushed = new();   // contenido que se desplaza junto al accordion
    private int _pushStartWidth;
    private int _frozenIndex;
    private ISelectionService? _selSvc;            // solo en tiempo de diseño
    private AccordionElement? _designSelected;      // elemento seleccionado en el diseñador
#if ACCORDION_DEBUG
    private int _dbgHitTests, _dbgDowns, _dbgPoll;
    private string _dbgLast = "-";
#endif

    // fuentes
    private Font? _headerFont, _itemFont, _headerGlyphFont, _itemGlyphFont, _chevronFont;

    // propiedades de apariencia
    private bool _showHeader = true, _showFilter = true;
    private string _filterPlaceholder = "Buscar...";
    private bool _allowMultiple = true;
    private int _animMs = 220, _miniWidth = 56, _headerPanelH = 48, _headerH = 38, _itemH = 32, _gap = 4;
    private int _footerH = 56, _footerItemH = 48, _flyoutW = 260, _flyoutMaxH = 520;

    private Color _headerPanel = Color.FromArgb(59, 89, 138);
    private Color _searchBack = Color.FromArgb(37, 52, 80);
    private Color _headerBack = Color.FromArgb(45, 45, 48);
    private Color _headerHover = Color.FromArgb(62, 62, 66);
    private Color _itemBack = Color.FromArgb(72, 74, 87);
    private Color _separatorBack = Color.Empty;                              // fondo de la franja
    private Color _separatorLine = Color.FromArgb(70, 255, 255, 255);        // línea
    private int _separatorThickness = 1, _separatorHeight = 6;
    private Color _itemHover = Color.FromArgb(88, 91, 106);
    private Color _itemSelected = Color.FromArgb(55, 90, 150);
    private Color _accent = Color.FromArgb(90, 150, 240);
    private Color _footerBack = Color.FromArgb(59, 89, 138);
    private Color _footerSelected = Color.FromArgb(86, 122, 178);
    private readonly Color _disabled = Color.FromArgb(130, 130, 138);

    private IComponentChangeService? _designChangeService;
    private IDesignerHost? _designHost;

    // ============================================================
    //  Constructores
    // ============================================================
    public AccordionControl() : this(null, null, false) { }

    private AccordionControl(AccordionControl? owner, AccordionElement? flyoutRoot, bool footer)
    {
        _elements = new AccordionElementCollection(this, null);
        _footerElements = new AccordionElementCollection(this, null);
        _flyoutOwner = owner;
        _flat = owner != null;
        _flyoutFooter = footer;
        if (flyoutRoot != null) _flatRoots.Add(flyoutRoot);

        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, !_flat);
        SetStyle(ControlStyles.StandardDoubleClick, false);   // clics rápidos seguidos = clics

        BackColor = Color.FromArgb(58, 64, 73);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10f);

        if (_flat)
        {
            TabStop = false;
            var o = owner!;
            _headerBack = o._headerBack; _headerHover = o._headerHover; _itemBack = o._itemBack;
            _itemHover = o._itemHover; _itemSelected = o._itemSelected; _accent = o._accent;
            _headerH = o._headerH; _itemH = o._itemH; BackColor = o._itemBack; ForeColor = o.ForeColor;
            _separatorBack = o._separatorBack; _separatorLine = o._separatorLine;
            _separatorThickness = o._separatorThickness; _separatorHeight = o._separatorHeight;
            Font = o.Font;
        }
        else
        {
            _search = new TextBox { BorderStyle = BorderStyle.None, Visible = false, PlaceholderText = _filterPlaceholder };
            _search.TextChanged += (_, _) => { _filter = _search.Text.Trim(); _scroll = 0; Rebuild(); };
            Controls.Add(_search);
        }

        _timer.Tick += OnTick;
    }

    // ============================================================
    //  Eliminación: si se elimina el AccordionControl, se eliminan también todos sus elementos
    //  (el host del diseñador dispara ComponentRemoving justo antes de quitar el componente)
    // ============================================================
    private bool _designHookLogged;

    [System.Diagnostics.Conditional("ACCORDION_DEBUG")]
    private static void DesignLog(string message)
    {
        try
        {
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "AccordionDesign.log"),
                               $"{DateTime.Now:HH:mm:ss.fff}  {message}{Environment.NewLine}");
        }
        catch { /* ignorar */ }
    }

    private void EnsureDesignOwnershipHook()
    {
        if (_flat || !DesignMode || _designChangeService != null)
            return;

        try
        {
            _designChangeService = GetService(typeof(IComponentChangeService)) as IComponentChangeService;
            _designHost = GetService(typeof(IDesignerHost)) as IDesignerHost;

            if (_designChangeService != null)
            {
                _designChangeService.ComponentRemoving += OnDesignerComponentRemoving;
                _designChangeService.ComponentRemoved += OnDesignerComponentRemoved;
            }

            if (!_designHookLogged)
            {
                _designHookLogged = true;
                DesignLog($"hook instalado: IComponentChangeService={(_designChangeService != null ? "si" : "NO")} " +
                          $"IDesignerHost={(_designHost != null ? "si" : "NO")}");
            }
        }
        catch (Exception ex)
        {
            DesignLog("hook error: " + ex);
            _designChangeService = null;
            _designHost = null;
        }
    }

    private void UnhookDesignOwnership()
    {
        try
        {
            if (_designChangeService != null)
            {
                _designChangeService.ComponentRemoving -= OnDesignerComponentRemoving;
                _designChangeService.ComponentRemoved -= OnDesignerComponentRemoved;
            }
        }
        catch { /* ignorar */ }
        _designChangeService = null;
        _designHost = null;
    }

    private void OnDesignerComponentRemoving(object? sender, ComponentEventArgs e)
    {
        try
        {
            // Caso 1: se está eliminando el AccordionControl -> eliminar todos sus elementos.
            if (ReferenceEquals(e.Component, this))
            {
                DesignLog("Removing: AccordionControl -> se destruyen sus elementos");
                DestroyOwnedElements();
                return;
            }

            // Caso 2: se está eliminando un elemento suelto (tecla Supr sobre un elemento).
            if (e.Component is AccordionElement element && ReferenceEquals(element.Host, this))
            {
                DesignLog("Removing: elemento '" + element.Site?.Name + "'");

                // PRIMERO los hijos (mientras el elemento todavía está enlazado al control, así sus
                // propios hijos también se resuelven), y DESPUÉS el elemento se quita de su colección.
                foreach (var child in element.Elements.ToList())
                    _designHost?.DestroyComponent(child);

                element.OwnerCollection?.Remove(element);
            }
        }
        catch (Exception ex)
        {
            DesignLog("Removing error: " + ex);
        }
    }

    // Segunda oportunidad: si tras quitar el control quedó algo vivo, se destruye aquí.
    private void OnDesignerComponentRemoved(object? sender, ComponentEventArgs e)
    {
        if (!ReferenceEquals(e.Component, this)) return;
        DesignLog("Removed: AccordionControl -> se comprueba que no queden elementos");
        DestroyOwnedElements();
    }

    /// <summary>Todos los elementos (hijos antes que padres). También lo usa el diseñador (AssociatedComponents).</summary>
    internal List<AccordionElement> DesignAllElements()
    {
        var all = new List<AccordionElement>();
        void Collect(AccordionElement el)
        {
            foreach (var c in el.Elements) Collect(c);
            all.Add(el);
        }
        foreach (var r in _elements) Collect(r);
        foreach (var r in _footerElements) Collect(r);
        return all;
    }

    private void DestroyOwnedElements()
    {
        var host = _designHost;
        if (host == null)
        {
            DesignLog("DestroyOwnedElements: no hay IDesignerHost");
            return;
        }

        int destroyed = 0;
        foreach (var el in DesignAllElements())
        {
            if (el.Site == null) continue;                   // ya destruido
            try
            {
                host.DestroyComponent(el);
                destroyed++;
            }
            catch (Exception ex)
            {
                DesignLog("DestroyComponent falló para '" + el.Text + "': " + ex.Message);
            }
        }
        DesignLog($"DestroyOwnedElements: {destroyed} elemento(s) destruido(s)");

        try
        {
            _elements.Clear();
            _footerElements.Clear();
        }
        catch { /* ignorar */ }

        _selected = null;
        _selectedFooter = null;
        _designSelected = null;
        _dsLast = null;
    }

    private void EnsureSelectionHook()
    {
        if (_flat || _selSvc != null || !DesignMode) return;
        try
        {
            _selSvc = GetService(typeof(ISelectionService)) as ISelectionService;
            if (_selSvc != null)
            {
                _selSvc.SelectionChanged += OnDesignSelectionChanged;
                _designSelected = _selSvc.PrimarySelection as AccordionElement;
            }
        }
        catch
        {
            _selSvc = null;
        }
    }

    private void UnhookSelection()
    {
        try
        {
            if (_selSvc != null) _selSvc.SelectionChanged -= OnDesignSelectionChanged;
        }
        catch { /* ignorar */ }
        _selSvc = null;
    }

    private void OnDesignSelectionChanged(object? sender, EventArgs e)
    {
        try
        {
            var sel = _selSvc?.PrimarySelection as AccordionElement;
            _designSelected = sel;
            if (sel != null) { if (sel != _dsLast) _dsLast = null; }
            else if (_selSvc?.PrimarySelection is { } prim && !ReferenceEquals(prim, this)) _dsLast = null;

            if (sel != null)
            {
                var root = sel;
                while (root.Parent != null) root = root.Parent;
                if (root.OwnerCollection == _footerElements && root.FooterMode == AccordionFooterMode.Page && root != ActivePage)
                {
                    _selectedFooter = root;       // mostrar el contenido de la pestaña seleccionada
                    _scroll = 0;
                    RebuildCore();
                }

                // desplazar la vista para que el elemento seleccionado quede visible
                _ensure = sel;
                ApplyEnsureVisible();
                _ensure = null;
            }
            Invalidate();
        }
        catch { /* ignorar */ }
    }

    // ----- Selección con clic en el diseñador -----
    // El diseñador de .NET (fuera de proceso) NO entrega MouseDown al control, pero sí llama a GetHitTest(punto)
    // en cada movimiento y en cada clic. Por eso el clic se detecta aquí, leyendo el estado físico del botón
    // izquierdo (flanco de bajada) mientras el puntero está sobre un elemento.
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private bool _dsPrevDown;
    private AccordionElement? _dsClickEl;       // para detectar doble clic en el diseñador
    private long _dsClickTick;
    private bool _dsDragThumb;                  // arrastre del scrollbar en el diseñador
    private int _dsDragStartY, _dsDragStartScroll;
    private int _designBarH;                // alto de la barra de diseño (0 fuera del diseñador)
    private bool _designToolbar = true;
    private AccordionElement? _dsLast;      // último elemento seleccionado por clic (para el "segundo clic")

    /// <summary>Lo usa AccordionControlDesigner (SDK): true = el punto cae sobre un elemento o un botón de la barra.</summary>
    internal bool DesignHitTest(Point clientPoint)
    {
        bool down = (GetAsyncKeyState(0x01) & 0x8000) != 0;       // VK_LBUTTON
        bool edge = down && !_dsPrevDown;                          // flanco de bajada = clic
        _dsPrevDown = down;
#if ACCORDION_DEBUG
        _dbgHitTests++;
        Invalidate();
#endif

        // 0) arrastre del scrollbar en curso
        if (_dsDragThumb)
        {
            if (down)
            {
                int track = _vp.Height - ThumbRect().Height;
                if (track > 0)
                    SetScroll(_dsDragStartScroll + (int)((long)(clientPoint.Y - _dsDragStartY) * MaxScroll / track));
                return true;
            }
            _dsDragThumb = false;
        }

        // 1) barra de diseño
        if (_designBarH > 0 && clientPoint.Y >= _headerPx && clientPoint.Y < _headerPx + _designBarH)
        {
            foreach (var btn in DesignBarButtons())
            {
                if (!btn.Rect.Contains(clientPoint)) continue;
                if (edge && btn.Enabled)
                {
                    var act = btn.Act;
                    var tgt = BarTarget;
                    QueueUi(() => DesignRun(act, tgt));
                }
                return true;
            }
            return false;
        }

        // 2) scrollbar (arrastrar la barra / clic en el carril)
        if (NeedsScroll)
        {
            if (ThumbHit(clientPoint))
            {
                if (edge) { _dsDragThumb = true; _dsDragStartY = clientPoint.Y; _dsDragStartScroll = _scroll; }
                return true;
            }
            if (_vp.Contains(clientPoint) && clientPoint.X >= Width - Px(12))
            {
                if (edge) SetScroll(_scroll + (clientPoint.Y < ThumbRect().Top ? -_vp.Height : _vp.Height));
                return true;
            }
        }

        // 3) elementos
        var hit = HitTest(clientPoint);
        if (edge && hit.Element != null)
        {
            var el = hit.Element;
            var kind = hit.Kind;
#if ACCORDION_DEBUG
            _dbgPoll++;
#endif
            long now = Environment.TickCount64;
            bool dbl = _dsClickEl == el && now - _dsClickTick <= SystemInformation.DoubleClickTime;
            _dsClickEl = dbl ? null : el;
            _dsClickTick = now;

            if (dbl)
            {
                // Doble clic sobre un grupo: expande/contrae (el diseñador no permite crear manejadores desde el control)
                bool hasKids = kind == HitKind.Row && el.Elements.Count > 0;
                QueueUi(() => DesignSelectElement(el, kind, hasKids));
            }
            else
            {
                // Un clic en la flecha de un grupo lo expande/contrae; en cualquier otro punto solo selecciona
                bool chevron = kind == HitKind.Row && el.Elements.Count > 0 && clientPoint.X >= hit.Rect.Right - Px(44);
                QueueUi(() => DesignSelectElement(el, kind, chevron));
            }
        }
        return hit.Element != null;
    }

    // Se aplica con un pequeño retraso para que llegue DESPUÉS de que el diseñador seleccione el control completo
    private void QueueUi(Action action)
    {
        Task.Run(async () =>
        {
            await Task.Delay(120);
            try
            {
                if (IsHandleCreated && !IsDisposed) BeginInvoke(action);
            }
            catch { /* ignorar */ }
        });
    }

    private void DesignSelectAt(Point p)
    {
        var hit = HitTest(p);
        if (hit.Element != null) DesignSelectElement(hit.Element, hit.Kind, false);
    }

    private void DesignSelectElement(AccordionElement el, HitKind kind, bool toggleExpand)
    {
        try
        {
            EnsureSelectionHook();
            _dsLast = el;
            _selSvc?.SetSelectedComponents(new object[] { el }, SelectionTypes.Replace);
#if ACCORDION_DEBUG
            _dbgLast = $"{kind} '{el.Text}' selSvc={(_selSvc != null ? "si" : "NO")} " +
                       $"seleccion='{(_selSvc?.PrimarySelection as AccordionElement)?.Text ?? "(otra)"}'";
            Invalidate();
#endif
            // Clic en la flecha: expande/contrae (vía PropertyDescriptor para que el diseñador registre el cambio
            // y se guarde en el .Designer.cs)
            if (toggleExpand && el.Elements.Count > 0)
            {
                var pd = TypeDescriptor.GetProperties(el)[nameof(AccordionElement.Expanded)];
                if (pd != null) pd.SetValue(el, !el.Expanded);
                else el.Expanded = !el.Expanded;
            }
        }
        catch { /* en diseño nunca debe propagarse una excepción */ }
    }

    // ============================================================
    //  Barra de diseño (solo en el diseñador): agregar / mover / eliminar elementos
    // ============================================================
    private enum DesignAct { AddChild, AddSibling, MoveUp, MoveDown, Delete, AddGroup, AddTab, ScrollUp, ScrollDown }
    private readonly record struct BarBtn(Rectangle Rect, string Text, DesignAct Act, bool Enabled);

    /// <summary>Elemento sobre el que actúan los botones de la barra (el último seleccionado con clic).</summary>
    private AccordionElement? BarTarget
    {
        get
        {
            var t = _designSelected ?? _dsLast;
            return t != null && t.OwnerCollection != null ? t : null;
        }
    }

    private List<BarBtn> DesignBarButtons()
    {
        var list = new List<BarBtn>();
        var font = _itemFont;
        if (_designBarH <= 0 || font == null) return list;

        bool has = BarTarget != null;
        int h = Px(24), gap = Px(4), pad = Px(6);
        int y1 = _headerPx + Px(2), y2 = y1 + h + Px(2);

        void Add(ref int cx, int y, string text, DesignAct act, bool enabled)
        {
            int w = TextRenderer.MeasureText(text, font, new Size(1000, h), TextFormatFlags.NoPadding).Width + pad * 2;
            list.Add(new BarBtn(new Rectangle(cx, y, w, h), text, act, enabled));
            cx += w + gap;
        }

        int x = Px(4);
        Add(ref x, y1, "+ Hijo", DesignAct.AddChild, has);
        Add(ref x, y1, "+ Hermano", DesignAct.AddSibling, has);
        Add(ref x, y1, "↑", DesignAct.MoveUp, has);
        Add(ref x, y1, "↓", DesignAct.MoveDown, has);
        Add(ref x, y1, "Eliminar", DesignAct.Delete, has);

        int x2 = Px(4);
        Add(ref x2, y2, "+ Grupo", DesignAct.AddGroup, true);
        Add(ref x2, y2, "+ Pestaña", DesignAct.AddTab, true);
        Add(ref x2, y2, "Vista ▲", DesignAct.ScrollUp, NeedsScroll);
        Add(ref x2, y2, "Vista ▼", DesignAct.ScrollDown, NeedsScroll);
        return list;
    }

    private void PaintDesignBar(Graphics g)
    {
        if (_designBarH <= 0) return;
        Fill(g, Color.FromArgb(30, 30, 34), new Rectangle(0, _headerPx, Width, _designBarH));
        foreach (var b in DesignBarButtons())
        {
            Fill(g, b.Enabled ? Color.FromArgb(70, 76, 92) : Color.FromArgb(46, 46, 52), b.Rect);
            TextRenderer.DrawText(g, b.Text, _itemFont!, b.Rect,
                b.Enabled ? Color.White : Color.FromArgb(115, 115, 122),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }
    }

    private (AccordionElementCollection Coll, object Owner, string Prop) OwnerOf(AccordionElement el)
    {
        if (el.Parent != null) return (el.Parent.Elements, el.Parent, "Elements");
        if (el.OwnerCollection == _footerElements) return (_footerElements, this, "FooterElements");
        return (_elements, this, "Elements");
    }

    /// <summary>Ejecuta un cambio dentro de una transacción del diseñador (deshacer/rehacer y guardado en el .Designer.cs).</summary>
    private void DesignEdit(string description, object owner, string property, Action change)
    {
        var host = GetService(typeof(IDesignerHost)) as IDesignerHost;
        var cs = GetService(typeof(IComponentChangeService)) as IComponentChangeService;
        var prop = TypeDescriptor.GetProperties(owner)[property];

        using var tx = host?.CreateTransaction(description);
        try
        {
            cs?.OnComponentChanging(owner, prop);
            change();
            cs?.OnComponentChanged(owner, prop, null, null);
            tx?.Commit();
        }
        catch
        {
            tx?.Cancel();
            throw;
        }
    }

    private AccordionElement? DesignAdd(AccordionElementCollection coll, object owner, string prop,
                                        int index, AccordionElement? expandParent)
    {
        EnsureDesignOwnershipHook();
        AccordionElement? created = null;
        DesignEdit("Agregar elemento", owner, prop, () =>
        {
            var host = GetService(typeof(IDesignerHost)) as IDesignerHost;
            var el = host != null
                ? (AccordionElement)host.CreateComponent(typeof(AccordionElement))
                : new AccordionElement("Elemento");

            // Igual que hace el editor de colecciones: el texto inicial es el nombre del componente.
            // Se asigna vía PropertyDescriptor para que el diseñador registre el cambio y lo escriba en el .Designer.cs
            if (string.IsNullOrEmpty(el.Text))
            {
                string name = el.Site?.Name ?? "Elemento";
                var tp = TypeDescriptor.GetProperties(el)[nameof(AccordionElement.Text)];
                if (tp != null) tp.SetValue(el, name); else el.Text = name;
            }

            created = el;
            if (index < 0 || index > coll.Count) coll.Add(el); else coll.Insert(index, el);
            if (expandParent != null) expandParent.Expanded = true;
        });
        return created;
    }

    private static void DestroyTree(IDesignerHost? host, AccordionElement el)
    {
        foreach (var child in el.Elements.ToList()) DestroyTree(host, child);
        el.Elements.Clear();
        host?.DestroyComponent(el);
    }

    private void DesignSelectNew(AccordionElement? el)
    {
        if (el == null) return;
        _dsLast = el;
        EnsureSelectionHook();
        _selSvc?.SetSelectedComponents(new object[] { el }, SelectionTypes.Replace);
    }

    private void DesignRun(DesignAct act, AccordionElement? target)
    {
        try
        {
            bool needsTarget = act != DesignAct.AddGroup && act != DesignAct.AddTab &&
                               act != DesignAct.ScrollUp && act != DesignAct.ScrollDown;
            if (needsTarget && target == null) return;

            switch (act)
            {
                case DesignAct.ScrollUp:
                    SetScroll(_scroll - Px(_itemH) * 3);
                    return;
                case DesignAct.ScrollDown:
                    SetScroll(_scroll + Px(_itemH) * 3);
                    return;

                case DesignAct.AddGroup:
                    {
                        var page = ActivePage;
                        DesignSelectNew(page != null
                            ? DesignAdd(page.Elements, page, "Elements", -1, null)
                            : DesignAdd(_elements, this, "Elements", -1, null));
                        break;
                    }
                case DesignAct.AddTab:
                    DesignSelectNew(DesignAdd(_footerElements, this, "FooterElements", -1, null));
                    break;

                case DesignAct.AddChild:
                    DesignSelectNew(DesignAdd(target!.Elements, target, "Elements", -1, target));
                    break;

                case DesignAct.AddSibling:
                    {
                        var (c, o, p) = OwnerOf(target!);
                        DesignSelectNew(DesignAdd(c, o, p, c.IndexOf(target!) + 1, null));
                        break;
                    }
                case DesignAct.MoveUp:
                case DesignAct.MoveDown:
                    {
                        var el = target!;
                        var (c, o, p) = OwnerOf(el);
                        int i = c.IndexOf(el), j = act == DesignAct.MoveUp ? i - 1 : i + 1;
                        if (i < 0 || j < 0 || j >= c.Count) break;
                        DesignEdit("Mover elemento", o, p, () => { c.RemoveAt(i); c.Insert(j, el); });
                        break;
                    }
                case DesignAct.Delete:
                    {
                        var el = target!;
                        var (c, o, p) = OwnerOf(el);
                        DesignEdit("Eliminar elemento", o, p, () =>
                        {
                            var host = GetService(typeof(IDesignerHost)) as IDesignerHost;
                            c.Remove(el);
                            DestroyTree(host, el);
                        });
                        if (_dsLast == el) _dsLast = null;
                        if (_designSelected == el) _designSelected = null;
                        _selSvc?.SetSelectedComponents(new object[] { this }, SelectionTypes.Replace);
                        break;
                    }
            }
            Rebuild();
        }
        catch { /* en diseño nunca debe propagarse una excepción */ }
    }

    private void DrawDesignOutline(Graphics g, Rectangle r)
    {
        using var pen = new Pen(Color.Orange, Math.Max(2, Px(2)));
        g.DrawRectangle(pen, r.X + 1, r.Y + 1, r.Width - 3, r.Height - 3);
    }

    // ============================================================
    //  API pública / propiedades del diseñador
    // ============================================================

    [Category("Accordion"), Description("Grupos, ítems y sub-ítems.")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
    [Editor(DesignerTypes.CollectionEditor, DesignerTypes.UITypeEditor)]
    public AccordionElementCollection Elements => _elements;

    [Category("Accordion"), Description("Botones del footer (se vuelven verticales al minimizar).")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
    [Editor(DesignerTypes.CollectionEditor, DesignerTypes.UITypeEditor)]
    public AccordionElementCollection FooterElements => _footerElements;

    [Category("Accordion"), Description("Clic en un ítem final del contenido (o en un hijo de un flyout de grupo).")]
    public event EventHandler<AccordionElementEventArgs>? ElementClick;

    [Category("Accordion"), Description("Clic en un botón del footer (o en un hijo de su flyout).")]
    public event EventHandler<AccordionElementEventArgs>? FooterElementClick;

    [Category("Accordion"), Description("Cambió la pestaña activa del footer (cambió el contenido mostrado).")]
    public event EventHandler? SelectedPageChanged;

    [Category("Accordion"), Description("Se minimizó o expandió el control.")]
    public event EventHandler? MinimizedChanged;

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public AccordionElement? SelectedElement { get => _selected; set { _selected = value; Invalidate(); } }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public AccordionElement? SelectedFooterElement
    {
        get => ActivePage ?? _selectedFooter;
        set { _selectedFooter = value; _scroll = 0; Rebuild(); SelectedPageChanged?.Invoke(this, EventArgs.Empty); }
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Minimized { get => _miniTarget == 1f; set => SetMinimized(value); }

    [Category("Accordion"), DefaultValue(true)] public bool ShowHeader { get => _showHeader; set => Set(ref _showHeader, value); }
    [Category("Accordion"), DefaultValue(true)] public bool ShowFilter { get => _showFilter; set => Set(ref _showFilter, value); }

    [Category("Accordion"), DefaultValue("Buscar...")]
    public string FilterPlaceholder
    {
        get => _filterPlaceholder;
        set { _filterPlaceholder = value; if (_search != null) _search.PlaceholderText = value; }
    }

    [Category("Accordion"), DefaultValue("")]
    public string FilterText
    {
        get => _search?.Text ?? _filter;
        set { if (_search != null) _search.Text = value; else { _filter = value.Trim(); Rebuild(); } }
    }

    [Category("Accordion"), DefaultValue(true), Description("Si es false, al abrir un grupo se cierran los demás.")]
    public bool AllowMultipleExpanded { get => _allowMultiple; set => _allowMultiple = value; }

    [Category("Accordion Apariencia"), DefaultValue(28), Description("Tamaño de los iconos de grupo (píxeles a 96 DPI).")]
    public int GroupIconSize { get => _groupIconSize; set => Set(ref _groupIconSize, Math.Max(8, value)); }

    [Category("Accordion Apariencia"), DefaultValue(22), Description("Tamaño de los iconos de ítem (píxeles a 96 DPI).")]
    public int ItemIconSize { get => _itemIconSize; set => Set(ref _itemIconSize, Math.Max(8, value)); }

    [Category("Accordion Apariencia"), DefaultValue(30), Description("Tamaño de los iconos del footer (píxeles a 96 DPI).")]
    public int FooterIconSize { get => _footerIconSize; set => Set(ref _footerIconSize, Math.Max(8, value)); }

    [Category("Accordion Apariencia"), DefaultValue(0f), Description("Tamaño del texto de los grupos en puntos. 0 = automático (1.2 x Font).")]
    public float GroupFontSize { get => _groupFontSize; set => Set(ref _groupFontSize, Math.Max(0f, value)); }

    [Category("Accordion Apariencia"), DefaultValue(0f), Description("Tamaño del texto de los ítems en puntos. 0 = el de Font.")]
    public float ItemFontSize { get => _itemFontSize; set => Set(ref _itemFontSize, Math.Max(0f, value)); }

    [Category("Accordion Apariencia"), DefaultValue(1f), Description("Puntos que crece el texto al pasar el mouse. 0 = no crece.")]
    public float HoverFontIncrease { get => _hoverGrow; set => Set(ref _hoverGrow, Math.Max(0f, value)); }

    [Category("Accordion"), DefaultValue(true)]
    [Description("Muestra, solo en el diseñador, la barra para agregar / mover / eliminar elementos.")]
    public bool DesignToolbar { get => _designToolbar; set => Set(ref _designToolbar, value); }

    [Category("Accordion"), DefaultValue(true)]
    [Description("Mientras se anima el ancho (minimizar/expandir) el contenedor NO recalcula su layout en cada " +
                 "cuadro: se recalcula una sola vez al terminar. Evita lentitud y parpadeo cuando el área Fill tiene " +
                 "muchos controles.")]
    public bool FreezeLayoutWhileAnimating { get => _freezeLayout; set => _freezeLayout = value; }

    [Category("Accordion"), DefaultValue(false)]
    [Description("Anima el contraer / expandir horizontal. En contenedores pesados (MDI) conviene false.")]
    public bool AnimateMinimize { get; set; }

    [Category("Accordion"), DefaultValue(220), Description("Duración de las animaciones en ms (0 = sin animación).")]
    public int AnimationDuration { get => _animMs; set => _animMs = value; }

    [Category("Accordion"), DefaultValue(56), Description("Ancho (a 96 DPI) cuando está minimizado.")]
    public int MinimizedWidth { get => _miniWidth; set => Set(ref _miniWidth, value); }

    [Category("Accordion"), DefaultValue(48)] public int HeaderPanelHeight { get => _headerPanelH; set => Set(ref _headerPanelH, value); }
    [Category("Accordion"), DefaultValue(38)] public int HeaderHeight { get => _headerH; set => Set(ref _headerH, value); }
    [Category("Accordion"), DefaultValue(32)] public int ItemHeight { get => _itemH; set => Set(ref _itemH, value); }
    [Category("Accordion"), DefaultValue(4)] public int GroupGap { get => _gap; set => Set(ref _gap, value); }
    [Category("Accordion"), DefaultValue(56)] public int FooterHeight { get => _footerH; set => Set(ref _footerH, value); }
    [Category("Accordion"), DefaultValue(48)] public int FooterItemHeight { get => _footerItemH; set => Set(ref _footerItemH, value); }
    [Category("Accordion"), DefaultValue(260)] public int FlyoutWidth { get => _flyoutW; set => Set(ref _flyoutW, value); }
    [Category("Accordion"), DefaultValue(520)] public int FlyoutMaxHeight { get => _flyoutMaxH; set => Set(ref _flyoutMaxH, value); }

    [Category("Accordion Colors"), DefaultValue(typeof(Color), "59, 89, 138")] public Color HeaderPanelColor { get => _headerPanel; set => Set(ref _headerPanel, value); }
    [Category("Accordion Colors"), DefaultValue(typeof(Color), "37, 52, 80")] public Color SearchBackColor { get => _searchBack; set => Set(ref _searchBack, value); }
    [Category("Accordion Colors"), DefaultValue(typeof(Color), "45, 45, 48")] public Color GroupBackColor { get => _headerBack; set => Set(ref _headerBack, value); }
    [Category("Accordion Colors"), DefaultValue(typeof(Color), "62, 62, 66")] public Color GroupHoverColor { get => _headerHover; set => Set(ref _headerHover, value); }
    [Category("Accordion Colors"), DefaultValue(typeof(Color), "72, 74, 87")] public Color ItemBackColor { get => _itemBack; set => Set(ref _itemBack, value); }
    [Category("Accordion Colors"), DefaultValue(typeof(Color), "")] public Color SeparatorBackColor { get => _separatorBack; set => Set(ref _separatorBack, value); }
    [Category("Accordion Colors"), DefaultValue(typeof(Color), "70, 255, 255, 255")] public Color SeparatorLineColor { get => _separatorLine; set => Set(ref _separatorLine, value); }
    [Category("Accordion"), DefaultValue(1)] public int SeparatorLineThickness { get => _separatorThickness; set => Set(ref _separatorThickness, Math.Max(0, value)); }
    [Category("Accordion"), DefaultValue(6)] public int SeparatorHeight { get => _separatorHeight; set => Set(ref _separatorHeight, Math.Max(1, value)); }
    [Category("Accordion Colors"), DefaultValue(typeof(Color), "88, 91, 106")] public Color ItemHoverColor { get => _itemHover; set => Set(ref _itemHover, value); }
    [Category("Accordion Colors"), DefaultValue(typeof(Color), "55, 90, 150")] public Color ItemSelectedColor { get => _itemSelected; set => Set(ref _itemSelected, value); }
    [Category("Accordion Colors"), DefaultValue(typeof(Color), "90, 150, 240")] public Color AccentColor { get => _accent; set => Set(ref _accent, value); }
    [Category("Accordion Colors"), DefaultValue(typeof(Color), "59, 89, 138")] public Color FooterBackColor { get => _footerBack; set => Set(ref _footerBack, value); }
    [Category("Accordion Colors"), DefaultValue(typeof(Color), "86, 122, 178")] public Color FooterSelectedColor { get => _footerSelected; set => Set(ref _footerSelected, value); }

    // ---------- Métodos públicos ----------

    public AccordionElement AddGroup(string text, string? glyph = null, Image? image = null,
                                     bool expanded = false, object? tag = null)
    {
        var el = _elements.AddNew(text, glyph, image, tag);
        if (expanded) el.Expanded = true;
        return el;
    }

    public void ClearAll()
    {
        CloseFlyout();
        _elements.Clear();
        _selected = null; _hotElement = null; _scroll = 0;
        Rebuild();
    }

    public void ToggleMinimized() => SetMinimized(!Minimized);

    public void SetMinimized(bool minimized, bool animate = true)
    {
        if (_flat || minimized == Minimized) return;
        CloseFlyout();
        _miniTarget = minimized ? 1f : 0f;

        if (!animate || !AnimateMinimize || _animMs <= 0 || !IsHandleCreated || DesignMode)
        {
            _mini = _miniTarget;
            ApplyMiniWidth();
            EndLayoutFreeze();
            Rebuild();
        }
        else
        {
            BeginLayoutFreeze();
            StartAnimation();
        }

        MinimizedChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetExpanded(AccordionElement el, bool expanded, bool animate = true)
    {
        if (expanded && !_allowMultiple)
        {
            IList<AccordionElement> siblings = el.Parent != null ? el.Parent.Elements : _elements;
            foreach (var s in siblings) if (s != el) SetTarget(s, 0f);
        }
        SetTarget(el, expanded ? 1f : 0f);
        _ensure = expanded ? el : null;          // al expandir, se desplaza para que el contenido nuevo sea visible

        if (!animate || _animMs <= 0 || !IsHandleCreated || DesignMode)
        {
            foreach (var a in _anim) a.Progress = a.Target;
            _anim.Clear();
            Rebuild();
            ApplyEnsureVisible();
            _ensure = null;
        }
        else StartAnimation();
    }

    public void CloseFlyout() => _drop?.Close();

    /// <summary>Posición (en coordenadas de contenido) y alto de un elemento, aunque esté fuera de la pantalla.</summary>
    private bool TryGetNodeBounds(AccordionElement target, out int y, out int h)
    {
        y = h = 0;
        var roots = Roots;

        // ruta desde la raíz actual del contenido hasta el elemento
        var path = new List<AccordionElement>();
        AccordionElement? e = target;
        while (e != null)
        {
            path.Add(e);
            if (ReferenceEquals(e.OwnerCollection, roots)) break;
            e = e.Parent;
        }
        if (e == null) return false;               // el elemento no pertenece al contenido mostrado
        path.Reverse();

        int gap = Px(_gap), cy = 0;
        foreach (var root in roots)
        {
            if (root == path[0]) break;
            int hh = NodeHeight(root, 0, false);
            if (hh > 0) cy += hh + (_flat ? 0 : gap);
        }

        int depth = 0;
        bool anc = false;
        for (int i = 0; i < path.Count; i++)
        {
            var node = path[i];
            if (!Shown(node, anc)) return false;
            if (i == path.Count - 1)
            {
                y = cy;
                h = NodeHeight(node, depth, anc);
                return true;
            }
            if (Eff(node, depth) <= 0f) return false;          // dentro de un grupo contraído: no es visible

            int rh = RowHeight(node, depth);
            int full = ChildrenFullHeight(node, depth, anc);
            int vis = ChildrenVisibleHeight(node, depth, anc);
            int cy2 = cy + rh - (full - vis);
            bool a = anc || (_filter.Length > 0 && TextHit(node));
            foreach (var c in node.Elements)
            {
                if (c == path[i + 1]) break;
                cy2 += NodeHeight(c, depth + 1, a);
            }
            cy = cy2; depth++; anc = a;
        }
        return false;
    }

    // Desplaza el scroll para que el grupo recién expandido quede visible, sin sacar su cabecera de la pantalla
    private void ApplyEnsureVisible()
    {
        if (_ensure == null || !TryGetNodeBounds(_ensure, out int ey, out int eh)) return;
        int ns = _scroll;
        if (ey < _scroll) ns = ey;                                          // está por encima de la vista
        else if (ey + eh > _scroll + _vp.Height) ns = Math.Min(ey + eh - _vp.Height, ey);   // por debajo (sin sacar su cabecera)
        ns = Math.Clamp(ns, 0, MaxScroll);
        if (ns == _scroll) return;
        _scroll = ns;
        BuildRows();
        Invalidate();
    }

    /// <summary>Recalcula el layout. Se llama solo; úsalo si modificas propiedades de elementos desde otro hilo lógico.</summary>
    public void Rebuild()
    {
        RebuildCore();
        Invalidate();
    }

    private void RebuildCore()
    {
        UpdateViewport();
        _contentHeight = ComputeContentHeight();
        _scroll = Math.Clamp(_scroll, 0, MaxScroll);
        BuildRows();
        LayoutChrome();
    }

    private void Set<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Rebuild();
    }

    private void SetTarget(AccordionElement el, float t)
    {
        if (el.Target == t) return;
        el.Target = t;
        _anim.Add(el);          // el timer lo animará hasta que Progress == Target
    }

    // ============================================================
    //  Métricas
    // ============================================================
    private int Px(int v) => (int)Math.Round(v * DeviceDpi / 96.0);
    private static float Ease(float p) { float t = 1f - Math.Clamp(p, 0f, 1f); return 1f - t * t * t; }
    private int MaxScroll => Math.Max(0, _contentHeight - _vp.Height);
    private bool NeedsScroll => _contentHeight > _vp.Height;
    private int ContentWidth => Math.Max(1, _vp.Width - (NeedsScroll && _mini == 0f ? Px(10) : 0));
    private IList<AccordionElement> Roots => _flat ? _flatRoots : (ActivePage?.Elements ?? _elements);

    /// <summary>
    /// Pestaña activa del footer. Si el footer tiene pestañas (FooterMode = Page), el contenido es la colección
    /// Elements de la pestaña seleccionada (por defecto, la primera). Si no hay pestañas, se usa Elements del control.
    /// </summary>
    private AccordionElement? ActivePage
    {
        get
        {
            if (_flat) return null;
            var sel = _selectedFooter;
            if (sel != null && sel.OwnerCollection == _footerElements && sel.Visible && sel.FooterMode == AccordionFooterMode.Page)
                return sel;
            foreach (var f in _footerElements)
                if (f.Visible && f.FooterMode == AccordionFooterMode.Page) return f;
            return null;
        }
    }

    private void UpdateViewport()
    {
        _headerPx = !_flat && _showHeader ? Px(_headerPanelH) : 0;

        _footerVisible.Clear();
        if (!_flat)
            foreach (var f in _footerElements)
                if (f.Visible && f.Style != AccordionElementStyle.Separator) _footerVisible.Add(f);

        int n = _footerVisible.Count;
        if (n == 0) _footerPx = 0;
        else
        {
            int hH = Px(_footerH), vH = Px(_footerItemH);
            _footerPx = (int)Math.Round(hH + (n * vH - hH) * Ease(_mini));
        }
        _footerTop = Height - _footerPx;
        _designBarH = DesignMode && !_flat && _designToolbar ? Px(54) : 0;
        _vp = new Rectangle(0, _headerPx + _designBarH, Width,
                            Math.Max(0, Height - _headerPx - _designBarH - _footerPx));
    }

    // ============================================================
    //  Filtro / expansión efectiva
    // ============================================================
    private bool TextHit(AccordionElement el) => el.Text.Contains(_filter, StringComparison.OrdinalIgnoreCase);

    private bool Shown(AccordionElement el, bool ancestorMatched)
    {
        if (!el.Visible) return false;
        if (_filter.Length == 0 || ancestorMatched) return true;
        if (el.Style == AccordionElementStyle.Separator) return false;
        if (TextHit(el)) return true;
        foreach (var c in el.Elements) if (Shown(c, false)) return true;
        return false;
    }

    private float Eff(AccordionElement el, int depth)
    {
        if (_flat) return 1f;
        float p = _filter.Length > 0 ? 1f : el.Progress;
        if (depth == 0) p *= 1f - Ease(_mini);        // al minimizar, los hijos de los grupos se pliegan
        return p;
    }

    private static bool IsHeader(AccordionElement el, int depth) =>
        depth == 0 && (el.Style == AccordionElementStyle.Auto || el.Style == AccordionElementStyle.Group);

    private int RowHeight(AccordionElement el, int depth)
    {
        if (el.Style == AccordionElementStyle.Separator)
        {
            // 0 en el elemento = usar el valor del control; nunca menor que la línea
            int height = el.SeparatorHeight > 0 ? el.SeparatorHeight : _separatorHeight;
            int thickness = el.LineThickness > 0 ? el.LineThickness : _separatorThickness;
            return Px(Math.Max(height, thickness));
        }
        int baseH = IsHeader(el, depth) ? Px(_headerH) : Px(_itemH);
        int byIcon = Px(IconSz(el, depth) + 10);
        int byText = (int)Math.Ceiling(TextPt(el, depth) * 1.45f * DeviceDpi / 72f) + Px(8);
        return Math.Max(baseH, Math.Max(byIcon, byText));
    }

    // ============================================================
    //  Layout del árbol (virtualizado)
    // ============================================================
    private int ChildrenFullHeight(AccordionElement el, int depth, bool anc)
    {
        bool a = anc || (_filter.Length > 0 && TextHit(el));
        int s = 0;
        foreach (var c in el.Elements) s += NodeHeight(c, depth + 1, a);
        return s;
    }

    private int ChildrenVisibleHeight(AccordionElement el, int depth, bool anc)
    {
        if (el.Elements.Count == 0) return 0;
        float p = Eff(el, depth);
        if (p <= 0f) return 0;
        return (int)Math.Round(ChildrenFullHeight(el, depth, anc) * Ease(p));
    }

    private int NodeHeight(AccordionElement el, int depth, bool anc)
    {
        if (!Shown(el, anc)) return 0;
        return RowHeight(el, depth) + ChildrenVisibleHeight(el, depth, anc);
    }

    private int ComputeContentHeight()
    {
        int gap = Px(_gap), y = 0;
        foreach (var root in Roots)
        {
            int h = NodeHeight(root, 0, false);
            if (h > 0) y += h + (_flat ? 0 : gap);
        }
        return y;
    }

    private void BuildRows()
    {
        _rows.Clear();
        int w = ContentWidth, y = 0, gap = Px(_gap);
        var big = new Rectangle(0, 0, w, 1 << 28);
        foreach (var root in Roots)
        {
            int h = LayoutNode(root, 0, false, y, big, w);
            if (h > 0) y += h + (_flat ? 0 : gap);
        }
    }

    private int LayoutNode(AccordionElement el, int depth, bool anc, int y, Rectangle clip, int w)
    {
        if (!Shown(el, anc)) return 0;

        int rh = RowHeight(el, depth);
        int visKids = ChildrenVisibleHeight(el, depth, anc);
        int total = rh + visKids;

        int vTop = Math.Max(clip.Top, _scroll), vBot = Math.Min(clip.Bottom, _scroll + _vp.Height);
        if (y + total <= vTop || y >= vBot) return total;          // fuera de pantalla: no se genera nada

        var rb = new Rectangle(0, y, w, rh);
        RowKind kind = el.Style == AccordionElementStyle.Separator ? RowKind.Separator
                     : IsHeader(el, depth) ? RowKind.Header : RowKind.Item;
        if (rb.Bottom > vTop && rb.Top < vBot) _rows.Add(new Row(kind, rb, clip, el, depth));

        if (visKids > 0)
        {
            int full = ChildrenFullHeight(el, depth, anc);
            var body = new Rectangle(0, y + rh, w, visKids);
            var cclip = Rectangle.Intersect(clip, body);
            if (depth == 0 && !cclip.IsEmpty) _rows.Add(new Row(RowKind.Body, body, cclip, el, depth));

            bool a = anc || (_filter.Length > 0 && TextHit(el));
            int cy = y + rh - (full - visKids);                    // los hijos "se deslizan" al abrir/cerrar
            foreach (var c in el.Elements) cy += LayoutNode(c, depth + 1, a, cy, cclip, w);
        }
        return total;
    }

    // ============================================================
    //  Header: posición del buscador
    // ============================================================
    private void LayoutChrome()
    {
        if (_search == null) return;
        int minW = Px(_miniWidth);
        bool show = _showFilter && _showHeader && Width >= minW + Px(150);

        if (show)
        {
            int sh = Px(30);
            _searchRect = new Rectangle(minW, (_headerPx - sh) / 2, Math.Max(10, Width - minW - Px(12)), sh);
            int iconW = Px(28);
            int th = _search.PreferredHeight;
            _search.BackColor = _searchBack;
            _search.ForeColor = ForeColor;
            _search.SetBounds(_searchRect.X + iconW, _searchRect.Y + (_searchRect.Height - th) / 2,
                              Math.Max(10, _searchRect.Width - iconW - Px(8)), th);
        }
        if (_search.Visible != show) _search.Visible = show;
    }

    // ============================================================
    //  Animación (expansión de grupos + minimizado horizontal)
    // ============================================================
    private void StartAnimation()
    {
        if (_timer.Enabled) return;
        _clock.Restart();
        _lastTick = 0;
        _timer.Start();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        long now = _clock.ElapsedMilliseconds;
        float dt = Math.Min(now - _lastTick, 30);
        _lastTick = now;
        float step = _animMs <= 0 ? 1f : dt / _animMs;
        bool busy = false;

        foreach (var el in _anim)
        {
            el.Progress = el.Progress < el.Target
                ? Math.Min(el.Target, el.Progress + step)
                : Math.Max(el.Target, el.Progress - step);
            if (el.Progress != el.Target) busy = true;
        }
        _anim.RemoveWhere(el => el.Progress == el.Target);

        if (_mini != _miniTarget)
        {
            _mini = _mini < _miniTarget
                ? Math.Min(_miniTarget, _mini + step)
                : Math.Max(_miniTarget, _mini - step);
            ApplyMiniWidth();
            if (_mini != _miniTarget) busy = true;
            else EndLayoutFreeze();                  // terminó la animación de ancho: una sola relayout del contenedor
        }

        Rebuild();
        if (_ensure != null)
        {
            ApplyEnsureVisible();
            if (!_anim.Contains(_ensure)) _ensure = null;
        }
        if (!busy) _timer.Stop();
    }

    private void ApplyMiniWidth()
    {
        if (_flat) return;
        int target = (int)Math.Round(_normalWidth + (Px(_miniWidth) - _normalWidth) * Ease(_mini));
        if (target == Width) return;
        bool growing = target > Width;
        if (!growing) PushContent(target);
        _settingWidth = true;
        try
        {
            if (Dock == DockStyle.Right && _frozenParent != null) SetBounds(Right - target, Top, target, Height);
            else Width = target;
        }
        finally { _settingWidth = false; }
        if (growing) PushContent(target);
    }

    // Mientras se anima el ancho, el contenedor no recalcula el layout en cada cuadro (eso es lo que hace lento y
    // parpadeante un formulario con muchos controles en el área Fill). Se recalcula UNA vez al terminar.
    private void BeginLayoutFreeze()
    {
        if (_frozenParent != null || _flat || !_freezeLayout || DesignMode) return;
        var p = Parent;
        if (p == null) return;
        _frozenParent = p;
        _frozenIndex = p.Controls.GetChildIndex(this);
        p.SuspendLayout();
        if (Dock != DockStyle.Left) BringToFront();

        _pushed.Clear();
        _pushStartWidth = Width;
        // Al contraer, el contenido se ensancha UNA vez (crece hacia fuera de la pantalla, no se ve)
        int grow = _miniTarget == 1f ? Width - Px(_miniWidth) : 0;

        foreach (Control c in p.Controls)
        {
            if (c == this || !c.Visible || c.Dock == DockStyle.None || c.Dock == DockStyle.Right) continue;
            bool beside = Dock == DockStyle.Left ? c.Left >= Right
                        : Dock == DockStyle.Right && c.Right <= Left;
            if (!beside) continue;

            if (grow > 0 && c.Dock != DockStyle.Left) c.Width += grow;
            if (Dock == DockStyle.Left) _pushed.Add((c, c.Left));
        }
    }

    // Solo MUEVE el contenido (no lo redimensiona), que es mucho más barato
    private void PushContent(int width)
    {
        foreach (var (control, left) in _pushed)
            control.Left = left + (width - _pushStartWidth);
    }

    private void EndLayoutFreeze()
    {
        var p = _frozenParent;
        if (p == null) return;
        _frozenParent = null;
        _pushed.Clear();
        if (p.IsDisposed) return;
        if (!IsDisposed && p.Controls.Contains(this))
            p.Controls.SetChildIndex(this, Math.Min(_frozenIndex, p.Controls.Count - 1));   // restaura el orden de docking
        p.ResumeLayout(true);
    }

    // ============================================================
    //  Fuentes / ciclo de vida
    // ============================================================
    private void EnsureFonts()
    {
        if (_headerFont != null) return;
        float pt = Font.SizeInPoints;
        _headerFont = new Font(Font.FontFamily, pt * 1.2f, FontStyle.Regular, GraphicsUnit.Point);
        _itemFont = new Font(Font, FontStyle.Regular);
        _headerGlyphFont = new Font("Segoe MDL2 Assets", pt * 1.6f, GraphicsUnit.Point);
        _itemGlyphFont = new Font("Segoe MDL2 Assets", pt * 1.25f, GraphicsUnit.Point);
        _chevronFont = new Font("Segoe MDL2 Assets", pt * 0.8f, GraphicsUnit.Point);
    }

    private void ResetFonts()
    {
        _headerFont?.Dispose(); _itemFont?.Dispose(); _headerGlyphFont?.Dispose();
        _itemGlyphFont?.Dispose(); _chevronFont?.Dispose();
        _headerFont = _itemFont = _headerGlyphFont = _itemGlyphFont = _chevronFont = null;
        foreach (var f in _fontCache.Values) f.Dispose();
        _fontCache.Clear();
    }

    private Font GetFont(string family, float pt, FontStyle style = FontStyle.Regular)
    {
        pt = Math.Max(4f, (float)Math.Round(pt, 1));
        var key = (family, pt, style);
        if (!_fontCache.TryGetValue(key, out var f))
        {
            f = new Font(family, pt, style, GraphicsUnit.Point);
            _fontCache[key] = f;
        }
        return f;
    }

    // El tamaño del glifo sigue al tamaño del icono (28 px -> 16 pt)
    private Font GlyphFont(int size96) => GetFont("Segoe MDL2 Assets", size96 * 0.57f);

    private int IconSz(AccordionElement el, int depth) =>
        el.IconSize > 0 ? el.IconSize : IsHeader(el, depth) ? _groupIconSize : _itemIconSize;

    private float TextPt(AccordionElement el, int depth) =>
        el.TextSize > 0 ? el.TextSize
        : IsHeader(el, depth) ? (_groupFontSize > 0 ? _groupFontSize : Font.SizeInPoints * 1.2f)
        : (_itemFontSize > 0 ? _itemFontSize : Font.SizeInPoints);

    private Font TextFont(AccordionElement el, float pt, bool hot) =>
        GetFont(Font.FontFamily.Name, pt + (hot ? _hoverGrow : 0f), el.Bold ? FontStyle.Bold : FontStyle.Regular);

    // En el diseñador, un elemento sin texto muestra "(sin texto)" para que se pueda ver y seleccionar
    private string ShownText(AccordionElement el) => el.Text.Length > 0 ? el.Text : (DesignMode ? "(sin texto)" : "");

    private static Color Pick(Color custom, Color dflt, bool enabled) => enabled && !custom.IsEmpty ? custom : dflt;

    protected override void OnFontChanged(EventArgs e)
    {
        ResetFonts();
        base.OnFontChanged(e);
        Rebuild();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        ResetFonts();
        base.OnDpiChangedAfterParent(e);
        Rebuild();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (!_settingWidth && !_flat && _mini == 0f && _miniTarget == 0f) _normalWidth = Width;
        Rebuild();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            // Respaldo: si el control se está ELIMINANDO (no si solo se cierra o recarga el diseñador, que es
            // cuando Loading es true) y quedaron elementos vivos, se destruyen aquí.
            try
            {
                if (_designHost != null && !_designHost.Loading)
                {
                    DesignLog("Dispose: respaldo de limpieza de elementos");
                    DestroyOwnedElements();
                }
            }
            catch (Exception ex)
            {
                DesignLog("Dispose error: " + ex);
            }

            UnhookDesignOwnership();

            _timer.Dispose();
            _tip.Dispose();
            _drop?.Dispose();
            EndLayoutFreeze();
            UnhookSelection();
            ResetFonts();
        }

        base.Dispose(disposing);
    }

    // ============================================================
    //  Pintado
    // ============================================================
    private const TextFormatFlags TextFlags =
        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
        TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;

    private const TextFormatFlags TextFlagsNoEllipsis =
        TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
        TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;

    private const TextFormatFlags GlyphFlags =
        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
        TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.NoClipping;

    private static void Fill(Graphics g, Color c, Rectangle r)
    {
        using var br = new SolidBrush(c);
        g.FillRectangle(br, r);
    }

    // Imágenes (PNG con transparencia incluido): se ajustan al cuadro conservando la proporción
    private void DrawIcon(Graphics g, Image? img, string? glyph, int size96, Rectangle r, Color color)
    {
        if (img != null)
        {
            float k = Math.Min((float)r.Width / img.Width, (float)r.Height / img.Height);
            int w = Math.Max(1, (int)Math.Round(img.Width * k)), h = Math.Max(1, (int)Math.Round(img.Height * k));
            g.DrawImage(img, new Rectangle(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h));
        }
        else if (!string.IsNullOrEmpty(glyph))
            TextRenderer.DrawText(g, glyph, GlyphFont(size96), r, color, GlyphFlags);
    }

    private AccordionElement? SelectedForPaint => _flyoutOwner != null ? _flyoutOwner._selected : _selected;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Rebuild();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        try
        {
            PaintCore(e);
        }
        catch (Exception ex) when (DesignMode)
        {
            // En el diseñador, un error de pintado se muestra dentro del control en lugar de quedar en blanco
            e.Graphics.Clear(Color.White);
            TextRenderer.DrawText(e.Graphics, "AccordionControl (error de pintado):\n" + ex, Font,
                ClientRectangle, Color.Firebrick, TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.Top);
        }
    }

    private void PaintCore(PaintEventArgs e)
    {
        EnsureFonts();
        if (DesignMode)
        {
            EnsureSelectionHook();
            EnsureDesignOwnershipHook();
        }
        int expectedBar = DesignMode && !_flat && _designToolbar ? Px(54) : 0;
        if (_vp.Width != Width || _footerTop + _footerPx != Height || _designBarH != expectedBar)
            RebuildCore();   // layout perezoso (también reserva la barra de diseño en cuanto se sabe que estamos en el diseñador)

        var g = e.Graphics;
        g.Clear(BackColor);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        if (DesignMode && !_flat && Roots.Count == 0 && _vp.Height > Px(60))
        {
            var hint = new Rectangle(_vp.X + Px(12), _vp.Y + Px(12), _vp.Width - Px(24), Px(110));
            TextRenderer.DrawText(g,
                ActivePage != null
                    ? "Esta pestaña no tiene elementos.\nAgrégalos en la propiedad  Elements  de la pestaña\nseleccionada (ventana Propiedades)."
                    : "Sin elementos.\nAgrega grupos en la propiedad  Elements  (ventana Propiedades)\ny pestañas / botones en  FooterElements.",
                _itemFont!, hint, Color.Silver, TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.Top);
        }

        if (_vp.Height > 0)
        {
            g.SetClip(_vp);
            PaintRows(g);
            g.ResetClip();
            if (NeedsScroll) PaintThumb(g);
        }

        if (!_flat)
        {
            if (_headerPx > 0) PaintHeader(g);
            PaintFooter(g);
            if (DesignMode) PaintDesignBar(g);
        }
        else
        {
            using var pen = new Pen(Color.FromArgb(95, 98, 112));
            g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }

#if ACCORDION_DEBUG
        if (DesignMode && !_flat)
        {
            var box = new Rectangle(0, Math.Max(_headerPx, _vp.Bottom - Px(70)), Width, Px(70));
            Fill(g, Color.FromArgb(220, 0, 0, 0), box);
            TextRenderer.DrawText(g,
                $"DIAGNÓSTICO  GetHitTest={_dbgHitTests}  MouseDown={_dbgDowns}  ClicDetectado={_dbgPoll}\n{_dbgLast}",
                _itemFont!, box, Color.Yellow, TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.Top);
        }
#endif
    }

    private void PaintRows(Graphics g)
    {
        int dy = _vp.Y - _scroll;
        int pad = (Px(_miniWidth) - Px(28)) / 2;       // el icono queda centrado cuando está minimizado
        bool mini = _mini > 0f;
        var tf = mini ? TextFlagsNoEllipsis : TextFlags;

        foreach (var r in _rows)
        {
            var b = r.Bounds; b.Offset(0, dy);
            var clip = r.Clip; clip.Offset(0, dy); clip.Intersect(_vp);
            if (clip.IsEmpty) continue;
            g.SetClip(clip);

            var el = r.Element;
            Color fore = el.Enabled ? ForeColor : _disabled;

            switch (r.Kind)
            {
                case RowKind.Body:
                    Fill(g, _itemBack, clip);
                    break;

                case RowKind.Separator:
                    {
                        // 1) Fondo: solo la franja del separador (el del elemento manda sobre el global)
                        Color band = el.BackColor.IsEmpty ? _separatorBack : el.BackColor;
                        if (!band.IsEmpty) Fill(g, band, b);

                        // 2) Línea central
                        Color line = el.LineColor.IsEmpty ? _separatorLine : el.LineColor;
                        int thick = Px(el.LineThickness > 0 ? el.LineThickness : _separatorThickness);
                        Fill(g, line, new Rectangle(b.X + pad, b.Y + b.Height / 2 - thick / 2, Math.Max(0, b.Width - pad * 2), thick));
                    }
                    break;

                case RowKind.Header:
                    {
                        bool hot = _hotKind == HitKind.Row && _hotElement == el;
                        Color back = hot ? (!el.HoverBackColor.IsEmpty ? el.HoverBackColor : _headerHover)
                                         : (!el.BackColor.IsEmpty ? el.BackColor : _headerBack);
                        Fill(g, back, b);

                        Color tcolor = Pick(el.TextColor, fore, el.Enabled);
                        Color icolor = Pick(el.IconColor, tcolor, el.Enabled);

                        int isz96 = IconSz(el, r.Depth);
                        int isz = Px(isz96);
                        int hpad = (Px(_miniWidth) - isz) / 2;       // centrado cuando está minimizado
                        var ir = new Rectangle(b.X + hpad, b.Y + (b.Height - isz) / 2, isz, isz);
                        DrawIcon(g, el.Image, el.Glyph, isz96, ir, icolor);

                        int right = b.Right;
                        if (!_flat && !mini && el.Elements.Count > 0)
                        {
                            var cr = new Rectangle(right - Px(36), b.Y, Px(24), b.Height);
                            bool open = el.Expanded || _filter.Length > 0;
                            TextRenderer.DrawText(g, open ? "\uE70E" : "\uE70D", _chevronFont!, cr, tcolor, GlyphFlags);
                            right = cr.Left;
                        }
                        var tr = new Rectangle(ir.Right + Px(10), b.Y, right - ir.Right - Px(14), b.Height);
                        if (tr.Width > 4) TextRenderer.DrawText(g, ShownText(el), TextFont(el, TextPt(el, r.Depth), hot), tr, tcolor, tf);
                        if (el == _designSelected) DrawDesignOutline(g, b);
                        break;
                    }

                case RowKind.Item:
                    {
                        bool caption = _flat && el.Elements.Count > 0;       // sub-grupo dentro de un flyout
                        bool sel = !caption && el == SelectedForPaint;
                        bool hot = !caption && _hotKind == HitKind.Row && _hotElement == el;

                        if (sel) Fill(g, _itemSelected, b);
                        else if (hot) Fill(g, !el.HoverBackColor.IsEmpty ? el.HoverBackColor : _itemHover, b);
                        else if (!el.BackColor.IsEmpty) Fill(g, el.BackColor, b);
                        if (sel) Fill(g, _accent, new Rectangle(b.X, b.Y, Px(3), b.Height));

                        Color tcolor = caption ? Color.FromArgb(175, 178, 190) : Pick(el.TextColor, fore, el.Enabled);
                        Color icolor = Pick(el.IconColor, tcolor, el.Enabled);

                        int isz96 = IconSz(el, r.Depth);
                        int isz = Px(isz96);
                        int x = b.X + (Px(_miniWidth) - isz) / 2 + Px(4) + Math.Max(0, r.Depth - 1) * Px(18);
                        var ir = new Rectangle(x, b.Y + (b.Height - isz) / 2, isz, isz);
                        DrawIcon(g, el.Image, el.Glyph, isz96, ir, icolor);

                        int right = b.Right;
                        if (!_flat && !mini && el.Elements.Count > 0)
                        {
                            var cr = new Rectangle(right - Px(34), b.Y, Px(22), b.Height);
                            bool open = el.Expanded || _filter.Length > 0;
                            TextRenderer.DrawText(g, open ? "\uE70E" : "\uE70D", _chevronFont!, cr, tcolor, GlyphFlags);
                            right = cr.Left;
                        }
                        var tr = new Rectangle(ir.Right + Px(12), b.Y, right - ir.Right - Px(16), b.Height);
                        if (tr.Width > 4) TextRenderer.DrawText(g, ShownText(el), TextFont(el, TextPt(el, r.Depth), hot), tr, tcolor, tf);
                        if (el == _designSelected) DrawDesignOutline(g, b);
                        break;
                    }
            }
        }
        g.SetClip(_vp);
    }

    private void PaintHeader(Graphics g)
    {
        Fill(g, _headerPanel, new Rectangle(0, 0, Width, _headerPx));

        int minW = Px(_miniWidth);
        var hb = new Rectangle(0, 0, minW, _headerPx);
        if (_hotKind == HitKind.Hamburger) Fill(g, Color.FromArgb(40, 255, 255, 255), hb);

        int lw = Px(20), lh = Math.Max(2, Px(2)), gap = Px(6);
        int x = (minW - lw) / 2, y0 = (_headerPx - (3 * lh + 2 * gap)) / 2;
        for (int i = 0; i < 3; i++) Fill(g, ForeColor, new Rectangle(x, y0 + i * (lh + gap), lw, lh));

        if (_search is { Visible: true })
        {
            Fill(g, _searchBack, _searchRect);
            TextRenderer.DrawText(g, "\uE721", _itemGlyphFont!,
                new Rectangle(_searchRect.X, _searchRect.Y, Px(28), _searchRect.Height), Color.Silver, GlyphFlags);
        }
    }

    private void PaintFooter(Graphics g)
    {
        int n = _footerVisible.Count;
        if (n == 0) return;

        Fill(g, _footerBack, new Rectangle(0, _footerTop, Width, Height - _footerTop));
        bool design = DesignMode;

        for (int i = 0; i < n; i++)
        {
            var el = _footerVisible[i];
            var r = FooterButtonRect(i, n);
            bool hotBtn = _hotKind == HitKind.Footer && _hotElement == el;
            Color fore = Pick(el.TextColor, ForeColor, el.Enabled);
            if (!el.Enabled) fore = _disabled;
            Color icol = Pick(el.IconColor, fore, el.Enabled);

            if (!el.BackColor.IsEmpty) Fill(g, el.BackColor, r);
            if (el == ActivePage) Fill(g, _footerSelected, r);
            else if (hotBtn) Fill(g, !el.HoverBackColor.IsEmpty ? el.HoverBackColor : Color.FromArgb(40, 255, 255, 255), r);

            // En el diseñador se dibuja el contorno de cada botón para poder verlos y apuntarlos
            if (design)
            {
                using var pen = new Pen(Color.FromArgb(90, 255, 255, 255));
                g.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
            }

            if (el.Image != null || !string.IsNullOrEmpty(el.Glyph))
            {
                int sz96 = el.IconSize > 0 ? el.IconSize : _footerIconSize;
                int sz = Px(sz96);
                var ir = new Rectangle(r.X + (r.Width - sz) / 2, r.Y + (r.Height - sz) / 2, sz, sz);
                DrawIcon(g, el.Image, el.Glyph, sz96, ir, icol);
            }
            else if (ShownText(el).Length > 0)
            {
                // Sin icono: se dibuja el texto (o su inicial cuando está minimizado)
                string txt = ShownText(el);
                string label = _mini > 0.5f ? char.ToUpperInvariant(txt[0]).ToString() : txt;
                var tr = Rectangle.Inflate(r, -Px(4), 0);
                if (tr.Width > 4)
                    TextRenderer.DrawText(g, label,
                        TextFont(el, el.TextSize > 0 ? el.TextSize : (_itemFontSize > 0 ? _itemFontSize : Font.SizeInPoints), hotBtn),
                        tr, fore,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                        TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                        TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            }

            if (el == _designSelected) DrawDesignOutline(g, r);
        }
    }

    // Los botones del footer interpolan entre fila horizontal (normal) y columna vertical (minimizado)
    private Rectangle FooterButtonRect(int i, int n)
    {
        float m = Ease(_mini);
        int hH = Px(_footerH), vH = Px(_footerItemH);
        float w0 = (float)Width / n;
        float x = i * w0 * (1f - m);
        float w = w0 + (Width - w0) * m;
        float y = i * vH * m;
        float h = hH + (vH - hH) * m;
        return new Rectangle((int)Math.Round(x), _footerTop + (int)Math.Round(y), (int)Math.Round(w), (int)Math.Round(h));
    }

    // ============================================================
    //  Scroll propio (barra fina superpuesta)
    // ============================================================
    private Rectangle ThumbRect()
    {
        int h = _vp.Height;
        int thumbH = Math.Max(Px(28), (int)((long)h * h / Math.Max(1, _contentHeight)));
        int max = MaxScroll;
        int y = max == 0 ? 0 : (int)((long)(h - thumbH) * _scroll / max);
        return new Rectangle(Width - Px(10), _vp.Y + y, Px(8), thumbH);
    }

    private bool ThumbHit(Point p)
    {
        if (!NeedsScroll) return false;
        var t = ThumbRect();
        t.Inflate(Px(4), 0);
        return t.Contains(p);
    }

    private void PaintThumb(Graphics g)
    {
        Fill(g, Color.FromArgb(28, 255, 255, 255), new Rectangle(Width - Px(10), _vp.Y, Px(8), _vp.Height));   // carril
        using var br = new SolidBrush(Color.FromArgb(_thumbHot || _dragThumb ? 190 : 120, 255, 255, 255));
        g.FillRectangle(br, ThumbRect());
    }

    private void SetScroll(int v)
    {
        v = Math.Clamp(v, 0, MaxScroll);
        if (v == _scroll) return;
        _scroll = v;
        BuildRows();
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (NeedsScroll) SetScroll(_scroll - e.Delta * Px(48) / 120);
    }

    // ============================================================
    //  Mouse
    // ============================================================
    private Hit HitTest(Point p)
    {
        if (!ClientRectangle.Contains(p)) return default;

        if (!_flat && _headerPx > 0 && p.Y < _headerPx)
        {
            int minW = Px(_miniWidth);
            return p.X < minW ? new Hit(HitKind.Hamburger, null, new Rectangle(0, 0, minW, _headerPx), 0) : default;
        }

        int n = _footerVisible.Count;
        if (n > 0 && p.Y >= _footerTop)
        {
            for (int i = 0; i < n; i++)
            {
                var r = FooterButtonRect(i, n);
                if (r.Contains(p)) return new Hit(HitKind.Footer, _footerVisible[i], r, 0);
            }
            return default;
        }

        if (!_vp.Contains(p)) return default;
        var pt = new Point(p.X, p.Y - _vp.Y + _scroll);
        foreach (var r in _rows)
        {
            if (r.Kind == RowKind.Body || r.Kind == RowKind.Separator) continue;
            if (!r.Bounds.Contains(pt) || !r.Clip.Contains(pt)) continue;
            var rect = r.Bounds; rect.Offset(0, _vp.Y - _scroll);
            return new Hit(HitKind.Row, r.Element, rect, r.Depth);
        }
        return default;
    }

    private void SetHot(HitKind kind, AccordionElement? el, bool thumb)
    {
        if (kind == _hotKind && el == _hotElement && thumb == _thumbHot) return;
        _hotKind = kind; _hotElement = el; _thumbHot = thumb;
        Invalidate();

        string? tip = null;
        if (!_flat && el != null && (kind == HitKind.Footer || (kind == HitKind.Row && _miniTarget == 1f))) tip = el.Text;
        _tip.SetToolTip(this, tip);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        // Para que la rueda funcione sin hacer clic (salvo que se esté escribiendo en un TextBox)
        if (!_flat && !DesignMode && !Focused && FindForm()?.ActiveControl is not TextBoxBase) Focus();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (_dragThumb)
        {
            int track = _vp.Height - ThumbRect().Height;
            if (track > 0) SetScroll(_dragStartScroll + (int)((long)(e.Y - _dragStartY) * MaxScroll / track));
            return;
        }

        bool th = ThumbHit(e.Location);
        var hit = th ? default : HitTest(e.Location);
        SetHot(hit.Kind, hit.Element, th);
        Cursor = hit.Kind != HitKind.None && (hit.Element?.Enabled ?? true) ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        SetHot(HitKind.None, null, false);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (DesignMode)
        {
#if ACCORDION_DEBUG
            _dbgDowns++;
            _dbgLast = "MouseDown recibido, sin elemento bajo el puntero";
#endif
            DesignSelectAt(e.Location);
#if ACCORDION_DEBUG
            Invalidate();
#endif
            return;
        }
        if (e.Button == MouseButtons.Left && ThumbHit(e.Location))
        {
            _dragThumb = true; _dragStartY = e.Y; _dragStartScroll = _scroll;
            Capture = true;
            Invalidate();
        }
        else if (e.Button == MouseButtons.Left && NeedsScroll && _vp.Contains(e.Location) && e.X >= Width - Px(12))
        {
            SetScroll(_scroll + (e.Y < ThumbRect().Top ? -_vp.Height : _vp.Height));
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_dragThumb) { _dragThumb = false; Capture = false; Invalidate(); }
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (DesignMode || e.Button != MouseButtons.Left) return;

        var hit = HitTest(e.Location);
        switch (hit.Kind)
        {
            case HitKind.Hamburger:
                ToggleMinimized();
                break;

            case HitKind.Footer:
                if (hit.Element is { Enabled: true } f)
                {
                    if (f.FooterMode == AccordionFooterMode.Flyout && f.Elements.Count > 0)
                        ShowFlyout(f, hit.Rect, footer: true, above: _mini < 0.5f);
                    else Activate(f, footer: true);
                }
                break;

            case HitKind.Row:
                if (hit.Element is { Enabled: true } el) HandleRowClick(el, hit);
                break;
        }
    }

    private void HandleRowClick(AccordionElement el, Hit hit)
    {
        if (_flat)
        {
            // dentro de un flyout: solo los elementos finales ejecutan acción
            if (el.Elements.Count == 0)
            {
                var owner = _flyoutOwner!;
                owner.CloseFlyout();
                owner.Activate(el, _flyoutFooter);
            }
            return;
        }

        bool miniMode = _miniTarget == 1f;
        if (el.Elements.Count > 0)
        {
            if (miniMode) ShowFlyout(el, hit.Rect, footer: false, above: false);
            else SetExpanded(el, !el.Expanded);
            return;
        }
        Activate(el, footer: false);
    }

    private void Activate(AccordionElement el, bool footer)
    {
        if (!el.Enabled) return;
        bool pageChanged = false;
        if (footer)
        {
            // Solo los elementos raíz del footer (no los hijos de un flyout) cambian de pestaña
            if (el.OwnerCollection == _footerElements && el.FooterMode == AccordionFooterMode.Page && el != ActivePage)
            {
                _selectedFooter = el;
                _scroll = 0;
                Rebuild();
                pageChanged = true;
            }
        }
        else _selected = el;

        Invalidate();
        if (pageChanged) SelectedPageChanged?.Invoke(this, EventArgs.Empty);
        el.RaiseClick();
        (footer ? FooterElementClick : ElementClick)?.Invoke(this, new AccordionElementEventArgs(el));
    }

    // ============================================================
    //  Flyout (panel flotante estilo menú, para el modo minimizado)
    // ============================================================
    private void ShowFlyout(AccordionElement el, Rectangle anchor, bool footer, bool above)
    {
        CloseFlyout();

        var fly = new AccordionControl(this, el, footer);
        int w = Px(_flyoutW);
        fly.Size = new Size(w, 10);
        fly.Rebuild();
        int h = Math.Max(1, Math.Min(fly._contentHeight, Px(_flyoutMaxH)));
        fly.Size = new Size(w, h);

        var host = new ToolStripControlHost(fly)
        {
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            AutoSize = false,
            Size = fly.Size
        };
        var dd = new ToolStripDropDown { Padding = Padding.Empty, DropShadowEnabled = true, AutoClose = true };
        dd.Items.Add(host);

        Point pt = above
            ? PointToScreen(new Point(anchor.Left, anchor.Top - h))
            : PointToScreen(new Point(Width, anchor.Top));
        var wa = Screen.FromControl(this).WorkingArea;
        pt.X = Math.Clamp(pt.X, wa.Left, Math.Max(wa.Left, wa.Right - w));
        pt.Y = Math.Clamp(pt.Y, wa.Top, Math.Max(wa.Top, wa.Bottom - h));

        _drop = dd;
        dd.Closed += (_, _) =>
        {
            if (_drop == dd) _drop = null;
            if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(dd.Dispose));
            else dd.Dispose();
        };
        dd.Show(pt);
    }
}