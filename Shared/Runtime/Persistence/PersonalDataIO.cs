using Microsoft.Win32.SafeHandles;
using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Shared
{
    internal sealed class PersonalDataSizeException : IOException
    {
        internal PersonalDataSizeException(string path) : base("Personal data file is too large: " + path) { FilePath = path; }
        internal string FilePath { get; }
    }

    // FileStream is constructed from an already-open Unicode handle on Windows. In particular,
    // Unity/Mono never has to reinterpret an extended path through its legacy path implementation.
    internal static class PersonalDataIO
    {
        internal static readonly bool IsWindows = Environment.OSVersion.Platform == PlatformID.Win32NT;
        internal static Action<string, string> TestBeforeOperation { get; set; }
        private const uint ReadAccess = 0x80000000, WriteAccess = 0x40000000, DeleteAccess = 0x10000;

        internal static string Normalize(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("An absolute data path is required.", nameof(path));
            if (path.IndexOf('\0') >= 0) throw new ArgumentException("Invalid path.", nameof(path));
            if (!System.IO.Path.IsPathRooted(path)) throw new ArgumentException("An absolute data path is required.", nameof(path));
            if (!IsWindows) return System.IO.Path.GetFullPath(path);
            path = path.Replace('/', '\\');
            if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) path = @"\\" + path.Substring(8);
            else if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) path = path.Substring(4);
            var buffer = new StringBuilder(32768);
            uint length = GetFullPathNameW(path, (uint)buffer.Capacity, buffer, IntPtr.Zero);
            if (length == 0 || length >= buffer.Capacity) throw Error("normalize", path);
            return buffer.ToString();
        }

        internal static string Extended(string path)
        {
            if (!IsWindows) return path;
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path;
            return path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path.Substring(2) : @"\\?\" + path;
        }

        // Cache reads must use the same path handling as publication. Missing caches are normal.
        internal static string[] ReadCacheLines(string path)
        {
            try { return RuntimeFiles.ReadAllLines(path); }
            catch (FileNotFoundException) { return Array.Empty<string>(); }
            catch (DirectoryNotFoundException) { return Array.Empty<string>(); }
        }

        internal static byte[] ReadOptional(string path, long maximumBytes)
        {
            Before("read", path);
            try
            {
                using (FileStream stream = Open(path, false, false))
                {
                    long length = stream.Length;
                    if (length > maximumBytes || length > int.MaxValue) throw new PersonalDataSizeException(path);
                    var bytes = new byte[(int)length];
                    int offset = 0;
                    while (offset < bytes.Length)
                    {
                        int read = stream.Read(bytes, offset, bytes.Length - offset);
                        if (read == 0) throw new IOException("Personal data changed while reading: " + path);
                        offset += read;
                    }
                    if (stream.ReadByte() != -1) throw new IOException("Personal data changed while reading: " + path);
                    return bytes;
                }
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        internal static FileStream Open(string path, bool write, bool createNew, bool forDeletion = false,
            FileShare share = FileShare.Read, FileMode mode = FileMode.Open)
        {
            if (!IsWindows)
                return new FileStream(path, createNew ? FileMode.CreateNew : mode,
                    write ? FileAccess.Write : FileAccess.Read, share);
            SafeFileHandle handle = CreateFileW(Extended(path), (write ? WriteAccess : ReadAccess) | (forDeletion ? DeleteAccess : 0),
                (uint)share, IntPtr.Zero, createNew ? 1u : (uint)mode, 0x80, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                int code = Marshal.GetLastWin32Error();
                handle.Dispose();
                if (code == 2) throw new FileNotFoundException("Personal data file was not found.", path);
                if (code == 3) throw new DirectoryNotFoundException("Personal data directory was not found: " + path);
                throw Error("open", path, code);
            }
            try { return new OwnedFileStream(handle, write ? FileAccess.Write : FileAccess.Read); }
            catch { handle.Dispose(); throw; }
        }

        internal static void EnsureDirectory(string path)
        {
            if (!IsWindows) { Directory.CreateDirectory(path); return; }
            if (CreateDirectoryW(Extended(path), IntPtr.Zero)) return;
            int code = Marshal.GetLastWin32Error();
            if (code == 183)
            {
                uint attributes = GetFileAttributesW(Extended(path));
                if (attributes != uint.MaxValue && (attributes & 0x10) != 0) return;
                throw Error("create directory", path, code);
            }
            if (code == 3)
            {
                string parent = Parent(path);
                if (!string.IsNullOrEmpty(parent) && parent != path)
                {
                    EnsureDirectory(parent);
                    if (CreateDirectoryW(Extended(path), IntPtr.Zero)) return;
                    code = Marshal.GetLastWin32Error();
                    uint attributes = GetFileAttributesW(Extended(path));
                    if (code == 183 && attributes != uint.MaxValue && (attributes & 0x10) != 0) return;
                }
            }
            throw Error("create directory", path, code);
        }

        internal static void Publish(string path, byte[] bytes, bool replace)
        {
            string parent = Parent(path);
            EnsureDirectory(parent);
            string temporary = parent + System.IO.Path.DirectorySeparatorChar + "p-" + Guid.NewGuid().ToString("N").Substring(0, 12) + ".tmp";
            try
            {
                Before("write", path);
                using (FileStream stream = Open(temporary, true, true)) { stream.Write(bytes, 0, bytes.Length); stream.Flush(true); }
                byte[] verified = ReadOptional(temporary, bytes.LongLength);
                if (!Equal(bytes, verified)) throw new IOException("Personal data temporary-file verification failed: " + path);
                Before("publish", path);
                if (IsWindows)
                {
                    if (!MoveFileExW(Extended(temporary), Extended(path), 8u | (replace ? 1u : 0u))) throw Error("publish", path);
                }
                else if (replace && File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
                Before("verify", path);
                if (!Equal(bytes, ReadOptional(path, bytes.LongLength))) throw new IOException("Personal data publication verification failed: " + path);
            }
            finally { try { Delete(temporary); } catch { } }
        }

        internal static void Delete(string path)
        {
            Before("delete", path);
            if (!IsWindows) { File.Delete(path); return; }
            if (!DeleteFileW(Extended(path)))
            {
                int code = Marshal.GetLastWin32Error();
                if (code != 2 && code != 3) throw Error("delete", path, code);
            }
        }

        internal static void Move(string source, string destination, bool replace)
        {
            Before("rename", destination);
            if (IsWindows)
            {
                if (!MoveFileExW(Extended(source), Extended(destination), 8u | (replace ? 1u : 0u))) throw Error("rename", destination);
            }
            else if (replace && File.Exists(destination)) File.Replace(source, destination, null);
            else File.Move(source, destination);
        }

        // The hash and deletion use the SAME source handle, opened without write/delete sharing.
        // An old mod cannot replace the verified source between the comparison and the delete.
        internal static bool DeleteUnchanged(string path, string expectedHash, long maximumBytes, string targetPath)
        {
            Before("cleanup", path);
            try
            {
                // A junction can make distinct names refer to one file. The target
                // handle denies delete sharing before the source's DELETE open.
                using (FileStream target = IsWindows ? ProtectExistingTarget(targetPath) : null)
                using (FileStream stream = Open(path, false, false, true))
                {
                    if (stream.Length > maximumBytes) return false;
                    string hash;
                    using (SHA256 sha = SHA256.Create()) hash = Hex(sha.ComputeHash(stream));
                    if (!string.Equals(hash, expectedHash, StringComparison.Ordinal)) return false;
                    if (IsWindows)
                    {
                        int delete = 1;
                        if (!SetFileInformationByHandle(stream.SafeFileHandle, 4, ref delete, 4)) throw Error("cleanup", path);
                    }
                    else File.Delete(path);
                    return true;
                }
            }
            catch (FileNotFoundException) { return true; }
            catch (DirectoryNotFoundException) { return true; }
        }

        private static FileStream ProtectExistingTarget(string path)
        {
            try { return Open(path, false, false); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        internal static string Hash(byte[] bytes) { using (SHA256 sha = SHA256.Create()) return Hex(sha.ComputeHash(bytes)); }
        private static string Parent(string path)
        {
            int separator = path.LastIndexOf(IsWindows ? '\\' : '/');
            if (separator < 0) throw new ArgumentException("An absolute parent directory is required.", nameof(path));
            if (IsWindows && separator == 2 && path[1] == ':') return path.Substring(0, 3);
            return separator == 0 ? path.Substring(0, 1) : path.Substring(0, separator);
        }
        internal static string Hex(byte[] bytes) => BitConverter.ToString(bytes).Replace("-", string.Empty);
        internal static bool Equal(byte[] left, byte[] right)
        {
            if (left == null || right == null || left.Length != right.Length) return left == right;
            for (int index = 0; index < left.Length; index++) if (left[index] != right[index]) return false;
            return true;
        }
        private static void Before(string operation, string path) => TestBeforeOperation?.Invoke(operation, path);
        private static IOException Error(string operation, string path, int code = 0)
        {
            if (code == 0) code = Marshal.GetLastWin32Error();
            return new IOException("Personal data " + operation + " failed (" + code + "): " + path, new Win32Exception(code));
        }

        // Unity's Mono borrows the supplied SafeFileHandle instead of closing it with FileStream.
        // Explicit ownership is necessary before verifying/renaming a freshly written temporary file.
        private sealed class OwnedFileStream : FileStream
        {
            private readonly SafeFileHandle owned;
            internal OwnedFileStream(SafeFileHandle handle, FileAccess access) : base(handle, access, 4096, false) { owned = handle; }
            protected override void Dispose(bool disposing)
            {
                try { base.Dispose(disposing); }
                finally { if (disposing) owned.Dispose(); }
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern bool CreateDirectoryW(string path, IntPtr security);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern uint GetFileAttributesW(string path);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern uint GetFullPathNameW(string path, uint size, StringBuilder buffer, IntPtr filePart);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool MoveFileExW(string source, string destination, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool DeleteFileW(string path);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int kind, ref int information, int size);
    }

    // FileStream(path) can fail on Unity Mono even if Directory.CreateDirectory(path)
    // and File.Exists(path) succeeded. Keep ordinary paths on the framework implementation.
    internal static class RuntimeFiles
    {
        internal static bool Long(string path) => PersonalDataIO.IsWindows &&
            !string.IsNullOrEmpty(path) && (path.Length >= 248 || !Path.IsPathRooted(path) ||
            path.StartsWith(@"\\?\", StringComparison.Ordinal));

        internal static string FullPath(string path)
        {
            if (!Long(path)) return Path.GetFullPath(path);
            return PersonalDataIO.Normalize(Path.IsPathRooted(path) ? path : Path.Combine(Environment.CurrentDirectory, path));
        }

        internal static string NativePath(string path) => Long(path) ? PersonalDataIO.Extended(FullPath(path)) : path;

        internal static FileStream OpenRead(string path, FileShare share = FileShare.Read)
        {
            return Long(path) ? PersonalDataIO.Open(FullPath(path), false, false, share: share)
                : new FileStream(path, FileMode.Open, FileAccess.Read, share);
        }

        internal static byte[] ReadAllBytes(string path)
        {
            if (!Long(path)) return File.ReadAllBytes(path);
            using (var stream = OpenRead(path))
            using (var reader = new BinaryReader(stream))
            {
                int count = checked((int)stream.Length);
                var result = reader.ReadBytes(count);
                if (result.Length != count) throw new EndOfStreamException(path);
                return result;
            }
        }

        internal static string ReadAllText(string path, Encoding encoding = null)
        {
            using (var reader = new StreamReader(OpenRead(path), encoding ?? Encoding.UTF8))
                return reader.ReadToEnd();
        }

        internal static System.Collections.Generic.IEnumerable<string> ReadLines(string path)
        {
            using (var reader = new StreamReader(OpenRead(path)))
            {
                string line;
                while ((line = reader.ReadLine()) != null) yield return line;
            }
        }

        internal static string[] ReadAllLines(string path) => new System.Collections.Generic.List<string>(ReadLines(path)).ToArray();

        private static FileStream WriteStream(string path, bool append)
        {
            if (!Long(path)) return new FileStream(path, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read);
            var stream = PersonalDataIO.Open(FullPath(path), true, false, mode: append ? FileMode.OpenOrCreate : FileMode.Create);
            try
            {
                if (append) stream.Seek(0, SeekOrigin.End);
                return stream;
            }
            catch { stream.Dispose(); throw; }
        }

        internal static void WriteAllBytes(string path, byte[] bytes)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            using (var output = WriteStream(path, false)) output.Write(bytes, 0, bytes.Length);
        }

        internal static void WriteAllText(string path, string text, Encoding encoding)
        {
            using (var writer = new StreamWriter(WriteStream(path, false), encoding)) writer.Write(text);
        }

        internal static void AppendAllText(string path, string text)
        {
            using (var writer = new StreamWriter(WriteStream(path, true), new UTF8Encoding(false))) writer.Write(text);
        }

        internal static void Delete(string path)
        {
            if (Long(path)) PersonalDataIO.Delete(FullPath(path));
            else File.Delete(path);
        }

        internal static void CreateDirectory(string path)
        {
            if (Long(path)) PersonalDataIO.EnsureDirectory(FullPath(path));
            else Directory.CreateDirectory(path);
        }

        private static System.Collections.Generic.IEnumerable<string> StageRoots(string parent)
        {
            // Do not consult TEMP for a normal save. On some legacy runtimes even
            // resolving a redirected TEMP can throw before another root is tried.
            if (parent != null) yield return parent;
            string temp = null;
            try { temp = Path.GetTempPath(); }
            catch (IOException) { }
            catch (ArgumentException) { }
            if (!string.IsNullOrEmpty(temp)) yield return temp;
            yield return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        // A game save or a BepInEx legacy config reader takes a plain filename. Never
        // pass an extended path through that boundary. Reserve a fresh directory first.
        internal static string CreateStage(string parent, string name, out bool relocated)
        {
            if (Path.GetFileName(name) != name || string.IsNullOrEmpty(name) || name == "." || name == "..")
                throw new ArgumentException("Expected a single filename.", nameof(name));
            if (parent != null) CreateDirectory(parent);
            relocated = parent == null;
            foreach (string candidate in StageRoots(parent))
            {
                if (string.IsNullOrEmpty(candidate)) continue;
                if (PersonalDataIO.IsWindows && candidate.Length >= 248)
                {
                    relocated = true;
                    continue;
                }
                string stage = Path.Combine(FullPath(candidate), "s-" + Guid.NewGuid().ToString("N").Substring(0, 16));
                if (!PersonalDataIO.IsWindows) { Directory.CreateDirectory(stage); return stage; }
                if (Path.Combine(stage, name).Length < 248 &&
                    PersonalDataIO.CreateDirectoryW(PersonalDataIO.Extended(stage), IntPtr.Zero)) return stage;
                relocated = true;
            }
            throw new IOException("No writable short staging directory for " + name);
        }

        // For path-only metadata and legacy config readers. The callback must
        // finish reading before it returns. Never load executable code from this copy.
        internal static T ReadViaShortPath<T>(string source, Func<string, T> read)
        {
            if (!Long(source)) return read(source);
            string name = source.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? "file.dll" : "file.cfg";
            string directory = CreateStage(null, name, out _);
            string path = Path.Combine(directory, name);
            try
            {
                using (var input = OpenRead(source))
                using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write)) input.CopyTo(output);
                return read(path);
            }
            finally
            {
                Delete(path);
                DeleteDirectory(directory);
            }
        }

        internal static void PublishSave(string temporary, string destination, bool relocated = false)
        {
            // A short staging directory may be on another volume. Copy back to a
            // unique sibling before replacing the old save, never over the old save.
            if (relocated)
            {
                string target = FullPath(destination);
                string sibling = Path.Combine(Path.GetDirectoryName(target), "s-" + Guid.NewGuid().ToString("N") + ".tmp");
                bool created = false;
                try
                {
                    using (var input = OpenRead(temporary))
                    using (var output = PersonalDataIO.Open(sibling, true, true))
                    {
                        created = true;
                        input.CopyTo(output);
                        output.Flush(true);
                        if (output.Length != input.Length) throw new IOException("Incomplete staged save.");
                    }
                    PersonalDataIO.Move(sibling, target, true);
                    created = false;
                }
                finally { if (created) PersonalDataIO.Delete(sibling); }
            }
            else if (Long(temporary) || Long(destination)) PersonalDataIO.Move(FullPath(temporary), FullPath(destination), true);
            else if (File.Exists(destination)) File.Replace(temporary, destination, null);
            else File.Move(temporary, destination);
        }

        // A relocated save leaves a copy behind. A reader may still deny deletion
        // after publication. Cleanup must not change the result of the save attempt.
        internal static void CleanupSaveStage(string temporary, string staging, Action<string> warn)
        {
            try
            {
                Delete(temporary);
                DeleteDirectory(staging);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                warn("Autosave staging cleanup failed in " + staging + ": " + error.Message);
            }
        }

        internal sealed class Metadata
        {
            internal readonly bool Exists;
            internal readonly DateTime LastWriteTimeUtc;
            internal readonly FileAttributes Attributes;
            private readonly long length;
            private readonly string path;
            internal long Length => Exists ? length : throw new FileNotFoundException("File not found.", path);

            internal Metadata(string path)
            {
                this.path = path;
                if (!Long(path))
                {
                    var file = new FileInfo(path);
                    if (!file.Exists) return;
                    Attributes = file.Attributes;
                    LastWriteTimeUtc = file.LastWriteTimeUtc;
                    length = file.Length;
                }
                else
                {
                    if (!TryStat(path, out NativeData data) || (data.Attributes & FileAttributes.Directory) != 0) return;
                    Attributes = data.Attributes;
                    LastWriteTimeUtc = DateTime.FromFileTimeUtc(((long)data.WrittenHigh << 32) | data.WrittenLow);
                    length = ((long)data.LengthHigh << 32) | data.LengthLow;
                }
                Exists = true;
            }
        }

        internal static bool Exists(string path) => IsPresent(path, false);
        internal static bool DirectoryExists(string path) => IsPresent(path, true);
        private static bool IsPresent(string path, bool directory)
        {
            try
            {
                if (!Long(path)) return directory ? Directory.Exists(path) : File.Exists(path);
                return TryStat(path, out NativeData data) && ((data.Attributes & FileAttributes.Directory) != 0) == directory;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (ArgumentException) { return false; }
        }

        internal static FileAttributes GetAttributes(string path)
        {
            if (!Long(path)) return File.GetAttributes(path);
            if (!TryStat(path, out NativeData data)) throw new FileNotFoundException("File not found.", path);
            return data.Attributes;
        }

        private static bool TryStat(string path, out NativeData data)
        {
            if (GetFileAttributesExW(NativePath(path), 0, out data)) return true;
            int error = Marshal.GetLastWin32Error();
            if (error == 2 || error == 3) return false;
            throw new IOException("Cannot read attributes: " + path, new Win32Exception(error));
        }

        // Even a short search root can contain long paths. Return ordinary, unprefixed
        // names to callers for comparison with game paths and validation against trusted roots.
        internal static string[] GetFiles(string directory, string pattern, SearchOption option = SearchOption.TopDirectoryOnly)
        {
            if (!PersonalDataIO.IsWindows) return Directory.GetFiles(directory, pattern, option);
            var files = new System.Collections.Generic.List<string>();
            CollectFiles(FullPath(directory), pattern, option, files);
            return files.ToArray();
        }

        private static void CollectFiles(string directory, string pattern, SearchOption option, System.Collections.Generic.List<string> files)
        {
            files.AddRange(Entries(directory, pattern, false));
            if (option != SearchOption.AllDirectories) return;
            foreach (string child in GetDirectories(directory))
                if ((GetAttributes(child) & FileAttributes.ReparsePoint) == 0)
                    CollectFiles(child, pattern, option, files);
        }

        internal static string[] GetDirectories(string directory) => PersonalDataIO.IsWindows
            ? Entries(FullPath(directory), "*", true) : Directory.GetDirectories(directory);

        internal static string[] GetFileSystemEntries(string directory) => PersonalDataIO.IsWindows
            ? Entries(FullPath(directory), "*", null) : Directory.GetFileSystemEntries(directory);

        private static string[] Entries(string directory, string pattern, bool? directories)
        {
            var result = new System.Collections.Generic.List<string>();
            string query = PersonalDataIO.Extended(Path.Combine(directory, pattern));
            IntPtr search = FindFirstFileW(query, out FindData item);
            if (search == new IntPtr(-1))
            {
                int error = Marshal.GetLastWin32Error();
                if (error == 2) return Array.Empty<string>();
                throw new IOException("Cannot enumerate: " + directory, new Win32Exception(error));
            }
            try
            {
                do
                {
                    if (item.Name == "." || item.Name == "..") continue;
                    bool isDirectory = (item.Data.Attributes & FileAttributes.Directory) != 0;
                    if (directories == null || directories.Value == isDirectory)
                        result.Add(Path.Combine(directory, item.Name));
                } while (FindNextFileW(search, out item));
                int error = Marshal.GetLastWin32Error();
                if (error != 18) throw new IOException("Cannot enumerate: " + directory, new Win32Exception(error));
            }
            finally { FindClose(search); }
            return result.ToArray();
        }

        internal static void DeleteDirectory(string path, bool recursive = false)
        {
            if (!PersonalDataIO.IsWindows) { Directory.Delete(path, recursive); return; }
            if ((GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Refusing to remove a reparse point: " + path);
            if (recursive)
                foreach (string entry in GetFileSystemEntries(path))
                {
                    FileAttributes attributes = GetAttributes(entry);
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("Refusing to remove a reparse point: " + entry);
                    if ((attributes & FileAttributes.Directory) != 0) DeleteDirectory(entry, true);
                    else Delete(entry);
                }
            if (!RemoveDirectoryW(PersonalDataIO.Extended(FullPath(path))))
                throw new IOException("Cannot delete directory: " + path, new Win32Exception(Marshal.GetLastWin32Error()));
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeData
        {
            internal FileAttributes Attributes;
            internal uint CreatedLow, CreatedHigh, AccessedLow, AccessedHigh, WrittenLow, WrittenHigh, LengthHigh, LengthLow;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct FindData
        {
            internal NativeData Data;
            internal uint Reserved0, Reserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] internal string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] internal string AlternateName;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool GetFileAttributesExW(string path, int level, out NativeData data);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr FindFirstFileW(string pattern, out FindData data);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool FindNextFileW(IntPtr search, out FindData data);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool FindClose(IntPtr search);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool RemoveDirectoryW(string path);
    }

}
