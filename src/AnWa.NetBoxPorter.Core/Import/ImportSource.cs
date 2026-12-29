using System.Text.Json.Nodes;

using AnWa.NetBoxPorter.Core.Export;
using AnWa.NetBoxPorter.Core.Keys;

namespace AnWa.NetBoxPorter.Core.Import;

/// <summary>One file of an import and its header.</summary>
public sealed record ImportFile(string Path, ExportHeader Header, int ObjectCount);

/// <summary>The objects of all files of an import, merged per type.</summary>
public sealed class ImportSet
{
    public List<ImportFile> Files { get; } = [];

    public SortedDictionary<string, List<JsonObject>> Objects { get; } = new(StringComparer.Ordinal);

    public int ObjectCount => Objects.Values.Sum(list => list.Count);

    /// <summary>The same files with only the objects of the given types.</summary>
    public ImportSet Only(IEnumerable<string> types)
    {
        ArgumentNullException.ThrowIfNull(types);
        var set = new ImportSet();
        set.Files.AddRange(Files);
        foreach (string type in types.Distinct(StringComparer.Ordinal))
        {
            if (Objects.TryGetValue(type, out List<JsonObject>? objects))
            {
                set.Objects[type] = objects;
            }
        }

        return set;
    }
}

/// <summary>Reads export files and folders for an import.</summary>
public static class ImportSource
{
    private static readonly string[] Extensions = [".json", ".yaml", ".yml"];

    /// <summary>
    /// Reads files and folders (every <c>.json</c>, <c>.yaml</c> and <c>.yml</c> file in a folder, not recursive) and
    /// merges their objects. The same object (type and <c>$id</c>) may occur in several files only with the same content.
    /// </summary>
    /// <exception cref="ExportFileException">A path does not exist, a file is not an export file, or objects conflict.</exception>
    public static ImportSet Load(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var set = new ImportSet();
        var seen = new Dictionary<(string Type, long Id), (string Canonical, string File)>();
        foreach (string path in paths)
        {
            IEnumerable<string> files;
            if (Directory.Exists(path))
            {
                files = Directory.EnumerateFiles(path)
                    .Where(f => Extensions.Contains(System.IO.Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                    .Order(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (!files.Any())
                {
                    throw new ExportFileException(L.F($"The folder “{path}” contains no JSON or YAML files."));
                }
            }
            else if (File.Exists(path))
            {
                files = [path];
            }
            else
            {
                throw new ExportFileException(L.F($"“{path}” does not exist."));
            }

            foreach (string file in files)
            {
                ExportDocument document = ExportFileWriter.Read(file);
                set.Files.Add(new ImportFile(file, document.Header, document.ObjectCount));
                foreach ((string type, List<JsonObject> objects) in document.Objects)
                {
                    if (!set.Objects.TryGetValue(type, out List<JsonObject>? list))
                    {
                        list = [];
                        set.Objects[type] = list;
                    }

                    foreach (JsonObject item in objects)
                    {
                        if (SourceId(item) is not { } id)
                        {
                            throw new ExportFileException(L.F($"“{file}”: an object of {type} has no “$id”."));
                        }

                        string canonical = JsonCanon.Of(item);
                        if (seen.TryGetValue((type, id), out var earlier))
                        {
                            if (earlier.Canonical != canonical)
                            {
                                throw new ExportFileException(L.F($"{type} $id {id} is in “{earlier.File}” and “{file}” with different content."));
                            }

                            continue;
                        }

                        seen[(type, id)] = (canonical, file);
                        list.Add(item);
                    }
                }
            }
        }

        foreach (List<JsonObject> list in set.Objects.Values)
        {
            list.Sort((a, b) => SourceId(a)!.Value.CompareTo(SourceId(b)!.Value));
        }

        return set;
    }

    /// <summary>The <c>$id</c> of an exported object, whatever number type the JSON or YAML reader gave it.</summary>
    public static long? SourceId(JsonObject item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item[ObjectNormalizer.IdKey] is JsonValue value
            && long.TryParse(value.ToJsonString(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long id)
            ? id
            : null;
    }
}
