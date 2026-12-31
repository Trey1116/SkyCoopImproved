// Tests the updater without the game: the build check on join, with the real server, and replacing DLLs that are loaded.
using LiteNetLib;
using LiteNetLib.Utils;
using SkyCoopClient;
using SkyCoopServer;
using System.Net;
using System.Runtime.Loader;
using System.Security.Cryptography;

void Check(bool Ok, string What)
{
    Console.WriteLine($"{(Ok ? "ok" : "FAILED")}: {What}");
    if (!Ok) Environment.Exit(1);
}

string Root = Path.Combine(Path.GetTempPath(), "skycoop updater test " + Guid.NewGuid());
Directory.CreateDirectory(Root);

// ---- Joining ----
FilesManager.s_SaveDirectory = Path.Combine(Root, "server");
Directory.CreateDirectory(FilesManager.s_SaveDirectory);
FilesManager.InitFolders(true);
Server Host = new Server(new DataStr.ServerConfig { m_Seed = 1 });
const int Port = 37999;
Host.StartServer(Port);

// Returns "joined", "refused <build>" or "kicked <message>", the way each kind of client reads it.
string Join(int? Build, string Key = Packet.c_Key)
{
    string? Result = null;
    EventBasedNetListener Listener = new EventBasedNetListener();
    NetManager Net = new NetManager(Listener);
    Listener.NetworkReceiveEvent += (_, Reader, _, _) => Result ??= Reader.GetInt() == (int)Packet.Type.Welcome ? "joined" : "other packet";
    Listener.PeerDisconnectedEvent += (_, Info) =>
    {
        if (Info.Reason == DisconnectReason.ConnectionRejected)
            Result ??= Info.AdditionalData.TryGetString(out string Marker) && Marker == ModBuild.c_RejectMarker ? $"refused {Info.AdditionalData.GetInt()}" : "refused";
        else
            Result ??= Info.AdditionalData.RawData.Length > 0 ? "kicked " + Info.AdditionalData.GetString() : "kicked";
    };
    Net.Start();
    NetDataWriter Request = new NetDataWriter();
    Request.Put(Key);
    if (Build != null) Request.Put(Build.Value);
    Net.Connect("127.0.0.1", Port, Request);
    for (int i = 0; i < 300 && Result == null; i++)
    {
        Host.m_Instance.PollEvents();
        Net.PollEvents();
        Thread.Sleep(10);
    }
    Net.Stop();
    for (int i = 0; i < 20; i++) { Host.m_Instance.PollEvents(); Thread.Sleep(10); }
    return Result ?? "no answer";
}

ModBuild.Number = 31;
Check(Join(31) == "joined", "same build joins");
Check(Join(30) == "refused 31", "older build is told the host's build");
Check(Join(32) == "refused 31", "newer build is told the host's build");
Check(Join(0) == "joined", "build without a number joins");
string Old = Join(null);
Check(Old.StartsWith("kicked The host runs Sky Co-op build 31"), "build from before the updater sees what to install: " + Old);
Check(Join(31) == "joined", "host still works after that");
Check(Join(31, "wrong") == "refused", "wrong key is refused");
ModBuild.Number = 0;
Check(Join(30) == "joined" && Join(null) == "joined", "host without a number accepts everyone");
Host.Dispose();

// ---- Installing ----
string Game = Path.Combine(Root, "game"), Mods = Path.Combine(Game, "Mods"), Saves = Path.Combine(Root, "saves"), Web = Path.Combine(Root, "web");
Directory.CreateDirectory(Mods);
Directory.CreateDirectory(Path.Combine(Saves, "sub"));
File.WriteAllText(Path.Combine(Saves, "sub", "slot1"), "my save");
string[] Dlls = { Path.Combine(Mods, "SkyCoopClient.dll"), Path.Combine(Mods, "SkyCoopServer.dll") };

// Real assemblies, loaded the way MelonLoader loads mods, so Windows locks them like it does in the game.
string[] Sources = { "Mono.Nat.dll", "LiteNetLib.dll" };
for (int i = 0; i < 2; i++)
{
    File.Copy(Path.Combine(AppContext.BaseDirectory, Sources[i]), Dlls[i]);
    new AssemblyLoadContext("loaded" + i).LoadFromAssemblyPath(Dlls[i]).GetTypes();
}
byte[][] Before = Dlls.Select(File.ReadAllBytes).ToArray();
bool Untouched() => Dlls.Select(File.ReadAllBytes).Zip(Before, (A, B) => A.SequenceEqual(B)).All(Same => Same);
if (OperatingSystem.IsWindows())
{
    bool Locked = false;
    try { File.WriteAllText(Dlls[0], "x"); } catch (Exception) { Locked = true; }
    Check(Locked, "loaded DLL is locked on Windows");
}

void Release(int Build, string Client, string Server, string? ListedServer = null)
{
    string Folder = Path.Combine(Web, "build-" + Build);
    Directory.CreateDirectory(Folder);
    File.WriteAllText(Path.Combine(Folder, "SkyCoopClient.dll"), Client);
    File.WriteAllText(Path.Combine(Folder, "SkyCoopServer.dll"), Server);
    string Hash(string Text) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Text))).ToLower();
    File.WriteAllText(Path.Combine(Folder, "SHA256SUMS.txt"), $"{Hash(Client)}  Mods/SkyCoopClient.dll\n{Hash(ListedServer ?? Server)}  Mods/SkyCoopServer.dll\n");
}
Release(31, "client 31", "server 31");
Release(32, "client 32", "server 32");
Release(33, "client 33", "damaged", "server 33");

HttpListener Site = new HttpListener();
Site.Prefixes.Add("http://localhost:38123/");
Site.Start();
_ = Task.Run(async () =>
{
    while (true)
    {
        HttpListenerContext Call = await Site.GetContextAsync();
        string Wanted = Path.Combine(Web, Call.Request.Url!.AbsolutePath.TrimStart('/'));
        if (File.Exists(Wanted)) Call.Response.OutputStream.Write(File.ReadAllBytes(Wanted));
        else Call.Response.StatusCode = 404;
        Call.Response.Close();
    }
});

string? Install(int Build, string[]? Which = null)
{
    try { ModUpdater.Install(Build, "http://localhost:38123", Which ?? Dlls, Game, Saves).GetAwaiter().GetResult(); return null; }
    catch (Exception e) { return e.Message; }
}
string[] Backups() => Directory.GetDirectories(Root, "saves-backup-*");

string? Error = Install(99);
Check(Error != null && Error.Contains("Build 99 is not on") && Untouched(), "missing release changes nothing: " + Error);
Error = Install(33);
Check(Error != null && Error.Contains("damaged") && Untouched(), "damaged download changes nothing: " + Error);
Check(Backups().Length == 0, "failed downloads don't back up saves");

// A folder where the second DLL has to go makes the swap fail halfway.
string Blocked = Path.Combine(Mods, "blocked");
Directory.CreateDirectory(Blocked);
string[] Half = { Dlls[0], Path.Combine(Blocked, "SkyCoopServer.dll") };
File.WriteAllText(Half[1], "server in use");
if (OperatingSystem.IsWindows())
{
    using (new FileStream(Half[1], FileMode.Open, FileAccess.Read, FileShare.Read))
        Error = Install(31, Half);
    Check(Error != null && Untouched() && File.ReadAllText(Half[1]) == "server in use", "failing halfway puts the first DLL back: " + Error);
}

Error = Install(31);
Check(Error == null, "installs over loaded DLLs " + Error);
Check(File.ReadAllText(Dlls[0]) == "client 31" && File.ReadAllText(Dlls[1]) == "server 31", "both DLLs are the new build");
Check(Directory.GetFiles(Path.Combine(Game, "SkyCoop-previous-dlls"), "*.dll", SearchOption.AllDirectories).Any(F => File.ReadAllBytes(F).SequenceEqual(Before[0])), "previous DLLs are kept");
Check(File.ReadAllText(Path.Combine(Backups().Last(), "sub", "slot1")) == "my save", "saves are backed up");
Check(Install(32) == null && File.ReadAllText(Dlls[0]) == "client 32", "a second update before restarting works");
Check(Directory.GetDirectories(Path.Combine(Game, "SkyCoop-update")).Length == 0, "no downloads left behind");

Console.WriteLine("All updater checks passed.");
Environment.Exit(0);
