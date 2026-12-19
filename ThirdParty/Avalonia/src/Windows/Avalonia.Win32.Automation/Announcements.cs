using System;
using Avalonia.Automation.Peers;
using Avalonia.Win32.Automation.Interop;

namespace Avalonia.Win32.Automation
{
    /// <summary>
    /// KeePass fork: lets the app have screen readers say something now, such
    /// as an error that has just appeared.
    /// </summary>
    /// <remarks>
    /// Upstream raises live-region events only from nodes that a UI Automation
    /// client has already asked for, so text a screen reader never looked at
    /// (an error line that was empty until now) is never said. A notification
    /// raised from the window's own host provider isn't delivered either. One
    /// raised from the element's node is.
    /// </remarks>
    public static class Announcements
    {
        /// <param name="peer">The element it's about, such as the error's text.</param>
        /// <param name="text">What to say.</param>
        /// <param name="important">Interrupts whatever is being said (an error).</param>
        /// <param name="activityId">A newer announcement replaces one with the same
        /// id that hasn't been said yet.</param>
        public static void Notify(AutomationPeer peer, string text, bool important, string activityId)
        {
            if (!UiaCoreProviderApi.UiaClientsAreListening() || AutomationNode.GetOrCreate(peer) is not { } node)
                return;
            try
            {
                UiaCoreProviderApi.UiaRaiseNotificationEvent(node, NotificationKindOther,
                    important ? NotificationProcessingImportantMostRecent : NotificationProcessingMostRecent,
                    text, activityId);
            }
            catch (EntryPointNotFoundException)
            {
                // Before Windows 10 version 1709
            }
        }

        private const int NotificationKindOther = 4;
        private const int NotificationProcessingImportantMostRecent = 1;
        private const int NotificationProcessingMostRecent = 3;
    }
}
