using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dimzip.Core;

namespace Dimzip.Desktop.Services;

public sealed record RecoveryKeyInfo(string Id, string Alias, bool IsDefault, bool BackupConfirmed);

public sealed class RecoveryKeyStore(string? directory = null)
{
    private const int MaxKeys = 1000;
    private const int MaxCatalogBytes = 1_048_576;
    private const int MaxProtectedBytes = 32_768;
    public const int MaxAliasLength = 60;

    private readonly string root = Path.GetFullPath(directory ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dimzip", "recovery"));

    private string CatalogPath => Path.Combine(root, "catalog.json");

    public IReadOnlyList<RecoveryKeyInfo> List() => UseLock(ReadCatalog);

    public string? GetDefaultId() => List().SingleOrDefault(key => key.IsDefault)?.Id;

    public DimzRecoveryKey Load(string id) => UseLock(() =>
    {
        ValidateId(id);
        if (!ReadCatalog().Any(key => key.Id == id))
            throw new FileNotFoundException("등록된 복구키를 찾을 수 없습니다.");
        return ReadProtectedKey(id);
    });

    public RecoveryKeyInfo Register(DimzRecoveryKey key, string alias, bool backupConfirmed = false) => UseLock(() =>
    {
        ValidateId(key.Id);
        alias = NormalizeAlias(alias);
        var records = ReadCatalog();
        var existing = records.SingleOrDefault(item => item.Id == key.Id);
        if (existing is not null)
        {
            using var registered = ReadProtectedKey(key.Id);
            return existing;
        }
        if (records.Length >= MaxKeys) throw new InvalidOperationException("복구키 등록 한도를 초과했습니다.");

        Directory.CreateDirectory(root);
        var path = KeyPath(key.Id);
        if (File.Exists(path))
        {
            // An interrupted registration can leave a protected key file. Verify it before completing registration.
            using var orphan = ReadProtectedKey(key.Id);
        }
        else
        {
            var clear = Encoding.UTF8.GetBytes(key.Export());
            try
            {
                var protectedKey = ProtectedData.Protect(clear, optionalEntropy: null, DataProtectionScope.CurrentUser);
                WriteAtomic(path, protectedKey, overwrite: false);
            }
            finally { Array.Clear(clear, 0, clear.Length); }
        }

        var registeredKey = new RecoveryKeyInfo(key.Id, alias, IsDefault: false, backupConfirmed);
        WriteCatalog([.. records, registeredKey]);
        return registeredKey;
    });

    public void SetDefault(string? id) => Update(records =>
    {
        if (id is not null)
        {
            RequireRecord(records, id);
            using var key = ReadProtectedKey(id);
        }
        return records.Select(record => record with { IsDefault = record.Id == id }).ToArray();
    });

    public void SetAlias(string id, string alias) => Update(records =>
    {
        RequireRecord(records, id);
        alias = NormalizeAlias(alias);
        return records.Select(record => record.Id == id ? record with { Alias = alias } : record).ToArray();
    });

    public void ConfirmBackup(string id) => Update(records =>
    {
        RequireRecord(records, id);
        return records.Select(record => record.Id == id ? record with { BackupConfirmed = true } : record).ToArray();
    });

    private void Update(Func<RecoveryKeyInfo[], RecoveryKeyInfo[]> update) =>
        UseLock(() =>
        {
            var records = ReadCatalog();
            var updated = update(records);
            if (updated.Length != 0 || File.Exists(CatalogPath)) WriteCatalog(updated);
            return true;
        });

    private T UseLock<T>(Func<T> action)
    {
        using var sha = SHA256.Create();
        var scope = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(root.ToUpperInvariant()))).Replace("-", "");
        using var gate = new Mutex(false, @"Local\DIMZIP-Recovery-" + scope);
        try
        {
            if (!gate.WaitOne(TimeSpan.FromSeconds(3)))
                throw new IOException("다른 DIMZip 창이 복구키를 사용 중입니다. 잠시 후 다시 시도하세요.");
        }
        catch (AbandonedMutexException) { }
        try { return action(); }
        finally { gate.ReleaseMutex(); }
    }

    private RecoveryKeyInfo[] ReadCatalog()
    {
        RecoveryKeyInfo[] records;
        try
        {
            records = JsonSerializer.Deserialize<RecoveryKeyInfo[]>(ReadBounded(CatalogPath, MaxCatalogBytes))
                ?? throw new InvalidDataException("복구키 목록이 비어 있습니다.");
        }
        catch (FileNotFoundException) { return []; }
        catch (DirectoryNotFoundException) { return []; }
        catch (JsonException ex) { throw new InvalidDataException("복구키 목록을 읽을 수 없습니다.", ex); }
        if (records.Length > MaxKeys || records.Any(key => key is null) ||
            records.Count(key => key.IsDefault) > 1 || records.Select(key => key.Id).Distinct(StringComparer.Ordinal).Count() != records.Length)
            throw new InvalidDataException("복구키 목록의 형식이 올바르지 않습니다.");
        foreach (var record in records)
        {
            ValidateId(record.Id);
            if (string.IsNullOrWhiteSpace(record.Alias) || record.Alias.Length > MaxAliasLength || record.Alias.Any(char.IsControl))
                throw new InvalidDataException("복구키 별칭이 올바르지 않습니다.");
        }
        return records;
    }

    private void WriteCatalog(RecoveryKeyInfo[] records) =>
        WriteAtomic(CatalogPath, JsonSerializer.SerializeToUtf8Bytes(records), overwrite: true);

    private DimzRecoveryKey ReadProtectedKey(string id)
    {
        var protectedKey = ReadBounded(KeyPath(id), MaxProtectedBytes);
        var clear = ProtectedData.Unprotect(protectedKey, optionalEntropy: null, DataProtectionScope.CurrentUser);
        try
        {
            var key = DimzRecoveryKey.Import(Encoding.UTF8.GetString(clear));
            if (key.Id == id) return key;
            key.Dispose();
            throw new InvalidDataException("복구키 데이터와 식별자가 일치하지 않습니다.");
        }
        finally { Array.Clear(clear, 0, clear.Length); }
    }

    private static byte[] ReadBounded(string path, int maxLength)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length is <= 0 || stream.Length > maxLength)
            throw new InvalidDataException("복구키 데이터 크기가 올바르지 않습니다.");
        var bytes = new byte[(int)stream.Length];
        int offset = 0;
        while (offset < bytes.Length)
        {
            var count = stream.Read(bytes, offset, bytes.Length - offset);
            if (count == 0) throw new EndOfStreamException();
            offset += count;
        }
        return bytes;
    }

    private static void WriteAtomic(string path, byte[] bytes, bool overwrite)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(flushToDisk: true);
            }
            if (overwrite && File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private string KeyPath(string id) => Path.Combine(root, id + ".bin");

    private static void RequireRecord(RecoveryKeyInfo[] records, string id)
    {
        ValidateId(id);
        if (!records.Any(record => record.Id == id))
            throw new FileNotFoundException("등록된 복구키를 찾을 수 없습니다.");
    }

    private static string NormalizeAlias(string alias)
    {
        var value = alias.Trim();
        if (value.Length is 0 or > MaxAliasLength || value.Any(char.IsControl))
            throw new ArgumentException($"복구키 별칭은 1~{MaxAliasLength}자의 한 줄 텍스트여야 합니다.");
        return value;
    }

    private static void ValidateId(string id)
    {
        if (id is null || id.Length != 36 || !id.StartsWith("DZK-", StringComparison.Ordinal) ||
            id.Skip(4).Any(ch => ch is not (>= '0' and <= '9') and not (>= 'A' and <= 'F')))
            throw new InvalidDataException("복구키 식별자의 형식이 올바르지 않습니다.");
    }
}
