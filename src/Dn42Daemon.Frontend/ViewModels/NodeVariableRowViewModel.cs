using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Dn42Daemon.Frontend.ViewModels
{
    public enum NodeVariableKind
    {
        /// <summary>Identity variable (OWNIP, INTAS, ...). The value is written back into the node identity.</summary>
        Identity,

        /// <summary>Derived built-in variable that cannot be edited here (for example NODE_NAME).</summary>
        Derived,

        /// <summary>User defined node variable; persisted in node.json and mirrored into node.id defines.</summary>
        Custom
    }

    /// <summary>
    /// Row of the node variable table. Identity rows edit the node identity, derived rows are
    /// read-only, and custom rows are free-form variables with a user supplied name.
    /// </summary>
    public sealed partial class NodeVariableRowViewModel : ObservableObject
    {
        public NodeVariableRowViewModel(
            string name,
            string value,
            NodeVariableKind kind,
            string label = "",
            string hint = "")
        {
            _name = name;
            _value = value;
            Kind = kind;
            Label = label;
            Hint = hint;
        }

        [ObservableProperty]
        private string _name;

        [ObservableProperty]
        private string _value;

        public NodeVariableKind Kind { get; }

        public string Label { get; }

        public string Hint { get; }

        public bool IsBuiltIn => Kind != NodeVariableKind.Custom;

        public bool IsIdentity => Kind == NodeVariableKind.Identity;

        public bool IsDerived => Kind == NodeVariableKind.Derived;

        public bool IsCustom => Kind == NodeVariableKind.Custom;

        /// <summary>Custom rows are the only rows whose name can be edited.</summary>
        public bool IsNameEditable => Kind == NodeVariableKind.Custom;

        public bool IsEditable => Kind != NodeVariableKind.Derived;

        public string KindLabel => Kind switch
        {
            NodeVariableKind.Identity => "身份",
            NodeVariableKind.Derived => "只读",
            _ => "自定义"
        };

        public event EventHandler? RemoveRequested;

        [RelayCommand(CanExecute = nameof(CanRemove))]
        private void Remove()
        {
            RemoveRequested?.Invoke(this, EventArgs.Empty);
        }

        private bool CanRemove()
        {
            return Kind == NodeVariableKind.Custom;
        }
    }
}
