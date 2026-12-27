using System;
using System.ComponentModel;
using System.Windows.Forms;

namespace JMTControls.NetCore.TabControlGRD
{
    public class TabPageChangingEventArgs : CancelEventArgs
    {
        public TabPageChangingEventArgs(JMTabPage? prevPage, JMTabPage? page)
        {
            PrevPage = prevPage;
            Page = page;
        }

        public JMTabPage? PrevPage { get; }
        public JMTabPage? Page { get; }
    }

    public class TabPageChangedEventArgs : EventArgs
    {
        public TabPageChangedEventArgs(JMTabPage? prevPage, JMTabPage? page)
        {
            PrevPage = prevPage;
            Page = page;
        }

        public JMTabPage? PrevPage { get; }
        public JMTabPage? Page { get; }
    }

    public partial class JMTabControl
    {
        private JMTabPage? _prevPage;

        [Category("Behavior")]
        [Description("Antes de cambiar de página. Se puede cancelar.")]
        public event EventHandler<TabPageChangingEventArgs>? SelectedPageChanging;

        [Category("Behavior")]
        [Description("Después de cambiar de página.")]
        public event EventHandler<TabPageChangedEventArgs>? SelectedPageChanged;

        // 1) La página actual todavía es la anterior
        protected override void OnDeselecting(TabControlCancelEventArgs e)
        {
            _prevPage = e.TabPage as JMTabPage;
            base.OnDeselecting(e);
        }

        // 2) Ya se conoce la página destino y aún se puede cancelar
        protected override void OnSelecting(TabControlCancelEventArgs e)
        {
            base.OnSelecting(e);

            if (e.Cancel)
                return;

            var args = new TabPageChangingEventArgs(_prevPage, e.TabPage as JMTabPage);
            SelectedPageChanging?.Invoke(this, args);
            e.Cancel = args.Cancel;
        }

        // 3) El cambio se confirmó
        protected override void OnSelected(TabControlEventArgs e)
        {
            base.OnSelected(e);
            SelectedPageChanged?.Invoke(this, new TabPageChangedEventArgs(_prevPage, e.TabPage as JMTabPage));
        }
    }
}
