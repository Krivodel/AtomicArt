using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Pica.Viewer.Services;

using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Gallery;
using AtomicArt.Desktop.Services.Logging;
using AtomicArt.Desktop.Services.Paths;
using AtomicArt.Desktop.Services.SingleInstance;
using AtomicArt.Desktop.Services.Settings;
using AtomicArt.Desktop.Services.State;
using AtomicArt.Desktop.Services.Updates;
using AtomicArt.Desktop.ViewModels;
using AtomicArt.Desktop.ViewModels.Settings;
using AtomicArt.Desktop.Views;
using AtomicArt.Desktop.Views.Shell;

namespace AtomicArt.Desktop;

public class App : Avalonia.Application
{
    private static IConfiguration? s_bootstrapConfiguration;
    private static AtomicArtDataPathProvider? s_bootstrapPathProvider;
    private static DesktopFileLoggerProvider? s_bootstrapLoggerProvider;
    private static SingleInstanceCoordinator? s_singleInstanceCoordinator;
    private static bool ShouldOfferInitialRootDirectorySelection;

    private ServiceProvider? _serviceProvider;
    private ToolTipResourceBinding? _toolTipResourceBinding;
    private ILogger<App>? _logger;
    private bool _isShutdownFlushCompleted;
    private bool _isShutdownFlushRunning;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        ServiceCollection services = new();
        IConfiguration configuration = s_bootstrapConfiguration ?? CreateConfiguration();
        services.AddSingleton(configuration);

        if (s_bootstrapLoggerProvider is null)
        {
            services.AddDesktopServices();
        }
        else
        {
            AtomicArtDataPathProvider pathProvider = s_bootstrapPathProvider
                ?? throw new InvalidOperationException(
                    "The bootstrap data path provider is unavailable.");
            services.AddDesktopServices(pathProvider, s_bootstrapLoggerProvider);
        }

        _serviceProvider = services.BuildServiceProvider();
        _toolTipResourceBinding = new ToolTipResourceBinding(Resources, _serviceProvider.GetRequiredService<ToolTipSettings>());
        _logger = _serviceProvider.GetRequiredService<ILogger<App>>();
        _logger.LogInformation("Atomic Art desktop services were initialized.");

        ConfigureViewTemplates();
        ConfigureGlobalExceptionHandling();
        ConfigureDesktopLifetime();

        base.OnFrameworkInitializationCompleted();
        _logger.LogInformation("Atomic Art desktop framework initialization completed.");
    }

    internal static void ConfigureBootstrap(
        IConfiguration configuration,
        AtomicArtDataPathProvider pathProvider,
        DesktopFileLoggerProvider loggerProvider,
        SingleInstanceCoordinator singleInstanceCoordinator)
    {
        s_bootstrapConfiguration = configuration
            ?? throw new ArgumentNullException(nameof(configuration));
        s_bootstrapPathProvider = pathProvider
            ?? throw new ArgumentNullException(nameof(pathProvider));
        s_bootstrapLoggerProvider = loggerProvider
            ?? throw new ArgumentNullException(nameof(loggerProvider));
        s_singleInstanceCoordinator = singleInstanceCoordinator
            ?? throw new ArgumentNullException(
                nameof(singleInstanceCoordinator));
    }

    internal static void ClearBootstrap()
    {
        s_bootstrapConfiguration = null;
        s_bootstrapPathProvider = null;
        s_bootstrapLoggerProvider = null;
        s_singleInstanceCoordinator = null;
        ShouldOfferInitialRootDirectorySelection = false;
    }

    internal static void RequestInitialRootDirectorySelection()
    {
        ShouldOfferInitialRootDirectorySelection = true;
    }

    internal void AttachDesktopShutdownHandlers(
        IClassicDesktopStyleApplicationLifetime desktopLifetime,
        IImageViewerWindowCloser viewerWindowCloser)
    {
        desktopLifetime.ShutdownRequested += (_, eventArgs) =>
            OnDesktopLifetimeShutdownRequested(desktopLifetime, eventArgs, viewerWindowCloser);
        desktopLifetime.Exit += OnDesktopLifetimeExit;
    }

    internal static IConfiguration CreateConfiguration()
    {
        return new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile(DesktopConfigurationFile.Name, optional: false)
            .Build();
    }

    private void StartMainWindowInitialization(MainWindow mainWindow)
    {
        if (mainWindow.DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        mainWindow.Opened += OnMainWindowOpened;

        async void OnMainWindowOpened(object? sender, EventArgs e)
        {
            mainWindow.Opened -= OnMainWindowOpened;
            await Dispatcher.UIThread.InvokeAsync(
                () => { },
                DispatcherPriority.Loaded);
            await viewModel.RestoreAppStateCommand.ExecuteAsync(null);

            if (ShouldOfferInitialRootDirectorySelection)
            {
                ShouldOfferInitialRootDirectorySelection = false;
                await OfferInitialRootDirectorySelectionAsync(viewModel);
            }

            await viewModel.ApplicationUpdate.StartMonitoringCommand.ExecuteAsync(null);
        }
    }

    private async Task OfferInitialRootDirectorySelectionAsync(
        MainWindowViewModel viewModel)
    {
        DataRootSettingViewModel? dataRootSetting = viewModel.Settings.Settings
            .OfType<DataRootSettingViewModel>()
            .SingleOrDefault();

        if (dataRootSetting is null)
        {
            _logger?.LogError(
                "The data root setting is unavailable during initial application setup.");
            return;
        }

        InitialDataRootSelectionCoordinator coordinator =
            GetRequiredService<InitialDataRootSelectionCoordinator>();
        await coordinator.OfferAsync(
            () => dataRootSetting.ChangeDirectoryCommand.ExecuteAsync(null),
            CancellationToken.None);
    }

    private void ConfigureGlobalExceptionHandling()
    {
        GlobalExceptionService globalExceptionService = GetRequiredService<GlobalExceptionService>();
        globalExceptionService.Initialize();
    }

    private void ConfigureViewTemplates()
    {
        List<ViewTemplateRegistration> registrations = GetRequiredService<
                IEnumerable<ViewTemplateRegistration>>()
            .ToList();

        DataTemplates.Add(new ViewModelViewTemplate(registrations));
    }

    private void ConfigureDesktopLifetime()
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktopLifetime)
        {
            _logger?.LogWarning("Classic desktop application lifetime is unavailable.");
            return;
        }

        MainWindow mainWindow = GetRequiredService<MainWindow>();

        IWindowStateService windowStateService =
            GetRequiredService<IWindowStateService>();
        IWindowAttachmentService windowAttachmentService = GetRequiredService<IWindowAttachmentService>();
        ITrayAttachmentService trayAttachmentService = GetRequiredService<ITrayAttachmentService>();
        IFilePickerAttachmentService filePickerAttachmentService = GetRequiredService<IFilePickerAttachmentService>();
        IClipboardAttachmentService clipboardAttachmentService = GetRequiredService<IClipboardAttachmentService>();
        IVirtualFileDropAttachmentService virtualFileDropAttachmentService =
            GetRequiredService<IVirtualFileDropAttachmentService>();

        windowAttachmentService.Attach(mainWindow);
        trayAttachmentService.Attach(desktopLifetime);
        GetRequiredService<Services.Notifications.GenerationNotificationService>();
        filePickerAttachmentService.Attach(mainWindow.StorageProvider);
        GetRequiredService<IPicaImageFileActions>().Attach(mainWindow.StorageProvider);
        virtualFileDropAttachmentService.Attach(mainWindow);
        s_singleInstanceCoordinator?.AttachActivationHandler(
            () => ActivateMainWindowAsync(windowStateService));

        if (mainWindow.Clipboard is not null)
        {
            clipboardAttachmentService.Attach(
                mainWindow.Clipboard,
                mainWindow.StorageProvider);
        }

        desktopLifetime.MainWindow = mainWindow;

        if (mainWindow.DataContext is MainWindowViewModel viewModel)
        {
            IApplicationUpdateRestartAttachmentService updateRestartAttachmentService =
                GetRequiredService<IApplicationUpdateRestartAttachmentService>();
            updateRestartAttachmentService.Attach(viewModel);
            IDataRootMigrationTargetAttachmentService migrationTargetAttachmentService =
                GetRequiredService<IDataRootMigrationTargetAttachmentService>();
            migrationTargetAttachmentService.Attach(viewModel);
        }

        StartMainWindowInitialization(mainWindow);
        AttachDesktopShutdownHandlers(
            desktopLifetime,
            GetRequiredService<IImageViewerWindowCloser>());
        _logger?.LogInformation("Atomic Art main window and desktop lifetime were configured.");
    }

    private static async Task ActivateMainWindowAsync(
        IWindowStateService windowStateService)
    {
        await Dispatcher.UIThread.InvokeAsync(
            windowStateService.ShowAndActivate,
            DispatcherPriority.Send);
    }

    private TService GetRequiredService<TService>()
        where TService : notnull
    {
        if (_serviceProvider is null)
        {
            throw new InvalidOperationException("Desktop service provider has not been created.");
        }

        return _serviceProvider.GetRequiredService<TService>();
    }

    private async Task FlushStateAndShutdownAsync(
        IClassicDesktopStyleApplicationLifetime desktopLifetime,
        IImageViewerWindowCloser viewerWindowCloser)
    {
        try
        {
            if (_serviceProvider is not null
                && desktopLifetime.MainWindow?.DataContext is IAppStateFlushTarget target)
            {
                IApplicationStateFlushService stateFlushService =
                    _serviceProvider.GetRequiredService<IApplicationStateFlushService>();
                await stateFlushService.FlushAsync(target, CancellationToken.None);
            }

            _logger?.LogInformation("Atomic Art desktop shutdown state flush completed.");
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Atomic Art desktop shutdown state flush failed.");
        }
        finally
        {
            await CloseViewerWindowsAsync(viewerWindowCloser);
            _isShutdownFlushCompleted = true;
            _isShutdownFlushRunning = false;
            desktopLifetime.Shutdown();
        }
    }

    private async Task CloseViewerWindowsAsync(IImageViewerWindowCloser viewerWindowCloser)
    {
        try
        {
            await viewerWindowCloser.CloseAllAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to close the embedded Pica viewer windows.");
        }
    }

    private void OnDesktopLifetimeShutdownRequested(
        IClassicDesktopStyleApplicationLifetime desktopLifetime,
        ShutdownRequestedEventArgs e,
        IImageViewerWindowCloser viewerWindowCloser)
    {
        if (_isShutdownFlushCompleted)
        {
            return;
        }

        if (_isShutdownFlushRunning)
        {
            e.Cancel = true;
            _logger?.LogDebug("Duplicate desktop shutdown request ignored while state flush is running.");
            return;
        }

        e.Cancel = true;
        _isShutdownFlushRunning = true;
        _logger?.LogInformation("Atomic Art desktop shutdown was requested.");
        _ = FlushStateAndShutdownAsync(desktopLifetime, viewerWindowCloser);
    }

    private void OnDesktopLifetimeExit(object? sender, ControlledApplicationLifetimeExitEventArgs e)
    {
        s_singleInstanceCoordinator?.DetachActivationHandler();
        _toolTipResourceBinding?.Dispose();
        _toolTipResourceBinding = null;

        if (_serviceProvider is not null)
        {
            _logger?.LogInformation("Atomic Art desktop process is exiting.");
            _serviceProvider.Dispose();
            _serviceProvider = null;
            _logger = null;
        }
    }
}
