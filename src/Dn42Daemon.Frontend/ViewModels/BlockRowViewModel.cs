using CommunityToolkit.Mvvm.ComponentModel;
using Dn42Daemon.Contracts.Models;
using System;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>
    /// View model that manages block Row state and user interactions.
    /// </summary>
    public sealed partial class BlockRowViewModel : ObservableObject
    {
        /// <summary>
        /// Backing field that stores the on Edited.
        /// </summary>
        private readonly Action<BlockRowViewModel> _onEdited;

        /// <summary>
        /// Backing field for the title observable property.
        /// </summary>
        [ObservableProperty]
        private string _title = string.Empty;

        /// <summary>
        /// Backing field for the kind observable property.
        /// </summary>
        [ObservableProperty]
        private BirdBlockKind _kind;

        /// <summary>
        /// Backing field for the order observable property.
        /// </summary>
        [ObservableProperty]
        private int _order;

        /// <summary>
        /// Backing field for the enabled observable property.
        /// </summary>
        [ObservableProperty]
        private bool _enabled;

        /// <summary>
        /// Backing field for the content observable property.
        /// </summary>
        [ObservableProperty]
        private string _content = string.Empty;

        /// <summary>
        /// Backing field for the state Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _stateText = "启用";

        /// <summary>
        /// Backing field for the row Opacity observable property.
        /// </summary>
        [ObservableProperty]
        private double _rowOpacity = 1;

        /// <summary>
        /// Initializes a new instance of the BlockRowViewModel class.
        /// </summary>
        /// <param name="block">The block.</param>
        /// <param name="scope">The scope.</param>
        /// <param name="nodeName">The optional node Name.</param>
        /// <param name="onEdited">The on Edited.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public BlockRowViewModel(
            BirdBlockDefinition block,
            BirdBlockScope scope,
            string? nodeName,
            Action<BlockRowViewModel> onEdited)
        {
            ArgumentNullException.ThrowIfNull(block);
            ArgumentNullException.ThrowIfNull(onEdited);

            Id = block.Id;
            _title = block.Title;
            _kind = block.Kind;
            _order = block.Order;
            _enabled = block.Enabled;
            _content = block.Content;
            Scope = scope;
            NodeName = nodeName;
            ReplacesGlobalBlockId = block.ReplacesGlobalBlockId;
            _onEdited = onEdited;
        }

        /// <summary>
        /// Gets or sets the id.
        /// </summary>
        public string Id { get; }

        /// <summary>
        /// Gets or sets the scope.
        /// </summary>
        public BirdBlockScope Scope { get; }

        /// <summary>
        /// Gets or sets the node Name.
        /// </summary>
        public string? NodeName { get; }

        /// <summary>
        /// Gets or sets the replaces Global Block Id.
        /// </summary>
        public string? ReplacesGlobalBlockId { get; }

        /// <summary>
        /// Gets a value indicating whether global is active.
        /// </summary>
        public bool IsGlobal => Scope == BirdBlockScope.Global;

        /// <summary>
        /// Gets a value indicating whether node is active.
        /// </summary>
        public bool IsNode => !IsGlobal;

        /// <summary>
        /// Gets or sets the key.
        /// </summary>
        public string Key => $"{Scope}:{NodeName ?? "-"}:{Id}";

        /// <summary>
        /// Gets or sets the order Label.
        /// </summary>
        public string OrderLabel => Order.ToString("D3", CultureInfo.InvariantCulture);

        /// <summary>
        /// Gets or sets the kind Label.
        /// </summary>
        public string KindLabel => BlockKindOption.GetLabel(Kind);

        /// <summary>
        /// Handles the title Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnTitleChanged(string value)
        {
            _onEdited(this);
        }

        /// <summary>
        /// Handles the kind Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnKindChanged(BirdBlockKind value)
        {
            OnPropertyChanged(nameof(KindLabel));
            _onEdited(this);
        }

        /// <summary>
        /// Handles the order Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnOrderChanged(int value)
        {
            OnPropertyChanged(nameof(OrderLabel));
            _onEdited(this);
        }

        /// <summary>
        /// Handles the enabled Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnEnabledChanged(bool value)
        {
            _onEdited(this);
        }

        /// <summary>
        /// Handles the content Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnContentChanged(string value)
        {
            _onEdited(this);
        }

        /// <summary>
        /// Gets a value indicating whether globally Disabled is active.
        /// </summary>
        public bool IsGloballyDisabled { get; private set; }

        /// <summary>
        /// Gets a value indicating whether disabled For Selected Node is active.
        /// </summary>
        public bool IsDisabledForSelectedNode { get; private set; }

        /// <summary>
        /// Gets a value indicating whether replaced For Selected Node is active.
        /// </summary>
        public bool IsReplacedForSelectedNode { get; private set; }

        /// <summary>
        /// Gets a value indicating whether inactive For Selected Node is active.
        /// </summary>
        public bool IsInactiveForSelectedNode =>
            IsGloballyDisabled || IsDisabledForSelectedNode || IsReplacedForSelectedNode || !Enabled;

        /// <summary>
        /// Sets the state.
        /// </summary>
        /// <param name="stateText">The state Text.</param>
        /// <param name="opacity">The opacity.</param>
        /// <param name="globallyDisabled">Whether globally Disabled should be applied.</param>
        /// <param name="disabledForNode">Whether disabled For Node should be applied.</param>
        /// <param name="replacedForNode">Whether replaced For Node should be applied.</param>
        public void SetState(
            string stateText,
            double opacity,
            bool globallyDisabled = false,
            bool disabledForNode = false,
            bool replacedForNode = false)
        {
            IsGloballyDisabled = globallyDisabled;
            IsDisabledForSelectedNode = disabledForNode;
            IsReplacedForSelectedNode = replacedForNode;
            StateText = stateText;
            RowOpacity = opacity;
            OnPropertyChanged(nameof(IsGloballyDisabled));
            OnPropertyChanged(nameof(IsDisabledForSelectedNode));
            OnPropertyChanged(nameof(IsReplacedForSelectedNode));
            OnPropertyChanged(nameof(IsInactiveForSelectedNode));
        }
    }
}
