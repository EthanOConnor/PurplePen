// ApplicationStartup.cs
//
// Shared startup wiring for the Avalonia desktop and mobile hosts.

using Avalonia.Controls;
using Map_SkiaStd;
using Microsoft.Extensions.DependencyInjection;
using PurplePen;
using PurplePen.Graphics2D;
using PurplePen.MapModel;
using PurplePen.ViewModels;
using System;
using System.Globalization;
using System.IO;

namespace AvPurplePen
{
    /// <summary>
    /// Registers services and initializes process-wide Purple Pen settings before
    /// Avalonia creates the desktop window or mobile single view.
    /// </summary>
    internal static class ApplicationStartup
    {
        /// <summary>
        /// Initializes core services for the desktop application host.
        /// </summary>
#if !IOS
        public static void InitializeForDesktop()
        {
            Initialize(sp => new DialogService(App.MainWindow!));
        }
#endif

        /// <summary>
        /// Initializes core services for the iOS/mobile single-view host.
        /// </summary>
        /// <param name="topLevelAccessor">Returns the active mobile top level, once Avalonia has attached it.</param>
        public static void InitializeForMobile(Func<TopLevel?> topLevelAccessor)
        {
            Initialize(sp => new MobileDialogService(topLevelAccessor));
        }

        /// <summary>
        /// Registers services, user settings, UI language, and fonts common to
        /// every Avalonia host.
        /// </summary>
        /// <param name="dialogServiceFactory">Factory for the platform-specific dialog service.</param>
        private static void Initialize(Func<IServiceProvider, IDialogService> dialogServiceFactory)
        {
            RegisterServices(dialogServiceFactory);

            string userSettingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PurplePen", "PurplePenSettings.json");
            UserSettings.Initialize(userSettingsPath);

            InitUILanguage();
            FontDesc.InitializeFonts();
        }

        /// <summary>
        /// Initializes all the services that PurplePenCore and the Avalonia UI use.
        /// </summary>
        /// <param name="dialogServiceFactory">Factory for the platform-specific dialog service.</param>
        private static void RegisterServices(Func<IServiceProvider, IDialogService> dialogServiceFactory)
        {
            ServiceCollection services = new ServiceCollection();
            services.AddSingleton<IGraphicsBitmapLoader, SkiaBitmapGraphicsLoader>();
            services.AddSingleton<IBitmapGraphicsTargetProvider, SkiaBitmapGraphicsTargetProvider>();
            services.AddSingleton<IFontLoader>(SkiaFontLoader.Instance);
            services.AddSingleton<ITextMetrics, Skia_TextMetrics>();
            services.AddSingleton<IFileLoaderProvider, SkiaFileLoaderProvider>();
            services.AddSingleton<IPdfWriter, PdfWriter>();
            services.AddSingleton<IApplicationIdleService, ApplicationIdleServiceAdapter>();
            services.AddSingleton<IDialogService>(dialogServiceFactory);
            services.AddSingleton<IUILanguage, UILanguageService>();
            services.AddSingleton<IEventDispatcherService, EventDispatcherService>();

            ServiceProvider serviceProvider = services.BuildServiceProvider();
            Services.RegisterServiceProvider(serviceProvider);
        }

        /// <summary>
        /// Initializes the UI language from user settings. If there is no language
        /// set, keep the default language.
        /// </summary>
        private static void InitUILanguage()
        {
            string uiLanguage = UserSettings.Current.UILanguage;

            if (!string.IsNullOrEmpty(uiLanguage)) {
                try {
                    System.Threading.Thread.CurrentThread.CurrentUICulture = CultureInfo.GetCultureInfo(uiLanguage);
                }
                catch (Exception) { }        // Ignore problem -- e.g. this culture name isn't supported.
            }
        }
    }
}
