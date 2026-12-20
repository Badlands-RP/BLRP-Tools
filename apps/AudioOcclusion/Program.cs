using System.Runtime.Loader;
using System.Globalization;

namespace BLRP.AudioOcclusion;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        AssemblyLoadContext.Default.Resolving += (_, name) =>
        {
            string path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "shared", name.Name + ".dll"));
            return File.Exists(path) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(path) : null;
        };
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        ApplicationConfiguration.Initialize();
        if (args.Length == 0 || (args.Length == 1 && Directory.Exists(args[0])))
        {
            Application.Run(new MainForm(args.FirstOrDefault()));
            return 0;
        }
        try
        {
            if (args is ["--check-map", var mapPath])
            {
                MainForm.CheckMap(mapPath);
                return 0;
            }
            StreamFolder folder;
            if (args is ["--check-stream", var root, _])
            {
                folder = StreamFolder.Scan(root);
                foreach (var item in folder.Items)
                    Console.WriteLine($"{item.Name}: {item.Placements.Length} placements, {string.Join(", ", item.Bounds.Select(Path.GetFileName))} {string.Join(" ", item.Warnings)}");
                foreach (var note in folder.Warnings) Console.WriteLine(note);
            }
            else if (args.Length == 5 && args[0] == "--check")
            {
                var single = StreamFolder.Single(args[1]);
                var file = single.Items[0];
                var matches = Interior.MapInstances(args[2]).Where(x => x.Hash == file.Mlo.Hash).Select(x => x.Placement).ToArray();
                folder = single with { Items = [file with { Bounds = [args[3]], Placements = matches }] };
            }
            else throw new ArgumentException("--check-stream stream-folder empty-output-directory or --check interior.ytyp placement.ymap collision.ybn empty-output-directory");
            var loaded = folder.Items[0].Load();
            var scene = loaded.Scene;
            var placement = folder.Items[0].Placements.FirstOrDefault() ?? throw new Exception("Missing YMAP placement.");
            var collision = loaded.Mesh ?? throw new Exception("Missing collision. " + string.Join(" ", loaded.Warnings));
            string json = scene.Mix.Json();
            scene.Mix.Rooms[1].Damping = 95;
            var direct = scene.Trace(1, scene.Anchor(1), 100);
            if (Math.Abs(direct[1][0].Gain - .05f) > .001f) throw new Exception("Damping check failed.");
            foreach (var link in scene.Mix.Links) link.Enabled = false;
            if (scene.Trace(1, scene.Anchor(1), 100).Sum(x => x.Count) != 1 ||
                Export.Metadata(scene, placement.Proxy).Descendants("Item").Any())
                throw new Exception("Blocked portals still route audio.");
            Export.Compile(scene, placement);
            scene.Restore(json);
            if (scene.Mix.Json() != json) throw new Exception("Mix round trip failed.");
            if (scene.Edges.FirstOrDefault(e => e.From != 0) is Edge test)
            {
                var link = scene.Mix.Links[test.Id];
                foreach (var other in scene.Mix.Links) other.Enabled = other == link;
                if (link.Objects.Length > 0) link.Objects[0].Loss = 65;
                else scene.Mix.Rooms[test.From].Unmarked = 65;
                var paths = scene.Trace(test.From, test.Center, 10);
                if (!paths[test.To].Any(h => Math.Abs(h.Gain - .35f) < .001f))
                    throw new Exception("Portal loss check failed.");
                scene.Mix.Rooms[1].Damping = 32;
                foreach (var o in scene.Mix.Links.SelectMany(l => l.Objects)) { o.Door = true; o.Loss = 73; }
                Export.Compile(scene, placement);
                scene.Restore(json);
            }
            CheckReversedOpening(scene, placement);
            MainForm.CheckPortalPreview(scene, placement);
            using var form = new MainForm();
            using var view = new Blueprint { Width = 1000, Height = 720, Scene = scene, Mesh = collision, Source = 1, Emitter = scene.Anchor(1), Floor = scene.FloorOf(1) };
            using var bitmap = new Bitmap(view.Width, view.Height);
            Export.Write(scene, placement, args[^1]);
            form.CheckLayout(folder, loaded, Path.Combine(args[^1], "source"));
            foreach (bool orbit in new[] { false, true })
            {
                view.Orbit = orbit;
                view.DrawToBitmap(bitmap, view.ClientRectangle);
                bitmap.Save(Path.Combine(args[^1], "source", orbit ? "collision.png" : "plan.png"));
            }
            Console.WriteLine($"PASS   {scene.Rooms.Length} rooms, {scene.Portals.Length} portals, {scene.Levels.Length} levels, {collision.Triangles.Count} triangles, {placement.Proxy}.ymt");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    static void CheckReversedOpening(Interior scene, Placement placement)
    {
        var edge = scene.Edges.FirstOrDefault(e => e.From != 0 && e.To == 0);
        if (edge == null) return;
        // Reverse the winding and endpoints in memory. The outward arrow and
        // exported source room must stay the same regardless of authored order.
        var p = scene.Portals[edge.Id];
        var data = p.Data;
        (data.roomFrom, data.roomTo) = (data.roomTo, data.roomFrom);
        var reverse = new CodeWalker.GameFiles.MCMloPortalDef { _Data = data, Corners = p.Corners.Reverse().ToArray() };
        var clone = new CodeWalker.GameFiles.MloArchetype { Hash = scene.Hash, rooms = scene.Rooms, portals = [reverse] };
        var other = new Interior("test", clone);
        var outbound = other.Edges.Single(e => e.To == 0);
        using var popup = new PortalPopup(other, 0, new ComboBox(), () => { }, () => { }, () => { });
        popup.Controls.OfType<TrackBar>().Single().Value = 12;
        popup.Controls.OfType<ComboBox>().Single().SelectedIndex = 1;
        var zone = Blueprint.Zones(other, 0).Single();
        var expected = Blueprint.Zones(scene, edge.Id).First();
        var away = zone.End - zone.Start;
        var expectedAway = expected.Start - expected.End;
        if (!other.Allows(outbound) || other.Allows(other.Edges.Single(e => e.From == 0)) ||
            SharpDX.Vector3.Dot(away, expectedAway) <= 0 || other.SharedLoss(edge.From) != 88)
            throw new Exception("Reversed portal orientation or unmarked loss failed.");
        Export.Compile(other, placement);
    }
}
