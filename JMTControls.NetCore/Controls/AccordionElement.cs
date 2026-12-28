using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Drawing;

namespace JMTControls.NetCore.Controls;

/// <summary>
/// El diseñador de Visual Studio para .NET (fuera de proceso) corre sobre .NET Framework, por eso los
/// editores integrados se declaran por NOMBRE de tipo .NET Framework y no con typeof(...).
/// </summary>
internal static class DesignerTypes
{
    public const string CollectionEditor =
        "System.ComponentModel.Design.CollectionEditor, System.Design, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b03f5f7f11d50a3a";
    public const string UITypeEditor =
        "System.Drawing.Design.UITypeEditor, System.Drawing, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b03f5f7f11d50a3a";
}

/// <summary>
/// Auto: en el nivel raíz se dibuja como grupo (cabecera); en niveles internos como ítem.
/// </summary>
public enum AccordionElementStyle { Auto, Group, Item, Separator }

/// <summary>Comportamiento de un elemento del footer.</summary>
public enum AccordionFooterMode
{
    /// <summary>Pestaña: al seleccionarla, el contenido del acordeón pasa a ser su colección Elements.</summary>
    Page,
    /// <summary>Botón simple: solo dispara los eventos de clic.</summary>
    Button,
    /// <summary>Abre un panel flotante (menú) con sus Elements.</summary>
    Flyout
}

public sealed class AccordionElementEventArgs : EventArgs
{
    public AccordionElementEventArgs(AccordionElement element) => Element = element;
    public AccordionElement Element { get; }
}

/// <summary>
/// Un grupo, ítem o sub-ítem del acordeón. Es un Component para que el diseñador de
/// Visual Studio lo cree como campo del formulario (podrás usar accordionElement1 en tu código)
/// y para que aparezca en la bandeja de componentes con su evento Click.
/// </summary>
[DefaultEvent("Click")]
[DefaultProperty("Text")]
[ToolboxItem(false)]
// Los elementos NO aparecen en la bandeja de componentes (siguen siendo campos del formulario y se pueden
// seleccionar con clic en el control o desde el combo de Propiedades).
// Para verlos en la bandeja, y poder crear su evento Click con doble clic sobre su icono, agrega la constante
// ACCORDION_SHOW_TRAY en el .csproj (<DefineConstants>$(DefineConstants);ACCORDION_SHOW_TRAY</DefineConstants>).
#if !ACCORDION_SHOW_TRAY
[DesignTimeVisible(false)]
#endif
public class AccordionElement : Component
{
    private string _text = "";
    private string? _glyph;
    private Image? _image;
    private AccordionElementStyle _style = AccordionElementStyle.Auto;
    private bool _visible = true, _enabled = true;
    private int _iconSize;
    private float _textSize;
    private bool _bold;
    private Color _backColor = Color.Empty, _hoverBackColor = Color.Empty, _textColor = Color.Empty, _iconColor = Color.Empty;
    private Color _lineColor = Color.Empty;                 // separador
    private int _lineThickness, _separatorHeight;           // separador
    private AccordionFooterMode _footerMode = AccordionFooterMode.Page;

    private AccordionControl? _host;                 // solo se asigna a elementos raíz
    internal AccordionElementCollection? OwnerCollection;
    internal AccordionElement? Parent;
    internal float Progress, Target;                 // animación de expansión (0..1)

    public AccordionElement()
    {
        Elements = new AccordionElementCollection(null, this);
    }

    public AccordionElement(string text, string? glyph = null, Image? image = null, object? tag = null) : this()
    {
        _text = text; _glyph = glyph; _image = image; Tag = tag;
    }

    // ---------- Propiedades visibles en el diseñador ----------

    private string _name = "";

    [Browsable(false), DefaultValue("")]
    public string Name { get => Site?.Name ?? _name; set => _name = value ?? ""; }

    [Category("Accordion"), DefaultValue(""), Description("Texto del elemento.")]
    public string Text { get => _text; set { if (_text != value) { _text = value; Changed(); } } }

    [Category("Accordion"), DefaultValue(null),
     Description("Icono de Segoe MDL2 Assets. Acepta caracteres Unicode o secuencias \\uXXXX.")]
    public string? Glyph
    {
        get => _glyph;
        set
        {
            string? normalized = NormalizeGlyph(value);

            if (_glyph != normalized)
            {
                _glyph = normalized;
                Changed();
            }
        }
    }

    private static string? NormalizeGlyph(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return value;

        // Convierte secuencias como \uE7BF en su carácter Unicode.
        return System.Text.RegularExpressions.Regex.Replace(
            value,
            @"\\u([0-9a-fA-F]{4})",
            match => ((char)Convert.ToInt32(match.Groups[1].Value, 16)).ToString()
        );
    }

    [Category("Accordion"), DefaultValue(null), Description("Imagen del icono (PNG recomendado, 48 px).")]
    public Image? Image { get => _image; set { if (_image != value) { _image = value; Changed(); } } }

    [Category("Accordion"), DefaultValue(AccordionElementStyle.Auto)]
    public AccordionElementStyle Style { get => _style; set { if (_style != value) { _style = value; Changed(); } } }

    // ---------- Apariencia por elemento (vacío / 0 = usa el valor general del control) ----------

    [Category("Accordion Apariencia"), DefaultValue(0)]
    [Description("Tamaño del icono en píxeles (a 96 DPI). 0 = el valor general del control.")]
    public int IconSize { get => _iconSize; set { if (_iconSize != value) { _iconSize = Math.Max(0, value); Changed(); } } }

    [Category("Accordion Apariencia"), DefaultValue(0f)]
    [Description("Tamaño del texto en puntos. 0 = el valor general del control.")]
    public float TextSize { get => _textSize; set { if (_textSize != value) { _textSize = Math.Max(0f, value); Changed(); } } }

    [Category("Accordion Apariencia"), DefaultValue(false)]
    public bool Bold { get => _bold; set { if (_bold != value) { _bold = value; Changed(); } } }

    [Category("Accordion Apariencia"), DefaultValue(typeof(Color), "")]
    [Description("Color de fondo de la fila / botón. Vacío = el color general del control.")]
    public Color BackColor { get => _backColor; set { if (_backColor != value) { _backColor = value; Changed(); } } }

    [Category("Accordion Apariencia"), DefaultValue(typeof(Color), "")]
    [Description("Color de fondo al pasar el mouse. Vacío = el color general del control.")]
    public Color HoverBackColor { get => _hoverBackColor; set { if (_hoverBackColor != value) { _hoverBackColor = value; Changed(); } } }

    [Category("Accordion Apariencia"), DefaultValue(typeof(Color), "")]
    [Description("Color del texto. Vacío = el color general del control.")]
    public Color TextColor { get => _textColor; set { if (_textColor != value) { _textColor = value; Changed(); } } }

    [Category("Accordion Apariencia"), DefaultValue(typeof(Color), "")]
    [Description("Color del icono (solo glifos; las imágenes se dibujan con sus propios colores). Vacío = igual al texto.")]
    public Color IconColor { get => _iconColor; set { if (_iconColor != value) { _iconColor = value; Changed(); } } }

    // ---------- Separador (solo se usa con Style = Separator) ----------

    [Category("Accordion Separador"), DefaultValue(typeof(Color), "")]
    [Description("Color de la línea. Vacío = SeparatorLineColor del control.")]
    public Color LineColor { get => _lineColor; set { if (_lineColor != value) { _lineColor = value; Changed(); } } }

    [Category("Accordion Separador"), DefaultValue(0)]
    [Description("Grosor de la línea en píxeles. 0 = SeparatorLineThickness del control.")]
    public int LineThickness { get => _lineThickness; set { if (_lineThickness != value) { _lineThickness = Math.Max(0, value); Changed(); } } }

    [Category("Accordion Separador"), DefaultValue(0)]
    [Description("Alto de la franja en píxeles. 0 = SeparatorHeight del control.")]
    public int SeparatorHeight { get => _separatorHeight; set { if (_separatorHeight != value) { _separatorHeight = Math.Max(0, value); Changed(); } } }

    [Category("Accordion"), DefaultValue(AccordionFooterMode.Page)]
    [Description("Solo para elementos del footer. Page: es una pestaña cuyo contenido es su colección Elements. " +
                 "Button: botón simple. Flyout: abre un menú flotante con sus Elements.")]
    public AccordionFooterMode FooterMode { get => _footerMode; set { if (_footerMode != value) { _footerMode = value; Changed(); } } }

    [Category("Accordion"), DefaultValue(true)]
    public bool Visible { get => _visible; set { if (_visible != value) { _visible = value; Changed(); } } }

    [Category("Accordion"), DefaultValue(true)]
    public bool Enabled { get => _enabled; set { if (_enabled != value) { _enabled = value; Changed(); } } }

    [Category("Accordion"), DefaultValue(false), Description("Estado inicial / actual de expansión.")]
    public bool Expanded
    {
        get => Target > 0.5f;
        set
        {
            var host = Host;
            if (host != null) host.SetExpanded(this, value);
            else Target = Progress = value ? 1f : 0f;
        }
    }

    [Category("Data"), DefaultValue(null), TypeConverter(typeof(StringConverter)), Bindable(true)]
    [Description("Dato libre para identificar el elemento en el evento ElementClick (ej: \"pedidos\").")]
    public object? Tag { get; set; }

    [Category("Accordion"), Description("Sub-elementos (ítems o sub-ítems).")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
    [Editor(DesignerTypes.CollectionEditor, DesignerTypes.UITypeEditor)]
    public AccordionElementCollection Elements { get; }

    // ---------- Eventos ----------

    [Category("Action"), Description("Se produce al hacer clic en un elemento sin hijos (ítem final).")]
    public event EventHandler? Click;

    // ---------- Internos ----------

    internal AccordionControl? Host => _host ?? Parent?.Host;
    internal bool IsAttached => OwnerCollection != null;

    internal void Attach(AccordionControl? host, AccordionElement? parent, AccordionElementCollection? owner)
    {
        _host = host; Parent = parent; OwnerCollection = owner;
    }

    internal void RaiseClick() => Click?.Invoke(this, EventArgs.Empty);
    private void Changed() => Host?.Rebuild();

    public override string ToString() => string.IsNullOrEmpty(_text) ? "(elemento)" : _text;
}

public sealed class AccordionElementCollection : Collection<AccordionElement>
{
    private readonly AccordionControl? _host;
    private readonly AccordionElement? _parent;

    internal AccordionElementCollection(AccordionControl? host, AccordionElement? parent)
    {
        _host = host; _parent = parent;
    }

    /// <summary>Crea y agrega un elemento nuevo. Devuelve el elemento creado.</summary>
    public AccordionElement AddNew(string text, string? glyph = null, Image? image = null,
                                   object? tag = null, EventHandler? click = null)
    {
        var el = new AccordionElement(text, glyph, image, tag);
        if (click != null) el.Click += click;
        Add(el);
        return el;
    }

    // Lo usa el serializador del diseñador
    public void AddRange(params AccordionElement[] items)
    {
        foreach (var i in items) Add(i);
    }

    protected override void InsertItem(int index, AccordionElement item)
    {
        Claim(item);
        base.InsertItem(index, item);
        Changed();
    }

    protected override void SetItem(int index, AccordionElement item)
    {
        Release(this[index]);
        Claim(item);
        base.SetItem(index, item);
        Changed();
    }

    protected override void RemoveItem(int index)
    {
        Release(this[index]);
        base.RemoveItem(index);
        Changed();
    }

    protected override void ClearItems()
    {
        foreach (var i in this) Release(i);
        base.ClearItems();
        Changed();
    }

    private void Claim(AccordionElement item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.OwnerCollection != null && item.OwnerCollection != this)
            throw new InvalidOperationException("El elemento ya pertenece a otra colección.");
        for (var p = _parent; p != null; p = p.Parent)
            if (p == item) throw new InvalidOperationException("Un elemento no puede contenerse a sí mismo.");
        item.Attach(_host, _parent, this);
    }

    private static void Release(AccordionElement item) => item.Attach(null, null, null);

    private void Changed() => (_host ?? _parent?.Host)?.Rebuild();
}
