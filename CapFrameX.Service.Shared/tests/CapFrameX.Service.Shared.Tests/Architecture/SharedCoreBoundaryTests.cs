using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using CapFrameX.Service.Analysis;
using CapFrameX.Service.Api;
using CapFrameX.Service.Application.Demand;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Data;
using CapFrameX.Service.Records;
using CapFrameX.Service.OverlayEditor;
using CapFrameX.Service.Rendering;

namespace CapFrameX.Service.Shared.Tests.Architecture;

/// <summary>
/// The two services are only interchangeable as long as the shared core stays platform-neutral.
/// That rule is invisible in a diff - a single <c>OperatingSystem.IsWindows()</c> or one reference
/// to a platform assembly compiles fine and is caught by nobody - so it is asserted here.
/// </summary>
public sealed class SharedCoreBoundaryTests
{
    // Every assembly of CapFrameX.Service.Shared, not only the three at its centre: the API
    // library branched on the operating system in four places while this list left it out.
    private static readonly Assembly[] SharedAssemblies =
    [
        typeof(FrameSample).Assembly,
        typeof(IFrameSource).Assembly,
        typeof(DemandRegistry).Assembly,
        typeof(RecordFileReader).Assembly,
        typeof(AnalysisSettings).Assembly,
        typeof(CapFrameXDbContext).Assembly,
        typeof(CapFrameXApiExtensions).Assembly,
        typeof(OverlayPreviewRenderer).Assembly,
        typeof(OverlayEditorExtensions).Assembly,
    ];

    public static TheoryData<string> Shared =>
        new([.. SharedAssemblies.Select(a => a.GetName().Name!)]);

    private static Assembly Resolve(string name) =>
        SharedAssemblies.Single(a => a.GetName().Name == name);

    [Theory]
    [MemberData(nameof(Shared))]
    public void Shared_assembly_does_not_reference_a_platform_assembly(string assemblyName)
    {
        var referenced = Resolve(assemblyName)
            .GetReferencedAssemblies()
            .Select(a => a.Name!)
            .Where(n => n.StartsWith("CapFrameX.Service.Windows", StringComparison.Ordinal)
                     || n.StartsWith("CapFrameX.Service.Linux", StringComparison.Ordinal)
                     || n.StartsWith("CapFrameX.Service.Monitoring", StringComparison.Ordinal))
            .ToArray();

        Assert.True(
            referenced.Length == 0,
            $"{assemblyName} references platform assemblies: {string.Join(", ", referenced)}. "
            + "Platform work belongs behind a port in CapFrameX.Service.Core.Platform.");
    }

    [Theory]
    [MemberData(nameof(Shared))]
    public void Shared_assembly_does_not_branch_on_the_operating_system(string assemblyName)
    {
        // Checking referenced assembly names is not enough: RuntimeInformation and OperatingSystem
        // are type-forwarded to System.Runtime, so a using of either leaves the reference list
        // unchanged. The type references in the metadata are what actually name them.
        var forbidden = new[]
        {
            "System.Runtime.InteropServices.RuntimeInformation",
            "System.OperatingSystem",
        };

        var used = TypeReferences(Resolve(assemblyName))
            .Where(t => forbidden.Contains(t, StringComparer.Ordinal))
            .Distinct()
            .ToArray();

        Assert.True(
            used.Length == 0,
            $"{assemblyName} uses {string.Join(", ", used)}. Composition is a compile-time property "
            + "of the host; the shared core must not ask which operating system it is on.");
    }

    /// <summary>Every type the assembly references from outside itself, as namespace-qualified names.</summary>
    private static IEnumerable<string> TypeReferences(Assembly assembly)
    {
        using var stream = File.OpenRead(assembly.Location);
        using var peReader = new PEReader(stream);
        var metadata = peReader.GetMetadataReader();

        foreach (var handle in metadata.TypeReferences)
        {
            var reference = metadata.GetTypeReference(handle);
            var ns = metadata.GetString(reference.Namespace);
            var name = metadata.GetString(reference.Name);
            yield return string.IsNullOrEmpty(ns) ? name : ns + "." + name;
        }
    }

    [Theory]
    [MemberData(nameof(Shared))]
    public void Shared_assembly_declares_no_platform_specific_api(string assemblyName)
    {
        // On the assembly, on a type or on a single member: a method marked for one operating
        // system is how the import suggestions carried Windows knowledge into the shared core.
        var assembly = Resolve(assemblyName);
        var marked = new List<string>();

        if (IsPlatformSpecific(assembly.GetCustomAttributesData()))
        {
            marked.Add(assemblyName);
        }

        foreach (var type in LoadableTypes(assembly))
        {
            if (IsPlatformSpecific(type.GetCustomAttributesData()))
            {
                marked.Add(type.FullName!);
            }

            marked.AddRange(type
                .GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(member => IsPlatformSpecific(member.GetCustomAttributesData()))
                .Select(member => $"{type.FullName}.{member.Name}"));
        }

        Assert.True(
            marked.Count == 0,
            $"{assemblyName} marks code for one operating system: {string.Join(", ", marked)}. "
            + "What only one platform can do belongs to that platform's host, behind a port.");
    }

    [Theory]
    [MemberData(nameof(Shared))]
    public void Shared_assembly_calls_no_native_library(string assemblyName)
    {
        // A P/Invoke names a library of one operating system; [LibraryImport] ends in one as well. The
        // rendering project calls the overlay's renderer, which has the same functions on both systems:
        // the host says which file it is, so that project passes here without naming one.
        var native = LoadableTypes(Resolve(assemblyName))
            .SelectMany(type => type
                .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(method => method.Attributes.HasFlag(MethodAttributes.PinvokeImpl))
                .Select(method => $"{type.FullName}.{method.Name}"))
            .ToArray();

        Assert.True(
            native.Length == 0,
            $"{assemblyName} calls native code: {string.Join(", ", native)}. Native libraries are loaded by a platform module.");
    }

    private static bool IsPlatformSpecific(IEnumerable<CustomAttributeData> attributes) =>
        attributes.Any(attribute => attribute.AttributeType.Name
            is "SupportedOSPlatformAttribute" or "UnsupportedOSPlatformAttribute" or "SupportedOSPlatformGuardAttribute");

    private static IEnumerable<Type> LoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            return exception.Types.Where(type => type is not null)!;
        }
    }

    [Fact]
    public void The_platform_ports_are_the_ones_the_hosts_are_known_to_implement()
    {
        // Every interface of the namespace is a port, and the list is spelled out: a port added
        // without a look at both composition roots fails here first.
        var ports = typeof(IFrameSource).Assembly
            .GetExportedTypes()
            .Where(type => type.IsInterface && type.Namespace == "CapFrameX.Service.Core.Platform")
            .Select(type => type.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
        [
            "IAppPaths",
            "IFileTrash",
            "IFrameSource",
            "IFrameSubscription",
            "IHotkeyBackend",
            "IInstallation",
            "ILegacyCaptureLocator",
            "IOverlayBackend",
            "IOverlayFonts",
            "IOverlayPreviewRenderer",
            "IPlatformInfo",
            "IPlatformLifecycle",
            "IPrivilegeInfo",
            "ISoundPlayer",
            "ISystemInfoProvider",
            "ITelemetrySource",
        ],
            ports);
    }
}
