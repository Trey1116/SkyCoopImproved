// Checks the parts of the map that don't need the game. Run with: dotnet run --project InteractiveMap/Tests
using System.Net;
using InteractiveMap;

int failures = 0;
void Check(string what, bool ok)
{
    if (!ok) { failures++; }
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
}
bool Near(double a, double b, double by = 0.01) => Math.Abs(a - b) <= by;

// Regions
foreach (Region region in Regions.All)
{
    foreach (string scene in region.Scenes)
    {
        if (Regions.ForScene(scene) != region) { Check($"{scene} opens {region.Title}", false); }
    }
    if (region.Hotspot is { } r && Regions.AtIslandPixel((r[0] + r[2]) / 2, (r[1] + r[3]) / 2) != region)
    {
        Check($"Clicking {region.Title} on the island opens it", false);
    }
    if (region.Grid != null && region.Hotspot == null && region.Id != "ir-port-remnant") { Check($"{region.Title} can be opened from the island", false); }
}
Check("every scene and island label opens its own map", failures == 0);
Check("a part of a region counts as the region", Regions.ForScene("LakeRegion_WILDLIFE")?.Id == "mystery-lake");
Check("scenes without a map have none", Regions.ForScene("MainMenu") == null && Regions.ForScene("LakeRegionOther") == null && Regions.ForScene(null) == null);

// Every picture is the ground seen from above, turned but never mirrored, so east is always a quarter turn clockwise of north.
Check("no map is mirrored", Regions.All.Where(r => r.Grid != null).All(r => Near(((r.Grid!.AngleOf(0, 1) - r.Grid.AngleOf(1, 0)) % 360 + 360) % 360, 90, 0.2)));

// Directions. North (+Z) is up on most maps, down on the ones drawn upside down, and right on the ones drawn sideways.
double Angle(string id, double x, double z) => Regions.All.First(r => r.Id == id).Grid!.AngleOf(x, z);
Check("Mystery Lake: north is up, east is right", Near(Angle("mystery-lake", 0, 1), 0, 0.1) && Near(Angle("mystery-lake", 1, 0), -90, 0.1));
Check("Keeper's Pass: north is down, east is left", Near(Math.Abs(Angle("keepers-pass", 0, 1)), 180, 0.1) && Near(Angle("keepers-pass", 1, 0), 90, 0.1));
Check("Pleasant Valley: north is right, east is down", Near(Angle("pleasant-valley", 0, 1), -90, 0.1) && Near(Math.Abs(Angle("pleasant-valley", 1, 0)), 180, 0.1));

// Moving and zooming
var view = new Viewport();
view.SetSizes(4000, 3000, 1920, 1080);
view.Look(2000, 1500, 1);
(double bx, double by) = view.ToImage(1500, 300);
view.ZoomAt(1500, 300, 1.5);
(double ax, double ay) = view.ToImage(1500, 300);
Check("zooming keeps the spot under the cursor", Near(ax, bx) && Near(ay, by));
view.Drag(100, 50);
(double dx, double dy) = view.ToImage(1600, 350);
Check("dragging keeps the spot under the cursor", Near(dx, bx) && Near(dy, by));
(double ox, double oy) = view.FromImage(dx, dy);
Check("markers land where the mouse says", Near(ox, 1600 - 960) && Near(oy, 350 - 540));
view.Look(-500, 99999, 1);
Check("the view stays on the map", Near(view.CentreX, 960) && Near(view.CentreY, 3000 - 540));
view.ShowAll();
Check("the whole map fits", Near(view.Zoom, 0.36) && Near(view.CentreX, 2000));

// Downloads
string folder = Path.Combine(Path.GetTempPath(), "InteractiveMapTests-" + Guid.NewGuid());
Region map = Regions.ForScene("RavineTransitionZone")!;
var log = new List<string>();
using (var files = new MapFiles(folder, log.Add))
{
    Check("a map downloads and matches", await files.Request(map, false) && File.Exists(files.PathOf(map, false)));
    File.WriteAllText(files.PathOf(map, false), "broken");
}
using (var files = new MapFiles(folder, log.Add)) { Check("a broken file is downloaded again", await files.Request(map, false)); }

var listener = new HttpListener();
listener.Prefixes.Add("http://127.0.0.1:18474/");
listener.Start();
int requests = 0;
_ = Task.Run(async () =>
{
    while (true)
    {
        HttpListenerContext context = await listener.GetContextAsync();
        requests++;
        context.Response.OutputStream.Write("not a map"u8);
        context.Response.Close();
    }
});
using (var files = new MapFiles(folder, log.Add, "http://127.0.0.1:18474/"))
{
    Check("a map on disk needs no download", await files.Request(map, false) && requests == 0);
    Check("a wrong file is refused", !await files.Request(map, true) && !File.Exists(files.PathOf(map, true)));
    Check("a failed download is tried again", !await files.Request(map, true) && requests == 2);
}
using (var files = new MapFiles(folder, log.Add, "http://127.0.0.1:1/")) { Check("no connection doesn't throw", !await files.Request(map, true)); }
Directory.Delete(folder, true);

Console.WriteLine(failures == 0 ? "All good." : $"{failures} failed.");
return failures;
