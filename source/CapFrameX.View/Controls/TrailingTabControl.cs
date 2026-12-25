using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace CapFrameX.View.Controls
{
    /// <summary>
    /// A tab control whose <see cref="TabHeaderPanel.TrailingProperty">trailing content</see> screen
    /// readers reach. WPF reports the tabs of a tab control and their content only; the buttons beside
    /// the tabs would exist for the mouse and the keyboard alone.
    /// </summary>
    public sealed class TrailingTabControl : TabControl
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        private sealed class Peer(TrailingTabControl owner) : TabControlAutomationPeer(owner)
        {
            protected override string GetClassNameCore() => nameof(TabControl);

            protected override List<AutomationPeer> GetChildrenCore()
            {
                var children = base.GetChildrenCore() ?? [];
                if (TabHeaderPanel.GetTrailing(Owner) is UIElement { Visibility: Visibility.Visible } trailing
                    && UIElementAutomationPeer.CreatePeerForElement(trailing) is { } peer)
                {
                    children.Add(peer);
                }

                return children;
            }
        }
    }
}
