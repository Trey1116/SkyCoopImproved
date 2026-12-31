using SkyCoopServer;
using System.Net;
using System.Security.Cryptography;

namespace SkyCoopClient
{
    // Downloads the build the host runs and puts it in place of the current one. Nothing here touches the game, so it can be tested without it.
    // The host only ever sends a number. Where the files come from is fixed here, so a host can't make players run its own files.
    public static class ModUpdater
    {
        public const string c_DownloadUrl = "https://github.com/Trey1116/SkyCoopImproved/releases/download";
        const string c_SumsFile = "SHA256SUMS.txt";
        const long c_MaxFileSize = 100 * 1024 * 1024;

        // Throws if anything goes wrong. The installed files are only touched once everything is downloaded and checked.
        public static async Task Install(int Build, string BaseUrl, string[] InstalledDlls, string GameFolder, string SavesFolder)
        {
            foreach (string Dll in InstalledDlls)
            {
                if (!File.Exists(Dll))
                {
                    throw new FileNotFoundException($"Can't find the installed {Path.GetFileName(Dll)}.");
                }
            }

            string Stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
            string Downloads = Path.Combine(GameFolder, "SkyCoop-update", $"build-{Build}-{Stamp}");
            Directory.CreateDirectory(Downloads);

            try
            {
                using HttpClient Http = new HttpClient { Timeout = TimeSpan.FromMinutes(5), MaxResponseContentBufferSize = c_MaxFileSize };

                string Sums = System.Text.Encoding.UTF8.GetString(await Download(Http, BaseUrl, Build, c_SumsFile));
                foreach (string Dll in InstalledDlls)
                {
                    string Name = Path.GetFileName(Dll);
                    byte[] Data = await Download(Http, BaseUrl, Build, Name);
                    if (!string.Equals(Convert.ToHexString(SHA256.HashData(Data)), FindHash(Sums, Name), StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidDataException($"The downloaded {Name} is damaged.");
                    }
                    await File.WriteAllBytesAsync(Path.Combine(Downloads, Name), Data);
                }

                BackUpSaves(SavesFolder, Stamp);
                Swap(InstalledDlls, Downloads, Path.Combine(GameFolder, "SkyCoop-previous-dlls", Stamp));
            }
            finally
            {
                Directory.Delete(Downloads, true);
            }
        }

        static async Task<byte[]> Download(HttpClient Http, string BaseUrl, int Build, string Name)
        {
            using HttpResponseMessage Response = await Http.GetAsync($"{BaseUrl}/build-{Build}/{Name}");
            if (Response.StatusCode == HttpStatusCode.NotFound)
            {
                throw new FileNotFoundException($"Build {Build} is not on {ModBuild.c_ReleasesPage}.");
            }
            Response.EnsureSuccessStatusCode();
            return await Response.Content.ReadAsByteArrayAsync();
        }

        // Lines look like "<hash>  Mods/SkyCoopClient.dll".
        static string FindHash(string Sums, string Name)
        {
            foreach (string Line in Sums.Split('\n'))
            {
                string[] Parts = Line.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (Parts.Length == 2 && Path.GetFileName(Parts[1]) == Name)
                {
                    return Parts[0];
                }
            }
            throw new InvalidDataException($"The release has no checksum for {Name}.");
        }

        // Same place and name style as Install.ps1.
        static void BackUpSaves(string SavesFolder, string Stamp)
        {
            if (!Directory.Exists(SavesFolder))
            {
                return;
            }

            string Backup = $"{SavesFolder}-backup-{Stamp}";
            Directory.CreateDirectory(Backup);
            foreach (string Folder in Directory.GetDirectories(SavesFolder, "*", SearchOption.AllDirectories))
            {
                Directory.CreateDirectory(Path.Combine(Backup, Path.GetRelativePath(SavesFolder, Folder)));
            }
            foreach (string Save in Directory.GetFiles(SavesFolder, "*", SearchOption.AllDirectories))
            {
                File.Copy(Save, Path.Combine(Backup, Path.GetRelativePath(SavesFolder, Save)));
            }
        }

        // Windows doesn't let anyone overwrite a loaded DLL, but it does let them be moved. The game keeps running the old ones until it restarts.
        static void Swap(string[] InstalledDlls, string Downloads, string Previous)
        {
            Directory.CreateDirectory(Previous);
            List<string> Moved = new List<string>();
            try
            {
                foreach (string Dll in InstalledDlls)
                {
                    string Name = Path.GetFileName(Dll);
                    File.Move(Dll, Path.Combine(Previous, Name));
                    Moved.Add(Dll);
                    File.Move(Path.Combine(Downloads, Name), Dll);
                }
            }
            catch
            {
                // Two DLLs from different builds don't work together, so put back every one that was moved.
                foreach (string Dll in Moved)
                {
                    File.Move(Path.Combine(Previous, Path.GetFileName(Dll)), Dll, true);
                }
                throw;
            }
        }
    }
}
