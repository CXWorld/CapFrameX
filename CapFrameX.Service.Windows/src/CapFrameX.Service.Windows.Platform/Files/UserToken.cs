using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace CapFrameX.Service.Windows.Platform.Files;

/// <summary>
/// The rights the user has without a prompt, made out of those of this process.
/// </summary>
/// <remarks>
/// <para>
/// Out of its own and not taken from the desktop's Explorer. That one belongs to another logon session, whose drive letters any program of the
/// user can redefine, and it need not be running. This one is the same user in the session of the service, with the group of the
/// administrators and every privilege taken away and the integrity of an ordinary program, which cannot be given back.
/// </para>
/// </remarks>
[SupportedOSPlatform("windows")]
internal static partial class UserToken
{
    /// <summary>The integrity of an ordinary program.</summary>
    public const string Medium = "S-1-16-8192";

    /// <summary>One below it, for a test: without administrator rights the test itself has the one above.</summary>
    public const string Low = "S-1-16-4096";

    // CreateRestrictedToken: no privileges, and the administrative groups count for denials only.
    private const uint DisableMaxPrivilege = 0x1;
    private const uint LuaToken = 0x4;

    private const int TokenOwner = 4;
    private const int TokenDefaultDacl = 6;
    private const int TokenIntegrityLevel = 25;
    private const uint IntegrityGroup = 0x20;
    private const int Impersonation = 2;

    /// <summary>Makes it.</summary>
    /// <param name="integrity">Its integrity.</param>
    /// <returns>For <see cref="WindowsIdentity.RunImpersonated(SafeAccessTokenHandle, Action)"/>.</returns>
    /// <exception cref="Win32Exception">Windows did not let it.</exception>
    /// <exception cref="InvalidOperationException">It is an administrator's all the same.</exception>
    public static SafeAccessTokenHandle Create(string integrity = Medium)
    {
        using var own = WindowsIdentity.GetCurrent(TokenAccessLevels.Query | TokenAccessLevels.Duplicate | TokenAccessLevels.Impersonate
            | TokenAccessLevels.AssignPrimary | TokenAccessLevels.AdjustDefault);
        var user = own.User ?? throw new InvalidOperationException("The service runs as nobody.");

        Check(CreateRestrictedToken(own.AccessToken, DisableMaxPrivilege | LuaToken, 0, 0, 0, 0, 0, 0, out var restricted));

        using (restricted)
        {
            // What it creates is the user's, as if one of his programs had made it, and not the administrators'.
            var userSid = new byte[user.BinaryLength];
            user.GetBinaryForm(userSid, 0);
            SetPointerTo(restricted, TokenOwner, userSid);
            SetPointerTo(restricted, TokenDefaultDacl, FullControlFor(user));
            SetIntegrity(restricted, new SecurityIdentifier(integrity));

            Check(DuplicateTokenEx(restricted, 0, 0, Impersonation, Impersonation, out var token));

            using var identity = new WindowsIdentity(token.DangerousGetHandle());

            if (new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            {
                token.Dispose();

                throw new InvalidOperationException("Windows left the administrator rights in it.");
            }

            return token;
        }
    }

    /// <summary>For a file in a folder that says nothing about who may use what is made in it.</summary>
    private static byte[] FullControlFor(SecurityIdentifier user)
    {
        var descriptor = new System.Security.AccessControl.RawSecurityDescriptor($"D:(A;;GA;;;{user.Value})(A;;GA;;;SY)");
        var list = new byte[descriptor.DiscretionaryAcl!.BinaryLength];
        descriptor.DiscretionaryAcl.GetBinaryForm(list, 0);

        return list;
    }

    /// <summary>TOKEN_OWNER and TOKEN_DEFAULT_DACL: a structure of one pointer.</summary>
    private static unsafe void SetPointerTo(SafeAccessTokenHandle token, int what, byte[] value)
    {
        fixed (byte* pinned = value)
        {
            var structure = (nint)pinned;
            Check(SetTokenInformation(token, what, &structure, (uint)sizeof(nint)));
        }
    }

    private static unsafe void SetIntegrity(SafeAccessTokenHandle token, SecurityIdentifier integrity)
    {
        var sid = new byte[integrity.BinaryLength];
        integrity.GetBinaryForm(sid, 0);

        fixed (byte* pinned = sid)
        {
            var label = new SidAndAttributes { Sid = (nint)pinned, Attributes = IntegrityGroup };
            Check(SetTokenInformation(token, TokenIntegrityLevel, &label, (uint)(sizeof(SidAndAttributes) + sid.Length)));
        }
    }

    private static void Check(bool done)
    {
        if (!done)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SidAndAttributes
    {
        public nint Sid;
        public uint Attributes;
    }

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateRestrictedToken(
        SafeAccessTokenHandle token, uint flags, uint disableCount, nint disable, uint privilegeCount, nint privileges, uint restrictCount, nint restrict,
        out SafeAccessTokenHandle restricted);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetTokenInformation(SafeAccessTokenHandle token, int what, void* value, uint length);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DuplicateTokenEx(
        SafeAccessTokenHandle token, uint access, nint attributes, int level, int type, out SafeAccessTokenHandle duplicate);
}
