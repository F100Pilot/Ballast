using System.Collections.Frozen;

namespace DiskDoctor.Domain.Scanning;

/// <summary>What a file mostly is, for colouring the treemap by type (ui-design.md v2).</summary>
public enum ContentKind
{
    Other,
    Video,
    Image,
    Audio,
    Archive,
    Programs,
    Games,
    Code,
    Documents,
    VirtualDisks,
}

/// <summary>Classifies files by extension without allocating (span lookup into a frozen, case-insensitive table).</summary>
public static class ContentKinds
{
    public const int Count = 10;

    private static readonly FrozenDictionary<string, ContentKind> ByExtension = Build();
    private static readonly FrozenDictionary<string, ContentKind>.AlternateLookup<ReadOnlySpan<char>> Lookup =
        ByExtension.GetAlternateLookup<ReadOnlySpan<char>>();

    public static ContentKind Classify(ReadOnlySpan<char> fileName)
    {
        var dot = fileName.LastIndexOf('.');
        if (dot < 0 || dot == fileName.Length - 1)
        {
            return ContentKind.Other;
        }

        return Lookup.TryGetValue(fileName[(dot + 1)..], out var kind) ? kind : ContentKind.Other;
    }

    /// <summary>The kind with the most bytes, or Other when there are none.</summary>
    public static ContentKind Dominant(IReadOnlyList<long> bytesByKind)
    {
        ArgumentNullException.ThrowIfNull(bytesByKind);
        var best = ContentKind.Other;
        long max = 0;
        for (var i = 0; i < bytesByKind.Count; i++)
        {
            if (bytesByKind[i] > max)
            {
                max = bytesByKind[i];
                best = (ContentKind)i;
            }
        }

        return best;
    }

    private static FrozenDictionary<string, ContentKind> Build()
    {
        var map = new Dictionary<string, ContentKind>(StringComparer.OrdinalIgnoreCase);
        void Add(ContentKind kind, string extensions)
        {
            foreach (var ext in extensions.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                map[ext] = kind;
            }
        }

        Add(ContentKind.Video, "mp4 mkv avi mov wmv flv webm m4v mpg mpeg ts m2ts mts vob 3gp");
        Add(ContentKind.Image, "jpg jpeg png gif bmp tif tiff webp heic heif raw cr2 cr3 nef arw dng orf rw2 psd svg ico");
        Add(ContentKind.Audio, "mp3 flac wav aac m4a ogg opus wma aiff aif alac mid midi");
        Add(ContentKind.Archive, "zip 7z rar tar gz tgz bz2 xz zst iso cab");
        Add(ContentKind.Programs, "exe msi msix msixbundle appx appxbundle dll sys");
        Add(ContentKind.Games, "pak bsa ba2 vpk upk uasset umap pck wad dds gltf glb ktx2 bgl");
        Add(ContentKind.Code, "py pyc pyd whl js mjs cjs map json jar class cs go rs java c cpp h hpp o obj lib a node nupkg lock safetensors gguf onnx pt pth ckpt");
        Add(ContentKind.Documents, "pdf doc docx xls xlsx ppt pptx odt ods odp txt md rtf epub csv");
        Add(ContentKind.VirtualDisks, "vhdx vhd avhdx vmdk vdi qcow2");
        return map.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }
}
