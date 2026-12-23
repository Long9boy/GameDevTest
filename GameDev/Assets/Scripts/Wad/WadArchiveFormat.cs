using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Game.Wad
{
    public enum WadPackageCategory
    {
        Shared = 0,
        Map = 1,
        Champion = 2,
        Custom = 3
    }

    [Flags]
    public enum WadArchiveFlags : uint
    {
        None = 0,
        HasAssetBundle = 1u << 0,
        IsSceneBundle = 1u << 1,
        ChunkBasedLZ4 = 1u << 2,
        HasRawEntries = 1u << 3
    }

    /// <summary>
    /// 64-byte fixed binary header for GameDev WAD (.wad) archives (Magic: "GDW1").
    /// Layout:
    ///   [0..63]   Fixed 64-byte header
    ///   [MetadataOffset..] UTF-8 JSON WadPackageMetadata
    ///   [TocOffset..]      Binary TOC for quick-read raw entries (splash, icon, config, damage)
    ///   [Raw entry bytes]  Raw files readable in &lt;1ms without mounting the AssetBundle
    ///   [16-byte pad]
    ///   [BundleOffset..]   Native Unity AssetBundle payload (zero-copy AssetBundle.LoadFromFileAsync with offset)
    /// </summary>
    public struct WadFileHeader
    {
        public const int HeaderSize = 64;
        public const uint CurrentFormatVersion = 1;
        public static readonly byte[] MagicBytes = { (byte)'G', (byte)'D', (byte)'W', (byte)'1' };

        public uint FormatVersion;
        public ulong MetadataOffset;
        public ulong MetadataLength;
        public ulong TocOffset;
        public uint TocEntryCount;
        public WadArchiveFlags Flags;
        public ulong BundleOffset;
        public ulong BundleLength;
        public ulong PayloadHash64;

        public bool HasAssetBundle => (Flags & WadArchiveFlags.HasAssetBundle) != 0 && BundleLength > 0;
        public bool IsSceneBundle => (Flags & WadArchiveFlags.IsSceneBundle) != 0;
    }

    [Serializable]
    public class WadTocEntry
    {
        public string name = string.Empty;
        public ulong offset;
        public ulong length;
        public uint crc32;
    }

    [Serializable]
    public class WadPackageMetadata
    {
        public string packageId = string.Empty;
        public string displayName = string.Empty;
        public string category = "Custom";
        public string version = "1.0.0";
        public string unityVersion = string.Empty;
        public string buildTarget = string.Empty;
        public string buildTimestampUtc = string.Empty;
        public bool isSceneBundle;
        public string primaryAssetPath = string.Empty;
        public string secondaryAssetPath = string.Empty;
        public string scenePath = string.Empty;
        public string configAssetPath = string.Empty;
        public string damageAssetPath = string.Empty;
        public string splashEntryName = string.Empty;
        public string iconEntryName = string.Empty;
        public string configEntryName = string.Empty;
        public string damageEntryName = string.Empty;
        public List<string> dependencies = new List<string>();
        public List<string> assetPaths = new List<string>();

        public WadPackageCategory GetCategoryEnum()
        {
            if (Enum.TryParse(category, ignoreCase: true, out WadPackageCategory parsed))
                return parsed;
            return WadPackageCategory.Custom;
        }
    }

    [Serializable]
    public class WadManifestEntry
    {
        public string packageId = string.Empty;
        public string displayName = string.Empty;
        public string category = "Custom";
        public string relativePath = string.Empty;
        public string version = "1.0.0";
        public long fileSizeBytes;
        public ulong bundleOffset;
        public ulong bundleLength;
        public ulong payloadHash64;
        public string sha256 = string.Empty;
        public bool isSceneBundle;
        public string primaryAssetPath = string.Empty;
        public string secondaryAssetPath = string.Empty;
        public string scenePath = string.Empty;
        public List<string> dependencies = new List<string>();
    }

    [Serializable]
    public class WadManifest
    {
        public int schemaVersion = 1;
        public string buildVersion = "1.0.0";
        public string unityVersion = string.Empty;
        public string buildTarget = string.Empty;
        public string buildTimestampUtc = string.Empty;
        public string wadExtension = ".wad";
        public List<WadManifestEntry> packages = new List<WadManifestEntry>();

        public WadManifestEntry FindByPackageId(string packageId)
        {
            if (string.IsNullOrEmpty(packageId) || packages == null)
                return null;

            for (int i = 0; i < packages.Count; i++)
            {
                WadManifestEntry e = packages[i];
                if (e != null && string.Equals(e.packageId, packageId, StringComparison.OrdinalIgnoreCase))
                    return e;
            }
            return null;
        }

        public void Upsert(WadManifestEntry entry)
        {
            if (entry == null || string.IsNullOrEmpty(entry.packageId))
                return;
            if (packages == null)
                packages = new List<WadManifestEntry>();

            for (int i = 0; i < packages.Count; i++)
            {
                if (packages[i] != null && string.Equals(packages[i].packageId, entry.packageId, StringComparison.OrdinalIgnoreCase))
                {
                    packages[i] = entry;
                    return;
                }
            }
            packages.Add(entry);
        }
    }

    public class WadRawEntryInput
    {
        public string Name;
        public byte[] Data;

        public WadRawEntryInput(string name, byte[] data)
        {
            Name = name ?? string.Empty;
            Data = data ?? Array.Empty<byte>();
        }
    }

    public class WadWriteResult
    {
        public string OutputPath;
        public long TotalFileSize;
        public WadFileHeader Header;
        public string Sha256Hex;
        public List<WadTocEntry> TocEntries;
    }

    public class WadVerificationResult
    {
        public bool IsValid;
        public string ErrorMessage = string.Empty;
        public WadFileHeader Header;
        public WadPackageMetadata Metadata;
        public List<WadTocEntry> TocEntries = new List<WadTocEntry>();
        public string ComputedSha256 = string.Empty;
        public bool AssetBundleSignatureValid;
    }

    /// <summary>
    /// Streaming reader/writer and integrity verifier for .wad archives.
    /// Uses 256 KB streaming buffers so multi-gigabyte map .wad files write and verify with minimal RAM.
    /// </summary>
    public static class WadArchiveFormat
    {
        public const string DefaultManifestFileName = "wad_manifest.json";
        public const string DefaultWadRootRelativePath = "DATA/FINAL";
        public const string DefaultWadExtension = ".wad";
        private const int StreamBufferSize = 256 * 1024;
        private const int BundleAlignmentBytes = 16;

        private const ulong Fnv1aOffsetBasis64 = 14695981039346656037UL;
        private const ulong Fnv1aPrime64 = 1099511628211UL;

        private static readonly uint[] Crc32Table = BuildCrc32Table();

        private static uint[] BuildCrc32Table()
        {
            const uint poly = 0xEDB88320u;
            var table = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int bit = 0; bit < 8; bit++)
                {
                    c = (c & 1u) != 0 ? (poly ^ (c >> 1)) : (c >> 1);
                }
                table[i] = c;
            }
            return table;
        }

        public static uint ComputeCrc32(byte[] data, int offset = 0, int count = -1)
        {
            if (data == null) return 0u;
            if (count < 0) count = data.Length - offset;
            uint crc = 0xFFFFFFFFu;
            int end = offset + count;
            for (int i = offset; i < end; i++)
            {
                crc = Crc32Table[(crc ^ data[i]) & 0xFFu] ^ (crc >> 8);
            }
            return ~crc;
        }

        private static ulong UpdateFnv1a64(ulong hash, byte[] buffer, int offset, int count)
        {
            int end = offset + count;
            for (int i = offset; i < end; i++)
            {
                hash ^= buffer[i];
                hash *= Fnv1aPrime64;
            }
            return hash;
        }

        public static string ComputeFileSha256Hex(string filePath)
        {
            using (var sha = SHA256.Create())
            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, StreamBufferSize))
            {
                byte[] hash = sha.ComputeHash(fs);
                return BytesToHexLower(hash);
            }
        }

        public static string BytesToHexLower(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0)
                return string.Empty;

            var sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++)
                sb.Append(bytes[i].ToString("x2"));
            return sb.ToString();
        }

        /// <summary>
        /// Writes a complete GDW1 .wad file by combining metadata JSON, optional raw quick-read entries,
        /// and a streamed Unity AssetBundle file payload at a 16-byte aligned offset.
        /// </summary>
        public static WadWriteResult WriteArchive(
            string outputWadPath,
            WadPackageMetadata metadata,
            IList<WadRawEntryInput> rawEntries,
            string sourceAssetBundlePath,
            WadArchiveFlags extraFlags = WadArchiveFlags.None)
        {
            if (string.IsNullOrWhiteSpace(outputWadPath))
                throw new ArgumentException("outputWadPath cannot be empty.", nameof(outputWadPath));
            if (metadata == null)
                throw new ArgumentNullException(nameof(metadata));

            string dir = Path.GetDirectoryName(outputWadPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            bool hasBundle = !string.IsNullOrEmpty(sourceAssetBundlePath) && File.Exists(sourceAssetBundlePath);
            long bundleLength = hasBundle ? new FileInfo(sourceAssetBundlePath).Length : 0L;

            WadArchiveFlags flags = extraFlags;
            if (hasBundle) flags |= WadArchiveFlags.HasAssetBundle;
            if (metadata.isSceneBundle) flags |= WadArchiveFlags.IsSceneBundle;

            int rawCount = rawEntries != null ? rawEntries.Count : 0;
            if (rawCount > 0) flags |= WadArchiveFlags.HasRawEntries;

            string metadataJson = JsonUtility.ToJson(metadata, prettyPrint: false);
            byte[] metadataBytes = Encoding.UTF8.GetBytes(metadataJson);

            ulong metadataOffset = WadFileHeader.HeaderSize;
            ulong tocOffset = metadataOffset + (ulong)metadataBytes.Length;

            // Pre-compute TOC binary size so raw entry offsets are exact on the first pass.
            var encodedEntryNames = new byte[rawCount][];
            long tocSizeBytes = 0;
            for (int i = 0; i < rawCount; i++)
            {
                string entryName = rawEntries[i]?.Name ?? string.Empty;
                byte[] nameBytes = Encoding.UTF8.GetBytes(entryName);
                encodedEntryNames[i] = nameBytes;
                // Format per TOC entry: int32 nameLen + nameBytes + ulong offset + ulong length + uint32 crc32
                tocSizeBytes += 4 + nameBytes.Length + 8 + 8 + 4;
            }

            var tocEntries = new List<WadTocEntry>(rawCount);
            ulong cursor = tocOffset + (ulong)tocSizeBytes;
            for (int i = 0; i < rawCount; i++)
            {
                byte[] data = rawEntries[i]?.Data ?? Array.Empty<byte>();
                tocEntries.Add(new WadTocEntry
                {
                    name = rawEntries[i]?.Name ?? string.Empty,
                    offset = cursor,
                    length = (ulong)data.Length,
                    crc32 = ComputeCrc32(data)
                });
                cursor += (ulong)data.Length;
            }

            ulong bundleOffset = 0;
            int padBytes = 0;
            if (hasBundle)
            {
                ulong remainder = cursor % BundleAlignmentBytes;
                padBytes = remainder == 0 ? 0 : (int)(BundleAlignmentBytes - remainder);
                bundleOffset = cursor + (ulong)padBytes;
            }

            // Build TOC buffer in memory (small) so we can write and hash cleanly.
            byte[] tocBytes;
            using (var ms = new MemoryStream((int)tocSizeBytes))
            using (var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
            {
                for (int i = 0; i < rawCount; i++)
                {
                    byte[] nameBytes = encodedEntryNames[i];
                    WadTocEntry entry = tocEntries[i];
                    bw.Write(nameBytes.Length);
                    bw.Write(nameBytes);
                    bw.Write(entry.offset);
                    bw.Write(entry.length);
                    bw.Write(entry.crc32);
                }
                bw.Flush();
                tocBytes = ms.ToArray();
            }

            // Write to temp file first, then atomically move to outputWadPath.
            string tempPath = outputWadPath + ".tmp";
            ulong payloadHash = Fnv1aOffsetBasis64;
            WadFileHeader header;

            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None, StreamBufferSize))
            {
                // Placeholder header (64 bytes)
                byte[] zeroHeader = new byte[WadFileHeader.HeaderSize];
                fs.Write(zeroHeader, 0, zeroHeader.Length);

                // Metadata JSON
                fs.Write(metadataBytes, 0, metadataBytes.Length);
                payloadHash = UpdateFnv1a64(payloadHash, metadataBytes, 0, metadataBytes.Length);

                // TOC
                if (tocBytes.Length > 0)
                {
                    fs.Write(tocBytes, 0, tocBytes.Length);
                    payloadHash = UpdateFnv1a64(payloadHash, tocBytes, 0, tocBytes.Length);
                }

                // Raw entries
                for (int i = 0; i < rawCount; i++)
                {
                    byte[] data = rawEntries[i]?.Data ?? Array.Empty<byte>();
                    if (data.Length > 0)
                    {
                        fs.Write(data, 0, data.Length);
                        payloadHash = UpdateFnv1a64(payloadHash, data, 0, data.Length);
                    }
                }

                // Alignment padding before Unity AssetBundle
                if (padBytes > 0)
                {
                    byte[] pad = new byte[padBytes];
                    fs.Write(pad, 0, pad.Length);
                    payloadHash = UpdateFnv1a64(payloadHash, pad, 0, pad.Length);
                }

                // Stream AssetBundle payload directly from disk
                if (hasBundle)
                {
                    byte[] ioBuf = new byte[StreamBufferSize];
                    using (var srcFs = new FileStream(sourceAssetBundlePath, FileMode.Open, FileAccess.Read, FileShare.Read, StreamBufferSize))
                    {
                        int read;
                        while ((read = srcFs.Read(ioBuf, 0, ioBuf.Length)) > 0)
                        {
                            fs.Write(ioBuf, 0, read);
                            payloadHash = UpdateFnv1a64(payloadHash, ioBuf, 0, read);
                        }
                    }
                }

                header = new WadFileHeader
                {
                    FormatVersion = WadFileHeader.CurrentFormatVersion,
                    MetadataOffset = metadataOffset,
                    MetadataLength = (ulong)metadataBytes.Length,
                    TocOffset = tocOffset,
                    TocEntryCount = (uint)rawCount,
                    Flags = flags,
                    BundleOffset = bundleOffset,
                    BundleLength = (ulong)bundleLength,
                    PayloadHash64 = payloadHash
                };

                // Seek back to 0 and write finalized header
                fs.Seek(0, SeekOrigin.Begin);
                WriteHeaderBytes(fs, header);
                fs.Flush();
            }

            if (File.Exists(outputWadPath))
                File.Delete(outputWadPath);
            File.Move(tempPath, outputWadPath);

            long totalSize = new FileInfo(outputWadPath).Length;
            string sha256 = ComputeFileSha256Hex(outputWadPath);

            return new WadWriteResult
            {
                OutputPath = outputWadPath,
                TotalFileSize = totalSize,
                Header = header,
                Sha256Hex = sha256,
                TocEntries = tocEntries
            };
        }

        private static void WriteHeaderBytes(Stream stream, WadFileHeader header)
        {
            using (var bw = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
            {
                bw.Write(WadFileHeader.MagicBytes);         // 4  (0..3)
                bw.Write(header.FormatVersion);             // 4  (4..7)
                bw.Write(header.MetadataOffset);            // 8  (8..15)
                bw.Write(header.MetadataLength);            // 8  (16..23)
                bw.Write(header.TocOffset);                 // 8  (24..31)
                bw.Write(header.TocEntryCount);             // 4  (32..35)
                bw.Write((uint)header.Flags);               // 4  (36..39)
                bw.Write(header.BundleOffset);              // 8  (40..47)
                bw.Write(header.BundleLength);              // 8  (48..55)
                bw.Write(header.PayloadHash64);             // 8  (56..63)
                bw.Flush();
            }
        }

        public static bool TryReadHeader(string wadPath, out WadFileHeader header, out string error)
        {
            header = default;
            error = string.Empty;

            if (string.IsNullOrEmpty(wadPath) || !File.Exists(wadPath))
            {
                error = $"WAD file does not exist: '{wadPath}'";
                return false;
            }

            try
            {
                using (var fs = new FileStream(wadPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    return TryReadHeaderFromStream(fs, out header, out error);
                }
            }
            catch (Exception ex)
            {
                error = $"Failed to read WAD header '{wadPath}': {ex.Message}";
                return false;
            }
        }

        public static bool TryReadHeaderFromStream(Stream stream, out WadFileHeader header, out string error)
        {
            header = default;
            error = string.Empty;

            if (stream.Length < WadFileHeader.HeaderSize)
            {
                error = $"File too small ({stream.Length} bytes) to be a valid GDW1 .wad archive.";
                return false;
            }

            stream.Seek(0, SeekOrigin.Begin);
            using (var br = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true))
            {
                byte[] magic = br.ReadBytes(4);
                if (magic.Length != 4
                    || magic[0] != WadFileHeader.MagicBytes[0]
                    || magic[1] != WadFileHeader.MagicBytes[1]
                    || magic[2] != WadFileHeader.MagicBytes[2]
                    || magic[3] != WadFileHeader.MagicBytes[3])
                {
                    error = "Invalid WAD magic header (expected 'GDW1').";
                    return false;
                }

                uint version = br.ReadUInt32();
                if (version != WadFileHeader.CurrentFormatVersion)
                {
                    error = $"Unsupported WAD format version: {version} (expected {WadFileHeader.CurrentFormatVersion}).";
                    return false;
                }

                header = new WadFileHeader
                {
                    FormatVersion = version,
                    MetadataOffset = br.ReadUInt64(),
                    MetadataLength = br.ReadUInt64(),
                    TocOffset = br.ReadUInt64(),
                    TocEntryCount = br.ReadUInt32(),
                    Flags = (WadArchiveFlags)br.ReadUInt32(),
                    BundleOffset = br.ReadUInt64(),
                    BundleLength = br.ReadUInt64(),
                    PayloadHash64 = br.ReadUInt64()
                };

                ulong fileLen = (ulong)stream.Length;
                if (header.MetadataOffset + header.MetadataLength > fileLen)
                {
                    error = "Corrupt WAD header: metadata bounds exceed file size.";
                    return false;
                }
                if (header.HasAssetBundle && (header.BundleOffset + header.BundleLength > fileLen))
                {
                    error = "Corrupt WAD header: AssetBundle payload bounds exceed file size.";
                    return false;
                }
                return true;
            }
        }

        public static bool TryReadHeaderAndMetadata(
            string wadPath,
            out WadFileHeader header,
            out WadPackageMetadata metadata,
            out List<WadTocEntry> tocEntries,
            out string error)
        {
            header = default;
            metadata = null;
            tocEntries = new List<WadTocEntry>();
            error = string.Empty;

            if (string.IsNullOrEmpty(wadPath) || !File.Exists(wadPath))
            {
                error = $"WAD file does not exist: '{wadPath}'";
                return false;
            }

            try
            {
                using (var fs = new FileStream(wadPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (!TryReadHeaderFromStream(fs, out header, out error))
                        return false;

                    // Read metadata JSON
                    fs.Seek((long)header.MetadataOffset, SeekOrigin.Begin);
                    byte[] metaBytes = ReadExact(fs, (int)header.MetadataLength);
                    string json = Encoding.UTF8.GetString(metaBytes);
                    metadata = JsonUtility.FromJson<WadPackageMetadata>(json);
                    if (metadata == null)
                    {
                        error = "Failed to deserialize WadPackageMetadata JSON.";
                        return false;
                    }

                    // Read TOC entries
                    if (header.TocEntryCount > 0)
                    {
                        fs.Seek((long)header.TocOffset, SeekOrigin.Begin);
                        using (var br = new BinaryReader(fs, Encoding.UTF8, leaveOpen: true))
                        {
                            ulong fileLen = (ulong)fs.Length;
                            for (uint i = 0; i < header.TocEntryCount; i++)
                            {
                                int nameLen = br.ReadInt32();
                                if (nameLen < 0 || nameLen > 4096)
                                {
                                    error = $"Corrupt WAD TOC entry name length: {nameLen}";
                                    return false;
                                }
                                byte[] nameBytes = br.ReadBytes(nameLen);
                                string name = Encoding.UTF8.GetString(nameBytes);
                                ulong entryOffset = br.ReadUInt64();
                                ulong entryLen = br.ReadUInt64();
                                uint crc = br.ReadUInt32();

                                if (entryOffset + entryLen > fileLen)
                                {
                                    error = $"Corrupt WAD TOC entry '{name}': bounds exceed file size.";
                                    return false;
                                }

                                tocEntries.Add(new WadTocEntry
                                {
                                    name = name,
                                    offset = entryOffset,
                                    length = entryLen,
                                    crc32 = crc
                                });
                            }
                        }
                    }

                    return true;
                }
            }
            catch (Exception ex)
            {
                error = $"Exception reading WAD '{wadPath}': {ex.Message}";
                return false;
            }
        }

        public static byte[] ReadRawEntry(string wadPath, WadTocEntry entry, bool verifyCrc = true)
        {
            if (string.IsNullOrEmpty(wadPath) || entry == null || !File.Exists(wadPath))
                return null;

            using (var fs = new FileStream(wadPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if ((long)(entry.offset + entry.length) > fs.Length)
                    throw new InvalidDataException($"WAD entry '{entry.name}' exceeds file bounds.");

                fs.Seek((long)entry.offset, SeekOrigin.Begin);
                byte[] bytes = ReadExact(fs, (int)entry.length);

                if (verifyCrc)
                {
                    uint actualCrc = ComputeCrc32(bytes);
                    if (actualCrc != entry.crc32)
                    {
                        throw new InvalidDataException($"CRC32 mismatch for WAD entry '{entry.name}' (expected 0x{entry.crc32:X8}, got 0x{actualCrc:X8}).");
                    }
                }
                return bytes;
            }
        }

        public static byte[] ReadRawEntryByName(string wadPath, string entryName, bool verifyCrc = true)
        {
            if (string.IsNullOrEmpty(entryName))
                return null;

            if (!TryReadHeaderAndMetadata(wadPath, out _, out _, out List<WadTocEntry> toc, out _))
                return null;

            for (int i = 0; i < toc.Count; i++)
            {
                if (string.Equals(toc[i].name, entryName, StringComparison.OrdinalIgnoreCase))
                    return ReadRawEntry(wadPath, toc[i], verifyCrc);
            }
            return null;
        }

        /// <summary>
        /// Performs full streaming integrity verification (header, metadata, TOC CRCs, payload FNV-1a 64-bit hash,
        /// UnityFS AssetBundle signature at BundleOffset, and optional SHA-256 comparison).
        /// </summary>
        public static WadVerificationResult VerifyArchive(string wadPath, string expectedSha256 = null)
        {
            var result = new WadVerificationResult();

            if (!TryReadHeaderAndMetadata(wadPath, out WadFileHeader header, out WadPackageMetadata metadata, out List<WadTocEntry> toc, out string err))
            {
                result.IsValid = false;
                result.ErrorMessage = err;
                return result;
            }

            result.Header = header;
            result.Metadata = metadata;
            result.TocEntries = toc;

            try
            {
                using (var fs = new FileStream(wadPath, FileMode.Open, FileAccess.Read, FileShare.Read, StreamBufferSize))
                using (var sha = SHA256.Create())
                {
                    byte[] buf = new byte[StreamBufferSize];

                    // Compute SHA-256 over entire file AND FNV-1a over payload [HeaderSize..EOF]
                    long pos = 0;
                    ulong payloadHash = Fnv1aOffsetBasis64;
                    int read;
                    while ((read = fs.Read(buf, 0, buf.Length)) > 0)
                    {
                        sha.TransformBlock(buf, 0, read, null, 0);

                        long chunkStart = pos;
                        long chunkEnd = pos + read;
                        if (chunkEnd > WadFileHeader.HeaderSize)
                        {
                            int hashOffset = chunkStart < WadFileHeader.HeaderSize
                                ? (int)(WadFileHeader.HeaderSize - chunkStart)
                                : 0;
                            int hashCount = read - hashOffset;
                            payloadHash = UpdateFnv1a64(payloadHash, buf, hashOffset, hashCount);
                        }
                        pos = chunkEnd;
                    }
                    sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                    result.ComputedSha256 = BytesToHexLower(sha.Hash);

                    if (payloadHash != header.PayloadHash64)
                    {
                        result.IsValid = false;
                        result.ErrorMessage = $"Payload hash mismatch (expected 0x{header.PayloadHash64:X16}, computed 0x{payloadHash:X16}).";
                        return result;
                    }

                    if (!string.IsNullOrEmpty(expectedSha256)
                        && !string.Equals(result.ComputedSha256, expectedSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        result.IsValid = false;
                        result.ErrorMessage = $"SHA-256 mismatch (expected {expectedSha256}, computed {result.ComputedSha256}).";
                        return result;
                    }

                    // Verify raw TOC entry CRC32s
                    for (int i = 0; i < toc.Count; i++)
                    {
                        WadTocEntry entry = toc[i];
                        fs.Seek((long)entry.offset, SeekOrigin.Begin);
                        byte[] entryData = ReadExact(fs, (int)entry.length);
                        uint actualCrc = ComputeCrc32(entryData);
                        if (actualCrc != entry.crc32)
                        {
                            result.IsValid = false;
                            result.ErrorMessage = $"Raw entry '{entry.name}' CRC32 mismatch.";
                            return result;
                        }
                    }

                    // Check UnityFS / UnityRaw / UnityWeb signature at BundleOffset
                    if (header.HasAssetBundle)
                    {
                        fs.Seek((long)header.BundleOffset, SeekOrigin.Begin);
                        byte[] sig = ReadExact(fs, Math.Min(7, (int)header.BundleLength));
                        string sigText = Encoding.ASCII.GetString(sig);
                        result.AssetBundleSignatureValid =
                            sigText.StartsWith("UnityFS", StringComparison.Ordinal) ||
                            sigText.StartsWith("UnityRa", StringComparison.Ordinal) ||
                            sigText.StartsWith("UnityWe", StringComparison.Ordinal);
                    }
                    else
                    {
                        result.AssetBundleSignatureValid = true;
                    }
                }

                result.IsValid = true;
                return result;
            }
            catch (Exception ex)
            {
                result.IsValid = false;
                result.ErrorMessage = $"Verification failed: {ex.Message}";
                return result;
            }
        }

        private static byte[] ReadExact(Stream stream, int count)
        {
            byte[] buffer = new byte[count];
            int totalRead = 0;
            while (totalRead < count)
            {
                int r = stream.Read(buffer, totalRead, count - totalRead);
                if (r <= 0)
                    throw new EndOfStreamException($"Unexpected end of WAD stream (needed {count} bytes, got {totalRead}).");
                totalRead += r;
            }
            return buffer;
        }
    }
}
