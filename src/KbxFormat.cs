using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace Kbx
{
    /// <summary>An error that is safe and useful to show directly to the user.</summary>
    internal sealed class KbxException : Exception
    {
        public KbxException(string message) : base(message) { }
        public KbxException(string message, Exception innerException) : base(message, innerException) { }
    }

    internal sealed class BuildResult
    {
        public string SourcePath;
        public string OutputDirectory;
        public string PackagePath;
        public string ExtractorPath;
        public long OriginalLength;
        public long CompressedLength;
        public long ExtractorLength;
    }

    internal sealed class ExtractResult
    {
        public string OutputPath;
        public string FileName;
        public long OriginalLength;
    }

    /// <summary>
    /// The internal container used by the "传奇无损压缩器" front end.
    ///
    /// Layout of the 1024-byte package (written with a .zip suffix):
    ///   [0..3]   "KBX1"
    ///   [4]      format version (1)
    ///   [5]      compression flag (1 = raw Deflate)
    ///   [6..21]  AES-CBC IV
    ///   [22..1023] random bytes
    ///
    /// The AES/HMAC keys are derived from SHA-256 of the whole 1024-byte package.
    /// The original data is compressed, encrypted, and appended to the dedicated
    /// extractor EXE, followed by the HMAC and a small footer. Consequently only
    /// the matching package can decrypt the payload; the 1 KB package itself
    /// carries no file data and cannot be used without its dedicated extractor.
    /// The .zip suffix is only a naming choice: the file is not a standard ZIP.
    /// </summary>
    internal static class KbxFormat
    {
        public const int PackageSize = 1024;
        public const string BrandName = "传奇无损压缩器";
        public const string ExtractorFileName = "专用解压器.exe";
        public const string PackageExtension = ".zip";
        public const string LegacyPackageExtension = ".kbx";
        public const string LegacyLczExtension = ".lcz";
        public const string OutputBaseFolderName = "传奇无损压缩输出";
        public const string OutputBaseEnvironmentVariable = "LEGEND_COMPRESSOR_OUTPUT_BASE";
        private const string TemplateResourceName = "KBXExtractorTemplate.exe";

        private const int FormatVersion = 1;
        private const int CompressionDeflate = 1;
        private const int PackageIvOffset = 6;
        private const int AesBlockSize = 16;
        private const int CipherMacSize = 32;
        private const int FooterSize = 28;
        private const int ManifestHeaderSize = 60;
        private const int IoBufferSize = 81920;
        private const int MaxNameBytes = 4096;

        private static readonly byte[] PackageMagic = Encoding.ASCII.GetBytes("KBX1");
        private static readonly byte[] ManifestMagic = Encoding.ASCII.GetBytes("MAN1");
        private static readonly byte[] FooterMagic = Encoding.ASCII.GetBytes("KBXEND1\0");
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private const string NotDedicatedMessage =
            "这个“专用解压器.exe”中没有可用的压缩数据。\r\n请使用“传奇无损压缩器”生成该文件时同时得到的那个“专用解压器.exe”。";

        private const string MismatchMessage =
            "压缩包与当前专用解压器不匹配，或其中某个文件已损坏。\r\n" +
            "请使用生成这个压缩包时同时得到的那个“专用解压器.exe”，并且不要修改其中任何一个文件。";

        // ------------------------------------------------------------------
        // Public API
        // ------------------------------------------------------------------

        /// <summary>
        /// Returns a writable fallback output root for cases where the source
        /// file's own folder cannot be written (or when another fallback is
        /// needed). It prefers the user's Documents folder unless the
        /// LEGEND_COMPRESSOR_OUTPUT_BASE environment variable overrides it.
        /// </summary>
        public static string GetDefaultOutputBase(string sourcePath)
        {
            string environmentOverride = Environment.GetEnvironmentVariable(OutputBaseEnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(environmentOverride))
            {
                try
                {
                    string fullOverride = Path.GetFullPath(environmentOverride.Trim());
                    if (IsDirectoryWritable(fullOverride))
                    {
                        return fullOverride;
                    }
                }
                catch
                {
                    // Ignore an invalid override and continue with the normal candidates.
                }
            }

            List<string> candidates = new List<string>();
            AddCandidate(candidates, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), OutputBaseFolderName);
            AddCandidate(candidates, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), OutputBaseFolderName);
            AddCandidate(candidates, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), OutputBaseFolderName);

            try
            {
                AddCandidate(candidates, Path.GetTempPath(), OutputBaseFolderName);
            }
            catch
            {
                // Path.GetTempPath can fail if the environment is badly broken.
            }

            if (!string.IsNullOrWhiteSpace(sourcePath))
            {
                try
                {
                    string sourceDirectory = Path.GetDirectoryName(Path.GetFullPath(sourcePath));
                    AddCandidate(candidates, sourceDirectory, OutputBaseFolderName);
                }
                catch
                {
                    // The source path is validated again by Build.
                }
            }

            AddCandidate(candidates, AppDomain.CurrentDomain.BaseDirectory, OutputBaseFolderName);

            for (int i = 0; i < candidates.Count; i++)
            {
                if (IsDirectoryWritable(candidates[i]))
                {
                    return candidates[i];
                }
            }

            throw new KbxException(
                "找不到可写入的输出文件夹。\r\n" +
                "请检查“文档”“桌面”或临时目录的权限，或在界面中点击“浏览...”选择其他位置。");
        }

        /// <summary>
        /// Creates a fresh subfolder inside the requested parent directory, named
        /// after the source file (for example "photo"). If that name is already
        /// taken, "_2", "_3"... is appended. Existing files/folders are never
        /// reused, so repeated compressions cannot overwrite anything.
        /// </summary>
        public static string ResolveOutputDirectory(string requestedDirectory, string sourcePath)
        {
            if (string.IsNullOrWhiteSpace(requestedDirectory))
            {
                throw new KbxException("没有指定输出路径。");
            }
            if (string.IsNullOrWhiteSpace(sourcePath))
            {
                throw new KbxException("没有提供要压缩的文件。");
            }

            string parent = Path.GetFullPath(requestedDirectory);
            Directory.CreateDirectory(parent);

            string fullSourcePath = Path.GetFullPath(sourcePath);
            string folderBase = GetSourceStem(fullSourcePath);
            string candidate = Path.Combine(parent, folderBase);
            int index = 2;
            while (Directory.Exists(candidate) || File.Exists(candidate))
            {
                candidate = Path.Combine(parent, folderBase + "_" + index.ToString());
                index++;
            }
            return candidate;
        }

        /// <summary>
        /// Reserves a fresh result folder for automatic compression (for example
        /// when a file is dropped onto the EXE icon). The new folder is created
        /// inside the source file's own folder and named after the source file;
        /// if that folder is not writable, a writable fallback root is used.
        /// </summary>
        public static string MakeDefaultOutputDirectory(string sourcePath)
        {
            string sourceDirectory = Path.GetDirectoryName(Path.GetFullPath(sourcePath));
            string preferredDirectory = IsDirectoryWritable(sourceDirectory)
                ? sourceDirectory
                : GetDefaultOutputBase(sourcePath);

            return ResolveOutputDirectory(preferredDirectory, sourcePath);
        }

        /// <summary>
        /// Tests whether a directory can be created/used for writing by creating
        /// and immediately removing a tiny probe file. No application files are
        /// left behind.
        /// </summary>
        public static bool IsDirectoryWritable(string directory)
        {
            string probe = null;
            try
            {
                if (string.IsNullOrWhiteSpace(directory))
                {
                    return false;
                }

                string fullDirectory = Path.GetFullPath(directory);
                Directory.CreateDirectory(fullDirectory);
                probe = Path.Combine(fullDirectory, ".legend-write-test-" + Guid.NewGuid().ToString("N"));
                using (FileStream stream = new FileStream(
                    probe, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.WriteByte(0);
                }
                TryDeleteFile(probe);
                return true;
            }
            catch
            {
                TryDeleteFile(probe);
                return false;
            }
        }

        /// <summary>
        /// Compresses and encrypts one file, then writes:
        ///   - a fixed 1024-byte archive (.zip suffix, internal KBX format)
        ///   - a dedicated extractor EXE with the encrypted payload appended
        /// </summary>
        public static BuildResult Build(string sourcePath, string outputDirectory)
        {
            if (string.IsNullOrWhiteSpace(sourcePath))
            {
                throw new KbxException("没有提供要压缩的文件。");
            }
            if (string.IsNullOrWhiteSpace(outputDirectory))
            {
                throw new KbxException("没有指定输出文件夹。");
            }

            sourcePath = Path.GetFullPath(sourcePath);
            outputDirectory = Path.GetFullPath(outputDirectory);

            if (!File.Exists(sourcePath))
            {
                throw new KbxException("找不到要压缩的文件，或者拖入的是文件夹：\r\n" + sourcePath);
            }

            // Check readability first, so a permission error is reported clearly
            // instead of being confused with an output-folder permission problem.
            try
            {
                using (FileStream readableProbe = new FileStream(
                    sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                }
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new KbxException(
                    "无法读取源文件（权限不足）：\r\n" + sourcePath +
                    "\r\n请检查文件的安全权限，或把文件复制到可访问的文件夹后再试。", ex);
            }
            catch (IOException ex)
            {
                throw new KbxException(
                    "无法读取源文件（可能被其他程序占用）：\r\n" + sourcePath, ex);
            }

            string originalName = Path.GetFileName(sourcePath);
            byte[] nameBytes = Utf8NoBom.GetBytes(originalName);
            if (nameBytes.Length == 0 || nameBytes.Length > MaxNameBytes)
            {
                throw new KbxException("原文件名无效或过长，无法压缩。");
            }

            string stem = GetSourceStem(sourcePath);
            string packagePath = Path.Combine(outputDirectory, stem + PackageExtension);
            string extractorPath = Path.Combine(outputDirectory, ExtractorFileName);

            if (File.Exists(packagePath) || File.Exists(extractorPath))
            {
                throw new KbxException(
                    "目标文件夹中已经存在同名的压缩包或“专用解压器.exe”。\r\n" +
                    "请换一个输出文件夹，避免覆盖已有文件。");
            }

            string workDirectory = null;
            string compressedTemp = null;
            string plainTemp = null;
            string cipherTemp = null;
            string extractorTemp = null;
            string packageTemp = null;

            byte[] encryptionKey = null;
            byte[] macKey = null;
            bool packagePublished = false;
            bool extractorPublished = false;
            bool outputExisted = Directory.Exists(outputDirectory);
            bool outputCreated = false;

            try
            {
                Directory.CreateDirectory(outputDirectory);
                outputCreated = true;

                // Use the system temp folder when available. Some locked-down
                // environments block it, so fall back to a folder beside the output.
                workDirectory = CreateWorkDirectory("build", outputDirectory);
                compressedTemp = Path.Combine(workDirectory, "compressed.tmp");
                plainTemp = Path.Combine(workDirectory, "plain.tmp");
                cipherTemp = Path.Combine(workDirectory, "cipher.tmp");
                extractorTemp = Path.Combine(workDirectory, "extractor.tmp");
                packageTemp = Path.Combine(workDirectory, "package.tmp");

                // 1. Compress the original file while hashing its plain contents.
                long originalLength;
                byte[] originalHash;
                CompressAndHash(sourcePath, compressedTemp, out originalLength, out originalHash);
                long compressedLength = new FileInfo(compressedTemp).Length;

                // 2. Build the plaintext that will be encrypted: manifest + compressed data.
                WritePlaintext(
                    plainTemp, nameBytes, originalLength, originalHash,
                    compressedLength, compressedTemp);

                // 3. Generate the random 1024-byte key package (IV lives in its header).
                byte[] package = new byte[PackageSize];
                using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
                {
                    rng.GetBytes(package);
                }
                Buffer.BlockCopy(PackageMagic, 0, package, 0, PackageMagic.Length);
                package[4] = (byte)FormatVersion;
                package[5] = (byte)CompressionDeflate;
                using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
                {
                    rng.GetBytes(package, PackageIvOffset, AesBlockSize);
                }

                byte[] iv = new byte[AesBlockSize];
                Buffer.BlockCopy(package, PackageIvOffset, iv, 0, AesBlockSize);

                // 4. Derive encryption and authentication keys from the whole package.
                DeriveKeys(package, out encryptionKey, out macKey);

                // 5. Encrypt, authenticate, and append the payload to a copy of the extractor template.
                EncryptFile(plainTemp, cipherTemp, encryptionKey, iv);
                long cipherLength = new FileInfo(cipherTemp).Length;
                byte[] mac = ComputeHmacFile(cipherTemp, macKey);
                BuildExtractor(extractorTemp, cipherTemp, cipherLength, mac);

                // 6. Publish both deliverables. Nothing is written to the output folder before this point.
                File.WriteAllBytes(packageTemp, package);
                CopyFileNew(packageTemp, packagePath);
                packagePublished = true;
                CopyFileNew(extractorTemp, extractorPath);
                extractorPublished = true;

                return new BuildResult
                {
                    SourcePath = sourcePath,
                    OutputDirectory = outputDirectory,
                    PackagePath = packagePath,
                    ExtractorPath = extractorPath,
                    OriginalLength = originalLength,
                    CompressedLength = compressedLength,
                    ExtractorLength = new FileInfo(extractorPath).Length
                };
            }
            catch (KbxException)
            {
                throw;
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new KbxException(
                    "无法写入目标文件夹（权限不足）：\r\n" + outputDirectory +
                    "\r\n请在界面中点击“浏览...”选择其他位置，或检查该文件夹的安全权限。", ex);
            }
            catch (IOException ex)
            {
                throw new KbxException(
                    "压缩过程中发生读写错误（请检查磁盘空间、文件占用和路径长度）：\r\n" + ex.Message, ex);
            }
            catch (Exception ex)
            {
                throw new KbxException("压缩失败：" + ex.Message, ex);
            }
            finally
            {
                Zero(encryptionKey);
                Zero(macKey);

                TryDeleteDirectory(workDirectory);

                // If publishing the extractor failed after the package was already
                // created by this call, remove the now-orphaned package. A package
                // is only marked published after CreateNew succeeded, so a
                // pre-existing file is never touched here.
                if (packagePublished && !extractorPublished)
                {
                    TryDeleteFile(packagePath);
                }

                // Remove a folder that this call created, but only if it is still empty.
                if (outputCreated && !outputExisted && !packagePublished && !extractorPublished)
                {
                    TryDeleteEmptyDirectory(outputDirectory);
                }
            }
        }

        /// <summary>
        /// Uses the payload appended to the currently running dedicated extractor
        /// and the supplied 1024-byte archive to restore the original file.
        /// The result is written beside the archive; existing files are never overwritten.
        /// If that folder is read-only, a writable user folder is used instead.
        /// </summary>
        public static ExtractResult Extract(string packagePath)
        {
            if (string.IsNullOrWhiteSpace(packagePath))
            {
                throw new KbxException("没有提供压缩包文件。");
            }

            packagePath = Path.GetFullPath(packagePath);
            if (!File.Exists(packagePath))
            {
                throw new KbxException("找不到压缩包：\r\n" + packagePath);
            }

            byte[] package;
            try
            {
                package = File.ReadAllBytes(packagePath);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new KbxException(
                    "无法读取压缩包（权限不足）：\r\n" + packagePath +
                    "\r\n请检查文件权限，或把压缩包及其专用解压器复制到可访问的文件夹后再试。", ex);
            }
            catch (IOException ex)
            {
                throw new KbxException("无法读取压缩包（可能被其他程序占用）：\r\n" + packagePath, ex);
            }

            if (package.Length != PackageSize)
            {
                throw new KbxException(
                    "这个文件不是有效的 1KB 传奇压缩包：它的大小必须正好是 1024 字节。");
            }
            if (!BytesEqual(package, 0, PackageMagic, 0, PackageMagic.Length))
            {
                throw new KbxException("这个文件不是有效的传奇压缩包（格式标识不匹配）。");
            }
            if (package[4] != (byte)FormatVersion)
            {
                throw new KbxException("压缩包版本不受当前专用解压器支持。");
            }
            if (package[5] != (byte)CompressionDeflate)
            {
                throw new KbxException("压缩包使用的压缩格式不受当前专用解压器支持。");
            }

            byte[] iv = new byte[AesBlockSize];
            Buffer.BlockCopy(package, PackageIvOffset, iv, 0, AesBlockSize);

            byte[] encryptionKey = null;
            byte[] macKey = null;
            string workDirectory = null;

            try
            {
                DeriveKeys(package, out encryptionKey, out macKey);

                long payloadOffset;
                long cipherLength;
                string selfPath = Assembly.GetExecutingAssembly().Location;
                string plainTemp = null;

                using (FileStream self = new FileStream(
                    selfPath, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete))
                {
                    ReadPayloadFooter(self, out payloadOffset, out cipherLength);

                    byte[] storedMac = new byte[CipherMacSize];
                    self.Position = payloadOffset + cipherLength;
                    ReadExactly(self, storedMac, 0, CipherMacSize, "专用解压器的封装数据不完整。");
                    byte[] actualMac = ComputeHmacRange(self, payloadOffset, cipherLength, macKey);

                    if (!FixedTimeEquals(storedMac, actualMac))
                    {
                        throw new KbxException(MismatchMessage);
                    }

                    string packageWorkParent = Path.GetDirectoryName(packagePath);
                    workDirectory = CreateWorkDirectory("extract", packageWorkParent);
                    plainTemp = Path.Combine(workDirectory, "plain.tmp");

                    DecryptRange(self, payloadOffset, cipherLength, plainTemp, encryptionKey, iv);
                }

                ExtractionManifest manifest = ReadManifest(plainTemp);
                string packageDirectory = Path.GetDirectoryName(packagePath);
                string outputPath = null;

                try
                {
                    outputPath = GetUniqueOutputPath(packageDirectory, manifest.FileName);
                    VerifyAndWritePlaintext(plainTemp, manifest, outputPath);
                }
                catch (UnauthorizedAccessException)
                {
                    // The archive may live in a read-only/protected folder. Fall back
                    // to a normal user folder instead of failing the whole extraction.
                    string fallbackDirectory;
                    try
                    {
                        fallbackDirectory = GetDefaultOutputBase(packagePath);
                    }
                    catch (KbxException ex)
                    {
                        throw new KbxException(
                            "压缩包所在文件夹不可写，且找不到其他可写的输出文件夹：\r\n" +
                            packageDirectory, ex);
                    }

                    if (string.Equals(
                        Path.GetFullPath(fallbackDirectory),
                        Path.GetFullPath(packageDirectory),
                        StringComparison.OrdinalIgnoreCase))
                    {
                        throw new KbxException(
                            "无法在压缩包所在文件夹写入还原文件（权限不足）：\r\n" + packageDirectory +
                            "\r\n请把压缩包和专用解压器复制到“文档”或其他可写文件夹后再试。");
                    }

                    try
                    {
                        outputPath = GetUniqueOutputPath(fallbackDirectory, manifest.FileName);
                        VerifyAndWritePlaintext(plainTemp, manifest, outputPath);
                    }
                    catch (UnauthorizedAccessException ex)
                    {
                        throw new KbxException(
                            "无法写入还原文件（权限不足）。\r\n已尝试以下文件夹：\r\n" +
                            packageDirectory + "\r\n" + fallbackDirectory +
                            "\r\n请检查文件夹权限，或把压缩包与解压器复制到“文档”后再试。", ex);
                    }
                }

                return new ExtractResult
                {
                    OutputPath = outputPath,
                    FileName = manifest.FileName,
                    OriginalLength = manifest.OriginalLength
                };
            }
            catch (KbxException)
            {
                throw;
            }
            catch (CryptographicException ex)
            {
                throw new KbxException("解密失败：压缩包与解压器不匹配，或数据已损坏。", ex);
            }
            catch (InvalidDataException ex)
            {
                throw new KbxException("解压失败：封装数据已损坏。", ex);
            }
            catch (DecoderFallbackException ex)
            {
                throw new KbxException("解压失败：封装数据的文件名无效。", ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new KbxException(
                    "无法访问压缩包或目标文件夹（权限不足）。\r\n" +
                    "请把压缩包和专用解压器复制到“文档”或其他可写文件夹后再试。", ex);
            }
            catch (IOException ex)
            {
                throw new KbxException("解压过程中发生读写错误：" + ex.Message, ex);
            }
            catch (Exception ex)
            {
                throw new KbxException("解压失败：" + ex.Message, ex);
            }
            finally
            {
                Zero(encryptionKey);
                Zero(macKey);
                // On failure, VerifyAndWritePlaintext removes its own partial output file.
                TryDeleteDirectory(workDirectory);
            }
        }

        // ------------------------------------------------------------------
        // Build helpers
        // ------------------------------------------------------------------

        private static void CompressAndHash(
            string sourcePath, string compressedPath,
            out long originalLength, out byte[] originalHash)
        {
            using (FileStream input = new FileStream(
                sourcePath, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete))
            using (FileStream output = new FileStream(
                compressedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (DeflateStream deflate = new DeflateStream(output, CompressionMode.Compress))
            using (SHA256 sha = SHA256.Create())
            {
                byte[] buffer = new byte[IoBufferSize];
                long total = 0;
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    sha.TransformBlock(buffer, 0, read, null, 0);
                    deflate.Write(buffer, 0, read);
                    total += read;
                }
                sha.TransformFinalBlock(new byte[0], 0, 0);
                originalHash = sha.Hash;
                originalLength = total;
            }
        }

        private static void WritePlaintext(
            string plainPath, byte[] nameBytes, long originalLength,
            byte[] originalHash, long compressedLength, string compressedPath)
        {
            using (FileStream plain = new FileStream(
                plainPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using (BinaryWriter writer = new BinaryWriter(plain, Utf8NoBom, true))
                {
                    writer.Write(ManifestMagic);
                    writer.Write((byte)FormatVersion);
                    writer.Write((byte)CompressionDeflate);
                    writer.Write((ushort)0);
                    writer.Write(originalLength);
                    writer.Write(nameBytes.Length);
                    writer.Write(compressedLength);
                    writer.Write(originalHash);
                    writer.Write(nameBytes);
                    writer.Flush();
                }

                using (FileStream compressed = new FileStream(
                    compressedPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    CopyStream(compressed, plain);
                }
            }
        }

        private static void DeriveKeys(byte[] package, out byte[] encryptionKey, out byte[] macKey)
        {
            byte[] root;
            using (SHA256 sha = SHA256.Create())
            {
                root = sha.ComputeHash(package);
            }

            try
            {
                encryptionKey = HashWithLabel(root, "KBX-ENC-v1");
                macKey = HashWithLabel(root, "KBX-MAC-v1");
            }
            finally
            {
                Zero(root);
            }
        }

        private static byte[] HashWithLabel(byte[] root, string label)
        {
            byte[] labelBytes = Encoding.ASCII.GetBytes(label);
            byte[] material = new byte[root.Length + labelBytes.Length];
            try
            {
                Buffer.BlockCopy(root, 0, material, 0, root.Length);
                Buffer.BlockCopy(labelBytes, 0, material, root.Length, labelBytes.Length);
                using (SHA256 sha = SHA256.Create())
                {
                    return sha.ComputeHash(material);
                }
            }
            finally
            {
                Zero(material);
            }
        }

        private static void EncryptFile(
            string plainPath, string cipherPath, byte[] encryptionKey, byte[] iv)
        {
            using (FileStream plain = new FileStream(
                plainPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (FileStream cipher = new FileStream(
                cipherPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (Aes aes = Aes.Create())
            {
                aes.KeySize = 256;
                aes.BlockSize = 128;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = encryptionKey;
                aes.IV = iv;

                using (ICryptoTransform encryptor = aes.CreateEncryptor())
                using (CryptoStream crypto = new CryptoStream(cipher, encryptor, CryptoStreamMode.Write))
                {
                    CopyStream(plain, crypto);
                    crypto.FlushFinalBlock();
                }
            }
        }

        private static byte[] ComputeHmacFile(string path, byte[] macKey)
        {
            using (HMACSHA256 hmac = new HMACSHA256(macKey))
            using (FileStream stream = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                byte[] buffer = new byte[IoBufferSize];
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    hmac.TransformBlock(buffer, 0, read, null, 0);
                }
                hmac.TransformFinalBlock(new byte[0], 0, 0);
                return hmac.Hash;
            }
        }

        private static void BuildExtractor(
            string destinationPath, string cipherPath, long cipherLength, byte[] mac)
        {
            Assembly assembly = Assembly.GetExecutingAssembly();
            using (Stream template = assembly.GetManifestResourceStream(TemplateResourceName))
            {
                if (template == null)
                {
                    throw new KbxException(
                        "“传奇无损压缩器”内部缺少“专用解压器”模板，无法生成输出文件。\r\n请重新获取完整、未损坏的程序。");
                }

                using (FileStream output = new FileStream(
                    destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    // Appending data to the end of a .NET PE file leaves it a valid executable.
                    CopyStream(template, output);
                    long payloadOffset = output.Position;

                    using (FileStream cipher = new FileStream(
                        cipherPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        CopyStream(cipher, output);
                    }

                    output.Write(mac, 0, mac.Length);

                    using (BinaryWriter writer = new BinaryWriter(output, Encoding.ASCII, true))
                    {
                        writer.Write(payloadOffset);
                        writer.Write(cipherLength);
                        writer.Write((int)FormatVersion);
                        writer.Write(FooterMagic);
                        writer.Flush();
                    }
                }
            }
        }

        // ------------------------------------------------------------------
        // Extract helpers
        // ------------------------------------------------------------------

        private sealed class ExtractionManifest
        {
            public string FileName;
            public long OriginalLength;
            public long CompressedLength;
            public byte[] OriginalHash;
            public long DataOffset;
        }

        private static void ReadPayloadFooter(FileStream self, out long payloadOffset, out long cipherLength)
        {
            long length = self.Length;
            if (length < FooterSize)
            {
                throw new KbxException(NotDedicatedMessage);
            }

            self.Position = length - FooterSize;
            byte[] footer = new byte[FooterSize];
            ReadExactly(self, footer, 0, FooterSize, NotDedicatedMessage);

            if (!BytesEqual(footer, FooterSize - FooterMagic.Length, FooterMagic, 0, FooterMagic.Length))
            {
                throw new KbxException(NotDedicatedMessage);
            }

            long offset = BitConverter.ToInt64(footer, 0);
            long cipher = BitConverter.ToInt64(footer, 8);
            int version = BitConverter.ToInt32(footer, 16);

            if (version != FormatVersion
                || offset <= 0
                || cipher < AesBlockSize
                || cipher % AesBlockSize != 0
                || offset > length - FooterSize - CipherMacSize - cipher
                || offset + cipher + CipherMacSize + FooterSize != length)
            {
                throw new KbxException("专用解压器的封装数据已损坏或不完整。");
            }

            payloadOffset = offset;
            cipherLength = cipher;
        }

        private static byte[] ComputeHmacRange(
            FileStream stream, long offset, long length, byte[] macKey)
        {
            using (HMACSHA256 hmac = new HMACSHA256(macKey))
            {
                stream.Position = offset;
                byte[] buffer = new byte[IoBufferSize];
                long remaining = length;
                while (remaining > 0)
                {
                    int wanted = (int)Math.Min(buffer.Length, remaining);
                    int read = stream.Read(buffer, 0, wanted);
                    if (read <= 0)
                    {
                        throw new KbxException("专用解压器的封装数据不完整。");
                    }
                    hmac.TransformBlock(buffer, 0, read, null, 0);
                    remaining -= read;
                }
                hmac.TransformFinalBlock(new byte[0], 0, 0);
                return hmac.Hash;
            }
        }

        private static void DecryptRange(
            FileStream self, long offset, long length, string plainPath,
            byte[] encryptionKey, byte[] iv)
        {
            using (FileStream plain = new FileStream(
                plainPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (Aes aes = Aes.Create())
            {
                aes.KeySize = 256;
                aes.BlockSize = 128;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = encryptionKey;
                aes.IV = iv;

                using (ICryptoTransform decryptor = aes.CreateDecryptor())
                {
                    self.Position = offset;
                    byte[] buffer = new byte[IoBufferSize];
                    long remaining = length;

                    while (remaining > 0)
                    {
                        int wanted = (int)Math.Min(buffer.Length, remaining);
                        int read = self.Read(buffer, 0, wanted);
                        if (read <= 0)
                        {
                            throw new KbxException("专用解压器的封装数据不完整。");
                        }
                        remaining -= read;

                        byte[] decoded = new byte[read + AesBlockSize];
                        int written = decryptor.TransformBlock(buffer, 0, read, decoded, 0);
                        if (written > 0)
                        {
                            plain.Write(decoded, 0, written);
                        }
                    }

                    byte[] final = decryptor.TransformFinalBlock(new byte[0], 0, 0);
                    if (final.Length > 0)
                    {
                        plain.Write(final, 0, final.Length);
                    }
                }
            }
        }

        private static ExtractionManifest ReadManifest(string plainPath)
        {
            using (FileStream stream = new FileStream(
                plainPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8, true))
            {
                if (stream.Length < ManifestHeaderSize)
                {
                    throw new KbxException("解压失败：封装数据已损坏（清单不完整）。");
                }

                byte[] magic = reader.ReadBytes(4);
                if (!BytesEqual(magic, 0, ManifestMagic, 0, ManifestMagic.Length))
                {
                    throw new KbxException("解压失败：封装数据已损坏（清单标识错误）。");
                }

                byte version = reader.ReadByte();
                byte flags = reader.ReadByte();
                reader.ReadUInt16(); // reserved

                if (version != (byte)FormatVersion || flags != (byte)CompressionDeflate)
                {
                    throw new KbxException("解压失败：封装数据使用了不受支持的格式。");
                }

                long originalLength = reader.ReadInt64();
                int nameLength = reader.ReadInt32();
                long compressedLength = reader.ReadInt64();
                byte[] originalHash = reader.ReadBytes(32);

                // An empty original file produces an empty Deflate stream on
                // .NET Framework, so a zero compressed length is valid only then.
                if (originalLength < 0
                    || compressedLength < 0
                    || (compressedLength == 0 && originalLength != 0)
                    || nameLength <= 0
                    || nameLength > MaxNameBytes
                    || originalHash.Length != 32)
                {
                    throw new KbxException("解压失败：封装数据已损坏（清单字段无效）。");
                }

                byte[] nameBytes = reader.ReadBytes(nameLength);
                if (nameBytes.Length != nameLength)
                {
                    throw new KbxException("解压失败：封装数据已损坏（文件名不完整）。");
                }

                string rawName = StrictUtf8.GetString(nameBytes);
                string safeName = SanitizeFileName(rawName);
                long dataOffset = ManifestHeaderSize + (long)nameLength;

                if (dataOffset + compressedLength != stream.Length)
                {
                    throw new KbxException("解压失败：封装数据已损坏（数据长度不符）。");
                }

                return new ExtractionManifest
                {
                    FileName = safeName,
                    OriginalLength = originalLength,
                    CompressedLength = compressedLength,
                    OriginalHash = originalHash,
                    DataOffset = dataOffset
                };
            }
        }

        private static void VerifyAndWritePlaintext(
            string plainPath, ExtractionManifest manifest, string outputPath)
        {
            bool outputCreated = false;
            try
            {
                using (FileStream output = new FileStream(
                    outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (SHA256 sha = SHA256.Create())
                {
                    outputCreated = true;
                    long total = 0;

                    if (manifest.CompressedLength > 0)
                    {
                        using (FileStream plain = new FileStream(
                            plainPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                        {
                            plain.Position = manifest.DataOffset;

                            using (DeflateStream deflate = new DeflateStream(
                                plain, CompressionMode.Decompress, true))
                            {
                                byte[] buffer = new byte[IoBufferSize];
                                int read;
                                while ((read = deflate.Read(buffer, 0, buffer.Length)) > 0)
                                {
                                    total += read;
                                    if (total > manifest.OriginalLength)
                                    {
                                        throw new KbxException(
                                            "解压失败：还原出的数据超出预期大小，封装数据可能已损坏。");
                                    }
                                    sha.TransformBlock(buffer, 0, read, null, 0);
                                    output.Write(buffer, 0, read);
                                }
                            }
                        }
                    }

                    sha.TransformFinalBlock(new byte[0], 0, 0);

                    if (total != manifest.OriginalLength
                        || !FixedTimeEquals(sha.Hash, manifest.OriginalHash))
                    {
                        throw new KbxException("解压失败：还原出的文件校验失败，封装数据可能已损坏。");
                    }
                }
            }
            catch
            {
                if (outputCreated)
                {
                    TryDeleteFile(outputPath);
                }
                throw;
            }
        }

        // ------------------------------------------------------------------
        // General helpers
        // ------------------------------------------------------------------

        private static string CreateWorkDirectory(string kind, string fallbackParent)
        {
            List<string> attempted = new List<string>();
            string created;

            // Try the system temp folder and the archive/output folder first.
            // This avoids probing or creating user folders unless both fail.
            List<string> primaryRoots = new List<string>();
            try
            {
                primaryRoots.Add(Path.GetTempPath());
            }
            catch
            {
                // Continue with the other candidates.
            }
            if (!string.IsNullOrWhiteSpace(fallbackParent))
            {
                primaryRoots.Add(fallbackParent);
            }

            for (int i = 0; i < primaryRoots.Count; i++)
            {
                if (TryCreateWorkDirectory(primaryRoots[i], kind, attempted, out created))
                {
                    return created;
                }
            }

            // Also consider the same writable user folder that the UI uses.
            // This matters when the system temp folder and the archive folder
            // are both protected/read-only.
            try
            {
                string safeBase = GetDefaultOutputBase(fallbackParent);
                if (TryCreateWorkDirectory(safeBase, kind, attempted, out created))
                {
                    return created;
                }
            }
            catch
            {
                // Continue with the remaining candidates.
            }

            List<string> secondaryRoots = new List<string>();
            AddCandidate(secondaryRoots, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                BrandName + "\\Temp");
            AddCandidate(secondaryRoots, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                OutputBaseFolderName);
            AddCandidate(secondaryRoots, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                OutputBaseFolderName);
            AddCandidate(secondaryRoots, AppDomain.CurrentDomain.BaseDirectory, BrandName + "\\Temp");

            for (int i = 0; i < secondaryRoots.Count; i++)
            {
                if (TryCreateWorkDirectory(secondaryRoots[i], kind, attempted, out created))
                {
                    return created;
                }
            }

            throw new KbxException(
                "无法创建临时工作文件夹。已尝试以下位置：\r\n" +
                string.Join("\r\n", attempted.ToArray()) +
                "\r\n请检查这些文件夹的写入权限，或在界面中更改输出位置。");
        }

        private static bool TryCreateWorkDirectory(
            string root, string kind, List<string> attempted, out string createdPath)
        {
            createdPath = null;
            if (string.IsNullOrWhiteSpace(root))
            {
                return false;
            }

            string candidate = null;
            try
            {
                candidate = Path.Combine(
                    root, ".legend-" + kind + "-" + Guid.NewGuid().ToString("N").Substring(0, 12));
                Directory.CreateDirectory(root);
                Directory.CreateDirectory(candidate);
                createdPath = candidate;
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                attempted.Add(candidate ?? root);
            }
            catch (IOException)
            {
                attempted.Add(candidate ?? root);
            }
            catch (ArgumentException)
            {
                attempted.Add(candidate ?? root);
            }
            return false;
        }

        private static void AddCandidate(List<string> candidates, string baseDirectory, string child)
        {
            if (string.IsNullOrWhiteSpace(baseDirectory))
            {
                return;
            }

            try
            {
                string candidate = string.IsNullOrWhiteSpace(child)
                    ? Path.GetFullPath(baseDirectory)
                    : Path.GetFullPath(Path.Combine(baseDirectory, child));

                for (int i = 0; i < candidates.Count; i++)
                {
                    if (string.Equals(candidates[i], candidate, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }
                }
                candidates.Add(candidate);
            }
            catch
            {
                // Ignore malformed candidate paths.
            }
        }

        private static string GetSourceStem(string fullPath)
        {
            string stem = Path.GetFileNameWithoutExtension(fullPath);
            if (string.IsNullOrWhiteSpace(stem))
            {
                stem = Path.GetFileName(fullPath);
            }
            if (string.IsNullOrWhiteSpace(stem))
            {
                stem = "文件";
            }
            return stem;
        }

        /// <summary>
        /// Creates the destination with FileMode.CreateNew so an existing file is
        /// never overwritten and never accidentally cleaned up by a failed build.
        /// </summary>
        private static void CopyFileNew(string sourcePath, string destinationPath)
        {
            bool created = false;
            try
            {
                using (FileStream source = new FileStream(
                    sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (FileStream destination = new FileStream(
                    destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    CopyStream(source, destination);
                }
            }
            catch
            {
                if (created)
                {
                    TryDeleteFile(destinationPath);
                }
                throw;
            }
        }

        private static string SanitizeFileName(string rawName)
        {
            string name = rawName ?? string.Empty;

            // Treat the manifest name as a leaf name only.
            try
            {
                name = Path.GetFileName(name);
            }
            catch
            {
                // Fall through to the invalid-character replacement below.
            }

            name = name.Replace('\0', ' ');

            char[] invalid = Path.GetInvalidFileNameChars();
            for (int i = 0; i < name.Length; i++)
            {
                if (Array.IndexOf(invalid, name[i]) >= 0)
                {
                    name = name.Replace(name[i], '_');
                }
            }

            name = name.TrimEnd(' ', '.');

            if (name.Length == 0 || name == "." || name == "..")
            {
                name = "还原的文件";
            }

            // Leave room for Windows' 255-character component limit.
            if (name.Length > 180)
            {
                string extension = Path.GetExtension(name);
                if (extension.Length > 24)
                {
                    extension = string.Empty;
                }
                string baseName = Path.GetFileNameWithoutExtension(name);
                int allowed = 180 - extension.Length;
                if (allowed < 1)
                {
                    allowed = 1;
                }
                if (baseName.Length > allowed)
                {
                    baseName = baseName.Substring(0, allowed);
                }
                name = baseName + extension;
            }

            // Reserved DOS device names cannot be created as normal files.
            string deviceCheck = Path.GetFileNameWithoutExtension(name).Trim();
            string[] reserved =
            {
                "CON", "PRN", "AUX", "NUL",
                "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
                "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
            };
            if (Array.IndexOf(reserved, deviceCheck.ToUpperInvariant()) >= 0)
            {
                name = "_" + name;
            }

            return name;
        }

        private static string GetUniqueOutputPath(string directory, string fileName)
        {
            string candidate = Path.Combine(directory, fileName);
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
            {
                return candidate;
            }

            string stem = Path.GetFileNameWithoutExtension(fileName);
            string extension = Path.GetExtension(fileName);
            if (string.IsNullOrEmpty(stem))
            {
                stem = fileName;
                extension = string.Empty;
            }

            int index = 1;
            while (true)
            {
                string numbered = stem + " (" + index.ToString() + ")" + extension;
                candidate = Path.Combine(directory, numbered);
                if (!File.Exists(candidate) && !Directory.Exists(candidate))
                {
                    return candidate;
                }
                index++;
            }
        }

        private static void CopyStream(Stream source, Stream destination)
        {
            byte[] buffer = new byte[IoBufferSize];
            int read;
            while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
            {
                destination.Write(buffer, 0, read);
            }
        }

        private static void ReadExactly(Stream stream, byte[] buffer, int offset, int count, string errorMessage)
        {
            int total = 0;
            while (total < count)
            {
                int read = stream.Read(buffer, offset + total, count - total);
                if (read <= 0)
                {
                    throw new KbxException(errorMessage);
                }
                total += read;
            }
        }

        private static bool BytesEqual(byte[] a, int aOffset, byte[] b, int bOffset, int count)
        {
            if (a == null || b == null
                || aOffset < 0 || bOffset < 0
                || aOffset + count > a.Length || bOffset + count > b.Length)
            {
                return false;
            }

            for (int i = 0; i < count; i++)
            {
                if (a[aOffset + i] != b[bOffset + i])
                {
                    return false;
                }
            }
            return true;
        }

        private static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length)
            {
                return false;
            }

            int difference = 0;
            for (int i = 0; i < a.Length; i++)
            {
                difference |= a[i] ^ b[i];
            }
            return difference == 0;
        }

        private static void Zero(byte[] data)
        {
            if (data != null)
            {
                Array.Clear(data, 0, data.Length);
            }
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // Best-effort cleanup only.
            }
        }

        private static void TryDeleteDirectory(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                }
            }
            catch
            {
                // Best-effort cleanup only.
            }
        }

        private static void TryDeleteEmptyDirectory(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path)
                    && Directory.Exists(path)
                    && Directory.GetFileSystemEntries(path).Length == 0)
                {
                    Directory.Delete(path, false);
                }
            }
            catch
            {
                // Best-effort cleanup only.
            }
        }
    }
}
