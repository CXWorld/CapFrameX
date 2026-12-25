using System;
using Microsoft.Win32;

namespace CapFrameX.Setup.Actions.Tests;

/// <summary>Registry hives of a test's own: keys below HKEY_CURRENT_USER\Software, which go with it.</summary>
internal sealed class Hives : IDisposable
{
    private readonly string _path = @"Software\cfx-setup-test-" + Guid.NewGuid().ToString("N");

    public RegistryKey Of(string name) => Registry.CurrentUser.CreateSubKey(_path + "\\" + name);

    public void Set(string hive, string key, string name, object value)
    {
        using var opened = Registry.CurrentUser.CreateSubKey($@"{_path}\{hive}\{key}");
        opened.SetValue(name, value);
    }

    public string[] Names(string hive, string key)
    {
        using var opened = Registry.CurrentUser.OpenSubKey($@"{_path}\{hive}\{key}");

        return opened?.GetValueNames() ?? [];
    }

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_path, throwOnMissingSubKey: false);
}
