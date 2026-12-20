namespace BLRP.AudioOcclusion;

sealed partial class MainForm
{
    internal static void CheckPortalPreview(Interior scene, Placement placement)
    {
        var edge = scene.Edges.FirstOrDefault(e => e.From == 0);
        if (edge == null) return;
        var snapshot = scene.Mix.Json();
        try
        {
            foreach (var item in scene.Mix.Links) item.SetRange(0);
            scene.Mix.Rooms[0] = new();
            scene.Mix.Rooms[edge.To] = new();
            using var plan = new Blueprint { Scene = scene, Range = 25, Volume = 100 };
            var link = scene.Mix.Links[edge.Id];
            link.Direction = scene.Direction(edge);
            link.SetRange(1);
            var arrival = scene.Trace(0, edge.Center, plan.Range)[edge.To].Single();
            var level = plan.Level(arrival, edge.Center + SharpDX.Vector3.UnitX * 5, edge.To);
            if (level is <= 0 or >= 1 || plan.Level(arrival, edge.Center + SharpDX.Vector3.UnitX * 26, edge.To) != 0 ||
                Blueprint.Zones(scene, edge.Id).Single().Distance != .5f ||
                scene.Loss(edge) != 99 || link.Objects.Any(o => o.Loss != 99))
                throw new Exception("The portal guide must attenuate the preview without cutting it off at 0.5 m.");
            link.SetRange(0);
            if (scene.Trace(0, edge.Center, plan.Range)[edge.To].Count != 0 ||
                Export.Compile(scene, placement).Item1.Descendants("RoomIdx").Any())
                throw new Exception("Blocked openings still have a preview or exported route.");
        }
        finally { scene.Restore(snapshot); }
    }

    // Read the real resource. Exercise first export, update, repeated export
    // and a second MLO against a disposable manifest, never the input map.
    internal static void CheckMap(string path)
    {
        var input = "-- files { 'unused' }\nfiles {\n    'map.xml', -- keep this\n}\n";
        var expectedTable = input.Replace("    'map.xml'", "    'blrp_00000001_game.dat151.rel',\n    'map.xml'");
        var updated = MapResource.Register(System.Text.Encoding.UTF8.GetBytes(input), 1);
        if (!System.Text.Encoding.UTF8.GetString(updated).StartsWith(expectedTable, StringComparison.Ordinal)
            || !updated.SequenceEqual(MapResource.Register(updated, 1)))
            throw new Exception("Multiline files merge failed.");
        var folder = StreamFolder.Open(path);
        var resource = folder.Map ?? throw new InvalidDataException("Choose a map resource.");
        var temp = Path.GetFullPath(Path.GetTempPath());
        var test = new MapResource(Path.GetFullPath(Path.Combine(temp, "blrp-map-test-" + Guid.NewGuid().ToString("N"))));
        if (!string.Equals(Path.GetDirectoryName(test.Root), Path.TrimEndingDirectorySeparator(temp), StringComparison.OrdinalIgnoreCase) ||
            Directory.Exists(test.Root)) throw new IOException("Invalid test folder.");
        Directory.CreateDirectory(Path.Combine(test.Root, "stream"));
        try
        {
            File.WriteAllText(test.Manifest, "fx_version 'cerulean'\r\ngame 'gta5'\r\nthis_is_a_map 'yes'\r\nfiles { 'map.xml' }\r\n");
            int tested = 0;
            for (int i = 0; i < folder.Items.Length; i++)
            {
                var files = folder.Items[i];
                if (files.Placements.Length == 0) continue;
                var loaded = folder.Load(i);
                var scene = loaded.Scene;
                var placement = files.Placements[0];
                CheckPortalPreview(scene, placement);
                using var form = new MainForm();
                form.UseFolder(folder, i, loaded);
                if (form.export.Text != "Export to map" || form.placements.SelectedItem is not Placement)
                    throw new Exception("Map export mode not selected.");
                if (resource.HasMix(scene))
                {
                    var expected = Export.Files(scene, placement, resource.Root, resource.Source(scene));
                    foreach (var pair in expected.Where(x => x.Key.EndsWith(".rel") || x.Key.EndsWith(".ymt")))
                        if (!File.ReadAllBytes(pair.Key).AsSpan().SequenceEqual(pair.Value))
                            throw new Exception($"Saved mix differs from installed {pair.Key}.");
                    byte[] existing = File.ReadAllBytes(resource.Manifest);
                    if (!existing.SequenceEqual(MapResource.Register(existing, scene.Hash)))
                        throw new Exception("Missing map audio registration.");
                }
                var prior = File.ReadAllText(test.Manifest);
                var fixture = folder with { Root = test.Root, Map = test };
                form.UseFolder(fixture, i, loaded);
                if (scene.ExportNotes().Length == 0) form.Publish();
                else test.Install(scene, placement);
                var merged = File.ReadAllBytes(test.Manifest);
                string name = Export.GameName(scene.Hash);
                string expectedManifest = prior.Replace(" }", $", '{name}.dat151.rel' }}") +
                    $"\r\ndata_file 'AUDIO_GAMEDATA' '{name}.dat'\r\n";
                if (File.ReadAllText(test.Manifest) != expectedManifest)
                    throw new Exception("Manifest merge failed.");
                var named = test.Source(scene);
                var legacy = Path.Combine(test.Root, "source", "audio", $"{scene.Hash:x8}");
                Directory.Move(named, legacy);
                var older = files.Load().Scene;
                test.RestoreMix(older);
                if (older.Mix.Json() != scene.Mix.Json() || !Directory.Exists(legacy))
                    throw new Exception("Legacy mix loading failed.");
                scene.Mix.Rooms[1].Damping = 27;
                test.Install(scene, placement);
                if (Directory.Exists(legacy) || !File.Exists(Path.Combine(named, "mix.json")))
                    throw new Exception("Legacy mix folder migration failed.");
                test.Install(scene, placement);
                var restored = files.Load().Scene;
                test.RestoreMix(restored);
                if (!merged.SequenceEqual(File.ReadAllBytes(test.Manifest)) || restored.Mix.Json() != scene.Mix.Json())
                    throw new Exception("Repeated export or mix restore failed.");
                Console.WriteLine($"PASS {files.Name}  {Path.GetFileName(named)}  {placement.Proxy}.ymt  saved mix: {resource.HasMix(scene)}");
                tested++;
            }
            if (tested == 0) throw new Exception("No matching placements.");
        }
        finally
        {
            Directory.Delete(test.Root, true);
        }
    }

    internal void CheckLayout(StreamFolder stream, LoadedInterior loaded, string folder)
    {
        UseFolder(stream, 0, loaded);
        var scene = loaded.Scene;
        if (placements.SelectedItem is not Placement placement || view.Mesh == null)
            throw new Exception("Automatic asset selection failed.");
        levels.SelectedIndex = scene.FloorOf(1);
        selection.SelectedIndex = 1;
        view.Source = 1;
        view.Emitter = scene.Anchor(1);
        SourceLabel();
        var layout = Controls[0];
        Controls.Remove(layout);
        layout.BackColor = BlrpTheme.Background;
        layout.Size = ClientSize;
        layout.CreateControl();
        layout.PerformLayout();
        using var shot = new Bitmap(layout.Width, layout.Height);
        layout.DrawToBitmap(shot, layout.ClientRectangle);
        shot.Save(Path.Combine(folder, "editor.png"));
        if (scene.Edges.FirstOrDefault(e => e.From != 0 && e.To == 0) is Edge exterior)
        {
            var snapshot = scene.Mix.Json();
            int k = exterior.Id;
            levels.SelectedIndex = Enumerable.Range(0, scene.Levels.Length).MinBy(f => Math.Abs(scene.Levels[f] + 1.35f - exterior.Center.Z));
            layout.DrawToBitmap(shot, layout.ClientRectangle);
            view.SelectAt(Point.Round(view.PortalPoint(k)), MouseButtons.Left);
            if (view.Selection != scene.Rooms.Length + k) throw new Exception($"Portal {k} click failed.");
            var popup = view.Controls.OfType<PortalPopup>().Single();
            var slider = popup.Controls.OfType<TrackBar>().Single();
            var glass = popup.Controls.OfType<CheckBox>().Single(c => c.Text == "Glass");
            var direction = popup.Controls.OfType<ComboBox>().Single();
            slider.Value = 0;
            if (scene.Edges.Any(e => e.Id == k && scene.Allows(e))) throw new Exception("Zero reach still passes audio.");
            layout.DrawToBitmap(shot, layout.ClientRectangle);
            shot.Save(Path.Combine(folder, "blocked.png"));
            slider.Value = 16;
            glass.Checked = true;
            if (Blueprint.Zones(scene, k).Count() != 2) throw new Exception("Two-way portal preview failed.");
            layout.DrawToBitmap(shot, layout.ClientRectangle);
            shot.Save(Path.Combine(folder, "both-ways.png"));
            direction.SelectedIndex = 1;
            var link = scene.Mix.Links[k];
            if (!scene.Allows(exterior) || scene.Edges.Count(e => e.Id == k && scene.Allows(e)) != 1 ||
                !link.Glass || link.Objects.Any(o => !o.Glass || o.Loss != 84) ||
                Math.Abs((Blueprint.Zones(scene, k).Single().End - exterior.Center).Length() - 8) > .001f)
                throw new Exception("Exterior slider, glass or direction check failed.");
            layout.DrawToBitmap(shot, layout.ClientRectangle);
            shot.Save(Path.Combine(folder, "portal.png"));
            view.FitZone();
            layout.DrawToBitmap(shot, layout.ClientRectangle);
            view.Fit();
            var edited = scene.Mix.Json();
            scene.Restore(edited);
            if (scene.Mix.Json() != edited) throw new Exception("Portal edits failed to round trip.");
            foreach (var l in scene.Mix.Links) l.Enabled = l == scene.Mix.Links[k];
            var data = Export.Compile(scene, placement).Item1;
            if (data.Descendants("RoomIdx").Single().Attribute("value")?.Value != exterior.From.ToString() ||
                data.Descendants("DestRoomIdx").Single().Attribute("value")?.Value != "0" ||
                data.Descendants("IsGlass").Any(x => x.Attribute("value")?.Value != "true"))
                throw new Exception("Incorrect inside-to-outside export.");
            Inspect();
            view.Controls.OfType<PortalPopup>().Single().Controls.OfType<ComboBox>().Single().SelectedIndex = 2;
            if (scene.Allows(exterior) || scene.Trace(0, exterior.Center, 25)[exterior.From].Count == 0 ||
                scene.Trace(exterior.From, exterior.Center, 25)[0].Count != 0 ||
                Export.Compile(scene, placement).Item1.Descendants("RoomIdx").Single().Attribute("value")?.Value != "0")
                throw new Exception("Incorrect outside-to-inside preview or export.");
            scene.Restore(snapshot);
            selection.SelectedIndex = 1;
        }
        Controls.Add(layout);
        for (int i = 0; i < scene.Levels.Length; i++)
        {
            levels.SelectedIndex = i;
            if (view.Floor != i) throw new InvalidOperationException("Elevation selection failed.");
        }
    }
}
