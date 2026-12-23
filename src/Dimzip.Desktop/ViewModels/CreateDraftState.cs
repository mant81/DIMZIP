using Dimzip.Core;

namespace Dimzip.Desktop.ViewModels;

public sealed class CreateDraftState
{
    public List<CreateSourceRow> Sources { get; set; } = [];
    public string OutputPath { get; set; } = "";
    public int FormatIndex { get; set; }
    public ArchiveCompressionLevel Level { get; set; } = ArchiveCompressionLevel.Balanced;
    public string Status { get; set; } = "입력 대기";
    public string? CompletedOutput { get; set; }
}
