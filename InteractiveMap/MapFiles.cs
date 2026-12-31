using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace InteractiveMap;

/// <summary>Downloads map pictures once and keeps them on disk. Nothing here touches the game, so it can run on any thread.</summary>
public sealed class MapFiles : IDisposable
{
    private readonly string m_Folder;
    private readonly string m_BaseUrl;
    private readonly Action<string> m_Log;
    private readonly HttpClient m_Http = new() { Timeout = TimeSpan.FromMinutes(2) };
    private readonly SemaphoreSlim m_OneAtATime = new(1);
    private readonly ConcurrentDictionary<string, Task<bool>> m_Requests = new();

    public MapFiles(string folder, Action<string> log,
        string baseUrl = "https://raw.githubusercontent.com/Elektronixx/TLD-Interactive-Map/" + Regions.SourceCommit + "/img/")
    {
        m_Folder = folder;
        m_Log = log;
        m_BaseUrl = baseUrl;
        Directory.CreateDirectory(folder);
    }

    public string PathOf(Region region, bool interloper) => Path.Combine(m_Folder, region.FileName(interloper));

    /// <summary>Finishes with true once the right picture is on disk. A failed download is tried again on the next call.</summary>
    public Task<bool> Request(Region region, bool interloper)
    {
        string name = region.FileName(interloper);
        if (m_Requests.TryGetValue(name, out Task<bool>? old) && (!old.IsCompleted || old.Result)) { return old; }
        Task<bool> request = Task.Run(() => Fetch(region, interloper));
        m_Requests[name] = request;
        return request;
    }

    /// <summary>Call when a picture on disk turned out to be unusable.</summary>
    public void Forget(Region region, bool interloper) => m_Requests.TryRemove(region.FileName(interloper), out _);

    private async Task<bool> Fetch(Region region, bool interloper)
    {
        string path = PathOf(region, interloper);
        string wanted = region.Sha256(interloper);
        try
        {
            if (File.Exists(path) && Hash(await File.ReadAllBytesAsync(path)) == wanted) { return true; }

            await m_OneAtATime.WaitAsync();
            try
            {
                byte[] bytes = await m_Http.GetByteArrayAsync(m_BaseUrl + region.FileName(interloper));
                if (Hash(bytes) != wanted)
                {
                    m_Log($"The download of {region.Title} is not the picture this mod was made for.");
                    return false;
                }
                string partial = path + ".part";
                await File.WriteAllBytesAsync(partial, bytes);
                File.Move(partial, path, true);
                m_Log($"Downloaded the map of {region.Title}.");
                return true;
            }
            finally
            {
                m_OneAtATime.Release();
            }
        }
        catch (Exception e)
        {
            m_Log($"Could not get the map of {region.Title}: {e.Message}");
            return false;
        }
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public void Dispose() => m_Http.Dispose();
}
