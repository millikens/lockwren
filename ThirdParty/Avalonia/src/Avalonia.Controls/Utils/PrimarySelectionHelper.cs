using System;
using System.Threading.Tasks;
using Avalonia.Input.Platform;
using Avalonia.Logging;

namespace Avalonia.Controls.Utils;

internal static class PrimarySelectionHelper
{
    /// <summary>
    /// Publishes text to the primary selection clipboard, if available. Failures are logged.
    /// The text is only realized on platforms supporting the primary selection.
    /// </summary>
    /// <remarks>
    /// KeePass fork: does nothing. Selecting a revealed password with the mouse must not
    /// hand it to every other program; copying is always explicit.
    /// </remarks>
    public static Task PublishTextAsync(Control source, Func<string?> textFactory) => Task.CompletedTask;
}
