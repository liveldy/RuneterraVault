using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace RuneterraVault.Core.LoL;

public sealed record RigJoint(
    short Id,
    short ParentId,
    string Name,
    uint NameHash,
    float Radius,
    Matrix4x4 LocalTransform,
    Matrix4x4 InverseBindTransform,
    Matrix4x4 GlobalBindTransform);

public sealed class RigSkeleton
{
    public const uint ModernFormatToken = 0x22FD4FC3u;

    public ushort Flags { get; }
    public string Name { get; }
    public string AssetName { get; }
    public IReadOnlyList<RigJoint> Joints { get; }
    public short[] Influences { get; }
    public IReadOnlyDictionary<uint, int> HashToJointIndex { get; }

    private RigSkeleton(ushort flags, string name, string assetName, IReadOnlyList<RigJoint> joints, short[] influences)
    {
        Flags = flags;
        Name = name;
        AssetName = assetName;
        Joints = joints;
        Influences = influences;
        var map = new Dictionary<uint, int>(joints.Count);
        for (int i = 0; i < joints.Count; i++)
            map.TryAdd(joints[i].NameHash, i);
        HashToJointIndex = map;
    }

    public static RigSkeleton Parse(byte[] bytes, string? fallbackName = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length < 12)
            throw new InvalidDataException("SKL 文件长度无效");

        uint magic4 = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4, 4));
        using var ms = new MemoryStream(bytes, writable: false);
        using var br = new BinaryReader(ms, Encoding.UTF8, leaveOpen: true);

        return magic4 == ModernFormatToken
            ? ReadModern(br, fallbackName)
            : ReadLegacy(br, fallbackName);
    }

    private static RigSkeleton ReadModern(BinaryReader br, string? fallbackName)
    {
        _ = br.ReadUInt32(); // fileSize
        uint formatToken = br.ReadUInt32();
        if (formatToken != ModernFormatToken)
            throw new InvalidDataException("无效的现代 SKL 格式标识");
        uint version = br.ReadUInt32();
        if (version != 0)
            throw new InvalidDataException($"不支持的 SKL 版本: {version}");

        ushort flags = br.ReadUInt16();
        ushort jointCount = br.ReadUInt16();
        uint influencesCount = br.ReadUInt32();
        int jointsOffset = br.ReadInt32();
        _ = br.ReadInt32(); // jointIndicesOffset
        int influencesOffset = br.ReadInt32();
        int nameOffset = br.ReadInt32();
        int assetNameOffset = br.ReadInt32();
        _ = br.ReadInt32(); // boneNamesOffset

        var localTransforms = new Matrix4x4[jointCount];
        var inverseBindTransforms = new Matrix4x4[jointCount];
        var ids = new short[jointCount];
        var parentIds = new short[jointCount];
        var radii = new float[jointCount];
        var names = new string[jointCount];
        var nameHashes = new uint[jointCount];

        if (jointsOffset > 0 && jointCount > 0)
        {
            br.BaseStream.Seek(jointsOffset, SeekOrigin.Begin);
            for (int i = 0; i < jointCount; i++)
            {
                _ = br.ReadUInt16(); // jointFlags
                ids[i] = br.ReadInt16();
                parentIds[i] = br.ReadInt16();
                _ = br.ReadInt16(); // padding
                uint hash = br.ReadUInt32();
                radii[i] = br.ReadSingle();

                var localT = ReadVec3(br);
                var localS = ReadVec3(br);
                var localR = Quaternion.Normalize(ReadQuat(br));

                var invT = ReadVec3(br);
                var invS = ReadVec3(br);
                var invR = Quaternion.Normalize(ReadQuat(br));

                int nameRelOffset = br.ReadInt32();
                long returnPos = br.BaseStream.Position;
                string jointName;
                if (returnPos - 4 + nameRelOffset >= 0 && returnPos - 4 + nameRelOffset < br.BaseStream.Length)
                {
                    br.BaseStream.Seek(returnPos - 4 + nameRelOffset, SeekOrigin.Begin);
                    jointName = ReadNullString(br);
                }
                else
                {
                    jointName = $"joint_{i}";
                }
                br.BaseStream.Seek(returnPos, SeekOrigin.Begin);

                names[i] = string.IsNullOrWhiteSpace(jointName) ? $"joint_{i}" : jointName;
                nameHashes[i] = hash != 0 ? hash : ElfHashLower(names[i]);
                localTransforms[i] = Matrix4x4.CreateScale(localS) * Matrix4x4.CreateFromQuaternion(localR) * Matrix4x4.CreateTranslation(localT);
                inverseBindTransforms[i] = Matrix4x4.CreateScale(invS) * Matrix4x4.CreateFromQuaternion(invR) * Matrix4x4.CreateTranslation(invT);
            }
        }

        var influences = new short[influencesCount];
        if (influencesOffset > 0 && influencesCount > 0)
        {
            br.BaseStream.Seek(influencesOffset, SeekOrigin.Begin);
            for (int i = 0; i < influencesCount; i++)
                influences[i] = br.ReadInt16();
        }

        string rigName = nameOffset > 0 ? ReadStringAt(br, nameOffset) : "";
        string assetName = assetNameOffset > 0 ? ReadStringAt(br, assetNameOffset) : "";
        if (string.IsNullOrWhiteSpace(rigName)) rigName = fallbackName ?? "Skeleton";

        var globals = ComputeGlobalBindTransforms(jointCount, parentIds, localTransforms);
        var joints = new RigJoint[jointCount];
        for (int i = 0; i < jointCount; i++)
        {
            joints[i] = new RigJoint(ids[i], parentIds[i], names[i], nameHashes[i], radii[i], localTransforms[i], inverseBindTransforms[i], globals[i]);
        }

        return new RigSkeleton(flags, rigName, assetName, joints, influences);
    }

    private static RigSkeleton ReadLegacy(BinaryReader br, string? fallbackName)
    {
        var magic = Encoding.ASCII.GetString(br.ReadBytes(8));
        if (magic != "r3d2sklt")
            throw new InvalidDataException($"无效的旧版 SKL 签名: {magic}");
        uint version = br.ReadUInt32();
        if (version is not (1 or 2))
            throw new InvalidDataException($"不支持的旧版 SKL 版本: {version}");
        _ = br.ReadUInt32(); // skeletonId
        uint jointCount = br.ReadUInt32();

        var names = new string[jointCount];
        var parentIds = new short[jointCount];
        var radii = new float[jointCount];
        var globals = new Matrix4x4[jointCount];

        for (int i = 0; i < jointCount; i++)
        {
            names[i] = ReadPaddedString(br, 32);
            if (string.IsNullOrWhiteSpace(names[i])) names[i] = $"joint_{i}";
            parentIds[i] = (short)br.ReadInt32();
            radii[i] = br.ReadSingle();

            float[,] m = new float[4, 4];
            m[3, 3] = 1f;
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 4; c++)
                    m[c, r] = br.ReadSingle();

            globals[i] = new Matrix4x4(
                m[0, 0], m[0, 1], m[0, 2], m[0, 3],
                m[1, 0], m[1, 1], m[1, 2], m[1, 3],
                m[2, 0], m[2, 1], m[2, 2], m[2, 3],
                m[3, 0], m[3, 1], m[3, 2], m[3, 3]);
        }

        var joints = new RigJoint[jointCount];
        for (int i = 0; i < jointCount; i++)
        {
            short parent = parentIds[i];
            Matrix4x4 local = parent < 0 || parent >= jointCount
                ? globals[i]
                : (Matrix4x4.Invert(globals[parent], out var parentInv) ? globals[i] * parentInv : Matrix4x4.Identity);
            Matrix4x4.Invert(globals[i], out var invBind);
            joints[i] = new RigJoint((short)i, parent, names[i], ElfHashLower(names[i]), radii[i], local, invBind, globals[i]);
        }

        short[] influences;
        if (version == 2 && br.BaseStream.Position + 4 <= br.BaseStream.Length)
        {
            uint infCount = br.ReadUInt32();
            influences = new short[infCount];
            for (int i = 0; i < infCount; i++)
                influences[i] = (short)br.ReadUInt32();
        }
        else
        {
            influences = new short[jointCount];
            for (short i = 0; i < jointCount; i++) influences[i] = i;
        }

        return new RigSkeleton(0, fallbackName ?? "LegacySkeleton", "", joints, influences);
    }

    private static Matrix4x4[] ComputeGlobalBindTransforms(int count, short[] parents, Matrix4x4[] locals)
    {
        var result = new Matrix4x4[count];
        var computed = new bool[count];
        var visiting = new bool[count];

        Matrix4x4 Resolve(int idx)
        {
            if (computed[idx]) return result[idx];
            if (visiting[idx]) return locals[idx];
            visiting[idx] = true;

            int p = parents[idx];
            result[idx] = p >= 0 && p < count && p != idx
                ? locals[idx] * Resolve(p)
                : locals[idx];
            computed[idx] = true;
            visiting[idx] = false;
            return result[idx];
        }

        for (int i = 0; i < count; i++) Resolve(i);
        return result;
    }

    public static uint ElfHashLower(string text)
    {
        uint hash = 0;
        foreach (char c in text.ToLowerInvariant())
        {
            hash = (hash << 4) + (byte)c;
            uint high = hash & 0xF0000000u;
            if (high != 0)
                hash ^= high >> 24;
            hash &= ~high;
        }
        return hash;
    }

    private static Vector3 ReadVec3(BinaryReader br) => new(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
    private static Quaternion ReadQuat(BinaryReader br) => new(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle());

    private static string ReadNullString(BinaryReader br)
    {
        var list = new List<byte>(32);
        while (br.BaseStream.Position < br.BaseStream.Length)
        {
            byte b = br.ReadByte();
            if (b == 0) break;
            list.Add(b);
        }
        return Encoding.UTF8.GetString(list.ToArray());
    }

    private static string ReadStringAt(BinaryReader br, int offset)
    {
        if (offset <= 0 || offset >= br.BaseStream.Length) return "";
        long prev = br.BaseStream.Position;
        br.BaseStream.Seek(offset, SeekOrigin.Begin);
        var s = ReadNullString(br);
        br.BaseStream.Seek(prev, SeekOrigin.Begin);
        return s;
    }

    private static string ReadPaddedString(BinaryReader br, int length)
    {
        var raw = br.ReadBytes(length);
        int zero = Array.IndexOf(raw, (byte)0);
        return Encoding.ASCII.GetString(raw, 0, zero >= 0 ? zero : raw.Length);
    }
}

public readonly record struct JointPoseTransform(Quaternion Rotation, Vector3 Translation, Vector3 Scale);

public interface IAnimationEvaluator
{
    string Name { get; }
    string EntryPath { get; }
    float Duration { get; }
    float Fps { get; }
    int TrackCount { get; }
    void Evaluate(float time, IDictionary<uint, JointPoseTransform> pose);
}

public static class AnimationLoader
{
    public static IAnimationEvaluator Parse(byte[] bytes, string name, string entryPath)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length < 12)
            throw new InvalidDataException("ANM 文件长度无效");

        string magic = Encoding.ASCII.GetString(bytes, 0, 8);
        return magic switch
        {
            "r3d2anmd" => new UncompressedAnimationClip(bytes, name, entryPath),
            "r3d2canm" => new CompressedAnimationClip(bytes, name, entryPath),
            _ => throw new NotSupportedException($"不支持的动画文件签名: {magic}")
        };
    }

    public static Matrix4x4[] ComputeWorldPoseMatrices(RigSkeleton rig, IAnimationEvaluator? anim, float time)
    {
        int n = rig.Joints.Count;
        var world = new Matrix4x4[n];
        if (n == 0) return world;

        if (anim is null || anim.Duration <= 0)
        {
            for (int i = 0; i < n; i++)
                world[i] = rig.Joints[i].GlobalBindTransform;
            return world;
        }

        var pose = new Dictionary<uint, JointPoseTransform>(n);
        anim.Evaluate(Math.Clamp(time, 0f, anim.Duration), pose);

        var locals = new Matrix4x4[n];
        for (int i = 0; i < n; i++)
        {
            var j = rig.Joints[i];
            if (pose.TryGetValue(j.NameHash, out var tr))
            {
                locals[i] = Matrix4x4.CreateScale(tr.Scale)
                          * Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(tr.Rotation))
                          * Matrix4x4.CreateTranslation(tr.Translation);
            }
            else
            {
                locals[i] = j.LocalTransform;
            }
        }

        var computed = new bool[n];
        var visiting = new bool[n];

        Matrix4x4 Resolve(int idx)
        {
            if (computed[idx]) return world[idx];
            if (visiting[idx]) return locals[idx];
            visiting[idx] = true;

            int p = rig.Joints[idx].ParentId;
            world[idx] = p >= 0 && p < n && p != idx
                ? locals[idx] * Resolve(p)
                : locals[idx];
            computed[idx] = true;
            visiting[idx] = false;
            return world[idx];
        }

        for (int i = 0; i < n; i++) Resolve(i);
        return world;
    }

    internal static Quaternion DecompressQuaternion(ushort w0, ushort w1, ushort w2)
    {
        const double sqrt2 = 1.41421356237;
        const double invSqrt2 = 0.70710678118;
        ulong bits = (ulong)w0 | ((ulong)w1 << 16) | ((ulong)w2 << 32);
        ushort maxIndex = (ushort)((bits >> 45) & 0x0003u);
        ushort va = (ushort)((bits >> 30) & 0x7FFFu);
        ushort vb = (ushort)((bits >> 15) & 0x7FFFu);
        ushort vc = (ushort)(bits & 0x7FFFu);

        float a = (float)(va / 32767.0 * sqrt2 - invSqrt2);
        float b = (float)(vb / 32767.0 * sqrt2 - invSqrt2);
        float c = (float)(vc / 32767.0 * sqrt2 - invSqrt2);
        float d = (float)Math.Sqrt(Math.Max(0.0, 1.0 - (a * a + b * b + c * c)));

        return maxIndex switch
        {
            0 => new Quaternion(d, a, b, c),
            1 => new Quaternion(a, d, b, c),
            2 => new Quaternion(a, b, d, c),
            _ => new Quaternion(a, b, c, d),
        };
    }

    internal static Vector3 DecompressVector3(ReadOnlySpan<ushort> v, Vector3 min, Vector3 max)
    {
        const float oneOverUshortMax = 1f / 65535f;
        var span = max - min;
        return new Vector3(
            min.X + span.X * (v[0] * oneOverUshortMax),
            min.Y + span.Y * (v[1] * oneOverUshortMax),
            min.Z + span.Z * (v[2] * oneOverUshortMax));
    }
}

public sealed class UncompressedAnimationClip : IAnimationEvaluator
{
    private readonly record struct FrameIds(ushort TranslationId, ushort ScaleId, ushort RotationId);

    public string Name { get; }
    public string EntryPath { get; }
    public float Duration { get; private set; }
    public float Fps { get; private set; }
    public int TrackCount => _jointFrames.Count;

    private int _frameCount;
    private Vector3[] _vectorPalette = Array.Empty<Vector3>();
    private Quaternion[] _quatPalette = Array.Empty<Quaternion>();
    private readonly Dictionary<uint, FrameIds[]> _jointFrames = new();

    public UncompressedAnimationClip(byte[] bytes, string name, string entryPath)
    {
        Name = name;
        EntryPath = entryPath;

        using var ms = new MemoryStream(bytes, writable: false);
        using var br = new BinaryReader(ms, Encoding.UTF8, leaveOpen: true);

        _ = Encoding.ASCII.GetString(br.ReadBytes(8));
        uint version = br.ReadUInt32();

        switch (version)
        {
            case 5: ReadV5(br); break;
            case 4: ReadV4(br); break;
            case 3: ReadLegacy(br); break;
            default: throw new NotSupportedException($"不支持的 ANM 版本: {version}");
        }
    }

    private void ReadV4(BinaryReader br)
    {
        _ = br.ReadUInt32(); // resourceSize
        _ = br.ReadUInt32(); // formatToken
        _ = br.ReadUInt32(); // version
        _ = br.ReadUInt32(); // flags

        int trackCount = br.ReadInt32();
        _frameCount = Math.Max(1, br.ReadInt32());
        float frameDuration = br.ReadSingle();
        if (frameDuration <= 0) frameDuration = 1f / 30f;

        Fps = 1f / frameDuration;
        Duration = _frameCount * frameDuration;

        _ = br.ReadInt32(); // jointNameHashesOffset
        _ = br.ReadInt32(); // assetNameOffset
        _ = br.ReadInt32(); // timeOffset
        int vectorPaletteOffset = br.ReadInt32();
        int quatPaletteOffset = br.ReadInt32();
        int framesOffset = br.ReadInt32();

        int vecCount = Math.Max(0, (quatPaletteOffset - vectorPaletteOffset) / 12);
        _vectorPalette = new Vector3[vecCount];
        br.BaseStream.Seek(vectorPaletteOffset + 12, SeekOrigin.Begin);
        for (int i = 0; i < vecCount; i++)
            _vectorPalette[i] = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());

        int rotCount = Math.Max(0, (framesOffset - quatPaletteOffset) / 16);
        _quatPalette = new Quaternion[rotCount];
        br.BaseStream.Seek(quatPaletteOffset + 12, SeekOrigin.Begin);
        for (int i = 0; i < rotCount; i++)
            _quatPalette[i] = Quaternion.Normalize(new Quaternion(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle()));

        br.BaseStream.Seek(framesOffset + 12, SeekOrigin.Begin);
        for (int frameId = 0; frameId < _frameCount; frameId++)
        {
            for (int trackId = 0; trackId < trackCount && br.BaseStream.Position + 12 <= br.BaseStream.Length; trackId++)
            {
                uint jointHash = br.ReadUInt32();
                if (!_jointFrames.TryGetValue(jointHash, out var frames))
                {
                    frames = new FrameIds[_frameCount];
                    _jointFrames[jointHash] = frames;
                }
                frames[frameId] = new FrameIds(br.ReadUInt16(), br.ReadUInt16(), br.ReadUInt16());
                _ = br.ReadUInt16();
            }
        }
    }

    private void ReadV5(BinaryReader br)
    {
        _ = br.ReadUInt32(); // resourceSize
        _ = br.ReadUInt32(); // formatToken
        _ = br.ReadUInt32(); // version
        _ = br.ReadUInt32(); // flags

        int trackCount = br.ReadInt32();
        _frameCount = Math.Max(1, br.ReadInt32());
        float frameDuration = br.ReadSingle();
        if (frameDuration <= 0) frameDuration = 1f / 30f;

        Fps = 1f / frameDuration;
        Duration = _frameCount * frameDuration;

        int jointNameHashesOffset = br.ReadInt32();
        _ = br.ReadInt32(); // assetNameOffset
        _ = br.ReadInt32(); // timeOffset
        int vectorPaletteOffset = br.ReadInt32();
        int quatPaletteOffset = br.ReadInt32();
        int framesOffset = br.ReadInt32();

        int jointHashesCount = Math.Max(0, (framesOffset - jointNameHashesOffset) / sizeof(uint));
        var jointHashes = new uint[jointHashesCount];
        br.BaseStream.Seek(jointNameHashesOffset + 12, SeekOrigin.Begin);
        for (int i = 0; i < jointHashesCount; i++)
            jointHashes[i] = br.ReadUInt32();

        int vecCount = Math.Max(0, (quatPaletteOffset - vectorPaletteOffset) / 12);
        _vectorPalette = new Vector3[vecCount];
        br.BaseStream.Seek(vectorPaletteOffset + 12, SeekOrigin.Begin);
        for (int i = 0; i < vecCount; i++)
            _vectorPalette[i] = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());

        int quatCount = Math.Max(0, (jointNameHashesOffset - quatPaletteOffset) / 6);
        _quatPalette = new Quaternion[quatCount];
        br.BaseStream.Seek(quatPaletteOffset + 12, SeekOrigin.Begin);
        for (int i = 0; i < quatCount; i++)
        {
            ushort w0 = br.ReadUInt16(), w1 = br.ReadUInt16(), w2 = br.ReadUInt16();
            _quatPalette[i] = Quaternion.Normalize(AnimationLoader.DecompressQuaternion(w0, w1, w2));
        }

        br.BaseStream.Seek(framesOffset + 12, SeekOrigin.Begin);
        for (int frameId = 0; frameId < _frameCount; frameId++)
        {
            for (int trackId = 0; trackId < trackCount && br.BaseStream.Position + 6 <= br.BaseStream.Length; trackId++)
            {
                if (trackId >= jointHashes.Length) break;
                uint jointHash = jointHashes[trackId];
                if (!_jointFrames.TryGetValue(jointHash, out var frames))
                {
                    frames = new FrameIds[_frameCount];
                    _jointFrames[jointHash] = frames;
                }
                frames[frameId] = new FrameIds(br.ReadUInt16(), br.ReadUInt16(), br.ReadUInt16());
            }
        }
    }

    private void ReadLegacy(BinaryReader br)
    {
        _ = br.ReadUInt32(); // skeletonId
        int trackCount = br.ReadInt32();
        _frameCount = Math.Max(1, br.ReadInt32());
        int fps = Math.Max(1, br.ReadInt32());
        Fps = fps;
        Duration = _frameCount / (float)fps;

        _quatPalette = new Quaternion[_frameCount * trackCount];
        _vectorPalette = new Vector3[_frameCount * trackCount + 1];
        _vectorPalette[0] = Vector3.One;

        for (int i = 0; i < trackCount; i++)
        {
            var nameRaw = br.ReadBytes(32);
            int zero = Array.IndexOf(nameRaw, (byte)0);
            string trackName = Encoding.ASCII.GetString(nameRaw, 0, zero >= 0 ? zero : nameRaw.Length);
            _ = br.ReadUInt32(); // flags

            uint hash = RigSkeleton.ElfHashLower(trackName);
            var frames = new FrameIds[_frameCount];
            _jointFrames[hash] = frames;

            for (int f = 0; f < _frameCount; f++)
            {
                int idx = i * _frameCount + f;
                _quatPalette[idx] = Quaternion.Normalize(new Quaternion(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle()));
                _vectorPalette[idx + 1] = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                frames[f] = new FrameIds((ushort)(idx + 1), 0, (ushort)idx);
            }
        }
    }

    public void Evaluate(float time, IDictionary<uint, JointPoseTransform> pose)
    {
        if (_frameCount <= 0 || _vectorPalette.Length == 0 || _quatPalette.Length == 0) return;

        float frameDur = 1f / Math.Max(1f, Fps);
        int maxFrame = _frameCount - 1;
        int f0 = Math.Clamp((int)(time / frameDur), 0, maxFrame);
        int f1 = Math.Min(maxFrame, f0 + 1);
        float t0 = f0 * frameDur;
        float span = (f1 * frameDur) - t0;
        float alpha = span > 0f ? Math.Clamp((time - t0) / span, 0f, 1f) : 0f;

        foreach (var (jointHash, frames) in _jointFrames)
        {
            var a = frames[f0];
            var b = frames[f1];

            var rotA = SafeQuat(a.RotationId);
            var rotB = SafeQuat(b.RotationId);
            if (Quaternion.Dot(rotA, rotB) < 0f) rotB = -rotB;
            var rot = alpha > 0f ? Quaternion.Normalize(Quaternion.Lerp(rotA, rotB, alpha)) : rotA;

            var tr = alpha > 0f
                ? Vector3.Lerp(SafeVec(a.TranslationId, Vector3.Zero), SafeVec(b.TranslationId, Vector3.Zero), alpha)
                : SafeVec(a.TranslationId, Vector3.Zero);
            var sc = alpha > 0f
                ? Vector3.Lerp(SafeVec(a.ScaleId, Vector3.One), SafeVec(b.ScaleId, Vector3.One), alpha)
                : SafeVec(a.ScaleId, Vector3.One);

            pose[jointHash] = new JointPoseTransform(rot, tr, sc);
        }
    }

    private Quaternion SafeQuat(ushort idx) => idx < _quatPalette.Length ? _quatPalette[idx] : Quaternion.Identity;
    private Vector3 SafeVec(ushort idx, Vector3 fallback) => idx < _vectorPalette.Length ? _vectorPalette[idx] : fallback;
}

public sealed class CompressedAnimationClip : IAnimationEvaluator
{
    private readonly record struct CompressedFrame(ushort Time, ushort RawJointId, ushort V0, ushort V1, ushort V2)
    {
        public int JointId => RawJointId & 0x3FFF;
        public int TransformType => RawJointId >> 14; // 0: Rot, 1: Trans, 2: Scale
    }

    private struct JointHotFrame
    {
        public ushort[] RTime, TTime, STime;
        public Quaternion[] RVal;
        public Vector3[] TVal, SVal;

        public void EnsureInit()
        {
            RTime ??= new ushort[4];
            TTime ??= new ushort[4];
            STime ??= new ushort[4];
            RVal ??= new Quaternion[] { Quaternion.Identity, Quaternion.Identity, Quaternion.Identity, Quaternion.Identity };
            TVal ??= new Vector3[4];
            SVal ??= new[] { Vector3.One, Vector3.One, Vector3.One, Vector3.One };
        }
    }

    public string Name { get; }
    public string EntryPath { get; }
    public float Duration { get; private set; }
    public float Fps { get; private set; }
    public int TrackCount => _joints.Length;

    private readonly uint _flags;
    private readonly Vector3 _transMin, _transMax, _scaleMin, _scaleMax;
    private readonly int _jumpCacheCount;
    private readonly CompressedFrame[] _frames;
    private readonly byte[] _jumpCaches;
    private readonly uint[] _joints;
    private readonly JointHotFrame[] _hotFrames;
    private float _lastTime = -1f;
    private int _cursor;

    public CompressedAnimationClip(byte[] bytes, string name, string entryPath)
    {
        Name = name;
        EntryPath = entryPath;

        using var ms = new MemoryStream(bytes, writable: false);
        using var br = new BinaryReader(ms, Encoding.UTF8, leaveOpen: true);

        _ = Encoding.ASCII.GetString(br.ReadBytes(8));
        uint version = br.ReadUInt32();
        if (version is not (1 or 2 or 3))
            throw new NotSupportedException($"不支持的压缩动画版本: {version}");

        _ = br.ReadUInt32(); // resourceSize
        _ = br.ReadUInt32(); // formatToken
        _flags = br.ReadUInt32();

        int jointCount = br.ReadInt32();
        int frameCount = br.ReadInt32();
        _jumpCacheCount = Math.Max(1, br.ReadInt32());

        Duration = Math.Max(0.001f, br.ReadSingle());
        Fps = Math.Max(1f, br.ReadSingle());

        _ = br.ReadSingle(); _ = br.ReadSingle(); // rot error
        _ = br.ReadSingle(); _ = br.ReadSingle(); // trans error
        _ = br.ReadSingle(); _ = br.ReadSingle(); // scale error

        _transMin = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
        _transMax = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
        _scaleMin = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
        _scaleMax = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());

        int framesOffset = br.ReadInt32();
        int jumpCachesOffset = br.ReadInt32();
        int jointNameHashesOffset = br.ReadInt32();

        _joints = new uint[jointCount];
        br.BaseStream.Seek(jointNameHashesOffset + 12, SeekOrigin.Begin);
        for (int i = 0; i < jointCount; i++)
            _joints[i] = br.ReadUInt32();

        _hotFrames = new JointHotFrame[jointCount];
        for (int i = 0; i < jointCount; i++)
            _hotFrames[i].EnsureInit();

        _frames = new CompressedFrame[frameCount];
        br.BaseStream.Seek(framesOffset + 12, SeekOrigin.Begin);
        for (int i = 0; i < frameCount; i++)
            _frames[i] = new CompressedFrame(br.ReadUInt16(), br.ReadUInt16(), br.ReadUInt16(), br.ReadUInt16(), br.ReadUInt16());

        int jumpFrameSize = frameCount < 0x10001 ? 24 : 48;
        int jumpSize = jumpFrameSize * jointCount * _jumpCacheCount;
        br.BaseStream.Seek(jumpCachesOffset + 12, SeekOrigin.Begin);
        _jumpCaches = br.ReadBytes(jumpSize);
    }

    public void Evaluate(float time, IDictionary<uint, JointPoseTransform> pose)
    {
        if (_joints.Length == 0 || _frames.Length == 0) return;
        time = Math.Clamp(time, 0f, Duration);
        ushort cTime = (ushort)Math.Clamp((int)(time / Duration * ushort.MaxValue), 0, ushort.MaxValue);

        float delta = time - _lastTime;
        if (_lastTime < 0f || _lastTime > time || delta > Duration / _jumpCacheCount)
            InitializeJumpCache(time);

        Span<ushort> raw = stackalloc ushort[3];
        while (_cursor < _frames.Length)
        {
            var f = _frames[_cursor];
            int jid = f.JointId;
            if (jid >= _joints.Length) { _cursor++; continue; }

            ref var hf = ref _hotFrames[jid];
            int tt = f.TransformType;
            if (tt == 0)
            {
                if (cTime < hf.RTime[2]) break;
                PushRot(ref hf, f.Time, AnimationLoader.DecompressQuaternion(f.V0, f.V1, f.V2));
            }
            else if (tt == 1)
            {
                if (cTime < hf.TTime[2]) break;
                raw[0] = f.V0; raw[1] = f.V1; raw[2] = f.V2;
                PushVec(hf.TTime, hf.TVal, f.Time, AnimationLoader.DecompressVector3(raw, _transMin, _transMax));
            }
            else if (tt == 2)
            {
                if (cTime < hf.STime[2]) break;
                raw[0] = f.V0; raw[1] = f.V1; raw[2] = f.V2;
                PushVec(hf.STime, hf.SVal, f.Time, AnimationLoader.DecompressVector3(raw, _scaleMin, _scaleMax));
            }
            _cursor++;
        }
        _lastTime = time;

        bool useParam = (_flags & 4u) != 0;
        for (int i = 0; i < _joints.Length; i++)
        {
            ref var hf = ref _hotFrames[i];
            var rot = SampleQuat(hf.RTime, hf.RVal, cTime, useParam);
            var tr = SampleVec(hf.TTime, hf.TVal, cTime, useParam);
            var sc = SampleVec(hf.STime, hf.SVal, cTime, useParam);
            pose[_joints[i]] = new JointPoseTransform(rot, tr, sc);
        }
    }

    private void InitializeJumpCache(float evalTime)
    {
        int cacheId = Math.Min(_jumpCacheCount - 1, Math.Max(0, (int)(_jumpCacheCount * (evalTime / Duration))));
        bool use16 = _frames.Length < 0x10001;
        int entrySize = use16 ? 24 : 48;
        int cacheStride = entrySize * _joints.Length;
        int baseOff = cacheId * cacheStride;
        _cursor = 0;

        Span<ushort> buf = stackalloc ushort[3];
        for (int jid = 0; jid < _joints.Length; jid++)
        {
            int off = baseOff + jid * entrySize;
            ref var hf = ref _hotFrames[jid];

            for (int k = 0; k < 4; k++)
            {
                int rk = ReadJumpKey(off + (use16 ? k * 2 : k * 4), use16);
                if (rk >= 0 && rk < _frames.Length)
                {
                    _cursor = Math.Max(_cursor, rk);
                    var f = _frames[rk];
                    hf.RTime[k] = f.Time;
                    hf.RVal[k] = AnimationLoader.DecompressQuaternion(f.V0, f.V1, f.V2);
                }

                int tk = ReadJumpKey(off + (use16 ? 8 + k * 2 : 16 + k * 4), use16);
                if (tk >= 0 && tk < _frames.Length)
                {
                    _cursor = Math.Max(_cursor, tk);
                    var f = _frames[tk];
                    hf.TTime[k] = f.Time;
                    buf[0] = f.V0; buf[1] = f.V1; buf[2] = f.V2;
                    hf.TVal[k] = AnimationLoader.DecompressVector3(buf, _transMin, _transMax);
                }

                int sk = ReadJumpKey(off + (use16 ? 16 + k * 2 : 32 + k * 4), use16);
                if (sk >= 0 && sk < _frames.Length)
                {
                    _cursor = Math.Max(_cursor, sk);
                    var f = _frames[sk];
                    hf.STime[k] = f.Time;
                    buf[0] = f.V0; buf[1] = f.V1; buf[2] = f.V2;
                    hf.SVal[k] = AnimationLoader.DecompressVector3(buf, _scaleMin, _scaleMax);
                }
            }

            for (int k = 1; k < 4; k++)
                if (Quaternion.Dot(hf.RVal[k], hf.RVal[0]) < 0f)
                    hf.RVal[k] = -hf.RVal[k];
        }
        _cursor++;
    }

    private int ReadJumpKey(int byteOffset, bool use16)
    {
        if (byteOffset < 0 || byteOffset + (use16 ? 2 : 4) > _jumpCaches.Length) return -1;
        return use16
            ? BinaryPrimitives.ReadUInt16LittleEndian(_jumpCaches.AsSpan(byteOffset, 2))
            : BinaryPrimitives.ReadInt32LittleEndian(_jumpCaches.AsSpan(byteOffset, 4));
    }

    private static void PushRot(ref JointHotFrame hf, ushort time, Quaternion q)
    {
        hf.RTime[0] = hf.RTime[1]; hf.RTime[1] = hf.RTime[2]; hf.RTime[2] = hf.RTime[3]; hf.RTime[3] = time;
        hf.RVal[0] = hf.RVal[1]; hf.RVal[1] = hf.RVal[2]; hf.RVal[2] = hf.RVal[3]; hf.RVal[3] = q;
        for (int i = 1; i < 4; i++)
            if (Quaternion.Dot(hf.RVal[i], hf.RVal[0]) < 0f)
                hf.RVal[i] = -hf.RVal[i];
    }

    private static void PushVec(ushort[] tArr, Vector3[] vArr, ushort time, Vector3 v)
    {
        tArr[0] = tArr[1]; tArr[1] = tArr[2]; tArr[2] = tArr[3]; tArr[3] = time;
        vArr[0] = vArr[1]; vArr[1] = vArr[2]; vArr[2] = vArr[3]; vArr[3] = v;
    }

    private static (float m0, float m1, float m2, float m3) CatmullWeights(float amount, float easeIn, float easeOut)
    {
        float m0 = (((2f - amount) * amount) - 1f) * (amount * easeIn);
        float m1 = ((((2f - easeOut) * amount) + (easeOut - 3f)) * (amount * amount)) + 1f;
        float m2 = ((((3f - easeIn * 2f) + ((easeIn - 2f) * amount)) * amount) + easeIn) * amount;
        float m3 = ((amount - 1f) * amount) * (amount * easeOut);
        return (m0, m1, m2, m3);
    }

    private static Quaternion SampleQuat(ushort[] t, Quaternion[] q, ushort time, bool parametrized)
    {
        float td = t[2] - t[1];
        if (MathF.Abs(td) < 1e-4f) return Quaternion.Normalize(q[1]);

        float amount, easeIn, easeOut;
        if (parametrized)
        {
            amount = (time - t[1]) / (td + 1e-6f);
            easeIn = td / (t[2] - t[0] + 1e-6f);
            easeOut = td / (t[3] - t[1] + 1e-6f);
        }
        else
        {
            amount = (time - t[1]) / td;
            easeIn = 0.5f;
            easeOut = 0.5f;
        }
        var (m0, m1, m2, m3) = CatmullWeights(amount, easeIn, easeOut);
        return Quaternion.Normalize(new Quaternion(
            m1 * q[1].X + m0 * q[0].X + m3 * q[3].X + m2 * q[2].X,
            m1 * q[1].Y + m0 * q[0].Y + m3 * q[3].Y + m2 * q[2].Y,
            m1 * q[1].Z + m0 * q[0].Z + m3 * q[3].Z + m2 * q[2].Z,
            m1 * q[1].W + m0 * q[0].W + m3 * q[3].W + m2 * q[2].W));
    }

    private static Vector3 SampleVec(ushort[] t, Vector3[] v, ushort time, bool parametrized)
    {
        float td = t[2] - t[1];
        if (MathF.Abs(td) < 1e-4f) return v[1];

        float amount, easeIn, easeOut;
        if (parametrized)
        {
            amount = (time - t[1]) / (td + 1e-6f);
            easeIn = td / (t[2] - t[0] + 1e-6f);
            easeOut = td / (t[3] - t[1] + 1e-6f);
        }
        else
        {
            amount = (time - t[1]) / td;
            easeIn = 0.5f;
            easeOut = 0.5f;
        }
        var (m0, m1, m2, m3) = CatmullWeights(amount, easeIn, easeOut);
        return new Vector3(
            m1 * v[1].X + m0 * v[0].X + m3 * v[3].X + m2 * v[2].X,
            m1 * v[1].Y + m0 * v[0].Y + m3 * v[3].Y + m2 * v[2].Y,
            m1 * v[1].Z + m0 * v[0].Z + m3 * v[3].Z + m2 * v[2].Z);
    }
}
