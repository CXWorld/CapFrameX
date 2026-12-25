using System.Diagnostics;
using System.Security.Principal;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Core.Security;
using CapFrameX.Service.Windows.Platform.Files;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Windows.Platform.Tests.Files;

/// <summary>
/// What the service writes and deletes by itself, in folders a program of the user can put a link in the place of (Windows service plan 4,
/// rule 9).
/// </summary>
[Collection(UserRightsCollection.Name)]
public sealed class UserRightsTests : IDisposable
{
    private readonly LessUser _user = new();

    public void Dispose() => _user.Dispose();

    private WindowsAppPaths Paths => new(portableRoot: _user.Home);

    /// <summary>Everything the service does to a file, by its name; the file it needs is there.</summary>
    public static TheoryData<string> Everything => new([.. Operations.Keys]);

    private static readonly Dictionary<string, Action<string>> Operations = new()
    {
        ["write"] = folder => UserFiles.WriteText(Path.Combine(folder, "new.txt"), "x"),
        ["overwrite"] = folder => UserFiles.WriteText(Path.Combine(folder, "there.txt"), "x"),
        ["write and wait"] = folder => UserFiles.WriteTextAsync(Path.Combine(folder, "new.txt"), "x").GetAwaiter().GetResult(),
        ["delete"] = folder => UserFiles.Delete(Path.Combine(folder, "there.txt")),
        ["move over"] = folder => UserFiles.Move(Path.Combine(folder, "other.txt"), Path.Combine(folder, "there.txt")),
        ["create a folder"] = folder => UserFiles.CreateFolder(Path.Combine(folder, "deep", "down")),
        ["open"] = folder => UserFiles.Open(Path.Combine(folder, "new.txt"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None).Dispose(),
        ["try to write"] = UserFiles.RequireWritableFolder,
        ["hold"] = folder => HeldFolder.Hold(folder).Dispose(),
        ["a secret"] = folder => new WindowsSecretFileWriter().Write(Path.Combine(folder, "there.txt"), "x"),
    };

    private string Victim()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_user.Admins, "Victim")).FullName;
        File.WriteAllText(Path.Combine(folder, "there.txt"), "of an administrator");
        File.WriteAllText(Path.Combine(folder, "other.txt"), "of an administrator as well");

        return folder;
    }

    [Theory]
    [MemberData(nameof(Everything))]
    public void Nothing_happens_behind_a_link_where_the_user_may_do_nothing(string operation)
    {
        var victim = Victim();
        var before = LessUser.Contents(_user.Admins);

        // As the last part of the way, and in the middle of it.
        var last = _user.Link(Path.Combine(_user.Home, "Logs"), victim);
        var middle = _user.Link(Path.Combine(_user.Home, "Configuration"), _user.Admins);

        Assert.ThrowsAny<UnauthorizedAccessException>(() => Operations[operation](last));
        Assert.ThrowsAny<UnauthorizedAccessException>(() => Operations[operation](Path.Combine(middle, "Victim")));
        Assert.Equal(before, LessUser.Contents(_user.Admins));

        // The test could have: it is not something else that stood in the way.
        UserFiles.UseAccess(new OwnFileAccess());
        Operations[operation](last);

        if (operation is not ("try to write" or "hold"))
        {
            Assert.NotEqual(before, LessUser.Contents(_user.Admins));
        }
    }

    [Theory]
    [MemberData(nameof(Everything))]
    public void A_link_of_the_users_own_to_a_folder_of_his_goes_on_working(string operation)
    {
        var elsewhere = _user.Folder("Another drive");
        File.WriteAllText(Path.Combine(elsewhere, "there.txt"), "his");
        File.WriteAllText(Path.Combine(elsewhere, "other.txt"), "his");

        Operations[operation](_user.Link(Path.Combine(_user.Home, "Captures"), elsewhere));
    }

    [Fact]
    public void Swapped_between_the_look_and_the_use_it_makes_no_difference()
    {
        var folder = _user.Folder("Configuration");
        var link = _user.Link(Path.Combine(_user.Home, "aside"), _user.Admins);
        var aside = Path.Combine(_user.Home, "aside of the folder");

        (int Written, int Refused, int Hits) Race(TimeSpan duration, bool untilHit)
        {
            using var stop = new CancellationTokenSource();
            var swaps = Task.Run(() =>
            {
                while (!stop.IsCancellationRequested)
                {
                    Swap(folder, aside);
                    Swap(link, folder);
                    Swap(folder, link);
                    Swap(aside, folder);
                }
            });

            var (written, refused) = (0, 0);
            var clock = Stopwatch.StartNew();

            while (clock.Elapsed < duration && !(untilHit && File.Exists(Path.Combine(_user.Admins, "settings.json"))))
            {
                try
                {
                    // As the service writes its settings.
                    UserFiles.CreateFolder(folder);
                    UserFiles.WriteText(Path.Combine(folder, "settings.json.tmp"), "{}");
                    UserFiles.Move(Path.Combine(folder, "settings.json.tmp"), Path.Combine(folder, "settings.json"));
                    written++;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    refused++;
                }
            }

            stop.Cancel();
            swaps.GetAwaiter().GetResult();

            return (written, refused, Directory.GetFiles(_user.Admins).Length);
        }

        var asUser = Race(TimeSpan.FromSeconds(2), untilHit: false);

        Assert.True(asUser.Written > 0 && asUser.Refused > 0, $"no race: {asUser}");
        Assert.Equal(0, asUser.Hits);

        // With the service's own rights the same race puts the file there, so it is one.
        UserFiles.UseAccess(new OwnFileAccess());
        Assert.NotEqual(0, Race(TimeSpan.FromSeconds(20), untilHit: true).Hits);
    }

    private static void Swap(string from, string to)
    {
        while (true)
        {
            try
            {
                Directory.Move(from, to);

                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A file in it is open at this moment, or the service has just made a new folder of the name.
                if (Directory.Exists(to) && new DirectoryInfo(to).LinkTarget is null && new DirectoryInfo(from).Exists)
                {
                    try
                    {
                        Directory.Delete(to, recursive: true);
                    }
                    catch (Exception busy) when (busy is IOException or UnauthorizedAccessException)
                    {
                        // Next time.
                    }
                }
            }
        }
    }

    [Fact]
    public async Task The_rights_come_back_and_stay_with_the_work_that_waits()
    {
        var closed = Path.Combine(_user.Admins, "new.txt");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => UserFiles.UseAsync(closed, async () =>
        {
            await Task.Delay(20).ConfigureAwait(false);
            await Task.Yield();
            await File.WriteAllTextAsync(closed, "x");
        }));

        Assert.Throws<InvalidOperationException>(() => UserFiles.Use(closed, () => throw new InvalidOperationException()));

        // Outside of it the service is what it was, on this thread and on others.
        await Task.WhenAll(Enumerable.Range(0, 32).Select(number => Task.Run(() => File.WriteAllText(Path.Combine(_user.Admins, $"{number}.txt"), "x"))));
        Assert.Equal(32, Directory.GetFiles(_user.Admins).Length);
    }

    [Fact]
    public void What_is_left_of_the_rights_is_an_ordinary_programs()
    {
        using var token = UserToken.Create();
        using var identity = new WindowsIdentity(token.DangerousGetHandle());
        using var self = WindowsIdentity.GetCurrent();

        Assert.False(new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator));
        Assert.Equal(self.User, identity.User);
        Assert.Equal(self.User, identity.Owner);
        Assert.Equal(TokenImpersonationLevel.Impersonation, identity.ImpersonationLevel);

        // What he makes is his, and he can go on with it without the service.
        var file = Path.Combine(_user.Home, "his.txt");
        WindowsIdentity.RunImpersonated(token, () => File.WriteAllText(file, "x"));
        Assert.Equal(self.User, new FileInfo(file).GetAccessControl().GetOwner(typeof(SecurityIdentifier)));
    }

    [Fact]
    public void What_the_service_leaves_for_its_window_lands_nowhere_else()
    {
        var token = SessionToken.Generate();
        var store = new SessionTokenStore(Paths, new WindowsSecretFileWriter());

        foreach (var name in new[] { SessionTokenStore.FileName, ServiceEndpointFile.FileName, ServiceExitFile.FileName, ServiceInstance.FileName })
        {
            File.WriteAllText(Path.Combine(_user.Admins, name), "of an administrator");
        }

        var before = LessUser.Contents(_user.Admins);
        _user.Link(Paths.RuntimeDirectory, _user.Admins);

        Assert.ThrowsAny<UnauthorizedAccessException>(() => store.Publish(token));
        Assert.ThrowsAny<UnauthorizedAccessException>(store.Revoke);
        Assert.ThrowsAny<UnauthorizedAccessException>(() => ServiceEndpointFile.Publish(Paths, 1));
        Assert.ThrowsAny<UnauthorizedAccessException>(() => ServiceInstance.Claim(Paths));
        ServiceEndpointFile.Revoke(Paths);
        ServiceExitFile.Leave(Paths);
        ServiceExitFile.Clear(Paths);

        Assert.Equal(before, LessUser.Contents(_user.Admins));
    }

    [Fact]
    public void The_log_goes_nowhere_else_and_the_service_runs_without()
    {
        File.WriteAllText(Path.Combine(_user.Admins, ServiceLogFile.FileName), "of an administrator");
        File.WriteAllText(Path.Combine(_user.Admins, "CapFrameX.Service_001.log"), "of an administrator");
        var before = LessUser.Contents(_user.Admins);
        _user.Link(Paths.LogDirectory, _user.Admins);

        using (var log = new ServiceLogFile(Paths, SessionToken.Generate(), fileSize: 200))
        {
            for (var line = 0; line < 50; line++)
            {
                log.Write(LogLevel.Information, "A line that fills the file, so that the next one begins and the oldest goes.");
            }
        }

        Assert.Equal(before, LessUser.Contents(_user.Admins));
    }

    [Fact]
    public void A_log_that_is_swapped_for_a_link_while_it_is_written_ends_there()
    {
        using (var log = new ServiceLogFile(Paths, SessionToken.Generate(), fileSize: 300))
        {
            log.Write(LogLevel.Information, "The first line.");
            Assert.True(File.Exists(log.Path));

            // The open file holds the folder. It is the next one that is made by its name.
            Assert.ThrowsAny<IOException>(() => Directory.Move(Paths.LogDirectory, Paths.LogDirectory + " aside"));
        }

        Directory.Move(Paths.LogDirectory, Paths.LogDirectory + " aside");
        _user.Link(Paths.LogDirectory, _user.Admins);

        using (var log = new ServiceLogFile(Paths, SessionToken.Generate(), fileSize: 300))
        {
            log.Write(LogLevel.Information, "Nobody reads this.");
        }

        Assert.Empty(LessUser.Contents(_user.Admins));
    }

    [Fact]
    public async Task Nothing_is_recycled_that_the_user_could_not_delete()
    {
        var victim = Path.Combine(Victim(), "there.txt");
        var trash = new WindowsFileTrash();
        var before = LessUser.Contents(_user.Admins);
        var captures = _user.Folder("Captures");
        _user.Link(Path.Combine(captures, "more"), Path.GetDirectoryName(victim)!);

        foreach (var name in new[] { victim, Path.Combine(captures, "more", "there.txt"), Path.Combine(captures, "..", "Captures", "more", "there.txt") })
        {
            var result = await trash.MoveAsync(name);

            Assert.Equal(TrashOutcome.Failed, result.Outcome);
        }

        Assert.Equal(before, LessUser.Contents(_user.Admins));
    }

    [Fact]
    public async Task The_shell_gets_the_real_place_of_a_file_in_a_folder_that_stays()
    {
        // It works with the service's rights and goes by names. Between the look and its work the user may do what he can.
        var elsewhere = _user.Folder("Another drive");
        await File.WriteAllTextAsync(Path.Combine(elsewhere, "there.txt"), "his");
        var victim = Victim();
        var link = _user.Link(Path.Combine(_user.Home, "Captures"), elsewhere);
        string? given = null;

        var result = await new WindowsFileTrash(file =>
        {
            given = file;

            // The link leads to the administrators now, where a file has the same name.
            Directory.Delete(link, recursive: false);
            _user.Link(link, victim);
            Assert.ThrowsAny<IOException>(() => Directory.Move(elsewhere, elsewhere + " aside"));

            return (0, false);
        }).MoveAsync(Path.Combine(link, "there.txt"));

        Assert.Equal(TrashOutcome.MovedToTrash, result.Outcome);
        Assert.Equal(Path.Combine(elsewhere, "there.txt"), given, ignoreCase: true);
    }

    [Fact]
    public async Task A_file_the_user_may_not_delete_stays_where_he_may_write()
    {
        // An administrator's file in the user's folder.
        var file = Path.Combine(_user.Folder("Captures"), "there.txt");
        await File.WriteAllTextAsync(file, "of an administrator");
        LessUser.HideFromUser(file);
        UserFiles.WriteText(Path.Combine(_user.Home, "Captures", "his.txt"), "x");

        var result = await new WindowsFileTrash(_ => throw new InvalidOperationException("The shell was asked.")).MoveAsync(file);

        Assert.Equal(TrashOutcome.Failed, result.Outcome);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task A_capture_behind_the_users_own_link_is_recycled()
    {
        var elsewhere = _user.Folder("Another drive");
        var file = Path.Combine(elsewhere, "cfx-recycle-test.json");
        await File.WriteAllTextAsync(file, "{}");
        _user.Link(Path.Combine(_user.Home, "Captures"), elsewhere);

        var result = await new WindowsFileTrash().MoveAsync(Path.Combine(_user.Home, "Captures", "cfx-recycle-test.json"));

        Assert.Equal((TrashOutcome.MovedToTrash, null), (result.Outcome, result.Error));
        Assert.Empty(Directory.GetFileSystemEntries(elsewhere));
    }

    [Fact]
    public void A_held_folder_stays_what_it_is()
    {
        var folder = Path.Combine(_user.Home, "CapFrameX", "hook", "x64");

        using (var held = HeldFolder.Hold(folder))
        {
            Assert.Equal(folder, held.Folder, ignoreCase: true);

            foreach (var part in new[] { folder, Path.GetDirectoryName(folder)!, Path.Combine(_user.Home, "CapFrameX"), _user.Home })
            {
                Assert.ThrowsAny<IOException>(() => Directory.Move(part, part + " aside"));
                Assert.ThrowsAny<Exception>(() => Directory.Delete(part, recursive: true));
                Assert.True(Directory.Exists(folder));
            }

            // Nor does it become a link where it is: it is not empty (ERROR_DIR_NOT_EMPTY).
            Assert.Equal(145, LessUser.TurnIntoLink(folder, _user.Admins));

            // Others may use it.
            File.WriteAllText(Path.Combine(folder, "other.dll"), "x");
            File.Delete(Path.Combine(folder, "other.dll"));
            Assert.Single(Directory.GetFileSystemEntries(folder));
        }

        Assert.Empty(Directory.GetFileSystemEntries(folder));

        // Afterwards it is a folder like others.
        Directory.Move(folder, folder + " aside");
        Assert.Equal(0, LessUser.TurnIntoLink(folder + " aside", _user.Admins));
        Assert.Equal(_user.Admins, new DirectoryInfo(folder + " aside").LinkTarget);
        Directory.Delete(folder + " aside", recursive: false);
        Assert.True(Directory.Exists(_user.Admins));
    }

    [Fact]
    public void A_folder_behind_a_link_is_held_where_it_is()
    {
        var elsewhere = _user.Folder("Another drive");
        var link = _user.Link(Path.Combine(_user.Home, "Captures"), elsewhere);

        using var held = HeldFolder.Hold(link);

        Assert.Equal(elsewhere, held.Folder, ignoreCase: true);
        Assert.ThrowsAny<IOException>(() => Directory.Move(elsewhere, elsewhere + " aside"));
    }

    [Fact]
    public void A_portable_copy_among_programs_uses_its_own_rights_and_only_there()
    {
        using var user = new LessUser(ownFolder: "Admins");

        UserFiles.WriteText(Path.Combine(user.Admins, "settings.json"), "{}");
        Assert.Null(user.Access.WhyNoDataFolder(Path.Combine(user.Admins, "Captures")));

        // Not beside it, not above it and not in a folder whose name begins like its own.
        Assert.ThrowsAny<UnauthorizedAccessException>(() => UserFiles.WriteText(Path.Combine(user.Others, "x.txt"), "x"));
        Assert.ThrowsAny<UnauthorizedAccessException>(() => UserFiles.WriteText(Path.Combine(user.Admins, "..", "Others", "x.txt"), "x"));
        Directory.CreateDirectory(user.Admins + "2");
        Assert.ThrowsAny<UnauthorizedAccessException>(() => UserFiles.WriteText(Path.Combine(user.Admins + "2", "x.txt"), "x"));
    }
}
