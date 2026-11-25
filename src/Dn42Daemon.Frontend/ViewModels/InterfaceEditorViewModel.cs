using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Services;
using System.Collections.ObjectModel;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>
    /// Modal editor for one desired interface. Validation runs through
    /// <see cref="NetworkResourceValidator"/> so the editor and the project service agree on what is
    /// acceptable before anything enters the snapshot.
    /// </summary>
    public sealed partial class InterfaceEditorViewModel : ObservableObject
    {
        private Func<string, bool> _idTaken = static _ => false;
        private string _originalId = string.Empty;

        public InterfaceEditorViewModel()
        {
            Addresses.CollectionChanged += OnAddressesChanged;
        }

        [ObservableProperty]
        private string _title = "新增接口";

        [ObservableProperty]
        private string _interfaceId = string.Empty;

        [ObservableProperty]
        private string _name = string.Empty;

        [ObservableProperty]
        private InterfaceKindOption _selectedKind = NetworkOptions.InterfaceKindOf(InterfaceKind.Dummy);

        [ObservableProperty]
        private DesiredStateOption _selectedState = NetworkOptions.DesiredStateOf(DesiredPresence.Up);

        [ObservableProperty]
        private string _mtuText = string.Empty;

        [ObservableProperty]
        private bool _autoStart = true;

        [ObservableProperty]
        private bool _adoptExisting;

        [ObservableProperty]
        private string _problemText = string.Empty;

        [ObservableProperty]
        private bool _hasProblems;

        [ObservableProperty]
        private string _hintText = "Dummy/Anycast 由 daemon 用 ip link 创建；物理网卡只增量修改地址、MTU 与 up/down。";

        public ObservableCollection<InterfaceAddressRowViewModel> Addresses { get; } = [];

        public bool HasAddresses => Addresses.Count > 0;

        public IReadOnlyList<InterfaceKindOption> Kinds { get; } = NetworkOptions.InterfaceKinds;

        public IReadOnlyList<DesiredStateOption> States { get; } = NetworkOptions.DesiredStates;

        public bool IsEditing { get; private set; }

        /// <summary>Set by <see cref="SaveCommand"/>; the hosting window reads it as its dialog result.</summary>
        public InterfaceDesired? BuiltResult { get; private set; }

        public event EventHandler? SaveRequested;

        public event EventHandler? CloseRequested;

        private void OnAddressesChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            OnPropertyChanged(nameof(HasAddresses));
        }

        /// <summary>
        /// Loads an existing interface or prepares defaults for a new one.
        /// <paramref name="idTaken"/> lets the caller reject ids that already exist in the node.
        /// </summary>
        public void Load(
            InterfaceDesired? existing,
            Func<string, bool> idTaken,
            string? suggestedId = null,
            string? suggestedName = null)
        {
            ArgumentNullException.ThrowIfNull(idTaken);
            _idTaken = idTaken;
            Addresses.Clear();

            if (existing is null)
            {
                IsEditing = false;
                _originalId = string.Empty;
                Title = "新增接口";
                InterfaceId = string.IsNullOrWhiteSpace(suggestedId) ? "iface-new" : suggestedId;
                Name = string.IsNullOrWhiteSpace(suggestedName) ? "dn42d0" : suggestedName;
                SelectedKind = NetworkOptions.InterfaceKindOf(InterfaceKind.Dummy);
                SelectedState = NetworkOptions.DesiredStateOf(DesiredPresence.Up);
                MtuText = string.Empty;
                AutoStart = true;
                AdoptExisting = false;
            }
            else
            {
                IsEditing = true;
                _originalId = existing.Id;
                Title = "编辑接口 " + existing.Name;
                InterfaceId = existing.Id;
                Name = existing.Name;
                SelectedKind = NetworkOptions.InterfaceKindOf(existing.Kind);
                SelectedState = NetworkOptions.DesiredStateOf(existing.DesiredState);
                MtuText = existing.Mtu?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
                AutoStart = existing.AutoStart;
                AdoptExisting = existing.AdoptExisting;
                foreach (var address in existing.Addresses)
                {
                    var row = new InterfaceAddressRowViewModel(address);
                    row.Removed += OnAddressRemoved;
                    Addresses.Add(row);
                }
            }

            ClearProblems();
        }

        public InterfaceDesired? TryBuild(out bool ok)
        {
            ok = false;
            var problems = new List<string>();
            var id = InterfaceId.Trim();
            var name = Name.Trim();

            if (id.Length == 0)
            {
                problems.Add("接口 ID 不能为空。");
            }
            else if (!string.Equals(id, _originalId, StringComparison.Ordinal) && _idTaken(id))
            {
                problems.Add($"接口 ID“{id}”已被使用。");
            }

            if (name.Length == 0)
            {
                problems.Add("接口名不能为空。");
            }

            int? mtu = null;
            var mtuText = MtuText.Trim();
            if (mtuText.Length > 0)
            {
                if (int.TryParse(mtuText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                {
                    mtu = parsed;
                }
                else
                {
                    problems.Add("MTU 必须是整数。");
                }
            }

            var desired = new InterfaceDesired
            {
                Id = id,
                Name = name,
                Kind = SelectedKind.Kind,
                DesiredState = SelectedState.State,
                AutoStart = AutoStart,
                AdoptExisting = AdoptExisting,
                Mtu = mtu,
                Addresses = [.. Addresses.Select(static row => row.ToModel())]
            };

            problems.AddRange(NetworkResourceValidator.ValidateInterfaces([desired]));
            if (problems.Count > 0)
            {
                ShowProblems(problems);
                return null;
            }

            ClearProblems();
            ok = true;
            return desired;
        }

        [RelayCommand]
        private void AddAddress()
        {
            var row = new InterfaceAddressRowViewModel();
            row.Removed += OnAddressRemoved;
            Addresses.Add(row);
        }

        [RelayCommand]
        private void RemoveAddress(InterfaceAddressRowViewModel? row)
        {
            if (row is not null)
            {
                Addresses.Remove(row);
            }
        }

        private void OnAddressRemoved(InterfaceAddressRowViewModel row)
        {
            Addresses.Remove(row);
        }

        [RelayCommand]
        private void Save()
        {
            var result = TryBuild(out var ok);
            if (!ok || result is null)
            {
                return;
            }

            BuiltResult = result;
            SaveRequested?.Invoke(this, EventArgs.Empty);
        }

        [RelayCommand]
        private void Cancel()
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }

        private void ShowProblems(List<string> problems)
        {
            ProblemText = string.Join(Environment.NewLine, problems);
            HasProblems = problems.Count > 0;
        }

        private void ClearProblems()
        {
            ProblemText = string.Empty;
            HasProblems = false;
        }
    }
}
