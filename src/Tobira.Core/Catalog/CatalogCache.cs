using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tobira.Core.Catalog;

internal sealed record CatalogCacheEnvelope(DateTimeOffset ExpiresAt, string Payload);

/// <summary>Source-generated JSON metadata (safe with PublishTrimmed, no runtime reflection).</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(CatalogCacheEnvelope))]
internal sealed partial class CatalogCacheJsonContext : JsonSerializerContext;

/// <summary>
/// Small key/value cache for raw catalog JSON responses.
/// </summary>
public interface ICatalogCache
{
    Task<string?> GetAsync(string key, CancellationToken cancellationToken = default);

    Task SetAsync(string key, string value, TimeSpan ttl, CancellationToken cancellationToken = default);
}

/// <summary>
/// Process-local cache. Used by tests and as a first-level cache.
/// </summary>
public sealed class MemoryCatalogCache : ICatalogCache
{
    private sealed record Entry(string Value, DateTimeOffset ExpiresAt);

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly TimeProvider _time;

    public MemoryCatalogCache(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        if (_entries.TryGetValue(key, out var entry))
        {
            if (entry.ExpiresAt > _time.GetUtcNow())
            {
                return Task.FromResult<string?>(entry.Value);
            }

            _entries.TryRemove(key, out _);
        }

        return Task.FromResult<string?>(null);
    }

    public Task SetAsync(string key, string value, TimeSpan ttl, CancellationToken cancellationToken = default)
    {
        _entries[key] = new Entry(value, _time.GetUtcNow() + ttl);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Disk cache: one JSON envelope per key, atomic replace, expiry checked on read.
/// Survives restarts so catalog metadata stays cached for days as the spec requires.
/// </summary>
public sealed class FileCatalogCache : ICatalogCache
{
    private readonly string _root;
    private readonly TimeProvider _time;

    public FileCatalogCache(string rootDirectory, TimeProvider? time = null)
    {
        _root = rootDirectory ?? throw new ArgumentNullException(nameof(rootDirectory));
        _time = time ?? TimeProvider.System;
        Directory.CreateDirectory(_root);
    }

    public async Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        var path = PathFor(key);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var json = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            var envelope = JsonSerializer.Deserialize(json, CatalogCacheJsonContext.Default.CatalogCacheEnvelope);
            if (envelope is null)
            {
                return null;
            }

            if (envelope.ExpiresAt <= _time.GetUtcNow())
            {
                TryDelete(path);
                return null;
            }

            return envelope.Payload;
        }
        catch (IOException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public async Task SetAsync(string key, string value, TimeSpan ttl, CancellationToken cancellationToken = default)
    {
        var path = PathFor(key);
        var envelope = new CatalogCacheEnvelope(_time.GetUtcNow() + ttl, value);
        var json = JsonSerializer.Serialize(envelope, CatalogCacheJsonContext.Default.CatalogCacheEnvelope);
        var temp = path + ".tmp";

        try
        {
            await File.WriteAllTextAsync(temp, json, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
            File.Move(temp, path, overwrite: true);
        }
        catch (IOException)
        {
            TryDelete(temp);
        }
        catch (UnauthorizedAccessException)
        {
            TryDelete(temp);
        }
    }

    private string PathFor(string key)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return Path.Combine(_root, Convert.ToHexString(hash) + ".json");
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
