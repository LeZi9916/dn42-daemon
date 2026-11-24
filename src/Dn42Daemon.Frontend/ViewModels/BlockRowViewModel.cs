using CommunityToolkit.Mvvm.ComponentModel;
using Dn42Daemon.Contracts.Models;
using System;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels
{
    public sealed partial class BlockRowViewModel : ObservableObject
    {
        private readonly Action<BlockRowViewModel> _onEdited;

        [ObservableProperty]
        private string _title = string.Empty;

        [ObservableProperty]
        private BirdBlockKind _kind;

        [ObservableProperty]
        private int _order;

        [ObservableProperty]
        private bool _enabled;

        [ObservableProperty]
        private string _content = string.Empty;

        [ObservableProperty]
        private string _stateText = "启用";

        [ObservableProperty]
        private double _rowOpacity = 1;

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

        public string Id { get; }

        public BirdBlockScope Scope { get; }

        public string? NodeName { get; }

        public string? ReplacesGlobalBlockId { get; }

        public bool IsGlobal => Scope == BirdBlockScope.Global;

        public bool IsNode => !IsGlobal;

        public string Key => $"{Scope}:{NodeName ?? "-"}:{Id}";

        public string OrderLabel => Order.ToString("D3", CultureInfo.InvariantCulture);

        public string KindLabel => BlockKindOption.GetLabel(Kind);

        partial void OnTitleChanged(string value)
        {
            _onEdited(this);
        }

        partial void OnKindChanged(BirdBlockKind value)
        {
            OnPropertyChanged(nameof(KindLabel));
            _onEdited(this);
        }

        partial void OnOrderChanged(int value)
        {
            OnPropertyChanged(nameof(OrderLabel));
            _onEdited(this);
        }

        partial void OnEnabledChanged(bool value)
        {
            _onEdited(this);
        }

        partial void OnContentChanged(string value)
        {
            _onEdited(this);
        }

        public bool IsGloballyDisabled { get; private set; }

        public bool IsDisabledForSelectedNode { get; private set; }

        public bool IsReplacedForSelectedNode { get; private set; }

        public bool IsInactiveForSelectedNode =>
            IsGloballyDisabled || IsDisabledForSelectedNode || IsReplacedForSelectedNode || !Enabled;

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
