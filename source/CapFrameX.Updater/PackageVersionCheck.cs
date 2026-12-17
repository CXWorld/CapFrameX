namespace CapFrameX.Updater
{
	/// <summary>What the version resource of a package says about the version it was announced as.</summary>
	public enum PackageVersionCheck
	{
		Matches,
		Different,

		/// <summary>An executable without a version resource.</summary>
		Missing,

		/// <summary>An MSI package, whose version is not in a signed version resource.</summary>
		Unverifiable
	}
}
