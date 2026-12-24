using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace CapFrameX.Service.Shared.Tests.Architecture;

/// <summary>
/// Which types of an assembly touch files themselves, read out of its code. Compiled into the tests of both services.
/// </summary>
internal static class FileUse
{
    // What opens, changes, lists or watches something by its name. Path is not among them, which only puts names together.
    private static readonly HashSet<string> Direct = new(StringComparer.Ordinal)
    {
        "System.IO.File", "System.IO.Directory", "System.IO.FileInfo", "System.IO.DirectoryInfo", "System.IO.FileStream",
        "System.IO.FileSystemInfo", "System.IO.FileSystemWatcher", "System.IO.StreamWriter", "System.IO.StreamReader",
        "System.IO.MemoryMappedFiles.MemoryMappedFile", "System.IO.Compression.ZipFile", "Microsoft.VisualBasic.FileIO.FileSystem",
    };

    private static readonly Dictionary<int, OpCode> Codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(code => (int)(ushort)code.Value);

    /// <summary>The types that do, by their full names; a type within another counts as that one.</summary>
    /// <param name="assembly">The assembly.</param>
    public static IReadOnlySet<string> TypesThatTouchFiles(Assembly assembly) => TypesThatTouchFiles(assembly.Location);

    /// <summary>The same of a file, which is not loaded.</summary>
    /// <param name="assembly">The assembly's file.</param>
    public static IReadOnlySet<string> TypesThatTouchFiles(string assembly)
    {
        using var stream = File.OpenRead(assembly);
        using var portable = new PEReader(stream);
        var metadata = portable.GetMetadataReader();
        var found = new HashSet<string>(StringComparer.Ordinal);

        foreach (var handle in metadata.TypeDefinitions)
        {
            foreach (var method in metadata.GetTypeDefinition(handle).GetMethods())
            {
                var address = metadata.GetMethodDefinition(method).RelativeVirtualAddress;

                if (address != 0 && Calls(portable.GetMethodBody(address).GetILBytes()!).Any(token => IsDirect(metadata, token)))
                {
                    found.Add(Outermost(metadata, handle));
                }
            }
        }

        return found;
    }

    private static bool IsDirect(MetadataReader metadata, int token)
    {
        var handle = MetadataTokens.EntityHandle(token);

        if (handle.Kind == HandleKind.MethodSpecification)
        {
            handle = metadata.GetMethodSpecification((MethodSpecificationHandle)handle).Method;
        }

        if (handle.Kind != HandleKind.MemberReference || metadata.GetMemberReference((MemberReferenceHandle)handle) is not { Parent.Kind: HandleKind.TypeReference } member)
        {
            return false;
        }

        var type = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        var name = $"{metadata.GetString(type.Namespace)}.{metadata.GetString(type.Name)}";

        // A stream that is open already is read and written whoever opened it.
        return Direct.Contains(name) && !(name is "System.IO.FileStream" or "System.IO.FileSystemInfo" && metadata.GetString(member.Name) != ".ctor");
    }

    private static string Outermost(MetadataReader metadata, TypeDefinitionHandle handle)
    {
        var type = metadata.GetTypeDefinition(handle);

        while (!type.GetDeclaringType().IsNil)
        {
            type = metadata.GetTypeDefinition(type.GetDeclaringType());
        }

        return $"{metadata.GetString(type.Namespace)}.{metadata.GetString(type.Name)}";
    }

    /// <summary>What a method calls, makes or takes the address of.</summary>
    private static IEnumerable<int> Calls(byte[] code)
    {
        for (var at = 0; at < code.Length;)
        {
            int value = code[at++];

            if (value == 0xFE)
            {
                value = (value << 8) | code[at++];
            }

            var operation = Codes[value];

            if (operation.OperandType is OperandType.InlineMethod or OperandType.InlineTok)
            {
                yield return BitConverter.ToInt32(code, at);
            }

            at += operation.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(code, at)),
                _ => 4,
            };
        }
    }
}
