// MobileTopLevelProvider.cs
//
// Shares the active mobile TopLevel with services created before the root view exists.

using Avalonia.Controls;

namespace AvPurplePen
{
    /// <summary>
    /// Holds the current single-view top level so startup services can reach
    /// platform facilities such as the storage provider.
    /// </summary>
    internal static class MobileTopLevelProvider
    {
        /// <summary>
        /// Gets or sets the active mobile top level.
        /// </summary>
        public static TopLevel? TopLevel { get; set; }
    }
}
