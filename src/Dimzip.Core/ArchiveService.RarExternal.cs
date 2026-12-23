using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Dimzip.Core;

public sealed partial class ArchiveService
{
    /// <summary>Finds a user-installed RAR command line encoder. DIMZIP does not bundle or license it.</summary>
    public static string? FindRarExecutable(string? configuredPath = null)
    {
        static string? Accept(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            try
            {
                var full = Path.GetFullPath(path);
                return Path.GetFileName(full).Equals("Rar.exe", StringComparison.OrdinalIgnoreCase)
                    && File.Exists(full)
                    && (File.GetAttributes(full) & FileAttributes.ReparsePoint) == 0 ? full : null;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
            { return null; }
        }

        if (configuredPath is not null) return Accept(configuredPath);
        foreach (var root in new[] {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
        {
            var found = Accept(Path.Combine(root, "WinRAR", "Rar.exe"));
            if (found is not null) return found;
        }
        return null;
    }

    /// <summary>
    /// Creates RAR5 volumes using a user-installed Rar.exe. Publication is delayed until a complete
    /// extraction and SHA-256/file/folder comparison succeeds; the first volume is moved last.
    /// </summary>
    public Task<string> CreateSplitRarAsync(
        string output, IEnumerable<string> inputs, long partSizeBytes,
        ArchiveCompressionLevel level = ArchiveCompressionLevel.Balanced,
        CancellationToken cancellationToken = default, string? executablePath = null)
    {
        var inputSnapshot = inputs.ToArray();
        return Task.Run(() => CreateSplitRar(output, inputSnapshot, partSizeBytes, level, cancellationToken, executablePath), cancellationToken);
    }

    private string CreateSplitRar(string output, string[] inputs, long partSizeBytes,
        ArchiveCompressionLevel level, CancellationToken token, string? executablePath)
    {
        var rar = FindRarExecutable(executablePath)
            ?? throw new NotSupportedException("RAR 분할 압축에는 사용자가 설치하고 사용 권한을 보유한 Rar.exe가 필요합니다.");
        if (partSizeBytes < 64 * 1024 || partSizeBytes > limits.MaxExpandedBytes)
            throw new ArgumentOutOfRangeException(nameof(partSizeBytes), "분할 크기는 64 KB 이상, DIMZIP 전체 작업 한도 이하여야 합니다.");
        output = Path.GetFullPath(output);
        if (!Path.GetExtension(output).Equals(".rar", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException("RAR 분할 압축 출력은 .rar 확장자를 사용해야 합니다.");
        if (inputs.Length == 0) throw new ArgumentException("압축할 파일이나 폴더가 없습니다.", nameof(inputs));
        RejectLinks(output);
        var parent = Path.GetDirectoryName(output)!;
        RejectLinks(parent);
        foreach (var input in inputs)
        {
            var full = Path.GetFullPath(input);
            RejectLinks(full);
            if (full.Equals(output, StringComparison.OrdinalIgnoreCase)
                || Directory.Exists(full) && output.StartsWith(full.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new IOException("압축할 항목 내부에 출력 압축 파일을 저장할 수 없습니다.");
        }
        Directory.CreateDirectory(parent);
        using var lease = LockArchive(output, token);
        if (File.Exists(output) || Directory.Exists(output)) throw new IOException("같은 이름의 출력 경로가 이미 있습니다.");
        var stage = Path.Combine(parent, ".dimzip-rar-" + Guid.NewGuid().ToString("N"));
        var stagedInputs = Path.Combine(stage, "inputs");
        var stagedArchive = Path.Combine(stage, Path.GetFileName(output));
        var verified = Path.Combine(stage, "verified");
        var moved = new List<string>();
        try
        {
            Directory.CreateDirectory(stagedInputs);
            var expected = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            var expectedFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var originals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            int count = 0;
            foreach (var input in inputs)
            {
                token.ThrowIfCancellationRequested();
                var full = Path.GetFullPath(input);
                var name = Path.GetFileName(FrameworkIO.TrimSeparator(full));
                if (string.IsNullOrWhiteSpace(name)) throw new IOException("압축할 항목의 이름을 확인할 수 없습니다.");
                CopyRarSource(full, Path.Combine(stagedInputs, name), name, expected, expectedFolders, originals, ref total, ref count, token);
            }
            var start = new ProcessStartInfo(rar) { WorkingDirectory = stagedInputs, UseShellExecute = false, CreateNoWindow = true };
            foreach (var arg in new[] { "a", "-ma5", level switch { ArchiveCompressionLevel.Fast => "-m1", ArchiveCompressionLevel.Balanced => "-m3", ArchiveCompressionLevel.Smallest => "-m5", _ => throw new ArgumentOutOfRangeException(nameof(level)) },
                $"-v{partSizeBytes}b", "-r", "-idq", "-y", stagedArchive }) FrameworkIO.AddArgument(start, arg);
            foreach (var input in inputs)
                FrameworkIO.AddArgument(start, @".\" + Path.GetFileName(FrameworkIO.TrimSeparator(Path.GetFullPath(input))));
            using (var process = Process.Start(start) ?? throw new IOException("RAR 압축 프로세스를 시작할 수 없습니다."))
            using (token.Register(() =>
            {
                try { if (!process.HasExited) process.Kill(); }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }))
            {
                process.WaitForExit();
                token.ThrowIfCancellationRequested();
                if (process.ExitCode != 0) throw new IOException($"RAR 분할 압축 도구가 오류 코드 {process.ExitCode}로 종료되었습니다.");
            }
            var stem = Path.GetFileNameWithoutExtension(output);
            var pattern = new Regex("^" + Regex.Escape(stem) + @"\.part(\d+)\.rar$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            var parts = Directory.EnumerateFiles(stage, "*.rar", SearchOption.TopDirectoryOnly)
                .Select(path => (Path: path, Match: pattern.Match(Path.GetFileName(path))))
                .Where(x => x.Match.Success)
                .Select(x => (x.Path, Number: int.Parse(x.Match.Groups[1].Value)))
                .OrderBy(x => x.Number).ToArray();
            if (parts.Length == 0 || parts.Length > limits.MaxEntries || parts.Where((part, index) => part.Number != index + 1).Any())
                throw new InvalidDataException("RAR 분할 파일 번호가 연속되지 않거나 첫 번째 조각이 없습니다.");
            if (parts.Any(part => new FileInfo(part.Path).Length == 0)) throw new InvalidDataException("빈 RAR 분할 파일이 있습니다.");
            if (File.Exists(stagedArchive)) throw new InvalidDataException("RAR 도구가 분할되지 않은 결과를 생성했습니다.");
            // The normal extraction path enforces the same path, item, expansion and CRC limits as imported RAR files.
            ExtractToNewDirectoryAsync(parts[0].Path, verified, token).GetAwaiter().GetResult();
            VerifyRarTree(verified, expected, expectedFolders, token);
            foreach (var (name, original) in originals)
            {
                token.ThrowIfCancellationRequested();
                using var stream = File.OpenRead(original);
                if (!FrameworkCrypto.FixedTimeEquals(HashStream(stream, token), expected[name]))
                    throw new InvalidDataException($"압축 중 원본 파일이 변경되었습니다: {name}");
            }
            var currentFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var currentFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var input in inputs)
            {
                var full = Path.GetFullPath(input);
                ScanRarSourceNames(full, Path.GetFileName(FrameworkIO.TrimSeparator(full)), currentFiles, currentFolders, token);
            }
            if (!currentFiles.SetEquals(expected.Keys) || !currentFolders.SetEquals(expectedFolders))
                throw new InvalidDataException("압축 중 원본 파일·폴더 목록이 변경되었습니다.");
            // Remove plaintext staging before publishing any volume.
            Directory.Delete(stagedInputs, recursive: true);
            Directory.Delete(verified, recursive: true);
            foreach (var part in parts)
                if (File.Exists(Path.Combine(parent, Path.GetFileName(part.Path))))
                    throw new IOException($"같은 이름의 RAR 분할 파일이 이미 있습니다: {Path.GetFileName(part.Path)}");
            token.ThrowIfCancellationRequested();
            foreach (var part in parts.Skip(1).Concat(parts.Take(1)))
            {
                token.ThrowIfCancellationRequested();
                var destination = Path.Combine(parent, Path.GetFileName(part.Path));
                File.Move(part.Path, destination);
                moved.Add(destination);
            }
            return moved[^1]; // The first volume is the publication marker and the path users open.
        }
        catch
        {
            foreach (var path in moved) if (File.Exists(path)) File.Delete(path);
            throw;
        }
        finally
        {
            var absoluteStage = Path.GetFullPath(stage);
            var absoluteParent = Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (absoluteStage.StartsWith(absoluteParent, StringComparison.OrdinalIgnoreCase)
                && Path.GetFileName(absoluteStage).StartsWith(".dimzip-rar-", StringComparison.Ordinal)
                && Directory.Exists(absoluteStage))
            {
                try { Directory.Delete(absoluteStage, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Preserve the operation result. */ }
            }
        }
    }

    private void CopyRarSource(string source, string target, string name,
        Dictionary<string, byte[]> expected, HashSet<string> folders, Dictionary<string, string> originals,
        ref long total, ref int count, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        RejectLinks(source);
        if (++count > limits.MaxEntries) throw new InvalidDataException("압축 항목 수가 작업 한도를 초과합니다.");
        if (Directory.Exists(source))
        {
            if (!folders.Add(name)) throw new IOException($"같은 이름의 항목이 있습니다: {name}");
            Directory.CreateDirectory(target);
            foreach (var child in Directory.EnumerateFileSystemEntries(source))
                CopyRarSource(child, Path.Combine(target, Path.GetFileName(child)), name + "/" + Path.GetFileName(child),
                    expected, folders, originals, ref total, ref count, token);
            return;
        }
        if (!File.Exists(source)) throw new FileNotFoundException("압축할 파일을 찾을 수 없습니다.", source);
        if (expected.ContainsKey(name) || folders.Contains(name)) throw new IOException($"같은 이름의 항목이 있습니다: {name}");
        using var input = File.OpenRead(source);
        var initialLength = input.Length;
        if (initialLength > limits.MaxEntryBytes || initialLength > limits.MaxExpandedBytes - total)
            throw new InvalidDataException("압축할 데이터가 작업 한도를 초과합니다.");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        int read;
        long written = 0;
        while ((read = input.Read(buffer)) != 0)
        {
            token.ThrowIfCancellationRequested();
            if (read > limits.MaxEntryBytes - written || read > limits.MaxExpandedBytes - total - written)
                throw new InvalidDataException("압축할 데이터가 작업 한도를 초과합니다.");
            hash.AppendData(buffer, 0, read);
            output.Write(buffer, 0, read);
            written += read;
        }
        if (written != initialLength || input.Length != initialLength)
            throw new IOException($"압축할 파일이 복사 중 변경되었습니다: {name}");
        output.Flush(flushToDisk: true);
        total += written;
        expected.Add(name, hash.GetHashAndReset());
        originals.Add(name, source);
    }

    private static void VerifyRarTree(string root, Dictionary<string, byte[]> expected,
        HashSet<string> folders, CancellationToken token)
    {
        var actualFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var actualFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            token.ThrowIfCancellationRequested();
            var directory = pending.Pop();
            foreach (var path in Directory.EnumerateFileSystemEntries(directory))
            {
                token.ThrowIfCancellationRequested();
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("RAR 검증 결과에 링크가 있습니다.");
                var relative = path.Substring(FrameworkIO.TrimSeparator(root).Length).TrimStart(Path.DirectorySeparatorChar).Replace('\\', '/');
                if (Directory.Exists(path)) { actualFolders.Add(relative); pending.Push(path); }
                else
                {
                    if (!actualFiles.Add(relative) || !expected.TryGetValue(relative, out var hash))
                        throw new InvalidDataException("RAR 해제 파일 목록이 원본과 다릅니다.");
                    using var data = File.OpenRead(path);
                    if (!FrameworkCrypto.FixedTimeEquals(HashStream(data, token), hash))
                        throw new InvalidDataException($"RAR 재해제 데이터가 원본과 다릅니다: {relative}");
                }
            }
        }
        if (actualFiles.Count != expected.Count || !actualFolders.SetEquals(folders))
            throw new InvalidDataException("RAR 해제 파일·폴더 목록이 원본과 다릅니다.");
    }

    private static void ScanRarSourceNames(string path, string name, HashSet<string> files,
        HashSet<string> folders, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        RejectLinks(path);
        if (Directory.Exists(path))
        {
            if (!folders.Add(name)) throw new InvalidDataException("원본 폴더 이름이 중복됩니다.");
            foreach (var child in Directory.EnumerateFileSystemEntries(path))
                ScanRarSourceNames(child, name + "/" + Path.GetFileName(child), files, folders, token);
        }
        else if (File.Exists(path))
        {
            if (!files.Add(name)) throw new InvalidDataException("원본 파일 이름이 중복됩니다.");
        }
        else throw new FileNotFoundException("압축 중 원본 항목이 사라졌습니다.", path);
    }
}
