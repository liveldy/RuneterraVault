using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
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
    float[]? Weights = null,
    byte[]? VertexColors = null)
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

public sealed record SkinnedPoseResult(
    IReadOnlyList<ModelMeshPart> Parts,
    Vector3[] JointWorldPositions,
    (int ParentIndex, int ChildIndex)[] BoneSegments);

public static class ModelService
{
    public static DecodedModel Decode(byte[] bytes, string? extension = null)
    {
        var ext = extension?.TrimStart('.').ToLowerInvariant() ?? "";
        if (bytes.Length >= 8 && bytes.AsSpan(0, 8).SequenceEqual("r3d2Mesh"u8))
            return DecodeStaticScb(bytes, ext == "sco" ? "SCO" : "SCB");
        if (bytes.Length >= 13 && bytes.AsSpan(0, 13).SequenceEqual("[ObjectBegin]"u8) || ext == "sco")
            return DecodeStaticSco(bytes);
        if (ext == "scb")
            return DecodeStaticScb(bytes, "SCB");
        if (ext == "skn" || (bytes.Length >= 4 && bytes[0] == 0x33 && bytes[1] == 0x22 && bytes[2] == 0x11 && bytes[3] == 0x00))
            return DecodeSimpleSkin(bytes);

        throw new NotSupportedException($"不支持的模型格式: {ext}");
    }

    public static DecodedSkeleton DecodeSkeleton(byte[] bytes, string? fallbackName = null)
    {
        try
        {
            var rig = RigSkeleton.Parse(bytes, fallbackName);
            return new DecodedSkeleton(rig.Name, rig.Joints.Count, rig.Influences.Length, rig.Joints.Select(j => j.Name).ToList());
        }
        catch
        {
            using var ms = new MemoryStream(bytes, writable: false);
            var skl = new Skeleton(ms, true);
            return new DecodedSkeleton(
                string.IsNullOrWhiteSpace(skl.Name) ? (fallbackName ?? "Skeleton") : skl.Name,
                skl.Joints.Count,
                skl.Influences.Count,
                skl.Joints.Select(j => j.Name ?? $"joint_{j.ID}").ToList());
        }
    }

    public static SkinnedPoseResult EvaluateSkinPose(
        DecodedModel model,
        RigSkeleton rig,
        IAnimationEvaluator? anim = null,
        float time = 0f)
    {
        int jointCount = rig.Joints.Count;
        var worldMatrices = AnimationLoader.ComputeWorldPoseMatrices(rig, anim, time);
        var jointPositions = new Vector3[jointCount];
        var boneSegments = new List<(int ParentIndex, int ChildIndex)>(jointCount);

        for (int i = 0; i < jointCount; i++)
        {
            jointPositions[i] = worldMatrices[i].Translation;
            int parent = rig.Joints[i].ParentId;
            if (parent >= 0 && parent < jointCount && parent != i)
                boneSegments.Add((parent, i));
        }

        // Fast-path bind pose: avoid allocating deformed vertex arrays when no animation is active
        if (anim is null)
            return new SkinnedPoseResult(model.Parts, jointPositions, boneSegments.ToArray());

        var skinMatrices = new Matrix4x4[jointCount];
        for (int i = 0; i < jointCount; i++)
            skinMatrices[i] = rig.Joints[i].InverseBindTransform * worldMatrices[i];

        var deformedParts = new List<ModelMeshPart>(model.Parts.Count);
        var influences = rig.Influences;

        foreach (var part in model.Parts)
        {
            int vc = part.VertexCount;
            if (part.BoneIndices is null || part.Weights is null || part.BoneIndices.Length < vc * 4 || part.Weights.Length < vc * 4)
            {
                deformedParts.Add(part);
                continue;
            }

            var dstPos = new float[vc * 3];
            var hasNorm = part.Normals.Length == vc * 3;
            var dstNorm = hasNorm ? new float[vc * 3] : Array.Empty<float>();

            for (int v = 0; v < vc; v++)
            {
                int pBase = v * 3;
                int bBase = v * 4;
                var srcPos = new Vector3(part.Positions[pBase], part.Positions[pBase + 1], part.Positions[pBase + 2]);
                var srcNorm = hasNorm ? new Vector3(part.Normals[pBase], part.Normals[pBase + 1], part.Normals[pBase + 2]) : Vector3.UnitY;

                Vector3 outPos = Vector3.Zero;
                Vector3 outNorm = Vector3.Zero;
                float totalW = 0f;

                for (int k = 0; k < 4; k++)
                {
                    float w = part.Weights[bBase + k];
                    if (w <= 0.0001f) continue;

                    int infIdx = part.BoneIndices[bBase + k];
                    int jointId = infIdx < influences.Length ? influences[infIdx] : infIdx;
                    if ((uint)jointId >= (uint)jointCount) continue;

                    ref readonly var mat = ref skinMatrices[jointId];
                    outPos += Vector3.Transform(srcPos, mat) * w;
                    if (hasNorm) outNorm += Vector3.TransformNormal(srcNorm, mat) * w;
                    totalW += w;
                }

                if (totalW <= 0.0001f)
                {
                    outPos = srcPos;
                    outNorm = srcNorm;
                }
                else if (MathF.Abs(totalW - 1f) > 0.01f)
                {
                    outPos /= totalW;
                }

                dstPos[pBase] = outPos.X;
                dstPos[pBase + 1] = outPos.Y;
                dstPos[pBase + 2] = outPos.Z;
                if (hasNorm)
                {
                    var n = outNorm.LengthSquared() > 1e-8f ? Vector3.Normalize(outNorm) : Vector3.UnitY;
                    dstNorm[pBase] = n.X;
                    dstNorm[pBase + 1] = n.Y;
                    dstNorm[pBase + 2] = n.Z;
                }
            }

            deformedParts.Add(part with { Positions = dstPos, Normals = dstNorm });
        }

        return new SkinnedPoseResult(deformedParts, jointPositions, boneSegments.ToArray());
    }

    private static DecodedModel DecodeStaticScb(byte[] bytes, string kind)
    {
        using var ms = new MemoryStream(bytes, writable: false);
        var obj = StaticObject.ReadSCB(ms);
        return ConvertStaticObject(obj, kind);
    }

    private static DecodedModel DecodeStaticSco(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes, writable: false);
        var obj = StaticObject.ReadSCO(ms);
        return ConvertStaticObject(obj, "SCO");
    }

    private static DecodedModel ConvertStaticObject(StaticObject obj, string kind)
    {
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
            var norm = ComputeSmoothNormals(pos, sub.Indices.Select(x => (int)x).ToArray());
            parts.Add(new ModelMeshPart(sub.Name, pos, norm, uv, sub.Indices.Select(x => (int)x).ToArray()));
        }
        return BuildBounds(string.IsNullOrWhiteSpace(obj.Name) ? kind : obj.Name, kind, parts);
    }

    private static DecodedModel DecodeSimpleSkin(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes, writable: false);
        using var br = new BinaryReader(ms, Encoding.UTF8, leaveOpen: true);

        uint magic = br.ReadUInt32();
        if (magic != 0x00112233u)
            throw new InvalidDataException($"无效的 SKN 文件标识: 0x{magic:x8}");

        ushort major = br.ReadUInt16();
        ushort minor = br.ReadUInt16();
        if (major is not (0 or 2 or 4))
            throw new InvalidDataException($"不支持的 SKN 版本: v{major}.{minor}");

        var ranges = new List<(string Name, int StartVertex, int VertexCount, int StartIndex, int IndexCount)>();
        int indexCount;
        int vertexCount;
        int vertexStride = 52;

        if (major == 0)
        {
            indexCount = br.ReadInt32();
            vertexCount = br.ReadInt32();
            ranges.Add(("Base", 0, vertexCount, 0, indexCount));
        }
        else
        {
            uint rangeCount = br.ReadUInt32();
            for (int i = 0; i < rangeCount; i++)
            {
                string matName = ReadPaddedAscii(br, 64);
                int startV = br.ReadInt32();
                int countV = br.ReadInt32();
                int startI = br.ReadInt32();
                int countI = br.ReadInt32();
                ranges.Add((string.IsNullOrWhiteSpace(matName) ? $"Submesh_{i}" : matName, startV, countV, startI, countI));
            }

            if (major == 4)
                _ = br.ReadUInt32(); // flags

            indexCount = br.ReadInt32();
            vertexCount = br.ReadInt32();

            if (major == 4)
            {
                vertexStride = Math.Max(52, (int)br.ReadUInt32());
                _ = br.ReadInt32(); // vertexType: 0=Basic(52), 1=Color(56), 2=Tangent(72)
                br.BaseStream.Seek(24 + 16, SeekOrigin.Current); // AABB + BoundingSphere
            }
        }

        var indices = new ushort[indexCount];
        for (int i = 0; i < indexCount; i++)
            indices[i] = br.ReadUInt16();

        long vertexDataStart = br.BaseStream.Position;
        long availableBytes = br.BaseStream.Length - vertexDataStart;
        if (availableBytes < (long)vertexCount * vertexStride && vertexCount > 0)
            vertexStride = Math.Max(52, (int)(availableBytes / vertexCount));

        bool hasColors = vertexStride >= 56;
        var allPos = new float[vertexCount * 3];
        var allBones = new byte[vertexCount * 4];
        var allWeights = new float[vertexCount * 4];
        var allNorm = new float[vertexCount * 3];
        var allUv = new float[vertexCount * 2];
        var allColor = hasColors ? new byte[vertexCount * 4] : null;

        byte[] rowBuf = new byte[vertexStride];
        for (int v = 0; v < vertexCount; v++)
        {
            int read = br.Read(rowBuf, 0, vertexStride);
            if (read < 52) break;
            var s = rowBuf.AsSpan();

            allPos[v * 3] = BinaryPrimitives.ReadSingleLittleEndian(s.Slice(0, 4));
            allPos[v * 3 + 1] = BinaryPrimitives.ReadSingleLittleEndian(s.Slice(4, 4));
            allPos[v * 3 + 2] = BinaryPrimitives.ReadSingleLittleEndian(s.Slice(8, 4));

            allBones[v * 4] = s[12];
            allBones[v * 4 + 1] = s[13];
            allBones[v * 4 + 2] = s[14];
            allBones[v * 4 + 3] = s[15];

            float w0 = BinaryPrimitives.ReadSingleLittleEndian(s.Slice(16, 4));
            float w1 = BinaryPrimitives.ReadSingleLittleEndian(s.Slice(20, 4));
            float w2 = BinaryPrimitives.ReadSingleLittleEndian(s.Slice(24, 4));
            float w3 = BinaryPrimitives.ReadSingleLittleEndian(s.Slice(28, 4));
            allWeights[v * 4] = w0;
            allWeights[v * 4 + 1] = w1;
            allWeights[v * 4 + 2] = w2;
            allWeights[v * 4 + 3] = w3;

            allNorm[v * 3] = BinaryPrimitives.ReadSingleLittleEndian(s.Slice(32, 4));
            allNorm[v * 3 + 1] = BinaryPrimitives.ReadSingleLittleEndian(s.Slice(36, 4));
            allNorm[v * 3 + 2] = BinaryPrimitives.ReadSingleLittleEndian(s.Slice(40, 4));

            allUv[v * 2] = BinaryPrimitives.ReadSingleLittleEndian(s.Slice(44, 4));
            allUv[v * 2 + 1] = BinaryPrimitives.ReadSingleLittleEndian(s.Slice(48, 4));

            if (hasColors && allColor is not null)
            {
                // BGRA in file -> RGBA
                allColor[v * 4] = s[54];
                allColor[v * 4 + 1] = s[53];
                allColor[v * 4 + 2] = s[52];
                allColor[v * 4 + 3] = s[55];
            }
        }

        var parts = new List<ModelMeshPart>(ranges.Count);
        foreach (var r in ranges)
        {
            if (r.VertexCount <= 0 || r.IndexCount <= 0) continue;
            int sv = Math.Clamp(r.StartVertex, 0, vertexCount);
            int vc = Math.Min(r.VertexCount, vertexCount - sv);
            int si = Math.Clamp(r.StartIndex, 0, indexCount);
            int ic = Math.Min(r.IndexCount, indexCount - si);
            if (vc <= 0 || ic <= 0) continue;

            var pos = new float[vc * 3];
            var norm = new float[vc * 3];
            var uv = new float[vc * 2];
            var bones = new byte[vc * 4];
            var weights = new float[vc * 4];
            var colors = allColor is not null ? new byte[vc * 4] : null;

            Array.Copy(allPos, sv * 3, pos, 0, vc * 3);
            Array.Copy(allNorm, sv * 3, norm, 0, vc * 3);
            Array.Copy(allUv, sv * 2, uv, 0, vc * 2);
            Array.Copy(allBones, sv * 4, bones, 0, vc * 4);
            Array.Copy(allWeights, sv * 4, weights, 0, vc * 4);
            if (colors is not null && allColor is not null)
                Array.Copy(allColor, sv * 4, colors, 0, vc * 4);

            var localIdx = new int[ic];
            for (int k = 0; k < ic; k++)
            {
                int idx = indices[si + k] - sv;
                localIdx[k] = (uint)idx < (uint)vc ? idx : 0;
            }

            parts.Add(new ModelMeshPart(r.Name, pos, norm, uv, localIdx, bones, weights, colors));
        }

        return BuildBounds("SimpleSkin", "SKN", parts);
    }

    private static float[] ComputeSmoothNormals(float[] pos, int[] indices)
    {
        int vc = pos.Length / 3;
        var acc = new Vector3[vc];
        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            int i0 = indices[i], i1 = indices[i + 1], i2 = indices[i + 2];
            if ((uint)i0 >= (uint)vc || (uint)i1 >= (uint)vc || (uint)i2 >= (uint)vc) continue;
            var v0 = new Vector3(pos[i0 * 3], pos[i0 * 3 + 1], pos[i0 * 3 + 2]);
            var v1 = new Vector3(pos[i1 * 3], pos[i1 * 3 + 1], pos[i1 * 3 + 2]);
            var v2 = new Vector3(pos[i2 * 3], pos[i2 * 3 + 1], pos[i2 * 3 + 2]);
            var fn = Vector3.Cross(v1 - v0, v2 - v0);
            acc[i0] += fn;
            acc[i1] += fn;
            acc[i2] += fn;
        }
        var norm = new float[pos.Length];
        for (int v = 0; v < vc; v++)
        {
            var n = acc[v].LengthSquared() > 1e-8f ? Vector3.Normalize(acc[v]) : Vector3.UnitY;
            norm[v * 3] = n.X;
            norm[v * 3 + 1] = n.Y;
            norm[v * 3 + 2] = n.Z;
        }
        return norm;
    }

    private static DecodedModel BuildBounds(string name, string kind, IReadOnlyList<ModelMeshPart> parts)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        bool any = false;

        foreach (var part in parts)
        {
            for (int i = 0; i < part.Positions.Length; i += 3)
            {
                any = true;
                var v = new Vector3(part.Positions[i], part.Positions[i + 1], part.Positions[i + 2]);
                min = Vector3.Min(min, v);
                max = Vector3.Max(max, v);
            }
        }

        if (!any) { min = Vector3.Zero; max = Vector3.One; }
        return new DecodedModel(name, kind, parts, min, max);
    }

    public static void ExportObj(DecodedModel model, string objPath, string? textureFileName = null)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(objPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var sb = new StringBuilder();
        sb.AppendLine($"# Exported by RuneterraVault ({model.Name})");
        if (!string.IsNullOrEmpty(textureFileName))
        {
            var mtlName = Path.GetFileNameWithoutExtension(objPath) + ".mtl";
            sb.AppendLine($"mtllib {mtlName}");
            File.WriteAllText(Path.Combine(dir!, mtlName),
                $"newmtl base_mat\nKa 1 1 1\nKd 1 1 1\nmap_Kd {textureFileName}\n");
        }

        int vOffset = 1;
        foreach (var part in model.Parts)
        {
            sb.AppendLine($"o {part.Name}");
            if (!string.IsNullOrEmpty(textureFileName)) sb.AppendLine("usemtl base_mat");

            for (int i = 0; i < part.VertexCount; i++)
            {
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "v {0} {1} {2}",
                    part.Positions[i * 3], part.Positions[i * 3 + 1], part.Positions[i * 3 + 2]));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "vt {0} {1}",
                    part.TexCoords[i * 2], 1f - part.TexCoords[i * 2 + 1]));
                if (part.Normals.Length == part.Positions.Length)
                {
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "vn {0} {1} {2}",
                        part.Normals[i * 3], part.Normals[i * 3 + 1], part.Normals[i * 3 + 2]));
                }
            }

            bool hasNormals = part.Normals.Length == part.Positions.Length;
            for (int i = 0; i + 2 < part.Indices.Length; i += 3)
            {
                int a = part.Indices[i] + vOffset;
                int b = part.Indices[i + 1] + vOffset;
                int c = part.Indices[i + 2] + vOffset;
                sb.AppendLine(hasNormals
                    ? $"f {a}/{a}/{a} {b}/{b}/{b} {c}/{c}/{c}"
                    : $"f {a}/{a} {b}/{b} {c}/{c}");
            }
            vOffset += part.VertexCount;
        }
        File.WriteAllText(objPath, sb.ToString(), Encoding.UTF8);
    }

    /// <summary>Exports a self-contained glTF 2.0 binary (.glb) with per-submesh textures, skeleton skinning, and optional animations.</summary>
    public static void ExportGlb(
        DecodedModel model,
        string glbPath,
        byte[]? pngTextureBytes = null,
        IReadOnlyDictionary<string, byte[]>? submeshTextures = null,
        RigSkeleton? rig = null,
        IReadOnlyList<(string Name, IAnimationEvaluator Clip)>? animations = null,
        IReadOnlySet<string>? hiddenSubmeshes = null)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(glbPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        using var bin = new MemoryStream();
        var bufferViews = new List<object>();
        var accessors = new List<object>();
        var images = new List<object>();
        var textures = new List<object>();
        var materials = new List<object>();
        var primitives = new List<object>();

        // Deduplicate PNG buffers by reference/hash to keep GLB compact
        var pngToMatIdx = new Dictionary<string, int>(StringComparer.Ordinal);
        int AddMaterial(string name, byte[]? pngBytes)
        {
            if (pngBytes is { Length: > 0 })
            {
                var key = $"{pngBytes.Length}:{BinaryPrimitives.ReadInt32LittleEndian(pngBytes)}:{pngBytes[^1]}";
                if (pngToMatIdx.TryGetValue(key, out int existingMat)) return existingMat;

                int imgOffset = (int)bin.Position;
                bin.Write(pngBytes, 0, pngBytes.Length);
                PadTo4(bin);
                int bvImg = bufferViews.Count;
                bufferViews.Add(new { buffer = 0, byteOffset = imgOffset, byteLength = pngBytes.Length });

                int imgIdx = images.Count;
                images.Add(new { bufferView = bvImg, mimeType = "image/png" });
                int texIdx = textures.Count;
                textures.Add(new { source = imgIdx });
                int matIdx = materials.Count;
                materials.Add(new
                {
                    name,
                    pbrMetallicRoughness = new
                    {
                        baseColorTexture = new { index = texIdx },
                        metallicFactor = 0.05,
                        roughnessFactor = 0.85
                    },
                    alphaMode = "MASK",
                    alphaCutoff = 0.5,
                    doubleSided = true
                });
                pngToMatIdx[key] = matIdx;
                return matIdx;
            }
            else
            {
                int matIdx = materials.Count;
                materials.Add(new
                {
                    name,
                    pbrMetallicRoughness = new
                    {
                        baseColorFactor = new[] { 0.82, 0.85, 0.90, 1.0 },
                        metallicFactor = 0.1,
                        roughnessFactor = 0.8
                    },
                    doubleSided = true
                });
                return matIdx;
            }
        }

        bool hasRig = rig is not null && rig.Joints.Count > 0;
        var visibleParts = model.Parts
            .Where(p => p.VertexCount > 0 && p.Indices.Length > 0 && (hiddenSubmeshes is null || !hiddenSubmeshes.Contains(p.Name)))
            .ToList();
        if (visibleParts.Count == 0)
            visibleParts = model.Parts.Where(p => p.VertexCount > 0 && p.Indices.Length > 0).ToList();

        foreach (var part in visibleParts)
        {
            byte[]? partPng = null;
            if (submeshTextures is not null && !submeshTextures.TryGetValue(part.Name, out partPng))
                partPng = pngTextureBytes;
            partPng ??= pngTextureBytes;

            int matIdx = AddMaterial(part.Name, partPng);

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
            int bvPos = bufferViews.Count;
            bufferViews.Add(new { buffer = 0, byteOffset = posOff, byteLength = (int)bin.Position - posOff, target = 34962 });
            int accPos = accessors.Count;
            accessors.Add(new { bufferView = bvPos, componentType = 5126, count = part.VertexCount, type = "VEC3", min = pMin, max = pMax });

            int uvOff = (int)bin.Position;
            for (int i = 0; i < part.VertexCount; i++)
            {
                WriteF32(bin, part.TexCoords[i * 2]);
                WriteF32(bin, part.TexCoords[i * 2 + 1]);
            }
            int bvUv = bufferViews.Count;
            bufferViews.Add(new { buffer = 0, byteOffset = uvOff, byteLength = (int)bin.Position - uvOff, target = 34962 });
            int accUv = accessors.Count;
            accessors.Add(new { bufferView = bvUv, componentType = 5126, count = part.VertexCount, type = "VEC2" });

            int? accNorm = null;
            if (part.Normals.Length == part.Positions.Length)
            {
                int nOff = (int)bin.Position;
                for (int i = 0; i < part.Normals.Length; i++) WriteF32(bin, part.Normals[i]);
                int bvNorm = bufferViews.Count;
                bufferViews.Add(new { buffer = 0, byteOffset = nOff, byteLength = (int)bin.Position - nOff, target = 34962 });
                accNorm = accessors.Count;
                accessors.Add(new { bufferView = bvNorm, componentType = 5126, count = part.VertexCount, type = "VEC3" });
            }

            int? accJoints = null, accWeights = null;
            if (hasRig && rig is not null && part.BoneIndices is { Length: > 0 } && part.Weights is { Length: > 0 })
            {
                int jOff = (int)bin.Position;
                for (int v = 0; v < part.VertexCount; v++)
                {
                    int b = v * 4;
                    for (int k = 0; k < 4; k++)
                    {
                        int infIdx = b + k < part.BoneIndices.Length ? part.BoneIndices[b + k] : 0;
                        float w = b + k < part.Weights.Length ? part.Weights[b + k] : 0f;
                        ushort jId = 0;
                        if (w > 0f)
                        {
                            int resolved = infIdx < rig.Influences.Length ? rig.Influences[infIdx] : infIdx;
                            if ((uint)resolved < (uint)rig.Joints.Count)
                                jId = (ushort)resolved;
                        }
                        WriteU16(bin, jId);
                    }
                }
                PadTo4(bin);
                int bvJoints = bufferViews.Count;
                bufferViews.Add(new { buffer = 0, byteOffset = jOff, byteLength = part.VertexCount * 8, target = 34962 });
                accJoints = accessors.Count;
                accessors.Add(new { bufferView = bvJoints, componentType = 5123, count = part.VertexCount, type = "VEC4" }); // UNSIGNED_SHORT

                int wOff = (int)bin.Position;
                for (int v = 0; v < part.VertexCount; v++)
                {
                    int b = v * 4;
                    float w0 = b < part.Weights.Length ? part.Weights[b] : 1f;
                    float w1 = b + 1 < part.Weights.Length ? part.Weights[b + 1] : 0f;
                    float w2 = b + 2 < part.Weights.Length ? part.Weights[b + 2] : 0f;
                    float w3 = b + 3 < part.Weights.Length ? part.Weights[b + 3] : 0f;
                    float sum = w0 + w1 + w2 + w3;
                    if (sum > 1e-6f) { w0 /= sum; w1 /= sum; w2 /= sum; w3 /= sum; }
                    else { w0 = 1f; w1 = w2 = w3 = 0f; }
                    WriteF32(bin, w0); WriteF32(bin, w1); WriteF32(bin, w2); WriteF32(bin, w3);
                }
                int bvWeights = bufferViews.Count;
                bufferViews.Add(new { buffer = 0, byteOffset = wOff, byteLength = part.VertexCount * 16, target = 34962 });
                accWeights = accessors.Count;
                accessors.Add(new { bufferView = bvWeights, componentType = 5126, count = part.VertexCount, type = "VEC4" });
            }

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
            if (accJoints.HasValue) attrs["JOINTS_0"] = accJoints.Value;
            if (accWeights.HasValue) attrs["WEIGHTS_0"] = accWeights.Value;

            primitives.Add(new
            {
                attributes = attrs,
                indices = accIdx,
                material = matIdx
            });
        }

        // Scene nodes: Node 0 = Mesh root
        var nodes = new List<Dictionary<string, object>>();
        var meshNode = new Dictionary<string, object> { ["mesh"] = 0, ["name"] = model.Name };
        if (hasRig) meshNode["skin"] = 0;
        nodes.Add(meshNode);

        var sceneNodes = new List<int> { 0 };
        var gltfSkins = new List<object>();
        var gltfAnimations = new List<object>();

        if (hasRig && rig is not null)
        {
            int jointCount = rig.Joints.Count;
            int jointBaseNode = nodes.Count; // joint i => node (jointBaseNode + i)
            var childrenMap = new Dictionary<int, List<int>>();

            for (int i = 0; i < jointCount; i++)
            {
                var j = rig.Joints[i];
                Matrix4x4.Decompose(j.LocalTransform, out var s, out var r, out var t);
                if (float.IsNaN(s.X) || s.LengthSquared() < 1e-8f) s = Vector3.One;
                if (float.IsNaN(r.X) || r.LengthSquared() < 1e-8f) r = Quaternion.Identity;
                else r = Quaternion.Normalize(r);
                if (float.IsNaN(t.X)) t = Vector3.Zero;

                var jNode = new Dictionary<string, object>
                {
                    ["name"] = j.Name,
                    ["translation"] = new[] { t.X, t.Y, t.Z },
                    ["rotation"] = new[] { r.X, r.Y, r.Z, r.W },
                    ["scale"] = new[] { s.X, s.Y, s.Z }
                };
                nodes.Add(jNode);

                if (j.ParentId >= 0 && j.ParentId < jointCount && j.ParentId != i)
                {
                    if (!childrenMap.TryGetValue(j.ParentId, out var kids))
                    {
                        kids = new List<int>();
                        childrenMap[j.ParentId] = kids;
                    }
                    kids.Add(jointBaseNode + i);
                }
                else
                {
                    sceneNodes.Add(jointBaseNode + i);
                }
            }

            foreach (var (pIdx, kids) in childrenMap)
                nodes[jointBaseNode + pIdx]["children"] = kids;

            // Write inverseBindMatrices accessor
            int ibmOff = (int)bin.Position;
            for (int i = 0; i < jointCount; i++)
                WriteMatrix4x4(bin, rig.Joints[i].InverseBindTransform);
            int bvIbm = bufferViews.Count;
            bufferViews.Add(new { buffer = 0, byteOffset = ibmOff, byteLength = jointCount * 64 });
            int accIbm = accessors.Count;
            accessors.Add(new { bufferView = bvIbm, componentType = 5126, count = jointCount, type = "MAT4" });

            var jointNodeIndices = Enumerable.Range(jointBaseNode, jointCount).ToArray();
            gltfSkins.Add(new { inverseBindMatrices = accIbm, joints = jointNodeIndices });

            if (animations is { Count: > 0 })
            {
                foreach (var (animName, clip) in animations)
                {
                    if (clip.Duration <= 0f) continue;
                    int sampleCount = Math.Clamp((int)MathF.Ceiling(clip.Duration * Math.Clamp(clip.Fps, 15f, 30f)) + 1, 2, 180);
                    var times = new float[sampleCount];
                    float dt = clip.Duration / (sampleCount - 1);

                    int tOff = (int)bin.Position;
                    for (int sIdx = 0; sIdx < sampleCount; sIdx++)
                    {
                        times[sIdx] = sIdx * dt;
                        WriteF32(bin, times[sIdx]);
                    }
                    int bvTime = bufferViews.Count;
                    bufferViews.Add(new { buffer = 0, byteOffset = tOff, byteLength = sampleCount * 4 });
                    int accTime = accessors.Count;
                    accessors.Add(new { bufferView = bvTime, componentType = 5126, count = sampleCount, type = "SCALAR", min = new[] { 0f }, max = new[] { times[^1] } });

                    var rotBufs = new Dictionary<int, Quaternion[]>();
                    var trBufs = new Dictionary<int, Vector3[]>();
                    var pose = new Dictionary<uint, JointPoseTransform>(jointCount);

                    for (int sIdx = 0; sIdx < sampleCount; sIdx++)
                    {
                        pose.Clear();
                        clip.Evaluate(times[sIdx], pose);
                        for (int jIdx = 0; jIdx < jointCount; jIdx++)
                        {
                            if (!pose.TryGetValue(rig.Joints[jIdx].NameHash, out var jp)) continue;
                            if (!rotBufs.TryGetValue(jIdx, out var rArr)) { rArr = new Quaternion[sampleCount]; rotBufs[jIdx] = rArr; }
                            if (!trBufs.TryGetValue(jIdx, out var tArr)) { tArr = new Vector3[sampleCount]; trBufs[jIdx] = tArr; }
                            rArr[sIdx] = Quaternion.Normalize(jp.Rotation);
                            tArr[sIdx] = jp.Translation;
                        }
                    }

                    var animSamplers = new List<object>();
                    var animChannels = new List<object>();

                    foreach (var (jIdx, rArr) in rotBufs)
                    {
                        int rOff = (int)bin.Position;
                        for (int sIdx = 0; sIdx < sampleCount; sIdx++)
                        {
                            WriteF32(bin, rArr[sIdx].X); WriteF32(bin, rArr[sIdx].Y); WriteF32(bin, rArr[sIdx].Z); WriteF32(bin, rArr[sIdx].W);
                        }
                        int bvR = bufferViews.Count;
                        bufferViews.Add(new { buffer = 0, byteOffset = rOff, byteLength = sampleCount * 16 });
                        int accR = accessors.Count;
                        accessors.Add(new { bufferView = bvR, componentType = 5126, count = sampleCount, type = "VEC4" });

                        int smpIdx = animSamplers.Count;
                        animSamplers.Add(new { input = accTime, output = accR, interpolation = "LINEAR" });
                        animChannels.Add(new { sampler = smpIdx, target = new { node = jointBaseNode + jIdx, path = "rotation" } });
                    }

                    foreach (var (jIdx, tArr) in trBufs)
                    {
                        int pOff = (int)bin.Position;
                        for (int sIdx = 0; sIdx < sampleCount; sIdx++)
                        {
                            WriteF32(bin, tArr[sIdx].X); WriteF32(bin, tArr[sIdx].Y); WriteF32(bin, tArr[sIdx].Z);
                        }
                        int bvT = bufferViews.Count;
                        bufferViews.Add(new { buffer = 0, byteOffset = pOff, byteLength = sampleCount * 12 });
                        int accT = accessors.Count;
                        accessors.Add(new { bufferView = bvT, componentType = 5126, count = sampleCount, type = "VEC3" });

                        int smpIdx = animSamplers.Count;
                        animSamplers.Add(new { input = accTime, output = accT, interpolation = "LINEAR" });
                        animChannels.Add(new { sampler = smpIdx, target = new { node = jointBaseNode + jIdx, path = "translation" } });
                    }

                    if (animChannels.Count > 0)
                        gltfAnimations.Add(new { name = animName, samplers = animSamplers, channels = animChannels });
                }
            }
        }

        var root = new Dictionary<string, object>
        {
            ["asset"] = new { version = "2.0", generator = "RuneterraVault" },
            ["scene"] = 0,
            ["scenes"] = new[] { new { nodes = sceneNodes } },
            ["nodes"] = nodes,
            ["meshes"] = new[] { new { name = model.Name, primitives } },
            ["materials"] = materials,
            ["buffers"] = new[] { new { byteLength = (int)bin.Length } },
            ["bufferViews"] = bufferViews,
            ["accessors"] = accessors
        };

        if (images.Count > 0) root["images"] = images;
        if (textures.Count > 0) root["textures"] = textures;
        if (gltfSkins.Count > 0) root["skins"] = gltfSkins;
        if (gltfAnimations.Count > 0) root["animations"] = gltfAnimations;

        var jsonBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(root));
        int jsonPad = (4 - (jsonBytes.Length % 4)) % 4;
        var binBytes = bin.ToArray();
        int totalLen = 12 + 8 + jsonBytes.Length + jsonPad + 8 + binBytes.Length;

        using var outFs = File.Create(glbPath);
        using var bw = new BinaryWriter(outFs);
        bw.Write(0x46546C67u);
        bw.Write(2u);
        bw.Write((uint)totalLen);

        bw.Write((uint)(jsonBytes.Length + jsonPad));
        bw.Write(0x4E4F534Au);
        bw.Write(jsonBytes);
        for (int i = 0; i < jsonPad; i++) bw.Write((byte)0x20);

        bw.Write((uint)binBytes.Length);
        bw.Write(0x004E4942u);
        bw.Write(binBytes);
    }

    private static string ReadPaddedAscii(BinaryReader br, int len)
    {
        var raw = br.ReadBytes(len);
        int z = Array.IndexOf(raw, (byte)0);
        return Encoding.ASCII.GetString(raw, 0, z >= 0 ? z : raw.Length);
    }

    private static void WriteF32(Stream s, float v)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteSingleLittleEndian(buf, v);
        s.Write(buf);
    }

    private static void WriteU16(Stream s, ushort v)
    {
        Span<byte> buf = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(buf, v);
        s.Write(buf);
    }

    private static void WriteU32(Stream s, uint v)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(buf, v);
        s.Write(buf);
    }

    private static void WriteMatrix4x4(Stream s, Matrix4x4 m)
    {
        // System.Numerics row-major rows (right, up, forward, translation) have identical linear memory layout to glTF column-major MAT4
        WriteF32(s, m.M11); WriteF32(s, m.M12); WriteF32(s, m.M13); WriteF32(s, m.M14);
        WriteF32(s, m.M21); WriteF32(s, m.M22); WriteF32(s, m.M23); WriteF32(s, m.M24);
        WriteF32(s, m.M31); WriteF32(s, m.M32); WriteF32(s, m.M33); WriteF32(s, m.M34);
        WriteF32(s, m.M41); WriteF32(s, m.M42); WriteF32(s, m.M43); WriteF32(s, m.M44);
    }

    private static void PadTo4(Stream s)
    {
        while ((s.Position & 3) != 0) s.WriteByte(0);
    }
}
