// AppDelegate.cs
//
// Avalonia iOS host for Purple Pen.

using Avalonia;
using Avalonia.iOS;
using Foundation;

namespace AvPurplePen.iOS
{
    /// <summary>
    /// Boots Avalonia under UIKit and registers Purple Pen mobile services.
    /// </summary>
    [Register("AppDelegate")]
    public sealed class AppDelegate : AvaloniaAppDelegate<App>
    {
        /// <summary>
        /// Customizes the Avalonia builder before the iOS host starts.
        /// </summary>
        /// <param name="builder">The Avalonia application builder.</param>
        /// <returns>The configured builder.</returns>
        protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
        {
            ApplicationStartup.InitializeForMobile(() => MobileTopLevelProvider.TopLevel);
            return base.CustomizeAppBuilder(builder)
                .LogToTrace();
        }
    }
}
