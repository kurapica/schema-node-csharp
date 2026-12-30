using System.Windows.Controls;

namespace SchemaNode.WPF.View.Views;

/// <summary>
/// Multi-line editor for the <c>system.prompt</c> scalar (counterpart of promptView.vue).
///
/// The value is a plain string, so the entry-capable input wrapper already carries the bindable
/// state; only the layout differs from the single-line input.
/// </summary>
public partial class PromptView : UserControl
{
    public PromptView()
    {
        InitializeComponent();
    }
}
