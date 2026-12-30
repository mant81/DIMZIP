using Dimzip.Core;

namespace Dimzip.Desktop.ViewModels;

internal sealed record CompressionLevelChoice(ArchiveCompressionLevel Level, string Label);

internal sealed record CompressionLevelOptions(IReadOnlyList<CompressionLevelChoice> Choices, string HelpText)
{
    private static readonly CompressionLevelChoice[] Adjustable =
    [
        new(ArchiveCompressionLevel.Balanced, "기본 · 균형"),
        new(ArchiveCompressionLevel.Fast, "빠르게 · 압축률 낮음"),
        new(ArchiveCompressionLevel.Smallest, "높게 · 압축률 높음")
    ];

    public static CompressionLevelOptions ForFormat(string extension) => extension switch
    {
        ".zip" or ".tar.gz" or ".tgz" =>
            new(Adjustable, "빠르게는 시간이 짧고 결과 파일이 커질 수 있습니다. 높게는 이 형식의 최대 압축을 사용하지만 기본보다 줄어드는 양은 대개 1% 미만이며 시간이 더 걸립니다. 실제 크기는 파일 내용에 따라 달라집니다."),
        ".dimz" or ".rar" =>
            new(Adjustable, "빠르게는 시간이 짧고 결과 파일이 커질 수 있습니다. 높게는 시간이 더 걸리고 결과 파일이 작아질 수 있습니다. 실제 크기는 파일 내용에 따라 달라집니다."),
        ".7z" => new([new(ArchiveCompressionLevel.Balanced, "기본 · 고정")], "7Z는 기본 압축 수준을 사용합니다."),
        ".tar" => new([new(ArchiveCompressionLevel.Balanced, "무압축")], "TAR는 파일을 압축하지 않고 묶습니다."),
        _ => throw new ArgumentOutOfRangeException(nameof(extension))
    };
}
