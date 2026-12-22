using CodeWalker.GameFiles;
using System.Text.RegularExpressions;

namespace BLRP.AudioOcclusion;

static class BlrpPreset
{
    // Sandy Fleeca 1883437729.ymt identifies these models even when the
    // resource containing the drawable isn't part of the selected stream.
    internal static void Classify(Attachment item, string? filename, bool door, bool glass)
    {
        var name = Path.GetFileNameWithoutExtension(filename)?.ToLowerInvariant() ?? "";
        bool trim = Regex.IsMatch(name, @"(frame|handle|hinge|knob|shard|debris|door_?bell)");
        bool vault = (int)item.Model == -1185205679;
        switch ((int)item.Model)
        {
            case -1152174184 or 73386408:
                door = glass = true;
                break;
            case -147325430 or -1185205679:
                door = true;
                break;
        }
        // Fleeca's customer window assembly is unflagged in the native YMT.
        if (!trim && (int)item.Model != -1068142766)
        {
            door |= Regex.IsMatch(name, @"door|(?:^|_)(?:dr|gate|shutter|vlt_d)(?:[0-9lr]*)(?:_|$)");
            glass |= Regex.IsMatch(name, @"glass|window|glaz|(?:^|_)(?:win|wnd|gls)[0-9]*(?:_|$)");
        }
        item.Door |= door;
        item.Glass |= glass;
        item.Loss = vault || (item.Door && (name.Contains("vault") || name.Contains("_vlt_"))) ? 80 : 50;
    }

    public static void Apply(Interior scene, StreamFolder? folder)
    {
        for (int i = 0; i < scene.Mix.Rooms.Length; i++)
            scene.Mix.Rooms[i] = new RoomMix { Damping = 0, Unmarked = 70, Distance = 0, Fade = 50 };

        foreach (int i in scene.Edges.Select(e => e.Id).Distinct())
        {
            var link = scene.Mix.Links[i];
            link.Enabled = true;
            link.Direction = SoundDirection.Both;
            // Leave individual model losses intact when reloading a saved mix.
            link.RangeMetres = null;
            for (int j = 0; j < link.Objects.Length; j++)
            {
                var item = link.Objects[j];
                var entity = scene.Mlo.entities[scene.Portals[i].AttachedObjects[j]];
                Classify(item, folder?.ModelNames.GetValueOrDefault(item.Model),
                    entity.Extensions?.OfType<MCExtensionDefDoor>().Any() == true || folder?.DoorModels.Contains(item.Model) == true,
                    folder?.GlassModels.Contains(item.Model) == true);
            }
            if (link.Objects.Length > 0) link.Glass = link.Objects.All(o => o.Glass);
        }
    }
}
