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
        /// <summary>
        /// Backing field that stores the id Taken.
        /// </summary>
        private Func<string, bool> _idTaken = static _ => false;
        /// <summary>
        /// Backing field that stores the original Id.
        /// </summary>
        private string _originalId = string.Empty;

        /// <summary>
        /// Initializes a new instance of the InterfaceEditorViewModel class.
        /// </summary>
        public InterfaceEditorViewModel()
        {
            Addresses.CollectionChanged += OnAddressesChanged;
        }

        /// <summary>
        /// Backing field for the title observable property.
        /// </summary>
        [ObservableProperty]
        private string _title = "新增接口";

        /// <summary>
        /// Backing field for the interface Id observable property.
        /// </summary>
        [ObservableProperty]
        private string _interfaceId = string.Empty;

        /// <summary>
        /// Backing field for the name observable property.
        /// </summary>
        [ObservableProperty]
        private string _name = string.Empty;

        /// <summary>
        /// Backing field for the selected Kind observable property.
        /// </summary>
        [ObservableProperty]
        private InterfaceKindOption _selectedKind = NetworkOptions.InterfaceKindOf(InterfaceKind.Dummy);

        /// <summary>
        /// Backing field for the selected State observable property.
        /// </summary>
        [ObservableProperty]
        private DesiredStateOption _selectedState = NetworkOptions.DesiredStateOf(DesiredPresence.Up);

        /// <summary>
        /// Backing field for the mtu Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _mtuText = string.Empty;

        /// <summary>
        /// Backing field for the auto Start observable property.
        /// </summary>
        [ObservableProperty]
        private bool _autoStart = true;

        /// <summary>
        /// Backing field for the adopt Existing observable property.
        /// </summary>
        [ObservableProperty]
        private bool _adoptExisting;

        /// <summary>
        /// Backing field for the problem Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _problemText = string.Empty;

        /// <summary>
        /// Backing field for the has Problems observable property.
        /// </summary>
        [ObservableProperty]
        private bool _hasProblems;

        /// <summary>
        /// Backing field for the hint Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _hintText = "Dummy/Anycast 由 daemon 用 ip link 创建；物理网卡只增量修改地址、MTU 与 up/down。";

        /// <summary>
        /// Gets or sets the addresses.
        /// </summary>
        public ObservableCollection<InterfaceAddressRowViewModel> Addresses { get; } = [];

        /// <summary>
        /// Gets a value indicating whether addresses is available.
        /// </summary>
        public bool HasAddresses => Addresses.Count > 0;

        /// <summary>
        /// Gets or sets the kinds.
        /// </summary>
        public IReadOnlyList<InterfaceKindOption> Kinds { get; } = NetworkOptions.InterfaceKinds;

        /// <summary>
        /// Gets or sets the states.
        /// </summary>
        public IReadOnlyList<DesiredStateOption> States { get; } = NetworkOptions.DesiredStates;

        /// <summary>
        /// Gets a value indicating whether editing is active.
        /// </summary>
        public bool IsEditing { get; private set; }

        /// <summary>Set by <see cref="SaveCommand"/>; the hosting window reads it as its dialog result.</summary>
        public InterfaceDesired? BuiltResult { get; private set; }

        /// <summary>
        /// Raised when save Requested occurs.
        /// </summary>
        public event EventHandler? SaveRequested;

        /// <summary>
        /// Raised when close Requested occurs.
        /// </summary>
        public event EventHandler? CloseRequested;

        /// <summary>
        /// Handles the addresses Changed event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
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

        /// <summary>
        /// Attempts to build.
        /// </summary>
        /// <param name="ok">Whether ok should be applied.</param>
        /// <returns>The resulting interface Desired, or `null` when unavailable.</returns>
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

        /// <summary>
        /// Adds the address.
        /// </summary>
        [RelayCommand]
        private void AddAddress()
        {
            var row = new InterfaceAddressRowViewModel();
            row.Removed += OnAddressRemoved;
            Addresses.Add(row);
        }

        /// <summary>
        /// Removes the address.
        /// </summary>
        /// <param name="row">The optional row.</param>
        [RelayCommand]
        private void RemoveAddress(InterfaceAddressRowViewModel? row)
        {
            if (row is not null)
            {
                Addresses.Remove(row);
            }
        }

        /// <summary>
        /// Handles the address Removed event or notification.
        /// </summary>
        /// <param name="row">The row.</param>
        private void OnAddressRemoved(InterfaceAddressRowViewModel row)
        {
            Addresses.Remove(row);
        }

        /// <summary>
        /// Saves the the value.
        /// </summary>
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

        /// <summary>
        /// Determines whether cel.
        /// </summary>
        [RelayCommand]
        private void Cancel()
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Shows the problems.
        /// </summary>
        /// <param name="problems">The problems.</param>
        private void ShowProblems(List<string> problems)
        {
            ProblemText = string.Join(Environment.NewLine, problems);
            HasProblems = problems.Count > 0;
        }

        /// <summary>
        /// Clears the problems.
        /// </summary>
        private void ClearProblems()
        {
            ProblemText = string.Empty;
            HasProblems = false;
        }
    }
}
