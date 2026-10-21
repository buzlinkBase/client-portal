using ClientPortal.Core.Services.Billing.Documents;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ClientPortal.Infrastructure;

/// <summary>
/// Draws a billing document as a PDF with QuestPDF: a page (or several) per section page, in the section's orientation, with the agency
/// header, a DRAFT mark until the invoice is approved, and page numbers. Image attachments become pages; PDF attachments are appended
/// as they are (PdfSharp), so scanned forms keep their own layout.
/// </summary>
public sealed class QuestPdfPacketRenderer : IPacketRenderer
{
    static QuestPdfPacketRenderer()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    private const float Border = 0.5f;
    private const int WideTableColumns = 40;

    public byte[] Render(BillingDocument document, IReadOnlyList<AnnexFile> annexes, byte[]? logo)
    {
        var images = annexes.Where(a => IsImage(a.Ref.ContentType)).ToList();
        var pdfs = annexes.Where(a => a.Ref.ContentType == "application/pdf").ToList();
        var draft = document.Header.Status is not ("Approved" or "Issued");

        var generated = Document.Create(container =>
        {
            foreach (var section in document.Sections)
                foreach (var page in section.Pages)
                    container.Page(p => Page(p, document.Header, section, page, logo, draft));
            foreach (var image in images)
                container.Page(p =>
                {
                    p.Size(PageSizes.A4);
                    p.Margin(24);
                    p.Header().Text(image.Ref.Title).FontSize(10).Bold();
                    p.Content().PaddingTop(8).Image(image.Content).FitArea();
                });
        }).GeneratePdf();

        return pdfs.Count == 0 ? generated : Merge(generated, pdfs);
    }

    private static void Page(PageDescriptor p, DocumentHeader header, DocumentSection section, DocumentPage page, byte[]? logo, bool draft)
    {
        var widest = page.Blocks.OfType<TableBlock>().Select(t => t.Columns.Count).DefaultIfEmpty(0).Max();
        var size = widest > WideTableColumns ? PageSizes.Legal : PageSizes.A4;
        p.Size(section.Landscape || widest > WideTableColumns ? size.Landscape() : size);
        p.Margin(22);
        p.DefaultTextStyle(t => t.FontSize(8.5f));

        p.Header().Column(col =>
        {
            col.Item().Row(row =>
            {
                if (logo is { Length: > 0 })
                    row.ConstantItem(70).Height(36).Image(logo).FitArea();
                row.RelativeItem().PaddingLeft(logo is { Length: > 0 } ? 8 : 0).AlignMiddle().Text(header.AgencyName).FontSize(12).Bold();
            });
            col.Item().PaddingTop(4).LineHorizontal(1);
            col.Item().PaddingTop(6).AlignCenter().Text(section.Title).FontSize(12).Bold();
            if (!string.IsNullOrWhiteSpace(page.Heading))
                col.Item().AlignCenter().Text(page.Heading).FontSize(9.5f).Italic();
        });

        if (draft)
            p.Foreground().AlignCenter().AlignMiddle().Rotate(-30).Text("DRAFT").FontSize(90).Bold().FontColor(Colors.Grey.Lighten3);

        p.Content().PaddingTop(8).Column(col =>
        {
            col.Spacing(8);
            foreach (var block in page.Blocks)
                col.Item().Element(c => Block(c, block, widest > WideTableColumns));
        });

        p.Footer().Row(row =>
        {
            row.RelativeItem().Text(header.AgencyName).FontSize(7).FontColor(Colors.Grey.Darken1);
            row.RelativeItem().AlignRight().Text(t =>
            {
                t.DefaultTextStyle(s => s.FontSize(7).FontColor(Colors.Grey.Darken1));
                t.Span("Page ");
                t.CurrentPageNumber();
                t.Span(" of ");
                t.TotalPages();
            });
        });
    }

    private static void Block(IContainer c, DocumentBlock block, bool wide)
    {
        switch (block)
        {
            case FieldsBlock f:
                Fields(c, f);
                break;
            case TableBlock t:
                Table(c, t, wide);
                break;
            case AmountsBlock a:
                Amounts(c, a);
                break;
            case SignaturesBlock s:
                Signatures(c, s);
                break;
            case NoteBlock n:
                c.Text(n.Text).FontSize(7.5f).Italic().FontColor(Colors.Grey.Darken2);
                break;
        }
    }

    private static void Fields(IContainer c, FieldsBlock block)
    {
        var columns = Math.Clamp(block.Columns, 1, 3);
        c.Table(table =>
        {
            table.ColumnsDefinition(d =>
            {
                for (var i = 0; i < columns; i++)
                {
                    d.RelativeColumn(1.1f);
                    d.RelativeColumn(2);
                }
            });
            foreach (var field in block.Fields)
            {
                table.Cell().PaddingVertical(1).Text(field.Label).FontColor(Colors.Grey.Darken2);
                table.Cell().PaddingVertical(1).PaddingRight(8).Text(field.Value).SemiBold();
            }
        });
    }

    private static void Table(IContainer c, TableBlock block, bool wide)
    {
        // A calendar table has a column per day (keys start with the date); its totals need more room than a day.
        var calendar = block.Columns.Any(col => char.IsDigit(col.Key[0]));
        var fontSize = wide ? 5.5f : calendar ? 6.5f : block.Compact ? 7f : 8.5f;
        var grouped = block.Columns.Any(col => col.Group is not null);
        c.DefaultTextStyle(s => s.FontSize(fontSize)).Table(table =>
        {
            table.ColumnsDefinition(d =>
            {
                foreach (var col in block.Columns)
                {
                    if (col.Key is "name" or "title" or "area" or "company" or "signature")
                        d.RelativeColumn(wide ? 4 : 3);
                    else if (col.Key is "no")
                        d.ConstantColumn(wide ? 14 : 20);
                    else if (calendar && !char.IsDigit(col.Key[0]))
                        d.RelativeColumn(2.2f); // totals beside a calendar need room for "1,234.50"
                    else
                        d.RelativeColumn(1);
                }
            });

            table.Header(h =>
            {
                if (grouped)
                {
                    for (var i = 0; i < block.Columns.Count;)
                    {
                        var col = block.Columns[i];
                        if (col.Group is null)
                        {
                            HeaderCell(h.Cell().RowSpan(2), col.Label);
                            i++;
                            continue;
                        }
                        var span = 1;
                        while (i + span < block.Columns.Count && block.Columns[i + span].Group == col.Group)
                            span++;
                        HeaderCell(h.Cell().ColumnSpan((uint)span), col.Group);
                        i += span;
                    }
                    foreach (var col in block.Columns.Where(col => col.Group is not null))
                        HeaderCell(h.Cell(), col.Label);
                }
                else
                {
                    foreach (var col in block.Columns)
                        HeaderCell(h.Cell(), col.Label);
                }
            });

            foreach (var row in block.Rows)
                Row(table, block.Columns, row, false);
            foreach (var row in block.Footer)
                Row(table, block.Columns, row, true);
        });
    }

    private static void HeaderCell(IContainer cell, string text) =>
        cell.Border(Border).Background(Colors.Grey.Lighten3).Padding(2).AlignCenter().AlignMiddle().Text(text).Bold();

    private static void Row(TableDescriptor table, IReadOnlyList<TableColumn> columns, IReadOnlyList<TableCell> cells, bool footer)
    {
        for (var i = 0; i < columns.Count; i++)
        {
            var cell = i < cells.Count ? cells[i] : TableCell.Empty;
            var container = table.Cell().Border(Border).Padding(2);
            if (cell.Shade)
                container = container.Background(Colors.Grey.Darken2);
            else if (footer)
                container = container.Background(Colors.Grey.Lighten4);
            container = columns[i].Align switch
            {
                ColumnAlign.Right => container.AlignRight(),
                ColumnAlign.Center => container.AlignCenter(),
                _ => container.AlignLeft(),
            };
            var text = container.Text(cell.Text);
            if (cell.Bold || footer)
                text.Bold();
        }
    }

    private static void Amounts(IContainer c, AmountsBlock block)
    {
        c.Column(col =>
        {
            if (!string.IsNullOrWhiteSpace(block.Caption))
                col.Item().PaddingBottom(2).Text(block.Caption).Bold().Italic();
            col.Item().Table(table =>
            {
                table.ColumnsDefinition(d =>
                {
                    d.RelativeColumn(5);
                    d.RelativeColumn(1.2f);
                    d.RelativeColumn(0.8f);
                    d.RelativeColumn(1.4f);
                    d.RelativeColumn(1.8f);
                });
                foreach (var line in block.Lines)
                {
                    var bold = line.Emphasis != AmountEmphasis.Normal;
                    var label = table.Cell().PaddingVertical(1).Text(line.Label);
                    if (bold) label.Bold();
                    table.Cell().PaddingVertical(1).AlignRight().Text(line.Quantity is { } q ? q.ToString(q == decimal.Truncate(q) ? "#,##0" : "#,##0.00") : string.Empty);
                    table.Cell().PaddingVertical(1).PaddingLeft(2).Text(line.Unit ?? string.Empty).FontColor(Colors.Grey.Darken1);
                    table.Cell().PaddingVertical(1).AlignRight().Text(line.Rate is { } r ? r.ToString("#,##0.00##") : string.Empty);
                    var amountCell = table.Cell().PaddingVertical(1);
                    if (line.Emphasis == AmountEmphasis.Subtotal)
                        amountCell = amountCell.BorderTop(Border);
                    else if (line.Emphasis == AmountEmphasis.Total)
                        amountCell = amountCell.BorderTop(Border).BorderBottom(1.5f);
                    var amount = amountCell.AlignRight().Text(SectionContext.FormatMoney(line.Amount));
                    if (bold) amount.Bold();
                }
            });
        });
    }

    private static void Signatures(IContainer c, SignaturesBlock block)
    {
        const int perRow = 3;
        c.PaddingTop(10).Column(col =>
        {
            col.Spacing(14);
            foreach (var chunk in block.Signatures.Chunk(perRow))
            {
                col.Item().Row(row =>
                {
                    foreach (var s in chunk)
                    {
                        row.RelativeItem().PaddingRight(12).Column(sig =>
                        {
                            sig.Item().Text(s.Label).Italic();
                            if (string.IsNullOrWhiteSpace(s.Name))
                                sig.Item().PaddingTop(28).PaddingRight(30).LineHorizontal(0.5f); // a line to sign on
                            else
                                sig.Item().PaddingTop(18).Text(s.Name).Bold().Underline();
                            if (!string.IsNullOrWhiteSpace(s.Title))
                                sig.Item().Text(s.Title);
                            if (!string.IsNullOrWhiteSpace(s.Organization))
                                sig.Item().Text(s.Organization).FontColor(Colors.Grey.Darken1);
                        });
                    }
                    for (var i = chunk.Length; i < perRow; i++)
                        row.RelativeItem();
                });
            }
        });
    }

    private static bool IsImage(string contentType) => contentType is "image/png" or "image/jpeg";

    /// <summary>The generated pages, then each PDF attachment's pages in order. An attachment that cannot be read is skipped, never fatal.</summary>
    private static byte[] Merge(byte[] generated, IReadOnlyList<AnnexFile> pdfs)
    {
        using var output = new PdfDocument();
        Append(output, generated);
        foreach (var pdf in pdfs)
        {
            try
            {
                Append(output, pdf.Content);
            }
            catch (Exception)
            {
                // A damaged or encrypted scan must not stop the packet; it stays downloadable on its own.
            }
        }
        using var stream = new MemoryStream();
        output.Save(stream);
        return stream.ToArray();
    }

    private static void Append(PdfDocument output, byte[] content)
    {
        using var input = PdfReader.Open(new MemoryStream(content), PdfDocumentOpenMode.Import);
        foreach (var page in input.Pages)
            output.AddPage(page);
    }
}
