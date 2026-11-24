using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;
using Dn42Daemon.Frontend.Views;
using Microsoft.Extensions.DependencyInjection;
using System;

namespace Dn42Daemon.Frontend
{
    public partial class App : Application
    {
        private ServiceProvider? _serviceProvider;

        public override void Initialize()
        {
            AvaloniaXamlLoader.Load(this);
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                var services = new ServiceCollection();
                services.AddSingleton(static _ => AppSettings.Load());
                services.AddSingleton<IProjectService>(static _ => new ProjectService());
                services.AddSingleton<IDialogService>(static _ => new DialogService());
                services.AddSingleton(static _ => new ConnectionProfileStore());
                services.AddSingleton(static provider => new ConnectionService(
                    provider.GetRequiredService<ConnectionProfileStore>()));
                services.AddSingleton<IConnectionService>(static provider => provider.GetRequiredService<ConnectionService>());
                services.AddSingleton<IDaemonConnection>(static provider => provider.GetRequiredService<ConnectionService>());
                services.AddSingleton<INodeEditorService>(static _ => new NodeEditorService());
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
                    provider.GetRequiredService<BlockEditorViewModel>()));
                services.AddSingleton(static provider => new NodeVariablesViewModel(
                    provider.GetRequiredService<IProjectService>()));
                services.AddSingleton(static provider => new PeersViewModel(
                    provider.GetRequiredService<BirdBlocksViewModel>(),
                    provider.GetRequiredService<IProjectService>(),
                    provider.GetRequiredService<IDaemonConnection>(),
                    provider.GetRequiredService<AppSettings>()));
                services.AddSingleton(static provider => new SettingsViewModel(
                    provider.GetRequiredService<AppSettings>(),
                    provider.GetRequiredService<IDialogService>()));
                services.AddSingleton(static provider => new PushViewModel(
                    provider.GetRequiredService<IDaemonConnection>()));
                services.AddSingleton(static provider => new StatusViewModel(
                    provider.GetRequiredService<IDaemonConnection>()));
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
                    provider.GetRequiredService<StatusViewModel>()));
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
}
