using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;
using Dn42Daemon.Frontend.Views;
using Microsoft.Extensions.DependencyInjection;
using System;

namespace Dn42Daemon.Frontend;

/// <summary>
/// Represents app.
/// </summary>
public partial class App : Application
{
    /// <summary>
    /// Backing field that stores the service Provider.
    /// </summary>
    private ServiceProvider? _serviceProvider;

    /// <summary>
    /// Initializes the application component.
    /// </summary>
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>
    /// Initializes the application component.
    /// </summary>
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var services = new ServiceCollection();
            services.AddSingleton(static _ => AppSettings.Load());
            services.AddSingleton<IProjectService>(static _ => new ProjectService());
            services.AddSingleton<IDialogService>(static _ => new DialogService());
            services.AddSingleton(static provider => new ConnectionProfileStore(
                ConnectionProfileStore.GetDefaultPath(),
                () => provider.GetRequiredService<IProjectService>().ProjectRoot));
            services.AddSingleton<ISecretVault>(static provider => new SecretVault(
                SecretVault.GetDefaultRoot(),
                () => provider.GetRequiredService<IProjectService>().ProjectRoot,
                nodeName => provider.GetRequiredService<ConnectionProfileStore>().Find(nodeName)?.SshHostKeyFingerprint));
            services.AddSingleton(static provider => new ConnectionService(
                provider.GetRequiredService<ConnectionProfileStore>()));
            services.AddSingleton<IConnectionService>(static provider => provider.GetRequiredService<ConnectionService>());
            services.AddSingleton<IDaemonConnection>(static provider => provider.GetRequiredService<ConnectionService>());
            services.AddSingleton<IDaemonQueryConnection>(static provider => provider.GetRequiredService<ConnectionService>());
            services.AddSingleton<IDaemonAdminConnection>(static provider => provider.GetRequiredService<ConnectionService>());
            services.AddSingleton<INodeEditorService>(static _ => new NodeEditorService());
            services.AddSingleton<IPeerEditorService>(static _ => new PeerEditorService());
            services.AddSingleton<IBlockEditorService>(static _ => new BlockEditorService());
            services.AddSingleton<IResourceEditorService>(static _ => new ResourceEditorService());
            services.AddSingleton(static provider => new FleetViewModel(
                provider.GetRequiredService<IProjectService>(),
                provider.GetRequiredService<IConnectionService>(),
                provider.GetRequiredService<ConnectionProfileStore>(),
                provider.GetRequiredService<AppSettings>(),
                provider.GetRequiredService<INodeEditorService>(),
                provider.GetRequiredService<IDialogService>()));
            services.AddSingleton(static provider => new BlockEditorViewModel(provider.GetRequiredService<IProjectService>()));
            services.AddSingleton(static provider => new BirdBlocksViewModel(
                provider.GetRequiredService<IProjectService>(),
                provider.GetRequiredService<AppSettings>(),
                provider.GetRequiredService<BlockEditorViewModel>(),
                provider.GetRequiredService<IBlockEditorService>(),
                provider.GetRequiredService<IDialogService>()));
            services.AddSingleton(static provider => new NodeVariablesViewModel(
                provider.GetRequiredService<IProjectService>()));
            services.AddSingleton(static provider => new PeersViewModel(
                provider.GetRequiredService<BirdBlocksViewModel>(),
                provider.GetRequiredService<IProjectService>(),
                provider.GetRequiredService<IDaemonConnection>(),
                provider.GetRequiredService<IPeerEditorService>()));
            services.AddSingleton(static provider => new SettingsViewModel(
                provider.GetRequiredService<AppSettings>(),
                provider.GetRequiredService<IDialogService>()));
            services.AddSingleton(static provider => new PushViewModel(
                provider.GetRequiredService<IDaemonConnection>(),
                provider.GetRequiredService<ISecretVault>()));
            services.AddSingleton(static provider => new StatusViewModel(
                provider.GetRequiredService<IConnectionService>(),
                provider.GetRequiredService<IProjectService>(),
                provider.GetRequiredService<AppSettings>()));
            services.AddSingleton(static provider => new NetworkViewModel(
                provider.GetRequiredService<IProjectService>(),
                provider.GetRequiredService<IConnectionService>(),
                provider.GetRequiredService<ISecretVault>(),
                provider.GetRequiredService<IResourceEditorService>(),
                provider.GetRequiredService<IDialogService>()));
            services.AddSingleton(static provider => new AuditViewModel(
                provider.GetRequiredService<IConnectionService>(),
                provider.GetRequiredService<IDialogService>()));
            services.AddSingleton(static provider => new SecurityViewModel(
                provider.GetRequiredService<IConnectionService>()));
            services.AddSingleton(static provider => new MainWindowViewModel(
                provider.GetRequiredService<IProjectService>(),
                provider.GetRequiredService<AppSettings>(),
                provider.GetRequiredService<IDialogService>(),
                provider.GetRequiredService<IConnectionService>(),
                provider.GetRequiredService<FleetViewModel>(),
                provider.GetRequiredService<PeersViewModel>(),
                provider.GetRequiredService<BirdBlocksViewModel>(),
                provider.GetRequiredService<NodeVariablesViewModel>(),
                provider.GetRequiredService<SettingsViewModel>(),
                provider.GetRequiredService<PushViewModel>(),
                provider.GetRequiredService<StatusViewModel>(),
                provider.GetRequiredService<NetworkViewModel>(),
                provider.GetRequiredService<AuditViewModel>(),
                provider.GetRequiredService<SecurityViewModel>()));
            services.AddSingleton(static provider => new MainWindow
            {
                DataContext = provider.GetRequiredService<MainWindowViewModel>()
            });

            _serviceProvider = services.BuildServiceProvider();
            ThemeManager.Apply(_serviceProvider.GetRequiredService<AppSettings>().Theme);
            desktop.MainWindow = _serviceProvider.GetRequiredService<MainWindow>();
            desktop.Exit += (_, _) => _serviceProvider?.Dispose();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
