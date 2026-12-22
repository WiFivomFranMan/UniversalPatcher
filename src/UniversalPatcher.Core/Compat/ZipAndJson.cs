using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

// PhzFile.cs uses DotNetZip and System.Web's JavaScriptSerializer. DotNetZip is abandoned and has a
// published path-traversal vulnerability; System.Web is Windows-only. These cover the members PhzFile
// uses, on top of the .NET base library.
namespace Ionic.Zip
{
    /// <summary>A zip held in memory: read, replace or add entries, then save to a new file.</summary>
    public sealed class ZipFile : IDisposable
    {
        private readonly List<ZipEntry> entries = new List<ZipEntry>();

        public static ZipFile Read(string fileName)
        {
            ZipFile zip = new ZipFile();
            using (ZipArchive archive = System.IO.Compression.ZipFile.OpenRead(fileName))
            {
                foreach (ZipArchiveEntry e in archive.Entries)
                {
                    using (Stream s = e.Open())
                    using (MemoryStream ms = new MemoryStream())
                    {
                        s.CopyTo(ms);
                        zip.entries.Add(new ZipEntry(e.FullName, ms.ToArray(), e.LastWriteTime));
                    }
                }
            }
            return zip;
        }

        public ZipEntry this[string name]
        {
            get { return entries.Find(e => string.Equals(e.FileName, name, StringComparison.OrdinalIgnoreCase)); }
        }

        public void AddEntry(string name, byte[] content)
        {
            if (this[name] != null)
                throw new ArgumentException("The zip already has an entry named " + name + ".");
            entries.Add(new ZipEntry(name, content, DateTimeOffset.Now));
        }

        public void UpdateEntry(string name, byte[] content)
        {
            int i = entries.FindIndex(e => string.Equals(e.FileName, name, StringComparison.OrdinalIgnoreCase));
            ZipEntry entry = new ZipEntry(i >= 0 ? entries[i].FileName : name, content, DateTimeOffset.Now);
            if (i >= 0)
                entries[i] = entry;
            else
                entries.Add(entry);
        }

        public void Save(string fileName)
        {
            using (FileStream fs = new FileStream(fileName, FileMode.Create))
            using (ZipArchive archive = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                foreach (ZipEntry e in entries)
                {
                    ZipArchiveEntry target = archive.CreateEntry(e.FileName, CompressionLevel.Optimal);
                    target.LastWriteTime = e.LastModified;
                    using (Stream s = target.Open())
                        s.Write(e.Content, 0, e.Content.Length);
                }
            }
        }

        /// <summary>Everything is in memory and files are closed as soon as they are read or written.</summary>
        public void Dispose() { entries.Clear(); }
    }

    public sealed class ZipEntry
    {
        internal ZipEntry(string name, byte[] content, DateTimeOffset modified)
        {
            FileName = name;
            Content = content;
            LastModified = modified;
        }
        internal byte[] Content { get; }
        internal DateTimeOffset LastModified { get; }
        public string FileName { get; }
        public void Extract(Stream target) { target.Write(Content, 0, Content.Length); }
    }
}

namespace System.Web.Script.Serialization
{
    /// <summary>Reads JSON into the dictionaries, arrays and numbers the original serializer produced.</summary>
    public sealed class JavaScriptSerializer
    {
        public int MaxJsonLength { get; set; } = 2097152;

        public object DeserializeObject(string json)
        {
            if (json.Length > MaxJsonLength)
                throw new InvalidOperationException("The JSON is longer than MaxJsonLength.");
            using (JsonDocument doc = JsonDocument.Parse(json))
                return Convert(doc.RootElement);
        }

        private static object Convert(JsonElement e)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Object:
                    Dictionary<string, object> obj = new Dictionary<string, object>();
                    foreach (JsonProperty p in e.EnumerateObject())
                        obj[p.Name] = Convert(p.Value);
                    return obj;
                case JsonValueKind.Array:
                    return e.EnumerateArray().Select(Convert).ToArray();
                case JsonValueKind.String:
                    return e.GetString();
                case JsonValueKind.True:
                    return true;
                case JsonValueKind.False:
                    return false;
                case JsonValueKind.Number:
                    if (e.TryGetInt32(out int i)) return i;
                    if (e.TryGetInt64(out long l)) return l;
                    if (e.TryGetDecimal(out decimal d)) return d;
                    return e.GetDouble();
                default:
                    return null;
            }
        }
    }
}
