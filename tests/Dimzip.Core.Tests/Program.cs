using Dimzip.Core;
using System.IO.Compression;
using SharpCompress.Archives.SevenZip;
using SharpCompress.Archives.Rar;

if (args is ["--compression-benchmark"])
{
    await CompressionBenchmark.RunAsync();
    return;
}

if (args is ["--compare-extract", var realArchive, var realDestination])
{
    await LongPathRegression.CompareAsync(realArchive, realDestination);
    return;
}

if (args.Length == 5 && args[0] == "--edit-worker")
{
    var worker = new ArchiveService { Checkpoint = (stage, _) => {
        if (stage != ArchiveCheckpoint.AfterArchiveWrite) return;
        File.WriteAllText(args[3], "ready");
        var timeout = System.Diagnostics.Stopwatch.StartNew();
        while (!File.Exists(args[4])) { if (timeout.Elapsed > TimeSpan.FromSeconds(20)) throw new TimeoutException("Worker release timed out"); Thread.Sleep(10); }
    }};
    await worker.AddAsync(args[1], [args[2]]);
    return;
}
var root = Path.Combine(Path.GetTempPath(), "dimzip-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
int count = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); count++; }
async Task Reject(Func<Task> action, string name) { try { await action(); } catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or OperationCanceledException) { Check(true, name); return; } throw new Exception("FAIL: " + name); }
try
{
    if (args is ["--zip64-count"])
    {
        var tree = Directory.CreateDirectory(Path.Combine(root, "tree")).FullName;
        for (int i = 0; i < 65_535; i++)
            Directory.CreateDirectory(Path.Combine(tree, i.ToString("D5")));
        var result = await new ArchiveService().CreateSplitAsync(Path.Combine(root, "many.zip"), [tree],
            5 * 1024 * 1024, ArchiveCompressionLevel.Balanced);
        Check(File.Exists(Path.ChangeExtension(result, ".z01")), "65,536 entries span volumes");
        using var reader = SharpCompress.Archives.Zip.ZipArchive.OpenArchive(result);
        Check(reader.Entries.Count() == 65_536, "ZIP64 preserves all directory entries");
    }
    else if (args is ["--zip64"])
    {
        var big = Path.Combine(root, "big.bin");
        using (var stream = File.Create(big)) stream.SetLength((1L << 32) + 123);
        var service = new ArchiveService();
        var zip64 = await service.CreateSplitAsync(Path.Combine(root, "big.zip"), [big], 1024 * 1024, ArchiveCompressionLevel.Fast);
        Check(File.Exists(Path.ChangeExtension(zip64, ".z01")), "ZIP64 spans volumes");
        var dest = Path.Combine(root, "restored");
        await service.ExtractToNewDirectoryAsync(zip64, dest);
        using var original = File.OpenRead(big);
        using var restored = File.OpenRead(Path.Combine(dest, "big.bin"));
        using var sha = System.Security.Cryptography.SHA256.Create();
        Check(restored.Length == original.Length && sha.ComputeHash(original).SequenceEqual(sha.ComputeHash(restored)), "ZIP64 restores >4 GiB exactly");
    }
    else if (args is ["--long-paths"]) count += await LongPathRegression.Run(root);
    else
    {
    var engine = new ArchiveService();
    var formatBytes = "DIMZIP format fixture 2026!"u8.ToArray();
    var fixtureDirectory = Path.Combine(AppContext.BaseDirectory, "Fixtures");
    foreach (var extension in new[] { "gz", "bz2", "xz" })
    {
        var path = Path.Combine(fixtureDirectory, "sample.txt." + extension);
        var sourceHash = TestData.HashData(File.ReadAllBytes(path));
        var openedFormat = await engine.OpenAsync(path);
        Check(openedFormat.Items.Count == 1 && openedFormat.Items[0].Integrity == IntegrityState.NotChecked,
            extension.ToUpperInvariant() + " opens with an unchecked file entry");
        var destinationFormat = Path.Combine(root, "extract-" + extension);
        await engine.ExtractAsync(path, destinationFormat);
        Check(File.ReadAllBytes(Path.Combine(destinationFormat, "sample.txt")).SequenceEqual(formatBytes)
            && TestData.HashData(File.ReadAllBytes(path)).SequenceEqual(sourceHash),
            extension.ToUpperInvariant() + " restores original bytes and preserves the source archive");
        var boundedFormat = new ArchiveService(new ArchiveLimits(MaxEntryBytes: 2));
        var limitedDestination = Path.Combine(root, "limited-" + extension);
        await Reject(() => boundedFormat.ExtractAsync(path, limitedDestination),
            extension.ToUpperInvariant() + " rejects a file over the entry limit");
        Check(!Directory.Exists(limitedDestination), extension.ToUpperInvariant() + " limit rejection publishes no files");
        var damagedPath = Path.Combine(root, "damaged." + extension);
        var fixtureBytes = File.ReadAllBytes(path);
        File.WriteAllBytes(damagedPath, fixtureBytes.Take(fixtureBytes.Length / 2).ToArray());
        var damagedDestination = Path.Combine(root, "damaged-output-" + extension);
        await Reject(() => engine.ExtractAsync(damagedPath, damagedDestination),
            extension.ToUpperInvariant() + " truncated input is rejected");
        Check(!Directory.Exists(damagedDestination) && TestData.HashData(File.ReadAllBytes(path)).SequenceEqual(sourceHash),
            extension.ToUpperInvariant() + " damaged input publishes nothing and keeps the source");
    }
    var zstandardPath = Path.Combine(root, "sample.txt.zst");
    using (var compressed = File.Create(zstandardPath))
    using (var writer = new SharpCompress.Compressors.ZStandard.CompressionStream(compressed, leaveOpen: true))
        writer.Write(formatBytes, 0, formatBytes.Length);
    var zstandardDestination = Path.Combine(root, "extract-zstd");
    await engine.ExtractAsync(zstandardPath, zstandardDestination);
    Check(File.ReadAllBytes(Path.Combine(zstandardDestination, "sample.txt")).SequenceEqual(formatBytes),
        "ZSTD restores the original bytes");
    var rarPath = Path.Combine(fixtureDirectory, "Rar2.rar");
    var rarHash = TestData.HashData(File.ReadAllBytes(rarPath));
    var rarDocument = await engine.OpenAsync(rarPath);
    Check(rarDocument.Items.Any(x => !x.IsDirectory) && rarDocument.Items.All(x => x.Integrity == IntegrityState.NotChecked),
        "RAR lists genuine entries as unchecked");
    var rarDestination = Path.Combine(root, "extract-rar");
    await engine.ExtractAsync(rarPath, rarDestination);
    using (var rarReference = RarArchive.OpenArchive(rarPath))
    {
        var rarFiles = rarReference.Entries.Where(x => !x.IsDirectory).ToArray();
        Check(rarFiles.Length > 0 && rarFiles.All(entry =>
        {
            var extractedPath = Path.Combine(rarDestination, entry.Key!.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(extractedPath)) return false;
            using var original = entry.OpenEntryStream();
            return TestData.HashData(original).SequenceEqual(TestData.HashData(File.ReadAllBytes(extractedPath)));
        }) && TestData.HashData(File.ReadAllBytes(rarPath)).SequenceEqual(rarHash),
            "RAR extracts every entry byte-for-byte and preserves the source archive");
    }
    var limitedRarDestination = Path.Combine(root, "rar-limited");
    await Reject(() => new ArchiveService(new ArchiveLimits(MaxEntryBytes: 2)).ExtractAsync(rarPath, limitedRarDestination),
        "RAR rejects entries over the resource limit");
    Check(!Directory.Exists(limitedRarDestination), "RAR resource rejection publishes no files");
    foreach (var rarVersion in new[] { "Rar4", "Rar5" })
    {
        var multipartDirectory = Path.Combine(root, rarVersion + "-parts");
        Directory.CreateDirectory(multipartDirectory);
        foreach (var sourcePart in Directory.GetFiles(fixtureDirectory, rarVersion + ".multi.part*.rar"))
            File.Copy(sourcePart, Path.Combine(multipartDirectory, Path.GetFileName(sourcePart)));
        var firstRarPart = Path.Combine(multipartDirectory, rarVersion + ".multi.part01.rar");
        var partHashes = Directory.GetFiles(multipartDirectory).ToDictionary(part => Path.GetFileName(part)!, part => TestData.HashData(File.ReadAllBytes(part)));
        var multipartDocument = await engine.OpenAsync(firstRarPart);
        Check(multipartDocument.Items.Any(x => !x.IsDirectory) && multipartDocument.Items.All(x => x.Integrity == IntegrityState.NotChecked),
            rarVersion + " multipart first volume opens with unchecked entries");
        var multipartDestination = Path.Combine(root, rarVersion + "-multipart-extract");
        await engine.ExtractToNewDirectoryAsync(firstRarPart, multipartDestination);
        using (var reference = RarArchive.OpenArchive(firstRarPart))
        {
            var files = reference.Entries.Where(x => !x.IsDirectory).ToArray();
            Check(files.Length > 0 && files.All(entry =>
            {
                var restored = Path.Combine(multipartDestination, entry.Key!.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(restored)) return false;
                using var content = entry.OpenEntryStream();
                return TestData.HashData(content).SequenceEqual(TestData.HashData(File.ReadAllBytes(restored)));
            }), rarVersion + " multipart extraction restores every entry byte-for-byte");
        }
        Check(Directory.GetFiles(multipartDirectory).All(part => TestData.HashData(File.ReadAllBytes(part)).SequenceEqual(partHashes[Path.GetFileName(part)])),
            rarVersion + " multipart extraction preserves all source volumes");
        var heldRarPart = Path.Combine(multipartDirectory, rarVersion + ".multi.part03.rar");
        File.Move(heldRarPart, heldRarPart + ".held");
        try
        {
            var incompleteDestination = Path.Combine(root, rarVersion + "-incomplete-extract");
            await Reject(() => engine.ExtractToNewDirectoryAsync(firstRarPart, incompleteDestination),
                rarVersion + " missing middle volume rejects extraction");
            Check(!Directory.Exists(incompleteDestination), rarVersion + " incomplete set publishes no output");
        }
        finally { File.Move(heldRarPart + ".held", heldRarPart); }
    }
    var input = Path.Combine(root, "hello.txt");
    File.WriteAllText(input, "안녕하세요 DIMZIP " + new string('z', 1000));
    var archive = Path.Combine(root, "sample.zip");
    await engine.CreateAsync(archive, [input]);
    var quickMp4=Path.Combine(root,"영상 복사본.MP4");
    var mediaBytes=new byte[1024*1024+29];
    new Random(807).NextBytes(mediaBytes);
    File.WriteAllBytes(quickMp4,mediaBytes);
    foreach(var format in new[]{".7z",".zip"})
    {
        var packed=quickMp4+format;
        var unpacked=packed+"-restored";
        var damagedWriter=new ArchiveService { Checkpoint=(stage,path)=>{
            if(stage!=ArchiveCheckpoint.AfterArchiveWrite) return;
            using var stream=File.Open(path,FileMode.Open,FileAccess.ReadWrite);
            stream.Position=stream.Length/2;
            var value=stream.ReadByte();
            stream.Position--;
            stream.WriteByte((byte)(value^1));
        }};
        await Reject(()=>damagedWriter.CreateQuickAsync(packed,quickMp4,default),format+" rejects corrupted staged MP4");
        using var stop=new CancellationTokenSource();
        var stoppedWriter=new ArchiveService { Checkpoint=(stage,_)=>{
            if(stage==ArchiveCheckpoint.BeforeArchivePublish) stop.Cancel();
        }};
        await Reject(()=>stoppedWriter.CreateQuickAsync(packed,quickMp4,stop.Token),format+" cancels before MP4 publication");
        await Reject(()=>new ArchiveService(new ArchiveLimits(MaxEntryBytes:32)).CreateQuickAsync(packed,quickMp4,default),
            format+" enforces quick MP4 size limits");
        Check(!File.Exists(packed) && File.ReadAllBytes(quickMp4).SequenceEqual(mediaBytes),format+" preserves MP4 on failure");
        await engine.CreateQuickAsync(packed,quickMp4,default);
        await engine.ExtractAsync(packed,unpacked);
        Check(File.ReadAllBytes(Path.Combine(unpacked,Path.GetFileName(quickMp4))).SequenceEqual(mediaBytes),
            format+" restores quick MP4 exactly");
    }
    var apk = Path.Combine(root, "application.APK");
    using (var zip = ZipFile.Open(apk, ZipArchiveMode.Create))
    {
        using (var manifest = new StreamWriter(zip.CreateEntry("AndroidManifest.xml").Open())) manifest.Write("<manifest/>");
        zip.CreateEntryFromFile(input, "assets/hello.txt", CompressionLevel.NoCompression);
    }
    var apkOriginal = File.ReadAllBytes(apk);
    var apkFiles = (await engine.OpenAsync(apk)).Items.Where(x => !x.IsDirectory).ToArray();
    Check(apkFiles.Length == 2 && apkFiles.All(x => x.Integrity == IntegrityState.NotChecked), "APK listing remains unchecked");
    Check((await engine.TestAsync(apk)).Items.Where(x => !x.IsDirectory).All(x => x.Integrity == IntegrityState.Passed), "APK verifies ZIP data");
    var apkOut = Path.Combine(root, "apk-out");
    await engine.ExtractAsync(apk, apkOut);
    Check(File.ReadAllText(Path.Combine(apkOut, "AndroidManifest.xml")) == "<manifest/>" &&
        File.ReadAllBytes(Path.Combine(apkOut, "assets", "hello.txt")).SequenceEqual(File.ReadAllBytes(input)), "APK restores nested assets and manifest");
    await Reject(() => engine.AddAsync(apk, [input]), "APK rejects ZIP edits");
    Check(File.ReadAllBytes(apk).SequenceEqual(apkOriginal), "APK source remains unchanged");
    await Reject(() => engine.CreateAsync(Path.Combine(root, "new.apk"), [input]), "APK creation is unsupported");
    var sevenZip = Path.Combine(root, "sample.7z");
    await engine.CreateAsync(sevenZip, [input]);
    var disguised = Path.Combine(root, "seven-with-zip-extension.zip");
    File.Copy(sevenZip, disguised);
    Check((await engine.OpenAsync(disguised)).IsSevenZip, "7Z signature overrides a ZIP extension");
    Check((await engine.TestAsync(disguised)).Items.Single().Integrity == IntegrityState.Passed, "Disguised 7Z verifies through the 7Z reader");
    var disguisedOut = Path.Combine(root, "disguised-out");
    await engine.ExtractAsync(disguised, disguisedOut);
    Check(File.ReadAllBytes(Path.Combine(disguisedOut, Path.GetFileName(input))).SequenceEqual(File.ReadAllBytes(input)), "Disguised 7Z extracts the original bytes");
    await Reject(() => engine.AddAsync(disguised, [input]), "Disguised 7Z rejects ZIP edits");
    Check(File.ReadAllBytes(disguised).SequenceEqual(File.ReadAllBytes(sevenZip)), "Rejected edit preserves the 7Z bytes");
    using (var sevenArchive = SevenZipArchive.OpenArchive(sevenZip))
    using (var sevenData = sevenArchive.Entries.Single().OpenEntryStream())
    using (var restored = new MemoryStream())
    {
        sevenData.CopyTo(restored);
        Check(File.Exists(sevenZip) && restored.ToArray().SequenceEqual(File.ReadAllBytes(input)), "7Z create is reopened and restores the selected source bytes");
    }
    var sevenSource = Path.Combine(root, "seven-source"); Directory.CreateDirectory(Path.Combine(sevenSource, "empty-folder"));
    var sevenNested = Path.Combine(sevenSource, "nested.bin"); File.WriteAllBytes(sevenNested, TestData.RandomBytes(8192));
    var sevenFolderArchive = Path.Combine(root, "folder.7z"); await engine.CreateAsync(sevenFolderArchive, [sevenSource]);
    using (var sevenArchive = SevenZipArchive.OpenArchive(sevenFolderArchive))
    {
        var sevenEntries = sevenArchive.Entries.ToArray();
        Check(sevenEntries.Any(x => x.IsDirectory && x.Key == "seven-source/empty-folder") && sevenEntries.Any(x => x.Key == "seven-source/nested.bin"), "7Z roundtrip preserves nested files and empty directory entries");
    }
    Check((await engine.OpenAsync(sevenZip)).Items.Single().Integrity == IntegrityState.NotChecked, "7Z listing remains unchecked before data validation");
    Check((await engine.TestAsync(sevenZip)).Items.All(x => x.Integrity == IntegrityState.Passed), "7Z full stream CRC validation passes generated LZMA2 data");
    var sevenOut = Path.Combine(root, "seven-extract");
    await engine.ExtractAsync(sevenZip, sevenOut);
    Check(File.ReadAllBytes(Path.Combine(sevenOut, "hello.txt")).SequenceEqual(File.ReadAllBytes(input)), "7Z safe extraction restores original bytes");
    var largeSevenInput = Path.Combine(root, "seven-large.bin");
    var largeSevenBytes = new byte[256 * 1024];
    new Random(7).NextBytes(largeSevenBytes);
    File.WriteAllBytes(largeSevenInput, largeSevenBytes);
    var largeSevenArchive = Path.Combine(root, "seven-large.7z");
    await engine.CreateAsync(largeSevenArchive, [largeSevenInput]);
    var largeSevenOut = Path.Combine(root, "seven-large-extract");
    await engine.ExtractAsync(largeSevenArchive, largeSevenOut);
    Check(File.ReadAllBytes(Path.Combine(largeSevenOut, Path.GetFileName(largeSevenInput))).SequenceEqual(largeSevenBytes),
        "Default 7Z creation and extraction round trip a 256 KiB file");
    var sevenRatioLimited = new ArchiveService(new ArchiveLimits(MaxCompressionRatio: 1));
    var sevenRatioOutput = Path.Combine(root, "seven-ratio-limited.7z");
    await Reject(() => sevenRatioLimited.CreateAsync(sevenRatioOutput, [input]), "7Z creation rejects an actual archive ratio above the limit");
    await Reject(() => sevenRatioLimited.OpenAsync(sevenZip), "7Z opening applies the same actual archive ratio limit");
    Check(!File.Exists(sevenRatioOutput) && !Directory.EnumerateFiles(root, "seven-ratio-limited.7z.*.tmp").Any(),
        "7Z ratio rejection leaves no published or staged archive");
    await Reject(() => engine.ExtractAsync(sevenZip, sevenOut), "7Z extraction refuses implicit overwrite");
    var sevenNestedOut = Path.Combine(root, "seven-folder-extract");
    await engine.ExtractAsync(sevenFolderArchive, sevenNestedOut, ["seven-source/"]);
    Check(Directory.Exists(Path.Combine(sevenNestedOut, "seven-source", "empty-folder")) && File.ReadAllBytes(Path.Combine(sevenNestedOut, "seven-source", "nested.bin")).SequenceEqual(File.ReadAllBytes(sevenNested)), "7Z selected folder extraction retains empty directories and binary data");
    var sevenBounded = new ArchiveService(new ArchiveLimits(MaxEntryBytes: 2));
    await Reject(() => sevenBounded.ExtractAsync(sevenZip, Path.Combine(root, "seven-limited")), "7Z expansion limit rejects before publishing output");
    Check(!Directory.Exists(Path.Combine(root, "seven-limited")), "Rejected 7Z extraction publishes no files");
    var maliciousSeven = Path.Combine(root, "traversal.7z");
    using (var stream = File.Create(maliciousSeven))
    using (var writer = new SharpCompress.Writers.SevenZip.SevenZipWriter(stream, new SharpCompress.Writers.SevenZip.SevenZipWriterOptions(SharpCompress.Common.CompressionType.LZMA2)))
    using (var source = new MemoryStream(new byte[] { 1, 2, 3 })) writer.Write("../escaped-seven.txt", source, DateTime.Now);
    await Reject(() => engine.OpenAsync(maliciousSeven), "7Z path traversal is rejected before listing");
    await Reject(() => engine.ExtractAsync(maliciousSeven, Path.Combine(root, "seven-safe")), "7Z path traversal is rejected before extraction");
    Check(!File.Exists(Path.Combine(root, "escaped-seven.txt")), "7Z traversal never publishes outside destination");
    var failSeven = new ArchiveService { Checkpoint = (stage, _) => { if (stage == ArchiveCheckpoint.AfterExtractMove) throw new IOException("simulated 7Z commit failure"); } };
    File.WriteAllText(Path.Combine(sevenOut, "hello.txt"), "existing destination");
    await Reject(() => failSeven.ExtractAsync(sevenZip, sevenOut, overwrite: true), "7Z commit failure triggers staged extraction rollback");
    Check(File.ReadAllText(Path.Combine(sevenOut, "hello.txt")) == "existing destination", "7Z failed extraction restores overwritten original");
    var opened = await engine.OpenAsync(archive);
    Check(opened.Items.Count == 1 && opened.Items[0].Integrity == IntegrityState.NotChecked, "Opening never claims integrity success");
    var tested = await engine.TestAsync(archive);
    Check(tested.Items.All(x => x.Integrity == IntegrityState.Passed), "CRC verification passes valid data");
    var destination = Path.Combine(root, "extract");
    await engine.ExtractAsync(archive, destination);
    Check(File.ReadAllText(Path.Combine(destination, "hello.txt")) == File.ReadAllText(input), "Extraction preserves file contents");
    var dimz = Path.Combine(root, "sample.dimz"); await engine.CreateAsync(dimz, [input]);
    var dimzOpened = await engine.OpenAsync(dimz);
    Check(dimzOpened.Items.Single().Integrity == IntegrityState.NotChecked, "DIMZ v2 opens with an honest unchecked status");
    Check((await engine.TestAsync(dimz)).Items.All(x => x.Integrity == IntegrityState.Passed), "DIMZ v2 verifies its payload SHA-256 and ZIP entry CRCs");
    var dimzDestination = Path.Combine(root, "dimz-extract"); await engine.ExtractAsync(dimz, dimzDestination);
    Check(File.ReadAllBytes(Path.Combine(dimzDestination, "hello.txt")).SequenceEqual(File.ReadAllBytes(input)), "DIMZ v2 extraction restores original source bytes");
    var v2Bytes = File.ReadAllBytes(dimz);
    Check(v2Bytes[8] == 2 && v2Bytes[9] == 0 && v2Bytes.AsSpan(64, 4).SequenceEqual(new byte[] { 0x28, 0xb5, 0x2f, 0xfd }), "DIMZ v2 stores a Zstandard frame");
    var oldDimz = Path.Combine(root, "old-v1.dimz");
    var oldBytes = (byte[])v2Bytes.Clone(); oldBytes[8] = 1; File.WriteAllBytes(oldDimz, oldBytes);
    await Reject(() => engine.OpenAsync(oldDimz), "DIMZ v1 is rejected");
    Check(File.ReadAllBytes(oldDimz).SequenceEqual(oldBytes), "Rejected DIMZ v1 is preserved");
    var truncatedFrame = v2Bytes.Take(v2Bytes.Length-1).ToArray();
    System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(truncatedFrame.AsSpan(16, 8), truncatedFrame.Length - 64);
    TestData.HashData(truncatedFrame, 64).CopyTo(truncatedFrame.AsSpan(24, 32));
    var truncatedDimz = Path.Combine(root, "truncated-frame.dimz"); File.WriteAllBytes(truncatedDimz, truncatedFrame);
    await Reject(() => engine.ExtractAsync(truncatedDimz, Path.Combine(root, "truncated-out")), "Truncated Zstandard frame with matching payload hash is rejected");
    Check(!Directory.Exists(Path.Combine(root, "truncated-out")), "Truncated DIMZ publishes no extracted files");
    var trailingFrame = new byte[v2Bytes.Length + 4]; v2Bytes.CopyTo(trailingFrame, 0); trailingFrame[trailingFrame.Length-1] = 42;
    System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(trailingFrame.AsSpan(16, 8), trailingFrame.Length - 64);
    TestData.HashData(trailingFrame, 64).CopyTo(trailingFrame.AsSpan(24, 32));
    var trailingDimz = Path.Combine(root, "trailing-frame.dimz"); File.WriteAllBytes(trailingDimz, trailingFrame);
    await Reject(() => engine.OpenAsync(trailingDimz), "Zstandard trailing bytes with matching payload hash are rejected");
    using var extraFrameBuffer = new MemoryStream();
    using (var extraFrame = new SharpCompress.Compressors.ZStandard.CompressionStream(extraFrameBuffer, leaveOpen: true)) { }
    var frameBytes = extraFrameBuffer.ToArray();
    var concatenatedFrame = new byte[v2Bytes.Length + frameBytes.Length]; v2Bytes.CopyTo(concatenatedFrame, 0); frameBytes.CopyTo(concatenatedFrame, v2Bytes.Length);
    System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(concatenatedFrame.AsSpan(16, 8), concatenatedFrame.Length - 64);
    TestData.HashData(concatenatedFrame, 64).CopyTo(concatenatedFrame.AsSpan(24, 32));
    var concatenatedDimz = Path.Combine(root, "concatenated-frame.dimz"); File.WriteAllBytes(concatenatedDimz, concatenatedFrame);
    await Reject(() => engine.OpenAsync(concatenatedDimz), "Additional Zstandard frame with matching payload hash is rejected");
    // Frame header requests a 2 TiB window, with one empty final raw block.
    var hugeWindowPayload = new byte[] { 0x28, 0xb5, 0x2f, 0xfd, 0x00, 0xf8, 0x01, 0x00, 0x00 };
    var hugeWindowBytes = new byte[64 + hugeWindowPayload.Length];
    v2Bytes.AsSpan(0, 64).CopyTo(hugeWindowBytes); hugeWindowPayload.CopyTo(hugeWindowBytes, 64);
    System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(hugeWindowBytes.AsSpan(16, 8), hugeWindowPayload.Length);
    TestData.HashData(hugeWindowPayload).CopyTo(hugeWindowBytes.AsSpan(24, 32));
    var hugeWindowDimz = Path.Combine(root, "huge-window.dimz"); File.WriteAllBytes(hugeWindowDimz, hugeWindowBytes);
    await Reject(() => engine.ExtractAsync(hugeWindowDimz, Path.Combine(root, "huge-window-output")), "DIMZ rejects an excessive Zstandard window");
    Check(!Directory.Exists(Path.Combine(root, "huge-window-output")) && File.ReadAllBytes(hugeWindowDimz).SequenceEqual(hugeWindowBytes), "Excessive window leaves source and destination untouched");
    var limitedDimz = new ArchiveService(new ArchiveLimits(MaxEntryBytes: 1));
    await Reject(() => limitedDimz.ExtractAsync(dimz, Path.Combine(root, "dimz-limited")), "DIMZ extraction enforces per-entry limit");
    Check(!Directory.Exists(Path.Combine(root, "dimz-limited")), "DIMZ resource rejection publishes nothing");
    var damagedDimz = Path.Combine(root, "damaged.dimz"); var damagedDimzBytes = File.ReadAllBytes(dimz); damagedDimzBytes[64] ^= 1; File.WriteAllBytes(damagedDimz, damagedDimzBytes);
    await Reject(() => engine.OpenAsync(damagedDimz), "DIMZ payload tampering is rejected before archive parsing");
    await Reject(() => engine.ExtractAsync(archive, destination), "Existing destination rejects overwrite by default");
    Check(File.ReadAllText(Path.Combine(destination, "hello.txt")) == File.ReadAllText(input), "Collision preserves existing content");
    var before = File.ReadAllBytes(archive);
    await Reject(() => engine.AddAsync(archive, [input]), "Duplicate input rejected");
    Check(before.SequenceEqual(File.ReadAllBytes(archive)), "Failed edit preserves original bytes");
    var extra = Path.Combine(root, "extra.txt"); File.WriteAllText(extra, "extra");
    await engine.AddAsync(archive, [extra]);
    Check((await engine.OpenAsync(archive)).Items.Count == 2, "Transactional add writes new entry");
    await engine.DeleteAsync(archive, ["extra.txt"]);
    Check((await engine.OpenAsync(archive)).Items.Count == 1, "Transactional delete removes selected entry");
    var malicious = Path.Combine(root, "traversal.zip");
    using (var zip = ZipFile.Open(malicious, ZipArchiveMode.Create)) { using var writer = new StreamWriter(zip.CreateEntry("../escaped.txt").Open()); writer.Write("bad"); }
    await Reject(() => engine.ExtractAsync(malicious, Path.Combine(root, "safe")), "Zip slip rejected");
    Check(!File.Exists(Path.Combine(root, "escaped.txt")), "Zip slip writes nothing outside destination");
    var corrupted = Path.Combine(root, "corrupted.zip");
    using (var zip = ZipFile.Open(corrupted, ZipArchiveMode.Create)) { using var writer = new StreamWriter(zip.CreateEntry("bad.txt", CompressionLevel.NoCompression).Open()); writer.Write("UNIQUE_CHECKSUM_PAYLOAD"); }
    var bytes = File.ReadAllBytes(corrupted);
    var marker = System.Text.Encoding.UTF8.GetBytes("UNIQUE_CHECKSUM_PAYLOAD");
    var index = Enumerable.Range(0, bytes.Length - marker.Length).First(i => bytes.AsSpan(i, marker.Length).SequenceEqual(marker));
    bytes[index] ^= 1; File.WriteAllBytes(corrupted, bytes);
    Check((await engine.TestAsync(corrupted)).Items.Single().Integrity == IntegrityState.Failed, "Corrupted stored data fails CRC verification");
    var corruptedDestination = Path.Combine(root, "corrupt-output");
    await Reject(() => engine.ExtractAsync(corrupted, corruptedDestination), "Corrupt data extraction rejected");
    Check(!Directory.Exists(corruptedDestination), "Corrupt extraction does not publish staged data");
    var nested = Path.Combine(root, "nested.zip");
    using (var zip = ZipFile.Open(nested, ZipArchiveMode.Create))
    {
        using var writer = new StreamWriter(zip.CreateEntry("src/child/readme.md").Open()); writer.Write("nested");
    }
    var nestedItems = (await engine.OpenAsync(nested)).Items;
    Check(nestedItems.Count(x => x.IsDirectory) == 2, "Implicit archive directories exposed");
    var nestedOut = Path.Combine(root, "nested-output");
    await engine.ExtractAsync(nested, nestedOut, ["src/"]);
    Check(File.ReadAllText(Path.Combine(nestedOut, "src", "child", "readme.md")) == "nested", "Virtual directory selection extracts descendants");
    var alias = Path.Combine(root, "ads.zip");
    using (var zip = ZipFile.Open(alias, ZipArchiveMode.Create)) { using var writer = new StreamWriter(zip.CreateEntry("file.txt:stream").Open()); writer.Write("bad"); }
    await Reject(() => engine.ExtractAsync(alias, Path.Combine(root, "ads-output")), "Windows alternate data streams rejected");
    var duplicate = Path.Combine(root, "duplicate.zip");
    using (var zip = ZipFile.Open(duplicate, ZipArchiveMode.Create))
    {
        using (var writer = new StreamWriter(zip.CreateEntry("same.txt").Open())) writer.Write("first");
        using (var writer = new StreamWriter(zip.CreateEntry("SAME.txt").Open())) writer.Write("second");
    }
    await Reject(() => engine.TestAsync(duplicate), "Duplicate Windows paths cannot receive false integrity success");
    var backslashes = Path.Combine(root, "backslashes.zip");
    using (var zip = ZipFile.Open(backslashes, ZipArchiveMode.Create))
    {
        using var writer = new StreamWriter(zip.CreateEntry("src\\child\\readme.txt").Open()); writer.Write("backslash data");
    }
    var backslashItem = (await engine.OpenAsync(backslashes)).Items.Single(x => !x.IsDirectory);
    var backslashOutput = Path.Combine(root, "backslash-output");
    await engine.ExtractAsync(backslashes, backslashOutput, [backslashItem.FullName]);
    Check(File.ReadAllText(Path.Combine(backslashOutput, "src", "child", "readme.txt")) == "backslash data", "Normalized selection extracts backslash archive paths");
    await engine.DeleteAsync(backslashes, [backslashItem.FullName]);
    Check((await engine.OpenAsync(backslashes)).Items.Count == 0, "Normalized selection deletes backslash archive paths");
    var encrypted = Path.Combine(root, "encrypted-flag.zip");
    File.Copy(archive, encrypted);
    var encryptedBytes = File.ReadAllBytes(encrypted);
    for (var i = 0; i < encryptedBytes.Length - 10; i++)
    {
        if (BitConverter.ToUInt32(encryptedBytes, i) == 0x04034b50) encryptedBytes[i + 6] |= 1;
        if (BitConverter.ToUInt32(encryptedBytes, i) == 0x02014b50) encryptedBytes[i + 8] |= 1;
    }
    File.WriteAllBytes(encrypted, encryptedBytes);
    Check((await engine.TestAsync(encrypted)).Items.Single().Integrity == IntegrityState.Unknown, "Encrypted metadata is inconclusive rather than corrupt");
    var unsupported = Path.Combine(root, "unsupported-method.zip");
    File.Copy(archive, unsupported);
    var unsupportedBytes = File.ReadAllBytes(unsupported);
    for (var i = 0; i < unsupportedBytes.Length - 12; i++)
    {
        if (BitConverter.ToUInt32(unsupportedBytes, i) == 0x04034b50) { unsupportedBytes[i + 8] = 99; unsupportedBytes[i + 9] = 0; }
        if (BitConverter.ToUInt32(unsupportedBytes, i) == 0x02014b50) { unsupportedBytes[i + 10] = 99; unsupportedBytes[i + 11] = 0; }
    }
    File.WriteAllBytes(unsupported, unsupportedBytes);
    Check((await engine.TestAsync(unsupported)).Items.Single().Integrity == IntegrityState.Unknown, "Unsupported compression is inconclusive rather than corrupt");
    var budget = Path.Combine(root, "budget.zip");
    using (var zip = ZipFile.Open(budget, ZipArchiveMode.Create))
    {
        using (var writer = new StreamWriter(zip.CreateEntry("one.txt", CompressionLevel.NoCompression).Open())) writer.Write("1234");
        using (var writer = new StreamWriter(zip.CreateEntry("two.txt", CompressionLevel.NoCompression).Open())) writer.Write("5678");
    }
    var countLimited = new ArchiveService(new ArchiveLimits(MaxEntries: 1));
    await Reject(() => countLimited.TestAsync(budget), "Entry count limit enforced before integrity read");
    var totalLimited = new ArchiveService(new ArchiveLimits(MaxExpandedBytes: 6));
    await Reject(() => totalLimited.ExtractAsync(budget, Path.Combine(root, "budget-output")), "Cumulative expansion limit enforced before extraction");
    Check(!Directory.Exists(Path.Combine(root, "budget-output")), "Resource rejection publishes no output");
    var entryLimited = new ArchiveService(new ArchiveLimits(MaxEntryBytes: 3));
    await Reject(() => entryLimited.TestAsync(budget), "Per-entry expansion limit enforced");
    var ratioLimited = new ArchiveService(new ArchiveLimits(MaxCompressionRatio: 1));
    await Reject(() => ratioLimited.TestAsync(archive), "Compression ratio limit enforced");
    var wrongLength = Path.Combine(root, "wrong-length.zip");
    var wrongLengthBytes = File.ReadAllBytes(budget);
    for (var i = 0; i < wrongLengthBytes.Length - 28; i++)
        if (BitConverter.ToUInt32(wrongLengthBytes, i) == 0x02014b50) { BitConverter.GetBytes(1u).CopyTo(wrongLengthBytes, i + 24); }
    File.WriteAllBytes(wrongLength, wrongLengthBytes);
    await Reject(() => engine.ExtractAsync(wrongLength, Path.Combine(root, "wrong-length-output")), "Expansion beyond declared size rejected while streaming");
    Check(!Directory.Exists(Path.Combine(root, "wrong-length-output")), "Undeclared expansion does not publish output");
    using var cts = new CancellationTokenSource(); cts.Cancel();
    before = File.ReadAllBytes(archive);
    await Reject(() => engine.DeleteAsync(archive, ["hello.txt"], cts.Token), "Cancellation observed");
    Check(before.SequenceEqual(File.ReadAllBytes(archive)), "Cancellation preserves archive");
    count += await StandardSplitZipRegression.Run(root);
    foreach (var splitExtension in new[] { ".7z" })
    {
        var splitOutput = Path.Combine(root, "split-roundtrip" + splitExtension);
        var firstPart = await engine.CreateSplitAsync(splitOutput, [input], 48, ArchiveCompressionLevel.Balanced);
        var parts = Directory.GetFiles(root, Path.GetFileName(splitOutput) + ".*").OrderBy(x => x, StringComparer.Ordinal).ToArray();
        Check(parts.Length > 1 && firstPart == splitOutput + ".001" && !File.Exists(splitOutput),
            splitExtension + " publishes numbered parts and no unsplit archive");
        var splitOpened = await engine.OpenAsync(firstPart);
        Check(splitOpened.FilePath == firstPart && splitOpened.Items.Single().Integrity == IntegrityState.NotChecked,
            splitExtension + " first part opens with unchecked entries");
        Check((await engine.TestAsync(firstPart)).Items.All(x => x.Integrity == IntegrityState.Passed),
            splitExtension + " reassembled parts pass full archive validation");
        var splitDestination = Path.Combine(root, "split-extract" + splitExtension.Substring(1));
        await engine.ExtractToNewDirectoryAsync(firstPart, splitDestination);
        Check(File.ReadAllBytes(Path.Combine(splitDestination, Path.GetFileName(input))).SequenceEqual(File.ReadAllBytes(input)),
            splitExtension + " first part restores exact source bytes");
        var preservedHash = TestData.HashData(File.ReadAllBytes(firstPart));
        await Reject(() => engine.CreateSplitAsync(splitOutput, [input], 48, ArchiveCompressionLevel.Balanced),
            splitExtension + " refuses to replace an existing part set");
        Check(preservedHash.SequenceEqual(TestData.HashData(File.ReadAllBytes(firstPart))),
            splitExtension + " existing first part is unchanged after rejected creation");
        var middlePart = parts[1];
        var heldPart = middlePart + ".held";
        File.Move(middlePart, heldPart);
        try
        {
            await Reject(() => engine.OpenAsync(firstPart), splitExtension + " missing middle part is rejected");
            var missingDestination = Path.Combine(root, "split-missing" + splitExtension.Substring(1));
            await Reject(() => engine.ExtractToNewDirectoryAsync(firstPart, missingDestination),
                splitExtension + " missing part prevents extraction");
            Check(!Directory.Exists(missingDestination), splitExtension + " missing part publishes no destination");
        }
        finally { File.Move(heldPart, middlePart); }
        var damagedPart = File.ReadAllBytes(parts[0]);
        var corruptBytes = damagedPart.ToArray();
        corruptBytes[0] ^= 1;
        File.WriteAllBytes(parts[0], corruptBytes);
        try { await Reject(() => engine.TestAsync(firstPart), splitExtension + " damaged first part fails verification"); }
        finally { File.WriteAllBytes(parts[0], damagedPart); }
    }
    Check(!Directory.EnumerateDirectories(root, ".dimzip-split-*").Any(), "Split staging directories are cleaned after publication");
    var standardZip = Path.Combine(root, "infozip-multipart.zip");
    var standardFirst = Path.ChangeExtension(standardZip, ".z01");
    File.Copy(Path.Combine(fixtureDirectory, "Infozip.nocomp.multi.zip"), standardZip);
    File.Copy(Path.Combine(fixtureDirectory, "Infozip.nocomp.multi.z01"), standardFirst);
    var standardZipHash = TestData.HashData(File.ReadAllBytes(standardZip));
    var standardFirstHash = TestData.HashData(File.ReadAllBytes(standardFirst));
    var standardOpened = await engine.OpenAsync(standardZip);
    Check(standardOpened.Items.Any(x => !x.IsDirectory) && standardOpened.Items.All(x => x.Integrity == IntegrityState.NotChecked),
        "Standard .z01 + .zip lists entries without claiming integrity verification");
    var standardDestination = Path.Combine(root, "standard-zip-extract");
    await engine.ExtractToNewDirectoryAsync(standardZip, standardDestination);
    using (var reference = SharpCompress.Archives.Zip.ZipArchive.OpenArchive(standardZip))
    {
        foreach (var entry in reference.Entries.Where(x => !x.IsDirectory))
        {
            using var referenceStream = entry.OpenEntryStream();
            using var expected = new MemoryStream();
            referenceStream.CopyTo(expected);
            var extracted = Path.Combine(standardDestination, entry.Key!.Replace('/', Path.DirectorySeparatorChar));
            Check(File.ReadAllBytes(extracted).SequenceEqual(expected.ToArray()),
                "Standard split ZIP restores exact bytes for " + entry.Key);
        }
    }
    Check(standardZipHash.SequenceEqual(TestData.HashData(File.ReadAllBytes(standardZip)))
        && standardFirstHash.SequenceEqual(TestData.HashData(File.ReadAllBytes(standardFirst))),
        "Standard split ZIP extraction preserves every input part");
    await Reject(() => engine.AddAsync(standardZip, [input]), "Standard split ZIP cannot be edited in place");
    await Reject(() => engine.DeleteAsync(standardZip, [standardOpened.Items.First().FullName]),
        "Standard split ZIP cannot lose entries through in-place deletion");
    var standardLimited = new ArchiveService(new ArchiveLimits(MaxExpandedBytes: 5));
    var standardLimitedDestination = Path.Combine(root, "standard-zip-limited");
    await Reject(() => standardLimited.ExtractToNewDirectoryAsync(standardZip, standardLimitedDestination),
        "Standard split ZIP enforces total expansion limit");
    Check(!Directory.Exists(standardLimitedDestination), "Standard split ZIP limit failure publishes no output");
    File.Move(standardFirst, standardFirst + ".held");
    try
    {
        var standardMissingDestination = Path.Combine(root, "standard-zip-missing");
        await Reject(() => engine.ExtractToNewDirectoryAsync(standardZip, standardMissingDestination),
            "Standard split ZIP missing first volume is rejected");
        Check(!Directory.Exists(standardMissingDestination), "Missing standard ZIP volume publishes no output");
    }
    finally { File.Move(standardFirst + ".held", standardFirst); }
    var standardPartBytes = File.ReadAllBytes(standardFirst);
    var damagedStandardPart = standardPartBytes.ToArray();
    damagedStandardPart[damagedStandardPart.Length / 2] ^= 0x40;
    File.WriteAllBytes(standardFirst, damagedStandardPart);
    try
    {
        var damagedStandardDestination = Path.Combine(root, "standard-zip-damaged");
        await Reject(() => engine.ExtractToNewDirectoryAsync(standardZip, damagedStandardDestination),
            "Damaged standard ZIP volume fails integrity validation");
        Check(!Directory.Exists(damagedStandardDestination), "Damaged standard ZIP volume publishes no output");
    }
    finally { File.WriteAllBytes(standardFirst, standardPartBytes); }
    await Reject(() => engine.CreateSplitAsync(Path.Combine(root, "unsupported.rar"), [input], 48, ArchiveCompressionLevel.Balanced),
        "RAR split creation is unavailable without an approved writer");
    var missingRarExecutable = Path.Combine(root, "missing", "Rar.exe");
    Check(ArchiveService.FindRarExecutable(missingRarExecutable) == null, "Missing Rar.exe is not treated as an installed encoder");
    var rarSplitOutput = Path.Combine(root, "split-without-rar.rar");
    await Reject(() => engine.CreateSplitRarAsync(rarSplitOutput, [input], 100_000, executablePath: missingRarExecutable),
        "RAR split creation rejects a missing external encoder");
    Check(!File.Exists(rarSplitOutput) && !Directory.GetFiles(root, "split-without-rar.part*.rar").Any(),
        "Missing RAR encoder publishes no output");
    count += await IntegrityRegression.Run(root);
    count += await EncryptedDimzRegression.Run(root);
    count += await RecoveryDimzRegression.Run(root);
    count += await ExtractionRegression.Run(root);
    count += await LongPathRegression.Run(root);
    count += await LinkRegression.Run(root);
    }
    Console.WriteLine($"All {count} archive safety checks passed.");
}
catch (Exception error)
{
    for (Exception? cause = error; cause != null; cause = cause.InnerException)
    {
        Console.Error.WriteLine(cause.GetType().FullName);
        Console.Error.WriteLine(cause.Message);
        Console.Error.WriteLine(cause.StackTrace);
    }
    throw;
}
finally { Directory.Delete(root, true); }
