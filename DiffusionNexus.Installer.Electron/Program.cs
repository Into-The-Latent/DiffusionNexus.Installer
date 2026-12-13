using DiffusionNexus.Installer.Core;
using DiffusionNexus.Installer.Electron.Endpoints;
using DiffusionNexus.Installer.Electron.Services;
using DiffusionNexus.Installer.SDK.Catalog;
using DiffusionNexus.Installer.SDK.Models.History;
using DiffusionNexus.Installer.SDK.Services;
using DiffusionNexus.Installer.SDK.Services.History;
using DiffusionNexus.Installer.SDK.Services.Installation;
using DiffusionNexus.Installer.SDK.Services.Settings;
using ElectronNET.API;
using ElectronNET.API.Entities;

// NOTE: DiffusionNexus.Installer.Electron.Components is deliberately NOT imported: its `App`
// component collides with ElectronNET.API.App. The Blazor root is fully qualified below instead.
using BlazorApp = DiffusionNexus.Installer.Electron.Components.App;

// The release script asks the PACKAGED app what it contains and ships the answer as
// build-info.json. Before any host, logger or window exists: this must print one JSON object and
// nothing else, and exit 0 - or, for a build that must not be released, its reason on stderr and
// exit 1.
if (BuildInfo.Handles(args))
{
    Environment.ExitCode = BuildInfo.Run(Console.Out, Console.Error, BuildInfo.Create);
    return;
}

var builder = WebApplication.CreateBuilder(args);

// Static web assets -- app.css, the scoped-CSS bundle, and blazor.web.js itself -- live in the
// build manifest, not physically under wwwroot. ASP.NET loads that manifest automatically ONLY in
// the Development environment, and this project sets NoDefaultLaunchSettingsFile, so there is no
// launchSettings.json to set ASPNETCORE_ENVIRONMENT and the app always starts in Production.
// Without this call every static asset 404s when running from build output: the UI renders
// completely unstyled AND blazor.web.js never loads, so the circuit never starts and not a single
// button works. It only looked fine in a published build, where publish copies the assets into
// wwwroot for real. Safe to call unconditionally -- it is a no-op when the manifest is absent,
// which is exactly the published case.
builder.WebHost.UseStaticWebAssets();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddElectron();

// SDK core services. IGitService/IPythonService/IProcessRunner are not registered by
// AddInstallationServices -- the host owns them, exactly as the 2.x app does.
builder.Services.AddSingleton<IProcessRunner, ProcessRunner>();
builder.Services.AddSingleton<IGitService, GitService>();
builder.Services.AddSingleton<IPythonService, PythonService>();
builder.Services.AddInstallationServices();
builder.Services.AddSingleton<IInstallationOrchestrator, InstallationOrchestrator>();
builder.Services.AddDiffusionNexusUserSettings();

// The install history every app on this PC shares (#51), and the name this one writes into it. Both
// stay here on purpose, not in AddInstallerCore or AddInstallerHostServices: the DI tests build from
// those and run a real session, which would then write into the user's real history folder.
builder.Services.AddDiffusionNexusInstallHistory();
builder.Services.AddSingleton(new InstallRunApp("Easy Workload Installer", AppVersion.Display));

builder.Services.AddDiffusionNexusCatalog(options =>
{
    // The installer ships the catalog it was built against, so a machine with no catalog yet
    // still has a full workload list before it ever reaches the network.
    var assembly = typeof(Program).Assembly;
    options.EmbeddedArchive = () => assembly.GetManifestResourceStream("catalog.zip")!;
    options.EmbeddedManifest = () => assembly.GetManifestResourceStream("manifest.json")!;

    // Point at a catalog checkout to test content changes before publishing them. A missing
    // path warns and falls back rather than failing to start.
    options.LocalOverridePath = Environment.GetEnvironmentVariable("DIFFUSIONNEXUS_CATALOG_PATH");
});

builder.Services.AddInstallerCore();

// The host-owned services -- prompts, the folder picker, the updater log, the feedback relay.
// In an extension method rather than loose statements here, because nothing in this file is
// reachable from a test: it is top-level statements in an executable with its own generated Main.
// Dropping the feedback registration used to leave the whole suite green (every bUnit fixture
// registers its own mock) while the app threw on the first screen. See
// DependencyInjectionTests.Host_services_the_screens_depend_on_resolve.
builder.Services.AddInstallerHostServices();

// The Electron shell is only spun up when the app is launched through Electron; running the
// project directly still serves the Blazor UI in a browser, which keeps plain `dotnet run`
// useful for UI work without paying Electron startup on every iteration.
builder.UseElectron(args, async (IServiceProvider services) =>
{
    var options = new BrowserWindowOptions
    {
        Title = "Easy Workload Installer - Into the Latent",
        Icon = AppBranding.WindowIconPath,
        Width = 1100,
        Height = 800,
        MinWidth = 900,
        MinHeight = 650,
        Center = true,

        // Blazor negotiates its own SignalR circuit after first paint; without this the window
        // is shown before the circuit is live and the user sees a blank frame.
        IsRunningBlazor = true,

        // Shown from OnReadyToShow instead, so the window never appears unpainted.
        Show = false
    };

    // macOS puts the menu in the system bar, so there is no in-window bar to hide there.
    if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
    {
        options.AutoHideMenuBar = true;
    }

    var window = await Electron.WindowManager.CreateWindowAsync(options);
    window.OnReadyToShow += () => window.Show();

    // Wired once, here, rather than from a component -- see UpdaterLog for why.
    var log = services.GetRequiredService<UpdaterLog>();

    Electron.AutoUpdater.OnCheckingForUpdate += log.MarkChecking;
    Electron.AutoUpdater.OnUpdateNotAvailable += _ => log.MarkUpToDate();
    Electron.AutoUpdater.OnUpdateAvailable += info => log.MarkAvailable(info.Version);
    Electron.AutoUpdater.OnDownloadProgress += p => log.MarkProgress(p.Percent);
    Electron.AutoUpdater.OnError += error => log.MarkFailed(error);
    Electron.AutoUpdater.OnUpdateDownloaded += info => log.MarkUpdateReady(info.Version);

    // Check once at startup. An installer is a short-lived, occasionally-run app: if it waited
    // for the user to ask, most installs would simply never update. Fire-and-forget so a slow
    // or unreachable GitHub cannot delay the window appearing. Through AppUpdateChecker, never
    // the updater directly: it is what puts the check on the Stable or Preview channel, and it
    // never throws.
    var appUpdates = services.GetRequiredService<AppUpdateChecker>();
    _ = Task.Run(appUpdates.CheckAsync);
});

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAntiforgery();

app.MapStaticAssets();
app.MapWorkloadThumbnails();
app.MapRazorComponents<BlazorApp>()
    .AddInteractiveServerRenderMode();

app.Run();
