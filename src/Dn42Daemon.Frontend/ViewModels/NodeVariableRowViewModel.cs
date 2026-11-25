using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>
    /// Defines the supported node Variable Kind values.
    /// </summary>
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
        /// <summary>
        /// Initializes a new instance of the NodeVariableRowViewModel class.
        /// </summary>
        /// <param name="name">The name to use.</param>
        /// <param name="value">The value to assign.</param>
        /// <param name="kind">The kind.</param>
        /// <param name="label">The label.</param>
        /// <param name="hint">The hint.</param>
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

        /// <summary>
        /// Backing field for the name observable property.
        /// </summary>
        [ObservableProperty]
        private string _name;

        /// <summary>
        /// Backing field for the value observable property.
        /// </summary>
        [ObservableProperty]
        private string _value;

        /// <summary>
        /// Gets or sets the kind.
        /// </summary>
        public NodeVariableKind Kind { get; }

        /// <summary>
        /// Gets or sets the label.
        /// </summary>
        public string Label { get; }

        /// <summary>
        /// Gets or sets the hint.
        /// </summary>
        public string Hint { get; }

        /// <summary>
        /// Gets a value indicating whether built In is active.
        /// </summary>
        public bool IsBuiltIn => Kind != NodeVariableKind.Custom;

        /// <summary>
        /// Gets a value indicating whether identity is active.
        /// </summary>
        public bool IsIdentity => Kind == NodeVariableKind.Identity;

        /// <summary>
        /// Gets a value indicating whether derived is active.
        /// </summary>
        public bool IsDerived => Kind == NodeVariableKind.Derived;

        /// <summary>
        /// Gets a value indicating whether custom is active.
        /// </summary>
        public bool IsCustom => Kind == NodeVariableKind.Custom;

        /// <summary>Custom rows are the only rows whose name can be edited.</summary>
        public bool IsNameEditable => Kind == NodeVariableKind.Custom;

        /// <summary>
        /// Gets a value indicating whether editable is active.
        /// </summary>
        public bool IsEditable => Kind != NodeVariableKind.Derived;

        /// <summary>
        /// Gets or sets the kind Label.
        /// </summary>
        public string KindLabel => Kind switch
        {
            NodeVariableKind.Identity => "身份",
            NodeVariableKind.Derived => "只读",
            _ => "自定义"
        };

        /// <summary>
        /// Raised when remove Requested occurs.
        /// </summary>
        public event EventHandler? RemoveRequested;

        /// <summary>
        /// Removes the the value.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanRemove))]
        private void Remove()
        {
            RemoveRequested?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Determines whether remove.
        /// </summary>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        private bool CanRemove()
        {
            return Kind == NodeVariableKind.Custom;
        }
    }
}
