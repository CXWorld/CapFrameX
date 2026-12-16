using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Shared.Tests.Platform;

/// <summary>
/// The installation is what its package declared, by the same rules on every platform.
/// </summary>
public sealed class InstallationTests : IDisposable
{
    private readonly string _program = Path.Combine(Path.GetTempPath(), "cfx-inst-" + Guid.NewGuid().ToString("N"), "lib");

    public InstallationTests() => Directory.CreateDirectory(_program);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path.GetDirectoryName(_program)!, recursive: true);
        }
        catch (IOException)
        {
            // A temp folder that outlives the run is not a test failure.
        }
    }

    [Fact]
    public void Without_a_manifest_nothing_manages_the_installation_and_its_files_are_beside_the_binaries()
    {
        var installation = Installation.Describe(_program, manifest: InstallationManifest.Read(_program, out var problem));

        Assert.Null(problem);
        Assert.Equal(InstallationKind.Unmanaged, installation.Kind);
        Assert.Null(installation.Packaging);
        Assert.Equal(_program, installation.ProgramDirectory);
        Assert.Equal(_program, installation.ResourceDirectory);
    }

    [Fact]
    public void An_installer_declares_a_machine_wide_installation()
    {
        Write("""{ "kind": "system", "packaging": "MSI" }""");

        var installation = Installation.Describe(_program, manifest: InstallationManifest.Read(_program, out var problem));

        Assert.Null(problem);
        Assert.Equal(InstallationKind.System, installation.Kind);
        Assert.Equal("msi", installation.Packaging);
        Assert.Equal(_program, installation.ResourceDirectory);
    }

    [Fact]
    public void A_package_that_keeps_its_shared_files_apart_says_where()
    {
        // /usr/lib/capframex beside /usr/share/capframex, as a distribution package lays it out.
        Write("""{ "kind": "system", "packaging": "deb", "resources": "../share" }""");

        var installation = Installation.Describe(_program, manifest: InstallationManifest.Read(_program, out _));

        Assert.Equal(Path.Combine(Path.GetDirectoryName(_program)!, "share"), installation.ResourceDirectory);
        Assert.Equal(_program, installation.ProgramDirectory);
    }

    [Fact]
    public void An_absolute_resource_folder_is_taken_as_it_is()
    {
        var shared = Path.Combine(Path.GetTempPath(), "cfx-shared-files");
        var manifest = new InstallationManifest(InstallationKind.System, "pacman", shared);

        Assert.Equal(shared, Installation.Describe(_program, manifest: manifest).ResourceDirectory);
    }

    [Fact]
    public void A_portable_installation_is_portable_whatever_lies_beside_it()
    {
        // Portable mode decides where the service writes; a manifest left in the folder by the
        // copy it was made from must not turn it back into an installed one.
        var manifest = new InstallationManifest(InstallationKind.System, "msi", "elsewhere");

        var installation = Installation.Describe(_program, isPortable: true, manifest: manifest);

        Assert.Equal(InstallationKind.Portable, installation.Kind);
        Assert.Null(installation.Packaging);
        Assert.Equal(_program, installation.ResourceDirectory);
    }

    [Fact]
    public void A_copy_of_one_user_declares_itself_the_same_way()
    {
        // An AppImage, a folder unpacked into the home directory: no second mechanism, the
        // packaging step writes the same file.
        Write("""{ "kind": "user", "packaging": "appimage" }""");

        var installation = Installation.Describe(_program, manifest: InstallationManifest.Read(_program, out _));

        Assert.Equal(InstallationKind.User, installation.Kind);
        Assert.Equal("appimage", installation.Packaging);
    }

    [Theory]
    [InlineData("""{ "kind": "portable" }""", "names no kind")]
    [InlineData("""{ "kind": "flatpak" }""", "names no kind")]
    [InlineData("""{ "packaging": "msi" }""", "names no kind")]
    [InlineData("""[ "system" ]""", "not a JSON object")]
    [InlineData("""{ "kind": """, "not valid JSON")]
    public void A_manifest_this_service_cannot_read_is_not_half_understood(string content, string reason)
    {
        Write(content);

        var manifest = InstallationManifest.Read(_program, out var problem);

        Assert.Null(manifest);
        Assert.Contains(reason, problem, StringComparison.Ordinal);
        Assert.Equal(InstallationKind.Unmanaged, Installation.Describe(_program, manifest: manifest).Kind);
    }

    [Fact]
    public void A_manifest_may_carry_comments_and_other_casing()
    {
        Write("""
            {
              // written by the package
              "Kind": "USER",
              "Packaging": " tarball ",
            }
            """);

        var manifest = InstallationManifest.Read(_program, out var problem);

        Assert.Null(problem);
        Assert.Equal(new InstallationManifest(InstallationKind.User, "tarball"), manifest);
    }

    private void Write(string content) => File.WriteAllText(Path.Combine(_program, InstallationManifest.FileName), content);
}
