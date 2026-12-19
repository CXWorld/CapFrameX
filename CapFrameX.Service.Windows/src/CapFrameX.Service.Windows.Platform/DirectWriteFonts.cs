using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Windows.Platform;

/// <summary>The installed fonts, under the family names DirectWrite finds them by.</summary>
/// <remarks>
/// DirectWrite draws the overlay, and its families are not those of GDI or of the registry: it has the weights of a family
/// under one name, where the others list "Segoe UI Semibold" beside "Segoe UI". A design that names a family DirectWrite
/// does not know is drawn in another font.
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class DirectWriteFonts : IOverlayFonts
{
    private const string English = "en-us";

    /// <inheritdoc />
    public IReadOnlyList<string> GetNames()
    {
        var factory = DWriteCreateFactory(factoryType: 0, typeof(IFactory).GUID);

        try
        {
            factory.GetSystemFontCollection(out var fonts, checkForUpdates: true);

            try
            {
                var names = new List<string>();

                for (uint index = 0; index < fonts.GetFontFamilyCount(); index++)
                {
                    if (NameOf(fonts, index) is { Length: > 0 } name)
                    {
                        names.Add(name);
                    }
                }

                return names;
            }
            finally
            {
                Marshal.ReleaseComObject(fonts);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(factory);
        }
    }

    /// <summary>The English name, which every Windows finds the font by, or the first one there is.</summary>
    private static string? NameOf(IFontCollection fonts, uint index)
    {
        fonts.GetFontFamily(index, out var family);

        try
        {
            family.GetFamilyNames(out var names);

            try
            {
                names.FindLocaleName(English, out var at, out var exists);

                var which = exists ? at : 0;

                names.GetStringLength(which, out var length);

                var name = new char[length + 1];

                names.GetString(which, name, (uint)name.Length);

                return new string(name, 0, (int)length);
            }
            finally
            {
                Marshal.ReleaseComObject(names);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(family);
        }
    }

    [DllImport("dwrite.dll", ExactSpelling = true, PreserveSig = false)]
    [return: MarshalAs(UnmanagedType.Interface)]
    private static extern IFactory DWriteCreateFactory(int factoryType, [MarshalAs(UnmanagedType.LPStruct)] Guid iid);

    // The interfaces of dwrite.h as far as they are called, each method at its place.
    [ComImport]
    [Guid("b859ee5a-d838-4b5b-a2e8-1adc7d93db48")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFactory
    {
        void GetSystemFontCollection(out IFontCollection fontCollection, [MarshalAs(UnmanagedType.Bool)] bool checkForUpdates);
    }

    [ComImport]
    [Guid("a84cee02-3eea-4eee-a827-87c1a02a0fcc")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFontCollection
    {
        [PreserveSig]
        uint GetFontFamilyCount();

        void GetFontFamily(uint index, out IFontFamily fontFamily);
    }

    [ComImport]
    [Guid("da20d8ef-812a-4c43-9802-62ec4abd7add")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFontFamily
    {
        void GetFontCollection();

        [PreserveSig]
        uint GetFontCount();

        void GetFont();

        void GetFamilyNames(out ILocalizedStrings names);
    }

    [ComImport]
    [Guid("08256209-099a-4b34-b86d-c22b110e7771")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ILocalizedStrings
    {
        [PreserveSig]
        uint GetCount();

        void FindLocaleName([MarshalAs(UnmanagedType.LPWStr)] string localeName, out uint index, [MarshalAs(UnmanagedType.Bool)] out bool exists);

        void GetLocaleNameLength(uint index, out uint length);

        void GetLocaleName(uint index, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] char[] localeName, uint size);

        void GetStringLength(uint index, out uint length);

        void GetString(uint index, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] char[] stringBuffer, uint size);
    }
}
