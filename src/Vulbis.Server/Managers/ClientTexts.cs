using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Vulbis.Launcher;
using Microsoft.Data.Sqlite;

namespace Vulbis.Server.Managers;

/// <summary>
/// The client's own texts, read from its language files (StreamingAssets/Content/I18n): names in the
/// language of whoever is to read them, while world.db has them in Spanish alone.
/// </summary>
/// <remarks>
/// A file is three bytes of header, how many texts there are, a pair of key and offset for each, and
/// the texts: UTF-8 behind a length of seven bits a byte.
/// </remarks>
internal static class ClientTexts
{
    private const int CountAt = 3, IndexAt = 7, EntrySize = 8;

    /// <summary>The language of the server itself: its journal, its window, its replies to whoever speaks none of its others.</summary>
    internal const string ServerLanguage = "en";

    /// <summary>The language of world.db's names.</summary>
    private const string Own = "es";

    private static readonly ConcurrentDictionary<string, Lazy<LanguageFile?>> Files = new();
    private static readonly ConcurrentDictionary<(string Name, string Language), string> Known = new();

    /// <summary>A name of world.db as the client writes it in another language, or itself when there is no telling.</summary>
    internal static string Translate(string name, string language)
    {
        if (name.Length == 0 || language == Own) return name;
        return Known.GetOrAdd((name, language), wanted =>
            FileOf(Own)?.KeyOf(wanted.Name) is { } key && FileOf(wanted.Language)?.Read(key) is { Length: > 0 } text ? text : wanted.Name);
    }

    /// <summary>The text of a key: the client's own, or world.db's when there is no client to read; empty when neither has it.</summary>
    internal static string Of(long key, string language = ServerLanguage)
    {
        if (key is <= 0 or > int.MaxValue) return "";
        if (FileOf(language)?.Read((int)key) is { Length: > 0 } text) return text.StartsWith(Untranslated, StringComparison.Ordinal) ? text[Untranslated.Length..] : text;
        try
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Text FROM Translations WHERE Key = $key;";
            command.Parameters.AddWithValue("$key", key.ToString(CultureInfo.InvariantCulture));
            return command.ExecuteScalar() as string ?? "";
        }
        catch (SqliteException) { return ""; /* A name is never worth an error. */ }
    }

    /// <summary>What the client puts before a text it has not in that language.</summary>
    private const string Untranslated = "[!] ";

    private static LanguageFile? FileOf(string language) => Files.GetOrAdd(language, l => new(() => Open(l))).Value;

    private static LanguageFile? Open(string language)
    {
        if (ClientInstallation.Find() is not { } client) return null;
        string path = Path.Combine(client.DataDirectory, "StreamingAssets", "Content", "I18n", language + ".bin");
        try { return File.Exists(path) ? new LanguageFile(path) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Program.LogDebug($"[ClientTexts] {path}: {ex.Message}");
            return null;
        }
    }

    /// <summary>One language file: its index in memory, its texts left on disk until asked for.</summary>
    internal sealed class LanguageFile
    {
        private readonly string _path;
        private readonly Dictionary<int, int> _offsets;
        private readonly Lazy<Dictionary<ulong, int>> _keys;

        internal LanguageFile(string path)
        {
            _path = path;
            _keys = new(ReadKeys);
            using var file = File.OpenRead(path);
            Span<byte> head = stackalloc byte[IndexAt];
            file.ReadExactly(head);
            int count = BinaryPrimitives.ReadInt32LittleEndian(head[CountAt..]);
            if (count < 0 || (long)count * EntrySize > file.Length) throw new InvalidDataException("Not a language file.");
            var index = new byte[count * EntrySize];
            file.ReadExactly(index);
            _offsets = new(count);
            for (int at = 0; at < index.Length; at += EntrySize)
                _offsets[BinaryPrimitives.ReadInt32LittleEndian(index.AsSpan(at))] = BinaryPrimitives.ReadInt32LittleEndian(index.AsSpan(at + 4));
        }

        internal string? Read(int key)
        {
            if (!_offsets.TryGetValue(key, out int offset)) return null;
            using var file = File.OpenRead(_path);
            file.Position = offset;
            int length = 0, shift = 0, next;
            do
            {
                next = file.ReadByte();
                if (next < 0 || shift > 28) return null;
                length |= (next & 0x7F) << shift;
                shift += 7;
            } while (next >= 0x80);
            if (length < 0 || length > file.Length - file.Position) return null;
            var text = new byte[length];
            file.ReadExactly(text);
            return Encoding.UTF8.GetString(text);
        }

        /// <summary>The lowest key of a text, or null when it is none of this language's.</summary>
        internal int? KeyOf(string text)
            => _keys.Value.TryGetValue(HashOf(Encoding.UTF8.GetBytes(text)), out int key) && Read(key) == text ? key : null;

        /// <summary>The lowest key of each text, by its hash.</summary>
        private Dictionary<ulong, int> ReadKeys()
        {
            byte[] all = File.ReadAllBytes(_path);
            var keys = new Dictionary<ulong, int>(_offsets.Count);
            foreach (var (key, offset) in _offsets)
            {
                int at = offset, length = 0, shift = 0;
                byte next;
                do
                {
                    next = all[at++];
                    length |= (next & 0x7F) << shift;
                    shift += 7;
                } while (next >= 0x80);
                ulong hash = HashOf(all.AsSpan(at, length));
                if (!keys.TryGetValue(hash, out int lowest) || key < lowest) keys[hash] = key;
            }
            return keys;
        }

        /// <summary>FNV-1a, of 64 bits.</summary>
        private static ulong HashOf(ReadOnlySpan<byte> text)
        {
            ulong hash = 14695981039346656037;
            foreach (byte b in text) hash = unchecked((hash ^ b) * 1099511628211);
            return hash;
        }
    }
}
