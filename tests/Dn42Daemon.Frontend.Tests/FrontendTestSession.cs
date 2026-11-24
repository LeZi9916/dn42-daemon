using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;

namespace Dn42Daemon.Frontend.Tests
{
    internal sealed class FrontendTestSession : IDisposable
    {
        private readonly TemporaryProject _project;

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
            Connection = new FakeDaemonConnection();
            Connection.SimulateConnected("cn1");
            ConnectionViewModel = new ConnectionViewModel(Connection, Dialogs, ProfileStore);
            Push = new PushViewModel(Connection);
            Status = new StatusViewModel(Connection);
            Editor = new BlockEditorViewModel(Service);
            Blocks = new BirdBlocksViewModel(Service, Settings, Editor);
            Variables = new NodeVariablesViewModel(Service);
            Fleet = new FleetViewModel(Service, Connection, ProfileStore, Settings, NodeEditorService, Dialogs);
            Fleet.Load(Service.Snapshot);
            Blocks.Load(Service.Snapshot);
            Variables.Load(Service.Snapshot);
            Push.Load(Service.Snapshot);
            Peers = new PeersViewModel(Blocks, Service, Connection, Settings);
            Peers.RebuildPeers();
        }

        public ProjectService Service { get; }

        public AppSettings Settings { get; }

        public NullDialogService Dialogs { get; }

        public ConnectionProfileStore ProfileStore { get; }

        public FakeDaemonConnection Connection { get; }

        public ConnectionViewModel ConnectionViewModel { get; }

        public NullNodeEditorService NodeEditorService { get; }

        public PushViewModel Push { get; }

        public StatusViewModel Status { get; }

        public BlockEditorViewModel Editor { get; }

        public BirdBlocksViewModel Blocks { get; }

        public NodeVariablesViewModel Variables { get; }

        public PeersViewModel Peers { get; }

        public FleetViewModel Fleet { get; }

        public string ProjectRoot => _project.Root;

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
                Status);
        }

        public void Dispose()
        {
            Push.Dispose();
            Status.Dispose();
            ConnectionViewModel.Dispose();
            Peers.Dispose();
            Fleet.Dispose();
            _project.Dispose();
        }
    }
}
