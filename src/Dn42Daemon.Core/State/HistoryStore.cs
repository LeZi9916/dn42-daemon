using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Dn42Daemon.Core.State;

/// <summary>
/// Represents the History store.
/// </summary>
public sealed class HistoryStore
{
    /// <summary>
    /// Stores the  path.
    /// </summary>
    private readonly string _path;

    /// <summary>
    /// Initializes a new instance of the HistoryStore class.
    /// </summary>
    /// <param name="root">The root.</param>
    /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    public HistoryStore(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        _path = Path.Combine(Path.GetFullPath(root), "history.jsonl");
    }

    /// <summary>
    /// Appends the history store.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    public void Append(HistoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var typeInfo = GetTypeInfo<HistoryEntry>();
        var line = JsonSerializer.Serialize(entry, typeInfo);
        using var stream = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.WriteLine(line);
        writer.Flush();
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(_path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    /// <summary>Reads a page of operation history, newest entries first.</summary>
    /// <param name="limit">Maximum number of entries to return.</param>
    /// <param name="offset">Number of newer entries to skip.</param>
    /// <returns>History entries within the requested page.</returns>
    public IReadOnlyList<HistoryEntry> Read(int limit, int offset = 0)
    {
        if (limit < 1 || offset < 0 || !File.Exists(_path))
        {
            return [];
        }

        using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var entries = new List<HistoryEntry>();
        var buffer = new byte[8192];
        var line = new List<byte>();
        var discarded = false;
        var remaining = stream.Length;
        while (remaining > 0 && entries.Count < limit)
        {
            var count = (int)Math.Min(buffer.Length, remaining);
            remaining -= count;
            stream.Position = remaining;
            stream.ReadExactly(buffer.AsSpan(0, count));
            for (var index = count - 1; index >= 0 && entries.Count < limit; index--)
            {
                var value = buffer[index];
                if (value == (byte)'\n')
                {
                    ReadLine();
                }
                else if (line.Count < 64 * 1024)
                {
                    line.Add(value);
                }
                else
                {
                    discarded = true;
                }
            }
        }

        if (entries.Count < limit)
        {
            ReadLine();
        }

        return entries;

        void ReadLine()
        {
            if (!discarded && line.Count > 0)
            {
                line.Reverse();
                try
                {
                    var entry = JsonSerializer.Deserialize(
                        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(line), GetTypeInfo<HistoryEntry>());
                    if (entry is not null)
                    {
                        if (offset > 0)
                        {
                            offset--;
                        }
                        else
                        {
                            entries.Add(entry);
                        }
                    }
                }
                catch (JsonException)
                {
                }
            }

            line.Clear();
            discarded = false;
        }
    }

    /// <summary>
    /// Gets the type info.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    private static JsonTypeInfo<T> GetTypeInfo<T>()
    {
        return Dn42JsonContext.Default.GetTypeInfo(typeof(T)) as JsonTypeInfo<T>
               ?? throw new InvalidOperationException($"No JSON type info is registered for {typeof(T).FullName}.");
    }
}
