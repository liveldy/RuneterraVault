using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using LeagueToolkit.IO.SimpleSkinFile;
using LeagueToolkit.IO.SkeletonFile;
using LeagueToolkit.IO.StaticObjectFile;

namespace RuneterraVault.Core.LoL;

public sealed record ModelMeshPart(
    string Name,
    float[] Positions,
    float[] Normals,
    float[] TexCoords,
    int[] Indices,
    byte[]? BoneIndices = null,
    float[]? Weights = null)
{
    public int VertexCount => Positions.Length / 3;
    public int TriangleCount => Indices.Length / 3;
}

public sealed record DecodedModel(
    string Name,
    string Kind,
    IReadOnlyList<ModelMeshPart> Parts,
    Vector3 Min,
    Vector3 Max)
{
    public int VertexCount => Parts.Sum(p => p.VertexCount);
    public int TriangleCount => Parts.Sum(p => p.TriangleCount);
    public Vector3 Center => (Min + Max) * 0.5f;
    public Vector3 Size => Max - Min;
    public string Summary => $"{Kind} · {Parts.Count} 子网格 · {VertexCount:N0} 顶点 · {TriangleCount:N0} 三角面";
}

public sealed record DecodedSkeleton(string Name, int JointCount, int InfluenceCount, IReadOnlyList<string> JointNames);

public static class ModelService
{
    public static DecodedModel Decode(byte[] bytes, string? extension = null)
    {
        var ext = extension?.TrimStart('.').ToLowerInvariant() ?? "";
        if (ext is "scb" or "sco" || (bytes.Length >= 8 && bytes.AsSpan(0, 8).SequenceEqual("r3d2Mesh"u8)))
            return DecodeStatic(bytes, ext == "sco" ? "SCO" : "SCB");
        if (ext == "skn" || (bytes.Length >= 4 && bytes[0] == 0x33 && bytes[1] == 0x22 && bytes[2] == 0x11 && bytes[3] == 0x00))
            return DecodeSimpleSkin(bytes);

        throw new NotSupportedException($"不支持的模型格式: {ext}");
    }

    public static DecodedSkeleton DecodeSkeleton(byte[] bytes, string? fallbackName = null)
    {
        using var ms = new MemoryStream(bytes, writable: false);
        var skl = new Skeleton(ms, true);
        return new DecodedSkeleton(
            string.IsNullOrWhiteSpace(skl.Name) ? (fallbackName ?? "Skeleton") : skl.Name,
            skl.Joints.Count,
            skl.Influences.Count,
            skl.Joints.Select(j => j.Name ?? $"joint_{j.ID}").ToList());
    }

    private static DecodedModel DecodeStatic(byte[] bytes, string kind)
    {
        using var ms = new MemoryStream(bytes, writable: false);
        var obj = StaticObject.ReadSCB(ms);
        var parts = new List<ModelMeshPart>(obj.Submeshes.Count);
        foreach (var sub in obj.Submeshes)
        {
            if (sub.Vertices.Count == 0) continue;
            var pos = new float[sub.Vertices.Count * 3];
            var uv = new float[sub.Vertices.Count * 2];
            for (int i = 0; i < sub.Vertices.Count; i++)
            {
                var v = sub.Vertices[i];
                pos[i * 3] = v.Position.X;
                pos[i * 3 + 1] = v.Position.Y;
                pos[i * 3 + 2] = v.Position.Z;
                uv[i * 2] = v.UV.X;
                uv[i * 2 + 1] = v.UV.Y;
            }
            parts.Add(new ModelMeshPart(sub.Name, pos, Array.Empty<float>(), uv, sub.Indices.Select(x => (int)x).ToArray()));
        }
        return BuildBounds(string.IsNullOrWhiteSpace(obj.Name) ? kind : obj.Name, kind, parts);
    }

    private static DecodedModel DecodeSimpleSkin(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes, writable: false);
        var skn = new SimpleSkin(ms, false);
        var parts = new List<ModelMeshPart>(skn.Submeshes.Count);
        foreach (var sub in skn.Submeshes)
        {
            if (sub.Vertices.Count == 0) continue;
            var pos = new float[sub.Vertices.Count * 3];
            var norm = new float[sub.Vertices.Count * 3];
            var uv = new float[sub.Vertices.Count * 2];
            var bones = new byte[sub.Vertices.Count * 4];
            var weights = new float[sub.Vertices.Count * 4];

            for (int i = 0; i < sub.Vertices.Count; i++)
            {
                var v = sub.Vertices[i];
                pos[i * 3] = v.Position.X;
                pos[i * 3 + 1] = v.Position.Y;
                pos[i * 3 + 2] = v.Position.Z;
                norm[i * 3] = v.Normal.X;
                norm[i * 3 + 1] = v.Normal.Y;
                norm[i * 3 + 2] = v.Normal.Z;
                uv[i * 2] = v.UV.X;
                uv[i * 2 + 1] = v.UV.Y;
                if (v.BoneIndices is { Length: >= 4 })
                    Buffer.BlockCopy(v.BoneIndices, 0, bones, i * 4, 4);
                if (v.Weights is { Length: >= 4 })
                    Buffer.BlockCopy(v.Weights, 0, weights, i * 16, 16);
            }
            parts.Add(new ModelMeshPart(sub.Name, pos, norm, uv, sub.Indices.Select(x => (int)x).ToArray(), bones, weights));
        }
        return BuildBounds("SimpleSkin", "SKN", parts);
    }

    private static DecodedModel BuildBounds(string name, string kind, IReadOnlyList<ModelMeshPart> parts)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        bool any = false;
        foreach (var p in parts)
        {
            for (int i = 0; i + 2 < p.Positions.Length; i += 3)
            {
                any = true;
                var v = new Vector3(p.Positions[i], p.Positions[i + 1], p.Positions[i + 2]);
                min = Vector3.Min(min, v);
                max = Vector3.Max(max, v);
            }
        }
        if (!any) { min = Vector3.Zero; max = Vector3.Zero; }
        return new DecodedModel(name, kind, parts, min, max);
    }

    public static void ExportObj(DecodedModel model, string objPath, string? textureFileName = null)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(objPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var sb = new StringBuilder();
        sb.AppendLine($"# Exported by RuneterraVault ({model.Name})");
        if (!string.IsNullOrWhiteSpace(textureFileName))
        {
            var mtlName = Path.GetFileNameWithoutExtension(objPath) + ".mtl";
            sb.AppendLine($"mtllib {mtlName}");
            File.WriteAllText(Path.Combine(dir!, mtlName),
                $"newmtl default_mat\nKd 1.0 1.0 1.0\nmap_Kd {textureFileName}\n");
        }

        int vOffset = 1;
        foreach (var part in model.Parts)
        {
            sb.AppendLine($"g {part.Name}");
            if (!string.IsNullOrWhiteSpace(textureFileName))
                sb.AppendLine("usemtl default_mat");

            for (int i = 0; i < part.VertexCount; i++)
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "v {0:G6} {1:G6} {2:G6}",
                    part.Positions[i * 3], part.Positions[i * 3 + 1], part.Positions[i * 3 + 2]));

            for (int i = 0; i < part.VertexCount; i++)
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "vt {0:G6} {1:G6}",
                    part.TexCoords[i * 2], 1f - part.TexCoords[i * 2 + 1]));

            bool hasNorm = part.Normals.Length == part.Positions.Length;
            if (hasNorm)
            {
                for (int i = 0; i < part.VertexCount; i++)
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "vn {0:G6} {1:G6} {2:G6}",
                        part.Normals[i * 3], part.Normals[i * 3 + 1], part.Normals[i * 3 + 2]));
            }

            for (int i = 0; i + 2 < part.Indices.Length; i += 3)
            {
                int a = part.Indices[i] + vOffset;
                int b = part.Indices[i + 1] + vOffset;
                int c = part.Indices[i + 2] + vOffset;
                sb.AppendLine(hasNorm
                    ? $"f {a}/{a}/{a} {b}/{b}/{b} {c}/{c}/{c}"
                    : $"f {a}/{a} {b}/{b} {c}/{c}");
            }
            vOffset += part.VertexCount;
        }
        File.WriteAllText(objPath, sb.ToString(), Encoding.UTF8);
    }

    /// <summary>Exports a self-contained glTF 2.0 binary (.glb) with mesh, UVs, normals, and optional PNG baseColor texture.</summary>
    public static void ExportGlb(DecodedModel model, string glbPath, byte[]? pngTextureBytes = null)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(glbPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        using var bin = new MemoryStream();
        var bufferViews = new List<object>();
        var accessors = new List<object>();
        var primitives = new List<object>();

        int? imageIdx = null;
        int? textureIdx = null;
        int? matIdx = null;

        if (pngTextureBytes is { Length: > 0 })
        {
            int imgOffset = (int)bin.Position;
            bin.Write(pngTextureBytes, 0, pngTextureBytes.Length);
            PadTo4(bin);
            int bvImg = bufferViews.Count;
            bufferViews.Add(new { buffer = 0, byteOffset = imgOffset, byteLength = pngTextureBytes.Length });
            imageIdx = 0;
            textureIdx = 0;
            matIdx = 0;
        }

        foreach (var part in model.Parts)
        {
            if (part.VertexCount == 0 || part.Indices.Length == 0) continue;

            // Positions
            int posOff = (int)bin.Position;
            var pMin = new float[] { float.MaxValue, float.MaxValue, float.MaxValue };
            var pMax = new float[] { float.MinValue, float.MinValue, float.MinValue };
            for (int i = 0; i < part.VertexCount; i++)
            {
                float x = part.Positions[i * 3], y = part.Positions[i * 3 + 1], z = part.Positions[i * 3 + 2];
                pMin[0] = Math.Min(pMin[0], x); pMin[1] = Math.Min(pMin[1], y); pMin[2] = Math.Min(pMin[2], z);
                pMax[0] = Math.Max(pMax[0], x); pMax[1] = Math.Max(pMax[1], y); pMax[2] = Math.Max(pMax[2], z);
                WriteF32(bin, x); WriteF32(bin, y); WriteF32(bin, z);
            }
            int posLen = (int)bin.Position - posOff;
            int bvPos = bufferViews.Count;
            bufferViews.Add(new { buffer = 0, byteOffset = posOff, byteLength = posLen, target = 34962 });
            int accPos = accessors.Count;
            accessors.Add(new { bufferView = bvPos, componentType = 5126, count = part.VertexCount, type = "VEC3", min = pMin, max = pMax });

            // UVs
            int uvOff = (int)bin.Position;
            for (int i = 0; i < part.VertexCount; i++)
            {
                WriteF32(bin, part.TexCoords[i * 2]);
                WriteF32(bin, part.TexCoords[i * 2 + 1]);
            }
            int uvLen = (int)bin.Position - uvOff;
            int bvUv = bufferViews.Count;
            bufferViews.Add(new { buffer = 0, byteOffset = uvOff, byteLength = uvLen, target = 34962 });
            int accUv = accessors.Count;
            accessors.Add(new { bufferView = bvUv, componentType = 5126, count = part.VertexCount, type = "VEC2" });

            int? accNorm = null;
            if (part.Normals.Length == part.Positions.Length)
            {
                int nOff = (int)bin.Position;
                for (int i = 0; i < part.Normals.Length; i++) WriteF32(bin, part.Normals[i]);
                int nLen = (int)bin.Position - nOff;
                int bvNorm = bufferViews.Count;
                bufferViews.Add(new { buffer = 0, byteOffset = nOff, byteLength = nLen, target = 34962 });
                accNorm = accessors.Count;
                accessors.Add(new { bufferView = bvNorm, componentType = 5126, count = part.VertexCount, type = "VEC3" });
            }

            // Indices (UNSIGNED_INT 5125)
            int idxOff = (int)bin.Position;
            foreach (int idx in part.Indices) WriteU32(bin, (uint)idx);
            int idxLen = (int)bin.Position - idxOff;
            PadTo4(bin);
            int bvIdx = bufferViews.Count;
            bufferViews.Add(new { buffer = 0, byteOffset = idxOff, byteLength = idxLen, target = 34963 });
            int accIdx = accessors.Count;
            accessors.Add(new { bufferView = bvIdx, componentType = 5125, count = part.Indices.Length, type = "SCALAR" });

            var attrs = new Dictionary<string, int>
            {
                ["POSITION"] = accPos,
                ["TEXCOORD_0"] = accUv
            };
            if (accNorm.HasValue) attrs["NORMAL"] = accNorm.Value;

            var prim = new Dictionary<string, object>
            {
                ["attributes"] = attrs,
                ["indices"] = accIdx
            };
            if (matIdx.HasValue) prim["material"] = matIdx.Value;
            primitives.Add(prim);
        }

        var root = new Dictionary<string, object>
        {
            ["asset"] = new { version = "2.0", generator = "RuneterraVault" },
            ["scene"] = 0,
            ["scenes"] = new[] { new { nodes = new[] { 0 } } },
            ["nodes"] = new[] { new { mesh = 0, name = model.Name } },
            ["meshes"] = new[] { new { name = model.Name, primitives } },
            ["buffers"] = new[] { new { byteLength = (int)bin.Length } },
            ["bufferViews"] = bufferViews,
            ["accessors"] = accessors
        };

        if (imageIdx.HasValue && textureIdx.HasValue && matIdx.HasValue)
        {
            root["images"] = new[] { new { bufferView = 0, mimeType = "image/png" } };
            root["textures"] = new[] { new { source = 0 } };
            root["materials"] = new[]
            {
                new
                {
                    name = "BaseMaterial",
                    pbrMetallicRoughness = new
                    {
                        baseColorTexture = new { index = 0 },
                        metallicFactor = 0.05,
                        roughnessFactor = 0.85
                    },
                    doubleSided = true
                }
            };
        }

        var jsonBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(root));
        int jsonPad = (4 - (jsonBytes.Length % 4)) % 4;
        var binBytes = bin.ToArray();
        int totalLen = 12 + 8 + jsonBytes.Length + jsonPad + 8 + binBytes.Length;

        using var outFs = File.Create(glbPath);
        using var bw = new BinaryWriter(outFs);
        bw.Write(0x46546C67u); // glTF magic
        bw.Write(2u);          // version 2
        bw.Write((uint)totalLen);

        bw.Write((uint)(jsonBytes.Length + jsonPad));
        bw.Write(0x4E4F534Au); // JSON chunk
        bw.Write(jsonBytes);
        for (int i = 0; i < jsonPad; i++) bw.Write((byte)0x20);

        bw.Write((uint)binBytes.Length);
        bw.Write(0x004E4942u); // BIN chunk
        bw.Write(binBytes);
    }

    private static void WriteF32(Stream s, float v)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteSingleLittleEndian(buf, v);
        s.Write(buf);
    }

    private static void WriteU32(Stream s, uint v)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(buf, v);
        s.Write(buf);
    }

    private static void PadTo4(Stream s)
    {
        while ((s.Position & 3) != 0) s.WriteByte(0);
    }
}
