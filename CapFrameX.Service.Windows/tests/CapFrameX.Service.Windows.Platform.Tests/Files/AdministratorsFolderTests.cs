using CapFrameX.Service.Windows.Platform.Files;

namespace CapFrameX.Service.Windows.Platform.Tests.Files;

/// <summary>Which programs of others the service, an administrator, may start.</summary>
public sealed class AdministratorsFolderTests
{
    [Fact]
    public void Not_one_the_user_can_change()
    {
        var folder = Directory.CreateTempSubdirectory("cfx-program-").FullName;

        try
        {
            File.WriteAllText(Path.Combine(folder, "RTSS.exe"), string.Empty);

            Assert.Contains("can ", AdministratorsFolder.WhoElseCanChange(folder));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData(@"\\localhost\no-such-share\RTSS")]
    [InlineData(@"C:\no such folder\RTSS")]
    public void Nor_one_that_cannot_be_looked_at(string folder) => Assert.NotNull(AdministratorsFolder.WhoElseCanChange(folder));

    [Fact]
    public void One_of_windows_is_only_an_administrators()
    {
        // Small, and there on every PC.
        Assert.Null(AdministratorsFolder.WhoElseCanChange(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Globalization")));
    }
}
