using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Dimzip.Desktop.Views;

internal sealed class PerformanceResultsView : FlowDocumentScrollViewer
{
    private static readonly Regex InlineMarkup = new(@"`([^`]+)`|\[([^\]]+)\]\(([^)]+)\)");

    public PerformanceResultsView()
    {
        Name = "PerformanceResultsDocument";
        AutomationProperties.SetName(this, "성능 테스트 결과");
        IsToolBarVisible = false;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;

        Document = new FlowDocument
        {
            FontFamily = new FontFamily("Segoe UI, Malgun Gothic"),
            FontSize = 13,
            PagePadding = new Thickness(12)
        };
        Document.SetResourceReference(TextElement.ForegroundProperty, "Ink");

        using var stream = typeof(PerformanceResultsView).Assembly.GetManifestResourceStream("DIMZIP_PERFORMANCE_RESULTS.md");
        if (stream is null)
        {
            Document.Blocks.Add(CreateParagraph("성능 테스트 결과를 불러올 수 없습니다."));
            return;
        }

        using var reader = new StreamReader(stream);
        LoadReport(reader);
    }

    // The embedded report uses headings, paragraphs, bullets and pipe-delimited tables.
    private void LoadReport(TextReader reader)
    {
        List<string[]> rows = [];
        System.Windows.Documents.List? bullets = null;
        while (reader.ReadLine() is { } source)
        {
            var line = source.Trim();
            if (line.StartsWith("|", StringComparison.Ordinal))
            {
                var cells = line.Trim('|').Split('|').Select(cell => cell.Trim()).ToArray();
                if (!cells.All(cell => cell.Length >= 3 && cell.All(character => character is '-' or ':')))
                    rows.Add(cells);
                continue;
            }

            if (rows.Count > 0)
            {
                Document.Blocks.Add(CreateTable(rows));
                rows.Clear();
            }

            if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                if (bullets is null)
                {
                    bullets = new System.Windows.Documents.List { MarkerStyle = TextMarkerStyle.Disc, Margin = new Thickness(0, 0, 0, 8) };
                    Document.Blocks.Add(bullets);
                }
                var item = CreateParagraph(line[2..]);
                item.Margin = new Thickness(0, 0, 0, 5);
                bullets.ListItems.Add(new ListItem(item));
                continue;
            }

            bullets = null;
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                var heading = CreateParagraph(line[3..]);
                heading.FontSize = 16;
                heading.FontWeight = FontWeights.SemiBold;
                heading.Margin = new Thickness(0, 12, 0, 6);
                Document.Blocks.Add(heading);
            }
            else if (line.Length > 0 && !line.StartsWith("# ", StringComparison.Ordinal))
            {
                Document.Blocks.Add(CreateParagraph(line));
            }
        }

        if (rows.Count > 0)
            Document.Blocks.Add(CreateTable(rows));
    }

    private static Table CreateTable(IReadOnlyList<string[]> rows)
    {
        var columns = rows[0].Length;
        var wide = columns > 4;
        var table = new Table { CellSpacing = 0, FontSize = wide ? 11 : 12, Margin = new Thickness(0, 0, 0, 8) };
        table.Columns.Add(new TableColumn { Width = new GridLength(wide ? 0.5 : 2, GridUnitType.Star) });
        for (var index = 1; index < columns; index++)
            table.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });

        var group = new TableRowGroup();
        table.RowGroups.Add(group);
        for (var index = 0; index < rows.Count; index++)
        {
            var header = index == 0;
            var row = new TableRow();
            group.Rows.Add(row);
            for (var column = 0; column < columns; column++)
            {
                var paragraph = CreateParagraph(column < rows[index].Length ? rows[index][column] : string.Empty);
                paragraph.Margin = new Thickness(0);
                paragraph.TextAlignment = column == 0 ? TextAlignment.Left : TextAlignment.Right;
                var cell = new TableCell(paragraph)
                {
                    Padding = new Thickness(wide ? 3 : 6, 5, wide ? 3 : 6, 5),
                    BorderThickness = new Thickness(0, 0, 0, 1)
                };
                cell.SetResourceReference(TableCell.BorderBrushProperty, "Line");
                if (header)
                {
                    cell.FontWeight = FontWeights.SemiBold;
                    cell.SetResourceReference(TableCell.BackgroundProperty, "Panel");
                }
                row.Cells.Add(cell);
            }
        }

        return table;
    }

    private static Paragraph CreateParagraph(string text)
    {
        var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 8) };
        var start = 0;
        foreach (Match match in InlineMarkup.Matches(text))
        {
            paragraph.Inlines.Add(new Run(text[start..match.Index]));
            if (match.Groups[1].Success)
            {
                paragraph.Inlines.Add(new Run(match.Groups[1].Value));
            }
            else if (Uri.TryCreate(match.Groups[3].Value, UriKind.Absolute, out var link) && link.Scheme == Uri.UriSchemeHttps)
            {
                var hyperlink = new Hyperlink(new Run(match.Groups[2].Value)) { NavigateUri = link };
                hyperlink.SetResourceReference(TextElement.ForegroundProperty, "ButtonPrimaryFill");
                hyperlink.RequestNavigate += (_, args) =>
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo(args.Uri.AbsoluteUri) { UseShellExecute = true });
                    }
                    catch (Exception error) when (error is Win32Exception or InvalidOperationException)
                    {
                        MessageBox.Show("기본 웹 브라우저에서 링크를 열 수 없습니다.", "성능 테스트 결과");
                    }
                    args.Handled = true;
                };
                paragraph.Inlines.Add(hyperlink);
            }
            else
            {
                paragraph.Inlines.Add(new Run(match.Groups[2].Value));
            }
            start = match.Index + match.Length;
        }

        paragraph.Inlines.Add(new Run(text[start..]));
        return paragraph;
    }
}
