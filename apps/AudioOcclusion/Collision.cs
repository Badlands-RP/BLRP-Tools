using BLRP.NavMesh;
using CodeWalker.GameFiles;
using SharpDX;

namespace BLRP.AudioOcclusion;

sealed class Collision
{
    public List<Vector3[]> Triangles { get; } = [];
    public List<(int Room, Vector3[] Face, float Area)> Floors { get; } = [];
    public List<string> Issues { get; } = [];
    public Vector3 Min { get; private set; }
    public Vector3 Max { get; private set; }

    public static Collision? Combine(List<Collision> parts)
    {
        if (parts.Count == 0) return null;
        var result = parts[0];
        foreach (var part in parts.Skip(1))
        {
            result.Triangles.AddRange(part.Triangles);
            result.Floors.AddRange(part.Floors);
            result.Issues.AddRange(part.Issues);
            result.Min = Vector3.Min(result.Min, part.Min);
            result.Max = Vector3.Max(result.Max, part.Max);
        }
        return result;
    }

    public static Collision Read(string path)
    {
        var file = new YbnFile();
        file.Load(File.ReadAllBytes(path));
        var mesh = new Collision();
        mesh.AddBounds(file.Bounds ?? throw new InvalidDataException("No YBN bounds."), Matrix.Identity, path);
        if (mesh.Triangles.Count == 0) throw new InvalidDataException("No renderable collision in this YBN.");
        mesh.Min = mesh.Triangles.SelectMany(t => t).Aggregate(Vector3.Min);
        mesh.Max = mesh.Triangles.SelectMany(t => t).Aggregate(Vector3.Max);
        if (!float.IsFinite((mesh.Max - mesh.Min).Length()) || mesh.Max == mesh.Min)
            throw new InvalidDataException("Invalid collision extents.");
        return mesh;
    }

    // Same polygon conventions as NavMesh/CollisionScene, including non-pedestrian bounds.
    public void AddBounds(Bounds bound, Matrix parent, string source)
    {
        var transform = bound.Transform * parent;
        if (bound is BoundComposite composite)
        {
            foreach (var child in composite.Children?.data_items ?? [])
            {
                if (child == null) continue;
                AddBounds(child, transform, source);
            }
            return;
        }
        if (bound is BoundGeometry geometry)
        {
            foreach (var polygon in geometry.Polygons ?? [])
            {
                Vector3 Vertex(int index)
                {
                    if (index < 0 || index >= geometry.Vertices.Length) throw new InvalidDataException($"Invalid collision indices: {source}");
                    return geometry.Vertices[index] + geometry.CenterGeom;
                }
                switch (polygon)
                {
                    case BoundPolygonTriangle triangle:
                        AddTriangle([Vertex(triangle.vertIndex1), Vertex(triangle.vertIndex2), Vertex(triangle.vertIndex3)], transform);
                        var face = Triangles[^1];
                        var normal = Vector3.Cross(face[1] - face[0], face[2] - face[0]);
                        if (normal.Z > .001f && normal.Z > .98f * normal.Length() && triangle.Material.RoomId > 0)
                            Floors.Add((triangle.Material.RoomId, face, normal.Z / 2));
                        break;
                    case BoundPolygonSphere sphere:
                        AddRound(Vertex(sphere.sphereIndex), Vertex(sphere.sphereIndex), sphere.sphereRadius, true, transform); break;
                    case BoundPolygonCapsule capsule:
                        AddRound(Vertex(capsule.capsuleIndex1), Vertex(capsule.capsuleIndex2), capsule.capsuleRadius, true, transform); break;
                    case BoundPolygonCylinder cylinder:
                        AddRound(Vertex(cylinder.cylinderIndex1), Vertex(cylinder.cylinderIndex2), cylinder.cylinderRadius, false, transform); break;
                    case BoundPolygonBox box:
                        var a = Vertex(box.boxIndex1); var b = Vertex(box.boxIndex2); var c = Vertex(box.boxIndex3); var d = Vertex(box.boxIndex4);
                        var edge = ((c + d) - (a + b)) * 0.5f; // CodeWalker's four diagonal corner representation.
                        foreach (var boxFace in CollisionPrimitives.Box(a, edge, c - edge - a, d - edge - a))
                            AddTriangle(boxFace, transform);
                        break;
                    default: Issues.Add($"Unsupported collision primitive {polygon.Type}: {source}."); break;
                }
            }
        }
        else if (bound is BoundBox)
        {
            var corners = new BoundingBox(bound.BoxMin, bound.BoxMax).GetCorners().Select(v => Vector3.TransformCoordinate(v, transform)).ToArray();
            // SharpDX corner order is verified by the transformed-box self-test.
            int[] faces = [0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 1, 5, 0, 5, 4, 3, 7, 6, 3, 6, 2, 1, 2, 6, 1, 6, 5, 0, 4, 7, 0, 7, 3];
            for (int i = 0; i < faces.Length; i += 3) Triangles.Add([corners[faces[i]], corners[faces[i + 1]], corners[faces[i + 2]]]);
        }
        else if (bound is BoundSphere) AddRound(bound.SphereCenter, bound.SphereCenter, bound.SphereRadius, true, transform);
        else if (bound is BoundCapsule)
        {
            var extent = new Vector3(0, Math.Max(0, bound.SphereRadius - bound.Margin), 0);
            AddRound(bound.SphereCenter - extent, bound.SphereCenter + extent, bound.Margin, true, transform);
        }
        else if (bound is BoundCylinder)
        {
            var extent = new Vector3(0, (bound.BoxMax.Y - bound.BoxMin.Y) * 0.5f, 0);
            AddRound(bound.SphereCenter - extent, bound.SphereCenter + extent, (bound.BoxMax.X - bound.BoxMin.X) * 0.5f, false, transform);
        }
        else Issues.Add($"Unsupported bounds type {bound.Type}: {source}. Supply triangulated collision.");
    }

    void AddTriangle(Vector3[] points, Matrix transform)
    {
        var face = points.Select(v => Vector3.TransformCoordinate(v, transform)).ToArray();
        if (face.Any(v => !float.IsFinite(v.Length()))) throw new InvalidDataException("Invalid YBN vertex.");
        Triangles.Add(face);
    }

    void AddRound(Vector3 a, Vector3 b, float radius, bool capsule, Matrix transform)
    {
        foreach (var face in CollisionPrimitives.Round(a, b, radius, capsule, .025f)) AddTriangle(face, transform);
    }
}
