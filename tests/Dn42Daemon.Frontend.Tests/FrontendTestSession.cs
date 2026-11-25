using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Provides the frontend test session implementation used by tests.
    /// </summary>
    internal sealed class FrontendTestSession : IDisposable
    {
        /// <summary>
        /// Stores the _project value used by tests.
        /// </summary>
        private readonly TemporaryProject _project;

        /// <summary>
        /// Initializes a new instance of the FrontendTestSession class.
        /// </summary>
        public FrontendTestSession()
        {
            _project = new TemporaryProject();
            Service = new ProjectService();
            Service.Import(TestPaths.RefsRoot, _project.Root);
            Settings = new AppSettings
            {
                ProjectRoot = _project.Root,
                RefsRoot = TestPaths.RefsRoot,
                BirdRoot = AppSettings.DefaultBirdRoot,
                AutoLoad = true
            };
            Dialogs = new NullDialogService();
            ProfileStore = new ConnectionProfileStore(Path.Combine(_project.Root, "connections.json"));
            NodeEditorService = new NullNodeEditorService();
            PeerEditorService = new NullPeerEditorService();
            ResourceEditor = new NullResourceEditorService();
            SecretVault = new SecretVault(Path.Combine(_project.Root, "secrets-vault"));
            Connection = new FakeDaemonConnection();
            Connection.SimulateConnected("cn1");
            ConnectionViewModel = new ConnectionViewModel(Connection, Dialogs, ProfileStore);
            Push = new PushViewModel(Connection, SecretVault);
            Status = new StatusViewModel(Connection, Service, Settings);
            Editor = new BlockEditorViewModel(Service);
            Blocks = new BirdBlocksViewModel(Service, Settings, Editor);
            Variables = new NodeVariablesViewModel(Service);
            Network = new NetworkViewModel(Service, Connection, SecretVault, ResourceEditor, Dialogs);
            Audit = new AuditViewModel(Connection, Dialogs);
            Security = new SecurityViewModel(Connection, Dialogs);
            Fleet = new FleetViewModel(Service, Connection, ProfileStore, Settings, NodeEditorService, Dialogs);
            Fleet.Load(Service.Snapshot);
            Blocks.Load(Service.Snapshot);
            Variables.Load(Service.Snapshot);
            Push.Load(Service.Snapshot);
            Network.Load(Service.Snapshot);
            Peers = new PeersViewModel(Blocks, Service, Connection, PeerEditorService);
            Peers.RebuildPeers();
        }

        /// <summary>
        /// Gets the service.
        /// </summary>
        public ProjectService Service { get; }

        /// <summary>
        /// Gets the settings.
        /// </summary>
        public AppSettings Settings { get; }

        /// <summary>
        /// Gets the dialogs.
        /// </summary>
        public NullDialogService Dialogs { get; }

        /// <summary>
        /// Gets the profile store.
        /// </summary>
        public ConnectionProfileStore ProfileStore { get; }

        /// <summary>
        /// Gets the connection.
        /// </summary>
        public FakeDaemonConnection Connection { get; }

        /// <summary>
        /// Gets the secret vault.
        /// </summary>
        public SecretVault SecretVault { get; }

        /// <summary>
        /// Gets the connection view model.
        /// </summary>
        public ConnectionViewModel ConnectionViewModel { get; }

        /// <summary>
        /// Gets the node editor service.
        /// </summary>
        public NullNodeEditorService NodeEditorService { get; }

        /// <summary>
        /// Gets the peer editor service.
        /// </summary>
        public NullPeerEditorService PeerEditorService { get; }

        /// <summary>
        /// Gets the resource editor.
        /// </summary>
        public NullResourceEditorService ResourceEditor { get; }

        /// <summary>
        /// Gets the network.
        /// </summary>
        public NetworkViewModel Network { get; }

        /// <summary>
        /// Gets the audit.
        /// </summary>
        public AuditViewModel Audit { get; }

        /// <summary>
        /// Gets the security.
        /// </summary>
        public SecurityViewModel Security { get; }

        /// <summary>
        /// Gets the push.
        /// </summary>
        public PushViewModel Push { get; }

        /// <summary>
        /// Gets the status.
        /// </summary>
        public StatusViewModel Status { get; }

        /// <summary>
        /// Gets the editor.
        /// </summary>
        public BlockEditorViewModel Editor { get; }

        /// <summary>
        /// Gets the blocks.
        /// </summary>
        public BirdBlocksViewModel Blocks { get; }

        /// <summary>
        /// Gets the variables.
        /// </summary>
        public NodeVariablesViewModel Variables { get; }

        /// <summary>
        /// Gets the peers.
        /// </summary>
        public PeersViewModel Peers { get; }

        /// <summary>
        /// Gets the fleet.
        /// </summary>
        public FleetViewModel Fleet { get; }

        /// <summary>
        /// Gets the project root.
        /// </summary>
        public string ProjectRoot => _project.Root;

        /// <summary>
        /// Creates main view model.
        /// </summary>
        /// <returns>The computed result.</returns>
        public MainWindowViewModel CreateMainViewModel()
        {
            var settingsViewModel = new SettingsViewModel(Settings, Dialogs);
            return new MainWindowViewModel(
                Service,
                Settings,
                Dialogs,
                Connection,
                Fleet,
                Peers,
                Blocks,
                Variables,
                settingsViewModel,
                Push,
                Status,
                Network,
                Audit,
                Security);
        }

        /// <summary>
        /// Releases the resources used by the object.
        /// </summary>
        public void Dispose()
        {
            Push.Dispose();
            Status.Dispose();
            Network.Dispose();
            Audit.Dispose();
            Security.Dispose();
            ConnectionViewModel.Dispose();
            Peers.Dispose();
            Fleet.Dispose();
            _project.Dispose();
        }
    }
}
