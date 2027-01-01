using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NexGrades.App.Core;
using NexGrades.App.Core.SelectItems;
using NexGrades.App.Core.YearLock;
using NexGrades.App.Features.Classes;
using NexGrades.App.Features.Export;
using NexGrades.App.Features.Grades;
using NexGrades.App.Features.Home;
using NexGrades.App.Features.Onboarding;
using NexGrades.App.Features.SchoolYears;
using NexGrades.App.Features.Settings;
using NexGrades.App.Features.Students;
using NexGrades.App.Features.Subjects;
using NexGrades.App.Infrastructure;
using NexGrades.App.Localization;
using NexGrades.App.Shell;
using NexGrades.App.Storage;
using NexGrades.App.Theming;
using NexGrades.App.Updates;
using NexGrades.Data;
using NexGrades.Data.Services;
using NexGrades.Domain.Auditing;
using NexGrades.Domain.Classes;
using NexGrades.Domain.Export;
using NexGrades.Domain.Grades;
using NexGrades.Domain.Maintenance;
using NexGrades.Domain.Notes;
using NexGrades.Domain.Onboarding;
using NexGrades.Domain.SchoolYears;
using NexGrades.Domain.Students;
using NexGrades.Domain.Subjects;
using NexGrades.Domain.Time;
using Wpf.Ui;
using Wpf.Ui.DependencyInjection;
using SettingsViewModel = NexGrades.App.Features.Settings.SettingsViewModel;
using StudentsOverviewViewModel = NexGrades.App.Features.Students.StudentsOverviewViewModel;

namespace NexGrades.App.Extensions;

/// <summary>
/// Registers the App's services, pages and database with the host. This is the composition root: the DI graph
/// is defined here and nowhere else.
/// </summary>
public static class HostBuilderExtensions
{
    /// <summary>
    /// Registers the shell: the main window and its navigation, the dialog, snackbar and file services, the year
    /// lock, and the theme and update services. The application host service is registered first, so it stays the
    /// first hosted service and the main window shows before the update check is scheduled.
    /// </summary>
    /// <param name="services">The service collection to add the registrations to.</param>
    public static IServiceCollection AddShell(this IServiceCollection services)
    {
        _ = services
            .AddNavigationViewPageProvider()
            .AddHostedService<ApplicationHostService>()
            .AddSingleton<IThemeService, ThemeService>()
            .AddSingleton<INavigationService, NavigationService>()
            .AddSingleton<INavigationWindow, MainWindow>()
            .AddSingleton<MainWindowViewModel>()
            .AddSingleton<PageNavigator>()
            .AddSingleton<ISnackbarService, SnackbarService>()
            .AddSingleton<IContentDialogService, ContentDialogService>()
            .AddSingleton<AbandonedResetNotice>();

        services.AddSingleton<IUserService, UserService>();
        services.AddTransient<IFileSystemDialogService, WindowsFileSystemDialogService>();
        services.AddSingleton<IFileSaveDialogService, WindowsFileSaveDialogService>();
        services.AddSingleton<IFolderOpener, ExplorerFolderOpener>();

        services.AddSingleton<SchoolYearLockMonitor>();
        services.AddSingleton<IUnlockYearDialogService, UnlockYearDialogService>();
        services.AddSingleton<ISelectItemsDialogService, SelectItemsDialogService>();
        services.AddSingleton<YearLockViewModelFactory>();

        return services
            .AddThemeServices()
            .AddLanguageServices()
            .AddUpdateServices();
    }

    /// <summary>
    /// Registers the Domain: the clock, the closed-year audit interceptor and the business services. The services are
    /// transient, so each one opens its own short-lived <c>DbContext</c>.
    /// </summary>
    /// <param name="services">The service collection to add the registrations to.</param>
    public static IServiceCollection AddDomain(this IServiceCollection services)
    {
        // IClock is a singleton (see its remarks); the interceptor
        // is also a singleton — EF Core shares one interceptor instance across every DbContext it creates and
        // the interceptor itself is stateless per-context (state lives in a ConditionalWeakTable keyed by
        // DbContext instance).
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<ClosedYearAuditInterceptor>();
        services.AddTransient<EnrollmentService>();
        services.AddTransient<GradeService>();
        services.AddTransient<AssessmentService>();
        services.AddTransient<GradeSheetService>();
        services.AddTransient<RolloverService>();
        services.AddTransient<YearCloseService>();
        services.AddTransient<UnlockService>();
        services.AddTransient<SchoolYearService>();
        services.AddTransient<NoteService>();
        services.AddTransient<ClassService>();
        services.AddTransient<StudentService>();
        services.AddTransient<SubjectService>();
        services.AddTransient<SubjectAssignmentService>();
        services.AddTransient<OnboardingService>();
        services.AddTransient<GradeBucketService>();
        services.AddTransient<SubjectOverviewExportService>();
        services.AddTransient<NoteExportService>();
        return services;
    }

    /// <summary>
    /// Registers the pages and view models of every feature folder. WPF-UI navigation resolves them from the root
    /// provider, so they are registered here rather than created by hand. Lifetime rule: overview roots (Home,
    /// Classes, Students, Subjects, School year, Settings) are singletons; add/edit/detail pairs are transient so
    /// every visit starts fresh. Parameters travel through <c>PageNavigator</c>.
    /// </summary>
    /// <param name="services">The service collection to add the registrations to.</param>
    public static IServiceCollection AddFeatures(this IServiceCollection services)
    {
        // Home
        services.AddSingleton<HomePage>();
        services.AddSingleton<HomeViewModel>();

        // Classes
        services.AddSingleton<ClassesOverviewPage>();
        services.AddSingleton<ClassesOverviewViewModel>();
        services.AddTransient<ClassPage>();
        services.AddTransient<ClassViewModel>();
        services.AddTransient<ClassSubjectBucketsPage>();
        services.AddTransient<ClassSubjectBucketsViewModel>();

        // Students
        services.AddSingleton<StudentsOverviewPage>();
        services.AddSingleton<StudentsOverviewViewModel>();
        services.AddTransient<StudentPage>();
        services.AddTransient<StudentViewModel>();
        services.AddTransient<StudentGradesViewModel>();
        services.AddSingleton<IExportNotesDialogService, ExportNotesDialogService>();

        // Subjects
        services.AddSingleton<SubjectsOverviewPage>();
        services.AddSingleton<SubjectsOverviewViewModel>();
        services.AddTransient<SubjectClassAssigner>();
        services.AddTransient<SubjectDetailPage>();
        services.AddTransient<SubjectDetailViewModel>();

        // Grades
        services.AddTransient<GradeSheetPage>();
        services.AddTransient<GradeSheetViewModel>();

        // School years
        services.AddTransient<OnboardingPage>();
        services.AddTransient<OnboardingViewModel>();
        services.AddTransient<OnboardingCoordinator>();

        services.AddSingleton<SchoolYearPage>();
        services.AddSingleton<SchoolYearViewModel>();
        services.AddSingleton<ClosedYearsViewModel>();

        // Settings
        services.AddSingleton<SettingsPage>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<SettingsResetService>();
        services.AddSingleton<AppearanceSettingsViewModel>();
        services.AddSingleton<LanguageSettingsViewModel>();
        services.AddSingleton<DatabaseSettingsViewModel>();
        services.AddSingleton<IResetDatabaseDialogService, ResetDatabaseDialogService>();
        services.AddSingleton<UpdateSettingsViewModel>();

        // Export
        services.AddTransient<SubjectOverviewExcelWriter>();
        services.AddTransient<SubjectOverviewExporter>();
        services.AddTransient<NoteExcelWriter>();
        services.AddTransient<NoteExporter>();

        return services;
    }

    /// <summary>
    /// Registers the database location, the pooled <c>DbContext</c> factory, the migration service and the backup taken
    /// before a migration. It does not open the database: migrations run at startup, and only after the data folder has
    /// been prepared.
    /// </summary>
    /// <param name="builder">The host builder to configure.</param>
    public static HostApplicationBuilder AddDatabase(this HostApplicationBuilder builder)
    {
        var paths = AppDataPaths.CreateDefault(builder.Configuration[AppDataPaths.SettingsFileConfigurationKey]);
        var location = ResolveDatabaseLocation(builder.Configuration, builder.Environment, paths);
        builder.Services.AddSingleton<IAppDataPaths>(paths);
        builder.Services.AddSingleton(location);
        builder.Services.AddSingleton<LegacyDatabaseRelocator>();
        builder.Services.AddPooledDbContextFactory<AppDbContext>((serviceProvider, options) =>
            options
                .UseSqlite(location.ConnectionString)
                .AddInterceptors(serviceProvider.GetRequiredService<ClosedYearAuditInterceptor>()));
        builder.Services.AddTransient<DatabaseMigrationService>();
        builder.Services.AddSingleton(DatabaseBackupLocation.Resolve(builder.Configuration, location, paths));
        builder.Services.AddTransient<DatabaseBackupService>();
        builder.Services.AddTransient<MigrationBackupMarker>();
        builder.Services.AddTransient<DatabaseBackupComparer>();
        builder.Services.AddTransient<DatabaseResetService>();
        builder.Services.AddTransient<DatabaseResetCoordinator>();
        builder.Services.AddSingleton<StartupResetOutcome>();
        builder.Services.AddTransient<StartupDatabaseMigrator>();

        return builder;
    }

    /// <summary>
    /// A configured connection string wins (Development: <c>ConnectionStrings:sqlite</c> from Aspire; otherwise
    /// the <c>sqlite</c> key). With none configured, the database goes to the fixed per-user folder.
    /// </summary>
    private static DatabaseLocation ResolveDatabaseLocation(IConfiguration configuration, IHostEnvironment env, AppDataPaths paths)
    {
        var configured = env.IsDevelopment() ? configuration.GetConnectionString("sqlite") : configuration.GetValue<string>("sqlite");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return new DatabaseLocation(configured, IsOverride: true);
        }

        // Never fall back to the real per-user database in Development: a dev build could migrate the teacher's data.
        if (env.IsDevelopment())
        {
            throw new InvalidOperationException("ConnectionStrings:sqlite must be set in Development (Aspire or user secrets).");
        }

        var connection = new SqliteConnectionStringBuilder { DataSource = paths.DatabaseFilePath };
        return new DatabaseLocation(connection.ToString(), IsOverride: false);
    }

    /// <summary>
    /// Registers the colour theme: the WPF applier and the service that loads, applies and saves the preference. Both
    /// are singletons, so the window and the settings page share one state.
    /// </summary>
    private static IServiceCollection AddThemeServices(this IServiceCollection services)
    {
        services.AddSingleton<IThemeApplier, WpfThemeApplier>();
        services.AddSingleton<AppThemeService>();
        return services;
    }

    /// <summary>
    /// Registers the language service that loads and saves the preference. It is a singleton, so the startup code and
    /// the settings page share one state.
    /// </summary>
    private static IServiceCollection AddLanguageServices(this IServiceCollection services)
    {
        services.AddSingleton<AppLanguageService>();
        return services;
    }

    /// <summary>
    /// Registers the updater: the settings file, the feed options from the <c>Updates</c> section, the Velopack client,
    /// the coordinator with its window notice, and the check shortly after startup. All are singletons, so the notice
    /// and the settings page share one update state. Outside an installed app they resolve but stay inert.
    /// </summary>
    private static IServiceCollection AddUpdateServices(this IServiceCollection services)
    {
        services.AddOptions<UpdateFeedOptions>().BindConfiguration(UpdateFeedOptions.SectionName);
        services.AddSingleton<IUserSettingsStore, JsonUserSettingsStore>();
        services.AddSingleton<IUpdateClient, VelopackUpdateClient>();
        services.AddSingleton<UpdateCoordinator>();
        services.AddSingleton<UpdateNoticeViewModel>();
        services.AddSingleton<IAppShutdown, WpfAppShutdown>();
        services.AddSingleton<IAppRestarter, AppRestarter>();
        services.AddHostedService<UpdateStartupService>();
        return services;
    }
}
