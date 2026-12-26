namespace CapFrameX.EventAggregation.Messages
{
	public abstract class AppMessages
	{
		public class OpenLoginWindow { }

		public class LoginState
		{
			public bool IsLoggedIn { get; }

			public LoginState(bool loggedIn)
			{
				IsLoggedIn = loggedIn;
			}
		}

		public class CloudFolderChanged	{ }

		public class SelectCloudFolder { }

		/// <summary>
		/// Published by the shell whenever its content becomes visible or invisible
		/// (minimized or hidden to the tray). Deliberately based on visibility, not
		/// focus: CapFrameX may run on a second monitor while a game holds the focus.
		/// </summary>
		public class ShellVisibilityChanged
		{
			public bool IsContentVisible { get; }

			public ShellVisibilityChanged(bool isContentVisible)
			{
				IsContentVisible = isContentVisible;
			}
		}

		/// <summary>
		/// Published after CapFrameX changed the Vulkan layer registration (the portable
		/// version's startup prompt or the removal), so the Info tab, the startup page, shows the new state.
		/// </summary>
		public class VulkanLayerRegistrationChanged { }

		/// <summary>
		/// Published by the Info tab of the portable version to remove its Vulkan layer registration.
		/// </summary>
		public class UnregisterVulkanLayer { }
	}
}
