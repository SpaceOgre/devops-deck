// Checks that an APK of the phone app is marked as a release. Without the mark it would never look for a newer version,
// and say nothing of it. From the repository's root, with the SDK of global.json and no package:
//
//   dotnet run tools/release/check-release-mark.cs -- <apk>
//
// It reads the mark where the app reads it: the attribute AssemblyMetadata("ReleaseBuild", "true") of the app's assembly
// in the file, after trimming. The APK keeps its assemblies in lib/<abi>/libassembly-store.so, each behind "XAZS", a number,
// its length and a Zstandard frame. A file it cannot read that way fails.

using System.Buffers.Binary;
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

const string Assembly = "DevOpsDeck.Android";
const int Largest = 64 * 1024 * 1024;

if (args is not [var apk])
{
    Console.Error.WriteLine("Give the APK.");
    return 2;
}

var marks = new List<bool>();
using (var zip = ZipFile.OpenRead(apk))
{
    foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith("lib/", StringComparison.Ordinal) && e.Name == "libassembly-store.so"))
    {
        using var bytes = new MemoryStream();
        using (var stream = entry.Open())
        {
            stream.CopyTo(bytes);
        }

        foreach (var assembly in Unpack(bytes.ToArray()))
        {
            if (Mark(assembly) is { } mark)
            {
                marks.Add(mark);
            }
        }
    }
}

var name = Path.GetFileName(apk);
if (marks.Count == 0)
{
    Console.Error.WriteLine($"{Assembly} was not found in {name}, so its ReleaseBuild mark cannot be read.");
    return 1;
}

if (marks.Contains(false))
{
    Console.Error.WriteLine($"{name} has lost its ReleaseBuild mark.");
    return 1;
}

Console.WriteLine($"{name} is marked as a release.");
return 0;

static IEnumerable<byte[]> Unpack(byte[] store)
{
    var at = 0;
    while (store.AsSpan(at).IndexOf("XAZS"u8) is >= 0 and var found)
    {
        at += found + 4;
        if (at + 8 > store.Length)
        {
            yield break;
        }

        var length = BinaryPrimitives.ReadInt32LittleEndian(store.AsSpan(at + 4));
        if (length is <= 0 or > Largest)
        {
            continue;
        }

        var to = new byte[length];
        using var frame = new ZstandardStream(new MemoryStream(store, at + 8, store.Length - at - 8), CompressionMode.Decompress);
        frame.ReadExactly(to);
        yield return to;
    }
}

// Whether the app's assembly has the mark; null for another assembly.
static bool? Mark(byte[] assembly)
{
    using var file = new PEReader(new MemoryStream(assembly));
    if (!file.HasMetadata)
    {
        return null;
    }

    var data = file.GetMetadataReader();
    var definition = data.GetAssemblyDefinition();
    if (data.GetString(definition.Name) != Assembly)
    {
        return null;
    }

    foreach (var handle in definition.GetCustomAttributes())
    {
        var attribute = data.GetCustomAttribute(handle);
        if (attribute.Constructor.Kind == HandleKind.MemberReference
            && data.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent is { Kind: HandleKind.TypeReference } parent
            && data.GetString(data.GetTypeReference((TypeReferenceHandle)parent).Name) == "AssemblyMetadataAttribute")
        {
            var value = data.GetBlobReader(attribute.Value);
            value.ReadUInt16();
            if (value.ReadSerializedString() == "ReleaseBuild" && value.ReadSerializedString() == "true")
            {
                return true;
            }
        }
    }

    return false;
}
