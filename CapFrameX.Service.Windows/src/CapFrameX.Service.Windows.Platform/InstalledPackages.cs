using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace CapFrameX.Service.Windows.Platform;

/// <summary>What Windows Installer has installed under the identity that all versions of CapFrameX share.</summary>
[SupportedOSPlatform("windows")]
internal static partial class InstalledPackages
{
    /// <summary>The upgrade code of 1.x, which 2.0's package has as well: installing one removes the other.</summary>
    private const string CapFrameX = "{05DC3AB5-BC82-4FEB-8624-61C39D0AC204}";

    private const int Success = 0;
    private const int NoMoreItems = 259;

    // A product code with its braces and the end of the string.
    private const int CodeLength = 39;

    /// <summary>Whether there is a version before 2.0. Where Windows does not say it clearly, there may be one.</summary>
    public static bool HasCapFrameX1() => HasCapFrameX1(Versions());

    /// <summary>The same for the versions of the installed packages; <c>null</c> for one that is not known, or in place of all of them.</summary>
    internal static bool HasCapFrameX1(IReadOnlyList<string?>? versions) =>
        versions is null || versions.Any(version => !Version.TryParse(version, out var installed) || installed.Major < 2);

    /// <summary>The version of each package; <c>null</c> where they could not be listed.</summary>
    internal static IReadOnlyList<string?>? Versions()
    {
        var versions = new List<string?>();
        var code = new char[CodeLength];

        for (var index = 0; ; index++)
        {
            switch (MsiEnumRelatedProducts(CapFrameX, 0, index, ref code[0]))
            {
                case Success:
                    versions.Add(VersionOf(code));
                    break;
                case NoMoreItems:
                    return versions;
                default:
                    return null;
            }
        }
    }

    private static string? VersionOf(char[] code)
    {
        var version = new char[64];
        var length = version.Length;

        return MsiGetProductInfo(ref code[0], "VersionString", ref version[0], ref length) == Success ? new string(version, 0, length) : null;
    }

    [LibraryImport("msi.dll", EntryPoint = "MsiEnumRelatedProductsW", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int MsiEnumRelatedProducts(string upgradeCode, int reserved, int index, ref char productCode);

    [LibraryImport("msi.dll", EntryPoint = "MsiGetProductInfoW", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int MsiGetProductInfo(ref char productCode, string property, ref char value, ref int length);
}
