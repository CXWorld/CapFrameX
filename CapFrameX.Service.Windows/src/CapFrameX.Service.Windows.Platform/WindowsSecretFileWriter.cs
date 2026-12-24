using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Core.Security;

namespace CapFrameX.Service.Windows.Platform;

/// <summary>
/// Writes a file whose access control list names the current user and nobody else.
/// </summary>
/// <remarks>
/// Inheritance is switched off rather than merely added to: a runtime directory that inherits
/// "Users: read" from its parent would hand the session token to every account on the machine, and
/// the inherited entry survives any rule this class adds.
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class WindowsSecretFileWriter : ISecretFileWriter
{
    /// <inheritdoc />
    public void Write(string path, string content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(content);

        var user = WindowsIdentity.GetCurrent().User
            ?? throw new InvalidOperationException("The current identity has no user SID.");

        var security = new FileSecurity();

        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(user);
        security.AddAccessRule(new FileSystemAccessRule(
            user,
            FileSystemRights.Read | FileSystemRights.Write | FileSystemRights.Delete,
            AccessControlType.Allow));

        // A new file that has the permissions from its first moment on, and written through what was opened then: neither is a file somebody
        // else put there in between.
        UserFiles.Use(path, () =>
        {
            File.Delete(path);

            using var file = new FileInfo(path).Create(
                FileMode.CreateNew, FileSystemRights.WriteData, FileShare.None, bufferSize: 4096, FileOptions.None, security);
            file.Write(Encoding.UTF8.GetBytes(content));
        });
    }
}
