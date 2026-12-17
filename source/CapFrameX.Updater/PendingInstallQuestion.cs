namespace CapFrameX.Updater
{
	/// <summary>Why a staged package needs the user's consent before it is installed.</summary>
	public enum PendingInstallQuestion
	{
		/// <summary>The package installs a version older than the running one.</summary>
		OlderVersion,

		/// <summary>The package is an MSI, whose version cannot be read from a signed version resource.</summary>
		UnverifiableVersion
	}
}
