#if DESIGNER_SDK
#nullable enable
using Microsoft.DotNet.DesignTools.Designers;
using Microsoft.DotNet.DesignTools.Designers.Actions;
using System;
using System.ComponentModel;
using System.ComponentModel.Design;

namespace JMTControls.NetCore.Controls;

public class JMTRadioGroupDesigner : ControlDesigner
{
    private DesignerActionListCollection? _actions;

    public override DesignerActionListCollection ActionLists
    {
        get
        {
            if (_actions == null)
            {
                _actions = new DesignerActionListCollection();
                _actions.Add(new JMTRadioGroupActionList((JMTRadioGroup)Component));
            }
            return _actions;
        }
    }
}

public class JMTRadioGroupActionList : DesignerActionList
{
    private readonly JMTRadioGroup _control;

    public JMTRadioGroupActionList(JMTRadioGroup control) : base(control) => _control = control;

    public RadioSelectionMode SelectionMode { get => _control.SelectionMode; set => Set(nameof(SelectionMode), value); }
    public RadioItemsLayout ItemsLayout { get => _control.ItemsLayout; set => Set(nameof(ItemsLayout), value); }
    public int Columns { get => _control.Columns; set => Set(nameof(Columns), value); }

    public void AddOption() => ChangeItems(() =>
    {
        int n = _control.Items.Count + 1;
        _control.Items.Add(n.ToString(), "Opción " + n);
    });

    public void RemoveLastOption() => ChangeItems(() =>
    {
        if (_control.Items.Count > 0) _control.Items.RemoveAt(_control.Items.Count - 1);
    });

    public override DesignerActionItemCollection GetSortedActionItems()
    {
        var list = new DesignerActionItemCollection();
        list.Add(new DesignerActionPropertyItem(nameof(SelectionMode), "Tipo de selección"));
        list.Add(new DesignerActionPropertyItem(nameof(ItemsLayout), "Distribución"));
        list.Add(new DesignerActionPropertyItem(nameof(Columns), "Columnas"));
        list.Add(new DesignerActionMethodItem(this, nameof(AddOption), "Agregar opción", true));
        list.Add(new DesignerActionMethodItem(this, nameof(RemoveLastOption), "Quitar última opción", true));
        return list;
    }

    private void Set(string name, object value) =>
        TypeDescriptor.GetProperties(_control)[name]!.SetValue(_control, value);

    // Avisa al diseñador para que el cambio se guarde en InitializeComponent
    private void ChangeItems(Action change)
    {
        var property = TypeDescriptor.GetProperties(_control)[nameof(JMTRadioGroup.Items)];
        var service = GetService(typeof(IComponentChangeService)) as IComponentChangeService;
        service?.OnComponentChanging(_control, property);
        change();
        service?.OnComponentChanged(_control, property, null, null);
    }
}
#endif