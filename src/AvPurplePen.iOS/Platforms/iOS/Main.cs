// Main.cs
//
// iOS process entry point.

using UIKit;

namespace AvPurplePen.iOS
{
    /// <summary>
    /// Starts the UIKit application loop with the Purple Pen app delegate.
    /// </summary>
    internal static class MainClass
    {
        /// <summary>
        /// Application entry point.
        /// </summary>
        /// <param name="args">Command-line arguments passed by iOS.</param>
        private static void Main(string[] args)
        {
            UIApplication.Main(args, null, typeof(AppDelegate));
        }
    }
}
