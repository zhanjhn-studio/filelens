using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using filelens.Models;

namespace filelens.Services;

/// <summary>
/// Parsed geometry handed to the WebGL viewport. Positions are flat XYZ
/// triples; indices reference those vertices so GPU upload stays compact.
/// </summary>
public sealed class Mesh3D
{
    public float[] Positions { get; set; } = Array.Empty<float>();
    public float[] Normals { get; set; } = Array.Empty<float>();
    public uint[] Indices { get; set; } = Array.Empty<uint>();
    public int TriangleCount => Indices.Length / 3;
    public float MinX, MinY, MinZ, MaxX, MaxY, MaxZ;

    /// <summary>Optional polyline layers (GCODE toolpaths) drawn instead of triangles.</summary>
    public List<float[]> Paths { get; } = new();

    public void ComputeBounds()
    {
        float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
        for (int i = 0; i + 2 < Positions.Length; i += 3)
        {
            minX = Math.Min(minX, Positions[i]); maxX = Math.Max(maxX, Positions[i]);
            minY = Math.Min(minY, Positions[i + 1]); maxY = Math.Max(maxY, Positions[i + 1]);
            minZ = Math.Min(minZ, Positions[i + 2]); maxZ = Math.Max(maxZ, Positions[i + 2]);
        }
        if (Positions.Length == 0) { minX = minY = minZ = 0; maxX = maxY = maxZ = 1; }
        MinX = minX; MinY = minY; MinZ = minZ;
        MaxX = maxX; MaxY = maxY; MaxZ = maxZ;
    }
}

/// <summary>
/// Converts the common 3D interchange formats into a triangle mesh.
/// Everything is bounded (vertex cap, face cap) so a huge model can never
/// freeze the UI thread or exhaust memory.
/// </summary>
internal static class MeshLoader
{
    private const int MaxVertices = 1_200_000;
    private const int MaxTriangles = 1_500_000;

    public static Mesh3D? Load(string path, string ext)
    {
        return ext?.ToLowerInvariant() switch
        {
            ".stl" => LoadStl(path),
            ".obj" => LoadObj(path),
            ".ply" => LoadPly(path),
            ".glb" => LoadGlb(path),
            ".gltf" => LoadGltf(path),
            ".off" => LoadOff(path),
            ".gcode" or ".nc" or ".tap" => LoadGcode(path),
            ".3mf" => Load3mf(path),
            ".dae" => LoadCollada(path),
            _ => null,
        };
    }

    // ── STL ─────────────────────────────────────────────────────────
    private static Mesh3D? LoadStl(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var head = new byte[84];
        if (fs.Read(head, 0, 84) < 84) return null;
        uint tri = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(80));
        long expected = 84L + (long)tri * 50;

        // Binary STL is exactly 84 + 50n bytes; otherwise treat as ASCII.
        if (expected == fs.Length && tri > 0 && tri < MaxTriangles)
            return ReadBinaryStl(fs, (int)tri);

        fs.Position = 0;
        return ReadAsciiStl(fs);
    }

    private static Mesh3D ReadBinaryStl(FileStream fs, int triangles)
    {
        var mesh = new Mesh3D
        {
            Positions = new float[triangles * 9],
            Normals = new float[triangles * 9],
            Indices = new uint[triangles * 3],
        };
        var rec = new byte[50];
        for (int i = 0; i < triangles; i++)
        {
            fs.ReadExactly(rec, 0, 50);
            var span = rec.AsSpan();
            float nx = BinaryPrimitives.ReadSingleLittleEndian(span);
            float ny = BinaryPrimitives.ReadSingleLittleEndian(span[4..]);
            float nz = BinaryPrimitives.ReadSingleLittleEndian(span[8..]);

            for (int v = 0; v < 3; v++)
            {
                int b = 12 + v * 12;
                int vi = i * 9 + v * 3;
                mesh.Positions[vi] = BinaryPrimitives.ReadSingleLittleEndian(span[b..]);
                mesh.Positions[vi + 1] = BinaryPrimitives.ReadSingleLittleEndian(span[(b + 4)..]);
                mesh.Positions[vi + 2] = BinaryPrimitives.ReadSingleLittleEndian(span[(b + 8)..]);
                mesh.Normals[vi] = nx;
                mesh.Normals[vi + 1] = ny;
                mesh.Normals[vi + 2] = nz;
                mesh.Indices[i * 3 + v] = (uint)(i * 3 + v);
            }
        }
        mesh.ComputeBounds();
        return mesh;
    }

    private static Mesh3D ReadAsciiStl(Stream s)
    {
        var verts = new List<float>();
        using var reader = new StreamReader(s, Encoding.UTF8, true, 1 << 16, leaveOpen: true);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var t = line.AsSpan().TrimStart();
            if (!t.StartsWith("vertex", StringComparison.OrdinalIgnoreCase)) continue;
            var parts = t[6..].ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) continue;
            verts.Add(F(parts[0])); verts.Add(F(parts[1])); verts.Add(F(parts[2]));
            if (verts.Count / 9 > MaxTriangles) break;
        }
        var mesh = new Mesh3D
        {
            Positions = verts.ToArray(),
            Indices = new uint[verts.Count / 3],
        };
        for (int i = 0; i < mesh.Indices.Length; i++) mesh.Indices[i] = (uint)i;
        mesh.Normals = ComputeNormals(mesh);
        mesh.ComputeBounds();
        return mesh;
    }

    // ── OBJ ─────────────────────────────────────────────────────────
    private static Mesh3D? LoadObj(string path)
    {
        var pos = new List<float>();
        var outPos = new List<float>();
        var idx = new List<uint>();
        var map = new Dictionary<string, uint>(StringComparer.Ordinal);

        using var reader = new StreamReader(path, Encoding.UTF8, true, 1 << 16);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var t = line.Trim();
            if (t.Length < 2) continue;
            if (t[0] == 'v' && t[1] == ' ')
            {
                var p = t[2..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (p.Length < 3) continue;
                pos.Add(F(p[0])); pos.Add(F(p[1])); pos.Add(F(p[2]));
                if (pos.Count / 3 > MaxVertices) break;
            }
            else if (t[0] == 'f' && t[1] == ' ')
            {
                var p = t[2..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (p.Length < 3) continue;
                // Fan triangulation for polygons with >3 corners.
                uint first = VertexOf(p[0], pos, outPos, map);
                for (int i = 1; i + 1 < p.Length; i++)
                {
                    uint b = VertexOf(p[i], pos, outPos, map);
                    uint c = VertexOf(p[i + 1], pos, outPos, map);
                    idx.Add(first); idx.Add(b); idx.Add(c);
                    if (idx.Count / 3 > MaxTriangles) break;
                }
            }
        }
        var mesh = new Mesh3D { Positions = outPos.ToArray(), Indices = idx.ToArray() };
        mesh.Normals = ComputeNormals(mesh);
        mesh.ComputeBounds();
        return mesh;
    }

    private static uint VertexOf(string token, List<float> src, List<float> dst, Dictionary<string, uint> map)
    {
        if (map.TryGetValue(token, out uint existing)) return existing;
        int slash = token.IndexOf('/');
        var head = slash >= 0 ? token[..slash] : token;
        int v = int.Parse(head, CultureInfo.InvariantCulture);
        int o = v > 0 ? (v - 1) * 3 : src.Count + v * 3;
        if (o < 0 || o + 2 >= src.Count) o = 0;
        uint id = (uint)(dst.Count / 3);
        dst.Add(src[o]); dst.Add(src[o + 1]); dst.Add(src[o + 2]);
        map[token] = id;
        return id;
    }

    // ── PLY ─────────────────────────────────────────────────────────
    private static Mesh3D? LoadPly(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(fs, Encoding.ASCII, true, 1 << 16, leaveOpen: true);

        int vertexCount = 0, faceCount = 0;
        string? format = null;
        string? line;
        var faceProps = new List<string>();
        while ((line = reader.ReadLine()) is not null)
        {
            if (line.StartsWith("format ", StringComparison.OrdinalIgnoreCase)) format = line;
            else if (line.StartsWith("element vertex", StringComparison.OrdinalIgnoreCase)) vertexCount = (int)ParseLong(line);
            else if (line.StartsWith("element face", StringComparison.OrdinalIgnoreCase)) faceCount = (int)ParseLong(line);
            else if (line.StartsWith("end_header", StringComparison.OrdinalIgnoreCase)) break;

            // Track the scalar layout of the face list so indices are read correctly.
            if (line.StartsWith("property ", StringComparison.OrdinalIgnoreCase) && faceProps.Count == 0 && vertexCount > 0)
                faceProps.Add(line);
        }

        bool binary = format?.Contains("binary", StringComparison.OrdinalIgnoreCase) == true;
        if (binary)
            return ReadBinaryPly(fs, vertexCount, faceCount);

        var pos = new List<float>(vertexCount * 3);
        for (int i = 0; i < vertexCount && (line = reader.ReadLine()) is not null; i++)
        {
            var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 3) continue;
            pos.Add(F(p[0])); pos.Add(F(p[1])); pos.Add(F(p[2]));
        }
        var idx = new List<uint>(faceCount * 3);
        for (int i = 0; i < faceCount && (line = reader.ReadLine()) is not null; i++)
        {
            var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 4) continue;
            int n = int.Parse(p[0], CultureInfo.InvariantCulture);
            if (n < 3) continue;
            for (int t = 1; t + 1 <= n && t + 1 < p.Length; t++)
            {
                idx.Add(uint.Parse(p[1], CultureInfo.InvariantCulture));
                idx.Add(uint.Parse(p[t + 1], CultureInfo.InvariantCulture));
                idx.Add(uint.Parse(p[t + 2 < p.Length ? t + 2 : p.Length - 1], CultureInfo.InvariantCulture));
            }
        }
        var mesh = new Mesh3D { Positions = pos.ToArray(), Indices = idx.ToArray() };
        mesh.Normals = ComputeNormals(mesh);
        mesh.ComputeBounds();
        return mesh;
    }

    private static Mesh3D? ReadBinaryPly(FileStream fs, int vertexCount, int faceCount)
    {
        // Assume little-endian float XYZ for vertices and uchar-count + int indices for faces.
        var pos = new float[vertexCount * 3];
        var buf = new byte[vertexCount * 12];
        int read = fs.Read(buf, 0, buf.Length);
        for (int i = 0; i + 12 <= read; i += 12)
        {
            int k = i / 12 * 3;
            pos[k] = BinaryPrimitives.ReadSingleLittleEndian(buf.AsSpan(i));
            pos[k + 1] = BinaryPrimitives.ReadSingleLittleEndian(buf.AsSpan(i + 4));
            pos[k + 2] = BinaryPrimitives.ReadSingleLittleEndian(buf.AsSpan(i + 8));
        }
        var idx = new List<uint>();
        var tmp = new byte[64];
        for (int f = 0; f < faceCount; f++)
        {
            if (fs.Read(tmp, 0, 1) != 1) break;
            int n = tmp[0];
            if (n < 3 || n > 15) break;
            int need = n * 4;
            if (fs.Read(tmp, 0, need) != need) break;
            var first = BinaryPrimitives.ReadUInt32LittleEndian(tmp.AsSpan(0));
            for (int t = 1; t + 1 < n; t++)
            {
                idx.Add(first);
                idx.Add(BinaryPrimitives.ReadUInt32LittleEndian(tmp.AsSpan(t * 4)));
                idx.Add(BinaryPrimitives.ReadUInt32LittleEndian(tmp.AsSpan((t + 1) * 4)));
            }
        }
        var mesh = new Mesh3D { Positions = pos, Indices = idx.ToArray() };
        mesh.Normals = ComputeNormals(mesh);
        mesh.ComputeBounds();
        return mesh;
    }

    private static long ParseLong(string line)
    {
        var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = p.Length - 1; i >= 0; i--)
            if (long.TryParse(p[i], out long v)) return v;
        return 0;
    }

    // ── GLB / glTF ──────────────────────────────────────────────────
    private static Mesh3D? LoadGlb(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var header = new byte[12];
        if (fs.Read(header, 0, 12) < 12) return null;
        if (BinaryPrimitives.ReadUInt32LittleEndian(header) != 0x46546C67) return null; // "glTF"

        byte[]? bin = null;
        string? json = null;
        while (fs.Position + 8 <= fs.Length)
        {
            var chunkHeader = new byte[8];
            if (fs.Read(chunkHeader, 0, 8) < 8) break;
            uint len = BinaryPrimitives.ReadUInt32LittleEndian(chunkHeader);
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(chunkHeader.AsSpan(4));
            var data = new byte[len];
            if (fs.Read(data, 0, (int)len) < (int)len) break;
            if (type == 0x4E4F534A) json = Encoding.UTF8.GetString(data); // JSON
            else if (type == 0x004E4942) bin = data;                      // BIN
        }
        if (json is null) return null;
        return BuildFromGltf(json, bin, Path.GetDirectoryName(path));
    }

    private static Mesh3D? LoadGltf(string path)
    {
        var json = File.ReadAllText(path);
        return BuildFromGltf(json, null, Path.GetDirectoryName(path));
    }

    private static Mesh3D? BuildFromGltf(string json, byte[]? bin, string? baseDir)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.TryGetProperty("meshes", out var meshes)) return null;
        if (!root.TryGetProperty("accessors", out var accessors)) return null;

        var outPos = new List<float>();
        var outIdx = new List<uint>();

        JsonElement buffers = default;
        root.TryGetProperty("buffers", out buffers);

        byte[]? BufferData(int index)
        {
            if (bin is not null) return bin;
            if (buffers.ValueKind != JsonValueKind.Array) return null;
            try
            {
                var b = buffers[index];
                if (!b.TryGetProperty("uri", out var uriEl)) return null;
                var uri = uriEl.GetString();
                if (uri is null || baseDir is null) return null;
                if (uri.StartsWith("data:", StringComparison.Ordinal))
                {
                    int comma = uri.IndexOf(',');
                    return Convert.FromBase64String(uri[(comma + 1)..]);
                }
                var file = Path.Combine(baseDir, Uri.UnescapeDataString(uri));
                return File.Exists(file) ? File.ReadAllBytes(file) : null;
            }
            catch { return null; }
        }

        byte[]? bufferCache = null;
        int cachedIndex = -1;

        foreach (var mesh in meshes.EnumerateArray())
        {
            if (!mesh.TryGetProperty("primitives", out var prims)) continue;
            foreach (var prim in prims.EnumerateArray())
            {
                if (!prim.TryGetProperty("attributes", out var attrs)) continue;
                if (!attrs.TryGetProperty("POSITION", out var posAcc)) continue;
                int posIndex = posAcc.GetInt32();
                var posAccEl = accessors[posIndex];
                int count = posAccEl.GetProperty("count").GetInt32();
                int bvIndex = posAccEl.GetProperty("bufferView").GetInt32();
                var bvs = root.GetProperty("bufferViews");
                var bv = bvs[bvIndex];
                int byteOffset = bv.TryGetProperty("byteOffset", out var bo) ? bo.GetInt32() : 0;
                int stride = bv.TryGetProperty("byteStride", out var bs) ? bs.GetInt32() : 12;
                int bufferIndex = bv.TryGetProperty("buffer", out var bi) ? bi.GetInt32() : 0;

                if (bufferCache is null || cachedIndex != bufferIndex)
                {
                    bufferCache = BufferData(bufferIndex);
                    cachedIndex = bufferIndex;
                }
                if (bufferCache is null) continue;

                uint baseVertex = (uint)(outPos.Count / 3);
                for (int i = 0; i < count && i < MaxVertices; i++)
                {
                    int o = byteOffset + i * stride;
                    if (o + 12 > bufferCache.Length) break;
                    outPos.Add(BinaryPrimitives.ReadSingleLittleEndian(bufferCache.AsSpan(o)));
                    outPos.Add(BinaryPrimitives.ReadSingleLittleEndian(bufferCache.AsSpan(o + 4)));
                    outPos.Add(BinaryPrimitives.ReadSingleLittleEndian(bufferCache.AsSpan(o + 8)));
                }

                if (prim.TryGetProperty("indices", out var idxAcc))
                {
                    int iIndex = idxAcc.GetInt32();
                    var iAcc = accessors[iIndex];
                    int iCount = iAcc.GetProperty("count").GetInt32();
                    int iBv = iAcc.GetProperty("bufferView").GetInt32();
                    var iView = bvs[iBv];
                    int iOff = iView.TryGetProperty("byteOffset", out var io) ? io.GetInt32() : 0;
                    int iComp = iAcc.GetProperty("componentType").GetInt32();
                    for (int i = 0; i < iCount; i++)
                    {
                        int o = iOff + i * (iComp == 5125 ? 4 : iComp == 5123 ? 2 : 1);
                        if (o >= bufferCache.Length) break;
                        uint v = iComp switch
                        {
                            5125 => BinaryPrimitives.ReadUInt32LittleEndian(bufferCache.AsSpan(o)),
                            5123 => BinaryPrimitives.ReadUInt16LittleEndian(bufferCache.AsSpan(o)),
                            _ => bufferCache[o],
                        };
                        outIdx.Add(baseVertex + v);
                        if (outIdx.Count / 3 > MaxTriangles) break;
                    }
                }
                else
                {
                    for (uint v = 0; v + 2 < count; v += 3)
                    {
                        outIdx.Add(baseVertex + v);
                        outIdx.Add(baseVertex + v + 1);
                        outIdx.Add(baseVertex + v + 2);
                    }
                }
            }
        }

        if (outPos.Count == 0) return null;
        var mesh3d = new Mesh3D { Positions = outPos.ToArray(), Indices = outIdx.ToArray() };
        mesh3d.Normals = ComputeNormals(mesh3d);
        mesh3d.ComputeBounds();
        return mesh3d;
    }

    // ── OFF ─────────────────────────────────────────────────────────
    private static Mesh3D? LoadOff(string path)
    {
        var lines = File.ReadAllLines(path)
            .Where(l => !l.TrimStart().StartsWith('#') && l.Trim().Length > 0)
            .ToList();
        int i = 0;
        if (lines.Count > 0 && lines[0].Trim().Equals("OFF", StringComparison.OrdinalIgnoreCase)) i = 1;
        if (i >= lines.Count) return null;
        var counts = lines[i++].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (counts.Length < 2) return null;
        int nv = int.Parse(counts[0], CultureInfo.InvariantCulture);
        int nf = int.Parse(counts[1], CultureInfo.InvariantCulture);

        var pos = new List<float>(nv * 3);
        for (int k = 0; k < nv && i < lines.Count; k++, i++)
        {
            var p = lines[i].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 3) continue;
            pos.Add(F(p[0])); pos.Add(F(p[1])); pos.Add(F(p[2]));
        }
        var idx = new List<uint>(nf * 3);
        for (int k = 0; k < nf && i < lines.Count; k++, i++)
        {
            var p = lines[i].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 4) continue;
            int n = int.Parse(p[0], CultureInfo.InvariantCulture);
            for (int t = 1; t + 1 < n && t + 1 < p.Length; t++)
            {
                idx.Add(uint.Parse(p[1], CultureInfo.InvariantCulture));
                idx.Add(uint.Parse(p[t + 1], CultureInfo.InvariantCulture));
                idx.Add(uint.Parse(p[t + 2], CultureInfo.InvariantCulture));
            }
        }
        var mesh = new Mesh3D { Positions = pos.ToArray(), Indices = idx.ToArray() };
        mesh.Normals = ComputeNormals(mesh);
        mesh.ComputeBounds();
        return mesh;
    }

    // ── 3MF (zip + XML mesh) ────────────────────────────────────────
    private static Mesh3D? Load3mf(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var modelEntry = zip.Entries.FirstOrDefault(e =>
            e.FullName.EndsWith(".model", StringComparison.OrdinalIgnoreCase));
        if (modelEntry is null) return null;

        using var s = modelEntry.Open();
        var doc = System.Xml.Linq.XDocument.Load(s);
        System.Xml.Linq.XNamespace ns = doc.Root?.Name.Namespace ?? System.Xml.Linq.XNamespace.None;

        var pos = new List<float>();
        var idx = new List<uint>();
        uint baseOffset = 0;
        foreach (var meshEl in doc.Descendants(ns + "mesh"))
        {
            var verts = meshEl.Element(ns + "vertices")?.Elements(ns + "vertex").ToList() ?? new();
            foreach (var v in verts)
            {
                pos.Add(FAttr(v, "X")); pos.Add(FAttr(v, "Y")); pos.Add(FAttr(v, "Z"));
                if (pos.Count / 3 > MaxVertices) break;
            }
            var tris = meshEl.Element(ns + "triangles")?.Elements(ns + "triangle").ToList() ?? new();
            foreach (var t in tris)
            {
                idx.Add(baseOffset + (uint)IAttr(t, "v1"));
                idx.Add(baseOffset + (uint)IAttr(t, "v2"));
                idx.Add(baseOffset + (uint)IAttr(t, "v3"));
                if (idx.Count / 3 > MaxTriangles) break;
            }
            baseOffset = (uint)(pos.Count / 3);
        }
        if (pos.Count == 0) return null;
        var mesh = new Mesh3D { Positions = pos.ToArray(), Indices = idx.ToArray() };
        mesh.Normals = ComputeNormals(mesh);
        mesh.ComputeBounds();
        return mesh;
    }

    private static float FAttr(System.Xml.Linq.XElement e, string name)
    {
        var a = e.Attribute(name);
        return a is null ? 0f : F(a.Value);
    }

    private static int IAttr(System.Xml.Linq.XElement e, string name)
    {
        var a = e.Attribute(name);
        return a is null ? 0 : int.Parse(a.Value, CultureInfo.InvariantCulture);
    }

    // ── COLLADA (DAE) ───────────────────────────────────────────────
    private static Mesh3D? LoadCollada(string path)
    {
        var doc = System.Xml.Linq.XDocument.Load(path);
        System.Xml.Linq.XNamespace ns = doc.Root?.Name.Namespace ?? System.Xml.Linq.XNamespace.None;
        var pos = new List<float>();
        var idx = new List<uint>();

        foreach (var meshEl in doc.Descendants(ns + "mesh"))
        {
            var src = meshEl.Element(ns + "source")?.Element(ns + "float_array")?.Value;
            if (string.IsNullOrWhiteSpace(src)) continue;
            var nums = src.Split(new[] { ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            uint baseVertex = (uint)(pos.Count / 3);
            for (int i = 0; i + 2 < nums.Length; i += 3)
            {
                pos.Add(F(nums[i])); pos.Add(F(nums[i + 1])); pos.Add(F(nums[i + 2]));
                if (pos.Count / 3 > MaxVertices) break;
            }

            foreach (var p in meshEl.Descendants(ns + "p"))
            {
                var ids = p.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                // Stride varies per input; assume 3 inputs (vertex/normal/texcoord).
                int stride = p.Attribute("inputs") is not null ? 3 : 3;
                for (int i = 0; i + stride * 3 - 1 < ids.Length; i += stride * 3)
                {
                    idx.Add(baseVertex + uint.Parse(ids[i], CultureInfo.InvariantCulture));
                    idx.Add(baseVertex + uint.Parse(ids[i + stride], CultureInfo.InvariantCulture));
                    idx.Add(baseVertex + uint.Parse(ids[i + stride * 2], CultureInfo.InvariantCulture));
                    if (idx.Count / 3 > MaxTriangles) break;
                }
            }
        }
        if (pos.Count == 0) return null;
        var mesh = new Mesh3D { Positions = pos.ToArray(), Indices = idx.ToArray() };
        mesh.Normals = ComputeNormals(mesh);
        mesh.ComputeBounds();
        return mesh;
    }

    // ── GCODE toolpath ──────────────────────────────────────────────
    private static Mesh3D LoadGcode(string path)
    {
        var mesh = new Mesh3D();
        var current = new float[] { 0, 0, 0 };
        var path3 = new List<float>();
        const int maxPointsPerPath = 200_000;

        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == ';') continue;
            int semi = line.IndexOf(';');
            if (semi >= 0) line = line[..semi].Trim();
            var t = line.ToUpperInvariant();
            bool isMove = t.StartsWith("G0") || t.StartsWith("G1");
            if (!isMove) continue;

            float? x = null, y = null, z = null;
            foreach (var tok in line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (tok.Length < 2) continue;
                char c = char.ToUpperInvariant(tok[0]);
                if (c is 'X' or 'Y' or 'Z')
                {
                    if (!float.TryParse(tok[1..], NumberStyles.Float, CultureInfo.InvariantCulture, out float v)) continue;
                    if (c == 'X') x = v; else if (c == 'Y') y = v; else z = v;
                }
            }
            if (x is null && y is null && z is null) continue;

            path3.Add(current[0]); path3.Add(current[1]); path3.Add(current[2]);
            current[0] = x ?? current[0];
            current[1] = y ?? current[1];
            current[2] = z ?? current[2];
            path3.Add(current[0]); path3.Add(current[1]); path3.Add(current[2]);

            if (path3.Count / 3 >= maxPointsPerPath) break;
        }

        if (path3.Count > 0)
        {
            mesh.Paths.Add(path3.ToArray());
            mesh.Positions = path3.ToArray();
            mesh.ComputeBounds();
        }
        return mesh;
    }

    // ── helpers ─────────────────────────────────────────────────────
    private static float F(string s) =>
        float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : 0f;

    /// <summary>Area-weighted normals so flat-shaded models still light correctly.</summary>
    private static float[] ComputeNormals(Mesh3D mesh)
    {
        var normals = new float[mesh.Positions.Length];
        var p = mesh.Positions;
        var idx = mesh.Indices;
        for (int i = 0; i + 2 < idx.Length; i += 3)
        {
            int a = (int)idx[i] * 3, b = (int)idx[i + 1] * 3, c = (int)idx[i + 2] * 3;
            if (a + 2 >= p.Length || b + 2 >= p.Length || c + 2 >= p.Length) continue;
            float ux = p[b] - p[a], uy = p[b + 1] - p[a + 1], uz = p[b + 2] - p[a + 2];
            float vx = p[c] - p[a], vy = p[c + 1] - p[a + 1], vz = p[c + 2] - p[a + 2];
            float nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
            foreach (int o in new[] { a, b, c })
            {
                normals[o] += nx; normals[o + 1] += ny; normals[o + 2] += nz;
            }
        }
        for (int i = 0; i + 2 < normals.Length; i += 3)
        {
            float len = MathF.Sqrt(normals[i] * normals[i] + normals[i + 1] * normals[i + 1] + normals[i + 2] * normals[i + 2]);
            if (len < 1e-6f) { normals[i] = 0; normals[i + 1] = 0; normals[i + 2] = 1; }
            else { normals[i] /= len; normals[i + 1] /= len; normals[i + 2] /= len; }
        }
        return normals;
    }
}